using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

// Opt-in integration test. Only the test's own WPF window and loopback
// pages can be addressed. No control names come from the user's desktop.
internal static class ControlNavigationLive
{
    static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static async Task CheckPack(string observer,bool luna)
    {
        if (!luna) { await Run(observer); return; }
        Require(Console.IsInputRedirected,"Redirect an OpenAI key to standard input for this opt-in live test.");
        string key=Console.ReadLine()?.Trim();
        Require(!string.IsNullOrWhiteSpace(key),"Missing test key.");
        using (var model=new ArcaneServer("https://api.openai.com/v1",compatible:true,key:key)) {
            await model.Connect(CancellationToken.None,"gpt-6-luna");
            await Run(observer,model);
        }
    }

    internal static async Task Run(string observer,ArcaneServer model=null)
    {
        var app=Application.Current;
        var shutdown=app.ShutdownMode;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try {
            await Native(observer,model);
            await Browser(observer,model);
            await Review(observer,model);
            await Practice(observer);
        } finally { app.ShutdownMode=shutdown; }
    }

    static async Task Practice(string observer)
    {
        var pipe=new ObservationPipe(observer,new[]{"--browser","--navigate"});
        var session=new ObservationSession("browser",pipe.ExchangeAsync,pipe.CloseAsync);
        void Verify() => Require(session.Origin=="about:blank","Expected the offline practice page.");
        using (var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20))) {
            var token=limit.Token;
            try {
                await session.StartNavigationAsync(token);
                var scene=await session.SceneAsync(token);
                Verify();
                var plan=new NavigationChoices(scene,true).Local("fill Workspace name with Studio; check Live captions; click Save settings");
                Require(plan!=null && plan.Steps.Count==3,"Missing practice controls.");
                var report=await plan.RunAsync(session,Verify,token);
                Require(report.Completed==3,"Practice plan failed. "+report.Message);
                scene=report.Scene;
                for (int i=0;i<30 && !scene.Any(n=>n.Name=="Saved");i++) {
                    await Task.Delay(20,token);
                    scene=await session.SceneAsync(token);
                    Verify();
                }
                Require(scene.Any(n=>n.Name=="Saved") && scene.Any(n=>n.Name=="Live captions" && n.Checked=="true"),
                    "Practice result missing.");
                Console.WriteLine("PASS bundled Cylon practice task through Saved");
            } finally { await session.CloseAsync(); }
        }
    }

    static async Task Native(string observer,ArcaneServer model)
    {
        var field=new TextBox {Height=32};
        AutomationProperties.SetName(field,"Profile name");
        var captions=new CheckBox {Content="Live captions"};
        var other=new CheckBox {Content="Show subtitles"};
        var settings=new Button {Content="Settings"};
        var preview=new Button {Content="Preview"};
        var status=new TextBlock {Text="Waiting"};
        var window=new Window {
            Title="Navigation fixture",ShowActivated=false,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=300,Height=200,
            Content=new StackPanel {Margin=new Thickness(12),Children={field,other,captions,settings,preview,status}}
        };
        var events=new List<string>();
        field.TextChanged+=(_,e)=>events.Add("edit");
        captions.Checked+=(_,e)=>events.Add("check");
        captions.Unchecked+=(_,e)=>events.Add("uncheck");
        other.Checked+=(_,e)=>events.Add("unrelated");
        settings.Click+=(_,e)=>events.Add("unrelated");
        window.PreviewKeyDown+=(_,e)=>events.Add("key");
        window.PreviewMouseDown+=(_,e)=>events.Add("mouse");
        preview.Click+=(_,e)=>{
            events.Add("preview");
            status.Text=field.Text=="North Room" && captions.IsChecked==true ? "Preview ready" : "Unexpected values";
        };
        try {
            window.Show();
            window.UpdateLayout();
            var target=new WindowView(new WindowInteropHelper(window).Handle,window.Title);
            await Exercise(observer,model,target,null);
            Require(events.SequenceEqual(new[]{"edit","check","preview"}) && status.Text=="Preview ready" &&
                field.Text=="North Room" && captions.IsChecked==true && other.IsChecked==false,
                "Unexpected native changes or missing preview.");
            Console.WriteLine("PASS WPF provider saw one edit, one toggle and one preview, in order");
        } finally { window.Close(); }
    }

    static async Task Review(string observer,ArcaneServer model)
    {
        var handler=new ControlNavigatorModel.Handler {
            Reply=ControlNavigatorModel.Reply(ControlNavigatorModel.Answer("2 off\n3 activate"))
        };
        var prefs=new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs) {ObserverProgram=observer,
            server=model ?? new ArcaneServer("http://127.0.0.1",handler){Model="test"}};
        chat.Prompt.Text="Private unsent draft";
        var dialog=chat.AppLibrary();
        var sound=new CheckBox {Content="Mute speakers"};
        var highlight=new CheckBox {Content="Highlight weekends",IsChecked=true};
        var refresh=new Button {Content="Refresh calendar"};
        var target=new Window {Title="Review fixture",ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
            Left=-22000,Top=-22000,Width=300,Height=180,
            Content=new StackPanel {Margin=new Thickness(12),Children={sound,highlight,refresh}}};
        var events=new List<string>();
        sound.Checked+=(_,e)=>events.Add("unexpected");
        highlight.Unchecked+=(_,e)=>events.Add("off");
        refresh.Click+=(_,e)=>events.Add("refresh");
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        async Task Click(string name)
        {
            dialog.UpdateLayout();
            var button=Find<Button>(name);
            Require(button!=null && button.IsEnabled && button.IsVisible,"Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timer=Stopwatch.StartNew();
            while (Find<ListBox>("ControlRows")?.IsEnabled==false && Find<Button>("ChooseObserver")?.IsVisible==false) {
                if (timer.ElapsedMilliseconds>25000) throw new TimeoutException(name);
                await Task.Delay(15);
            }
            dialog.UpdateLayout();
        }
        try {
            dialog.ShowActivated=false;
            dialog.Opacity=0;
            dialog.Show();
            target.Show();
            target.UpdateLayout();
            await Click("OpenNavigator");
            var windows=Find<ComboBox>("InspectWindows");
            windows.ItemsSource=new[]{new WindowView(new WindowInteropHelper(target).Handle,target.Title)};
            windows.SelectedIndex=0;
            await Click("InspectWindow");
            var task=Find<TextBox>("NavigationTask");
            var approve=Find<Button>("ApproveNavigation");
            Require(task?.IsVisible==true && !approve.IsVisible,"Navigation did not open.");
            task.Text="click Refresh calendar";
            await Click("PlanLocally");
            Require(approve.IsVisible,"Missing review.");
            await Click("DiscardNavigation");
            await Click("PlanLocally");
            await Click("ReadControls");
            Require(!approve.IsVisible && events.Count==0 && handler.Calls==0,"Review or read caused an effect.");
            task.Text="Remove the highlighting on weekends, then refresh the calendar.";
            var expander=Find<Expander>("ReviewNavigationLabels");
            Require(!expander.IsExpanded,"Model panel must start closed.");
            expander.IsExpanded=true;
            var text=((StackPanel)expander.Content).Children.OfType<TextBox>().Single().Text;
            Require(text.Replace("\r","")=="[1,\"checkbox\",\"Mute speakers\",\"off\"]\n"+
                "[2,\"checkbox\",\"Highlight weekends\",\"on\"]\n[3,\"button\",\"Refresh calendar\"]",
                "Unexpected label preview. Stopped before sending.");
            var timer=Stopwatch.StartNew();
            await Click("AskNavigationModel");
            double ms=timer.Elapsed.TotalMilliseconds;
            Require(events.Count==0 && approve.IsVisible && (model!=null || (handler.Calls==1 &&
                !handler.Body.Contains("Private unsent draft") && !handler.Body.Contains("Review fixture"))),
                "Expected only one proposal.");
            string summary=Find<TextBlock>("NavigationPlan").Text.Replace("\r","");
            Require(summary.EndsWith("1. Turn off “Highlight weekends”\n2. Activate button “Refresh calendar”"),
                "Unexpected review. No approval granted.");
            await Click("ApproveNavigation");
            Require(!approve.IsVisible && events.SequenceEqual(new[]{"off","refresh"}) && sound.IsChecked==false &&
                chat.Prompt.Text=="Private unsent draft","Incorrect review outcome.");
            await Click("StopInspector");
            Require(Find<TextBox>("NavigationTask")==null && Find<ListBox>("ControlRows").Items.Count==0,"Stop left a draft.");
            Console.WriteLine("PASS Apps review, discard, refresh, {0} proposal ({1:F1} ms), exact events and Stop",
                model==null?"fixture":"connected",ms);
        } finally {
            dialog.Close();
            await chat.ObserverShutdown;
            target.Close();
            if (model==null) chat.server.Dispose();
            chat.server=null;
            chat.Window.Close();
        }
    }

    static async Task Browser(string observer,ArcaneServer model)
    {
        var probe=new TcpListener(IPAddress.Loopback,0);
        probe.Start();
        int port;
        try { port=((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
        string root="http://127.0.0.1:"+port+"/";
        string path="/"+Guid.NewGuid().ToString("N")+"/";
        using (var site=new HttpListener()) {
            site.Prefixes.Add(root);
            site.Start();
            var events=new List<string>();
            async Task Serve()
            {
                while (site.IsListening) {
                    HttpListenerContext context;
                    try { context=await site.GetContextAsync(); }
                    catch (HttpListenerException) when (!site.IsListening) { break; }
                    catch (ObjectDisposedException) { break; }
                    using (var response=context.Response) {
                        var url=context.Request.RawUrl;
                        string body;
                        if (url==path+"start") {
                            events.Add("start");
                            body="<div style='height:110vh'>Start here</div><a href='form'>Open composer</a>";
                        } else if (url==path+"form") {
                            events.Add("form");
                            body=Form;
                        } else {
                            if (url==path+"ready") events.Add("preview");
                            if (url==path+"error") events.Add("error");
                            response.StatusCode=204;
                            continue;
                        }
                        var data=Encoding.UTF8.GetBytes("<!doctype html><link rel=icon href='data:,'>"+body);
                        response.ContentType="text/html; charset=utf-8";
                        response.ContentLength64=data.Length;
                        await response.OutputStream.WriteAsync(data,0,data.Length);
                    }
                }
            }
            var serving=Serve();
            try {
                await Exercise(observer,model,null,root.TrimEnd('/')+path+"start");
            } finally {
                site.Stop();
                await serving;
            }
            Require(events.SequenceEqual(new[]{"start","form","preview"}),"Unexpected browser requests.");
            Console.WriteLine("PASS loopback site saw both documents once and confirmed the exact browser input sequence");
        }
    }

    // Record DOM events in the page's own world, independently of Cylon.
    // Send only a success/failure marker back to the loopback fixture.
    const string Form=@"<input aria-label='Profile name'>
<input type='checkbox' aria-label='Show subtitles'>
<input type='checkbox' aria-label='Live captions'>
<button type='button'>Settings</button>
<button type='button'>Preview</button><p role='status'>Waiting</p>
<script>
const [field, other, captions, settings, preview, result]=document.querySelectorAll('input,button,p');
const seen=[];
field.oninput=()=>seen.push('edit');
captions.onchange=()=>seen.push('check');
other.onchange=()=>seen.push('unrelated');
settings.onclick=()=>seen.push('unrelated');
preview.onclick=async()=>{
  seen.push('preview');
  const ok=seen.join(',')==='edit,check,preview' && field.value==='North Room' && captions.checked && !other.checked;
  await fetch(ok?'ready':'error');
  result.textContent=ok?'Preview ready':'Unexpected values';
};
</script>";

    static async Task Exercise(string observer,ArcaneServer model,WindowView window,string url)
    {
        string kind=window==null ? "browser" : "window";
        var args=window==null ? new[]{"--browser"} : window.ObservationArguments();
        var pipe=new ObservationPipe(observer,args.Concat(new[]{"--navigate"}).ToArray());
        var session=new ObservationSession(kind,pipe.ExchangeAsync,pipe.CloseAsync);
        string origin=window==null ? new Uri(url).GetLeftPart(UriPartial.Authority) : "";
        void Verify()
        {
            window?.VerifyObservation();
            Require(session.Origin==origin,"Unexpected navigation target.");
        }
        using (var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60))) {
            var token=deadline.Token;
            var watch=Stopwatch.StartNew();
            try {
                await session.StartNavigationAsync(token,url);
                double start=watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var scene=await session.SceneAsync(token);
                Console.WriteLine("{0} start {1:F1} ms, first scene {2:F1} ms",kind,start,watch.Elapsed.TotalMilliseconds);
                async Task WaitFor(string label)
                {
                    var pending=Stopwatch.StartNew();
                    while (!scene.Any(n=>n.Name==label)) {
                        if (pending.ElapsedMilliseconds>3000) throw new TimeoutException("No "+label+" in "+kind);
                        await Task.Delay(30,token);
                        Verify();
                        scene=await session.SceneAsync(token);
                    }
                }
                if (window==null) {
                    Require(scene.All(n=>n.Name=="Start here" || n.Name==""),"Expected an offscreen link.");
                    async Task<NavigationPlan> Propose(string local,string goal)
                    {
                        var items=new NavigationChoices(scene,true);
                        if (model==null) return items.Local(local);
                        var elapsed=Stopwatch.StartNew();
                        var proposal=items.Parse(goal,await model.PlanControlsAsync(goal,items.Labels,token));
                        Console.WriteLine("browser {0} model planning {1:F1} ms",local,elapsed.Elapsed.TotalMilliseconds);
                        return proposal;
                    }
                    var down=await Propose("scroll down","Scroll down to the next screen.");
                    Require(down?.Steps.Count==1 && down.Steps[0].ScrollScene==scene &&
                        down.Steps[0].Operation=="down","Unexpected scroll proposal.");
                    watch.Restart();
                    var scroll=await down.RunAsync(session,Verify,token);
                    Require(scroll.Completed==1,"Scroll was not sent.");
                    scene=scroll.Scene;
                    await WaitFor("Open composer");
                    Console.WriteLine("browser scroll to reveal link {0:F1} ms",watch.Elapsed.TotalMilliseconds);
                    Require(scene.All(n=>n.Name=="Start here" || n.Name=="Open composer" || n.Name==""),
                        "Unexpected labels before opening composer.");
                    string previous=session.Document;
                    var link=await Propose("click Open composer","Go to the composer.");
                    watch.Restart();
                    Require(link!=null && link.Steps.Count==1 && link.Steps[0].Operation=="activate" &&
                        link.Steps[0].Target.Role=="link" && link.Steps[0].Target.Name=="Open composer",
                        "Expected the fixture's single navigation link.");
                    var moved=await link.RunAsync(session,Verify,token);
                    Require(moved.Completed==1,"Link was not dispatched.");
                    scene=moved.Scene;
                    await WaitFor("Profile name");
                    Require(session.Document!=previous,"The browser document did not change.");
                    Console.WriteLine("browser link to next document {0:F1} ms",watch.Elapsed.TotalMilliseconds);
                }
                var samples=new double[20];
                for (int i=0;i<samples.Length;i++) {
                    Verify();
                    watch.Restart();
                    scene=await session.SceneAsync(token);
                    samples[i]=watch.Elapsed.TotalMilliseconds;
                }
                Verify();
                Array.Sort(samples);
                Console.WriteLine("{0} warm scenes n={1}, p50 {2:F2} ms, p95 {3:F2} ms",kind,samples.Length,
                    (samples[9]+samples[10])/2,samples[18]);
                var labels=new[]{"Profile name","Live captions","Show subtitles","Settings","Preview","Waiting",""};
                Require(scene.All(n=>labels.Contains(n.Name)),"Unexpected fixture labels. Stopped before model use.");
                watch.Restart();
                var suggestion=await session.SuggestAsync("change configuration",token);
                Require(suggestion==null || (suggestion.Role=="button" && suggestion.Name=="Settings"),
                    "Unexpected local button suggestion.");
                Console.WriteLine("{0} local selector {1:F1} ms, {2}",kind,watch.Elapsed.TotalMilliseconds,
                    suggestion==null ? "abstained" : "matched Settings");
                watch.Restart();
                var choices=new NavigationChoices(scene,session.Browser);
                const string task="Call the profile North Room, turn on live captions, then show the preview.";
                var plan=model==null ? choices.Local("fill Profile name with North Room; turn on Live captions; click Preview") :
                    choices.Parse(task,await model.PlanControlsAsync(task,choices.Labels,token));
                double planning=watch.Elapsed.TotalMilliseconds;
                Require(plan!=null && plan.Steps.Count==3 &&
                    plan.Steps[0].Target.Role=="textbox" && plan.Steps[0].Target.Name=="Profile name" &&
                    plan.Steps[0].Operation=="fill" && plan.Steps[0].Text=="North Room" &&
                    plan.Steps[1].Target.Role=="checkbox" && plan.Steps[1].Target.Name=="Live captions" &&
                    plan.Steps[1].Operation=="on" && plan.Steps[2].Target.Role=="button" &&
                    plan.Steps[2].Target.Name=="Preview" && plan.Steps[2].Operation=="activate",
                    "Refused an unexpected plan for "+kind+". No form actions authorized.");
                watch.Restart();
                var report=await plan.RunAsync(session,Verify,token);
                double dispatch=watch.Elapsed.TotalMilliseconds;
                Require(report.Completed==3,"Incomplete "+kind+" plan. "+report.Message);
                scene=report.Scene;
                await WaitFor("Preview ready");
                Console.WriteLine("{0} {1} planning {2:F1} ms, three steps {3:F1} ms, through readback {4:F1} ms",
                    kind,model==null ? "local" : "model",planning,dispatch,watch.Elapsed.TotalMilliseconds);
            } finally { await session.CloseAsync(); }
        }
    }
}
