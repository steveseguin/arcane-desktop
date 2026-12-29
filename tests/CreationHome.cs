using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

internal static partial class Smoke
{
    static void HomeTests()
    {
        var chat=FreshWindow();
        var win=chat.Window;
        T Find<T>(string name) where T:FrameworkElement => (T)win.FindName(name);
        void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool Visible(string name) => Find<FrameworkElement>(name).Visibility==Visibility.Visible;
        void Fit(string name,int width,int height) {
            Snapshot(win,name,width,height);
            Check(Find<ScrollViewer>("WelcomeScroll").ScrollableHeight<1,name+" fits above the composer");
        }
        try {
            Fit("home-first",844,580);
            Check(Visible("HomeSetup") && Visible("Starters") && !Visible("HomeReady") &&
                AutomationProperties.GetName(Find<Button>("Explore"))=="Run on this PC" &&
                AutomationProperties.GetName(Find<Button>("HomeServer")).Contains("B70"),
                "local, B70 and offline startup routes are available without a model");
            var original=chat.History;
            chat.Prompt.Text="Keep my local draft";
            Click("Server");
            var profiles=Find<ComboBox>("ConnectionList");
            profiles.SelectedItem=profiles.Items.Cast<ComboBoxItem>().Single(x=>x.Content.ToString().StartsWith("OpenAI"));
            Click("CancelServer");
            Click("Companion");
            Fit("home-first-pinned",484,400);
            Click("HomeServer");
            var address=Find<TextBox>("Address");
            var connect=Find<Button>("Connect");
            Check(!win.Topmost && Visible("ServerOverlay") && !connect.IsEnabled && address.Text.Length==0 &&
                Find<CheckBox>("Compatible").IsChecked==false && Find<CheckBox>("Keeper").IsChecked==false &&
                Find<PasswordBox>("ServerKey").Password.Length==0 && chat.server==null,
                "B70 opens native discovery without inheriting another provider or connecting");
            Snapshot(win,"home-b70",844,580);
            address.Text="https://studio:8001";
            Check(connect.IsEnabled && chat.server==null,"a network address waits for Connect");
            Click("CancelServer");
            Check(chat.Prompt.Text=="Keep my local draft" && chat.History==original && original.Count==0,
                "cancelling B70 setup leaves the local draft unsent");

            var fixture=new Fixture();
            var host=new ArcaneServer("https://studio:8001",fixture) { Model="Text" };
            chat.SwitchServer(host);
            Check(!Visible("HomeSetup") && !Visible("Starters") && Visible("HomeReady") &&
                Find<TextBlock>("HomeViewTitle").Text=="Check in" && Find<TextBlock>("Intro").Text.Contains("studio:8001"),
                "a connected text model names its destination and offers status instead of screen sharing");
            Click("HomeVoice");
            Check(Visible("VoiceOverlay") && fixture.Requests==0 && chat.History.Count==0,
                "the voice shortcut opens controls without sending a message");
            Click("EndVoice");
            host.Caps.Images=true;
            chat.ShowLibrary(false);
            Fit("home-vision",844,580);
            Check(Find<TextBlock>("HomeViewTitle").Text=="Show a window" && Visible("ShowWindow"),
                "a vision destination offers the existing window preview");
            Click("Companion");
            Fit("home-vision-pinned",484,400);
            Click("Companion");
            chat.Options.Input="Raw prompt";
            chat.ShowLibrary(false);
            Check(!Visible("HomeReady") && !Visible("Starters") && fixture.Requests==0,
                "raw generation offers no chat-only shortcuts and no automatic request");
            chat.SwitchServer(null);
            Check(chat.Prompt.Text=="Keep my local draft" && chat.History==original,
                "the local draft survives a visit to a server");
            chat.SelectChat(new List<Turn>());
            chat.HomeStandbyFixture();
            Fit("home-local",1120,724);
            Check(Visible("HomeReady") && !Visible("HomeSetup") && !Visible("Starters") &&
                Find<TextBlock>("Intro").Text.Contains("this PC") && chat.Engine==null,
                "a selected local model keeps the ready actions during idle unload");
        } finally { win.Close(); }
    }
}

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal void HomeStandbyFixture()
        {
            model="local-fixture.gguf";
            browserModel=new BrowserModel("local-fixture","qwen35",new Features());
            Refresh();
        }
    }
}
