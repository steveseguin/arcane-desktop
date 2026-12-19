using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal async Task DraftPanelCheck()
        {
            // Only the source is synthetic. Hold its first recheck until after Discard.
            string heading="North Bay";
            int scenes=0;
            var resume=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task<string> Exchange(string request,CancellationToken token) {
                var body=Json.Read(request);
                var requestId=Json.Get(body,"requestId");
                string Reply(object result) => Json.Write(new {requestId,result});
                if (Json.Str(body,"op")=="hello" && Equals(Json.Get(body,"version"),1))
                    return Reply(new {kind="browser",version=1,operations=new[]{"scene","read"}});
                if (Json.Str(body,"op")!="scene") throw new InvalidOperationException();
                if (Interlocked.Increment(ref scenes)==2) await resume.Task;
                token.ThrowIfCancellationRequested();
                return Reply(new {document="fixture",revision=1,nodes=new[]{new {id=1,role="heading",name=heading}}});
            }
            var browser=new ObservationSession("browser",Exchange,()=>Task.CompletedTask);
            var ui=new AppPages(this);
            var dialog=ui.Dialog;
            var page=new StackPanel();
            var rows=new ListBox();
            void Publish(IReadOnlyList<ObservedControl> scene) => rows.ItemsSource=scene.Select(node=>new ControlRow(node)).ToList();
            ControlDraftPanel panel=null;
            Task shutdown=null;
            string failure=null;
            Task Stop(string message) {
                failure=message;
                page.Children.Remove(panel.View);
                rows.ItemsSource=null;
                return shutdown=Task.WhenAll(panel.CloseAsync(),browser.CloseAsync());
            }
            try {
                ui.Show("Draft test",page);
                page.Children.Add(rows);
                panel=new ControlDraftPanel(this,ui,browser,rows,busy=>rows.IsEnabled=!busy,()=>{},Publish,Stop);
                page.Children.Add(panel.View);
                panel.View.IsExpanded=true;
                AppAction(ui.Actions,"Stop",()=>_ = Stop(null)).Name="StopInspector";
                dialog.ShowActivated=false;
                dialog.Opacity=0;
                dialog.Show();

                var field=new TextBox {Name="Address",Height=30,Margin=new Thickness(12)};
                AutomationProperties.SetName(field,"Address");
                var fixture=new Window {
                    Owner=dialog,Title="Draft test fixture",ShowActivated=false,ShowInTaskbar=false,
                    WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=240,Height=96,Content=field
                };
                fixture.Show();
                fixture.UpdateLayout();
                var destination=new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title);
                int edits=0;
                bool input=false;
                field.TextChanged+=(_,e)=>edits++;
                fixture.PreviewKeyDown+=(_,e)=>input=true;
                fixture.PreviewMouseDown+=(_,e)=>input=true;
                DataObject.AddPastingHandler(field,(_,e)=>{ input=true; e.CancelCommand(); });
                DataObject.AddCopyingHandler(field,(_,e)=>{ input=true; e.CancelCommand(); });

                T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
                var windows=Find<ComboBox>("DraftWindows");
                var fields=Find<ComboBox>("DraftFields");
                var approve=Find<Button>("DraftApprove");
                var note=Find<TextBlock>("DraftResult");
                void Check(bool ok,string message) {
                    if (!ok || failure!=null || input) throw new Exception(message+". "+(failure ?? note.Text));
                }
                void Click(string name) {
                    dialog.UpdateLayout();
                    var button=Find<Button>(name);
                    Check(button!=null && button.IsEnabled && button.IsVisible,"Unavailable "+name);
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                }
                async Task Wait(Func<bool> done) {
                    var timer=Stopwatch.StartNew();
                    while (!done()) {
                        Check(timer.ElapsedMilliseconds<25000,"Timed out waiting for draft");
                        await Task.Delay(25);
                    }
                }
                void Read() {
                    windows.ItemsSource=new[]{destination};
                    windows.SelectedIndex=0;
                    Click("DraftRead");
                }
                async Task Review() {
                    var before=rows.SelectedItem;
                    Read();
                    await Wait(()=>fields.IsEnabled || rows.IsEnabled);
                    Check(!rows.IsEnabled && rows.SelectedItem!=before && fields.Items.Count==1 &&
                        ((ControlRow)fields.Items[0]).Node.Name=="Address" && !approve.IsEnabled,"Expected fresh source and Address");
                    fields.SelectedIndex=0;
                    Click("DraftReview");
                    Check(approve.IsEnabled && note.Text.Contains(destination.ObservationLabel) &&
                        note.Text.Contains("Field  Address") && note.Text.Contains("Text  “North Bay”") &&
                        edits==0 && field.Text=="","Review must show the exact pending edit without applying it");
                }
                async Task Finish(string action,string receipt) {
                    Click(action);
                    await Wait(()=>rows.IsEnabled);
                    Check(note.Text.StartsWith(receipt) && !approve.IsEnabled && fields.Items.Count==0 &&
                        windows.Items.Count==0,"Expected "+receipt+" after "+action+" (events="+edits+", length="+field.Text.Length+")");
                }

                await browser.StartAsync(ui.Closed);
                Publish(await browser.SceneAsync(ui.Closed));
                rows.SelectedIndex=0;
                var original=rows.SelectedItem;
                Read();
                await Wait(()=>scenes==2);
                Click("DraftDiscard");
                resume.SetResult(true);
                var next=browser.SceneAsync(ui.Closed);
                await Wait(()=>next.IsCompleted);
                await next;
                await dialog.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
                Check(rows.SelectedItem==original && rows.IsEnabled && fields.Items.Count==0 && edits==0 &&
                    !approve.IsEnabled && note.Text=="Draft discarded.","Late source reply revived a discarded draft");

                await Review();
                await Finish("DraftDiscard","Draft discarded.");
                Check(edits==0,"Discard changed the destination");
                await Review();
                heading="South Bay";
                await Finish("DraftApprove","No edit made.");
                Check(edits==0,"A changed source reached the destination");
                heading="North Bay";
                await Review();
                // A lone WPF TextBox becomes its host's accessible window name
                // on edit. The observer must not claim a verified identity.
                await Finish("DraftApprove","Couldn’t verify the edit.");
                Check(edits==1 && field.Text=="North Bay","Expected one unconfirmed edit and no retry");
                Console.WriteLine("PASS a changed accessible window name leaves one uncertain edit without retry");
                field.Clear();
                edits=0;
                fixture.Content=null;
                fixture.Content=new StackPanel {Children={new TextBlock {Text="Destination"},field}};
                fixture.UpdateLayout();
                await Review();
                await Finish("DraftApprove","Draft text verified");
                Check(edits==1 && field.Text=="North Bay","Expected one verified edit to Address");

                // Restore the empty fixture for a final review, then stop before approval.
                field.Clear();
                edits=0;
                await Review();
                Click("StopInspector");
                await shutdown;
                Check(browser.Closed.IsCancellationRequested && !approve.IsEnabled && note.Text=="" &&
                    fields.Items.Count==0 && edits==0 && field.Text=="","Stop must revoke the pending draft");
                Console.WriteLine("PASS browser draft review, discard during read, changed source, verified edit and Stop");
            } finally {
                resume.TrySetResult(true);
                try { await Task.WhenAll(panel?.CloseAsync() ?? Task.CompletedTask,browser.CloseAsync()); }
                finally { dialog.Close(); }
            }
        }
    }
}
