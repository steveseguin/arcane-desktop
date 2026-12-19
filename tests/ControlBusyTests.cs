using ArcaneDesktop;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

internal static partial class Smoke
{
    // Hold a synthetic chat reply in memory until the actual inspector button is exercised.
    sealed class ControlReply : DelegatingHandler
    {
        internal readonly TaskCompletionSource<bool> Started=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Requests;

        internal ControlReply(Fixture fixture) : base(fixture) {}

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.RequestUri.AbsolutePath=="/v1/chat/completions") {
                Requests++;
                Started.TrySetResult(true);
                using (token.Register(()=>Release.TrySetCanceled())) await Release.Task;
            }
            return await base.SendAsync(request,token);
        }
    }

    static async Task ControlBusyTests()
    {
        var chat=FreshWindow();
        var win=chat.Window;
        var apps=(Button)win.FindName("Apps");
        var send=(Button)win.FindName("Send");
        var fixture=new Fixture();
        var handler=new ControlReply(fixture);
        Task reply=Task.CompletedTask;
        Window Inspect() {
            if (!apps.IsVisible || !apps.IsEnabled) throw new Exception("Inspector unavailable during chat");
            // A modal regression would otherwise hang the smoke run inside ShowDialog.
            var guard=win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                foreach (var window in win.OwnedWindows.Cast<Window>().ToArray()) window.Close();
            }));
            try { apps.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            finally { guard.Abort(); }
            var inspector=win.OwnedWindows.Cast<Window>().Single();
            inspector.Opacity=0;
            return inspector;
        }
        using (var server=new ArcaneServer("http://127.0.0.1:8001",handler)) {
            try {
                await server.Connect(CancellationToken.None);
                chat.SwitchServer(server);
                win.ShowActivated=win.ShowInTaskbar=false;
                win.Opacity=0;
                win.Show();
                await win.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Loaded);
                chat.Prompt.Text="Synthetic question";
                reply=chat.Send();
                await Task.WhenAny(handler.Started.Task,reply,Task.Delay(5000));
                Check(handler.Started.Task.IsCompleted && !reply.IsCompleted,"chat fixture holds a pending reply");
                var turns=chat.History.ToArray();
                var inspector=Inspect();
                DependencyObject Find(string name) => LogicalTreeHelper.FindLogicalNode(inspector,name);
                void Click(string name) {
                    inspector.UpdateLayout();
                    var button=(Button)Find(name);
                    if (!button.IsVisible || !button.IsEnabled) throw new Exception("Unavailable "+name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                Check(Find("InspectControls")!=null && Find("AddApp")==null && Find("OpenAgents")==null && Inspect()==inspector,
                    "busy chat opens just one inspector without app settings");
                // Review and discard only. Never approve or open a real audio endpoint.
                Click("SpeakerCommands");
                ((TextBox)Find("ControlWords")).Text="Set speaker volume to 30 percent";
                Click("ReviewControl");
                var approve=(Button)Find("ApproveControl");
                Check(approve.IsVisible && !reply.IsCompleted,"a typed command can reach review during chat");
                Click("DiscardControl");
                Check(approve.Visibility==Visibility.Collapsed,"Discard removes the pending approval");
                inspector.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(inspector),
                    Environment.TickCount,Key.Escape) {RoutedEvent=Keyboard.KeyDownEvent});
                Check(Find("InspectControls")!=null && !reply.IsCompleted,"Escape returns to inspection without stopping chat");
                Click("AppsBack");
                Check(win.OwnedWindows.Count==0 && !reply.IsCompleted && chat.History.SequenceEqual(turns) &&
                    chat.Prompt.Text=="" && chat.Engine==null,"Back closes inspection and leaves chat running");
                inspector=Inspect();
                handler.Release.SetResult(true);
                await reply;
                Check(Inspect()==inspector && handler.Requests==1 && chat.History.SequenceEqual(turns) &&
                    turns.Length==2 && turns[0].Text=="Synthetic question" && turns[1].Text=="Ready",
                    "the same inspector stays open while the original reply completes once");

                fixture.WaitForStop=true;
                chat.Prompt.Text="Another question";
                reply=chat.Send();
                Check(!reply.IsCompleted && send.IsVisible && send.IsEnabled && win.IsEnabled,"chat Stop stays available");
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await reply;
                Check(inspector.IsVisible && chat.History.SequenceEqual(turns) && chat.Prompt.Text=="Another question",
                    "chat Stop restores the draft without closing the inspector");
                chat.EditOptions(new Generation {Input="Raw prompt"},128);
                chat.ApplyOptions();
                Check(chat.Options.Raw && win.OwnedWindows.Count==0 && !apps.IsEnabled && !apps.IsVisible,
                    "restricted chat options close the inspector and hide its entry");
            } finally {
                handler.Release.TrySetResult(true);
                await reply;
                win.Close();
            }
        }
    }
}
