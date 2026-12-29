using ArcaneDesktop;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Exercise the UI without opening a real microphone or output device.
        internal VoiceInput SimulateListening(CancellationTokenSource session)
        {
            OpenVoice();
            voiceStop=session;
            voiceInput=new VoiceInput();
            ListeningControls(false);
            VoiceLayout(true);
            VoiceIdentity();
            RefreshMicrophone();
            Label("VoiceTitle").Text="Listening…";
            Label("VoiceHint").Text="Pause to send. Listening ends after 15 quiet seconds.";
            return voiceInput;
        }
    }
}

internal static partial class Smoke
{
    static async Task VoiceLatencyChecks(TextBlock label)
    {
        var none=CancellationToken.None;
        var input=new LiveTranscript(_=>"sample",_=>{},none);
        var plain=new VoiceInput();
        plain.Track(input);
        Check(input.Latency==null && plain.TakeTiming()==null,"ordinary voice does not collect stage timings");
        var gate=new VoiceInput(true);
        gate.Track(input);
        gate.SetMuted(true);
        Check(gate.TakeTiming()==null,"mute drops the unfinished timing record");
        gate.SetMuted(false);
        gate.Track(input);
        var current=gate.TakeTiming();
        Check(current!=null && current==input.Latency && gate.TakeTiming()==null,
            "a spoken question owns its timing once even with a second listener");
        long ms=100;
        var timing=new VoiceLatency(()=>ms);
        timing.Endpoint(400);
        ms=135;
        timing.Recognized();
        ms=301;
        var speech=new LiveSpeech(_=>{
            timing.Audio(0);
            ms=510;
            timing.Audio(240);
            ms=700;
            timing.Audio(480);
        },()=>{},none,timing);
        speech.Push("One",false);
        VoiceLatency.Show(label,timing);
        Check(label.Visibility==Visibility.Collapsed && label.ToolTip==null,"incomplete replies have no invented audio timing");
        ms=392;
        speech.Push("One more thing.",true);
        await speech.Complete;
        VoiceLatency.Show(label,timing);
        Check(timing.Total==810 && label.Text.Contains("810 ms") && timing.Detail.Contains("35 ms") &&
            timing.Detail.Contains("166 ms") && timing.Detail.Contains("91 ms") && timing.Detail.Contains("118 ms") &&
            !timing.Detail.Contains("One"),"timings use the first visible text, phrase and nonempty audio without content");
        VoiceLatency.Show(label,null);
        Check(label.Visibility==Visibility.Collapsed && label.ToolTip==null && label.Text=="","closing voice clears the timing details");
    }

    static async Task VoicePanelChecks()
    {
        var root=Directory.CreateDirectory(Path.GetFullPath("build/voice-panel-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(root,"prefs.txt"),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        var win=chat.Window;
        Button ActionButton(string id) => (Button)win.FindName(id);
        void ClickAction(string id) => ActionButton(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using (var session=new CancellationTokenSource()) {
            try {
                await VoiceLatencyChecks((TextBlock)win.FindName("VoiceLatencyLabel"));
                var original=win.Width;
                var input=chat.SimulateListening(session);
                ClickAction("FloatVoice");
                Check(win.Topmost && win.Height<400 && win.MinHeight<=340,"live companion floats while the microphone session stays open");
                Snapshot(win,"live-listening",484,336);
                var late=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var current=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var started=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                CancellationToken prior=default(CancellationToken);
                int count=0;
                var turn=input.Read(session.Token,ct=>{
                    if (++count==1) { prior=ct; return late.Task; }
                    started.TrySetResult(true);
                    return current.Task;
                });
                ClickAction("MuteVoiceMic");
                Snapshot(win,"live-muted",484,280);
                Check(input.Muted && prior.IsCancellationRequested && !session.IsCancellationRequested &&
                    ActionButton("MuteVoiceMic").Content.ToString()=="Resume mic","mic mute cancels only the active capture");
                ClickAction("VoiceProgress");
                var activity=chat.TestCheckWindow;
                activity.Opacity=0;
                await Task.Delay(60);
                Check(input.Muted && !turn.IsCompleted && !((Button)LogicalTreeHelper.FindLogicalNode(activity,"CheckVoice")).IsEnabled,
                    "checking progress preserves mute and cannot start a second voice stream");
                activity.Close();
                ClickAction("MuteVoiceMic");
                late.SetResult("discard this late partial");
                await Task.WhenAny(started.Task,Task.Delay(2000));
                Check(count==2 && !turn.IsCompleted,"immediate resume cannot accept a late pre-mute transcript");
                current.SetResult("fresh question");
                Check(await turn=="fresh question","the next turn is captured with a fresh listener");
                ClickAction("FloatVoice");
                Check(win.Width==original && !win.Topmost && !session.IsCancellationRequested,"voice expands without ending the current session");
                ClickAction("FloatVoice");
                ClickAction("MuteVoiceMic");
                var waiting=input.Read(session.Token,_=>throw new Exception("Read while muted"));
                ClickAction("EndVoice");
                try { await waiting; throw new Exception("A muted session survived Stop"); }
                catch (OperationCanceledException) { }
                Check(session.IsCancellationRequested && win.Height==490 && win.MinHeight==440,
                    "ending muted voice releases the listener and restores the pinned chat size");
            } finally {
                session.Cancel();
                chat.TestCheckWindow?.Close();
                win.Close();
                Directory.Delete(root,true);
            }
        }
    }
}
