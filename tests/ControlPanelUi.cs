using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

internal static partial class Smoke
{
    static async Task ControlPanelUi(string executable)
    {
        var chat=FreshWindow();
        chat.ObserverProgram=executable;
        chat.Prompt.Text="Unsent draft";
        var dialog=chat.AppLibrary();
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
            var allow=Find<CheckBox>("AllowReview");
            var windows=Find<ComboBox>("InspectWindows");
            var rows=Find<ListBox>("ControlRows");
            var setup=Find<Button>("ChooseObserver");
            var status=Find<TextBlock>("ObservationStatus");
            Check(allow.IsChecked!=true && Find<TextBox>("ControlWords")==null,"command review starts off");

            // Only this owned fixture is offered to the observer. Count actual changes
            // independently of both the command receipt and the inspector's readback.
            var remember=new CheckBox {Content="Remember"};
            var other=new CheckBox {Content="Notifications"};
            var field=new TextBox {Height=30};
            AutomationProperties.SetName(field,"Workspace name");
            var fixture=new Window {
                Owner=dialog,Title="Command test fixture",ShowActivated=false,ShowInTaskbar=false,
                WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=260,Height=150,
                Content=new StackPanel {Margin=new Thickness(12),Children={remember,other,field}}
            };
            fixture.Show();
            fixture.UpdateLayout();
            int toggles=0,edits=0;
            bool unexpected=false;
            remember.Checked+=(_,e)=>toggles++;
            remember.Unchecked+=(_,e)=>toggles++;
            field.TextChanged+=(_,e)=>edits++;
            other.Checked+=(_,e)=>unexpected=true;
            fixture.PreviewKeyDown+=(_,e)=>unexpected=true;
            fixture.PreviewMouseDown+=(_,e)=>unexpected=true;
            windows.ItemsSource=new[]{new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title)};
            windows.SelectedIndex=0;
            allow.IsChecked=true;

            async Task Invoke(string name,bool expectStop=false) {
                Click(name);
                var timer=Stopwatch.StartNew();
                while (!setup.IsVisible && !(rows.IsVisible && rows.IsEnabled)) {
                    if (timer.ElapsedMilliseconds>25000) throw new TimeoutException(name+" timed out. "+status.Text);
                    await Task.Delay(25);
                }
                dialog.UpdateLayout();
                if (setup.IsVisible!=expectStop) throw new Exception(name+" unexpected session state. "+status.Text);
            }
            await Invoke("InspectWindow");
            var words=Find<TextBox>("ControlWords");
            var note=Find<TextBlock>("ControlResult");
            var approve=Find<Button>("ApproveControl");
            Check(((StackPanel)note.Parent).Children.OfType<CheckBox>().Single().IsChecked!=true,
                "spoken results remain off");
            void Select(string label) {
                rows.SelectedItem=rows.Items.Cast<object>().Single(item=>item.ToString().EndsWith(label,StringComparison.Ordinal));
            }
            async Task Review(string text,bool change=true) {
                int before=toggles+edits;
                words.Text=text;
                await Invoke("ReviewControl");
                if (before!=toggles+edits || approve.IsVisible!=change)
                    throw new Exception("Unexpected input or approval state during review. "+note.Text);
            }

            Select("Remember");
            await Review("Turn on Remember");
            Click("DiscardControl");
            Check(!approve.IsVisible && toggles==0 && edits==0,"discard leaves the fixture untouched");
            await Review("Turn it on");
            Select("Notifications");
            Check(!approve.IsVisible && !unexpected,"changing the selected row cancels the proposal");
            Select("Remember");
            await Review("Only look and turn it on",false);
            await Invoke("ReadSelected");
            await Review("Turn on Remember");
            await Invoke("ApproveControl");
            Check(note.Text=="Verified on." && remember.IsChecked==true && toggles==1 && !approve.IsVisible,
                "one approval turns on the selected checkbox once");
            await Review("Is it still on?",false);
            Check(note.Text=="It is on." && toggles==1 && edits==0,"a question reads without changing the fixture");
            await Review("Turn it on");
            await Invoke("ApproveControl");
            Check(note.Text=="It was already set." && toggles==1,"repeat does not toggle again");
            await Review("Turn it off");
            await Invoke("ApproveControl");
            Check(note.Text=="Verified off." && remember.IsChecked==false && toggles==2,"turn off in the same session");

            Select("Workspace name");
            await Review("Set Workspace name to Studio");
            Check(field.Text=="" && edits==0,"review does not fill the field");
            await Invoke("ApproveControl");
            Check(note.Text=="Verified the field value." && field.Text=="Studio" && edits==1,
                "one approval fills the selected empty field");
            await Review("Set Workspace name to Replace");
            await Invoke("ApproveControl",expectStop:true);
            Check(status.Text.StartsWith("No input sent.") && field.Text=="Studio" && edits==1 &&
                rows.Items.Count==0 && windows.Items.Count==0 && allow.IsChecked!=true && words.Text=="",
                "overwrite withheld, session cleared and review permission reset");
            Check(!unexpected && toggles==2 && chat.Prompt.Text=="Unsent draft" && chat.History.Count==0 &&
                chat.Engine==null && ((Grid)chat.Window.FindName("VoiceOverlay")).Visibility==Visibility.Collapsed,
                "no unrelated input, voice, chat or model changes");
        } finally {
            dialog.Close(); // Also closes the owned fixture.
            try { await chat.ObserverShutdown; }
            finally { chat.Window.Close(); }
        }
    }
}
