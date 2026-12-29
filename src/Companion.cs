using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        bool companion,registered,assistRegistered,navigateRegistered;
        Rect original;
        WindowState previousState;
        HwndSource host;
        const int CompanionKey=0x50CA;
        const int AssistKey=0x50CB;
        const int NavigateKey=0x50CC;
        const int StopVoiceKey=0x50CD;
        bool voiceKeyRegistered;
        bool sessionRegistered;
        event Action SessionAway;
        [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr window,uint flags);
        [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr window);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle,int id);

        void InitializeCompanion()
        {
            Button("Companion").Click+=(_,e)=>ToggleCompanion();
            Window.PreviewKeyDown+=(_,e)=>{
                if (!registered && (e.Key==Key.Space || e.SystemKey==Key.Space) &&
                    Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Alt)) {
                    e.Handled=true;
                    if (!e.IsRepeat) ToggleCompanion();
                }
            };
            Window.SourceInitialized+=(_,e)=>{
                host=HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle);
                host.AddHook(OnShortcut);
                sessionRegistered=WTSRegisterSessionNotification(host.Handle,0); // This interactive session only.
                UpdateShortcutKeys();
            };
            Window.Closed+=(_,e)=>{
                ReleaseVoiceKey();
                if (sessionRegistered && host!=null && !host.IsDisposed) WTSUnRegisterSessionNotification(host.Handle);
                sessionRegistered=false;
                if (registered && host!=null && !host.IsDisposed) UnregisterHotKey(host.Handle,CompanionKey);
                if (assistRegistered && host!=null && !host.IsDisposed) UnregisterHotKey(host.Handle,AssistKey);
                if (navigateRegistered && host!=null && !host.IsDisposed) UnregisterHotKey(host.Handle,NavigateKey);
                host=null;
            };
        }

        void ArmVoiceKey()
        {
            if (!sessionRegistered && host!=null && !host.IsDisposed)
                sessionRegistered=WTSRegisterSessionNotification(host.Handle,0);
            if (!services.GlobalCompanion || voiceKeyRegistered || host==null || host.IsDisposed) return;
            voiceKeyRegistered=RegisterHotKey(host.Handle,StopVoiceKey,0x4003,0x79);
            Button("EndVoice").ToolTip=voiceKeyRegistered ? "Esc here or Ctrl+Alt+F10 in any app" :
                "Ctrl+Alt+F10 is unavailable. Press Esc in Arcane to stop voice.";
        }

        void ReleaseVoiceKey()
        {
            if (voiceKeyRegistered && host!=null && !host.IsDisposed)
                UnregisterHotKey(host.Handle,StopVoiceKey);
            voiceKeyRegistered=false;
        }

        void UpdateShortcutKeys()
        {
            if (host==null || host.IsDisposed) return;
            bool Register(bool active,bool enabled,int id,uint modifiers,string error,uint key=0x20) {
                if (active==enabled) return active;
                if (!enabled) { UnregisterHotKey(host.Handle,id); return false; }
                if (RegisterHotKey(host.Handle,id,modifiers,key)) return true;
                Notice(error);
                return false;
            }
            registered=Register(registered,services.GlobalCompanion,CompanionKey,0x4003,
                "Ctrl+Alt+Space is unavailable. Use the pin in Arcane.");
            navigateRegistered=Register(navigateRegistered,services.GlobalNavigate,NavigateKey,0x4003,
                "Ctrl+Alt+F9 is unavailable. Open Navigate with Cylon from Apps.",0x78);
            assistRegistered=Register(assistRegistered,services.GlobalAssist,AssistKey,0x4007,
                "Ctrl+Alt+Shift+Space is unavailable. Use Work with text in Arcane.");
        }

        IntPtr OnShortcut(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            // WM_WTSSESSION_CHANGE (console/remote disconnect, logoff, lock)
            // and WM_POWERBROADCAST (PBT_APMSUSPEND). Never resume on unlock.
            long code=w.ToInt64();
            if (message==0x02B1 && (code==2 || code==4 || code==6 || code==7) ||
                message==0x0218 && code==4) {
                WindowsAway();
                return IntPtr.Zero; // Leave the notification for the other window hooks.
            }
            if (message==0x0312 && w==new IntPtr(StopVoiceKey) && voiceKeyRegistered) {
                handled=true;
                var session=voiceStop;
                Window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send,new Action(()=>{
                    if (session!=null && session==voiceStop && !closing) CloseCapture();
                }));
                return IntPtr.Zero;
            }
            if (message==0x0312 && w==new IntPtr(NavigateKey) && navigateRegistered) {
                handled=true;
                if (!services.GlobalNavigate || !CanAssist) return IntPtr.Zero;
                var foreground=SelectedText.Foreground();
                var target=WindowView.CurrentWindow(foreground);
                if (target==null) return IntPtr.Zero;
                Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if (!services.GlobalNavigate || !CanAssist || SelectedText.Foreground()!=foreground) return;
                    try { target.VerifyObservation(); }
                    catch (System.IO.IOException) { Notice("Window changed. Press Ctrl+Alt+F9 again."); return; }
                    Window.Show();
                    if (Window.WindowState==WindowState.Minimized) Window.WindowState=WindowState.Normal;
                    Window.Activate();
                    AppLibrary(navigateTo:target).ShowDialog();
                }));
            }
            if (message==0x0312 && w==new IntPtr(AssistKey) && assistRegistered) {
                handled=true;
                var target=SelectedText.Foreground();
                Window.Dispatcher.BeginInvoke(new Action(()=>AssistSelection(target)));
            }
            if (message==0x0312 && w==new IntPtr(CompanionKey)) {
                handled=true;
                Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if (closing || Editing && !PanelOpen("VoiceOverlay") || Window.OwnedWindows.Count!=0) return;
                    bool active=Window.IsActive;
                    Window.Show();
                    if (Window.WindowState==WindowState.Minimized) Window.WindowState=WindowState.Normal;
                    Window.Activate();
                    if (!companion || active) ToggleCompanion();
                    if (PanelOpen("VoiceOverlay")) Button("EndVoice").Focus();
                    else Prompt.Focus();
                }));
            }
            return IntPtr.Zero;
        }

        void WindowsAway()
        {
            if (closing) return;
            bool active=voiceStop!=null || cameraStop!=null || Guiding || playback!=null;
            StopMedia();
            SessionAway?.Invoke();
            if (active) Notice("Windows session interrupted. Start voice or sharing again when ready.");
        }

        void FullWindow() { if (companion) ToggleCompanion(); }

        void ToggleCompanion()
        {
            bool voice=PanelOpen("VoiceOverlay");
            if (!companion && (Editing && !voice || InGallery || InLibrary)) return;
            if (!companion) {
                previousState=Window.WindowState;
                Window.WindowState=WindowState.Normal;
                original=new Rect(Window.Left,Window.Top,Window.Width,Window.Height);
                Window.MinWidth=500;
                Window.MinHeight=440;
                Window.Width=508;
                Window.Height=490;
            } else {
                Window.WindowState=WindowState.Normal;
                Window.MinWidth=860;
                Window.MinHeight=620;
                Window.Width=original.Width;
                Window.Height=original.Height;
                Window.Left=original.X;
                Window.Top=original.Y;
                Window.WindowState=previousState;
            }
            companion=!companion;
            Window.Topmost=companion;
            Get<Grid>("Workspace").ColumnDefinitions[0].Width=new GridLength(companion ? 0 : 240);
            Get<Border>("Sidebar").Visibility=companion ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("Composer").Margin=new Thickness(companion ? 14 : 36,8,companion ? 14 : 36,14);
            Get<StackPanel>("Messages").Margin=companion ? new Thickness(14) : new Thickness(36,26,36,26);
            Label("WelcomeTitle").FontSize=companion ? 22 : 30;
            Label("PinIcon").Text=companion ? "\uE77A" : "\uE718";
            Button("Companion").ToolTip=companion ? "Return to full window" : "Keep a small chat above other apps (Ctrl+Alt+Space)";
            Refresh(Busy ? Label("Status").Text : null);
            if (voice) {
                VoiceLayout(voiceInput!=null);
                Button("EndVoice").Focus();
            } else Prompt.Focus();
        }

        void CompanionLayout()
        {
            Button("Companion").Visibility=InLibrary || InGallery ? Visibility.Collapsed : Visibility.Visible;
            if (!companion) return;
            Get<UniformGrid>("Starters").Visibility=Get<StackPanel>("Details").Visibility=Visibility.Collapsed;
            Button("Unload").Visibility=Visibility.Collapsed;
            Label("Usage").Visibility=Label("Inputs").Visibility=Visibility.Collapsed;
            Label("Intro").Text=model==null && server==null ? "You can dictate a draft with Voice." : "Type a message or use Voice.";
            Label("Privacy").MaxWidth=368;
        }
    }
}
