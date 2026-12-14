using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        CancellationTokenSource cameraStop, voiceStop, replyAudio;
        bool CanTalk => !Options.Raw && !Options.Structured && Options.ToolText.Length==0 &&
            string.IsNullOrWhiteSpace(Prompt.Text) && pending.All(p=>p.Kind=="image" && Caps.Images) &&
            (History.Count==0 || History.Last().Calls.Count==0);
        Task preview = Task.CompletedTask;
        bool frozen;
        bool recordingOnly, dictateOnly;
        Image Viewfinder => Get<Image>("Viewfinder");
        ComboBox Cameras => Get<ComboBox>("Cameras");

        void InitializeCapture()
        {
            Button("Camera").Click += async (_,e) => await OpenCamera();
            Cameras.SelectionChanged += (_,e) => { if (Cameras.SelectedItem!=null) StartPreview(); };
            Button("Take").Click += (_,e) => FreezePhoto();
            Button("Retake").Click += (_,e) => StartPreview();
            Button("UsePhoto").Click += (_,e) => UsePhoto(false);
            Button("AskPhoto").Click += (_,e) => UsePhoto(false,true);
            Button("KeepPhoto").Click += (_,e) => UsePhoto(true);
            Button("Talk").Click += (_,e) => OpenVoice();
            Button("StartVoice").Click += async (_,e) => {
                if (recordingOnly) { CloseCapture(); await LocalTranscript(); }
                else await BeginVoice(dictateOnly);
            };
            Button("Dictate").Click += async (_,e) => await BeginVoice(true);
            Button("SkipVoice").Click += (_,e) => replyAudio?.Cancel();
            Button("CancelCamera").Click += (_,e) => CloseCapture();
            Button("EndVoice").Click += (_,e) => CloseCapture();
            Window.StateChanged += (_,e) => { if (Window.WindowState==WindowState.Minimized) StopMedia(); };
            Window.IsVisibleChanged += (_,e) => { if (!Window.IsVisible) StopMedia(); };
        }

        void StopMedia()
        {
            playback?.Cancel();
            CloseCapture();
        }

        void CloseCapture()
        {
            if (!PanelOpen("CameraOverlay") && !PanelOpen("VoiceOverlay")) return;
            cameraStop?.Cancel();
            if (voiceStop!=null) { voiceStop.Cancel(); Stop(); }
            Cameras.ItemsSource=null;
            Viewfinder.Source=null;
            Get<Image>("VoicePhoto").Source=null;
            Label("VoiceWords").Text="";
            frozen=false;
            Get<Grid>("CameraOverlay").Visibility=Get<Grid>("VoiceOverlay").Visibility=Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled=true;
            Prompt.Focus();
        }

        void PhotoActions(bool taken)
        {
            frozen=taken;
            Cameras.IsEnabled=!taken;
            Button("Take").Visibility=taken ? Visibility.Collapsed : Visibility.Visible;
            Button("Retake").Visibility=taken ? Visibility.Visible : Visibility.Collapsed;
            Button("UsePhoto").Visibility=taken && Caps.Images ? Visibility.Visible : Visibility.Collapsed;
            Button("AskPhoto").Visibility=taken && Caps.Images && CanTalk ? Visibility.Visible : Visibility.Collapsed;
            Button("KeepPhoto").Visibility=taken && server==null ? Visibility.Visible : Visibility.Collapsed;
            if (server==null) Button("KeepPhoto").Style=Caps.Images ? (Style)Window.FindResource(typeof(Button)) :
                (Style)Window.FindResource("Primary");
        }

        async Task OpenCamera()
        {
            if (Busy || Editing || Options.Raw) return;
            if (server!=null && !Caps.Images) { Notice("Choose a vision model to send a photo to this server."); return; }
            Get<Grid>("Workspace").IsEnabled=false;
            Get<Grid>("CameraOverlay").Visibility=Visibility.Visible;
            PhotoActions(false);
            Cameras.Visibility=Visibility.Collapsed;
            Button("Take").IsEnabled=false;
            Button("CancelCamera").Focus();
            Label("PhotoHint").Text="Looking for a camera…";
            var current=cameraStop=new CancellationTokenSource();
            try {
                var devices=await Task.Run(Camera.List);
                if (current.IsCancellationRequested) return;
                if (devices.Count==0) throw new IOException("No camera found. Connect a camera and try again.");
                Cameras.ItemsSource=devices;
                Cameras.Visibility=devices.Count>1 ? Visibility.Visible : Visibility.Collapsed;
                Cameras.SelectedIndex=0;
            } catch (Exception ex) {
                if (!current.IsCancellationRequested) Label("PhotoHint").Text=ex.Message;
            } finally {
                if (cameraStop==current) cameraStop=null;
                current.Dispose();
            }
        }

        async void StartPreview()
        {
            cameraStop?.Cancel();
            var current=cameraStop=new CancellationTokenSource();
            var device=(Camera.Device)Cameras.SelectedItem;
            PhotoActions(false);
            Button("Take").IsEnabled=false;
            Viewfinder.Source=null;
            Label("PhotoHint").Text="Starting camera…";
            try {
                // Wait for the previous graph to release the camera before retaking.
                try { await preview; } catch (Exception) { }
                if (current.IsCancellationRequested) return;
                await (preview=Task.Run(()=>Camera.Preview(device,frame=>{
                    Window.Dispatcher.Invoke(()=>{
                        if (current.IsCancellationRequested) return;
                        Viewfinder.Source=frame;
                        Button("Take").IsEnabled=true;
                        Label("PhotoHint").Text=Caps.Images ? "Live preview stays on this PC. Take a photo to review it." :
                            "You can save a photo here. To ask about it, choose a vision model.";
                    });
                },current.Token)));
            } catch (Exception ex) {
                if (!current.IsCancellationRequested) {
                    Viewfinder.Source=null;
                    Button("Take").IsEnabled=false;
                    Label("PhotoHint").Text=ex is IOException ? ex.Message :
                        "Can’t open this camera. Check Windows camera permissions and close other camera apps.";
                }
            } finally {
                if (cameraStop==current) cameraStop=null;
                current.Dispose();
            }
        }

        void FreezePhoto()
        {
            if (Viewfinder.Source==null) return;
            cameraStop?.Cancel();
            PhotoActions(true);
            Label("PhotoHint").Text=Caps.Images ? "Camera off. Review your photo before sharing it with "+
                (server==null ? "the local model." : server.Address+".") : "Save this photo in Documents. Chat needs a vision model to see it.";
        }

        void UsePhoto(bool save,bool ask=false)
        {
            if (!frozen || Viewfinder.Source==null) return;
            try {
                var encoder=new JpegBitmapEncoder {QualityLevel=90};
                encoder.Frames.Add(BitmapFrame.Create((BitmapSource)Viewfinder.Source));
                byte[] data;
                using (var output=new MemoryStream()) { encoder.Save(output); data=output.ToArray(); }
                if (save && server==null) {
                    string file=creations.Save(Folder(History),"Photo",".jpg",data);
                    ParkDraft();
                    History.Add(new Turn("user","Keep a photo in Creations."));
                    History.Add(new Turn("assistant","Your photo is saved locally.") { Creation=file });
                    CloseCapture();
                    KeepChat(History);
                } else {
                    AddFiles(new[] {new Attachment("Photo.jpg",data,Caps)});
                    CloseCapture();
                    if (ask) OpenVoice();
                }
            } catch (Exception ex) { Label("PhotoHint").Text=ex.Message; }
        }

        void OpenVoice()
        {
            if (Busy || Editing || voiceStop!=null || Options.Raw) return;
            playback?.Cancel();
            Get<Grid>("Workspace").IsEnabled=false;
            Get<Grid>("VoiceOverlay").Visibility=Visibility.Visible;
            bool talk=CanTalk, needsModel=talk && model==null && server==null;
            var photo=Get<Image>("VoicePhoto");
            photo.Source=talk && pending.Count==1 ? pending[0].Preview : null;
            Label("VoiceIcon").Visibility=photo.Source==null ? Visibility.Visible : Visibility.Collapsed;
            Label("VoiceTitle").Text=!talk ? "Dictate a message" : pending.Count>0 ? "Ask about your photo"+(pending.Count==1 ? "" : "s") : "Voice chat";
            string share=server==null ? "the model on this PC" : server.Address;
            string subject=pending.Count==0 ? "your words" : "your words and "+(pending.Count==1 ? "this photo" : pending.Count+" photos");
            recordingOnly=!needsModel && speech.Whisper.Ready && !Microphone.HasInput;
            bool silent=!needsModel && speech.Whisper.Ready && !Microphone.HasOutput;
            dictateOnly=!talk || silent;
            Label("VoiceHint").Text=needsModel ? "Choose a model to talk with, or dictate a draft on this PC." :
                !speech.Whisper.Ready ? "Install Whisper in Speech settings to hear you on this PC." :
                recordingOnly ? "No microphone found. Connect one and reopen Voice, or transcribe a recording on this PC. You can review the draft before sending." :
                silent && talk ? "Connect speakers or headphones for voice chat. You can still dictate a draft for review." :
                !talk ? "Speak, then pause. Your words will go into your draft for review. Nothing is sent." :
                "Pause to send "+subject+" to "+share+". Arcane listens again after each reply. "+
                (server!=null ? "Microphone audio stays on this PC. " : saved.Enabled ? "Text chats may be saved. " : "")+
                "Dictate adds words to your draft without sending.";
            Get<ProgressBar>("VoiceLevel").Visibility=Visibility.Collapsed;
            Button("Dictate").Visibility=talk && speech.Whisper.Ready && Microphone.HasInput && !silent ? Visibility.Visible : Visibility.Collapsed;
            Button("SkipVoice").Visibility=Visibility.Collapsed;
            Button("StartVoice").Content=needsModel ? "Choose model" : !speech.Whisper.Ready ? "Speech settings" :
                recordingOnly ? "Open recording" : dictateOnly ? "Dictate" : "Start listening";
            Button("StartVoice").Visibility=Visibility.Visible;
            Button("EndVoice").Content="Cancel";
            Button("StartVoice").Focus();
        }

        async Task BeginVoice(bool dictate)
        {
            if (voiceStop!=null || Busy || !PanelOpen("VoiceOverlay")) return;
            if (!dictate && model==null && server==null) { CloseCapture(); ShowLibrary(true); return; }
            if (!speech.Whisper.Ready) {
                CloseCapture(); ServicesPanel(true);
                Get<TabControl>("ServiceTabs").SelectedIndex=1;
                return;
            }
            ListeningControls(dictate);
            var current=voiceStop=new CancellationTokenSource();
            var token=current.Token;
            try {
                while (!token.IsCancellationRequested) {
                    var meter=Get<ProgressBar>("VoiceLevel");
                    meter.Value=0;
                    meter.Visibility=Visibility.Visible;
                    Label("VoiceTitle").Text=dictate ? "Dictating…" : "Listening…";
                    Label("VoiceHint").Text=dictate ? "Pause to add your words to the draft." :
                        "Pause to send"+(server==null ? "" : " to "+server.Address)+". Listening ends after 15 quiet seconds.";
                    IProgress<double> level=new Progress<double>(value=>{ if (!token.IsCancellationRequested) meter.Value=value; });
                    var audio=await Task.Run(()=>Microphone.Listen(token,level.Report,dictate),token);
                    token.ThrowIfCancellationRequested();
                    meter.Visibility=Visibility.Collapsed;
                    if (audio==null) throw new IOException("Listening paused. Start again when you’re ready.");
                    Label("VoiceTitle").Text="Transcribing…";
                    Label("VoiceHint").Text="On this PC";
                    string text=await Task.Run(()=>speech.Transcribe(audio,token),token);
                    token.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(text)) throw new IOException("I didn’t catch that. Try again closer to the microphone.");
                    if (dictate) { InsertTranscript(text); return; }
                    await VoiceTurn(text,token,SpeakNow);
                    await Task.Delay(350,token);
                }
            } catch (Exception ex) {
                if (!token.IsCancellationRequested) {
                    CloseCapture();
                    Notice(ex.Message);
                }
            } finally {
                voiceStop=null;
                current.Dispose();
            }
        }

        internal void ListeningControls(bool dictate)
        {
            Button("StartVoice").Visibility=Button("Dictate").Visibility=Visibility.Collapsed;
            Button("EndVoice").Content=dictate ? "Cancel" : "Stop voice chat";
            Button("EndVoice").Focus();
        }

        internal void InsertTranscript(string text)
        {
            CloseCapture();
            int start=Prompt.SelectionStart, end=start+Prompt.SelectionLength;
            if (start>0 && !char.IsWhiteSpace(Prompt.Text[start-1])) text=" "+text;
            if (end<Prompt.Text.Length && !char.IsWhiteSpace(Prompt.Text[end])) text+=" ";
            Prompt.SelectedText=text;
            Prompt.CaretIndex=start+text.Length;
            Prompt.Focus();
        }

        void ShowVoiceText(string text)
        {
            Label("VoiceWords").Text=text;
            Get<ScrollViewer>("VoiceScroll").ScrollToEnd();
        }

        internal async Task VoiceTurn(string text,CancellationToken token,Action<string,string,string,CancellationToken> play)
        {
            token.ThrowIfCancellationRequested();
            if (!CanTalk || string.IsNullOrWhiteSpace(text)) throw new IOException("Review your draft before continuing.");
            ShowVoiceText(text);
            Label("VoiceTitle").Text="Thinking…";
            Label("VoiceHint").Text="Microphone off";
            Get<Image>("VoicePhoto").Source=null;
            Label("VoiceIcon").Visibility=Visibility.Visible;
            int before=History.Count;
            // Spoken input is for chat only. Never dispatch computer actions or create files.
            await Run(text,spoken:true);
            token.ThrowIfCancellationRequested();
            if (History.Count!=before+2) throw new IOException(Label("Notice").Text);
            var reply=History[History.Count-1];
            if (reply.Calls.Count!=0 || string.IsNullOrWhiteSpace(reply.Text) || reply.Notice!=null)
                throw new IOException("Voice chat paused. Check the last response in chat.");
            Label("VoiceTitle").Text="Speaking…";
            ShowVoiceText(reply.Text);
            Label("VoiceHint").Text="The microphone is off until the reply ends.";
            var opt=services;
            using (var audio=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                replyAudio=audio;
                Button("SkipVoice").Visibility=Visibility.Visible;
                try {
                    await Task.Run(()=>play(reply.Text,opt.Voice,opt.Native,audio.Token),audio.Token);
                } catch (Exception) when (audio.IsCancellationRequested) {
                    token.ThrowIfCancellationRequested();
                } finally {
                    replyAudio=null;
                    Button("SkipVoice").Visibility=Visibility.Collapsed;
                }
            }
        }
    }
}
