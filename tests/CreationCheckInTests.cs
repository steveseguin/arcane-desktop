using ArcaneDesktop;
using System;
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
        internal void SetCheckBusy(CancellationTokenSource job) { cancel=job; }
    }
}

internal static partial class Smoke
{
    sealed class DelayedObservations : IPairedInbox
    {
        public string Sender => "desktop";
        public string Folder => "";
        public DateTime MailChanged => DateTime.UtcNow;
        internal volatile bool Waiting;
        internal string Project;
        internal readonly TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<object> Work(object request,CancellationToken token,Action<string> progress=null)
        {
            if (Json.Str(Json.Read(Json.Write(request)),"type")!="observe")
                throw new InvalidOperationException("Expected read-only observation");
            Waiting=true;
            using (token.Register(()=>Release.TrySetCanceled())) await Release.Task;
            return Json.Read(Json.Write(new {
                connected=true,
                pairs=new[] {
                    new {id="one",peer="studio",label="Studio",online=true},
                    new {id="two",peer="editor",label="",online=false}
                },
                jobs=new object[] {
                    new {pair="one",peer="studio",localProject=Project,status="running"},
                    new {pair="two",peer="editor",incoming=true,status="review"},
                    new {pair="two",peer="editor",incoming=true,status="finished",ended=true}
                }
            }));
        }
    }

    static async Task CheckInPickerTests()
    {
        var root=Directory.CreateDirectory(Path.GetFullPath("build/check-"+Guid.NewGuid().ToString("N"))).FullName;
        var prefs=new Preferences(Path.Combine(root,"prefs.txt"),@"Software\ArcaneNoInstallTest");
        var store=new ProjectStore(prefs);
        var chat=new ChatWindow(prefs);
        var inbox=new OfflineInbox();
        Window dialog=null;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        void Click(string name) {
            var button=Find<Button>(name);
            if (button?.IsEnabled!=true) throw new InvalidOperationException("Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Until(Func<bool> ready,string message) {
            for (int i=0;i<250;i++) {
                if (ready()) { Check(true,message); return; }
                await Task.Delay(20);
            }
            throw new TimeoutException(message);
        }
        try {
            string original=chat.CreateWorkspace("Home");
            chat.Prompt.Text="Keep this draft";
            chat.OpenCheckIn("/btw Cedar",inbox:inbox);
            dialog=chat.TestCheckWindow;
            dialog.Opacity=0;
            var box=Find<TextBox>("CheckQuestion");
            var answer=Find<TextBox>("CheckAnswer");
            var picker=Find<ComboBox>("CheckProjects");
            var open=Find<Button>("CheckSwitch");
            var review=Find<Button>("CheckDelegate");
            CheckIn.Project Picked() => picker.SelectedItem as CheckIn.Project;
            CheckIn.Project Row(string id) => picker.Items.OfType<CheckIn.Project>().FirstOrDefault(p=>p.Id==id);
            await Until(()=>inbox.Observations>0 && picker.Items.Count==2 && !open.IsEnabled,
                "an unknown project cannot be opened from Check in");
            var cedar=new NamedProject {Name="Cedar",Draft="New draft"};
            store.Save(cedar);
            Click("CheckAsk");
            await Until(()=>Row(cedar.Id)!=null,"refresh picks up a new project");
            Check(Picked()?.Id==cedar.Id && open.IsEnabled && answer.Text.Contains("Cedar"),
                "the first exact match updates the picker as well as the typed answer");
            var other=new NamedProject {Name="CEDAR"};
            store.Save(other);
            Click("CheckAsk");
            await Until(()=>Row(other.Id)!=null,"refresh sees a second copy of the project name");
            Check(Picked()==null && !open.IsEnabled && !review.IsEnabled && answer.Text.Contains("project picker"),
                "a typed project that becomes ambiguous loses both actions");
            store.Delete(other);
            Click("CheckAsk");
            await Until(()=>Picked()?.Id==cedar.Id && open.IsEnabled,"an unambiguous exact match is restored");
            cedar.Name="Birch";
            store.Save(cedar);
            Click("CheckAsk");
            await Until(()=>Row(cedar.Id)?.Name=="Birch","refresh sees the renamed project");
            Check(Picked()==null && !open.IsEnabled && !answer.Text.Contains("Birch"),
                "a typed query never follows the old project ID after a rename");

            picker.SelectedItem=Row(cedar.Id);
            cedar.Name="Cedar";
            store.Save(cedar);
            Click("CheckRefresh");
            await Until(()=>Picked()?.Name=="Cedar" && open.IsEnabled,"manual selection follows the same ID through a rename");
            picker.SelectedIndex=0;
            var duplicate=new NamedProject {Name="Cedar"};
            store.Save(duplicate);
            Click("CheckRefresh");
            await Until(()=>Row(duplicate.Id)!=null,"the picker refreshes while All projects is selected");
            Check(Picked()==null && Row(cedar.Id).ToString()!=Row(duplicate.Id).ToString(),
                "manual All stays unselected and duplicate names have distinct labels");
            picker.SelectedItem=Row(duplicate.Id);
            Check(Picked()?.Id==duplicate.Id && open.IsEnabled && !answer.Text.Contains("draft"),
                "a manual choice disambiguates two identical names");
            store.Delete(duplicate);
            Click("CheckRefresh");
            await Until(()=>Row(duplicate.Id)==null,"deleted project leaves the picker");
            Check(Picked()==null && !open.IsEnabled,"manual selection never falls back to another project with the same name");
            box.Text="/btw Cedar.";
            Check(Picked()?.Id==cedar.Id && open.IsEnabled && !review.IsEnabled,
                "typing /btw resolves a unique local match without waiting for Enter or offering delegation");
            var collision=new NamedProject {Name="cedar"};
            store.Save(collision);
            Click("CheckSwitch");
            await Until(()=>Row(collision.Id)!=null && !open.IsEnabled,"a duplicate added just before Open invalidates that action");
            Check(dialog.IsVisible && chat.ActiveProject.Id==original && chat.Prompt.Text=="Keep this draft",
                "a stale switch never changes the main project or draft");
            store.Delete(collision);
            Click("CheckRefresh");
            await Until(()=>Picked()?.Id==cedar.Id && open.IsEnabled,"manual refresh rechecks the original typed query");
            box.Text="Review this change";
            Check(review.IsEnabled,"a separate task draft can be reviewed with a selected project");
            store.Delete(cedar);
            var replacement=new NamedProject {Name="Cedar"};
            store.Save(replacement);
            Click("CheckDelegate");
            await Until(()=>Row(replacement.Id)!=null && !review.IsEnabled,"review rechecks the project ID after a replacement");
            Check(dialog.IsVisible && Picked()==null && box.Text=="Review this change" && inbox.Sends==0,
                "a replacement cannot inherit the draft or initiate a send");
            dialog.Close();

            using (var job=new CancellationTokenSource()) {
                chat.SetCheckBusy(job);
                var slow=new DelayedObservations {Project=replacement.Id};
                chat.OpenCheckIn(inbox:slow);
                dialog=chat.TestCheckWindow;
                dialog.Opacity=0;
                picker=Find<ComboBox>("CheckProjects");
                open=Find<Button>("CheckSwitch");
                box=Find<TextBox>("CheckQuestion");
                answer=Find<TextBox>("CheckAnswer");
                await Until(()=>slow.Waiting,"a read-only mailbox observation can stay pending");
                replacement.Name="Customer needs";
                store.Save(replacement);
                box.Text="/btw Customer needs";
                Click("CheckAsk");
                await Until(()=>Picked()?.Id==replacement.Id,"a slow mailbox cannot delay local project refresh");
                Check(!open.IsEnabled && !job.IsCancellationRequested && chat.Prompt.Text=="Keep this draft",
                    "checking another project while busy cannot switch or cancel the current turn");
                slow.Release.SetResult(true);
                await Until(()=>answer.Text.Contains("To Studio"),"a project named Customer needs keeps its outgoing job");
                Click("CheckNeeds");
                Check(answer.Text.Contains("From editor") && answer.Text.Contains("offline, last known") &&
                    !answer.Text.Contains("To Studio") && !answer.Text.Contains("Finished") &&
                    Find<Button>("CheckNeeds").Content.ToString().Contains("(1)"),
                    "Needs you counts only open incoming requests and labels offline state");
                Click("CheckActivity");
                Check(answer.Text.Contains("Finished") && answer.Text.Contains("To Studio") &&
                    answer.Text.Contains("From editor") && box.Text=="/btw Customer needs" &&
                    !job.IsCancellationRequested && chat.History.Count==0,
                    "All activity restores completed and outgoing work without consuming the query or chat");
                box.Text="/btw Customer needs.";
                chat.SetCheckBusy(null);
                await Until(()=>open.IsEnabled,"the selected project becomes available once generation is idle");
            }
            dialog.Close();
            var peerInput=new VoiceInput();
            peerInput.SetMuted(true);
            chat.Window.Opacity=0;
            chat.Window.ShowInTaskbar=false;
            chat.Window.Show();
            chat.OpenCheckIn("/btw Customer needs",owner:chat.Window,inbox:inbox,pairedMic:()=>peerInput);
            dialog=chat.TestCheckWindow;
            dialog.Opacity=0;
            var mic=Find<Button>("CheckVoice");
            var read=Find<Button>("CheckRead");
            var hint=Find<TextBlock>("CheckInfo");
            await Until(()=>hint.Text.Contains("muted") && Find<Button>("CheckAsk").IsEnabled,
                "a muted paired conversation still accepts typed progress checks");
            Click("CheckAsk");
            Check(!mic.IsEnabled && !read.IsEnabled && peerInput.Muted && inbox.Sends==0 &&
                Find<Button>("CheckSwitch").Visibility==Visibility.Collapsed && chat.Prompt.Text=="Keep this draft",
                "paired progress cannot start another audio stream, switch projects or send a draft");
            peerInput.SetMuted(false);
            Click("CheckActivity");
            Check(!mic.IsEnabled && !read.IsEnabled && hint.Text.Contains("Voice is open"),
                "resuming a paired microphone keeps the progress panel text-only");
            peerInput=null;
            Click("CheckActivity");
            Check(read.IsEnabled,"the progress panel releases its audio controls after paired voice ends");
            Check(CheckIn.Quiet("Wait!") && CheckIn.Quiet("Hang on, please.") && CheckIn.Quiet("Pause.") &&
                !CheckIn.Quiet("Wait for the test") && !CheckIn.Quiet("Pause the build"),
                "short interruption commands do not consume instructions for a task");
        } finally {
            chat.SetCheckBusy(null);
            chat.TestCheckWindow?.Close();
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }
}
