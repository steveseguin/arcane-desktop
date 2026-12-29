using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal Window TestCheckWindow => checkWindow;
        // Same presentation, timer and live thread as invite-wait. Replace only
        // the mailbox so CI can exercise this path without connecting to Ninja.
        internal async Task<Window> TestPairedInbox(IPairedInbox inbox,string project=null,string task=null)
        {
            var ui=new AppPages(this);
            var page=new StackPanel();
            void Open() => ui.Show("Paired work",page);
            Open();
            var read=PairedWork(ui,inbox,page,new Dictionary<string,string>(),Open,()=>false,
                project==null ? null : new ProjectRequest(project,ProjectName(project),task),TimeSpan.FromMilliseconds(100));
            ui.LeaveAgents=null; // A failed assertion must never open a modal prompt.
            ui.Dialog.ShowActivated=false;
            ui.Dialog.Opacity=0;
            ui.Dialog.Show();
            try { await read(); return ui.Dialog; }
            catch { ui.Dialog.Close(); throw; }
        }
    }
}

internal static partial class Smoke
{
    sealed class OfflineInbox : IPairedInbox
    {
        public string Sender => "desk";
        public string Folder => "";
        public DateTime MailChanged {get;set;}
        internal volatile int Reads,Observations;
        internal volatile string Phase="pending";
        internal readonly TaskCompletionSource<bool> Answer=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal volatile bool Answering;
        internal object Request;
        internal int Sends;
        internal bool Finished;
        internal long Expires=DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds();
        public async Task<object> Work(object item,CancellationToken cancel,Action<string> progress=null)
        {
            object Decode(object value) => Json.Read(Json.Write(value));
            var action=Decode(item);
            string type=Json.Str(action,"type");
            if (type=="live") {
                Answering=true;
                using (cancel.Register(()=>Answer.TrySetCanceled())) await Answer.Task;
                progress("A complete answer");
                return Decode(new {status="done"});
            }
            if (type=="observe") Observations++;
            else if (type=="refresh") Reads++;
            else if (type=="send") { Request=action; Sends++; }
            else throw new InvalidOperationException();
            var peers=new List<object> { new {id=new string('a',32),peer="studio",model="local",phase="paired",
                online=true,live=true,expires=DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds()} };
            if (Phase!=null) peers.Add(new {id=new string('b',32),peer="editor",phase=Phase,
                expires=Expires,code=Phase=="pending" ? null : "1111 2222 3333 4444"});
            var jobs=new List<object>();
            if (Request!=null) jobs.Add(new {
                pair=Json.Str(Request,"pair"),peer="studio",job=new string('c',32),project=new string('d',32),
                localProject=Json.Str(Request,"localProject"),localRequest=Json.Str(Request,"localRequest"),
                prompt=Json.Str(Request,"text"),status=Finished ? "finished" : "accepted",ended=Finished,
                result=Finished ? "Use the east gate." : "",deadline=Expires,retainUntil=Expires
            });
            return Decode(new {applied=true,connected=true,available=Array.Empty<string>(),pairs=peers,jobs});
        }
    }

    static async Task PairedWorkTests()
    {
        const string first="Check the editor shortcut.";
        const string prior="Unrelated completed exchange\n";
        foreach (string correction in new[]{"No, I meant the keyboard shortcut.","Actually, show the diff.",
            "Correction, only this test.","Instead, explain the failure."}) {
            string prompt=ChatWindow.PairedVoicePrompt(correction,prior,first);
            Check(prompt.Contains(first) && prompt.EndsWith(correction) && !prompt.Contains(prior),
                "a spoken correction keeps only the interrupted question and corrected words");
        }
        Check(ChatWindow.PairedVoicePrompt("What time is it?",prior,first)=="What time is it?" &&
            ChatWindow.PairedVoicePrompt("New topic, explain recursion.",prior,null)=="New topic, explain recursion." &&
            ChatWindow.PairedVoicePrompt("What about tomorrow?",prior,null)==prior+"What about tomorrow?",
            "independent replacements and fresh topics leave stale context behind, ordinary follow-ups keep a complete exchange");
        Check(ChatWindow.PairedVoicePrompt("I meant the UI.",null,new string('a',1999))==null &&
            ChatWindow.PairedVoicePrompt(new string('a',2001),null,null)==null &&
            ChatWindow.PairedVoicePrompt(new string('b',2000),prior,null)?.Length==2000,
            "oversize corrections wait for review and a complete 2,000-character question fits by itself");
        await VoicePanelChecks();
        await CheckInPickerTests();
        var root=Directory.CreateDirectory(Path.GetFullPath("build/work-"+Guid.NewGuid().ToString("N"))).FullName;
        var prefs=new Preferences(Path.Combine(root,"prefs.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(root,"creations")
        };
        await SessionChecks(prefs);
        var chat=new ChatWindow(prefs);
        var inbox=new OfflineInbox();
        Window dialog=null;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        void Click(string name) {
            var button=Find<Button>(name);
            if (button?.IsEnabled!=true) throw new InvalidOperationException("Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Until(Func<bool> ready,string label) {
            for (int i=0;i<250;i++) {
                if (((DockPanel)dialog.Content).IsEnabled && ready()) { Check(true,label); return; }
                await Task.Delay(20);
            }
            throw new TimeoutException(label+" "+Find<TextBlock>("WorkNotice")?.Text);
        }
        try {
            Check(chat.TestAppSuspension()==11,"only the active Apps page receives Windows lock or suspend events");
            dialog=await chat.TestPairedInbox(inbox);
            var choice=Find<ComboBox>("WorkMode");
            choice.SelectedItem=choice.Items.OfType<ComboBoxItem>().Single(c=>(string)c.Tag=="live");
            Click("WorkSend");
            Find<TextBox>("WorkChatInput").Text="Hello";
            Click("WorkChatSend");
            await Until(()=>inbox.Answering,"a live answer can run while another invitation is pending");
            Check(Find<Button>("WorkMicrophone").Visibility==Visibility.Collapsed,
                "a typed paired answer does not display microphone controls");
            chat.SimulateWindowsEvent(0x02B1,7);
            Check(!inbox.Answer.Task.IsCompleted && inbox.Answering,
                "Windows lock leaves a typed paired question running");
            Click("WorkCheckIn");
            await Until(()=>inbox.Observations==1,"paired progress checks use the separate read-only path");
            Check(!inbox.Answer.Task.IsCompleted && inbox.Sends==0 && inbox.Reads==1 && chat.History.Count==0,
                "checking in neither interrupts a live turn nor sends a second request");
            chat.TestCheckWindow.Close();
            Click("AppsBack");
            inbox.Phase="compare";
            inbox.MailChanged=DateTime.UtcNow;
            bool Waiting() => Find<TextBlock>("WorkNotice")?.Text.StartsWith("Updates waiting")==true;
            await Until(Waiting,"waiting invitation does not interrupt a live reply");
            Check(inbox.Reads==1,"no refresh during a live reply");
            var draft=Find<TextBox>("WorkText");
            draft.Text="Local draft";
            inbox.Answer.SetResult(true);
            await Task.Delay(350);
            Check(inbox.Reads==1 && draft.Text=="Local draft" && draft==Find<TextBox>("WorkText"),
                "a pending update leaves the paired request editor untouched");
            draft.Clear();
            await Until(()=>Find<TextBlock>("WorkCode")!=null,"invitation updates automatically after returning from live chat");
            Click("WorkResume");
            Check(Find<TextBox>("WorkLiveText")?.Text=="A complete answer","refresh keeps the previous worker answer");
            Find<TextBox>("WorkChatInput").Text="Private follow-up";
            Click("AppsBack");
            inbox.Phase="confirming";
            inbox.Expires=DateTimeOffset.UtcNow.AddMilliseconds(500).ToUnixTimeMilliseconds();
            inbox.MailChanged=inbox.MailChanged.AddSeconds(1);
            await Until(()=>inbox.Reads>=3,"a parked live draft does not block invitation checks");
            inbox.Phase=null;
            await Until(()=>Find<TextBlock>("WorkCode")==null,"an invitation expires without new mail or a manual refresh");
            Click("WorkResume");
            Check(Find<TextBox>("WorkChatInput").Text=="Private follow-up" &&
                Find<TextBox>("WorkLiveText")?.Text=="A complete answer","the parked draft and answer survive expiry");
            dialog.Close();

            string south=chat.CreateWorkspace("Orchard South");
            chat.Prompt.Text="Draft B";
            string project=chat.CreateWorkspace("Orchard");
            chat.Prompt.Text="Draft A";
            chat.OpenCheckIn("/btw Orchard South");
            var progress=chat.TestCheckWindow;
            var switcher=(Button)LogicalTreeHelper.FindLogicalNode(progress,"CheckSwitch");
            for (int i=0;i<100 && !switcher.IsEnabled;i++) await Task.Delay(20);
            Check(switcher.IsEnabled && chat.ActiveProject.Id==project && chat.Prompt.Text=="Draft A",
                "asking about another project preserves the active conversation");
            switcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0;i<100 && progress.IsVisible;i++) await Task.Delay(20);
            Check(!progress.IsVisible && chat.ActiveProject.Id==south && chat.Prompt.Text=="Draft B","open the selected project from Check in");
            chat.OpenWorkspace(project);
            Check(chat.Prompt.Text=="Draft A","returning to a project restores the unsent draft");
            chat.Prompt.Text="This private draft stays here.";
            dialog=await chat.TestPairedInbox(inbox,project,new string('a',2001));
            var submit=Find<Button>("WorkSend");
            var recipient=Find<ComboBox>("WorkTo");
            Check(recipient.SelectedIndex==-1 && !submit.IsEnabled && inbox.Request==null,
                "delegating a project requires explicitly choosing a paired computer");
            recipient.SelectedIndex=0;
            draft=Find<TextBox>("WorkText");
            Check(draft.Text.Length==2001 && !submit.IsEnabled,"project requests disclose oversize text without clipping");
            draft.Text="Review only this text";
            Click("WorkSend");
            await Until(()=>inbox.Request!=null && Find<Button>("WorkStop")!=null,"reviewed project request is tracked after acceptance");
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(inbox.Sends==1 && Json.Str(inbox.Request,"text")==draft.Text && Json.Str(inbox.Request,"localProject")==project &&
                !Json.Write(inbox.Request).Contains("private draft") && chat.Prompt.Text=="This private draft stays here.",
                "one explicit send passes the reviewed text and preserves a separate draft");
            dialog.Close();
            chat.Window.Close();
            inbox.Finished=true;
            chat=new ChatWindow(prefs);
            dialog=await chat.TestPairedInbox(inbox);
            var other=chat.CreateWorkspace("Unrelated");
            Check(Find<Button>("WorkImport").IsEnabled && chat.ProjectName(project)=="Orchard" && project!=other,
                "a finished project job reopens for review after restart");
            Click("WorkImport");
            bool Saved(string status) => Find<StackPanel>("WorkContent").Children.OfType<TextBlock>()
                .Any(t=>t.Text.StartsWith(status));
            Check(!Find<Button>("WorkImport").IsEnabled && Saved("Added the reply to Orchard") && inbox.Sends==1,
                "explicit import targets only the original project and never resubmits the task");
            dialog.Close();
            chat.Window.Close();
            chat=new ChatWindow(prefs);
            dialog=await chat.TestPairedInbox(inbox);
            Click("WorkImport");
            Check(Saved("This reply is already in Orchard") && inbox.Sends==1,
                "reopening the same reply after another restart cannot duplicate the project source");
        } finally {
            inbox.Answer.TrySetCanceled();
            if (dialog?.IsLoaded==true) dialog.Close();
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }
}
