using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace ArcaneDesktop
{
    // This path never creates a transcript or invokes chat. Keep only levels
    // and the normal interruption decision after each capture buffer.
    internal sealed class SpeakerCheck
    {
        readonly Microphone.Utterance detector=new Microphone.Utterance(true,false,true) { WaitForInterrupt=true };
        long input,output;
        bool triggered;
        internal void Measure(byte[] pcm,DuplexAudio audio)
        {
            for (int i=0;i<pcm.Length;i+=2) {
                int sample=BitConverter.ToInt16(pcm,i);
                input+=(long)sample*sample;
            }
            detector.ReadFrame(pcm,false,()=>triggered=true,audio);
            for (int i=0;i<pcm.Length;i+=2) {
                int sample=BitConverter.ToInt16(pcm,i);
                output+=(long)sample*sample;
            }
        }
        internal string Result()
        {
            if (triggered) return "The mic interrupted the test. Try lowering the speaker volume, move the mic, or use headphones.";
            if (input<16000L*120*120) return "The mic heard very little. Check that it’s on and the test was audible.";
            double reduction=10*Math.Log10(input/(output+1.0));
            return reduction<6 ? "Little echo reduction measured. Try lower volume or headphones." :
                "No interruption. Mic level fell by "+Math.Round(reduction)+" dB during the test.";
        }
    }

    internal sealed partial class ChatWindow
    {
        async Task CheckSpeakers()
        {
            if (voiceStop!=null || Busy || !PanelOpen("VoiceOverlay") || !DuplexAudio.Available) return;
            var title=Label("VoiceTitle");
            var hint=Label("VoiceHint");
            string oldTitle=title.Text,oldHint=hint.Text;
            var close=Button("EndVoice");
            var before=close.Content;
            var test=Button("TestSpeakers");
            using (var active=new CancellationTokenSource()) {
                voiceStop=active;
                test.IsEnabled=Button("StartVoice").IsEnabled=Button("Dictate").IsEnabled=false;
                close.Content="Stop test";
                title.Text="Testing speakers and microphone";
                hint.Text="Stay quiet while the test plays. Echo cancellation is on. Nothing is saved or sent.";
                ShowVoiceText("");
                try {
                    string voice=LocalVoice;
                    var result=await Task.Run(()=>TestSpeakerRoute(voice,active.Token),active.Token);
                    if (!active.IsCancellationRequested) ShowVoiceText(result);
                } catch (Exception ex) {
                    if (!active.IsCancellationRequested) ShowVoiceText(ex.Message);
                } finally {
                    title.Text=oldTitle;
                    hint.Text=oldHint;
                    close.Content=before;
                    test.IsEnabled=Button("StartVoice").IsEnabled=Button("Dictate").IsEnabled=true;
                    voiceStop=null;
                }
            }
        }

        async Task<string> TestSpeakerRoute(string voice,CancellationToken token)
        {
            using (var audio=new DuplexAudio())
            using (var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(TimeSpan.FromSeconds(20));
                var ct=limit.Token;
                var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var check=new SpeakerCheck();
                var mic=Task.Run(()=>Microphone.Read(ct,true,audio,()=>ready.TrySetResult(true),
                    pcm=>{ check.Measure(pcm,audio); return true; }),ct);
                try {
                    await Task.WhenAny(mic,ready.Task);
                    if (mic.IsCompleted) await mic;
                    ct.ThrowIfCancellationRequested();
                    SpeakNow("This is a short test of the speakers. Please stay quiet until the test is over.",voice,"",ct,audio);
                    await Task.Delay(450,ct);
                } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
                    throw new TimeoutException("Audio test timed out. Check the microphone and speakers.");
                } finally {
                    limit.Cancel();
                    try { await mic; } catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                }
                return check.Result();
            }
        }
    }
}
