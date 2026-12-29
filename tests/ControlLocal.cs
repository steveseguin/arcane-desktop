using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal static class LocalControlTests
    {
        internal const string TaskText="Please enable live captions.";

        internal static ObservedControl[] Scene() => new object[]{
            new {id=19,role="button",name="Preview"},
            new {id=42,role="checkbox",name="Live captions",@checked=false},
            new {id=77,role="textbox",name="Profile"},
            new {id=87,role="textbox",name="Password"},
            new {id=92,role="button",name="Remove profile",disabled=true},
            new {id=33,role="button",name="Save"},
            new {id=39,role="button",name="Save"}
        }.Select(n=>new ObservedControl(Json.Map(Json.Read(Json.Write(n))),true)).ToArray();

        internal static void Check(bool ok,string reason)
        {
            if (!ok) throw new Exception("Local control suggestion failed. "+reason);
        }

        internal static async Task Run()
        {
            var selected=new BrowserModel("fixture","qwen35",new Features{Thinking=true});
            var choices=new NavigationChoices(Scene());
            var request=LocalControl.Request(selected,TaskText,choices);
            var data=Json.Map(Json.Read(request.Turns.Last().Text));
            Check(request.Model==selected && request.Limit==48 && request.Turns.Count==2 &&
                request.Turns[0].Role=="system" && request.Turns[1].Role=="user" &&
                request.Options.Thinking=="Off" && request.Options.Tools==null && !request.Options.Sampling &&
                data.Count==2 && Json.Str(data,"task")==TaskText &&
                Json.Write(data["controls"])=="[[1,\"button\",\"Preview\"],[2,\"checkbox\",\"Live captions\",\"off\"],[3,\"textbox\",\"Profile\"]]",
                "Only the task and reviewed, filtered rows may enter the model request.");
            foreach (string bad in new[]{"none","","2 on\n1 activate","1 activate\nMore text","1 finish",
                "42 on","3 fill Mistake","1 on","0 up","2 on; 1 activate","1 activate","2 off","N on"}) {
                request.Answer=bad;
                request.Reason="stop";
                Check(LocalControl.Review(request,TaskText,choices)==null,"Accepted "+bad);
            }
            request.Answer="2 on";
            request.Reason="length";
            Check(LocalControl.Review(request,TaskText,choices)==null,"Accepted an incomplete reply.");
            request.Reason="stop";
            Check(LocalControl.Review(request,TaskText,choices)?.Steps.Single().Target.Id==42,
                "A reviewed row number must map to the original observation.");
            foreach (var task in new[]{"Disable Live captions.","check Missing","click Preview",
                "check Live captions then click Preview","Please turn off Live captions!"})
                Check(LocalControl.Review(request,task,choices)==null,"Contradicted "+task);
            request.Answer="2";
            Check(LocalControl.Review(request,TaskText,choices)?.Steps.Single().Operation=="on" &&
                LocalControl.Review(request,"Please disable Live captions!",choices)?.Steps.Single().Operation=="off" &&
                LocalControl.Review(request,"Change the profile",choices)==null &&
                LocalControl.Checkbox("Please enable Live captions and then click Preview",choices)==null,
                "Only an exact, single checkbox command can supply a missing verb.");
            request.Answer="1";
            Check(LocalControl.Review(request,TaskText,choices)==null,"Wrong bare row number");
            await Live(null,null);
        }

        // The optional hardware run replaces only the worker. The observation
        // is always synthetic and the test never approves an input.
        internal static async Task Live(string engine,string model)
        {
            string root=Directory.CreateDirectory(Path.GetFullPath("build/control-local-"+Guid.NewGuid())).FullName;
            var prefs=new Preferences(Path.Combine(root,"settings.txt"),@"Software\ArcaneNoInstallTest") {
                Engine=engine==null ? typeof(LocalControlTests).Assembly.Location : Path.GetFullPath(engine),
                Context=32768
            };
            var chat=new ChatWindow(prefs);
            try {
                if (engine!=null) {
                    using (var load=new CancellationTokenSource(TimeSpan.FromMinutes(3)))
                        await chat.OpenModel(Path.GetFullPath(model),load.Token);
                    Check(chat.Engine?.Caps.Context==32768,"The worker did not confirm a 32K context.");
                } else {
                    var mock=Path.Combine(root,"test.planning-fixture.gguf");
                    File.WriteAllText(mock,"fixture");
                    await chat.LoadControlFixture(mock);
                }
                await chat.CheckLocalNavigation();
            } finally {
                chat.Unload();
                chat.Window.Close();
                Directory.Delete(root,true);
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        internal async Task LoadControlFixture(string path)
        {
            model=path;
            Engine=new Worker(settings.Engine,model,0,512);
            await Task.Run(Engine.Load);
            RememberBrowserModel();
        }

        internal async Task CheckLocalNavigation()
        {
            void Require(bool ok,string message) => LocalControlTests.Check(ok,message);
            Require(NavigationModel!=null,"No local model was loaded.");
            var worker=Engine;
            var selected=NavigationModel;
            var history=History;
            History.Add(new Turn("user","Private question"));
            History.Add(new Turn("assistant","Private answer"));
            Prompt.Text="Private draft";
            Options.SystemPrompt="Private instructions";
            Options.Temperature=0.7;
            var ui=new AppPages(this);
            bool reading=false;
            int calls=0;
            var session=new ObservationSession("window",(_,token)=>{
                calls++;
                throw new Exception("Unexpected observer request.");
            },()=>Task.CompletedTask);
            var navigator=new ControlNavigator(this,ui,session,value=>reading=value,()=>{},
                _=>calls++,_=>{ calls++; return Task.CompletedTask; },"Test",new TextBlock(),false);
            try {
                navigator.Update(LocalControlTests.Scene());
                T Find<T>(string name) where T:FrameworkElement =>
                    (T)LogicalTreeHelper.FindLogicalNode(navigator.Body,name);
                void Click(string id) => Find<Button>(id).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                var input=Find<TextBox>("NavigationTask");
                var review=Find<TextBlock>("NavigationPlan");
                var options=Find<Expander>("ReviewNavigationLabels");
                int previous=Caps.PromptTokens;
                Require(!options.IsExpanded && Find<Expander>("ReviewGoal")==null,"Unexpected automatic goal.");
                input.Text="check Live captions";
                Click("PlanLocally");
                Require(review.Text.StartsWith("Local command") && Caps.PromptTokens==previous,"Exact command invoked inference.");
                Click("DiscardNavigation");
                input.Text=LocalControlTests.TaskText;
                Click("AskNavigationModel");
                Require(!reading && review.Text=="" && Caps.PromptTokens==previous,"Skipped the label preview.");
                options.IsExpanded=true;
                try {
                    cancel=new CancellationTokenSource();
                    Click("AskNavigationModel");
                    Require(!reading && review.Text=="" && !cancel.IsCancellationRequested && Caps.PromptTokens==previous,
                        "A busy operation was interrupted.");
                } finally { cancel.Dispose(); cancel=null; }
                try {
                    await PlanLocalControl(selected,input.Text,new NavigationChoices(LocalControlTests.Scene()),
                        new CancellationToken(true));
                    throw new Exception("Accepted a cancelled local request.");
                } catch (OperationCanceledException) {}
                var elapsed=Stopwatch.StartNew();
                Click("AskNavigationModel");
                while (reading && elapsed.Elapsed.TotalSeconds<70) await Task.Delay(10);
                Require(!reading && !Busy && review.Text.EndsWith("1. Turn on “Live captions”") &&
                    review.Text.Contains(selected.Name) && calls==0,
                    "Expected one review and no action. "+Find<TextBlock>("NavigationResult").Text);
                Click("DiscardNavigation");
                Require(review.Text=="" && calls==0 && worker==Engine && worker.Alive && selected==NavigationModel &&
                    history==History && History.Count==2 && History.Last().Text=="Private answer" &&
                    Prompt.Text=="Private draft" && Options.SystemPrompt=="Private instructions" && Options.Temperature==0.7,
                    "Changed the selected model, settings, history or draft.");
                Console.WriteLine("PASS local planner, reviewed labels, isolated worker, one suggestion, discard, no input ({0} ms)",
                    elapsed.ElapsedMilliseconds);
                if (model.EndsWith(".planning-fixture.gguf",StringComparison.Ordinal)) {
                    Click("AskNavigationModel");
                    while (reading && elapsed.Elapsed.TotalSeconds<20) await Task.Delay(10);
                    Require(review.Text.Contains("Live captions"),"Missing review before a model change.");
                    browserModel=null;
                    Click("ApproveNavigation");
                    Require(!reading && calls==0 && review.Text=="" && Find<TextBlock>("NavigationResult").Text.Contains("changed"),
                        "A stale proposal survived a model change.");
                }
            } finally {
                navigator.Close();
                ui.Dialog.Close();
                await session.CloseAsync();
            }
        }
    }
}
