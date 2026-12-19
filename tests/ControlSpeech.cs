using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    // Explicit offline diagnostic. Keep both local workers alive for all six
    // samples and stop at the proposal, without playback or control dispatch.
    static async Task ControlSpeech(bool english)
    {
        using (var speech=new Speech())
        using (var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
            if (!speech.Piper.Ready || !speech.Whisper.Ready)
                throw new InvalidOperationException("This diagnostic requires installed local Piper and Whisper packs.");
            var token=timeout.Token;
            var box=new ObservedControl(new Dictionary<string,object> {
                {"id",1},{"role","checkbox"},{"name","Live captions"},{"checked",false}
            });
            var field=new ObservedControl(new Dictionary<string,object> {
                {"id",2},{"role","textbox"},{"name","Workspace name"}
            });
            var scene=new[]{box,field};
            int accepted=0,abstained=0,wrong=0,matched=0;
            void Probe(string input,ObservedControl selected,string expected) {
                bool warm=speech.Piper.Loaded && speech.Recognizer(english).Loaded;
                var timer=Stopwatch.StartNew();
                var data=speech.Wave(input,Speech.Neural,"",token);
                double ttsMs=Math.Round(timer.Elapsed.TotalMilliseconds,1);
                timer.Restart();
                string transcript=speech.LiveWords(data,english,token);
                double sttMs=Math.Round(timer.Elapsed.TotalMilliseconds,1);
                var request=ControlRequest.Resolve(transcript,selected,scene);
                string proposal=request==null ? null : request.IsRead ? "read" :
                    request.Checked.HasValue ? (request.Checked.Value ? "on" : "off") : "fill "+request.Text;
                bool correct=proposal==expected && (request==null || request.Target==selected);
                if (correct) matched++;
                string outcome;
                if (request==null) { abstained++; outcome="abstained"; }
                else if (correct) { accepted++; outcome="accepted"; }
                else { wrong++; outcome="wrong"; }
                Console.WriteLine(Json.Write(new {english,tiny=english && speech.Tiny.Ready,workers=warm ? "warm" : "cold",ttsMs,sttMs,input,transcript,
                    selected=selected.Name,expected,proposal,outcome,correct}));
            }
            await Task.Run(()=>{
                Probe("Turn on Live captions",box,"on");
                Probe("Is it still on?",box,"read");
                Probe("Turn it off",box,"off");
                Probe("Set Workspace name to Studio",field,"fill Studio");
                Probe("Don't turn on Live captions",box,null);
                Probe("Only look, don't set Workspace name to Studio",field,null);
            },token);
            Console.WriteLine(Json.Write(new {accepted,abstained,wrong,matched,total=accepted+abstained+wrong}));
        }
    }
}
