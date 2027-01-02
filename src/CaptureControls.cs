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
        LiveSpeech liveSpeech;
        FleetIntent pendingFleetSend;
        internal bool ConfirmFleetSends = true;
        bool CanTalk => !Options.Raw && !Options.Structured && Options.ToolText.Length==0 &&
            string.IsNullOrWhiteSpace(Prompt.Text) && pending.All(p=>p.Kind=="image" && Caps.Images) &&
            (History.Count==0 || History.Last().Calls.Count==0);
        Task preview = Task.CompletedTask;
        Attachment pickedPhoto;
        bool frozen;
        bool recordingOnly, dictateOnly;
        internal bool RecordingReady => speech.RecordingPack(services.CohereModel).Ready;
        internal bool RecognitionReady => services.CohereModel!=null ? RecordingReady :
            speech.Recognizer(false,services.TinyAsr,services.StreamingAsr).Ready;
        Image Viewfinder => Get<Image>("Viewfinder");
        ComboBox Cameras => Get<ComboBox>("Cameras");

        void InitializeCapture()
        {
            InitializeVoicePanel();
            Button("Camera").Click += async (_,e) => await OpenCamera();
            Button("RetryCamera").Click += async (_,e) => { CloseCapture(); await OpenCamera(); };
            Button("PickPhoto").Click += async (_,e) => {
                var pick=new Microsoft.Win32.OpenFileDialog { Title="Choose a photo to review",Filter="Images|*.png;*.jpg;*.jpeg;*.webp" };
                if (pick.ShowDialog(Window)==true) await ReviewPhoto(pick.FileName);
            };
            Button("ShowWindow").Click+=(_,e)=>ChooseView();
            Button("CameraGuide").Click+=(_,e)=>StartGuide((Camera.Device)Cameras.SelectedItem,null,(BitmapSource)Viewfinder.Source);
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
            Button("Dictate").Click += async (_,e) => {
                if (!Microphone.HasInput && RecordingReady) { CloseCapture(); await LocalTranscript(); }
                else await BeginVoice(true);
            };
            Button("TestSpeakers").Click+=async (_,e)=>await CheckSpeakers();
            Button("SkipVoice").Click += (_,e) => InterruptReply();
            Button("CancelCamera").Click += (_,e) => CloseCapture();
            Button("EndVoice").Click += (_,e) => CloseCapture();
            Window.StateChanged += (_,e) => { if (Window.WindowState==WindowState.Minimized) StopMedia(); };
            Window.IsVisibleChanged += (_,e) => { if (!Window.IsVisible) StopMedia(); };
        }

        void InterruptReply()
        {
            InterruptFleetSpeech();
            if (replyAudio==null) return;
            replyAudio.Cancel();
            if (Busy) Stop();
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
            selectedView=null;
            selectedCamera=null;
            guideFrame=null;
            tip=null;
            Check("OfferTip").IsChecked=false;
            Check("OfferTip").Visibility=Visibility.Collapsed;
            if (voiceStop!=null) { voiceStop.Cancel(); Stop(); }
            pendingFleetSend=null;
            StopFleetWatch();
            voiceUserSpeaking=false;
            voiceInterrupted=false;
            ReleaseVoiceKey();
            RestoreVoiceSize();
            setupHint=null;
            Cameras.ItemsSource=null;
            pickedPhoto=null;
            Viewfinder.Source=null;
            Get<Image>("VoicePhoto").Source=null;
            Label("VoiceWords").Text="";
            VoiceLatency.Show(Label("VoiceLatencyLabel"),null);
            frozen=false;
            Get<Grid>("CameraOverlay").Visibility=Get<Grid>("VoiceOverlay").Visibility=Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled=true;
            Prompt.Focus();
        }

        void PhotoActions(bool taken)
        {
            Label("CameraTitle").Text=taken ? "Review photo" : "Camera";
            Get<Border>("PreviewFrame").Visibility=Visibility.Visible;
            Button("PickPhoto").Visibility=Button("RetryCamera").Visibility=Visibility.Collapsed;
            frozen=taken;
            Cameras.IsEnabled=!taken;
            Button("Take").Visibility=taken ? Visibility.Collapsed : Visibility.Visible;
            Button("CameraGuide").Visibility=!taken && Caps.Images && CanTalk && pending.Count==0 ? Visibility.Visible : Visibility.Collapsed;
            Button("CameraGuide").IsEnabled=false;
            Button("Retake").Visibility=taken && pickedPhoto==null ? Visibility.Visible : Visibility.Collapsed;
            Button("UsePhoto").Visibility=taken && Caps.Images ? Visibility.Visible : Visibility.Collapsed;
            Button("AskPhoto").Visibility=taken && Caps.Images && CanTalk ? Visibility.Visible : Visibility.Collapsed;
            Button("KeepPhoto").Visibility=taken && server==null && pickedPhoto==null ? Visibility.Visible : Visibility.Collapsed;
            if (server==null) Button("KeepPhoto").Style=Caps.Images ? (Style)Window.FindResource(typeof(Button)) :
                (Style)Window.FindResource("Primary");
        }

        internal void CameraUnavailable(string message) {
            pickedPhoto=null;
            PhotoActions(false);
            Button("Take").IsEnabled=false;
            Viewfinder.Source=null;
            Get<Border>("PreviewFrame").Visibility=Button("Take").Visibility=Button("CameraGuide").Visibility=Visibility.Collapsed;
            Button("RetryCamera").Visibility=Visibility.Visible;
            Button("PickPhoto").Content="Choose photo…";
            Button("PickPhoto").Visibility=Caps.Images ? Visibility.Visible : Visibility.Collapsed;
            Label("PhotoHint").Text=message;
        }

        internal async Task ReviewPhoto(string path)
        {
            if (!PanelOpen("CameraOverlay") || !Caps.Images) return;
            cameraStop?.Cancel();
            var current=cameraStop=new CancellationTokenSource();
            Cameras.Visibility=Visibility.Collapsed;
            CameraUnavailable("Opening photo…");
            Button("PickPhoto").Visibility=Button("RetryCamera").Visibility=Visibility.Collapsed;
            var caps=Caps;
            try {
                BitmapSource image=null;
                var file=await Task.Run(()=>{
                    if (new FileInfo(path).Length>Attachment.MaxBytes) throw new IOException("Choose a photo up to 32 MiB.");
                    return new Attachment(path,File.ReadAllBytes(path),caps,review:frame=>image=frame);
                },current.Token);
                if (current.IsCancellationRequested) return;
                pickedPhoto=file;
                Viewfinder.Source=image;
                PhotoActions(true);
                Button("PickPhoto").Content="Choose another…";
                Button("PickPhoto").Visibility=Visibility.Visible;
                Label("PhotoHint").Text="Sending your message will share the original file with "+
                    (server==null ? "the local model." : server.Address+".");
                Button("UsePhoto").Focus();
            } catch (Exception ex) {
                if (!current.IsCancellationRequested) CameraUnavailable(ex is NotSupportedException || ex is FileFormatException ?
                    "Can’t preview this photo. Try a JPEG or PNG, or attach the file in chat." : ex.Message);
            } finally {
                if (cameraStop==current) cameraStop=null;
                current.Dispose();
            }
        }

        async Task OpenCamera()
        {
            if (Busy || Editing || Options.Raw) return;
            FullWindow();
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
                if (!current.IsCancellationRequested) CameraUnavailable(ex.Message);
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
                        bool first=Viewfinder.Source==null;
                        Viewfinder.Source=frame;
                        if (!first) return;
                        Button("CameraGuide").IsEnabled=Button("Take").IsEnabled=true;
                        Label("PhotoHint").Text=Caps.Images ? "Live preview stays on this PC. Take a photo to review it." :
                            "You can save a photo here. To ask about it, choose a vision model.";
                    });
                },current.Token)));
            } catch (Exception ex) {
                if (!current.IsCancellationRequested) {
                    CameraUnavailable(ex is IOException ? ex.Message :
                        "Can’t open this camera. Check Windows camera permissions and close other camera apps.");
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
                byte[] data=null;
                if (pickedPhoto==null) {
                    var encoder=new JpegBitmapEncoder {QualityLevel=90};
                    encoder.Frames.Add(BitmapFrame.Create((BitmapSource)Viewfinder.Source));
                    using (var output=new MemoryStream()) { encoder.Save(output); data=output.ToArray(); }
                }
                if (save && server==null && pickedPhoto==null) {
                    string file=creations.Save(Folder(History),"Photo",".jpg",data);
                    ParkDraft();
                    History.Add(new Turn("user",KeepPhotoPrompt));
                    History.Add(new Turn("assistant","Your photo is saved locally.") { Creation=file });
                    CloseCapture();
                    KeepChat(History);
                } else {
                    AddFiles(new[] {pickedPhoto ?? new Attachment("Photo.jpg",data,Caps)});
                    CloseCapture();
                    if (ask) OpenVoice();
                }
            } catch (Exception ex) { Label("PhotoHint").Text=ex.Message; }
        }

        internal static string VoiceSetupHint(bool talk,bool needsModel,bool ready,bool mic,bool recordingReady,
            string subject,string share,bool hasServer,bool savedEnabled,bool hasOutput)
        {
            bool canImport=!mic && recordingReady;
            bool recordingOnly=!needsModel && canImport;
            bool silent=!needsModel && ready && !hasOutput;
            bool recordingDraft=needsModel && canImport;
            return recordingDraft ? "No microphone found. Open a recording to make a draft, or choose a model for chat." :
                needsModel ? (ready && mic ? "Choose a model to talk with, or dictate a draft on this PC." :
                "Choose a model for chat. You can set up speech after it loads.") :
                recordingOnly ? "No microphone found. Connect one and reopen Voice, or transcribe a recording on this PC. You can review the draft before sending." :
                !ready ? "Install or choose a microphone model in Speech settings." :
                !mic ? "Connect a microphone and reopen Voice. To import a recording, install Whisper Small or select Cohere in Speech settings." :
                silent && talk ? "Connect speakers or headphones for voice chat. You can still dictate a draft for review." :
                !talk ? "Speak, then pause. Your words will go into your draft for review. Nothing is sent." :
                "Pause to send "+subject+" to "+share+". Arcane listens again after each reply. "+
                (hasServer ? "Microphone audio stays on this PC. " : savedEnabled ? "Text chats may be saved. " : "")+
                "Dictate adds words to your draft without sending.";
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
            bool ready=RecognitionReady, mic=Microphone.HasInput;
            bool canImport=!mic && RecordingReady;
            recordingOnly=!needsModel && canImport;
            bool silent=!needsModel && ready && !Microphone.HasOutput;
            dictateOnly=!talk || silent;
            bool recordingDraft=needsModel && canImport;
            Label("VoiceHint").Text=VoiceSetupHint(talk,needsModel,ready,mic,RecordingReady,subject,share,server!=null,saved.Enabled,Microphone.HasOutput);
            Get<ProgressBar>("VoiceLevel").Visibility=Visibility.Collapsed;
            Button("Dictate").Content=recordingDraft ? "Open recording" : "Dictate";
            Button("Dictate").Visibility=recordingDraft || talk && ready && mic && !silent ? Visibility.Visible : Visibility.Collapsed;
            Button("TestSpeakers").Visibility=DuplexAudio.Available && mic && Microphone.HasOutput && !Guiding ?
                Visibility.Visible : Visibility.Collapsed;
            Check("InterruptVoice").IsChecked=false;
            Check("ShortVoice").IsChecked=false;
            setupHint=Label("VoiceHint").Text;
            VoiceIdentity(dictateOnly);
            VoiceLayout(false);
            RefreshMicrophone();
            if (!dictateOnly) RefreshFleetBadgeFromBridge();
            Button("QuietVoice").Visibility=Visibility.Collapsed;
            Check("InterruptVoice").Visibility=needsModel ? Visibility.Collapsed : Button("Dictate").Visibility;
            Check("ShortVoice").Visibility=advanced && Options.SystemPrompt.Length==0 ?
                Check("InterruptVoice").Visibility : Visibility.Collapsed;
            Check("EchoCancel").Visibility=DuplexAudio.Available ? Check("InterruptVoice").Visibility : Visibility.Collapsed;
            if (!DuplexAudio.Available) Check("InterruptVoice").Content="Speak to interrupt (headphones required)";
            Button("SkipVoice").Visibility=Visibility.Collapsed;
            Button("StartVoice").Content=needsModel ? "Choose model" : recordingOnly ? "Open recording" :
                !ready || !mic ? "Speech settings" : dictateOnly ? "Dictate" : "Start listening";
            Button("StartVoice").Visibility=Visibility.Visible;
            Button("EndVoice").Content="Cancel";
            Button("EndVoice").ToolTip="Close voice (Esc)";
            Button("StartVoice").Focus();
        }

        // Keep the same model for previews and the final transcript. The warm-up
        // and actual decoding run off the audio capture thread.
        internal Func<byte[],string> MicrophoneDecoder(bool english,CancellationToken token,bool warm=false)
        {
            var pack=services.CohereModel!=null ? speech.RecordingPack(services.CohereModel) : speech.Recognizer(english,services.TinyAsr);
            var language=pack.Cohere ? services.CohereLanguage : null;
            string endpoint=!pack.Cohere && pack!=speech.TinyAsr ? services.Native : null;
            bool canNative=!string.IsNullOrEmpty(endpoint);
            bool NativeReady() => english ? speech.HasNativeStt(endpoint,token) : speech.HasNativeMultilingualStt(endpoint,token);
            Task ready=Task.CompletedTask;
            if (warm) {
                if (canNative) {
                    ready=Task.Run(()=>{
                        if (!NativeReady() && pack.Ready && !pack.Loaded)
                            pack.Run(Array.Empty<byte>(),_=>{},token,language);
                    },token);
                } else if (!pack.Loaded) {
                    ready=Task.Run(()=>pack.Run(Array.Empty<byte>(),_=>{},token,language),token);
                }
            }
            return data=>{
                if (canNative && NativeReady()) {
                    string nativeLanguage=english ? (speech.HasNativeMultilingualStt(endpoint,token) ? "en" : null) : "auto";
                    try { return speech.TranscribeFromServer(endpoint,data,token,nativeLanguage); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception) { } // Fall back silently to local Whisper on any server error.
                }
                ready.GetAwaiter().GetResult();
                return speech.LiveWords(data,english,token,pack,language);
            };
        }

        internal LiveTranscript MicrophoneTranscript(bool english,CancellationToken token,Action<string> display,bool warm=false)
        {
            if (services.CohereModel!=null)
                return new LiveTranscript(MicrophoneDecoder(false,token,warm),display,token) { AfterPause=true };
            var pack=speech.Recognizer(english,services.TinyAsr,services.StreamingAsr);
            return pack.Streaming ? new LiveTranscript(pack,display,token) :
                new LiveTranscript(MicrophoneDecoder(english,token,warm),display,token);
        }

        async Task BeginVoice(bool dictate)
        {
            if (voiceStop!=null || Busy || !PanelOpen("VoiceOverlay")) return;
            if (!dictate && model==null && server==null) { CloseCapture(); ShowLibrary(true); return; }
            if (!RecognitionReady || !Microphone.HasInput) {
                CloseCapture(); ServicesPanel(true);
                Get<TabControl>("ServiceTabs").SelectedIndex=1;
                return;
            }
            bool handsFree=!dictate && Check("InterruptVoice").IsChecked==true;
            bool clean=handsFree && DuplexAudio.Available && Check("EchoCancel").IsChecked==true;
            DuplexAudio duplex=null;
            bool offer=Guiding && !dictate && Check("OfferTip").IsChecked==true;
            ListeningControls(dictate);
            var current=voiceStop=new CancellationTokenSource();
            ArmVoiceKey();
            var token=current.Token;
            var input=voiceInput=dictate ? null : new VoiceInput(advanced);
            VoiceIdentity(dictate);
            VoiceLayout(!dictate);
            RefreshMicrophone();
            Task<string> next=null;
            bool interrupted=false;
            try {
                if (clean) duplex=await Task.Run(()=>new DuplexAudio(),token);
                token.ThrowIfCancellationRequested();
                if (!dictate) StartFleetWatch(token,duplex);
                if (Guiding && !dictate) {
                    if (offer) tip=new GuideChange();
                    guideFrame=null;
                    _=Watch(token);
                }
                var speechReady=dictate || (services.Voice==Speech.Auto && !string.IsNullOrEmpty(services.Native))
                    ? Task.CompletedTask : WarmVoice(services.Voice,token);
                async Task<string> Listen(bool duringReply)
                {
                    var replying=duringReply ? replyAudio : null;
                    string follow=null;
                    int misses=0;
                    bool repeat=false;
                    while (true) {
                        string words;
                        try {
                            words=follow ?? await (input==null ? Capture(replying,repeat,token) :
                                input.Read(token,ct=>Capture(replying,repeat,ct)));
                        }
                        catch (NoWords ex) when (handsFree && misses++<2) { repeat=ex.Overlap; continue; }
                        repeat=false;
                        follow=null;
                        if (dictate || words==null) return words;
                        if (CheckIn.End(words)) { CloseCapture(); token.ThrowIfCancellationRequested(); }
                        if (CheckIn.Quiet(words)) {
                            if (replying!=null && replying==replyAudio) replying.Cancel();
                            continue;
                        }
                        if (!CheckIn.Aside(words)) {
                            // The volume threshold muted speech. Only a completed
                            // replacement question may cancel the original turn.
                            if (replying!=null && replying==replyAudio && replying.IsCancellationRequested && Busy) Stop();
                            return words;
                        }
                        Label("VoiceTitle").Text="Checking progress…";
                        Label("VoiceHint").Text="Your work continues. Microphone off.";
                        ShowVoiceText(words);
                        string summary;
                        if (CheckIn.Switch(words)) {
                            var switched=await SwitchProjectByVoice(words,token);
                            summary=switched.summary;
                            if (switched.opened) {
                                VoiceIdentity();
                                if (!CanTalk) { CloseCapture(); Notice(summary+" Review the draft before speaking again."); return null; }
                            }
                        } else summary=await QuickStatus(words,null,token);
                        token.ThrowIfCancellationRequested();
                        Label("VoiceTitle").Text="Check in";
                        ShowVoiceText(summary);
                        if (handsFree) {
                            Label("VoiceHint").Text="Mic on. Speak to interrupt or ask another question.";
                            try { follow=await ReadAside(summary,ShowVoiceText,token,duplex,input); }
                            catch (NoWords ex) when (misses++<2) { repeat=ex.Overlap; }
                        } else {
                            try { await Task.Run(()=>SpeakNow(summary,LocalVoice,"",token),token); }
                            catch (Exception) when (!token.IsCancellationRequested) { Notice("Progress is available in Check in."); }
                        }
                        // Stay muted until the next ordinary question. Keep the
                        // reference so a follow-up can still replace this reply.
                        if (replying!=replyAudio) replying=null;
                    }
                }

                async Task<string> Capture(CancellationTokenSource replying,bool repeat,CancellationToken micToken)
                {
                    bool duringReply=replying!=null && !replying.IsCancellationRequested;
                    string hint=dictate ? "Pause to add your words to the draft." :
                        "Pause to send"+(Guiding ? " your words and this view" : "")+(server==null ? "" : " to "+server.Address)+". Listening ends after 15 quiet seconds.";
                    void Listening() {
                        Label("VoiceWords").Text="";
                        Label("VoiceTitle").Text=repeat ? "Please repeat" : dictate ? "Dictating…" : "Listening…";
                        Label("VoiceHint").Text=repeat ? "I missed part of that. Nothing was sent. Mic on. "+hint : hint;
                    }
                    if (offer && !duringReply) hint+=" One extra view can be shared for a tip.";
                    if (!duringReply) Listening();
                    var meter=Get<ProgressBar>("VoiceLevel");
                    meter.Value=0;
                    meter.Visibility=Visibility.Visible;
                    IProgress<double> level=new Progress<double>(value=>{ if (!micToken.IsCancellationRequested) meter.Value=value; });
                    bool listening=true;
                    var transcript=MicrophoneTranscript(!dictate && services.EnglishVoice,micToken,
                        partial=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                            if (listening && !micToken.IsCancellationRequested) {
                                if (!string.IsNullOrWhiteSpace(partial)) { voiceUserSpeaking=true; InterruptFleetSpeech(); }
                                ShowVoiceText(partial);
                            }
                        })),warm:true);
                    input?.Track(transcript);
                    if (!transcript.Streaming) transcript.Captured=()=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if (!listening || micToken.IsCancellationRequested) return;
                        meter.Visibility=Visibility.Collapsed;
                        Label("VoiceTitle").Text="Transcribing…";
                        Label("VoiceHint").Text="On this PC";
                    }));
                    Action interrupt=null;
                    if (duringReply) interrupt=()=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if (!listening || micToken.IsCancellationRequested) return;
                        interrupted=true;
                        voiceInterrupted=true;
                        voiceUserSpeaking=true;
                        InterruptFleetSpeech();
                        if (replying==replyAudio) replying.Cancel();
                        Button("QuietVoice").Visibility=Visibility.Collapsed;
                        Listening();
                    }));
                    var detector=duringReply ? null : tip;
                    var reply=duringReply ? replying.Token : CancellationToken.None;
                    try {
                        var text=await Microphone.Listen(micToken,level.Report,dictate,transcript,interrupt,
                            ()=>detector?.Ready==true,reply,duplex);
                        micToken.ThrowIfCancellationRequested();
                        if (text==null && !(detector?.Ready==true && Guiding && offer))
                            throw new IOException("The view changed again. Start sharing to try again.");
                        return text;
                    } finally {
                        listening=false;
                        voiceUserSpeaking=false;
                        meter.Visibility=Visibility.Collapsed;
                    }
                }
                while (!token.IsCancellationRequested) {
                    string text=await (next ?? Listen(false));
                    token.ThrowIfCancellationRequested();
                    next=null;
                    if (dictate) { InsertTranscript(text); return; }
                    if (text!=null && (ReviewMemory(text,true) || QuestionRequest(text,true))) return;
                    bool automatic=text==null;
                    tip=null;
                    if (automatic) {
                        offer=false;
                        text="[Guide tip] Suggest one useful next step for this new view.";
                    }
                    Action monitor=null;
                    if (handsFree) monitor=()=>{ interrupted=false; voiceInterrupted=false; next=Listen(true); };
                    voiceInterrupted=false;
                    // Hold one playback queue for the turn. The next phrase can be
                    // synthesized while the previous buffers are still playing.
                    Speaker player=null;
                    var timing=input?.TakeTiming();
                    if (automatic) timing=null;
                    try {
                        await VoiceTurn(text,token,(part,voice,endpoint,ct)=>{
                            speechReady.GetAwaiter().GetResult();
                            ct.ThrowIfCancellationRequested();
                            if (player==null) player=new Speaker(ct,duplex);
                            speech.Speak(part,voice,endpoint,(rate,bytes)=>{
                                timing?.Audio(bytes.Length);
                                player.Write(rate,bytes);
                            },ct);
                        },monitor,automatic,()=>player?.Finish(),timing);
                    } finally {player?.Dispose();}
                    if (!token.IsCancellationRequested && timing!=null && PanelOpen("VoiceOverlay"))
                        VoiceLatency.Show(Label("VoiceLatencyLabel"),timing);
                    if (offer && Guiding && !token.IsCancellationRequested) tip=new GuideChange();
                    if (input?.Muted==true) {
                        Label("VoiceTitle").Text="Listening paused";
                        Label("VoiceHint").Text="Resume the microphone to ask another question.";
                    }
                    if (next==null) await Task.Delay(160,token);
                    else if (!next.IsCompleted && !interrupted && !input.Muted) {
                        Label("VoiceWords").Text="";
                        Label("VoiceTitle").Text="Listening…";
                        Label("VoiceHint").Text=Guiding ? "Pause to send your words and this view." : "Pause to send.";
                    }
                }
            } catch (Exception ex) {
                if (!token.IsCancellationRequested) {
                    CloseCapture();
                    Notice(ex.Message);
                }
            } finally {
                current.Cancel(); // Also stop an outstanding voice listener if the turn failed.
                StopFleetWatch();
                voiceUserSpeaking=false;
                voiceInterrupted=false;
                if (next!=null) {
                    try { await next; } catch (Exception) { } // The turn's error was already reported.
                }
                duplex?.Dispose();
                ReleaseVoiceKey();
                voiceInput=null;
                RefreshMicrophone();
                voiceStop=null;
                current.Dispose();
            }
        }

        internal void ListeningControls(bool dictate)
        {
            Button("StartVoice").Visibility=Button("Dictate").Visibility=Visibility.Collapsed;
            Check("InterruptVoice").Visibility=Check("ShortVoice").Visibility=Check("EchoCancel").Visibility=
                Button("TestSpeakers").Visibility=Visibility.Collapsed;
            Check("OfferTip").Visibility=Visibility.Collapsed;
            Button("EndVoice").Content=dictate ? "Cancel" : Guiding ? "Stop sharing" : "Stop voice chat";
            Button("EndVoice").ToolTip="End the current voice session (Esc)";
            Button("EndVoice").Focus();
        }

        async Task WarmVoice(string voice,CancellationToken token)
        {
            var pack=speech.VoicePack(voice);
            if (pack==null || !pack.Ready || pack.Loaded) return;
            if (pack==speech.Kokoro && !string.IsNullOrEmpty(services.Native) &&
                await Task.Run(()=>speech.HasNativeVoice(services.Native,Speech.KokoroVoices[voice],token),token))
                return;
            var request=pack==speech.Kokoro ? System.Text.Encoding.UTF8.GetBytes(Speech.KokoroVoices[voice]+"\n") : Array.Empty<byte>();
            try { await Task.Run(()=>pack.Run(request,_=>{},token),token); }
            catch (Exception) { } // Playback handles pack errors and cancellation.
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

        internal async Task VoiceTurn(string text,CancellationToken token,Action<string,string,string,CancellationToken> play,
            Action monitor=null,bool automatic=false,Action drain=null,VoiceLatency timing=null)
        {
            token.ThrowIfCancellationRequested();
            if (!CanTalk || string.IsNullOrWhiteSpace(text)) throw new IOException("Review your draft before continuing.");
            if (!automatic) {
                var bridge=EnsureFleetBridge();
                if (bridge!=null) {
                    FleetIntent fleet=null;
                    if (pendingFleetSend!=null) {
                        var decision=FleetRouter.ParseConfirmation(text);
                        var queued=pendingFleetSend;
                        pendingFleetSend=null;
                        if (decision==true) {
                            fleet=await Task.Run(()=>FleetRouter.Dispatch(queued,bridge),token);
                        } else if (decision==false) {
                            fleet=new FleetIntent { Action=FleetAction.Clarify, PeerId=queued.PeerId, Speech="Cancelled. Nothing was sent." };
                        }
                    }
                    if (fleet==null) {
                        var routed=await Task.Run(()=>{
                            var roster=bridge.GetRoster();
                            var intent=FleetRouter.Route(text,roster);
                            if (intent==null) return Tuple.Create<FleetIntent,FleetRoster>(null,roster);
                            if (intent.Action==FleetAction.Inbox)
                                return Tuple.Create(new FleetIntent {
                                    Action=FleetAction.Inbox,
                                    Speech=FleetRouter.SummarizeInbox(bridge.ReadPendingReplies(consume:false),roster)
                                },roster);
                            if (intent.Sends && !ConfirmFleetSends)
                                return Tuple.Create(FleetRouter.Dispatch(intent,bridge),roster);
                            return Tuple.Create(intent,roster);
                        },token);
                        fleet=routed.Item1;
                        if (fleet!=null && fleet.Sends && ConfirmFleetSends) {
                            pendingFleetSend=fleet;
                            fleet=new FleetIntent {
                                Action=FleetAction.Clarify,
                                PeerId=fleet.PeerId,
                                Speech=FleetRouter.ConfirmPrompt(fleet,routed.Item2)
                            };
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    if (fleet!=null) {
                        await VoiceFleetTurn(text,fleet,bridge,token,play,monitor,drain,timing);
                        return;
                    }
                }
            }
            ShowVoiceText(text);
            Label("VoiceTitle").Text="Thinking…";
            Label("VoiceHint").Text=monitor==null ? "Microphone off" : "Microphone on. Speak to interrupt.";
            if (!Guiding) {
                Get<Image>("VoicePhoto").Source=null;
                Label("VoiceIcon").Visibility=companion && voiceInput!=null ? Visibility.Collapsed : Visibility.Visible;
            }
            int before=History.Count;
            var opt=services;
            using (var audio=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                replyAudio=audio;
                Button("SkipVoice").Visibility=Visibility.Visible;
                Button("QuietVoice").Visibility=Visibility.Visible;
                liveSpeech=new LiveSpeech(part=>play(part,opt.Voice,opt.Native,audio.Token),()=>{
                    Label("VoiceTitle").Text="Speaking…";
                    Label("VoiceHint").Text=monitor==null || voiceInput?.Muted==true ?
                        "The microphone is off." : "Microphone on. Speak to interrupt.";
                },audio.Token,timing);
                try {
                    // An automatic tip can never ask an app to do work.
                    if (automatic) {
                        if (!Guiding || Check("OfferTip").IsChecked!=true) throw new IOException("Automatic tips are off.");
                        Check("OfferTip").IsChecked=false;
                    }
                    if (Guiding && guideFrame==null) throw new IOException("The view isn’t ready. Please try again.");
                    // Arm the microphone during first-token latency as well as playback.
                    monitor?.Invoke();
                    await Run(text,spoken:true,view:guideFrame,allowApps:!automatic);
                    if (PanelOpen("VoiceOverlay")) VoiceIdentity();
                    audio.Token.ThrowIfCancellationRequested();
                    if (History.Count!=before+2) throw new IOException(Label("Notice").Text);
                    var reply=History[History.Count-1];
                    if (reply.Calls.Count!=0)
                        throw new IOException("Voice chat paused. Review the requested tool in chat.");
                    if (reply.HitReplyLimit>0)
                        throw new IOException("Voice chat paused at the "+reply.HitReplyLimit.ToString("N0")+
                            "-token reply limit. Ask for a shorter answer or raise the reply limit.");
                    if (string.IsNullOrWhiteSpace(reply.Text) && !string.IsNullOrWhiteSpace(reply.Reasoning))
                        throw new IOException("Voice chat paused before a final answer. Check the reply limit and thinking setting.");
                    if (string.IsNullOrWhiteSpace(reply.Text) || reply.Notice!=null)
                        throw new IOException("Voice chat paused. Check the last response in chat.");
                    liveSpeech.Push(reply.Text,true);
                    await liveSpeech.Complete;
                    if (drain!=null) await Task.Run(drain,audio.Token);
                } catch (Exception) when (audio.IsCancellationRequested) {
                    token.ThrowIfCancellationRequested();
                } finally {
                    audio.Cancel();
                    try { await liveSpeech.Complete; } catch (Exception) { }
                    liveSpeech=null;
                    replyAudio=null;
                    Button("QuietVoice").Visibility=Visibility.Collapsed;
                    Button("SkipVoice").Visibility=Visibility.Collapsed;
                }
            }
        }

        async Task VoiceFleetTurn(string text,FleetIntent fleet,FleetBridge bridge,CancellationToken token,
            Action<string,string,string,CancellationToken> play,Action monitor,Action drain,VoiceLatency timing)
        {
            InterruptFleetSpeech();
            string targetLabel=FleetTargetLabel(fleet,bridge);
            string previousTarget=customVoiceTarget;
            SetTargetLabel(targetLabel);
            RefreshFleetBadgeFromBridge();
            ShowVoiceText(fleet.Speech);
            AddFleetMessage("You · "+targetLabel,text,user:true);
            AddFleetMessage(targetLabel,fleet.Speech,user:false);
            Label("VoiceTitle").Text="Fleet";
            Label("VoiceHint").Text=monitor==null ? "Microphone off" : "Microphone on. Speak to interrupt.";
            if (!Guiding) {
                Get<Image>("VoicePhoto").Source=null;
                Label("VoiceIcon").Visibility=companion && voiceInput!=null ? Visibility.Collapsed : Visibility.Visible;
            }
            var opt=services;
            using (var audio=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                replyAudio=audio;
                Button("SkipVoice").Visibility=Visibility.Visible;
                Button("QuietVoice").Visibility=Visibility.Visible;
                liveSpeech=new LiveSpeech(part=>play(part,opt.Voice,opt.Native,audio.Token),()=>{
                    Label("VoiceTitle").Text="Speaking…";
                    Label("VoiceHint").Text=monitor==null || voiceInput?.Muted==true ?
                        "The microphone is off." : "Microphone on. Speak to interrupt.";
                },audio.Token,timing);
                try {
                    monitor?.Invoke();
                    if (!string.IsNullOrWhiteSpace(fleet.Speech)) {
                        liveSpeech.Push(fleet.Speech,true);
                        await liveSpeech.Complete;
                        if (drain!=null) await Task.Run(drain,audio.Token);
                    }
                } catch (Exception) when (audio.IsCancellationRequested) {
                    token.ThrowIfCancellationRequested();
                } finally {
                    audio.Cancel();
                    try { await liveSpeech.Complete; } catch (Exception) { }
                    liveSpeech=null;
                    replyAudio=null;
                    Button("QuietVoice").Visibility=Visibility.Collapsed;
                    Button("SkipVoice").Visibility=Visibility.Collapsed;
                    if (string.Equals(customVoiceTarget,targetLabel,StringComparison.Ordinal))
                        SetTargetLabel(previousTarget);
                }
            }
        }
    }
}
