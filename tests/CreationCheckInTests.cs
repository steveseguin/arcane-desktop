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

    static void ComputerCheckIns()
    {
        var progress=new CheckIn {
            Projects=new[] {
                new CheckIn.Project { Id="orchard",Name="Orchard",Last="local private note" },
                new CheckIn.Project { Id="south",Name="Orchard South" }
            },
            Checked=DateTime.Now,
            Remote=Json.Read(Json.Write(new {
                connected=true,
                pairs=new object[] {
                    new {id="a",peer="desk",label="Studio",online=true},
                    new {id="b",peer="tablet",label="Travelling",online=false},
                    new {id="c",peer="east",label="Office",online=true},
                    new {id="d",peer="west",label="Office",online=false},
                    new {id="e",peer="stranger",label="Unverified",phase="invite",online=true}
                },
                jobs=new object[] {
                    new {pair="a",peer="desk",localProject="orchard",status="running",prompt="secret task",result="private result"},
                    new {pair="a",peer="desk",localProject="orchard",status="failed",ended=true},
                    new {pair="a",peer="desk",localProject="south",status="finished",ended=true},
                    new {pair="b",peer="tablet",incoming=true,status="review"},
                    new {pair="b",peer="tablet",localProject="orchard",status="accepted"},
                    new {pair="c",peer="east",status="failed",ended=true},
                    new {pair="old",peer="desk",status="stopped",ended=true}
                }
            }))
        };
        string Read(string q) => progress.Answer(q,"Local foreground",true);
        string machines=progress.Answer("List computers",null);
        Check(CheckIn.ListComputers("Please list peered computers.") && !CheckIn.Aside("Do not list peered computers.") &&
            !CheckIn.Aside("List paired computers in the mockup"),"peered is recognized only as a complete computer list request");
        Check(CheckIn.Aside("List paired computers.") && machines.Contains("Studio (desk)") && machines.Contains("1 open") &&
            machines.Contains("Travelling (tablet)") && machines.Contains("offline, last known") && !machines.Contains("Unverified"),
            "computer summaries include only verified peers and distinguish open jobs from completed ones");
        foreach (string q in new[]{"/btw Orchard on Studio","By the way, status on Orchard on desk?",
            "What is the progress on Orchard on Studio?","Any updates on Orchard on Studio?"}) {
            string answer=Read(q);
            Check(CheckIn.Aside(q) && answer.Contains("Studio") && answer.Contains("In progress") &&
                answer.Contains("Local mailbox checked") && !answer.Contains("Finished") && !answer.Contains("Accepted") &&
                !answer.Contains("Stopped") && !answer.Contains("private") && !answer.Contains("secret") &&
                !answer.Contains("foreground") && progress.Find(q)==null,"project and computer filtered by exact IDs for "+q);
        }
        string active=Read("What’s running on Studio?");
        Check(CheckIn.Aside("What's running on Studio?") && active.Contains("In progress") && !active.Contains("Finished") &&
            !active.Contains("Failed") && !active.Contains("Travelling") && !active.Contains("Stopped") && Read("Status on computer Studio").Contains("Finished"),
            "active view excludes finished jobs and retired pairings with the same peer name");
        const string question="By the way, what’s blocked on Orchard on Studio?";
        string blocked=Read(question);
        Check(CheckIn.Aside(question) && blocked.Contains("Failed") && !blocked.Contains("In progress") &&
            !blocked.Contains("Accepted") && !blocked.Contains("Travelling") && !blocked.Contains("Finished") &&
            Read("What is blocked on computer Travelling?").Contains("Needs your review") &&
            Read("What’s blocked on Orchard South on Studio?").Contains("No waiting"),
            "blocked questions separate failed, waiting and offline work from current and completed work");
        Check(progress.Answer("/btw Orchard","Now answering.",true,activeProject:"orchard").Contains("Now answering.") &&
            !progress.Answer("/btw Orchard","Now answering.",true,activeProject:"south").Contains("Now answering.") &&
            !progress.Answer("/btw Orchard on Studio","Now answering.",true,activeProject:"orchard").Contains("Now answering."),
            "only the active local project inherits foreground progress in a spoken summary");
        string needs=Read("What needs my attention on Travelling?");
        Check(CheckIn.Needs("What needs my attention on Travelling?") && needs.Contains("Needs your review") &&
            needs.Contains("offline, last known") && !needs.Contains("Accepted") && !needs.Contains("Studio"),
            "computer-scoped incoming view reports offline status without including outgoing work");
        Check(Read("Status on computer Office").Contains("Several computers") && Read("Status on computer east").Contains("Failed") &&
            Read("/btw Orchard on Stu").Contains("No paired computer") && Read("/btw Orch on Studio").Contains("No project") &&
            Read("What's running on Unverified").Contains("No paired computer") && !CheckIn.Aside("Computer science is fun.") &&
            !CheckIn.Aside("Explain what's running on Studio") && !CheckIn.Aside("Work on the build now"),
            "ambiguous computers, near names and ordinary speech never choose an unrelated machine");
        progress.Problem="Testing offline";
        Check(Read("Status on computer Studio")==progress.Problem && Read("List computers")==progress.Problem,
            "unavailable mailbox never reports previous computer activity as fresh");
    }

    static void ProactiveAttentionTests()
    {
        Check(CheckIn.FormatProactiveNotice(0,0)=="" &&
            CheckIn.FormatProactiveNotice(1,0)=="1 item needs your attention." &&
            CheckIn.FormatProactiveNotice(2,0)=="2 items need your attention." &&
            CheckIn.FormatProactiveNotice(0,1)=="1 conflict needs your attention." &&
            CheckIn.FormatProactiveNotice(2,1,"Orchard merge")=="2 items and 1 conflict need your attention: Orchard merge.",
            "proactive notice formatter produces concise singular/plural summaries");
        Check(CheckIn.ListFleet("Fleet status") && CheckIn.Aside("/btw fleet") &&
            CheckIn.Aside("How is the fleet doing?") && !CheckIn.Aside("Build a fleet of ships"),
            "fleet status queries match read-only phrases without swallowing ordinary prompts");
        var snapshot=new CheckIn {
            Projects=new[] { new CheckIn.Project { Id="orchard",Name="Orchard" } },
            Checked=DateTime.Now,
            Remote=Json.Read(Json.Write(new {
                connected=true,
                pairs=new[] { new {id="a",peer="studio",label="Studio",online=true} },
                jobs=new object[] {
                    new {pair="a",peer="studio",localProject="orchard",incoming=true,status="review"},
                    new {pair="a",peer="studio",localProject="orchard",incoming=true,status="finished",ended=true}
                }
            })),
            Fleet=new CheckIn.FleetSummary {
                Room="Fleet",
                OnlinePeers=3,
                NeedsAttention=1,
                Conflicts=1,
                Alerts=new[] { "Studio B70 merge conflict on Orchard" },
                Updated=DateTime.Now
            }
        };
        Check(snapshot.NeedCount==1 && snapshot.ConflictCount==1 && snapshot.NeedsAttentionCount==3 &&
            snapshot.OnlinePeerCount==3,"attention counts combine open incoming jobs, fleet needs and conflicts");
        string fleetAnswer=snapshot.Answer("Fleet status",null,true);
        Check(fleetAnswer.Contains("Fleet") && fleetAnswer.Contains("3 peers online") &&
            fleetAnswer.Contains("1 conflict") && fleetAnswer.Contains("Studio B70 merge conflict"),
            "fleet status query reports peers, conflicts, alerts and paired computers");
        string needsAnswer=snapshot.Answer("What needs my attention?",null,true);
        Check(needsAnswer.Contains("1 needs you") && needsAnswer.Contains("From Studio") &&
            !needsAnswer.Contains("No open incoming requests"),
            "attention query combines fleet alerts with incoming paired requests");
        var namedFleet=new CheckIn {
            Projects=new[] { new CheckIn.Project { Id="f1",Name="Fleet",Replies=2,Sources=1,Saved=DateTime.UtcNow } },
            Fleet=snapshot.Fleet
        };
        Check(namedFleet.Answer("/btw Fleet",null,true).Contains("2 saved replies"),
            "an exact local project named Fleet takes precedence over the generic fleet view");
        var tracker=new AttentionTracker();
        string first=tracker.FormatProactiveNotice(snapshot);
        Check(!string.IsNullOrEmpty(first) && first.Contains("2 items and 1 conflict") &&
            first.Contains("Studio B70 merge conflict") && tracker.NeedsAttentionCount==3,
            "proactive tracker emits a concise notice on the first alert");
        snapshot.Checked=DateTime.Now.AddSeconds(5);
        snapshot.Fleet.OnlinePeers=4;
        Check(tracker.FormatProactiveNotice(snapshot)==null,
            "repeated polls with only timestamp or peer count changes are deduplicated");
        snapshot.Fleet.Conflicts=2;
        string updated=tracker.FormatProactiveNotice(snapshot);
        Check(!string.IsNullOrEmpty(updated) && updated.Contains("2 conflicts") && tracker.NeedsAttentionCount==4,
            "an increased conflict count emits a fresh proactive notice");
        var clear=new CheckIn();
        Check(tracker.FormatProactiveNotice(clear)==null && tracker.NeedsAttentionCount==0,
            "clearing all alerts resets tracker counts without emitting a notice");
        string rearmed=tracker.FormatProactiveNotice(snapshot);
        Check(!string.IsNullOrEmpty(rearmed) && rearmed.Contains("2 conflicts"),
            "a new alert after clearing emits again cleanly");
    }

    static async Task SwitchBackByVoice()
    {
        string root=Directory.CreateDirectory(Path.GetFullPath("build/return-"+Guid.NewGuid().ToString("N"))).FullName;
        var prefs=new Preferences(Path.Combine(root,"prefs.txt"),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        var store=new ProjectStore(prefs);
        var none=CancellationToken.None;
        try {
            string home=chat.CreateWorkspace("First");
            chat.Prompt.Text="Draft at home";
            string second=chat.CreateWorkspace("Second");
            var other=new NamedProject {Name="First"};
            store.Save(other);
            Check(!(await chat.SwitchProjectByVoice("Switch to First.",none)).opened && chat.ActiveProject.Id==second,
                "voice switch cannot choose between two identically named projects");
            using (var job=new CancellationTokenSource()) {
                chat.SetCheckBusy(job);
                Check(!(await chat.SwitchProjectByVoice("Return to my previous project.",none)).opened &&
                    !job.IsCancellationRequested && chat.ActiveProject.Id==second,"a spoken return cannot cancel or replace a busy project");
                chat.SetCheckBusy(null);
            }
            Check(CheckIn.Aside("Return to the previous project.") && CheckIn.Switch("Go back to my previous project.") &&
                !CheckIn.Switch("Return to the previous project and send it.") &&
                (await chat.SwitchProjectByVoice("Switch back to the previous project.",none)).opened &&
                chat.ActiveProject.Id==home && chat.Prompt.Text=="Draft at home" && chat.History.Count==0,
                "voice return restores the previous ID and unsent draft despite a duplicate project name");
            Check(!(await chat.SwitchProjectByVoice("Switch to second",none)).opened && chat.Prompt.Text=="Draft at home",
                "a restored draft blocks further hands-free switching");
            chat.Prompt.Clear();
            store.Delete(store.Load(second));
            store.Save(new NamedProject {Name="Second"});
            Check(!(await chat.SwitchProjectByVoice("Return to previous project",none)).opened && chat.ActiveProject.Id==home,
                "a replacement with the previous project's name cannot inherit a spoken return");
            var result=await chat.SwitchProjectByVoice("Switch to Second.",none);
            Check(result.opened && chat.ActiveProject.Id!=second && chat.ActiveProject.Name=="Second",
                "a fresh explicit switch can open the new project by exact name");
        } finally {
            chat.SetCheckBusy(null);
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }

    static async Task CheckInPickerTests()
    {
        ComputerCheckIns();
        ProactiveAttentionTests();
        await SwitchBackByVoice();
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
            chat.OpenCheckIn("/btw Home");
            var resume=Find<Button>("CheckReturn");
            Check(Picked()?.Id==cedar.Id && answer.Text.Contains("Home") && resume.Visibility==Visibility.Visible &&
                !review.IsEnabled && !open.IsEnabled && !picker.IsEnabled && !box.IsEnabled &&
                box.Text=="Review this change" && inbox.Sends==0,
                "an external side question cannot overwrite or retarget a pending task draft");
            Click("CheckComputers");
            Check(box.Text=="Review this change" && !review.IsEnabled && Picked()?.Id==cedar.Id &&
                answer.Text.Contains("studio"),"the computers view keeps the current review attached to its original project");
            Click("CheckReturn");
            Check(Picked()?.Id==cedar.Id && review.IsEnabled && box.IsEnabled && box.Text=="Review this change" &&
                answer.Text.Contains("Cedar"),"returning to the draft restores the same task without sending it");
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
                Click("CheckComputers");
                Check(answer.Text.Contains("Studio") && answer.Text.Contains("editor") && !open.IsEnabled &&
                    !job.IsCancellationRequested && box.Text=="/btw Customer needs",
                    "computer check leaves the query, active task and project alone");
                box.Text="/btw Customer needs on Studio";
                Check(answer.Text.Contains("In progress") && !answer.Text.Contains("editor") && !open.IsEnabled &&
                    Picked()==null && !job.IsCancellationRequested,
                    "a scoped mailbox query never preselects a project action");
                box.Text="/btw Customer needs";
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
                chat.SetTargetLabel("Fleet");
                chat.SetFleetBadge(2,1,1);
                string quickFleet=await chat.QuickStatus("/btw fleet",slow,CancellationToken.None);
                string quickNeeds=await chat.QuickStatus("What needs my attention?",slow,CancellationToken.None);
                Check(quickFleet.Contains("Fleet") && quickFleet.Contains("2 peers online") && quickFleet.Contains("1 conflict") &&
                    quickNeeds.Contains("From editor") && quickNeeds.Contains("1 needs you") &&
                    !job.IsCancellationRequested && chat.Prompt.Text=="Keep this draft" && chat.History.Count==0,
                    "in-flight read-only /btw queries inspect local, paired and fleet status without disrupting an active turn");
                picker.SelectedIndex=0;
                box.Text="Draft task before selecting a project";
                chat.OpenCheckIn("/btw fleet");
                var busyResume=Find<Button>("CheckReturn");
                Check(box.Text=="Draft task before selecting a project" && busyResume.Visibility==Visibility.Visible &&
                    answer.Text.Contains("2 peers online") && !job.IsCancellationRequested,
                    "an external in-flight /btw preserves an unselected pending task draft");
                Click("CheckReturn");
                Check(box.Text=="Draft task before selecting a project" && busyResume.Visibility==Visibility.Collapsed &&
                    !job.IsCancellationRequested,"returning from an in-flight /btw restores the pending task draft intact");
                Click("CheckFleet");
                Check(answer.Text.Contains("2 peers online") && box.Text=="Draft task before selecting a project" &&
                    busyResume.Visibility==Visibility.Visible && !job.IsCancellationRequested,
                    "Fleet view button shows live fleet summary while preserving unfinished task draft and active turn");
                Click("CheckReturn");
                chat.Prompt.Text="/btw fleet";
                await chat.Send();
                Check(!job.IsCancellationRequested && chat.History.Count==0 && box.Text=="Draft task before selecting a project" &&
                    busyResume.Visibility==Visibility.Visible && answer.Text.Contains("2 peers online"),
                    "submitting /btw from the main composer while busy opens Check in without cancelling the active task or losing drafts");
                Click("CheckReturn");
                chat.Prompt.Text="Keep this draft";
                chat.SetFleetBadge(0,0,0);
                chat.SetTargetLabel("");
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

            // #7: Check in panel must only reuse an open dialog for the same chat context.
            dialog.Close();
            var workerA=new object();
            var workerB=new object();
            chat.OpenCheckIn("/btw Home",owner:chat.Window,inbox:inbox,live:()=>"Worker Alpha running",context:workerA);
            var dialogA=chat.TestCheckWindow;
            dialog=dialogA;
            dialogA.Opacity=0;
            await Until(()=>Find<TextBlock>("CheckStatus").Text.Contains("Worker Alpha running"),
                "paired Check in binds to worker A's live progress");
            Check(Find<Button>("CheckSwitch").Visibility==Visibility.Collapsed,
                "paired worker A Check in hides local project switching");
            chat.OpenCheckIn("/btw Customer needs",owner:chat.Window,inbox:inbox,live:()=>"Worker Alpha running",context:workerA);
            Check(ReferenceEquals(dialogA,chat.TestCheckWindow) && Find<TextBox>("CheckQuestion").Text=="/btw Customer needs",
                "re-opening Check in for the same worker A context reuses the existing panel");
            chat.OpenCheckIn("/btw Home",owner:chat.Window,inbox:inbox,live:()=>"Worker Beta waiting",context:workerB);
            var dialogB=chat.TestCheckWindow;
            dialog=dialogB;
            dialogB.Opacity=0;
            await Until(()=>Find<TextBlock>("CheckStatus").Text.Contains("Worker Beta waiting"),
                "switching to worker B replaces worker A's Check in panel with worker B's live progress");
            Check(!ReferenceEquals(dialogA,dialogB) && !dialogA.IsVisible &&
                !Find<TextBlock>("CheckStatus").Text.Contains("Worker Alpha running"),
                "worker B Check in never reuses worker A's stale window or progress callback");
            chat.CloseCheckInForContext(workerA);
            Check(ReferenceEquals(dialogB,chat.TestCheckWindow) && dialogB.IsVisible,
                "closing worker A never closes worker B's active Check in panel");
            chat.OpenCheckIn("/btw Home",owner:chat.Window,inbox:inbox,live:()=>"Worker Alpha resumed",context:workerA);
            var dialogA2=chat.TestCheckWindow;
            dialog=dialogA2;
            dialogA2.Opacity=0;
            await Until(()=>Find<TextBlock>("CheckStatus").Text.Contains("Worker Alpha resumed"),
                "returning to worker A rebinds Check in back to worker A");
            Check(!ReferenceEquals(dialogB,dialogA2) && !dialogB.IsVisible,
                "returning to worker A closes worker B's panel");
            chat.OpenCheckIn("/btw Home",inbox:inbox);
            var localDialog=chat.TestCheckWindow;
            dialog=localDialog;
            localDialog.Opacity=0;
            await Until(()=>Find<Button>("CheckSwitch").Visibility==Visibility.Visible &&
                !Find<TextBlock>("CheckStatus").Text.Contains("Worker Alpha"),
                "switching from paired worker to local Check in replaces the paired panel and restores local controls");
            chat.OpenCheckIn("/btw Customer needs",inbox:inbox);
            Check(ReferenceEquals(localDialog,chat.TestCheckWindow),
                "re-opening local Check in reuses the local panel");
            chat.OpenCheckIn("/btw Home",owner:chat.Window,inbox:inbox,live:()=>"Worker Beta final",context:workerB);
            dialog=chat.TestCheckWindow;
            dialog.Opacity=0;
            await Until(()=>Find<TextBlock>("CheckStatus").Text.Contains("Worker Beta final"),
                "switching from local back to paired worker B replaces the local panel");
            chat.CloseCheckInForContext(workerB);
            Check(chat.TestCheckWindow==null,"closing the active worker context closes its bound Check in panel");
        } finally {
            chat.SetCheckBusy(null);
            chat.TestCheckWindow?.Close();
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }
}
