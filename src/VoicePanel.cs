using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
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
        FleetHealthState fleetHealthState=FleetHealthState.Unknown;
        int fleetReconnectAttempts, fleetQueuedPending;
        DateTime fleetUpdated;
        readonly object fleetLock = new object();
        FleetBridge fleetBridge;
        bool fleetBridgeExplicit, fleetBridgeOwned;
        DateTime fleetProbeAt;
        IDisposable fleetWatch;
        CancellationTokenSource fleetWatchStop, fleetCurrentSpeech;
        Action<string,string,string,CancellationToken> fleetPlay;
        DuplexAudio fleetDuplex;
        Task fleetSpeakQueue = Task.CompletedTask;
        bool voiceUserSpeaking, voiceInterrupted;
        internal Func<FleetBridge> FleetBridgeFactory { get; set; }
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
                fleetNeedsAttention>0 || fleetConflicts>0 ? "What needs my attention?" :
                fleetHealthState==FleetHealthState.Live || fleetHealthState==FleetHealthState.Reconnecting ? "Fleet status" : "List computers");
            Button("OpenVoiceAttention").Click+=(_,e)=>OpenCheckIn("What needs my attention?");
            Button("DismissVoiceAttention").Click+=(_,e)=>Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
            var titleBlock=Label("VoiceTitle");
            var titleDescriptor=DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
            voiceTitleChanged=(_,e)=>SyncVoiceState();
            titleDescriptor?.AddValueChanged(titleBlock,voiceTitleChanged);
            Window.Closed+=(_,e)=>{
                StopFleetWatch();
                if (fleetBridgeOwned) fleetBridge?.Dispose();
                fleetBridge=null;
                fleetBridgeOwned=false;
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
                if (voiceInput.Muted) InterruptFleetSpeech();
                RefreshMicrophone();
                if (!voiceInput.Muted || replyAudio!=null && !replyAudio.IsCancellationRequested) return;
                Label("VoiceTitle").Text="Listening paused";
                Label("VoiceHint").Text="Your unfinished words were discarded.";
                ShowVoiceText("");
            };
            Button("QuietVoice").Click+=(_,e)=>{
                InterruptFleetSpeech();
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

        internal void SetFleetBadge(int onlinePeers,int needsAttention,int conflicts) =>
            SetFleetBadge(onlinePeers,needsAttention,conflicts,null);

        void SetFleetBadge(int onlinePeers,int needsAttention,int conflicts,string detail)
        {
            if (!Window.Dispatcher.CheckAccess()) {
                Window.Dispatcher.BeginInvoke(new Action(()=>SetFleetBadge(onlinePeers,needsAttention,conflicts,detail)));
                return;
            }
            fleetOnlinePeers=Math.Max(0,onlinePeers);
            fleetNeedsAttention=Math.Max(0,needsAttention);
            fleetConflicts=Math.Max(0,conflicts);
            fleetUpdated=DateTime.Now;
            ApplyAttentionBadge(fleetOnlinePeers,fleetNeedsAttention,fleetConflicts);
            string notice=attentionTracker.FormatProactiveNotice(fleetOnlinePeers,fleetNeedsAttention,fleetConflicts,detail);
            if (!string.IsNullOrEmpty(notice)) ShowProactiveBanner(notice);
            else if (fleetNeedsAttention==0 && fleetConflicts==0)
                Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
        }

        internal void ApplyFleetHealth(FleetHealth health)
        {
            if (health==null) return;
            if (!Window.Dispatcher.CheckAccess()) {
                Window.Dispatcher.BeginInvoke(new Action(()=>ApplyFleetHealth(health)));
                return;
            }
            fleetHealthState=health.State;
            fleetReconnectAttempts=health.ReconnectAttempts;
            fleetQueuedPending=health.QueuedPending;
            if (health.State==FleetHealthState.Live) {
                var bridge=EnsureFleetBridge();
                if (bridge!=null) BuildFleetSummary(bridge,out _);
                return;
            }
            // Sidecar dropped or stopped: immediately clear stale counts & attention
            // banners so the UI never displays stuck badges or phantom conflicts.
            fleetOnlinePeers=0;
            fleetNeedsAttention=0;
            fleetConflicts=0;
            fleetUpdated=DateTime.Now;
            attentionTracker.Reset();
            Get<Border>("VoiceAttentionBanner").Visibility=Visibility.Collapsed;
            if (health.State==FleetHealthState.Reconnecting) {
                var badge=Button("VoiceFleetBadge");
                var text=Label("VoiceFleetLabel");
                var checkButton=Button("VoiceProgress");
                string label="Fleet reconnecting";
                text.Text=label;
                badge.Visibility=Visibility.Visible;
                AutomationProperties.SetName(badge,label);
                string queued=health.QueuedPending>0 ? " · "+health.QueuedPending+" queued" : "";
                badge.ToolTip="Ninja sidecar disconnected. Retrying automatically (attempt "+
                    Math.Max(1,health.ReconnectAttempts)+queued+"). Click to open Check in.";
                badge.Background=Tint(0xF6,0xF4,0xFF);
                badge.BorderBrush=Tint(0xD2,0xCA,0xF0);
                badge.Foreground=text.Foreground=Tint(0x52,0x45,0x91);
                checkButton.ToolTip="Check in · "+label+" (Ctrl+Shift+B)";
            } else {
                ApplyAttentionBadge(0,0,0);
            }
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

        internal FleetBridge EnsureFleetBridge()
        {
            lock (fleetLock) {
                if (fleetBridge!=null || fleetBridgeExplicit) return fleetBridge;
                var factory=FleetBridgeFactory;
                if (factory==null && !settings.RealProfile) return null;
                if (factory==null && (DateTime.UtcNow-fleetProbeAt).TotalSeconds<5) return null;
                fleetProbeAt=DateTime.UtcNow;
                var opened=(factory ?? (()=>FleetBridge.Open()))();
                if (opened!=null) {
                    fleetBridge=opened;
                    fleetBridgeOwned=true;
                }
                return fleetBridge;
            }
        }

        internal void SetFleetBridge(FleetBridge bridge,bool own=false)
        {
            pendingFleetSend=null;
            StopFleetWatch();
            FleetBridge old=null;
            lock (fleetLock) {
                if (fleetBridgeOwned && fleetBridge!=bridge) old=fleetBridge;
                fleetBridge=bridge;
                fleetBridgeExplicit=true;
                fleetBridgeOwned=own;
            }
            old?.Dispose();
            if (bridge!=null) RefreshFleetBadgeFromBridge();
        }

        static string FleetDisplayName(string name,string fallback="Fleet")
        {
            string clean=FleetRouter.Clean(Regex.Replace(name ?? "",@"\([^()]*\)","").Replace('_',' '),48).TrimEnd('.');
            return clean.Any(char.IsLetterOrDigit) ? clean : fallback;
        }

        static string FleetPeerLeaf(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "folder";
            string trimmed=path.Trim().TrimEnd('/','\\');
            string leaf=FleetRouter.Clean(trimmed.Substring(trimmed.LastIndexOfAny(new[]{'/','\\'})+1),60);
            return leaf.Length>0 ? leaf : "folder";
        }

        static string FleetTargetLabel(FleetIntent fleet,FleetBridge bridge)
        {
            if (fleet==null || string.IsNullOrEmpty(fleet.PeerId) || bridge==null) return "Fleet";
            var roster=bridge.GetRoster();
            var peer=roster.Peers.Concat(new[]{roster.Self}).FirstOrDefault(p=>p!=null && p.Id==fleet.PeerId);
            if (peer==null) return "Fleet";
            string name=FleetDisplayName(peer.Name,peer.Id);
            return name.IndexOf("fleet",StringComparison.OrdinalIgnoreCase)>=0 ? name : "Fleet · "+name;
        }

        static bool IsBlockedPeer(FleetPeer peer)
        {
            if (peer==null || !peer.Online) return false;
            string s=(peer.Status ?? "").Trim();
            return s.Equals("blocked",StringComparison.OrdinalIgnoreCase) ||
                s.Equals("error",StringComparison.OrdinalIgnoreCase) ||
                s.Equals("failed",StringComparison.OrdinalIgnoreCase) ||
                s.Equals("needs_attention",StringComparison.OrdinalIgnoreCase);
        }

        static bool IsCompletedPeer(FleetPeer peer)
        {
            if (peer==null || !peer.Online) return false;
            string s=(peer.Status ?? "").Trim();
            return s.Equals("done",StringComparison.OrdinalIgnoreCase) ||
                s.Equals("completed",StringComparison.OrdinalIgnoreCase) ||
                s.Equals("finished",StringComparison.OrdinalIgnoreCase);
        }

        static string FormatPeerDashboardLine(FleetPeer peer)
        {
            string name=FleetDisplayName(peer.Name,peer.Id);
            string status=FleetRouter.Clean(peer.Status,32).TrimEnd('.');
            var work=peer.Work!=null && !peer.Expired ? peer.Work : null;
            string task=FleetRouter.Clean(work!=null && !string.IsNullOrWhiteSpace(work.Task)
                ? work.Task : peer.Expired ? "" : peer.Detail,90);
            var parts=new List<string> { name, status.Length>0 ? status : "online" };
            if (task.Length>0) parts.Add(task);
            if (work!=null) {
                string repo=FleetRouter.Clean(work.Repo,40);
                string branch=FleetRouter.Clean(work.Branch,32);
                if (repo.Length>0) parts.Add(branch.Length>0 ? repo+"@"+branch : repo);
                else if (branch.Length>0) parts.Add("branch "+branch);
                if (work.Owns!=null && work.Owns.Length>0) {
                    var leaves=work.Owns.Take(2).Select(FleetPeerLeaf).ToArray();
                    string locksText="locks: "+string.Join(", ",leaves)+(work.Owns.Length>2 ? ", +"+(work.Owns.Length-2) : "");
                    parts.Add(locksText);
                }
                string gpu=FleetRouter.Clean(work.Gpu,32);
                if (gpu.Length>0) parts.Add("GPU "+gpu);
                string busy=FleetRouter.Clean(work.HostBusy,32);
                if (busy.Length>0) parts.Add("host: "+busy);
            }
            return string.Join(" · ",parts);
        }

        CheckIn.FleetSummary BuildFleetSummary(FleetBridge bridge,out FleetRoster roster)
        {
            var current=roster=bridge.GetRoster();
            if (!current.Live) {
                string connState=fleetHealthState==FleetHealthState.Reconnecting ? "reconnecting" : "stopped";
                if (fleetHealthState!=FleetHealthState.Reconnecting) SetFleetBadge(0,0,0);
                return new CheckIn.FleetSummary {
                    Room="Fleet",
                    ConnectionState=connState,
                    OnlinePeers=0,
                    NeedsAttention=0,
                    Conflicts=0,
                    QueuedPending=current.QueuedCount,
                    Updated=DateTime.Now
                };
            }
            fleetHealthState=FleetHealthState.Live;
            fleetQueuedPending=current.QueuedCount;
            var agents=current.Peers.Where(p=>p.Online && p.Role!="dashboard").ToArray();
            var conflicts=current.Conflicts ?? Array.Empty<FleetConflict>();
            var pendingMail=bridge.ReadPendingReplies();
            var handoffs=pendingMail.Where(m=>m.Kind=="handoff").ToArray();
            var errorReplies=pendingMail.Where(m=>m.Kind=="command_response" && m.Ok==false).ToArray();
            var okReplies=pendingMail.Where(m=>m.Kind=="command_response" && m.Ok==true).ToArray();
            var blockedPeers=agents.Where(IsBlockedPeer).ToArray();
            var donePeers=agents.Where(IsCompletedPeer).ToArray();
            string Who(string id) => FleetDisplayName(
                current.Peers.Concat(new[]{current.Self}).FirstOrDefault(p=>p!=null && p.Id==id)?.Name ?? id,id);
            var alerts=new List<string>();
            foreach (var c in conflicts) {
                string path=FleetPeerLeaf(c.PathA.Length>=c.PathB.Length ? c.PathA : c.PathB);
                string repo=string.IsNullOrWhiteSpace(c.Repo) ? "" : " ("+FleetRouter.Clean(c.Repo,40)+")";
                alerts.Add(c.Kind=="owns_overlap"
                    ? Who(c.PeerA)+" & "+Who(c.PeerB)+" both own "+path+repo+"."
                    : Who(c.PeerA)+" owns "+path+repo+", changed by "+Who(c.PeerB)+".");
            }
            foreach (var b in blockedPeers) {
                string detail=FleetRouter.Clean(b.Work!=null && !b.Expired && !string.IsNullOrWhiteSpace(b.Work.Task)
                    ? b.Work.Task : b.Detail,100);
                alerts.Add(FleetDisplayName(b.Name,b.Id)+" is blocked"+(detail.Length>0 ? ": "+detail : "."));
            }
            foreach (var err in errorReplies) {
                string line=FleetRouter.FormatForSpeech(err);
                if (!string.IsNullOrWhiteSpace(line)) alerts.Add(line);
            }
            foreach (var h in handoffs) {
                string line=FleetRouter.FormatForSpeech(h);
                if (!string.IsNullOrWhiteSpace(line)) alerts.Add(line);
            }
            var completions=new List<string>();
            foreach (var ok in okReplies) {
                string line=FleetRouter.FormatForSpeech(ok);
                if (!string.IsNullOrWhiteSpace(line)) completions.Add(line);
            }
            foreach (var d in donePeers) {
                string detail=FleetRouter.Clean(d.Work!=null && !d.Expired && !string.IsNullOrWhiteSpace(d.Work.Task)
                    ? d.Work.Task : d.Detail,100);
                completions.Add(FleetDisplayName(d.Name,d.Id)+" completed"+(detail.Length>0 ? ": "+detail : "."));
            }
            var peerLines=agents.Select(FormatPeerDashboardLine).ToArray();
            int needsCount=handoffs.Length+blockedPeers.Length+errorReplies.Length;
            string leadAlert=alerts.FirstOrDefault();
            SetFleetBadge(agents.Length,needsCount,conflicts.Length,leadAlert);
            return new CheckIn.FleetSummary {
                Room="Fleet",
                ConnectionState="live",
                OnlinePeers=agents.Length,
                NeedsAttention=needsCount,
                Conflicts=conflicts.Length,
                QueuedPending=current.QueuedCount,
                Peers=peerLines,
                Alerts=alerts.ToArray(),
                Completions=completions.ToArray(),
                Updated=DateTime.Now
            };
        }

        internal void RefreshFleetBadgeFromBridge()
        {
            var bridge=EnsureFleetBridge();
            if (bridge!=null) BuildFleetSummary(bridge,out _);
        }

        internal CheckIn.FleetSummary CurrentFleetSummary()
        {
            var bridge=EnsureFleetBridge();
            if (bridge!=null) return BuildFleetSummary(bridge,out _);
            if (fleetUpdated==default(DateTime)) return null;
            return new CheckIn.FleetSummary {
                Room=customVoiceTarget,
                OnlinePeers=fleetOnlinePeers,
                NeedsAttention=fleetNeedsAttention,
                Conflicts=fleetConflicts,
                Updated=fleetUpdated
            };
        }

        internal void StartFleetWatch(CancellationToken token,DuplexAudio duplex=null,
            Action<string,string,string,CancellationToken> play=null,int initialBackoffMs=500,int maxBackoffMs=15000,int livePollMs=2000)
        {
            StopFleetWatch();
            var bridge=EnsureFleetBridge();
            if (bridge==null) return;
            BuildFleetSummary(bridge,out _);
            var watchStop=CancellationTokenSource.CreateLinkedTokenSource(token);
            IDisposable watcher=null;
            lock (fleetLock) {
                if (closing || watchStop.IsCancellationRequested) { watchStop.Dispose(); return; }
                fleetWatchStop=watchStop;
                fleetDuplex=duplex;
                fleetPlay=play;
                watcher=bridge.StartWatching(
                    msg=>OnFleetMessage(bridge,msg,watchStop),
                    health=>{ if (!watchStop.IsCancellationRequested) ApplyFleetHealth(health); },
                    initialBackoffMs,maxBackoffMs,livePollMs);
                fleetWatch=watcher;
            }
        }

        internal void StopFleetWatch()
        {
            IDisposable watch;
            CancellationTokenSource stop,speech;
            lock (fleetLock) {
                watch=fleetWatch; fleetWatch=null;
                stop=fleetWatchStop; fleetWatchStop=null;
                speech=fleetCurrentSpeech; fleetCurrentSpeech=null;
                fleetPlay=null;
                fleetDuplex=null;
            }
            try { speech?.Cancel(); } catch (ObjectDisposedException) { }
            try { stop?.Cancel(); } catch (ObjectDisposedException) { }
            watch?.Dispose();
            stop?.Dispose();
        }

        void InterruptFleetSpeech()
        {
            CancellationTokenSource speech;
            lock (fleetLock) speech=fleetCurrentSpeech;
            try { speech?.Cancel(); } catch (ObjectDisposedException) { }
        }

        bool CanPlayIncomingFleet(CancellationTokenSource watchStop,bool hasCustomPlay)
        {
            if (closing || watchStop.IsCancellationRequested) return false;
            lock (fleetLock) if (fleetWatchStop!=watchStop) return false;
            if (voiceStop==null || voiceStop.IsCancellationRequested || !PanelOpen("VoiceOverlay")) return false;
            if (voiceInput?.Muted==true || voiceUserSpeaking || voiceInterrupted) return false;
            if (Busy || playback!=null || (replyAudio!=null && !replyAudio.IsCancellationRequested)) return false;
            return hasCustomPlay || Microphone.HasOutput;
        }

        void OnFleetMessage(FleetBridge bridge,FleetMessage message,CancellationTokenSource watchStop)
        {
            if (message==null || message.Notice || watchStop.IsCancellationRequested) return;
            BuildFleetSummary(bridge,out var roster);
            if (roster.Self!=null && string.Equals(message.From,roster.Self.Id,StringComparison.Ordinal)) return;
            string spoken=FleetRouter.FormatForSpeech(message);
            if (string.IsNullOrWhiteSpace(spoken)) return;
            string sender=FleetDisplayName(message.FromName,"Fleet");
            string author=sender.IndexOf("fleet",StringComparison.OrdinalIgnoreCase)>=0 ? sender : "Fleet · "+sender;
            Window.Dispatcher.BeginInvoke(new Action(()=>{
                if (closing || watchStop.IsCancellationRequested) return;
                Action<string,string,string,CancellationToken> playFn;
                DuplexAudio duplexRef;
                lock (fleetLock) {
                    if (fleetWatchStop!=watchStop) return;
                    playFn=fleetPlay;
                    duplexRef=fleetDuplex;
                }
                AddFleetMessage(author,spoken,user:false);
                if (message.Kind=="command_response" && message.Ok==true && fleetNeedsAttention==0 && fleetConflicts==0)
                    ShowProactiveBanner(spoken);
                bool canSpeak=CanPlayIncomingFleet(watchStop,playFn!=null);
                if (!Busy && (replyAudio==null || replyAudio.IsCancellationRequested) && !voiceUserSpeaking && PanelOpen("VoiceOverlay"))
                    ShowVoiceText(spoken);
                if (!canSpeak) return;
                string voiceName=LocalVoice;
                var previous=fleetSpeakQueue;
                fleetSpeakQueue=SpeakIncomingFleetAsync(previous,spoken,author,voiceName,duplexRef,playFn,watchStop);
            }));
        }

        async Task SpeakIncomingFleetAsync(Task previous,string spoken,string author,string voiceName,
            DuplexAudio duplexRef,Action<string,string,string,CancellationToken> playFn,CancellationTokenSource watchStop)
        {
            try { await previous.ConfigureAwait(false); } catch (Exception) { }
            if (watchStop.IsCancellationRequested) return;
            string previousTarget=null;
            bool allowed=await Window.Dispatcher.InvokeAsync(()=>{
                if (!CanPlayIncomingFleet(watchStop,playFn!=null)) return false;
                previousTarget=customVoiceTarget;
                SetTargetLabel(author);
                ShowVoiceText(spoken);
                return true;
            });
            if (!allowed) return;
            CancellationTokenSource single=null;
            lock (fleetLock) {
                if (fleetWatchStop!=watchStop || watchStop.IsCancellationRequested) return;
                single=CancellationTokenSource.CreateLinkedTokenSource(watchStop.Token);
                fleetCurrentSpeech=single;
            }
            using (single) {
                try {
                    await Task.Run(()=>{
                        single.Token.ThrowIfCancellationRequested();
                        if (playFn!=null) playFn(spoken,voiceName,"",single.Token);
                        else SpeakNow(spoken,voiceName,"",single.Token,duplexRef);
                    },single.Token).ConfigureAwait(false);
                } catch (Exception) { }
                finally {
                    lock (fleetLock) if (fleetCurrentSpeech==single) fleetCurrentSpeech=null;
                    _=Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if (!closing && string.Equals(customVoiceTarget,author,StringComparison.Ordinal))
                            SetTargetLabel(previousTarget);
                    }));
                }
            }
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
