using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        void QuickSetup(AppPages ui,StackPanel landing,StackPanel manual,AgentInbox inbox,
            Func<Task> open,Action reload,Action share)
        {
            if (inbox==null) return;
            var link=Connections;
            var panel=new StackPanel();
            landing.Children.Insert(0,panel);
            void OfferSharing() {
                var shareButton=AppEntry(panel,Sharing?.Stopped==false ? "Manage shared AI" : "Share this PC’s AI",
                    null,"\uE839",share,Sharing?.Stopped==false ? "On" : null);
                shareButton.Name="OpenShare";
                shareButton.Margin=new Thickness(0,10,0,6);
            }
            panel.Children.Add(new TextBlock {Text=link.Saved ? "Your computers":"Connect two computers",
                FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,0)});
            AppHint(panel,link.Saved ?
                (link.Running ? "Connected as "+link.Id+". Disconnect here or quit Desktop to stop." :
                 "Reconnect to check requests and replies. No connection starts when Desktop opens.") :
                "Send a private invite, then compare codes on both PCs.");
            var status=AppHint(panel,"");
            status.Name="QuickStatus";
            status.Visibility=Visibility.Collapsed;
            async Task Start(string invitation) {
                if (ui.Busy) return;
                ui.Busy=true;
                status.Visibility=Visibility.Visible;
                status.Text="Connecting…";
                status.Foreground=Brush("Muted");
                var progress=new Progress<string>(s=>{ if (ui.Busy) status.Text=s; });
                try {
                    await link.Connect(inbox,invitation,progress,ui.Closed);
                } catch (Exception) {
                    if (ui.Closed.IsCancellationRequested) return;
                    status.Text=link.Installed ? "Couldn’t connect. Check your network and close any other Desktop using this room." :
                        "Couldn’t install the connection tools. Check your internet access and available disk space, then retry.";
                    status.Foreground=System.Windows.Media.Brushes.Firebrick;
                    return;
                } finally { ui.Busy=false; }
                if (!ui.Closed.IsCancellationRequested) {
                    status.Visibility=Visibility.Collapsed;
                    await open();
                }
            }
            if (!link.Installed)
                AppHint(panel,"First use installs Node.js, Ninja and WebRTC for you (about 105 MB).");
            if (link.Saved) {
                AppAction(panel,link.Running ? "Open paired work":"Reconnect",async ()=>await Start(null),true).Name="QuickReconnect";
                OfferSharing();
                if (link.Running) AppAction(panel,"Disconnect",()=>{ Sharing?.Dispose(); link.Dispose(); reload(); }).Name="QuickDisconnect";
                return;
            }
            AppHint(panel,"VDO.Ninja connects over the internet. Anyone with an invite can enter the room and see computer IDs.");
            AppAction(panel,"Create invite",async ()=>await Start(null),true).Name="QuickCreate";
            var join=new StackPanel();
            var expander=new Expander {Name="QuickEnter",Header="Join with an invite",Content=join,Margin=new Thickness(0,14,0,0)};
            panel.Children.Add(expander);
            AppHint(join,"Paste the private invite from the other PC.");
            var value=new PasswordBox {Name="QuickInvite",MaxLength=100,Padding=new Thickness(6)};
            AutomationProperties.SetName(value,"Private Arcane invite");
            join.Children.Add(value);
            var help=AppHint(join,"");
            help.Visibility=Visibility.Collapsed;
            var button=AppAction(join,"Join and compare codes",async ()=>{
                if (PeerLink.Valid(value.Password)) await Start(value.Password);
            },true);
            button.IsEnabled=false;
            button.Name="QuickJoin";
            button.Margin=new Thickness(0,8,0,0);
            expander.Expanded+=(_,e)=>value.Focus();
            value.PasswordChanged+=(_,e)=>{
                button.IsEnabled=PeerLink.Valid(value.Password);
                help.Visibility=value.Password.Length>0 && !button.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
                help.Text=value.Password.StartsWith("arcane:pair/",StringComparison.Ordinal) ?
                    "That invite is for a worker. Ask for a private computer invite instead." :
                    "Copy the complete invite beginning with arcane:join/.";
            };
            OfferSharing();
            landing.Children.Insert(1,new Expander {Header="Use an existing Ninja setup",Content=manual,Name="AgentManual",
                Margin=new Thickness(0,12,0,0)});
        }
    }
}
