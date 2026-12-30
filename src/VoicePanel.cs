using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        VoiceInput voiceInput;
        string setupHint;
        double pinnedChatHeight;
        Brush dimVoiceBackground;
        string customVoiceTarget;
        int fleetOnlinePeers, fleetNeedsAttention, fleetConflicts;
        DateTime fleetUpdated;
        EventHandler voiceTitleChanged;
        readonly AttentionTracker attentionTracker = new AttentionTracker();
        readonly DropShadowEffect companionStripShadow = new DropShadowEffect {
            Color = Color.FromRgb(0x29, 0x1F, 0x55),
            Opacity = 0.14,
            ShadowDepth = 4,
            BlurRadius = 18
        };

        internal int NeedsAttentionCount => attentionTracker.NeedsAttentionCount;
        internal bool VoiceCompanionNonBlocking =>
            companion && PanelOpen("VoiceOverlay") &&
            Get<Grid>("VoiceOverlay").Background == null &&
            Get<Grid>("Workspace").IsEnabled;

        void InitializeVoicePanel()
        {
            dimVoiceBackground=Get<Grid>("VoiceOverlay").Background;
            Button("FloatVoice").Click+=(_,e)=>ToggleCompanion();
            Button("VoiceProgress").Click+=(_,e)=>OpenCheckIn();
            Button("VoiceFleetBadge").Click+=(_,e)=>OpenCheckIn(
                fleetNeedsAttention>0 || fleetConflicts>0 ? "What needs my attention?" : "List computers");
            Button("OpenVoiceAttention").Click+=(_,e)=>OpenCheckIn("What needs my attention?");
            Button("DismissVoiceAttention").Click+=(_,e)=>Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
            var titleBlock=Label("VoiceTitle");
            var titleDescriptor=DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
            voiceTitleChanged=(_,e)=>SyncVoiceState();
            titleDescriptor?.AddValueChanged(titleBlock,voiceTitleChanged);
            Window.Closed+=(_,e)=>{
                if (titleDescriptor!=null && voiceTitleChanged!=null)
                    titleDescriptor.RemoveValueChanged(titleBlock,voiceTitleChanged);
            };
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
            RefreshTargetPill();
            SyncVoiceState();
        }

        static SolidColorBrush Tint(byte r,byte g,byte b) => new SolidColorBrush(Color.FromRgb(r,g,b));

        internal void SetTargetLabel(string target)
        {
            if (!Window.Dispatcher.CheckAccess()) {
                Window.Dispatcher.BeginInvoke(new Action(()=>SetTargetLabel(target)));
                return;
            }
            customVoiceTarget=string.IsNullOrWhiteSpace(target) ? null : target.Trim();
            RefreshTargetPill();
        }

        internal void SetFleetBadge(int onlinePeers,int needsAttention,int conflicts)
        {
            if (!Window.Dispatcher.CheckAccess()) {
                Window.Dispatcher.BeginInvoke(new Action(()=>SetFleetBadge(onlinePeers,needsAttention,conflicts)));
                return;
            }
            fleetOnlinePeers=Math.Max(0,onlinePeers);
            fleetNeedsAttention=Math.Max(0,needsAttention);
            fleetConflicts=Math.Max(0,conflicts);
            fleetUpdated=DateTime.Now;
            ApplyAttentionBadge(fleetOnlinePeers,fleetNeedsAttention,fleetConflicts);
            string notice=attentionTracker.FormatProactiveNotice(fleetOnlinePeers,fleetNeedsAttention,fleetConflicts);
            if (!string.IsNullOrEmpty(notice)) ShowProactiveBanner(notice);
            else if (fleetNeedsAttention==0 && fleetConflicts==0)
                Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
        }

        internal string NotifyProactiveAttention(CheckIn snapshot)
        {
            string notice=attentionTracker.FormatProactiveNotice(snapshot);
            if (!Window.Dispatcher.CheckAccess()) {
                Window.Dispatcher.BeginInvoke(new Action(()=>ApplyProactiveSnapshot(snapshot,notice)));
                return notice;
            }
            ApplyProactiveSnapshot(snapshot,notice);
            return notice;
        }

        void ApplyProactiveSnapshot(CheckIn snapshot,string notice)
        {
            if (snapshot==null) {
                Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
                return;
            }
            if (fleetUpdated==default(DateTime))
                ApplyAttentionBadge(snapshot.OnlinePeerCount,snapshot.NeedCount+(snapshot.Fleet?.NeedsAttention ?? 0),snapshot.ConflictCount);
            if (!string.IsNullOrEmpty(notice)) ShowProactiveBanner(notice);
            else if (snapshot.NeedsAttentionCount==0)
                Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
        }

        void ShowProactiveBanner(string notice)
        {
            Label("VoiceAttentionText").Text=notice;
            Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Visible;
        }

        void ApplyAttentionBadge(int onlinePeers,int needsAttention,int conflicts)
        {
            var badge=Button("VoiceFleetBadge");
            var text=Label("VoiceFleetLabel");
            var checkButton=Button("VoiceProgress");
            if (onlinePeers==0 && needsAttention==0 && conflicts==0) {
                badge.Visibility=Visibility.Collapsed;
                text.Text="";
                checkButton.ToolTip="Check project activity without interrupting (Ctrl+Shift+B)";
                return;
            }
            string label;
            if (needsAttention>0 && conflicts>0)
                label="Needs you ("+needsAttention+") · "+conflicts+(conflicts==1 ? " conflict" : " conflicts");
            else if (conflicts>0)
                label=conflicts+(conflicts==1 ? " conflict" : " conflicts");
            else if (needsAttention>0)
                label="Needs you ("+needsAttention+")";
            else
                label=onlinePeers==1 ? "1 peer online" : onlinePeers+" peers online";
            text.Text=label;
            badge.Visibility=Visibility.Visible;
            AutomationProperties.SetName(badge,label);
            string detail=(onlinePeers==1 ? "1 peer online" : onlinePeers+" peers online")+" · "+
                needsAttention+" needing attention · "+
                (conflicts==1 ? "1 conflict" : conflicts+" conflicts");
            badge.ToolTip=detail+". Click to open Check in.";
            if (conflicts>0) {
                badge.Background=Tint(0xFF,0xF0,0xF2);
                badge.BorderBrush=Tint(0xE4,0xA2,0xAF);
                badge.Foreground=text.Foreground=Tint(0x9F,0x23,0x41);
                checkButton.ToolTip="Check in · "+label+" (Ctrl+Shift+B)";
            } else if (needsAttention>0) {
                badge.Background=Tint(0xFF,0xF4,0xE5);
                badge.BorderBrush=Tint(0xE8,0xC0,0x8E);
                badge.Foreground=text.Foreground=Tint(0x8A,0x4B,0x14);
                checkButton.ToolTip="Check in · "+label+" (Ctrl+Shift+B)";
            } else {
                badge.Background=Tint(0xEE,0xF8,0xF7);
                badge.BorderBrush=Tint(0xC3,0xE2,0xDF);
                badge.Foreground=text.Foreground=Tint(0x14,0x7D,0x7A);
                checkButton.ToolTip="Check project and peer activity without interrupting (Ctrl+Shift+B)";
            }
        }

        internal CheckIn.FleetSummary CurrentFleetSummary()
        {
            if (fleetUpdated==default(DateTime)) return null;
            return new CheckIn.FleetSummary {
                Room=customVoiceTarget,
                OnlinePeers=fleetOnlinePeers,
                NeedsAttention=fleetNeedsAttention,
                Conflicts=fleetConflicts,
                Updated=fleetUpdated
            };
        }

        void RefreshTargetPill(bool draft=false)
        {
            string label=!string.IsNullOrEmpty(customVoiceTarget) ? customVoiceTarget :
                draft ? "Dictation · This PC" :
                server!=null ? (!string.IsNullOrEmpty(server.Model) ? server.Model : server.Address) :
                model!=null ? Path.GetFileNameWithoutExtension(model) : "This PC";
            var pill=Get<Border>("VoiceTargetPill");
            var text=Label("VoiceTargetLabel");
            text.Text=label;
            pill.ToolTip="Active target: "+label;
            bool isFleet=!string.IsNullOrEmpty(customVoiceTarget) &&
                customVoiceTarget.IndexOf("fleet",StringComparison.OrdinalIgnoreCase)>=0;
            if (isFleet) {
                pill.Background=Tint(0xEA,0xF4,0xFF);
                pill.BorderBrush=Tint(0xC4,0xDD,0xF7);
                text.Foreground=Tint(0x1D,0x5A,0x9A);
            } else {
                pill.Background=Brush("Pale");
                pill.BorderBrush=Tint(0xDD,0xD8,0xF7);
                text.Foreground=Brush("Violet");
            }
        }

        void SyncVoiceState()
        {
            string title=Label("VoiceTitle").Text ?? "";
            string state;
            SolidColorBrush dot,bg;
            if (voiceInput?.Muted==true ||
                title.IndexOf("paused",StringComparison.OrdinalIgnoreCase)>=0 ||
                title.IndexOf("muted",StringComparison.OrdinalIgnoreCase)>=0) {
                state="Paused";
                dot=Tint(0x9A,0x6B,0x2F);
                bg=Tint(0xFF,0xF6,0xEA);
            } else if (title.IndexOf("Speaking",StringComparison.OrdinalIgnoreCase)>=0) {
                state="Speaking";
                dot=Tint(0x62,0x46,0xD7);
                bg=Tint(0xEF,0xEE,0xFA);
            } else if (title.IndexOf("Thinking",StringComparison.OrdinalIgnoreCase)>=0 ||
                title.IndexOf("Transcribing",StringComparison.OrdinalIgnoreCase)>=0 ||
                title.IndexOf("Checking",StringComparison.OrdinalIgnoreCase)>=0) {
                state="Thinking";
                dot=Tint(0x3B,0x6F,0xD8);
                bg=Tint(0xEE,0xF3,0xFF);
            } else if (title.IndexOf("Listening",StringComparison.OrdinalIgnoreCase)>=0 ||
                title.IndexOf("Dictating",StringComparison.OrdinalIgnoreCase)>=0 ||
                title.IndexOf("Please repeat",StringComparison.OrdinalIgnoreCase)>=0) {
                state="Listening";
                dot=Tint(0x18,0x86,0x4B);
                bg=Tint(0xEC,0xF9,0xF1);
            } else if (title.IndexOf("silenced",StringComparison.OrdinalIgnoreCase)>=0) {
                state="Silenced";
                dot=Tint(0x68,0x6B,0x80);
                bg=Tint(0xF1,0xF1,0xF8);
            } else if (title.IndexOf("Check in",StringComparison.OrdinalIgnoreCase)>=0) {
                state="Check in";
                dot=Tint(0x14,0x7D,0x7A);
                bg=Tint(0xEE,0xF8,0xF7);
            } else {
                state="Ready";
                dot=Tint(0x89,0x8C,0xA0);
                bg=Tint(0xF1,0xF1,0xF8);
            }
            Label("VoiceStateLabel").Text=state;
            Get<System.Windows.Shapes.Ellipse>("VoiceStateDot").Fill=dot;
            Get<Border>("VoiceStateBadge").Background=bg;
        }

        void RefreshMicrophone()
        {
            bool muted=voiceInput?.Muted==true;
            var mute=Button("MuteVoiceMic");
            mute.Visibility=voiceInput!=null ? Visibility.Visible : Visibility.Collapsed;
            mute.Content=muted ? "Resume mic" : "Mute mic";
            mute.ToolTip=muted ? "Start listening again on this PC" :
                "Mute the microphone and discard unfinished speech. Your current answer continues.";
            AutomationProperties.SetName(mute,muted ? "Resume microphone" : "Mute microphone");
            Get<Border>("VoiceMuted").Visibility=muted ? Visibility.Visible : Visibility.Collapsed;
            if (muted) {
                Get<ProgressBar>("VoiceLevel").Visibility=Visibility.Collapsed;
                if (replyAudio!=null && !replyAudio.IsCancellationRequested)
                    Label("VoiceHint").Text="The answer continues in chat.";
            }
            SyncVoiceState();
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
            RefreshTargetPill(draft);
        }

        void VoiceLayout(bool active)
        {
            bool compact=companion && active;
            var card=Get<Border>("VoiceCard");
            var overlay=Get<Grid>("VoiceOverlay");
            // When floated in companion mode, never dim or block clicks on the main workspace.
            overlay.Background=companion ? null : dimVoiceBackground;
            if (PanelOpen("VoiceOverlay")) Get<Grid>("Workspace").IsEnabled=companion;
            card.VerticalAlignment=companion ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            card.Margin=companion ? new Thickness(10,0,10,10) : new Thickness(10);
            card.Padding=companion ? new Thickness(12,10,12,10) : new Thickness(18);
            card.BorderBrush=companion ? Brush("Line") : Brushes.Transparent;
            card.BorderThickness=companion ? new Thickness(1) : new Thickness(0);
            card.Effect=companion ? companionStripShadow : null;
            Label("VoiceTitle").FontSize=compact ? 16 : 22;
            Label("VoiceTitle").Margin=compact ? new Thickness(0,4,0,2) : new Thickness(0,10,0,6);
            Label("VoiceHint").Margin=compact ? new Thickness(0,0,0,6) : new Thickness(0,0,0,12);
            if (Get<Image>("VoicePhoto").Source==null)
                Label("VoiceIcon").Visibility=compact ? Visibility.Collapsed : Visibility.Visible;
            Get<ScrollViewer>("VoiceScroll").MaxHeight=compact ? 64 : 134;
            var toggle=Button("FloatVoice");
            toggle.Content=companion ? "Expand" : "Float";
            AutomationProperties.SetName(toggle,companion ? "Expand voice panel" : "Float voice companion strip");
            toggle.ToolTip=companion ? "Return to the full window" :
                "Keep a non-blocking voice strip above other apps (Ctrl+Alt+Space)";
            if (compact) {
                if (pinnedChatHeight==0) {
                    pinnedChatHeight=Window.Height;
                    Window.MinHeight=320;
                    Window.Height=376;
                }
            } else RestoreVoiceSize();
            SyncVoiceState();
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
