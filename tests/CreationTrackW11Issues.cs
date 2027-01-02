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
    sealed class TwoWorkerInbox : IPairedInbox
    {
        public string Sender => "desk";
        public string Folder => "";
        public DateTime MailChanged => DateTime.UtcNow;
        internal int Observations, Sends;
        internal readonly string PairA = new string('1', 32);
        internal readonly string PairB = new string('2', 32);

        public Task<object> Work(object item, CancellationToken cancel, Action<string> progress = null)
        {
            object Decode(object value) => Json.Read(Json.Write(value));
            var action = Decode(item);
            string type = Json.Str(action, "type");
            if (type == "observe") Observations++;
            else if (type == "send") Sends++;
            else if (type != "refresh") throw new InvalidOperationException("Unexpected inbox action: " + type);
            long expires = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
            return Task.FromResult(Decode(new {
                connected = true,
                available = Array.Empty<string>(),
                pairs = new object[] {
                    new { id = PairA, peer = "alpha", label = "Alpha", model = "local-a", phase = "paired", online = true, live = true, expires },
                    new { id = PairB, peer = "beta", label = "Beta", model = "local-b", phase = "paired", online = true, live = true, expires }
                },
                jobs = Array.Empty<object>()
            }));
        }
    }

    sealed class CountingInbox : IPairedInbox
    {
        public string Sender => "desk";
        public string Folder => "";
        public DateTime MailChanged => DateTime.UtcNow;
        internal int Observations, Sends;
        internal readonly string Tag;
        internal CountingInbox(string tag) { Tag = tag; }

        public Task<object> Work(object item, CancellationToken cancel, Action<string> progress = null)
        {
            object Decode(object value) => Json.Read(Json.Write(value));
            var action = Decode(item);
            string type = Json.Str(action, "type");
            if (type != "observe") { Sends++; throw new InvalidOperationException("Expected observe, got " + type); }
            Observations++;
            return Task.FromResult(Decode(new {
                connected = true,
                pairs = new object[] {
                    new { id = "p1", peer = Tag, label = Tag, online = true }
                },
                jobs = Array.Empty<object>()
            }));
        }
    }

    static async Task CheckTrackW11Issues()
    {
        CheckTrackW11Issue5VoicePhotoHints();
        await CheckTrackW11Issue6PickerRefresh();
        await CheckTrackW11Issue7CheckInContext();
        await CheckTrackW11CatalogAndRealtimePolish();
    }

    static void CheckTrackW11Issue5VoicePhotoHints()
    {
        const string share = "http://127.0.0.1:8001";
        const string subject = "your words and this photo";
        int legacyMatches = 0;
        int branchMatches = 0;
        int comboCount = 0;
        bool[] bools = { false, true };
        foreach (bool whisperReady in bools)
        foreach (bool selectedReady in bools)
        foreach (bool hasInput in bools)
        foreach (bool hasOutput in bools) {
            comboCount++;
            // When Cohere is not selected, RecordingReady equals Whisper.Ready.
            bool recordingReady = whisperReady;
            string actual = ChatWindow.VoiceSetupHint(
                talk: true, needsModel: false, ready: selectedReady, mic: hasInput,
                recordingReady: recordingReady, subject: subject, share: share,
                hasServer: true, savedEnabled: false, hasOutput: hasOutput);

            string legacyExpected = !whisperReady ? "Whisper" :
                !selectedReady ? "microphone model" :
                !hasInput ? "microphone" :
                !hasOutput ? "speakers" : share;
            if (actual.Contains(legacyExpected)) legacyMatches++;

            string expectedFragment = !hasInput && recordingReady ? "transcribe a recording" :
                !selectedReady ? "Install or choose a microphone model in Speech settings." :
                !hasInput ? "Connect a microphone and reopen Voice." :
                !hasOutput ? "Connect speakers or headphones for voice chat." :
                "Pause to send " + subject + " to " + share + ".";
            bool ok = actual.Contains(expectedFragment);
            // The no-ready-model + mic message must not assume Whisper is required.
            if (hasInput && !selectedReady)
                ok = ok && actual.IndexOf("Whisper", StringComparison.OrdinalIgnoreCase) < 0;
            // Remote server photo voice hint keeps audio local statement intact.
            if (hasInput && selectedReady && hasOutput)
                ok = ok && actual.Contains("Microphone audio stays on this PC.");
            if (ok) branchMatches++;
            Check(ok, "W11 #5 matrix combo (whisper=" + whisperReady + ", selected=" + selectedReady +
                ", mic=" + hasInput + ", out=" + hasOutput + ")");
        }
        Check(comboCount == 16 && branchMatches == 16,
            "W11 #5 all 16/16 voice readiness combinations match VoiceSetupHint");
        Check(legacyMatches == 8,
            "W11 #5 legacy Whisper-first expectation only matched 8/16 combinations (got " + legacyMatches + "/16)");

        // Distinct Cohere-selected-missing while Whisper is ready: must use RecordingReady, not Whisper.Ready.
        string cohereMissing = ChatWindow.VoiceSetupHint(
            true, false, ready: false, mic: false, recordingReady: false,
            subject: subject, share: share, hasServer: true, savedEnabled: false, hasOutput: true);
        Check(cohereMissing == "Install or choose a microphone model in Speech settings." &&
            cohereMissing.IndexOf("Whisper", StringComparison.OrdinalIgnoreCase) < 0,
            "W11 #5 selected missing recognizer with no active recording pack avoids Whisper-only copy");

        // Whisper-only no-mic supports recording import even when selected recognizer is not ready.
        string whisperOnlyNoMic = ChatWindow.VoiceSetupHint(
            true, false, ready: false, mic: false, recordingReady: true,
            subject: subject, share: share, hasServer: true, savedEnabled: false, hasOutput: true);
        Check(whisperOnlyNoMic.Contains("transcribe a recording") && whisperOnlyNoMic.Contains("review the draft"),
            "W11 #5 Whisper-only no-mic offers recording import draft review");

        // Live ASR ready without Whisper/Cohere recording pack and without mic.
        string liveAsrNoMic = ChatWindow.VoiceSetupHint(
            true, false, ready: true, mic: false, recordingReady: false,
            subject: subject, share: share, hasServer: true, savedEnabled: false, hasOutput: true);
        Check(liveAsrNoMic.Contains("Connect a microphone and reopen Voice.") &&
            liveAsrNoMic.Contains("Whisper Small or select Cohere"),
            "W11 #5 live ASR ready without mic guides microphone connection and optional import packs");

        // needsModel branches and dictate-only (!talk) branch.
        Check(ChatWindow.VoiceSetupHint(true, true, false, false, true, subject, share, false, false, true)
                .Contains("Open a recording to make a draft") &&
            ChatWindow.VoiceSetupHint(true, true, true, true, false, subject, share, false, false, true)
                .Contains("Choose a model to talk with") &&
            ChatWindow.VoiceSetupHint(true, true, false, true, false, subject, share, false, false, true)
                .Contains("Choose a model for chat.") &&
            ChatWindow.VoiceSetupHint(false, false, true, true, true, subject, share, false, false, true)
                .Contains("Nothing is sent."),
            "W11 #5 needs-model and dictate-only voice hints remain intact");
    }

    static async Task CheckTrackW11Issue6PickerRefresh()
    {
        var root = Directory.CreateDirectory(Path.GetFullPath("build/w11-issue6-" + Guid.NewGuid().ToString("N"))).FullName;
        var prefs = new Preferences(Path.Combine(root, "prefs.txt"), @"Software\ArcaneNoInstallTest");
        var store = new ProjectStore(prefs);
        var chat = new ChatWindow(prefs);
        var inbox = new OfflineInbox();
        Window dialog = null;
        T Find<T>(string name) where T : FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog, name);
        void Click(string name) {
            var button = Find<Button>(name);
            if (button?.IsEnabled != true) throw new InvalidOperationException("Unavailable " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Until(Func<bool> ready, string message) {
            for (int i = 0; i < 250; i++) {
                if (ready()) { Check(true, message); return; }
                await Task.Delay(20);
            }
            throw new TimeoutException(message);
        }
        async Task WaitRefreshIdle() {
            for (int i = 0; i < 250; i++) {
                if (Find<Button>("CheckRefresh")?.IsEnabled == true) return;
                await Task.Delay(20);
            }
            throw new TimeoutException("CheckRefresh stayed disabled");
        }
        try {
            string homeId = chat.CreateWorkspace("Home");
            chat.Prompt.Text = "Preserve local draft";
            chat.OpenCheckIn("/btw Maple", inbox: inbox);
            dialog = chat.TestCheckWindow;
            dialog.Opacity = 0;
            var box = Find<TextBox>("CheckQuestion");
            var answer = Find<TextBox>("CheckAnswer");
            var picker = Find<ComboBox>("CheckProjects");
            var open = Find<Button>("CheckSwitch");
            var review = Find<Button>("CheckDelegate");
            CheckIn.Project Picked() => picker.SelectedItem as CheckIn.Project;
            CheckIn.Project Row(string id) => picker.Items.OfType<CheckIn.Project>().FirstOrDefault(p => p.Id == id);

            await Until(() => inbox.Observations > 0 && picker.Items.Count == 2 && !open.IsEnabled &&
                Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 initial unknown typed query stays on All");

            // 1. New named match
            var maple = new NamedProject { Name = "Maple", Draft = "Maple notes" };
            store.Save(maple);
            Click("CheckAsk");
            await Until(() => Row(maple.Id) != null && Picked()?.Id == maple.Id && open.IsEnabled &&
                answer.Text.Contains("Maple") && Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 1: new named match updates picker and enables Open");

            // 7. Unchanged typed selection stays selected on refresh
            Click("CheckRefresh");
            await Task.Delay(80);
            await WaitRefreshIdle();
            Check(Picked()?.Id == maple.Id && open.IsEnabled && answer.Text.Contains("Maple"),
                "W11 #6 scenario 7: unchanged typed selection remains selected across refresh");

            // 2. Duplicate introduced -> clears to All
            var mapleDup = new NamedProject { Name = "MAPLE" };
            store.Save(mapleDup);
            Click("CheckAsk");
            await Until(() => Row(mapleDup.Id) != null && Picked() == null && !open.IsEnabled && !review.IsEnabled &&
                answer.Text.Contains("project picker") && Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 2: duplicate introduced clears typed match to All and disables actions");

            // 8. Ambiguity resolves -> re-selects unique project
            store.Delete(mapleDup);
            Click("CheckAsk");
            await Until(() => Row(mapleDup.Id) == null && Picked()?.Id == maple.Id && open.IsEnabled &&
                Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 8: resolving duplicate ambiguity re-selects the unique typed match");

            // 3. Selected matching project renamed -> does not silently follow renamed project
            await Task.Delay(25);
            maple.Name = "Pine";
            store.Save(maple);
            Click("CheckAsk");
            await Until(() => Row(maple.Id)?.Name == "Pine" && Picked() == null && !open.IsEnabled &&
                !answer.Text.Contains("Pine") && Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 3: renamed project no longer follows old ID for typed query");

            // 4. Manual selection through rename -> follows ID
            picker.SelectedItem = Row(maple.Id);
            Check(Picked()?.Id == maple.Id && open.IsEnabled,
                "W11 #6 scenario 4 setup: manual selection binds to Pine ID");
            await Task.Delay(25);
            maple.Name = "Maple";
            store.Save(maple);
            Click("CheckRefresh");
            await Until(() => Picked()?.Id == maple.Id && Picked()?.Name == "Maple" && open.IsEnabled &&
                Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 4: manual selection follows the same ID through rename");

            // 5. Manual All stays unselected even as duplicates appear
            picker.SelectedIndex = 0;
            var mapleDup2 = new NamedProject { Name = "Maple" };
            store.Save(mapleDup2);
            Click("CheckRefresh");
            await Until(() => Row(mapleDup2.Id) != null && Picked() == null && !open.IsEnabled &&
                Row(maple.Id).ToString() != Row(mapleDup2.Id).ToString() && Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 5: manual All stays unselected with distinct duplicate labels");

            // 10. Manual selection among duplicates follows chosen ID across refresh
            picker.SelectedItem = Row(mapleDup2.Id);
            Check(Picked()?.Id == mapleDup2.Id && open.IsEnabled && !answer.Text.Contains("draft"),
                "W11 #6 scenario 10 setup: manual choice selects one duplicate ID");
            var unrelated = new NamedProject { Name = "Spruce" };
            store.Save(unrelated);
            Click("CheckRefresh");
            await Until(() => Row(unrelated.Id) != null && Picked()?.Id == mapleDup2.Id && open.IsEnabled &&
                Row(maple.Id).ToString() != Row(mapleDup2.Id).ToString() && Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 10: manual selection among duplicates keeps the chosen ID across refresh");

            // 6. Manual deletion -> clears to All, never falls back to sibling with same name
            store.Delete(mapleDup2);
            Click("CheckRefresh");
            await Until(() => Row(mapleDup2.Id) == null && Picked() == null && !open.IsEnabled &&
                Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 6: deleting manually selected duplicate clears to All without fallback");

            // 9. General status stays on All even across project additions
            box.Text = "What is the status?";
            Click("CheckAsk");
            await WaitRefreshIdle();
            var willow = new NamedProject { Name = "Willow" };
            store.Save(willow);
            Click("CheckRefresh");
            await Until(() => Row(willow.Id) != null && Picked() == null && !open.IsEnabled &&
                !answer.Text.Contains("No project matches") && Find<Button>("CheckRefresh").IsEnabled,
                "W11 #6 scenario 9: general status query stays on All across refresh");

            // Verify open/switch guard and zero sends
            box.Text = "/btw Maple";
            await Until(() => Picked()?.Id == maple.Id && open.IsEnabled,
                "W11 #6 pre-guard unique Maple selected");
            var mapleRace = new NamedProject { Name = "maple" };
            store.Save(mapleRace);
            Click("CheckSwitch");
            await Until(() => Row(mapleRace.Id) != null && Picked() == null && !open.IsEnabled,
                "W11 #6 open guard blocks switching when duplicate appears");
            Check(dialog.IsVisible && chat.ActiveProject.Id == homeId && chat.Prompt.Text == "Preserve local draft" && inbox.Sends == 0,
                "W11 #6 open guard leaves active project, draft, and paired sends untouched");
            dialog.Close();

            // Verify refresh cancellation cleanly closes while mailbox read is pending
            var slow = new DelayedObservations { Project = maple.Id };
            chat.OpenCheckIn("/btw Maple", inbox: slow);
            dialog = chat.TestCheckWindow;
            dialog.Opacity = 0;
            await Until(() => slow.Waiting, "W11 #6 delayed observation entered");
            dialog.Close();
            Check(chat.TestCheckWindow == null && chat.ActiveProject.Id == homeId && chat.Prompt.Text == "Preserve local draft",
                "W11 #6 closing dialog cancels pending refresh cleanly");
            slow.Release.TrySetCanceled();
        } finally {
            chat.TestCheckWindow?.Close();
            chat.Window.Close();
            Directory.Delete(root, true);
        }
    }

    static async Task CheckTrackW11Issue7CheckInContext()
    {
        var root = Directory.CreateDirectory(Path.GetFullPath("build/w11-issue7-" + Guid.NewGuid().ToString("N"))).FullName;
        var prefs = new Preferences(Path.Combine(root, "prefs.txt"), @"Software\ArcaneNoInstallTest");
        var chat = new ChatWindow(prefs);
        var inboxA = new CountingInbox("alpha");
        var inboxB = new CountingInbox("beta");
        var twoWorkers = new TwoWorkerInbox();
        Window dialog = null;
        T Find<T>(string name) where T : FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog, name);
        void Click(string name) {
            var button = Find<Button>(name);
            if (button?.IsEnabled != true) throw new InvalidOperationException("Unavailable " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Until(Func<bool> ready, string message) {
            for (int i = 0; i < 250; i++) {
                if (ready()) { Check(true, message); return; }
                await Task.Delay(20);
            }
            throw new TimeoutException(message);
        }
        try {
            chat.Window.Opacity = 0;
            chat.Window.ShowInTaskbar = false;
            chat.Window.Show();
            var workerA = new object();
            var workerB = new object();
            int pollsA = 0, pollsB = 0;
            var mutedA = new VoiceInput();
            mutedA.SetMuted(true);

            // 1. Worker A open with live progress, muted mic, and draft
            chat.OpenCheckIn("", owner: chat.Window, inbox: inboxA,
                live: () => { pollsA++; return "Alpha live 42 chars"; },
                pairedMic: () => mutedA, context: workerA);
            var dialogA = chat.TestCheckWindow;
            dialog = dialogA;
            dialogA.Opacity = 0;
            await Until(() => Find<TextBlock>("CheckStatus").Text.Contains("Alpha live 42 chars") && inboxA.Observations > 0,
                "W11 #7 worker A opens with A progress and A inbox");
            Check(Find<Button>("CheckSwitch").Visibility == Visibility.Collapsed &&
                Find<Button>("CheckDelegate").Visibility == Visibility.Collapsed &&
                Find<TextBlock>("CheckInfo").Text.Contains("muted"),
                "W11 #7 worker A hides local project actions and binds A's muted mic");
            Find<TextBox>("CheckQuestion").Text = "Draft meant only for Alpha";

            // 3a. Same-context re-open reuses worker A's panel in place (paired mode is read-only).
            chat.OpenCheckIn("/btw Home", owner: chat.Window, inbox: inboxA,
                live: () => { pollsA++; return "Alpha live 42 chars"; },
                pairedMic: () => mutedA, context: workerA);
            Check(ReferenceEquals(dialogA, chat.TestCheckWindow) &&
                Find<TextBox>("CheckQuestion").Text == "/btw Home",
                "W11 #7 same-context re-open reuses worker A panel in place");
            Find<TextBox>("CheckQuestion").Text = "Draft meant only for Alpha";

            // 1b. Worker A -> Worker B closes A, shows B, rebinds inbox/mic, does not leak A's draft
            int pollsAAtSwitch = pollsA;
            int obsBAtSwitch = inboxB.Observations;
            chat.OpenCheckIn("", owner: chat.Window, inbox: inboxB,
                live: () => { pollsB++; return "Beta live 7 chars"; },
                pairedMic: () => null, context: workerB);
            var dialogB = chat.TestCheckWindow;
            dialog = dialogB;
            dialogB.Opacity = 0;
            await Until(() => Find<TextBlock>("CheckStatus").Text.Contains("Beta live 7 chars") &&
                inboxB.Observations > obsBAtSwitch,
                "W11 #7 switching A->B displays B's progress and observes B's inbox");
            Check(!ReferenceEquals(dialogA, dialogB) && !dialogA.IsVisible &&
                !Find<TextBlock>("CheckStatus").Text.Contains("Alpha") &&
                Find<TextBox>("CheckQuestion").Text == "" &&
                Find<Button>("CheckSwitch").Visibility == Visibility.Collapsed &&
                Find<Button>("CheckDelegate").Visibility == Visibility.Collapsed &&
                Find<Button>("CheckRead").IsEnabled,
                "W11 #7 switching A->B leaks neither A's draft, A's status, nor A's muted mic");
            Find<TextBox>("CheckQuestion").Text = "Draft meant only for Beta";
            int pollsAAfterSwitch = pollsA;
            Click("CheckRefresh");
            await Task.Delay(50);
            Check(pollsA == pollsAAfterSwitch && pollsA >= pollsAAtSwitch && pollsB > 0,
                "W11 #7 worker A callback stops being polled once worker B is active");

            // 6. CloseCheckInForContext ignores null and non-matching worker A
            chat.CloseCheckInForContext(null);
            chat.CloseCheckInForContext(workerA);
            Check(ReferenceEquals(dialogB, chat.TestCheckWindow) && dialogB.IsVisible,
                "W11 #7 closing null or inactive worker A does not close worker B's panel");

            // 2. Returning B -> A closes B, shows A, does not leak B's draft
            chat.OpenCheckIn("", owner: chat.Window, inbox: inboxA,
                live: () => { pollsA++; return "Alpha resumed"; },
                pairedMic: () => null, context: workerA);
            var dialogA2 = chat.TestCheckWindow;
            dialog = dialogA2;
            dialogA2.Opacity = 0;
            await Until(() => Find<TextBlock>("CheckStatus").Text.Contains("Alpha resumed"),
                "W11 #7 returning B->A shows A's resumed progress");
            Check(!ReferenceEquals(dialogB, dialogA2) && !dialogB.IsVisible &&
                Find<TextBox>("CheckQuestion").Text == "" &&
                !Find<TextBlock>("CheckStatus").Text.Contains("Beta"),
                "W11 #7 returning B->A closes B and does not leak B's draft or status");

            // 5. Paired -> Local restores local project controls and clears paired progress
            chat.OpenCheckIn("", inbox: inboxA);
            var localDialog = chat.TestCheckWindow;
            dialog = localDialog;
            localDialog.Opacity = 0;
            await Until(() => Find<Button>("CheckSwitch").Visibility == Visibility.Visible &&
                Find<Button>("CheckDelegate").Visibility == Visibility.Visible &&
                !Find<TextBlock>("CheckStatus").Text.Contains("Alpha"),
                "W11 #7 paired->local closes paired panel and restores local actions");
            Check(!dialogA2.IsVisible && !ReferenceEquals(dialogA2, localDialog),
                "W11 #7 paired->local creates a fresh local window");

            // 3b. Local -> Local reuses the local panel and preserves a local task draft on /btw.
            Find<TextBox>("CheckQuestion").Text = "Local task draft";
            chat.OpenCheckIn("/btw Home", inbox: inboxA);
            Check(ReferenceEquals(localDialog, chat.TestCheckWindow) &&
                Find<TextBox>("CheckQuestion").Text == "Local task draft" &&
                Find<Button>("CheckReturn").Visibility == Visibility.Visible,
                "W11 #7 local->local reuses the same local Check in panel and preserves local draft");

            // 4. Local -> Paired hides local project controls again
            chat.OpenCheckIn("", owner: chat.Window, inbox: inboxB,
                live: () => "Beta after local", context: workerB);
            var dialogB2 = chat.TestCheckWindow;
            dialog = dialogB2;
            dialogB2.Opacity = 0;
            await Until(() => Find<TextBlock>("CheckStatus").Text.Contains("Beta after local") &&
                Find<Button>("CheckSwitch").Visibility == Visibility.Collapsed &&
                Find<Button>("CheckDelegate").Visibility == Visibility.Collapsed,
                "W11 #7 local->paired closes local panel and hides local actions");
            Check(!localDialog.IsVisible, "W11 #7 local->paired closes previous local dialog");
            chat.CloseCheckInForContext(workerB);
            Check(chat.TestCheckWindow == null, "W11 #7 CloseCheckInForContext closes active worker B panel");

            // 7. End-to-end WorkerChat + PageLeaving with two paired workers (zero network/speech)
            var agentsDialog = await chat.TestPairedInbox(twoWorkers);
            try {
                dialog = agentsDialog;
                var to = Find<ComboBox>("WorkTo");
                to.SelectedIndex = 0;
                var mode = Find<ComboBox>("WorkMode");
                mode.SelectedItem = mode.Items.OfType<ComboBoxItem>().Single(c => (string)c.Tag == "live");
                Click("WorkSend");
                await Until(() => Find<Button>("WorkCheckIn") != null && Find<TextBlock>("WorkIdentity").Text.Contains("Alpha"),
                    "W11 #7 real WorkerChat opens Alpha");
                Click("WorkCheckIn");
                var alphaCheck = chat.TestCheckWindow;
                dialog = alphaCheck;
                alphaCheck.Opacity = 0;
                await Until(() => Find<TextBlock>("CheckStatus").Text.Contains("Alpha (alpha) has no live reply in progress."),
                    "W11 #7 Alpha Check in displays Alpha progress");
                Find<TextBox>("CheckQuestion").Text = "Alpha secret draft";
                dialog = agentsDialog;
                Click("AppsBack");
                Check(!alphaCheck.IsVisible && chat.TestCheckWindow == null,
                    "W11 #7 leaving Alpha closes Alpha's floating Check in panel via PageLeaving");

                to = Find<ComboBox>("WorkTo");
                to.SelectedIndex = 1;
                mode = Find<ComboBox>("WorkMode");
                mode.SelectedItem = mode.Items.OfType<ComboBoxItem>().Single(c => (string)c.Tag == "live");
                Click("WorkSend");
                await Until(() => Find<Button>("WorkCheckIn") != null && Find<TextBlock>("WorkIdentity").Text.Contains("Beta"),
                    "W11 #7 real WorkerChat opens Beta");
                Click("WorkCheckIn");
                var betaCheck = chat.TestCheckWindow;
                dialog = betaCheck;
                betaCheck.Opacity = 0;
                await Until(() => Find<TextBlock>("CheckStatus").Text.Contains("Beta (beta) has no live reply in progress."),
                    "W11 #7 Beta Check in displays Beta progress");
                Check(!ReferenceEquals(alphaCheck, betaCheck) &&
                    Find<TextBox>("CheckQuestion").Text == "" &&
                    Find<Button>("CheckSwitch").Visibility == Visibility.Collapsed &&
                    twoWorkers.Sends == 0 && inboxA.Sends == 0 && inboxB.Sends == 0,
                    "W11 #7 Beta Check in never inherits Alpha's draft or local actions with zero sends");
                betaCheck.Close();
            } finally {
                agentsDialog.Close();
            }
        } finally {
            chat.TestCheckWindow?.Close();
            chat.Window.Close();
            Directory.Delete(root, true);
        }
    }

    static async Task CheckTrackW11CatalogAndRealtimePolish()
    {
        // 1. Preserve Catalog.Choices[0] and CompactStarterId invariants.
        Check(Catalog.Choices[0].Id == "qwen4-35b-a3b" &&
            Catalog.CompactStarterId == "qwen3-0.6b-compact" &&
            Catalog.FindCompactStarter().Id == "qwen3-0.6b-compact",
            "W11 Catalog invariants keep qwen4-35b-a3b at index 0 and qwen3-0.6b-compact as starter");

        // 2. SkyCUA-27B real Catalog.Choices preset (alpha=128/r=64 never-double-scale :2.0 guard + explicit N/A silicon label).
        var sky = Catalog.FindById("skycua-27b");
        Check(sky != null &&
            sky.SupportsLora &&
            sky.RecommendedKv == "f16" &&
            sky.MinEngineRelease == ArcaneReleaseVersion.V212EngineRelease &&
            !sky.CanDirectDownload &&
            sky.Name.Contains("N/A") &&
            sky.HardwareNote.Contains("N/A") &&
            sky.HardwareNote.Contains("alpha=128/r=64") &&
            sky.HardwareNote.Contains(":2.0") &&
            sky.BundleFiles.Any(a => a.Role == "main" && a.Required) &&
            sky.BundleFiles.Any(a => a.Role == "lora" && !a.Required),
            "W11 SkyCUA-27B preset exposes alpha=128/r=64 guard, N/A silicon label, optional lora, and lossless f16 KV");

        string doubleScale20 = Catalog.CheckSkyCuaLoraScaleGuard("SkyCUA-27B-LoRA-F16.gguf:2.0");
        string doubleScale2 = Catalog.CheckSkyCuaLoraScaleGuard(@"C:\models\skycua-27b-lora-f16.gguf:2");
        string safeScale10 = Catalog.CheckSkyCuaLoraScaleGuard("SkyCUA-27B-LoRA-F16.gguf:1.0");
        string defaultScale = Catalog.CheckSkyCuaLoraScaleGuard("SkyCUA-27B-LoRA-F16.gguf");
        string otherLora20 = Catalog.CheckSkyCuaLoraScaleGuard("ajax-adapter-f32.gguf:2.0");
        string onboardingErr = ArcaneOnboardingService.CheckLoraDoubleApplyGuard(
            @"C:\models\Qwen3.8-27B-UD-Q4_K_M.gguf",
            new[] { "SkyCUA-27B-LoRA-F16.gguf:2.0" });
        string onboardingOk = ArcaneOnboardingService.CheckLoraDoubleApplyGuard(
            @"C:\models\Qwen3.8-27B-UD-Q4_K_M.gguf",
            new[] { "SkyCUA-27B-LoRA-F16.gguf:1.0" });
        Check(doubleScale20 != null && doubleScale20.Contains("alpha=128/r=64") && doubleScale20.Contains(":2.0") &&
            doubleScale2 != null &&
            safeScale10 == null &&
            defaultScale == null &&
            otherLora20 == null &&
            onboardingErr != null && onboardingErr.Contains("Double-scale guard") &&
            onboardingOk == null,
            "W11 SkyCUA alpha=128/r=64 guard blocks explicit :2.0 double-scaling while allowing default/:1.0 and other adapters");

        // 3. #21 standalone Gemma26BPublisherQ4 row distinct from canonical Q8 gemma-4-26b-a4b.
        var q8 = Catalog.FindById("gemma-4-26b-a4b");
        var q4 = Catalog.FindById("gemma-4-26b-a4b-ud-q4_k_m");
        var q4Main = q4?.BundleFiles.FirstOrDefault(a => a.Role == "main");
        var q4Vision = q4?.BundleFiles.FirstOrDefault(a => a.Role == "vision");
        Check(q8 != null && q4 != null &&
            !ReferenceEquals(q8, q4) &&
            q8.FileName == "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf" &&
            q8.Size == Catalog.Gemma26BCanonicalQ8Bytes &&
            q4.FileName == "gemma-4-26B-A4B-it-UD-Q4_K_M.gguf" &&
            q4.Size == 16947541728L &&
            q4.Hash == "f2c28b3dc4776931ac6f879e11f203dec637ea0f14267a86ec8f6165f63f293f" &&
            q4.CanDirectDownload &&
            q4Main != null && ReferenceEquals(q4Main, Catalog.Gemma26BPublisherQ4) &&
            q4Main.Revision == Catalog.Gemma26BCanonicalRevision &&
            q4Main.SizeBytes == 16947541728L &&
            q4Main.Sha256 == "f2c28b3dc4776931ac6f879e11f203dec637ea0f14267a86ec8f6165f63f293f" &&
            q4Vision != null && !q4Vision.Required && q4Vision.HasPinnedSha256,
            "W11 #21 standalone Gemma 26B UD-Q4_K_M row exposes exact 16,947,541,728 B / f2c28b3d... metadata distinct from canonical Q8");

        // 4. #13 server error telemetry reverts RequestedVideoPolicy (latest only) without altering ActiveVideoPolicy.
        using (var wsMock = new LoopbackWsMockServer()) {
            var heldEventId = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            string mode = "ack";
            wsMock.OnClientText = (text, srv) => {
                var msg = Json.Read(text);
                if (Json.Str(msg, "type") != "session.update") return;
                string eid = Json.Str(msg, "event_id");
                string reqPol = Json.Str(Json.Get(Json.Get(msg, "session"), "video"), "policy");
                if (mode == "reject") {
                    srv.SendText(Json.Write(new {
                        type = "error",
                        event_id = eid,
                        error = new { code = "unsupported_value", param = "session.video.policy", message = "policy rejected" }
                    }));
                } else if (mode == "hold") {
                    heldEventId.TrySetResult(eid);
                } else {
                    srv.SendText(Json.Write(new {
                        type = "session.updated",
                        event_id = eid,
                        session = new { video = new { policy = reqPol } }
                    }));
                }
            };

            using (var rt = new ArcaneRealtimeClient()) {
                var confirmed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var errReceived = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                rt.VideoPolicyUpdated += p => confirmed.TrySetResult(p);
                rt.ErrorReceived += (c, m) => errReceived.TrySetResult(c + ":" + m);

                await rt.ConnectAsync(wsMock.UriFor("/v1/realtime"), null,
                    new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Overview }, CancellationToken.None);
                await Task.WhenAny(confirmed.Task, Task.Delay(2000));
                Check(rt.ActiveVideoPolicy == ArcaneVideoPolicy.Overview &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.Overview,
                    "W11 #13 setup confirms initial overview policy");

                // 4a. Latest session.update rejected by server error -> RequestedVideoPolicy reverts to overview.
                mode = "reject";
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Full });
                await Task.WhenAny(errReceived.Task, Task.Delay(2000));
                Check(errReceived.Task.IsCompleted &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.Overview &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Overview,
                    "W11 #13 server error telemetry reverts RequestedVideoPolicy to overview and preserves ActiveVideoPolicy");

                // 4b. Stale server error for earlier held session.update does NOT revert a newer update.
                mode = "hold";
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.ExactSliceCache });
                await Task.WhenAny(heldEventId.Task, Task.Delay(2000));
                string staleId = heldEventId.Task.IsCompleted ? heldEventId.Task.Result : null;
                Check(staleId != null, "W11 #13 captured held session.update event_id");
                mode = "ack";
                var newerAck = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                rt.VideoPolicyUpdated += p => { if (p == ArcaneVideoPolicy.Adaptive) newerAck.TrySetResult(p); };
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Adaptive });
                await Task.WhenAny(newerAck.Task, Task.Delay(2000));

                var staleErr = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                rt.ErrorReceived += (c, m) => { if (c == "stale_reject") staleErr.TrySetResult(c); };
                wsMock.SendText(Json.Write(new {
                    type = "error",
                    event_id = staleId,
                    error = new { code = "stale_reject", param = "session.video.policy", message = "late reject" }
                }));
                await Task.WhenAny(staleErr.Task, Task.Delay(2000));
                Check(staleErr.Task.IsCompleted &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.Adaptive &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Adaptive,
                    "W11 #13 stale server error telemetry never reverts a newer RequestedVideoPolicy");

                await rt.CloseAsync();
            }
        }
    }
}
