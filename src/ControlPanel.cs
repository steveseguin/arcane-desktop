using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        void SpeakerCommands(AppPages ui,Action back)
        {
            var stack=new StackPanel();
            ui.Show("Speaker commands",stack,back);
            var panel=new ControlPanel(this,ui);
            stack.Children.Add(panel.Body);
            ui.PageLeaving=()=>{
                if (panel.Pending) Notice("A speaker change was interrupted. Check the current Windows sound settings.");
                panel.Close();
            };
            ui.Interrupt=back;
            ui.OnAway=back;
            AppAction(ui.Actions,"Stop",back);
        }

        // This panel has no connection to prompts, model output, notifications or
        // the chat retry path. Dictation and typed words go to the same resolver.
        sealed class ControlPanel
        {
            internal readonly StackPanel Body=new StackPanel();
            internal bool Pending {get; private set;}
            readonly CancellationTokenSource lifetime;
            readonly DispatcherTimer expiry=new DispatcherTimer {Interval=TimeSpan.FromSeconds(30)};
            readonly Stopwatch age=new Stopwatch();
            readonly TextBox words;
            readonly TextBlock note;
            readonly Button confirm,discard;
            readonly CheckBox speak;
            ControlRequest proposal;
            Computer speaker;
            bool busy;

            internal ControlPanel(ChatWindow chat,AppPages ui,ObservationSession session=null,
                ListBox controls=null,Action<bool> reading=null,Action verify=null,
                Action<IReadOnlyList<ObservedControl>> publish=null,Func<string,Task> stop=null)
            {
                lifetime=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed);
                var token=lifetime.Token;
                bool system=session==null;
                chat.AppHint(Body,system
                    ? "Set speaker volume to 30%, mute or unmute. You’ll review the change first."
                    : "Select one control. Try “Turn it on”, “Is it still on?” or “Set Workspace name to Studio”. Changes can trigger actions in the app.");
                words=AppField(Body);
                words.Name="ControlWords";
                words.MaxLength=220;
                AutomationProperties.SetName(words,"Local command");
                var actions=new WrapPanel();
                Body.Children.Add(actions);
                var review=chat.AppAction(actions,"Review",primary:true);
                review.Name="ReviewControl";
                var dictate=chat.AppAction(actions,"Dictate");
                dictate.Name="DictateControl";
                speak=new CheckBox {Content="Speak results on this PC",Margin=new Thickness(0,7,0,4)};
                Body.Children.Add(speak);
                note=chat.AppHint(Body,"");
                note.Name="ControlResult";
                var decisions=new WrapPanel();
                Body.Children.Add(decisions);
                confirm=chat.AppAction(decisions,"Approve once",primary:true);
                confirm.Name="ApproveControl";
                discard=chat.AppAction(decisions,"Discard",Discard);
                discard.Name="DiscardControl";
                words.TextChanged+=(_,e)=>Discard();
                expiry.Tick+=(_,e)=>{ Discard(); note.Text="Review expired. Check the current selection again."; };
                Discard();

                void Working(bool active) {
                    busy=active;
                    reading?.Invoke(active);
                    Body.IsEnabled=!active;
                }
                async Task Result(string feedback) {
                    note.Text=feedback;
                    if (speak.IsChecked!=true || token.IsCancellationRequested) return;
                    try {
                        await Task.Run(()=>chat.SpeakNow(feedback,Speech.Auto,"",token),token);
                    } catch (Exception) {
                        if (!token.IsCancellationRequested) note.Text+=" Audio unavailable.";
                    }
                }
                async Task<ObservedControl> Refresh(ObservedControl target) {
                    token.ThrowIfCancellationRequested();
                    verify();
                    var scene=await session.SceneAsync(token);
                    token.ThrowIfCancellationRequested();
                    verify();
                    var item=scene.Single(x=>x.Id==target.Id);
                    if (item.Name!=target.Name || item.Role!=target.Role || item.Disabled)
                        throw new InvalidDataException();
                    publish(scene);
                    controls.SelectedItem=controls.Items.Cast<ControlRow>().Single(x=>x.Id==item.Id);
                    return item;
                }
                async Task Review() {
                    if (busy || token.IsCancellationRequested) return;
                    Discard();
                    string text=words.Text;
                    if (string.Equals(text.Trim().TrimEnd('.'),"stop",StringComparison.OrdinalIgnoreCase)) {
                        ui.Interrupt?.Invoke();
                        return;
                    }
                    if (system) {
                        var parsed=Computer.Parse(text);
                        if (parsed!=null && (parsed.Percent.HasValue || parsed.Mute.HasValue)) {
                            speaker=parsed;
                            note.Text="Review • "+parsed.Description+" on this PC.";
                        }
                    } else if (controls.SelectedItem is ControlRow selected) {
                        var next=ControlRequest.Resolve(text,selected.Node,controls.Items.Cast<ControlRow>().Select(x=>x.Node).ToList());
                        if (next!=null && next.IsRead) {
                            Working(true);
                            try {
                                var item=await Refresh(selected.Node);
                                await Result(item.Checked=="true" ? "It is on." : item.Checked=="false" ?
                                    "It is off." : "I couldn’t verify the state.");
                            } catch (Exception) {
                                if (!token.IsCancellationRequested) await stop("Could not verify that control. Inspect it again.");
                            } finally { if (!token.IsCancellationRequested) Working(false); }
                            return;
                        }
                        if (next!=null) {
                            proposal=next;
                            note.Text=next.Checked.HasValue
                                ? "Review • Turn "+next.Target.Name+(next.Checked.Value ? " on." : " off.")
                                : "Review • Fill the empty field “"+next.Target.Name+"” with “"+next.Text+"”.";
                        }
                    }
                    if (proposal==null && speaker==null) {
                        note.Text="No action. Use one supported command with an unambiguous target.";
                        return;
                    }
                    age.Restart();
                    expiry.Start();
                    confirm.Visibility=discard.Visibility=Visibility.Visible;
                    confirm.BringIntoView();
                }

                review.Click+=async (_,e)=>await Review();
                dictate.Click+=async (_,e)=>{
                    if (busy || token.IsCancellationRequested) return;
                    Discard();
                    if (!chat.RecognitionReady || !Microphone.HasInput) {
                        note.Text="Choose a recognizer in Speech settings and connect a microphone to dictate.";
                        return;
                    }
                    Working(true);
                    words.Clear();
                    note.Text="Listening locally… Pause when finished.";
                    try {
                        string transcript=await chat.PeerWords(token,english:true);
                        token.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length>words.MaxLength)
                            throw new InvalidDataException();
                        words.Text=transcript;
                    } catch (Exception) {
                        if (!token.IsCancellationRequested) note.Text="No command. Check your microphone or try a shorter request.";
                        return;
                    } finally { if (!token.IsCancellationRequested) Working(false); }
                    await Review();
                };
                confirm.Click+=async (_,e)=>{
                    if (busy || token.IsCancellationRequested || (proposal==null && speaker==null)) return;
                    var change=proposal;
                    var audio=speaker;
                    bool expired=age.Elapsed>=expiry.Interval;
                    Discard();
                    if (expired) { note.Text="Review expired. Review again."; return; }
                    Working(true);
                    try {
                        string feedback;
                        if (system) {
                            Pending=true;
                            using (var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                                limit.CancelAfter(3000);
                                feedback=await Task.Run(()=>audio.RunSpeakers(limit.Token),limit.Token);
                            }
                            token.ThrowIfCancellationRequested();
                            Pending=false;
                        } else {
                            if ((controls.SelectedItem as ControlRow)?.Node!=change.Target)
                                throw new InvalidDataException();
                            verify();
                            Pending=true;
                            var result=await session.ApplyAsync(change,token);
                            token.ThrowIfCancellationRequested();
                            if (result=="unknown") throw new IOException();
                            if (result=="withheld") {
                                Pending=false;
                                await stop("No input sent. The target or approval was unavailable. Check the selection again.");
                                return;
                            }
                            var observed=await Refresh(change.Target);
                            if (change.Checked.HasValue && observed.Checked!=(change.Checked.Value ? "true" : "false"))
                                throw new IOException();
                            Pending=false;
                            feedback=result=="unchanged" ? "It was already set." :
                                change.Checked.HasValue ? (change.Checked.Value ? "Verified on." : "Verified off.") :
                                "Verified the field value.";
                        }
                        words.Clear();
                        await Result(feedback);
                    } catch (Exception) {
                        if (token.IsCancellationRequested) return;
                        if (system) {
                            Pending=false;
                            note.Text="Couldn’t verify the speakers. Check before trying again.";
                        }
                        else await stop("Could not verify the change. Check the target before doing anything else.");
                    } finally { if (!token.IsCancellationRequested) Working(false); }
                };
            }

            internal void Discard() {
                expiry.Stop();
                age.Reset();
                proposal=null;
                speaker=null;
                confirm.Visibility=discard.Visibility=Visibility.Collapsed;
                note.Text="";
            }

            internal void Close() {
                lifetime.Cancel();
                Discard();
                words.Clear();
                lifetime.Dispose();
            }
        }
    }
}
