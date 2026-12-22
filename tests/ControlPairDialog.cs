using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

// Opt in separately. Windows must have an English OCR language. Supply only
// our disposable window objects to the actual picker, never enumerate the desktop.
internal static class ControlPairDialog
{
    const string Api="https://api.openai.com/v1";
    const string Goal="Copy the venue label from A into Project name in B, then press Show preview in B.";
    const string Visual="Visual button: Show preview";
    const string Venue="Cedar Harbor";
    const string Field="Project name";

    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    sealed class Planner : DelegatingHandler
    {
        readonly bool live;
        internal int Calls;
        internal Planner(bool live):base(new HttpClientHandler {UseProxy=false,UseCookies=false,AllowAutoRedirect=false})
        {
            this.live=live;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (live && request.Method==HttpMethod.Get && request.RequestUri.AbsoluteUri==Api+"/models")
                return await base.SendAsync(request,token);
            Check(request.Method==HttpMethod.Post && request.RequestUri.AbsoluteUri==Api+"/chat/completions" &&
                Calls<2,"Unexpected request.");
            var body=Json.Map(Json.Read(await request.Content.ReadAsStringAsync()));
            var messages=(object[])body["messages"];
            Check(messages.Length==2 && body.Count==4 && Json.Str(body,"model")== (live?"gpt-6-luna":"fixture") &&
                Json.Str(messages[0],"content").StartsWith("Work toward"),"Unexpected model or instructions.");
            var input=Json.Map(Json.Read(Json.Str(messages[1],"content")));
            var rows=((object[])input["controls"]).Cast<object[]>().ToArray();
            var history=(object[])input["history"];
            Check(input.Count==3 && Json.Str(input,"task")==Goal && rows.Length==3 &&
                history.SequenceEqual(new[]{"B copied to "+Field}.Take(Calls)),"Unexpected task or history.");
            string Id(string side,string role,string name) {
                var row=rows.Single(r=>r.Length==3 && Equals(r[1],role) && Equals(r[2],name));
                var id=(string)row[0];
                Check(id.Length==2 && id.StartsWith(side,StringComparison.Ordinal) && char.IsDigit(id[1]),"Unexpected row.");
                return id;
            }
            string source=Id("A","text",Venue),field=Id("B","textbox",Field),button=Id("B","button",Visual);
            Calls++;
            if (live) return await base.SendAsync(request,token);
            string reply=Calls==1?field+" copy "+source:button+" activate";
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(reply));
        }
    }

    static Image Art(string caption)
    {
        var text=new FormattedText(caption,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),22,Brushes.Black,1);
        var drawing=new DrawingGroup();
        using (var canvas=drawing.Open()) canvas.DrawText(text,new Point(0,0));
        return new Image {Source=new DrawingImage(drawing),Stretch=Stretch.None};
    }

    internal static async Task CheckPack(string observer,bool live)
    {
        string key=null;
        if (live) {
            Check(Console.IsInputRedirected,"Redirect the key to standard input.");
            key=Console.ReadLine()?.Trim();
            Check(!string.IsNullOrWhiteSpace(key),"Missing test key.");
        }
        var planner=new Planner(live);
        using (var model=new ArcaneServer(Api,planner,compatible:true,key:key)) {
            if (live) await model.Connect(CancellationToken.None,"gpt-6-luna");
            else model.Model="fixture";
            var source=new TextBlock {Text=Venue};
            var field=new TextBox();
            AutomationProperties.SetName(field,Field);
            var button=new Button {Width=200,Height=62,Margin=new Thickness(10),Content=Art("Show preview")};
            var events=new List<string>();
            button.Click+=(_,e)=>events.Add("preview");
            field.TextChanged+=(_,e)=>events.Add(field.Text);
            Window Fixture(string title,UIElement item) {
                var w=new Window {Title=title,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
                    Left=-22000,Top=-22000,Height=210,Width=460,Content=new StackPanel {
                        Margin=new Thickness(20),Children={item}}};
                w.PreviewKeyDown+=(_,e)=>events.Add("key");
                w.PreviewMouseDown+=(_,e)=>events.Add("pointer");
                return w;
            }
            var left=Fixture("Local venue",source);
            var right=Fixture("Local project",new StackPanel {Children={field,button}});
            var prefs=new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()),@"Software\ArcaneNoInstallTest");
            var chat=new ChatWindow(prefs){ObserverProgram=observer,server=model};
            var dialog=chat.AppLibrary();
            T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
            async Task Click(string name) {
                dialog.UpdateLayout();
                var control=Find<Button>(name);
                Check(control?.IsVisible==true && control.IsEnabled,"Missing "+name);
                control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var timer=Stopwatch.StartNew();
                while (Find<Button>("PairStart")?.IsEnabled==false) {
                    if (timer.Elapsed.TotalSeconds>35) throw new TimeoutException(name);
                    await Task.Delay(25);
                }
                dialog.UpdateLayout();
            }
            try {
                left.Show();right.Show();
                // Force the disposable off-screen paint fixture to render
                // even on a headless PC with no hardware presentation surface.
                ((HwndSource)PresentationSource.FromVisual(right)).CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
                right.UpdateLayout();
                dialog.ShowActivated=false;
                dialog.Opacity=0;
                dialog.Show();
                await Click("OpenNavigator");
                await Click("OpenPairNavigator");
                Find<CheckBox>("PairBrowser").IsChecked=false;
                var labels=Find<CheckBox>("VisualButtonLabels");
                Check(labels.IsChecked==false,"OCR must start off.");
                var a=new WindowView(new WindowInteropHelper(left).Handle,left.Title);
                var b=new WindowView(new WindowInteropHelper(right).Handle,right.Title);
                var first=Find<ComboBox>("WindowA");
                var second=Find<ComboBox>("WindowB");
                first.ItemsSource=new[]{a};
                second.ItemsSource=new[]{new WindowView(new WindowInteropHelper(left).Handle,left.Title),b};
                first.SelectedIndex=second.SelectedIndex=0;
                await Click("PairOpen");
                Check(!Find<Button>("PairStart").IsVisible,"Same window admitted twice.");
                second.SelectedIndex=1;
                labels.IsChecked=true;
                await Click("PairOpen");
                var display=Find<TextBox>("PairLabels");
                var note=Find<TextBlock>("PairStatus");
                Check(display.IsVisible && display.Text.Contains(Visual) && display.Text.Contains(Venue) &&
                    planner.Calls==0,"Expected a local visual preview. "+note.Text+" "+display.Text);
                var task=Find<TextBox>("PairTask");
                var proposal=Find<TextBlock>("PairProposal");
                task.Text=Goal;
                if (!live) {
                    await Click("PairStart");
                    Check(proposal.Text.Contains(Venue) && events.Count==0,"Missing initial draft.");
                    source.Text="Pine Hall";
                    await Click("PairOnce");
                    Check(events.Count==0 && note.Text.Contains("changed"),"A stale source was accepted.");
                    source.Text=Venue;
                    planner.Calls=0;
                    await Click("PairRefresh");
                }
                var timer=Stopwatch.StartNew();
                await Click("PairStart");
                Check(events.Count==0 && proposal.Text.EndsWith("Copy “"+Venue+"” from A into “"+Field+"” in B.") &&
                    planner.Calls==1,"Expected an exact reviewed transfer. "+note.Text);
                await Click("PairResume");
                Check(events.SequenceEqual(new[]{Venue}) && proposal.Text.EndsWith("B · 1. Activate button “"+Visual+"”") &&
                    planner.Calls==2,"Expected a separately reviewed visual button. "+note.Text);
                await Click("PairOnce");
                Check(events.SequenceEqual(new[]{Venue,"preview"}) && field.Text==Venue && planner.Calls==2,
                    "Unexpected input effects. "+note.Text);
                Console.WriteLine("PASS Apps paired draft and reviewed visual button, 2 calls and 2 inputs in "+timer.ElapsedMilliseconds+" ms");
                await Click("PairStop");
                Check(labels.IsChecked==false && display.Text=="" && task.Text=="" && !display.IsVisible,
                    "Stop retained previews.");
            } finally {
                dialog.Close();
                await chat.ObserverShutdown;
                chat.server=null;
                chat.Window.Close();
                left.Close();right.Close();
            }
        }
    }
}
