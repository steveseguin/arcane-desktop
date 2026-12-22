using ArcaneDesktop;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

// Opt-in actual Apps dialog and real Cylon process. The WPF target has
// its own UI thread so a modal cannot disable the reviewing application.
internal static class ControlLayers
{
    const string Api="https://api.openai.com/v1";
    const string TaskText="Open \"Tools\", then choose \"Preferences\", then click \"Done\".";

    static void Check(bool ok,string reason) {
        if (!ok) throw new InvalidOperationException(reason);
    }

    sealed class Planner : DelegatingHandler
    {
        internal int Calls;
        readonly bool live;
        internal Planner(bool live):base(new HttpClientHandler {UseProxy=false,UseCookies=false,AllowAutoRedirect=false}) {
            this.live=live;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            if (live && request.Method==HttpMethod.Get && request.RequestUri.AbsoluteUri==Api+"/models")
                return await base.SendAsync(request,token);
            Check(request.Method==HttpMethod.Post && request.RequestUri.AbsoluteUri==Api+"/chat/completions" &&
                Calls==0,"Unexpected planner request.");
            var body=Json.Map(Json.Read(await request.Content.ReadAsStringAsync()));
            var messages=(object[])body["messages"];
            Check(messages.Length==2 && body.Count==4 && Json.Str(body,"model")== (live?"gpt-6-luna":"offline") &&
                Json.Str(messages[0],"content").StartsWith("Choose the next move"),"Unexpected request.");
            var input=Json.Map(Json.Read(Json.Str(messages[1],"content")));
            var rows=((object[])input["controls"]).Cast<object[]>().ToArray();
            Check(input.Count==3 && Json.Str(input,"task")==TaskText && ((object[])input["history"]).Length==0 &&
                rows.Length==2 && rows.All(r=>r.Length==3 && r[0] is int &&
                    ((Equals(r[1],"button") && Equals(r[2],"Reset")) ||
                    (Equals(r[1],"menuitem") && Equals(r[2],"Tools")))),"Unexpected fixture data.");
            int id=(int)rows.Single(r=>Equals(r[2],"Tools"))[0];
            Calls++;
            if (live) return await base.SendAsync(request,token);
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(id+" activate"));
        }
    }

    sealed class Fixture : IDisposable
    {
        readonly Thread thread;
        readonly TaskCompletionSource<WindowView> ready=new TaskCompletionSource<WindowView>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ConcurrentQueue<string> Events=new ConcurrentQueue<string>();
        internal Task<WindowView> Target => ready.Task;
        Dispatcher dispatcher;
        internal Fixture() {
            thread=new Thread(Run) {IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        Window Frame(string name) {
            var w=new Window {Title=name,ShowActivated=false,ShowInTaskbar=false,
                WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=360,Height=180};
            w.PreviewKeyDown+=(_,e)=>Events.Enqueue("key");
            w.PreviewMouseDown+=(_,e)=>Events.Enqueue("mouse");
            return w;
        }
        void Run() {
            try {
                dispatcher=Dispatcher.CurrentDispatcher;
                var owner=Frame("Local owner");
                var options=new MenuItem {Header="Preferences"};
                var tools=new MenuItem {Header="Tools",Items={options,new MenuItem {Header="Diagnostics"}}};
                var reset=new Button {Content="Reset"};
                reset.Click+=(_,e)=>Events.Enqueue("wrong");
                tools.SubmenuOpened+=(_,e)=>Events.Enqueue("menu");
                options.Click+=(_,e)=>{
                    Events.Enqueue("dialog");
                    var dialog=Frame("Local settings");
                    dialog.Owner=owner;
                    var done=new Button {Content="Done"};
                    done.Click+=(sender,args)=>{ Events.Enqueue("done"); dialog.Close(); };
                    dialog.Content=new StackPanel {Children={done,new Button {Content="More"}}};
                    dialog.ShowDialog();
                    Events.Enqueue("returned");
                };
                owner.Content=new StackPanel {Children={new Menu {Items={tools}},reset}};
                owner.Show();
                owner.UpdateLayout();
                ready.SetResult(new WindowView(new WindowInteropHelper(owner).Handle,owner.Title));
                Dispatcher.Run();
            } catch (Exception e) { ready.TrySetException(e);Events.Enqueue("failed"); }
        }
        public void Dispose() {
            dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
            Check(thread.Join(5000),"Fixture thread did not exit.");
        }
    }

    internal static async Task CheckPack(string observer,bool live) {
        string key=null;
        if (live) {
            Check(Console.IsInputRedirected,"Provide the API key on redirected standard input.");
            key=Console.ReadLine()?.Trim();
            Check(!string.IsNullOrEmpty(key),"Missing API key.");
        }
        var planner=new Planner(live);
        using (var model=new ArcaneServer(Api,planner,compatible:true,key:key)) {
            if (live) await model.Connect(CancellationToken.None,"gpt-6-luna");
            else model.Model="offline";
            if (!live) await Exercise(observer,model,planner,true);
            await Exercise(observer,model,planner,false);
        }
    }

    static async Task Exercise(string observer,ArcaneServer model,Planner planner,bool local) {
        using (var target=new Fixture()) {
            var view=await target.Target;
            var prefs=new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()),@"Software\ArcaneNoInstallTest");
            var chat=new ChatWindow(prefs){ObserverProgram=observer,server=model};
            var dialog=chat.AppLibrary();
            T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
            async Task Click(string name) {
                dialog.UpdateLayout();
                var control=Find<Button>(name);
                Check(control?.IsVisible==true && control.IsEnabled,"Missing "+name);
                control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var wait=Stopwatch.StartNew();
                while (Find<Button>("ReadControls")?.IsEnabled==false) {
                    if (Find<Button>("StopInspector")?.IsVisible==false)
                        throw new InvalidOperationException(name+" interrupted. "+Find<TextBlock>("ObservationStatus")?.Text+" "+string.Join(",",target.Events));
                    if (wait.Elapsed.TotalSeconds>35) throw new TimeoutException(name);
                    await Task.Delay(20);
                }
                dialog.UpdateLayout();
            }
            try {
                dialog.Opacity=0;
                dialog.ShowActivated=false;
                dialog.Show();
                await Click("OpenNavigator");
                var layers=Find<CheckBox>("WindowLayers");
                Check(layers.IsChecked==false,"Layers should start off.");
                layers.IsChecked=true;
                if (!local) Find<CheckBox>("AllowGoalNavigation").IsChecked=true;
                var windows=Find<ComboBox>("InspectWindows");
                windows.ItemsSource=new[]{view};
                windows.SelectedIndex=0;
                await Click("InspectWindow");
                var input=Find<TextBox>("NavigationTask");
                Check(input!=null,"No initial scene. "+Find<TextBlock>("ObservationStatus")?.Text);
                Check((Find<Expander>("ReviewGoal")==null)==local,"Menu support changed continuous navigation consent.");
                input.Text=TaskText;
                var watch=Stopwatch.StartNew();
                if (!local) Find<Expander>("ReviewGoal").IsExpanded=true;
                await Click(local?"PlanLocally":"StartGoal");
                var expected=new[]{"menu","dialog","done","returned"};
                for (int i=0;i<3;i++) {
                    string label=new[]{"Tools","Preferences","Done"}[i];
                    string marker=new[]{"Local owner","Open menu","Modal dialog"}[i];
                    var proposal=Find<TextBlock>("NavigationPlan");
                    string action="1. Activate "+(i==2?"button":"menuitem")+" “"+label+"”";
                    Check(proposal?.IsVisible==true && proposal.Text.Contains(marker) &&
                        proposal.Text.Split('\n').Single(s=>s.StartsWith("1. "))==action &&
                        target.Events.SequenceEqual(expected.Take(i)) && planner.Calls==(local?0:1),
                        "Unexpected review for "+label+". "+proposal?.Text+" "+Find<TextBlock>("NavigationResult")?.Text+
                        " "+Find<TextBlock>("ObservationStatus")?.Text+" "+string.Join(",",target.Events)+" "+
                        string.Join("|",Find<ListBox>("ControlRows").Items.Cast<object>()));
                    await Click(i==2?"ApproveNavigation":local?"NextLocal":"ResumeGoal");
                }
                Check(target.Events.SequenceEqual(expected) && input.Text=="" &&
                    Find<TextBlock>("NavigationResult")?.Text.Contains("1 of 1 steps")==true &&
                    Find<ListBox>("ControlRows").Items.Cast<object>().Any(row=>row.ToString().EndsWith("Tools")),
                    "Did not return to the original window. "+string.Join(",",target.Events));
                Console.WriteLine("PASS menu to owned dialog to original window, 3 reviews, "+planner.Calls+
                    (planner.Calls==1?" model call, ":" model calls, ")+watch.ElapsedMilliseconds+" ms");
                await Click("StopInspector");
                Check(layers.IsChecked==false,"Layers stayed enabled.");
            } finally {
                dialog.Close();
                await chat.ObserverShutdown;
                chat.server=null;
                chat.Window.Close();
            }
        }
    }
}
