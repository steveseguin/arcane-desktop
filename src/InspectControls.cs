using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // An explicit choice for this Desktop instance only. No PATH lookup or auto-start.
        internal string ObserverProgram;
        internal Task ObserverShutdown { get; private set; }=Task.CompletedTask;

        internal sealed class ControlRow
        {
            internal readonly int Id;
            internal readonly ObservedControl Node;
            readonly string label;
            internal ControlRow(ObservedControl item)
            {
                Id=item.Id;
                Node=item;
                string state=item.Checked=="true" ? " · checked" : item.Checked=="false" ? " · unchecked" :
                    item.Checked=="mixed" ? " · mixed" : "";
                if (item.Selected.HasValue) state+=item.Selected.Value ? " · selected" : " · unselected";
                if (item.Disabled) state+=" · disabled";
                if (!item.Actionable) state+=" · view only";
                // Treat window labels as plain text, never UI markup or instructions.
                label=Regex.Replace(item.Role+state+"   "+item.Name,@"[\p{Cc}\p{Cf}]"," ");
            }
            public override string ToString() => label;
        }

        static CheckBox WindowLayersOption() => new CheckBox {
            Name="WindowLayers",Margin=new Thickness(0,8,0,5),
            Content=new TextBlock {TextWrapping=TextWrapping.Wrap,MaxWidth=400,
                Text="Include menus and modal dialogs owned by the selected window (updated v4 pack). Their labels may contain private information and will be included in approved goals."}
        };

        void InspectControls(AppPages ui,Action home,bool navigate=false,WindowView initialWindow=null)
        {
            var page=new StackPanel {Name=navigate?"NavigateControls":"InspectControls"};
            ui.Show(navigate?"Navigate with Cylon":"Inspect controls",page,home);
            var status=AppHint(page,"");
            status.Name="ObservationStatus";
            status.Visibility=Visibility.Collapsed;
            status.IsVisibleChanged+=(_,e)=>{ if (status.IsVisible) status.BringIntoView(); };
            var setup=new StackPanel();
            page.Children.Add(setup);
            setup.Children.Add(new TextBlock {Text=navigate?"Choose what to navigate":"Read a window or browser tab",FontSize=16,
                FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,0)});
            if (navigate) {
                AppHint(setup,"Use exact commands or review the labels before asking a model on this PC or a connected server. Use a trusted Cylon v3 or v4 pack.");
            } else {
                AppHint(setup,"Inspect visible labels and states on this PC. Labels may contain personal information. No model sees them unless you explicitly send a preview.");
                var speaker=AppAction(setup,"Speaker commands");
                speaker.Name="SpeakerCommands";
                speaker.Click+=(_,e)=>SpeakerCommands(ui,()=>InspectControls(ui,home));
            }
            var path=AppHint(setup,ObserverProgram ?? "Select ArcaneObserver.exe from a trusted observer pack. It runs with your Windows permissions.");
            var choose=AppAction(setup,"Choose observer…",primary:ObserverProgram==null);
            choose.Name="ChooseObserver";
            var targets=new StackPanel {IsEnabled=ObserverProgram!=null,Margin=new Thickness(0,12,0,0),
                Visibility=ObserverProgram==null ? Visibility.Collapsed : Visibility.Visible};
            setup.Children.Add(targets);
            var assist=new CheckBox {Name="AllowReview",Content="Review individual changes",Margin=new Thickness(0,3,0,4)};
            var context=new CheckBox {Name="ControlContext",Margin=new Thickness(0,6,0,4),
                Content=new TextBlock {TextWrapping=TextWrapping.Wrap,MaxWidth=400,
                    Text="Include row and group names and dropdown choices (updated v4 pack). Choices in closed web lists and the current selection may be private. Check the preview before sharing."}};
            bool shortcut=initialWindow!=null;
            TextBox address=null,initialTask=null;
            var guide=new CheckBox {Name="AllowGoalNavigation",Content="Enable continuous navigation (v4)",Margin=new Thickness(0,5,0,3)};
            if (navigate) {
                if (server!=null && !server.UsesKeeper && !string.IsNullOrWhiteSpace(server.Model)) {
                    if (!shortcut) AppAction(targets,"Work across two apps…",()=>{
                        if (ObserverProgram!=null && server!=null && !server.UsesKeeper && !string.IsNullOrWhiteSpace(server.Model))
                            PairNavigator(ui,()=>InspectControls(ui,home,true),server,ObserverProgram);
                    }).Name="OpenPairNavigator";
                    targets.Children.Add(guide);
                    AppHint(targets,"You can approve one goal after reading the controls. Edits and button presses still need a separate review.");
                }
                targets.Children.Add(context);
                if (shortcut) {
                    AppHint(targets,"Optional task for this window. Press Enter to read controls locally.");
                    initialTask=AppField(targets);
                    initialTask.Name="WindowTask";
                    initialTask.MaxLength=512;
                    AutomationProperties.SetName(initialTask,"Task for this window");
                    initialTask.Loaded+=(_,e)=>initialTask.Focus();
                } else {
                    AppHint(targets,"Enter a web address or leave it blank to try Cylon’s practice page.");
                    address=AppField(targets);
                    address.Name="NavigationAddress";
                    AutomationProperties.SetName(address,"Starting web address");
                }
            } else {
                targets.Children.Add(assist);
                AppHint(targets,"Off by default. Turn this on before starting to review checkbox changes or fill an empty text box. Each change needs your approval.");
            }
            choose.Click+=(_,e)=>{
                var picker=new Microsoft.Win32.OpenFileDialog {
                    Title="Choose a trusted local observer",Filter="Arcane observer|ArcaneObserver.exe",
                    CheckFileExists=true,Multiselect=false
                };
                if (picker.ShowDialog(ui.Dialog)!=true) return;
                if (!string.Equals(Path.GetFileName(picker.FileName),"ArcaneObserver.exe",StringComparison.OrdinalIgnoreCase)) {
                    targets.IsEnabled=false;
                    targets.Visibility=Visibility.Collapsed;
                    ObserverProgram=null;
                    path.Text="Choose the ArcaneObserver.exe application.";
                    return;
                }
                path.Text=ObserverProgram=picker.FileName;
                choose.Style=(Style)Window.FindResource(typeof(Button));
                targets.IsEnabled=true;
                targets.Visibility=Visibility.Visible;
            };

            Button browser=null;
            if (!shortcut) {
                browser=AppAction(targets,"Open temporary browser",primary:navigate);
                browser.Name="InspectBrowser";
                AppHint(targets,"Or list open windows and select one to read.");
            }
            var windows=new ComboBox {Name="InspectWindows",Height=34,Padding=new Thickness(6),
                DisplayMemberPath=nameof(WindowView.ObservationLabel)};
            AutomationProperties.SetName(windows,"Window to inspect");
            targets.Children.Add(windows);
            var windowButtons=new WrapPanel();
            targets.Children.Add(windowButtons);
            var list=AppAction(windowButtons,"List windows");
            list.Name="ListWindows";
            var inspect=AppAction(windowButtons,"Read window",primary:shortcut || !navigate);
            inspect.Name="InspectWindow";
            inspect.IsEnabled=false;
            var visual=VisualButtonLabels();
            var layers=WindowLayersOption();
            if (navigate) targets.Children.Add(layers);
            if (navigate && targets.Children.Contains(guide)) {
                targets.Children.Add(visual);
                visual.Visibility=Visibility.Collapsed;
                guide.Checked+=(_,e)=>visual.Visibility=Visibility.Visible;
                guide.Unchecked+=(_,e)=>{visual.IsChecked=false; visual.Visibility=Visibility.Collapsed;};
            }
            windows.SelectionChanged+=(_,e)=>{
                inspect.IsEnabled=windows.SelectedItem is WindowView;
                initialTask?.Clear();
            };
            if (initialWindow!=null) {
                windows.ItemsSource=new[]{initialWindow};
                windows.SelectedItem=initialWindow;
            }
            list.Click+=(_,e)=>{
                windows.SelectedIndex=-1;
                windows.ItemsSource=WindowView.Choices();
                windows.IsDropDownOpen=windows.Items.Count>0;
                if (windows.Items.Count==0) {
                    status.Visibility=Visibility.Visible;
                    status.Text="No other windows found. Open or restore a window, then list again.";
                }
            };

            var live=new StackPanel {Visibility=Visibility.Collapsed};
            page.Children.Add(live);
            var scope=AppHint(live,"");
            var buttons=new WrapPanel();
            live.Children.Add(buttons);
            var refresh=AppAction(buttons,"Read controls",primary:true);
            refresh.Name="ReadControls";
            var read=AppAction(buttons,"Read selected");
            read.Name="ReadSelected";
            if (navigate) read.Visibility=Visibility.Collapsed;
            var rows=new ObservableCollection<ControlRow>();
            var controls=new ListBox {Name="ControlRows",ItemsSource=rows,Height=navigate?116:238,Margin=new Thickness(0,9,0,0)};
            AutomationProperties.SetName(controls,"Observed controls");
            live.Children.Add(controls);
            var stop=AppAction(ui.Actions,"Stop");
            stop.Name="StopInspector";
            stop.Visibility=Visibility.Collapsed;

            ObservationSession current=null;
            ControlPanel commands=null;
            ControlSuggestions suggestions=null;
            ControlDraftPanel draft=null;
            ControlNavigator navigator=null;
            WindowView selectedWindow=null;
            bool detached=false;
            void LockSource(bool busy) {
                controls.IsEnabled=refresh.IsEnabled=!busy;
                read.IsEnabled=!busy && controls.SelectedIndex>=0;
                if (busy) commands?.Discard();
                if (commands!=null) commands.Body.IsEnabled=!busy;
                if (suggestions!=null) suggestions.View.IsEnabled=!busy;
                if (navigator!=null) navigator.Body.IsEnabled=!busy;
            }
            void Reading(bool busy) {
                LockSource(busy);
                if (draft!=null) draft.View.IsEnabled=!busy;
            }
            controls.SelectionChanged+=(_,e)=>{
                read.IsEnabled=controls.IsEnabled && controls.SelectedIndex>=0;
                commands?.Discard();
            };

            void Publish(System.Collections.Generic.IReadOnlyList<ObservedControl> scene) {
                var display=navigate ? scene.OrderByDescending(NavigationChoices.Candidate).AsEnumerable() : scene;
                rows=new ObservableCollection<ControlRow>(display.Select(item=>new ControlRow(item)));
                controls.ItemsSource=rows;
                if (navigator!=null) {
                    if (selectedWindow==null) scope.Text=(current.Origin=="about:blank"?"Temporary tab":current.Origin)+
                        " · Stop or Back closes this browser.";
                    else scope.Text="Window · "+selectedWindow.ObservationLabel+current.LayerLabel;
                    navigator.Update(scene);
                }
            }

            const string stopped="Stopped. The observed labels have been cleared.";
            async Task Stop(string message) {
                var previous=current;
                if (previous==null) return;
                current=null; // Invalidate pending results before awaiting shutdown.
                Task closingDraft=Task.CompletedTask;
                if (navigator!=null) {
                    if (navigator.Pending) message="Stopped during a plan. Check the target before trying again.";
                    navigator.Close();
                    live.Children.Remove(navigator.Body);
                    navigator=null;
                }
                if (draft!=null) {
                    if (draft.Pending) message="Stopped during a draft. Check the destination before doing anything else.";
                    closingDraft=draft.CloseAsync();
                    live.Children.Remove(draft.View);
                    draft=null;
                }
                if (suggestions!=null) {
                    suggestions.Close();
                    live.Children.Remove(suggestions.View);
                    suggestions=null;
                }
                if (commands!=null) {
                    if (commands.Pending) message="Stopped during a change. Check the target before doing anything else.";
                    commands.Close();
                    live.Children.Remove(commands.Body);
                    commands=null;
                }
                rows.Clear();
                scope.Text="";
                selectedWindow=null;
                live.Visibility=stop.Visibility=Visibility.Collapsed;
                windows.ItemsSource=null;
                status.Text="Closing observer…";
                try {
                    ObserverShutdown=Task.WhenAll(previous.CloseAsync(),closingDraft);
                    await ObserverShutdown;
                }
                catch (IOException) { message="Could not confirm shutdown. Check the observer before restarting."; }
                if (detached) return;
                setup.Visibility=Visibility.Visible;
                status.Text=message;
                ui.Interrupt=null;
            }

            async Task Observe(bool start,bool openBrowser=false,ControlRow selected=null) {
                if (detached || (start && current!=null) || (!start && current==null)) return;
                var session=current;
                try {
                    status.Visibility=Visibility.Visible;
                    suggestions?.Clear();
                    navigator?.Discard();
                    Reading(true);
                    var timer=Stopwatch.StartNew();
                    if (start) {
                        if (!ObserverShutdown.IsCompleted) {
                            status.Text="The previous observer is closing. Please try again in a moment.";
                            return;
                        }
                        var window=windows.SelectedItem as WindowView;
                        if (!openBrowser && window==null) return;
                        string url=openBrowser && navigate ? address.Text.Trim() : "";
                        if (url.Length>0 && !ObservationSession.WebAddress(url)) {
                            status.Text="Enter an HTTP or HTTPS address without credentials, or leave it blank.";
                            return;
                        }
                        var args=openBrowser ? new[]{"--browser"} : window.ObservationArguments();
                        bool assisted=assist.IsChecked==true;
                        assist.IsChecked=false;
                        bool includeLayers=navigate && !openBrowser && layers.IsChecked==true;
                        bool allowGoals=navigate && guide.IsChecked==true;
                        bool includeContext=navigate && context.IsChecked==true;
                        context.IsChecked=false;
                        bool guiding=allowGoals || includeLayers || includeContext;
                        bool recognize=guiding && !openBrowser && visual.IsChecked==true;
                        layers.IsChecked=false;
                        guide.IsChecked=false;
                        if (navigate) {
                            args=args.Concat(new[]{guiding?"--guide":"--navigate"}).ToArray();
                            if (includeContext) args=args.Concat(new[]{"--context"}).ToArray();
                            if (recognize) args=args.Concat(new[]{"--button-labels"}).ToArray();
                            if (includeLayers) args=args.Concat(new[]{"--window-layers"}).ToArray();
                        } else if (assisted) args=args.Concat(new[]{"--assist"}).ToArray();
                        var pipe=new ObservationPipe(ObserverProgram,args);
                        session=current=new ObservationSession(openBrowser ? "browser" : "window",pipe.ExchangeAsync,pipe.CloseAsync,includeLayers);
                        selectedWindow=openBrowser ? null : window;
                        pipe.Disconnected+=()=>ui.Dialog.Dispatcher.InvokeAsync(async ()=>{
                            if (current==session) await Stop(includeContext ? "Observer disconnected. Row and dropdown support requires an updated v4 pack." :
                                guiding ? "Observer disconnected. Check the target and use a v4 observer pack." :
                                navigate ? "Observer disconnected. Check the target and observer pack." :
                                "The observer disconnected. Start a new session.");
                        });
                        ui.Interrupt=async ()=>await Stop(stopped);
                        stop.Visibility=Visibility.Visible;
                        setup.Visibility=Visibility.Collapsed;
                        status.Text="Starting observer…";
                        scope.Text=openBrowser ? "Temporary browser · Stopping, leaving this page or a failed read closes the browser. Save your work first." :
                            "Window · "+window.ObservationLabel;
                        if (guiding) await session.StartGuideAsync(ui.Closed,url.Length>0?url:null);
                        else if (navigate) await session.StartNavigationAsync(ui.Closed,url.Length>0?url:null);
                        else if (assisted) await session.StartAssistedAsync(ui.Closed);
                        else await session.StartAsync(ui.Closed);
                        if (current!=session) return;
                        if (navigate) {
                            address?.Clear();
                            navigator=new ControlNavigator(this,ui,session,Reading,()=>selectedWindow?.VerifyObservation(),
                                Publish,Stop,selectedWindow?.ObservationLabel,status,allowGoals);
                            live.Children.Add(navigator.Body);
                        } else if (assisted) {
                            commands=new ControlPanel(this,ui,session,controls,Reading,
                                ()=>selectedWindow?.VerifyObservation(),Publish,Stop);
                            live.Children.Add(commands.Body);
                        } else {
                            suggestions=new ControlSuggestions(this,ui,session,controls,Reading,
                                ()=>selectedWindow?.VerifyObservation(),Stop);
                            live.Children.Add(suggestions.View);
                            if (openBrowser) {
                                draft=new ControlDraftPanel(this,ui,session,controls,LockSource,suggestions.Clear,Publish,Stop);
                                live.Children.Add(draft.View);
                            }
                        }
                        live.Visibility=Visibility.Visible;
                        if (openBrowser && !navigate) {
                            status.Text="Open a site in the first tab, then choose Read controls. Inspection stays on that document.";
                            return;
                        }
                    }
                    selectedWindow?.VerifyObservation();
                    status.Text="Reading…";
                    if (selected!=null && commands==null) {
                        int index=rows.IndexOf(selected);
                        var next=await session.ReadAsync(selected.Id,ui.Closed);
                        if (current!=session) return;
                        selectedWindow?.VerifyObservation();
                        rows[index]=new ControlRow(next);
                        controls.SelectedIndex=index;
                    } else {
                        var scene=await session.SceneAsync(ui.Closed);
                        if (current!=session) return;
                        selectedWindow?.VerifyObservation();
                        Publish(scene);
                        if (start && initialTask!=null) {
                            navigator.StartTask(initialTask.Text);
                            initialTask.Clear();
                        }
                        // A change must bind to a complete scene with a current revision.
                        if (selected!=null) controls.SelectedItem=rows.Single(item=>item.Id==selected.Id &&
                            item.Node.Role==selected.Node.Role && item.Node.Name==selected.Node.Name);
                    }
                    status.Text=(selected==null ? rows.Count+" items" : "Selected item refreshed")+
                        " · "+timer.Elapsed.TotalMilliseconds.ToString("0.#")+" ms";
                } catch (Exception) {
                    if (current!=session) return;
                    if (session==null) status.Text="Check the observer file and select an available target.";
                    else await Stop(navigate ? "Navigation ended. Check the target and address. Continuous navigation needs a v4 pack." :
                        "Inspection ended. Check the observer and target, then start a new session.");
                } finally { if (current==session && session!=null) Reading(false); }
            }
            if (browser!=null) browser.Click+=async (_,e)=>await Observe(true,true);
            if (initialTask!=null) initialTask.KeyDown+=async (_,e)=>{
                if (e.Key!=System.Windows.Input.Key.Enter) return;
                e.Handled=true;
                if (!e.IsRepeat && inspect.IsEnabled) await Observe(true);
            };
            inspect.Click+=async (_,e)=>await Observe(true);
            refresh.Click+=async (_,e)=>await Observe(false);
            read.Click+=async (_,e)=>{ if (controls.SelectedItem is ControlRow row) await Observe(false,selected:row); };
            stop.Click+=async (_,e)=>await Stop(stopped);
            ui.OnAway=()=>{ _=Stop("Windows session interrupted. Start a new inspection when ready."); };
            // Revoke on Back and close before a waiting StartAsync can continue.
            ui.PageLeaving=()=>{
                if (commands?.Pending==true || draft?.Pending==true || navigator?.Pending==true)
                    Notice("A change was interrupted. Check the target before trying again.");
                detached=true;
                _=Stop("");
            };
        }
    }
}
