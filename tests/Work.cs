using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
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
        var chat=new ChatWindow(prefs);
        var dialog=chat.AppLibrary();
        var stack=(DockPanel)dialog.Content;
        T Control<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        async Task Press(string name) {
            Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0;!stack.IsEnabled && i<800;i++) await Task.Delay(25);
            if (!stack.IsEnabled) throw new Exception("Timeout "+name);
        }
        await Press("OpenAgents");
        Control<TextBox>("AgentFolder").Text=folder;
        Control<TextBox>("AgentNode").Text=node;
        Control<TextBox>("AgentAdapter").Text=adapter;
        if (mode.StartsWith("worker-") || mode=="invite") await Press("AgentPair");
        else {
            await Press("AgentConnect");
            Control<TextBox>("AgentMessage").Text="Unsent ordinary message";
            await Press("AgentWork");
        }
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
        Check(Find<StackPanel>("Content")?.IsEnabled==true,"open paired work from the same window");
        switch (mode) {
            case "invite":
                var choices=Find<ComboBox>("Peer");
                Check(choices?.Items.Contains("studio")==true,"studio is visible before inviting");
                choices.SelectedItem="studio";
                Snapshot(dialog,"work-invite",490,360);
                await Click("Invite");
                break;
            case "compare":
                await Click("Compare");
                Snapshot(dialog,"work-compare",490,474);
                goto case "code";
            case "code":
                Console.WriteLine("MATCH "+Find<TextBlock>("Code").Text);
                break;
            case "worker-code":
                Snapshot(dialog,"worker-code",490,476);
                goto case "code";
            case "worker-send":
                Check(Find<TextBlock>("Destination").Text.Contains("Automatic reply") &&
                    (string)Find<Button>("Send").Content=="Ask worker","model and action disclosed before sending");
                Find<TextBox>("Text").Text="What is two plus two? Answer briefly.";
                Snapshot(dialog,"worker-send",490,475);
                await Click("Send");
                break;
            case "worker-result":
                for (int i=0;i<8 && !Heading("Finished");i++) { await Task.Delay(200); await Click("Refresh"); }
                Check(Heading("Finished") && Heading("Reply from ") && Find<StackPanel>("Content").Children.OfType<TextBox>()
                    .Count(b=>b.IsReadOnly && b.Text.Length>0)==2,"one worker result after offline inference");
                Snapshot(dialog,"worker-result",490,460);
                break;
            case "confirm":
                await Click("Confirm");
                break;
            case "request":
                Find<TextBox>("Text").Text=prompt;
                await Click("Refresh");
                Check(Find<TextBox>("Text").Text==prompt && Find<Button>("Send").IsEnabled,
                    "request draft and intended computer survive refresh");
                Snapshot(dialog,"work-request",490,470);
                await Click("Send");
                Check(Heading("Awaiting review") && Message(prompt),"sent request is awaiting review");
                break;
            case "review":
                Check(Heading("Needs your review") && Message(prompt),"paired request needs local acceptance");
                Snapshot(dialog,"work-review",490,415);
                await Click("Accept");
                Check(Heading("Accepted"),"explicit user action accepts exactly one request");
                break;
            case "finish":
                Check(Heading("Accepted") && Message(prompt),"request and acceptance survived offline restart");
                Find<TextBox>("Reply").Text=reply;
                await Press("AgentMessages");
                Check(Control<TextBox>("AgentMessage").Text=="Unsent ordinary message","ordinary message preserved separately");
                await Press("AgentWork");
                Check(Find<TextBox>("Reply").Text==reply,"paired work draft survives changing tabs");
                Snapshot(dialog,"work-reply",490,531);
                await Click("Start");
                Check(Heading("In progress") && Find<TextBox>("Reply").Text==reply,"Start preserves the pending reply");
                await Click("Finish");
                Check(Heading("Finished") && Message(reply),"reply committed with both sidecars offline");
                break;
            case "result":
                Check(Heading("Finished") && Message(prompt) && Message(reply),"fresh controller recovered result");
                Snapshot(dialog,"work-result",490,431);
                break;
            case "followup":
                var sections=Find<StackPanel>("Content").Children.OfType<Expander>().ToArray();
                sections.First().IsExpanded=true;
                Find<TextBox>("Text").Text="Is the morning better?";
                await Click("Send");
                var past=Find<StackPanel>("Content").Children.OfType<Expander>().Last();
                Check(past.Header.ToString().StartsWith("Past requests") && !past.IsExpanded && Heading("Awaiting review"),
                    "active request takes priority over past work");
                past.IsExpanded=true;
                await Click("Refresh");
                past=Find<StackPanel>("Content").Children.OfType<Expander>().Last();
                Check(past.IsExpanded && ((StackPanel)past.Content).Children.OfType<TextBox>().Any(b=>b.Text==reply),
                    "past replies remain available and stay expanded on refresh");
                break;
            case "stop":
                await Click("Stop");
                Check(Heading("Stop requested"),"requester has asked the other PC to stop");
                break;
            case "writing":
                Check(Heading("Needs your review") && Message("Is the morning better?"),"second request reached the other PC");
                await Click("Accept");
                const string unsent="I can get there by nine.";
                Find<TextBox>("Reply").Text=unsent;
                await WorkWindow("stop",node,adapter,Path.Combine(Path.GetDirectoryName(folder),"desk"));
                for (int i=0;i<8 && !Heading("Stopped");i++) {
                    await Task.Delay(150);
                    await Click("Refresh");
                }
                Check(Heading("Stopped") && Find<Button>("Finish")==null && Find<TextBox>("Unsent")?.Text==unsent,
                    "a remote stop leaves the local reply available without a send action");
                await Press("AgentMessages");
                await Press("AgentWork");
                Check(Find<TextBox>("Unsent")?.Text==unsent,"unsent text stays local across tab changes");
                Snapshot(dialog,"work-stopped",490,548);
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
