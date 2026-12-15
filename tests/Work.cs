using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task WorkWindow(string mode,string node,string adapter,string folder)
    {
        const string prompt="Which day works for the school fair?";
        const string reply="Saturday works for us. 🎈";
        var prefs=new Preferences(Path.Combine(folder,"work.txt"),@"Software\ArcaneNoInstallTest");
        var inbox=new AgentInbox(Path.ChangeExtension(prefs.ServicePath,".agents"));
        inbox.Configure(node,adapter,folder);
        await Task.Run(()=>inbox.Sync(Array.Empty<string>(),"",CancellationToken.None));
        var chat=new ChatWindow(prefs);
        var dialog=chat.WorkDialog(inbox,chat.Window);
        var stack=(StackPanel)((ScrollViewer)dialog.Content).Content;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,"Work"+name);
        bool Heading(string text) => Find<StackPanel>("Content").Children.OfType<TextBlock>().Any(t=>t.Text.Contains(text));
        bool Message(string text) => Find<StackPanel>("Content").Children.OfType<TextBox>().Any(t=>t.IsReadOnly && t.Text==text);
        async Task Click(string name) {
            var button=Find<Button>(name);
            if (button==null || !button.IsEnabled) throw new Exception("Missing work action "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0;!stack.IsEnabled && i<800;i++) await Task.Delay(25);
            var notice=Find<TextBlock>("Notice").Text;
            if (!stack.IsEnabled || !notice.StartsWith("Refresh to check")) throw new Exception(name+" failed. "+notice);
        }
        await Click("Refresh");
        switch (mode) {
            case "invite":
                var choices=Find<ComboBox>("Peer");
                choices.SelectedItem="studio";
                Snapshot(dialog,"work-invite",490,360);
                await Click("Invite");
                break;
            case "compare":
                await Click("Compare");
                Snapshot(dialog,"work-compare",490,453);
                goto case "code";
            case "code":
                Console.WriteLine("MATCH "+Find<TextBlock>("Code").Text);
                break;
            case "confirm":
                await Click("Confirm");
                break;
            case "request":
                Find<TextBox>("Text").Text=prompt;
                await Click("Send");
                Check(Heading("Awaiting review") && Message(prompt),"sent request is awaiting review");
                break;
            case "review":
                Check(Heading("Needs your review") && Message(prompt),"paired request needs local acceptance");
                Snapshot(dialog,"work-review",490,335);
                await Click("Accept");
                Check(Heading("Accepted"),"explicit user action accepts exactly one request");
                break;
            case "finish":
                Check(Heading("Accepted") && Message(prompt),"request and acceptance survived offline restart");
                Find<TextBox>("Reply").Text=reply;
                await Click("Start");
                Check(Heading("In progress") && Find<TextBox>("Reply").Text==reply,"Start preserves the pending reply");
                await Click("Finish");
                Check(Heading("Finished") && Message(reply),"reply committed with both sidecars offline");
                break;
            case "result":
                Check(Heading("Finished") && Message(prompt) && Message(reply),"fresh controller recovered result");
                Snapshot(dialog,"work-result",490,366);
                break;
            default: throw new Exception("Invalid work scenario");
        }
        string path=Path.ChangeExtension(prefs.ServicePath,".jobs");
        Check(File.Exists(path) && !File.ReadAllText(path).Contains(prompt) && chat.Engine==null,
            "work journal protected, no local engine");
        dialog.Close();
        chat.Window.Close();
    }
}
