using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

internal static partial class Smoke
{
    static async Task ObservationUi(string executable,bool browser)
    {
        var chat=FreshWindow();
        chat.ObserverProgram=executable;
        chat.Prompt.Text="Unsent draft";
        var dialog=chat.AppLibrary();
        Window fixture=null;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        void Click(string name) {
            dialog.UpdateLayout();
            var button=Find<Button>(name);
            if (button==null || !button.IsVisible || !button.IsEnabled) throw new Exception("Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        try {
            dialog.ShowActivated=false;
            dialog.Opacity=0;
            dialog.Show();
            Click("OpenInspector");
            var windows=Find<ComboBox>("InspectWindows");
            var rows=Find<ListBox>("ControlRows");
            var status=Find<TextBlock>("ObservationStatus");
            var stop=Find<Button>("StopInspector");
            var setup=Find<Button>("ChooseObserver");
            async Task Wait(Func<bool> done) {
                var timer=Stopwatch.StartNew();
                while (!done() && timer.ElapsedMilliseconds<25000) await Task.Delay(25);
                if (!done()) throw new TimeoutException("Inspector still waiting. "+status.Text);
            }
            async Task Observe(string button) {
                Click(button);
                await Wait(()=>rows.IsEnabled || setup.IsVisible);
                if (!rows.IsVisible || !stop.IsVisible) throw new Exception(button+" failed. "+status.Text);
            }
            object Item(string label) => rows.Items.Cast<object>().SingleOrDefault(row=>row.ToString().EndsWith(label,StringComparison.Ordinal));

            var remember=new CheckBox {Content="Remember"};
            var other=new CheckBox {Content="Notifications"};
            bool input=false;
            int stateChanges=0;
            try {
                if (browser) {
                    await Observe("InspectBrowser");
                    Check(rows.Items.Count==0,"browser waits for an explicit read");
                    await Observe("ReadControls");
                } else {
                    // Use this STA's own UIA provider. Never enumerate other windows or send desktop input.
                    fixture=new Window {
                        Owner=dialog,Title="Observation fixture",ShowActivated=false,ShowInTaskbar=false,Opacity=0,
                        Width=240,Height=120,Content=new StackPanel {Margin=new Thickness(12),Children={remember,other}}
                    };
                    fixture.PreviewKeyDown+=(_,e)=>input=true;
                    fixture.PreviewMouseDown+=(_,e)=>input=true;
                    fixture.GotKeyboardFocus+=(_,e)=>input=true;
                    fixture.AddHandler(Button.ClickEvent,new RoutedEventHandler((_,e)=>input=true),true);
                    fixture.Show();
                    fixture.UpdateLayout();
                    fixture.AddHandler(CheckBox.CheckedEvent,new RoutedEventHandler((_,e)=>stateChanges++),true);
                    fixture.AddHandler(CheckBox.UncheckedEvent,new RoutedEventHandler((_,e)=>stateChanges++),true);
                    windows.ItemsSource=new[]{new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title)};
                    windows.SelectedIndex=0;
                    await Observe("InspectWindow");
                }
                var original=Item(browser ? "Open a site in this tab" : "Remember");
                Check(original!=null && (browser ? original.ToString().StartsWith("heading") :
                    original.ToString().StartsWith("checkbox") && original.ToString().Contains(" unchecked")),
                    browser ? "read the offline browser introduction" : "read the fixture checkbox");
                rows.SelectedItem=original;
                if (!browser) remember.IsChecked=other.IsChecked=true;
                await Observe("ReadSelected");
                Check(rows.SelectedItem!=null && rows.SelectedItem!=original && status.Text.StartsWith("Selected item refreshed") &&
                    (browser ? rows.SelectedItem.ToString()==original.ToString() :
                     rows.SelectedItem.ToString().Contains(" checked") && Item("Notifications")?.ToString().Contains(" unchecked")==true),
                    "targeted reread updates only the selected row");
                if (!browser) {
                    await Observe("ReadControls");
                    Check(Item("Notifications")?.ToString().Contains(" checked")==true && Item("Remember")?.ToString().Contains(" checked")==true,
                        "refresh reads both fixture changes");
                }
            } finally {
                if (stop.IsVisible) {
                    Click("StopInspector");
                    await Wait(()=>setup.IsVisible);
                }
            }
            Check(!stop.IsVisible && rows.Items.Count==0 && windows.Items.Count==0 && status.Text.StartsWith("Stopped."),
                "Stop releases the observer and clears labels and target choices");
            if (!browser) {
                var selected=new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title);
                windows.ItemsSource=new[]{selected};
                windows.SelectedIndex=0;
                fixture.Title="Changed target";
                Click("InspectWindow");
                Check(!stop.IsVisible && rows.Items.Count==0 && setup.IsVisible,
                    "a changed title requires a new selection before launch");
                fixture.Title=selected.ToString();
                await Observe("InspectWindow");
                Check(rows.Items.Count>0,"a fresh session can reopen an available target");
            }
            Click("AppsBack");
            Check(Find<Button>("OpenInspector")!=null && Find<ListBox>("ControlRows")==null && rows.Items.Count==0,
                "Back returns to Apps and clears a live view immediately");
            await chat.ObserverShutdown;
            if (!browser) {
                Click("OpenInspector");
                windows=Find<ComboBox>("InspectWindows");
                windows.ItemsSource=new[]{new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title)};
                windows.SelectedIndex=0;
                var pendingRows=Find<ListBox>("ControlRows");
                Click("InspectWindow");
                Click("AppsBack");
                await chat.ObserverShutdown;
                Check(pendingRows.Items.Count==0 && Find<Button>("OpenInspector")!=null,
                    "Back during startup revokes the pending read");
            }
            Check(!input && (browser || stateChanges==2 && remember.IsChecked==true && other.IsChecked==true) &&
                chat.Engine==null && chat.History.Count==0 && chat.Prompt.Text=="Unsent draft" &&
                ((Grid)chat.Window.FindName("VoiceOverlay")).Visibility==Visibility.Collapsed,
                "inspection leaves input, draft, voice and chat alone");
        } finally {
            fixture?.Close();
            dialog.Close();
            chat.Window.Close();
        }
    }
}
