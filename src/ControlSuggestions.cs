using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // This view exists only in read-only sessions. The optional provider
        // receives exactly the request and the small list the user assembles.
        sealed class ControlSuggestions
        {
            internal readonly Expander View=new Expander {Header="Find a control with a local model",Margin=new Thickness(0,10,0,0)};
            readonly Dictionary<int,string> labels=new Dictionary<int,string>();
            readonly TextBlock list,note;
            readonly Button send;
            readonly TextBox question;
            readonly CancellationTokenSource lifetime;

            internal ControlSuggestions(ChatWindow chat,AppPages ui,ObservationSession session,ListBox rows,
                Action<bool> reading,Action verify,Func<string,System.Threading.Tasks.Task> stop)
            {
                lifetime=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed);
                var token=lifetime.Token;
                View.Name="ControlSuggestions";
                var content=new StackPanel();
                View.Content=content;
                chat.AppHint(content,"Optional preview only. Add up to 12 visible labels. Only send to a trusted service on this PC. That service may record or forward the text.");
                TextBox Field(string name,string hint) {
                    chat.AppHint(content,hint);
                    var field=AppField(content);
                    field.Name=name;
                    AutomationProperties.SetName(field,hint);
                    return field;
                }
                var endpoint=Field("PreviewEndpoint","Local Arcane address, such as http://127.0.0.1:8001");
                var model=Field("PreviewModel","Loaded model or slot");
                question=Field("PreviewQuestion","What are you looking for?");
                var buttons=new WrapPanel();
                content.Children.Add(buttons);
                var add=chat.AppAction(buttons,"Add selected");
                add.Name="PreviewAdd";
                chat.AppAction(buttons,"Clear",Clear);
                list=chat.AppHint(content,"");
                send=chat.AppAction(content,"Send question and listed labels",primary:true);
                send.Name="PreviewSend";
                note=chat.AppHint(content,"");
                note.Name="PreviewResult";
                foreach (var box in new[]{question,model,endpoint})
                    box.TextChanged+=(_,e)=>{ note.Text=""; Update(); };
                add.Click+=(_,e)=>{
                    if (!(rows.SelectedItem is ControlRow row) || row.Node.Disabled ||
                        string.IsNullOrWhiteSpace(row.Node.Name) || row.ToString().Length>160 ||
                        labels.Count>=12 || labels.ContainsValue(row.ToString())) {
                        note.Text="Choose a different enabled control with a short, distinct name.";
                        return;
                    }
                    labels[row.Id]=row.ToString();
                    note.Text="";
                    Update();
                };
                void Update() {
                    list.Text=string.Join(Environment.NewLine,labels.Values);
                    send.IsEnabled=labels.Count>0 && new[]{question,model,endpoint}.All(x=>!string.IsNullOrWhiteSpace(x.Text));
                }
                Update();
                send.Click+=async (_,e)=>{
                    if (token.IsCancellationRequested || !send.IsEnabled || !View.IsEnabled) return;
                    string address=endpoint.Text,route=model.Text,request=question.Text;
                    var approved=new Dictionary<int,string>(labels);
                    reading(true);
                    View.IsEnabled=false;
                    int? chosen;
                    try {
                        note.Text="Waiting for a local suggestion…";
                        try {
                            chosen=await ControlPreview.ChooseAsync(address,route,request,approved,token);
                        } catch (Exception ex) {
                            if (!token.IsCancellationRequested) note.Text=ex.Message;
                            return;
                        }
                        token.ThrowIfCancellationRequested();
                        if (!chosen.HasValue) { note.Text="No match. No action taken."; return; }
                        verify();
                        var current=await session.ReadAsync(chosen.Value,token);
                        token.ThrowIfCancellationRequested();
                        verify();
                        string label=new ControlRow(current).ToString();
                        note.Text=!current.Disabled && approved[chosen.Value]==label
                            ? "Suggestion • "+label+" · No action taken."
                            : "The suggested control changed. Read the controls again.";
                    } catch (Exception) {
                        if (!token.IsCancellationRequested) await stop("Couldn’t recheck the suggested control. Inspect the target again.");
                    } finally {
                        if (!token.IsCancellationRequested) { View.IsEnabled=true; reading(false); }
                    }
                };
            }

            internal void Clear() {
                labels.Clear();
                list.Text=note.Text="";
                send.IsEnabled=false;
            }
            internal void Close() {
                lifetime.Cancel();
                Clear();
                question.Clear();
                lifetime.Dispose();
            }
        }
    }
}
