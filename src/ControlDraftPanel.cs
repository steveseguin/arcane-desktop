using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Only a read-only browser can be the source. A separate, explicitly
        // selected Windows session lives for one review and is never reused.
        sealed class ControlDraftPanel
        {
            internal readonly Expander View=new Expander {Name="ControlDraftPanel",
                Header="Draft in a Windows app",Margin=new Thickness(0,10,0,0)};
            internal bool Pending {get; private set;}
            readonly DispatcherTimer expiry=new DispatcherTimer {Interval=TimeSpan.FromSeconds(30)};
            readonly ComboBox windows,fields;
            readonly Button list,read,review,approve,discard;
            readonly TextBlock note;
            readonly Action<bool> lockSource;
            readonly Func<string,Task> stop;
            ObservationSession destination;
            ObservedControl source;
            ControlDraft proposal;
            WindowView window;
            CancellationTokenSource operation;
            Task closing=Task.CompletedTask;
            bool closed;

            internal ControlDraftPanel(ChatWindow chat,AppPages ui,ObservationSession browser,ListBox rows,
                Action<bool> lockSource,Action clearPreview,Action<IReadOnlyList<ObservedControl>> publish,
                Func<string,Task> stop)
            {
                this.lockSource=lockSource;
                this.stop=stop;
                var body=new StackPanel();
                View.Content=body;
                chat.AppHint(body,"Select a short visible text label above. Choose a trusted destination window to read its fields. You’ll review one edit to an empty field. An edit can trigger actions in the app.");
                windows=new ComboBox {Name="DraftWindows",DisplayMemberPath=nameof(WindowView.ObservationLabel),
                    Height=34,Padding=new Thickness(6)};
                AutomationProperties.SetName(windows,"Destination window");
                body.Children.Add(windows);
                var buttons=new WrapPanel();
                body.Children.Add(buttons);
                list=chat.AppAction(buttons,"List destination windows");
                list.Name="DraftList";
                read=chat.AppAction(buttons,"Read fields");
                read.Name="DraftRead";
                fields=new ComboBox {Name="DraftFields",Height=34,Padding=new Thickness(6)};
                AutomationProperties.SetName(fields,"Destination text field");
                body.Children.Add(fields);
                note=chat.AppHint(body,"");
                note.Name="DraftResult";
                var decisions=new WrapPanel();
                body.Children.Add(decisions);
                review=chat.AppAction(decisions,"Review draft");
                review.Name="DraftReview";
                approve=chat.AppAction(decisions,"Approve draft once",primary:true);
                approve.Name="DraftApprove";
                discard=chat.AppAction(decisions,"Discard draft");
                discard.Name="DraftDiscard";
                Reset();

                list.Click+=(_,e)=>{
                    if (closed || operation!=null) return;
                    windows.ItemsSource=WindowView.Choices();
                    windows.SelectedIndex=-1;
                    windows.IsDropDownOpen=windows.Items.Count>0;
                    note.Text=windows.Items.Count==0 ? "Open or restore a destination window first." : "";
                };
                windows.SelectionChanged+=(_,e)=>read.IsEnabled=operation==null && windows.SelectedItem is WindowView;
                read.Click+=async (_,e)=>{
                    if (closed || operation!=null || !read.IsEnabled || !(windows.SelectedItem is WindowView chosen)) return;
                    const string invalid="Choose a short, unique text label or heading without commands or sensitive information.";
                    if (!(rows.SelectedItem is ControlRow row)) { note.Text=invalid; return; }
                    operation=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed);
                    var token=operation.Token;
                    window=chosen;
                    clearPreview();
                    lockSource(true);
                    list.IsEnabled=windows.IsEnabled=read.IsEnabled=false;
                    discard.IsEnabled=true;
                    note.Text="Rechecking the selected label…";
                    try {
                        // Discarding a draft must not cancel an in-flight source
                        // read. A cancelled pipe read closes the user's browser.
                        var scene=await browser.SceneAsync(ui.Closed);
                        if (token.IsCancellationRequested) return;
                        publish(scene);
                        var fresh=rows.Items.Cast<ControlRow>().SingleOrDefault(item=>item.Id==row.Id &&
                            item.Node.Role==row.Node.Role && item.Node.Name==row.Node.Name);
                        rows.SelectedItem=fresh;
                        if (!ControlRequest.DraftSource(fresh?.Node,scene)) { await Finish(invalid); return; }
                        source=fresh.Node;
                        note.Text="Reading the destination window…";
                        var pipe=new ObservationPipe(chat.ObserverProgram,window.ObservationArguments().Concat(new[]{"--assist"}).ToArray());
                        var target=destination=new ObservationSession("window",pipe.ExchangeAsync,pipe.CloseAsync);
                        pipe.Disconnected+=()=>ui.Dialog.Dispatcher.InvokeAsync(async ()=>{
                            if (destination==target && !Pending) await Finish("Destination disconnected. Read the window again.");
                        });
                        await target.StartAssistedAsync(token);
                        if (token.IsCancellationRequested) return;
                        window.VerifyObservation();
                        var scene2=await target.SceneAsync(token);
                        if (token.IsCancellationRequested) return;
                        window.VerifyObservation();
                        var valid=ControlRequest.DraftTargets(scene2).Select(item=>new ControlRow(item)).ToList();
                        if (valid.Count==0) { await Finish("No eligible, uniquely named text fields in this window."); return; }
                        fields.ItemsSource=valid;
                        fields.IsEnabled=true;
                        note.Text="Choose an empty field for “"+source.Name+"”.";
                    } catch (Exception) {
                        if (token.IsCancellationRequested) return;
                        if (browser.Closed.IsCancellationRequested) await stop("The browser changed. Start a new inspection.");
                        else await Finish("Couldn’t read that window. Check the destination and list windows again.");
                    }
                };
                fields.SelectionChanged+=(_,e)=>review.IsEnabled=fields.SelectedItem is ControlRow && proposal==null;
                review.Click+=async (_,e)=>{
                    if (closed || operation==null || proposal!=null || Pending || !(fields.SelectedItem is ControlRow field)) return;
                    proposal=ControlDraft.Review(browser,source,destination,field.Node);
                    if (proposal==null) { await Finish("Review unavailable. Read the controls again."); return; }
                    review.IsEnabled=fields.IsEnabled=false;
                    // Keep untrusted window titles on their own line above the exact approved values.
                    note.Text="Window  "+Regex.Replace(window.ObservationLabel,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"," ")+
                        "\nField  "+proposal.Target.Name+"\nText  “"+proposal.Text+"”\nApprove within 30 seconds. Arcane won’t press Send or Save.";
                    approve.IsEnabled=true;
                    expiry.Start();
                    note.BringIntoView();
                };
                approve.Click+=async (_,e)=>{
                    if (closed || !approve.IsEnabled || Pending || proposal==null || operation==null) return;
                    expiry.Stop();
                    var token=operation.Token;
                    Pending=true;
                    View.IsEnabled=false;
                    discard.IsEnabled=approve.IsEnabled=false;
                    note.Text="Checking both targets before the edit…";
                    string result=await proposal.CommitAsync(token,window.VerifyObservation);
                    if (token.IsCancellationRequested) return;
                    Pending=false;
                    await Finish(result=="verified" ? "Draft text verified in the selected field." :
                        result=="unchanged" ? "The selected field already contained that text." :
                        result=="withheld" ? "No edit made. Check the source and destination before reviewing again." :
                        "Couldn’t verify the edit. Check the destination before doing anything else.");
                };
                expiry.Tick+=async (_,e)=>await Finish("Review expired. Read the fields again.");
                discard.Click+=async (_,e)=>{ if (!Pending) await Finish("Draft discarded."); };
                View.Collapsed+=async (_,e)=>{
                    if (e.OriginalSource!=View || operation==null) return;
                    if (Pending) View.IsExpanded=true;
                    else await Finish("Draft discarded.");
                };
            }

            void Reset()
            {
                expiry.Stop();
                proposal=null;
                window=null;
                source=null;
                fields.ItemsSource=windows.ItemsSource=null;
                list.IsEnabled=windows.IsEnabled=true;
                fields.IsEnabled=read.IsEnabled=review.IsEnabled=approve.IsEnabled=discard.IsEnabled=false;
            }

            Task Release()
            {
                if (operation==null) return closing;
                var request=operation;
                operation=null;
                var previous=destination;
                destination=null;
                request.Cancel();
                request.Dispose();
                Reset();
                closing=previous?.CloseAsync() ?? Task.CompletedTask;
                return closing;
            }

            async Task Finish(string message)
            {
                if (closed || operation==null) return;
                note.Text=message;
                View.IsEnabled=false;
                try { await Release(); }
                catch (Exception) {
                    if (!closed) await stop("Couldn’t confirm destination shutdown. Check the window and observer.");
                    return;
                }
                if (closed) return;
                lockSource(false);
                View.IsEnabled=true;
            }

            internal Task CloseAsync()
            {
                closed=true;
                note.Text="";
                Reset();
                return Release();
            }
        }
    }
}
