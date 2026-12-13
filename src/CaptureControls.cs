using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        CancellationTokenSource cameraStop, voiceStop;
        Task preview = Task.CompletedTask;
        bool frozen;
        Image Viewfinder => Get<Image>("Viewfinder");
        ComboBox Cameras => Get<ComboBox>("Cameras");

        void InitializeCapture()
        {
            Button("Camera").Click += async (_,e) => await OpenCamera();
            Cameras.SelectionChanged += (_,e) => { if (Cameras.SelectedItem!=null) StartPreview(); };
            Button("Take").Click += (_,e) => FreezePhoto();
            Button("Retake").Click += (_,e) => StartPreview();
            Button("UsePhoto").Click += (_,e) => UsePhoto(false);
            Button("KeepPhoto").Click += (_,e) => UsePhoto(true);
            Button("Talk").Click += (_,e) => OpenVoice();
            Button("StartVoice").Click += async (_,e) => await BeginVoice();
            Button("CancelCamera").Click += (_,e) => CloseCapture();
            Button("EndVoice").Click += (_,e) => CloseCapture();
            Window.StateChanged += (_,e) => { if (Window.WindowState==WindowState.Minimized) CloseCapture(); };
            Window.IsVisibleChanged += (_,e) => { if (!Window.IsVisible) CloseCapture(); };
        }

        void CloseCapture()
        {
            if (!PanelOpen("CameraOverlay") && !PanelOpen("VoiceOverlay")) return;
            cameraStop?.Cancel();
            if (voiceStop!=null) { voiceStop.Cancel(); Stop(); }
            Cameras.ItemsSource=null;
            Viewfinder.Source=null;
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
            Label("PhotoHint").Text=Caps.Images ? "Add to your draft, then press Send" +
                (server==null ? " when ready." : " to share with "+server.Address+".") : "Save this photo in Documents. Chat needs a vision model to see it.";
        }

        void UsePhoto(bool save)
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
                }
            } catch (Exception ex) { Label("PhotoHint").Text=ex.Message; }
        }

        void OpenVoice()
        {
            if (Busy || Editing || voiceStop!=null || !LocalChat) return;
            if (Prompt.Text.Length!=0 || pending.Count!=0 || (History.Count>0 && History[History.Count-1].Calls.Count>0)) {
                Notice("Finish your message first, or start a new chat to talk."); return;
            }
            playback?.Cancel();
            Get<Grid>("Workspace").IsEnabled=false;
            Get<Grid>("VoiceOverlay").Visibility=Visibility.Visible;
            Label("VoiceWords").Text="";
            Label("VoiceTitle").Text="Voice chat";
            Label("VoiceHint").Text=model==null ? "Choose a model to talk with on this PC." :
                !speech.Whisper.Ready ? "Install Whisper to hear you on this PC. You can also choose a voice for replies." :
                "Speak, then pause to send. Arcane listens again after each spoken reply. Press Esc to stop."+
                (saved.Enabled ? " Transcripts are saved with this chat." : " Audio isn’t saved.");
            Button("StartVoice").Content=model==null ? "Choose model" : !speech.Whisper.Ready ? "Speech settings" : "Start listening";
            Button("StartVoice").Visibility=Visibility.Visible;
            Button("EndVoice").Content="Cancel";
            Button("StartVoice").Focus();
        }

        async Task BeginVoice()
        {
            if (voiceStop!=null || Busy || !PanelOpen("VoiceOverlay")) return;
            if (model==null) { CloseCapture(); ShowLibrary(true); return; }
            if (!speech.Whisper.Ready) {
                CloseCapture(); ServicesPanel(true);
                Get<TabControl>("ServiceTabs").SelectedIndex=1;
                return;
            }
            Button("StartVoice").Visibility=Visibility.Collapsed;
            Button("EndVoice").Content="Stop voice chat";
            Button("EndVoice").Focus();
            var current=voiceStop=new CancellationTokenSource();
            var token=current.Token;
            try {
                while (!token.IsCancellationRequested) {
                    Label("VoiceTitle").Text="Listening…";
                    Label("VoiceHint").Text="Pause to send. Listening ends after 15 quiet seconds.";
                    var audio=await Task.Run(()=>Microphone.Listen(token),token);
                    token.ThrowIfCancellationRequested();
                    if (audio==null) throw new IOException("Voice chat paused. Start again when you’re ready.");
                    await VoiceTurn(audio,token,PlayWave);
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

        async Task VoiceTurn(byte[] audio,CancellationToken token,Action<byte[],CancellationToken> play)
        {
            Label("VoiceTitle").Text="Transcribing…";
            Label("VoiceHint").Text="On this PC";
            string text=await Task.Run(()=>speech.Transcribe(audio,token),token);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text)) throw new IOException("I didn’t catch that. Try again closer to the microphone.");
            Label("VoiceWords").Text=text;
            Label("VoiceTitle").Text="Thinking…";
            int before=History.Count;
            // Spoken input is for chat only. Never dispatch computer actions or create files.
            await Run(text,spoken:true);
            token.ThrowIfCancellationRequested();
            if (History.Count!=before+2) throw new IOException(Label("Notice").Text);
            var reply=History[History.Count-1];
            if (reply.Calls.Count!=0 || string.IsNullOrWhiteSpace(reply.Text) || reply.Notice!=null)
                throw new IOException("Voice chat paused. Check the last response in chat.");
            Label("VoiceTitle").Text="Speaking…";
            Label("VoiceWords").Text=reply.Text;
            Label("VoiceHint").Text="The microphone is off until the reply ends.";
            var opt=services;
            await Task.Run(()=>play(speech.Wave(reply.Text,opt.Voice,opt.Native,token),token),token);
        }
    }
}
