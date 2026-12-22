using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

internal static partial class ControlGoalLive
{
    const string EastEdit="Press Edit for the East Yard entry.";
    const string WestRegion="Change the region to West.";

    static async Task ContextChecks(string observer,ArcaneServer model,Planner handler)
    {
        var clicks=new List<string>();
        var panel=new StackPanel();
        foreach (var name in new[]{"North Pier","East Yard"}) {
            var button=new Button {Content="Edit"};
            button.Click+=(_,e)=>clicks.Add(name);
            panel.Children.Add(new GroupBox {Header=name,Content=button});
        }
        var combo=new ComboBox {Items={"East","West"},SelectedIndex=0};
        AutomationProperties.SetName(combo,"Region");
        panel.Children.Add(combo);
        var window=new Window {Title="Window fixture",ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
            Left=-22000,Top=-22000,Width=300,Height=240,Content=panel};
        try {
            window.Show();
            window.UpdateLayout();
            var handle=new WindowInteropHelper(window).Handle;
            var view=new WindowView(handle,window.Title);
            Require(WindowView.CurrentWindow(handle)==null && WindowView.CurrentWindow(IntPtr.Zero)==null,
                "The shortcut must ignore Arcane and missing windows.");
            await CheckPreselection(observer,view,combo);
            Require(combo.SelectedIndex==0 && clicks.Count==0,
                "Opening the dropdown must leave the choice pending.");
            combo.IsDropDownOpen=false;
            window.UpdateLayout();
            await ContextSteps(observer,model,handler,window:view);
            Require(clicks.SequenceEqual(new[]{"East Yard"}) && combo.SelectedIndex==1,
                "The WPF event log did not match the approvals.");
        } finally { window.Close(); }

        using (var site=new HttpListener()) {
            string root="http://127.0.0.1:"+FreePort()+"/";
            string page=root+Guid.NewGuid().ToString("N")+"/";
            site.Prefixes.Add(root);
            site.Start();
            var visits=new List<string>();
            async Task Serve()
            {
                while (site.IsListening) {
                    HttpListenerContext context;
                    try { context=await site.GetContextAsync(); }
                    catch (HttpListenerException) when (!site.IsListening) { break; }
                    catch (ObjectDisposedException) { break; }
                    using (var response=context.Response) {
                        string url=context.Request.Url.AbsoluteUri;
                        visits.Add(url);
                        if (url!=page) { response.StatusCode=204; continue; }
                        var data=Encoding.UTF8.GetBytes(@"<!doctype html><link rel=icon href='data:,'>
<table>
<tr><th scope=row>North Pier</th><td><button onclick=""fetch('north')"">Edit</button></td></tr>
<tr><th scope=row>East Yard</th><td><button onclick=""fetch('east')"">Edit</button></td></tr>
</table>
<select aria-label='Region' onchange=""fetch('changed-'+this.selectedIndex)"">
<option value='private-id'>East</option><option value='private-id-2'>West</option></select>");
                        response.ContentType="text/html; charset=utf-8";
                        response.ContentLength64=data.Length;
                        await response.OutputStream.WriteAsync(data,0,data.Length);
                    }
                }
            }
            var serve=Serve();
            try { await ContextSteps(observer,model,handler,url:page); }
            finally { site.Stop(); await serve; }
            Require(visits.SequenceEqual(new[]{page,page+"east",page+"changed-1"}),"Unexpected browser events.");
        }
    }

    static async Task CheckPreselection(string observer,WindowView target,ComboBox combo)
    {
        var prefs=new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs){ObserverProgram=observer};
        var dialog=chat.AppLibrary(navigateTo:target);
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        try {
            dialog.ShowActivated=false;
            dialog.Opacity=0;
            dialog.Show();
            dialog.UpdateLayout();
            var read=Find<Button>("InspectWindow");
            var context=Find<CheckBox>("ControlContext");
            Require(Find<ComboBox>("InspectWindows")?.SelectedItem==target && read.IsEnabled && read.IsVisible &&
                context.IsChecked==false && Find<TextBox>("NavigationTask")==null,"Shortcut should only select the target.");
            Find<TextBox>("WindowTask").Text="Draft for the previous window";
            var windows=Find<ComboBox>("InspectWindows");
            windows.SelectedIndex=-1;
            windows.SelectedIndex=0;
            Require(Find<TextBox>("WindowTask").Text=="","Window changes must clear pending text.");
            const string task="Select Region (West)";
            Find<TextBox>("WindowTask").Text=task;
            context.IsChecked=true;
            read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timer=Stopwatch.StartNew();
            while (Find<ListBox>("ControlRows")?.Items.Count==0 && timer.ElapsedMilliseconds<12000) await Task.Delay(20);
            Require(Find<ListBox>("ControlRows").Items.Cast<ChatWindow.ControlRow>().Any(n=>n.Node.Name=="Edit (East Yard)") &&
                Find<TextBox>("NavigationTask")?.Text==task && Find<TextBox>("WindowTask").Text=="" &&
                Find<Button>("ApproveNavigation")?.IsVisible==false,"Local v4 navigation failed without a server.");
            void Click(string name)
            {
                var button=Find<Button>(name);
                Require(button.IsEnabled && button.IsVisible,"Unavailable "+name);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Click("PlanLocally");
            Click("NextLocal");
            timer.Restart();
            while (Find<ListBox>("ControlRows").IsEnabled==false && timer.ElapsedMilliseconds<12000) await Task.Delay(20);
            Require(combo.IsDropDownOpen && combo.SelectedIndex==0 &&
                Find<TextBlock>("NavigationPlan").Text.Contains("Region (West)") &&
                Find<Button>("ApproveNavigation").IsVisible && !Find<Button>("NextLocal").IsVisible,
                "Expected a second, separate review of West.");
            Console.WriteLine("PASS shortcut task waits for Read window and separate local dropdown reviews");
        } finally {
            dialog.Close();
            await chat.ObserverShutdown;
            chat.Window.Close();
        }
    }

    static async Task ContextSteps(string observer,ArcaneServer model,Planner handler,WindowView window=null,string url=null)
    {
        string kind=window==null?"browser":"window";
        var args=window?.ObservationArguments() ?? new[]{"--browser"};
        var pipe=new ObservationPipe(observer,args.Concat(new[]{"--guide","--context"}).ToArray());
        int inputs=0;
        async Task<string> Exchange(string line,CancellationToken cancel)
        {
            string op=Json.Str(Json.Read(line),"op");
            if (op=="activate") inputs++;
            else Require(op=="hello" || op=="scene" || op=="read" || op=="suggest","Unexpected input.");
            var reply=await pipe.ExchangeAsync(line,cancel);
            Require(!reply.Contains("private-id"),"Option values must stay in the browser.");
            return reply;
        }
        var session=new ObservationSession(kind,Exchange,pipe.CloseAsync);
        void Verify()
        {
            window?.VerifyObservation();
            if (url!=null) Require(session.Origin==new Uri(url).GetLeftPart(UriPartial.Authority),"Origin changed.");
        }
        using (var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90))) {
            var token=deadline.Token;
            try {
                await session.StartGuideAsync(token,url);
                var scene=await session.SceneAsync(token);
                Verify();
                var choices=new NavigationChoices(scene,window==null);
                Require(choices.Local("Click Edit")==null && choices.Local("Click Edit (North Pier)")!=null &&
                    choices.Local("Click Edit (East Yard)")!=null,"Ambiguous or missing review targets.");
                async Task<NavigationPlan> Plan(ControlGoal goal,string expected,NavigationPlan resume=null,int expectedCalls=1)
                {
                    var clock=Stopwatch.StartNew();
                    int calls=handler.Calls,before=inputs;
                    var result=resume==null ? await goal.RunAsync(model,Verify,_=>{},token) :
                        await goal.RunReviewedAsync(resume,Verify,_=>{},token);
                    scene=result.Scene;
                    Require(inputs==before+(resume==null?0:1) && handler.Calls==calls+expectedCalls && result.Review?.Steps.Count==1 &&
                        result.Review.Steps[0].Operation=="activate" && result.Review.Steps[0].Target.Name==expected,
                        "Incorrect or missing "+kind+" proposal for "+expected+" "+result.Message);
                    Console.WriteLine("PASS {0} {1} held for review ({2} ms, {3} calls)",kind,expected,clock.ElapsedMilliseconds,expectedCalls);
                    return result.Review;
                }
                var edit=await Plan(new ControlGoal(EastEdit,session,scene),"Edit (East Yard)");
                var report=await edit.RunAsync(session,Verify,token);
                Require(report.Completed==1 && inputs==1,"Expected one reviewed click.");
                scene=report.Scene;
                const string command="Select Region (West)";
                int selectionCalls=handler.Live ? 1 : 0;
                var region=new ControlGoal(handler.Live ? WestRegion : command,session,scene);
                var open=window==null ? null : await Plan(region,"Region",expectedCalls:selectionCalls);
                if (window!=null) Require(open.Steps.Single().Target.Role=="dropdown" && !open.Final,"Missing dropdown.");
                var choice=await Plan(region,"Region (West)",open,selectionCalls);
                int count=handler.Calls;
                var local=new NavigationChoices(scene,window==null).LocalState(command);
                Require(local?.Steps.Single().Target==choice.Steps.Single().Target,"Exact selection must agree.");
                var final=await region.RunReviewedAsync(choice,Verify,_=>{},token);
                Require(inputs==(window==null?2:3) && final.Evidence=="Region (West)" &&
                    final.Confirmation=="observed" && count==handler.Calls,"Selection not confirmed. "+final.Message);
                Console.WriteLine("PASS {0} selection confirmed with no extra model call",kind);
            } finally { await session.CloseAsync(); }
        }
    }
}
