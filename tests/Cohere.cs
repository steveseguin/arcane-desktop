using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task CheckCohere(bool real)
    {
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs) {AutomationPipe="Arcane.Test."+Guid.NewGuid().ToString("N")};
        var speech=chat.speech;
        var language=(ComboBox)chat.Window.FindName("CohereLanguage");
        var options=(DockPanel)chat.Window.FindName("CohereOptions");
        void Open() {
            chat.ServicesPanel(true);
            ((TabControl)chat.Window.FindName("ServiceTabs")).SelectedIndex=1;
            ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
        }
        void Save() {
            ((Button)chat.Window.FindName("SaveServices")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ServicesPanel(false);
        }
        try {
            Open();
            if (real) ((CheckBox)chat.Window.FindName("Mcp")).IsChecked=true;
            var auto=(ComboBoxItem)chat.Window.FindName("WhisperAuto");
            Check(auto.IsSelected && options.Visibility==Visibility.Collapsed && speech.RecordingPack("whisper-1")==speech.Whisper &&
                speech.RecordingPack(null)==speech.Whisper,"Cohere is opt-in for Desktop and local requests");
            Check(language.Items.Count==14 && Speech.Language(null)=="en" && Speech.Language(" FR ")=="fr","Cohere language selection");
            foreach (string name in new[]{"CohereFull","CohereNano"}) {
                var choice=(ComboBoxItem)chat.Window.FindName(name);
                choice.IsSelected=true;
                string key=(string)choice.Tag;
                var pack=speech.RecordingPack(key);
                Check(pack.Cohere && !pack.Loaded && options.Visibility==Visibility.Visible &&
                    (((Button)chat.Window.FindName("InstallLive")).Visibility==Visibility.Visible)==!pack.Ready &&
                    speech.TranscriptionModels.Contains(key)==pack.Ready,key+" installation and discovery");
                if (!pack.Ready) {
                    if (real) throw new InvalidOperationException("Install both Cohere packs before running --cohere.");
                    continue;
                }
                language.SelectedValue="es";
                Save();
                Open();
                var saved=ServiceOptions.Read(prefs.ServicePath);
                Check(choice.IsSelected && saved.CohereModel==key && (string)language.SelectedValue=="es" && saved.CohereLanguage=="es" &&
                    chat.RecognitionReady && chat.RecordingReady && saved.StreamingAsr==null && !saved.TinyAsr,key+" selection persists");
                language.SelectedValue="en";
                if (real) Snapshot(chat.Window,name+"-speech",844,580);
                Save();
                if (real) await CohereRecording(chat,key);
                Open();
            }
            auto.IsSelected=true;
            Save();
            Check(ServiceOptions.Read(prefs.ServicePath).CohereModel==null && chat.RecordingReady==speech.Whisper.Ready,
                "return to Whisper for recordings");
            using (var api=new LocalApi(new ServiceOptions {Port=FreePort()},speech,(job,ct)=>{}))
            using (var client=Browser(api)) {
                var health=Json.Read(await client.GetStringAsync("health"));
                var models=(object[])Json.Get(health,"transcription_models");
                Check(Json.Map(Json.Get(health,"cohere_languages")).Count==14,"browser can list Cohere languages");
                foreach (var key in speech.Cohere.Keys)
                    Check(models.Contains(key)==speech.Cohere[key].Ready,key+" API discovery");
                foreach (var query in new[]{"model=unknown","model="+Speech.Transcribe2+"&language=zz"}) {
                    using (var content=new ByteArrayContent(Microphone.Wave(new byte[3200],16000))) {
                        content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                        var result=await client.PostAsync("v1/audio/transcriptions?"+query,content);
                        Check(result.StatusCode==HttpStatusCode.BadRequest,"invalid transcription options rejected before loading");
                    }
                }
            }
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }

    static async Task CohereRecording(ChatWindow chat,string key)
    {
        var token=CancellationToken.None;
        var speech=chat.speech;
        var pack=speech.RecordingPack(key);
        var pcm=SpeechSamples("The blue train arrives at seven on Monday morning.");
        var wave=Microphone.Wave(pcm,16000);
        var clock=Stopwatch.StartNew();
        var input=chat.MicrophoneTranscript(false,token,_=>{},warm:true);
        bool cut=false;
        var words=await input.Listen(()=>{
            var vad=new Microphone.Utterance(true) {WaitForInterrupt=true};
            var frame=new byte[32*Microphone.LiveMs];
            using (var audio=new MemoryStream()) {
                for (int offset=-100*frame.Length;!vad.Complete && offset<pcm.Length+32000;offset+=frame.Length) {
                    Array.Clear(frame,0,frame.Length);
                    if (offset>=0 && offset<pcm.Length) Buffer.BlockCopy(pcm,offset,frame,0,Math.Min(frame.Length,pcm.Length-offset));
                    bool trim=vad.ReadFrame(frame,false,()=>cut=true);
                    vad.BufferAudio(audio,frame,trim,input.AfterPause);
                }
                input.FinalWave=vad.RecognitionWave(audio);
                input.FinalWord=vad.LastWord;
                input.Overlap=vad.Overlap;
                return vad.HasSpeech && vad.Complete;
            }
        });
        Check(input.AfterPause && !input.Streaming && cut && input.Overlap && input.FinalWave.Length<wave.Length+64000 &&
            words.ToLowerInvariant().Contains("blue train") &&
            pack.Loaded && !speech.Whisper.Loaded,key+" microphone utterance in "+clock.ElapsedMilliseconds+" ms");
        using (var api=new LocalApi(new ServiceOptions {Port=FreePort()},speech,(job,ct)=>{}))
        using (var client=Browser(api))
        using (var form=new MultipartFormDataContent()) {
            form.Add(new ByteArrayContent(wave),"file","clip.wav");
            form.Add(new StringContent(key),"model");
            form.Add(new StringContent("en"),"language");
            clock.Restart();
            var result=await client.PostAsync("v1/audio/transcriptions",form);
            var transcript=await result.Content.ReadAsStringAsync();
            Check(result.IsSuccessStatusCode && transcript.ToLowerInvariant().Contains("blue train") && !speech.Whisper.Loaded,
                key+" multipart recording in "+clock.ElapsedMilliseconds+" ms");
        }
        var call=await chat.McpCall("arcane_transcribe",Json.Read(Json.Write(new {
            audio=Convert.ToBase64String(wave),model=key,language="en"
        })),token);
        Check(Json.Write(call).ToLowerInvariant().Contains("blue train") && !speech.Whisper.Loaded,key+" MCP recording");
        await Task.Run(()=>{
            var expected=speech.Transcribe(wave,token,key);
            Check(speech.Transcribe(Microphone.Wave(new byte[32000],16000),token,key)=="",key+" silence");
            var beep=new byte[32000];
            for (int i=0;i<8000;i++) BitConverter.GetBytes((short)(2000*Math.Sin(i/5.0))).CopyTo(beep,8000+2*i);
            Check(speech.Transcribe(Microphone.Wave(beep,16000),token,key)=="",key+" no spurious words from an isolated tone");
            var longer=pcm.Concat(new byte[32*30000]).Concat(SpeechSamples("Look at the green garden.")).ToArray();
            var both=speech.Transcribe(Microphone.Wave(longer,16000),token,key).ToLowerInvariant();
            Check(both.Contains("train") && both.Contains("garden"),key+" both sides of a long gap");
            try { speech.Transcribe(new byte[128],token,key); throw new Exception("Invalid recording accepted"); }
            catch (ServiceError ex) when (ex.Status==400) {}
            Check(pack.Loaded && speech.Transcribe(wave,token,key)==expected,key+" recover from unreadable audio without a reload");
            using (var stop=new CancellationTokenSource()) {
                try { pack.Run(wave,_=>stop.Cancel(),stop.Token,"en"); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) {}
            }
            Check(!pack.Loaded && speech.Transcribe(wave,token,key)==expected,key+" restart after cancellation");
        });
        chat.ExpireIdle(DateTime.UtcNow.AddDays(2));
        Check(!pack.Loaded,key+" idle release");
    }
}
