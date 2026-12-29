using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        VoiceInput voiceInput;
        string setupHint;
        double pinnedChatHeight;
        Brush dimVoiceBackground;

        void InitializeVoicePanel()
        {
            dimVoiceBackground=Get<Grid>("VoiceOverlay").Background;
            Button("FloatVoice").Click+=(_,e)=>ToggleCompanion();
            Button("VoiceProgress").Click+=(_,e)=>OpenCheckIn();
            Window.PreviewKeyDown+=(_,e)=>{
                if (!PanelOpen("VoiceOverlay") || e.Key!=Key.B ||
                    Keyboard.Modifiers!=(ModifierKeys.Control|ModifierKeys.Shift)) return;
                e.Handled=true;
                if (!e.IsRepeat) OpenCheckIn();
            };
            Button("MuteVoiceMic").Click+=(_,e)=>{
                if (voiceInput==null || voiceStop==null) return;
                voiceInput.SetMuted(!voiceInput.Muted);
                RefreshMicrophone();
                if (!voiceInput.Muted || replyAudio!=null && !replyAudio.IsCancellationRequested) return;
                Label("VoiceTitle").Text="Listening paused";
                Label("VoiceHint").Text="Your unfinished words were discarded.";
                ShowVoiceText("");
            };
            Button("QuietVoice").Click+=(_,e)=>{
                if (replyAudio==null || replyAudio.IsCancellationRequested) return;
                replyAudio.Cancel();
                Button("QuietVoice").Visibility=Visibility.Collapsed;
                Label("VoiceTitle").Text="Reply silenced";
                Label("VoiceHint").Text="The answer continues in chat.";
            };
            void Explain(object sender,RoutedEventArgs e) {
                if (voiceStop!=null || Guiding || setupHint==null) return;
                Label("VoiceHint").Text=Check("InterruptVoice").IsChecked==true ?
                    setupHint.Replace("Arcane listens again after each reply.",
                        "The microphone stays on during replies. Speak to interrupt.") : setupHint;
            }
            Check("InterruptVoice").Checked+=Explain;
            Check("InterruptVoice").Unchecked+=Explain;
        }

        void RefreshMicrophone()
        {
            bool muted=voiceInput?.Muted==true;
            Button("MuteVoiceMic").Visibility=voiceInput!=null ? Visibility.Visible : Visibility.Collapsed;
            Button("MuteVoiceMic").Content=muted ? "Resume mic" : "Mute mic";
            Button("MuteVoiceMic").ToolTip=muted ? "Start listening again on this PC" :
                "Mute the microphone and discard unfinished speech. Your current answer continues.";
            Get<Border>("VoiceMuted").Visibility=muted ? Visibility.Visible : Visibility.Collapsed;
            if (muted) {
                Get<ProgressBar>("VoiceLevel").Visibility=Visibility.Collapsed;
                if (replyAudio!=null && !replyAudio.IsCancellationRequested)
                    Label("VoiceHint").Text="The answer continues in chat.";
            }
        }

        void VoiceIdentity(bool draft=false)
        {
            string place=draft ? "Dictation on this PC" : server!=null ? "Model on "+server.Address :
                model!=null ? "Model on this PC" : "Voice on this PC";
            string name=draft ? "" : server?.Model ?? Path.GetFileNameWithoutExtension(model);
            var destination=Label("VoiceDestination");
            destination.Text=place+(string.IsNullOrEmpty(name) ? "" : "  ·  "+name);
            destination.ToolTip=destination.Text;
            var source=Label("VoiceSource");
            string view=draft ? "Draft only" : selectedCamera!=null ? "Camera with each question" :
                selectedView!=null ? "Window with each question" : pending.Count!=0 ?
                    (pending.Count==1 ? "Photo with first question" : "Photos with first question") :
                History.Any(t=>t.Files.Count!=0) ? "Media in chat" : "No screen sharing";
            var warning=host!=null && !sessionRegistered ? "Stop before locking Windows  ·  " : "";
            source.Text=warning+view+"  ·  "+(workspace==null ? "" : workspace.Name+"  ·  ")+"Speech recognition on this PC";
            var sharing=draft ? null : selectedCamera?.Name ?? selectedView?.ToString();
            source.ToolTip=string.IsNullOrWhiteSpace(sharing) ? source.Text :
                source.Text+Environment.NewLine+new string(sharing.Where(c=>!char.IsControl(c)).Take(160).ToArray());
        }

        void VoiceLayout(bool active)
        {
            var card=Get<Border>("VoiceCard");
            card.Margin=new Thickness(companion ? 0 : 10);
            card.Padding=new Thickness(companion ? 14 : 18);
            Get<Grid>("VoiceOverlay").Background=companion ? Brushes.White : dimVoiceBackground;
            if (Get<Image>("VoicePhoto").Source==null)
                Label("VoiceIcon").Visibility=companion && active ? Visibility.Collapsed : Visibility.Visible;
            Get<ScrollViewer>("VoiceScroll").MaxHeight=companion && active ? 76 : 134;
            Button("FloatVoice").Content=companion ? "Expand" : "Float";
            Button("FloatVoice").ToolTip=companion ? "Return to the full window" :
                "Keep voice above other apps (Ctrl+Alt+Space)";
            if (companion && active) {
                if (pinnedChatHeight==0) {
                    pinnedChatHeight=Window.Height;
                    Window.MinHeight=320;
                    Window.Height=376;
                }
            } else RestoreVoiceSize();
        }

        void RestoreVoiceSize()
        {
            if (pinnedChatHeight==0) return;
            if (companion) {
                Window.MinHeight=440;
                Window.Height=pinnedChatHeight;
            }
            pinnedChatHeight=0;
        }
    }
}
