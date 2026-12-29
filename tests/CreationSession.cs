using ArcaneDesktop;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Deliver to the same window hook without locking the actual machine.
        internal bool SimulateWindowsEvent(int message,int code)
        {
            bool handled=false;
            OnShortcut(IntPtr.Zero,message,new IntPtr(code),IntPtr.Zero,ref handled);
            if (handled) throw new InvalidOperationException("Windows session notification was consumed");
            return PanelOpen("VoiceOverlay");
        }

        internal int TestAppSuspension()
        {
            var ui=new AppPages(this);
            int visits=0;
            ui.Show("Test",new StackPanel());
            ui.OnAway=()=>visits++;
            ui.Dialog.Opacity=0;
            ui.Dialog.ShowInTaskbar=ui.Dialog.ShowActivated=false;
            ui.Dialog.Show();
            try {
                SimulateWindowsEvent(0x02B1,7);
                ui.Show("Another page",new StackPanel());
                SimulateWindowsEvent(0x02B1,7);
                ui.OnAway=()=>visits+=10;
                SimulateWindowsEvent(0x0218,4);
            } finally { ui.Dialog.Close(); }
            SimulateWindowsEvent(0x02B1,7);
            return visits;
        }
    }
}

internal static partial class Smoke
{
    static async Task SessionChecks(Preferences prefs)
    {
        foreach (int code in new[]{2,4,6,7,0}) {
            var target=new ChatWindow(prefs);
            using (var listener=new CancellationTokenSource())
            using (var foreground=new CancellationTokenSource()) {
                try {
                    target.Prompt.Text="Preserve my draft";
                    var mic=target.SimulateListening(listener);
                    mic.SetMuted(true);
                    var pending=mic.Read(listener.Token,_=>throw new Exception("Untimely microphone resume"));
                    target.SetCheckBusy(foreground);
                    Check(target.SimulateWindowsEvent(0x02B1,8) && !listener.IsCancellationRequested,
                        "unlock cannot start or disturb a microphone session");
                    bool visible=code==0 ? target.SimulateWindowsEvent(0x0218,4) : target.SimulateWindowsEvent(0x02B1,code);
                    Check(!visible && listener.IsCancellationRequested && foreground.IsCancellationRequested &&
                        !target.SimulateWindowsEvent(0x02B1,8) && !target.SimulateWindowsEvent(0x0218,18) &&
                        target.Prompt.Text=="Preserve my draft","voice stops and stays off after Windows event "+code);
                    try { await pending; throw new Exception("Listener survived a session boundary"); }
                    catch (OperationCanceledException) { }
                } finally {
                    target.SetCheckBusy(null);
                    target.Window.Close();
                }
            }
        }
    }
}
