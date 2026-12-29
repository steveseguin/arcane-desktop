using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        void InitializeHome()
        {
            Get<ScrollViewer>("WelcomeScroll").SizeChanged+=(_,e)=>
                Get<Image>("WelcomeMark").Visibility=e.NewSize.Height<395 ? Visibility.Collapsed : Visibility.Visible;
            Button("HomeServer").Click+=(_,e)=>{
                if (Busy || Editing || server!=null) return;
                OpenServerDialog();
                if (!PanelOpen("ServerOverlay")) return;
                // This entry point is for native inference. Never inherit
                // another provider's address, key, model list or proxy mode.
                var address=Field("Address");
                bool other=Check("Compatible").IsChecked==true || Check("Keeper").IsChecked==true ||
                    address.Text.Trim().TrimEnd('/')=="http://127.0.0.1:8001";
                SetConnection(other ? "" : address.Text,false,false,false);
                UpdateConnectionNote();
                address.SelectAll();
            };
            Field("Address").TextChanged+=(_,e)=>{
                if (!Busy) Button("Connect").IsEnabled=!string.IsNullOrWhiteSpace(Field("Address").Text);
            };
            Button("HomeVoice").Click+=(_,e)=>OpenVoice();
            Button("HomeProjects").Click+=(_,e)=>OpenWorkspaces();
            Button("HomeView").Click+=(_,e)=>{
                if (Busy || Editing) return;
                if (Button("ShowWindow").Visibility==Visibility.Visible) ChooseView();
                else OpenCheckIn();
            };
        }

        void RefreshHome(bool selected)
        {
            Get<StackPanel>("Welcome").Margin=companion ? new Thickness(14,0,14,0) : new Thickness(36,0,36,10);
            Get<UniformGrid>("HomeSetup").Margin=Get<UniformGrid>("HomeReady").Margin=
                new Thickness(0,companion ? 12 : 20,0,0);
            Label("WelcomeTitle").Margin=companion ? new Thickness(0,4,0,0) : new Thickness(0,10,0,5);
            Label("Intro").Visibility=companion && selected ? Visibility.Collapsed : Visibility.Visible;
            Get<UniformGrid>("HomeSetup").Visibility=selected ? Visibility.Collapsed : Visibility.Visible;
            Get<UniformGrid>("HomeReady").Visibility=selected && PlainChat ? Visibility.Visible : Visibility.Collapsed;
            Label("StarterHeading").Visibility=Get<UniformGrid>("Starters").Visibility=
                LocalChat && !selected && !companion ? Visibility.Visible : Visibility.Collapsed;
            Label("WelcomeTitle").Text=selected ? "What would you like to do?" : "Where should the model run?";
            Label("Intro").Text=server!=null ? "Server · "+new Uri(server.Address).Authority :
                selected ? "Your model runs on this PC." : "You choose where to send your messages and files.";
            foreach (var id in new[]{"HomeServer","HomeVoice","HomeProjects","HomeView"})
                Button(id).IsEnabled=!Busy;
            foreach (var id in new[]{"LocalHomeHint","ServerHomeHint","VoiceHomeHint","ProjectHomeHint","ViewHomeHint"})
                Label(id).Visibility=companion ? Visibility.Collapsed : Visibility.Visible;
            bool window=Button("ShowWindow").Visibility==Visibility.Visible;
            Label("HomeViewIcon").Text=window ? "\uE7F4" : "\uE9D9";
            Label("HomeViewTitle").Text=window ? "Show a window" : "Check in";
            Label("ViewHomeHint").Text=window ? "Preview before sharing" : "See project activity";
            AutomationProperties.SetName(Button("HomeView"),Label("HomeViewTitle").Text);
        }
    }
}
