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
        long input,output,ambient;
        int count,ambientCount;
        bool triggered,early;
        internal bool BaselineReady => ambientCount>=12800; // 800 ms at 16 kHz
        internal double AmbientRms => Math.Sqrt(ambient/(double)Math.Max(1,ambientCount));
        internal double PlaybackRms => Math.Sqrt(input/(double)Math.Max(1,count));
        internal void Measure(byte[] pcm,DuplexAudio audio)
        {
            if (pcm==null || pcm.Length==0 || audio==null) return;
            long raw=Power(pcm);
            detector.ReadFrame(pcm,false,()=>{
                if (audio.RecentPlayback || count>0) triggered=true;
                else early=true;
            },audio);
            if (audio.RecentPlayback) {
                input+=raw;
                output+=Power(pcm);
                count+=pcm.Length/2;
            } else if (count==0) {
                ambient+=raw;
                ambientCount+=pcm.Length/2;
            }
        }

        static long Power(byte[] pcm)
        {
            long sum=0;
            for (int i=0;i<pcm.Length;i+=2) {
                int sample=BitConverter.ToInt16(pcm,i);
                sum+=(long)sample*sample;
            }
            return sum;
        }
        internal string Result() => Describe(early,triggered,BaselineReady,AmbientRms,PlaybackRms,10*Math.Log10((input+1.0)/(output+1.0)));

        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        internal static string Describe(bool early,bool triggered,bool ready,double ambient,double playback,double reduction)
        {
            if (early) return "Sound interrupted the test before playback. Check your microphone input and try again in a quiet room.";
            if (!Finite(ambient) || !Finite(playback) || !Finite(reduction))
                return "Unable to measure speaker levels. Check the default input and output, then try again.";
            if (!triggered && playback<60) return "The mic heard very little. Check that it\u2019s on and the test was audible.";
            // A similar room level before and during the phrase cannot establish
            // that the mic picked up the speakers, even with high suppression.
            if (!ready || playback<ambient*1.41)
                return (triggered ? "The mic interrupted the test, but the sound level barely changed. " : "No clear change in mic level during playback. ")+
                    "Check the default input and output, then try again in a quiet room.";
            if (triggered) return "The mic interrupted the test during playback. Lower the volume or move the mic away from the speakers.";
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
                hint.Text="Stay quiet before and during playback. Echo cancellation is on. Nothing is saved or sent.";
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
            string devices="\nWindows input \u00B7 "+Computer.SoundDevice(true)+"\nWindows output \u00B7 "+Computer.SoundDevice(false);
            using (var audio=new DuplexAudio())
            using (var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(TimeSpan.FromSeconds(20));
                var ct=limit.Token;
                var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var check=new SpeakerCheck();
                var mic=Task.Run(()=>Microphone.Read(ct,true,audio,null,pcm=>{
                    check.Measure(pcm,audio);
                    if (check.BaselineReady) ready.TrySetResult(true);
                    return true;
                }),ct);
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
                return check.Result()+devices;
            }
        }
    }
}
