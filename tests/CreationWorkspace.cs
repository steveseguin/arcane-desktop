using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task WorkspaceTests()
    {
        await ProjectBrowserData();
        var root=Directory.CreateDirectory(Path.GetFullPath("build/workspaces-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(root,"settings.txt"),@"Software\ArcaneNoInstallTest"){
            CreationsRoot=Path.Combine(root,"files")
        };
        var store=new ProjectStore(prefs);
        var chat=new ChatWindow(prefs);
        T Field<T>(Window dialog,string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        void Click(Window dialog,string name) => Field<Button>(dialog,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void CheckFooter(Window window,string id,string shot)
        {
            Snapshot(window,shot,570,412);
            var content=(Grid)window.Content;
            var scroll=content.Children.OfType<ScrollViewer>().Single();
            var button=Field<Button>(window,id);
            var bottom=button.TranslatePoint(new Point(0,button.ActualHeight),content).Y;
            Check(scroll.ScrollableHeight>0 && button.ActualHeight>0 && !scroll.IsAncestorOf(button) &&
                bottom<=content.ActualHeight && bottom-button.ActualHeight>=scroll.ActualHeight,
                id+" remains visible below a scrolling project review");
        }
        try {
            Snapshot(chat.Window,"projects-welcome",900,650);
            Check(!store.Ids().Any(),"ordinary chat creates no saved project");
            chat.Prompt.Text="ordinary local draft";
            var prior=chat.History;
            var id=chat.CreateWorkspace("Orchard");
            var file=Path.Combine(root,"counts.csv");
            File.WriteAllText(file,"day,crates\nMonday,873\nTuesday,947");
            var docs=await Task.Run(()=>ProjectDocuments.Read(new[]{file}));
            var dialog=chat.SourceDialog(docs);
            Field<TextBox>(dialog,"WorkspaceInstructions").Text="Show crate totals in a table.";
            CheckFooter(dialog,"SaveSources","projects-import-short");
            Snapshot(dialog,"projects-import",570,590);
            Click(dialog,"SaveSources");
            Check(chat.ActiveProject?.Sources.Single().Selected==true && chat.ActiveProject.Sources.Single().Name=="counts.csv" &&
                store.Load(id).Instructions.Contains("crate totals"),"import reviewed source and instructions into active project");
            chat.ImportProjectResult(id,"test-job","Private job","do not transmit this text");
            var source=chat.ActiveProject.Sources.Last();
            Check(!source.Selected && source.Text.Contains("Private job"),"paired answers require explicit selection");
            chat.Prompt.Text="Compare Monday and Tuesday";
            var fixture=new Fixture {Answer="The difference is 74 crates."};
            var first=new ArcaneServer("http://127.0.0.1:8098",fixture);
            await first.Connect(CancellationToken.None);
            chat.SwitchServer(first);
            Check(chat.Prompt.Text.Contains("Monday") && fixture.Requests==0 && chat.ActiveProject.Id==id,
                "changing a project model keeps the draft without sending anything");
            bool preview=false;
            chat.ReviewProject=review=>{
                var window=chat.ProjectReviewWindow(review,()=>{throw new Exception("Unexpected send");});
                CheckFooter(window,"SendProject","projects-send-short");
                window.Close();
                preview=review.Material.Contains("Monday,873") && review.Material.Contains("counts.csv") &&
                    review.Instructions.Contains("crate totals") && !review.Material.Contains("do not transmit") &&
                    review.Destination.Contains("8098");
                return false;
            };
            await chat.Send();
            Check(preview && fixture.Requests==0 && chat.Prompt.Text.Contains("Monday") && chat.History.Count==0,
                "cancel project review leaves the message, history and server untouched");
            chat.ReviewProject=review=>true;
            await chat.Send();
            Check(fixture.Requests==1 && fixture.Request.Contains("Tuesday,947") && fixture.Request.Contains("crate totals") &&
                !fixture.Request.Contains("do not transmit") && !fixture.Request.Contains("ordinary local draft") &&
                !fixture.Request.Contains(root) && chat.History[0].Text=="Compare Monday and Tuesday" && chat.History.Last().Sources!=null,
                "only selected text reaches the server and excerpts stay out of the transcript");
            Snapshot(chat.Window,"projects-conversation",960,680);
            chat.Prompt.Text="Give me the totals";
            var secondFixture=new Fixture {Answer="1820 crates"};
            var second=new ArcaneServer("http://127.0.0.1:8099",secondFixture);
            await second.Connect(CancellationToken.None);
            chat.SwitchServer(second);
            chat.ReviewProject=review=>{
                if (!review.Previous.Contains("difference is 74") || !review.AllowOmit || !review.Destination.Contains("8099")) throw new Exception();
                review.IncludePrevious=false;
                return true;
            };
            await chat.Send();
            Check(secondFixture.Requests==1 && !secondFixture.Request.Contains("difference is 74") &&
                secondFixture.Request.Contains("Give me the totals") && chat.History.Count==4,
                "switch directly between two servers and omit earlier project messages without deleting them");
            var changes=new ProjectDocuments.Result();
            changes.Files.Add(new ProjectDocuments.Document("counts.csv","Tuesday,230"));
            changes.Files.Add(new ProjectDocuments.Document("extra.csv","Wednesday,81"));
            dialog=chat.SourceDialog(changes);
            Click(dialog,"ClearSources");
            var list=Field<StackPanel>(dialog,"SourceList");
            var pick=list.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<CheckBox>())
                .Single(box=>((TextBlock)box.Content).Text.StartsWith("extra.csv"));
            pick.IsChecked=true;
            Click(dialog,"SaveSources");
            Check(chat.ActiveProject.Sources.Single(s=>s.Selected).Name=="extra.csv" &&
                chat.ActiveProject.Sources.Single(s=>s.Name=="counts.csv").Text.Contains("Tuesday,947"),
                "declining a replacement keeps its old contents but excludes them from subsequent model requests");
            dialog=chat.SourceDialog(ProjectDocuments.Read(new[]{file}));
            Click(dialog,"SaveSources");
            Check(chat.ActiveProject.Sources.Count(s=>s.Name=="counts.csv")==1 && chat.ActiveProject.Sources.Count(s=>s.Selected)==2,
                "reimporting a selected source uses one current copy");
            chat.SwitchServer(null);
            chat.Prompt.Text="Resume me after a restart.";
            chat.SelectChat(prior);
            Check(chat.ActiveProject==null && chat.Prompt.Text=="ordinary local draft" && !File.Exists(prefs.HistoryPath),
                "switching out of a named project restores the unrelated local draft with Save chats off");
            chat.Window.Close();
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(store.FileFor(id))).Contains("Monday") &&
                !store.Load(id).Messages.Any(m=>m.Text.Contains("Monday,873")),"project file is protected and stores excerpts separately");
            chat=new ChatWindow(prefs);
            chat.OpenWorkspace(id);
            Check(chat.Prompt.Text=="Resume me after a restart." && chat.History.Count==4 &&
                chat.History.Last().Text=="1820 crates" && chat.ActiveProject.Sources.Count==3 &&
                chat.History.All(t=>t.Reasoning==""),"reopen a project with server answers, text draft and sources but no hidden reasoning");
            dialog=chat.WorkspaceList();
            Snapshot(dialog,"projects-list",570,480);
            dialog.Close();
            chat.Prompt.Text=Starter.Calendar;
            await chat.Send();
            var calendar=chat.History.Last().Creation;
            Check(chat.Prompt.Text=="" && calendar!=null && store.Load(id).Messages.Last().File==calendar &&
                File.Exists(new Creations(prefs.CreationsRoot).Resolve(calendar)) && store.UsesFolder(Path.GetDirectoryName(calendar)),
                "a local starter uses the project and persists its file reference");
            chat.SelectChat(new List<Turn>());
            chat.Prompt.Text="keep a new draft";
            var another=chat.CreateWorkspace("A new copy",true);
            Check(another!=id && store.Load(another).Draft=="keep a new draft" && chat.History.Count==0,
                "keep the current draft in a separate named project");
            var before=store.Load(id);
            var updated=store.Load(id);
            updated.Name="Orchard revision";
            store.Save(updated);
            bool blocked=false;
            try {store.Save(before);} catch (IOException) {blocked=true;}
            Check(blocked && store.Load(id).Name==updated.Name,"a stale project cannot replace a newer snapshot");
            store.Delete(updated);
            blocked=false;
            try {store.Save(before);} catch (IOException) {blocked=true;}
            Check(blocked && !store.Ids().Contains(id) && File.Exists(new Creations(prefs.CreationsRoot).Resolve(calendar)),
                "deleting a project keeps creations and stale writers cannot resurrect it");
            var otherWindow=store.Load(another);
            otherWindow.Name="Other window";
            store.Save(otherWindow);
            chat.Prompt.Text="Draft needs recovery";
            Check(!chat.AssistDraft("Explain","new selection") && chat.Prompt.Text=="Draft needs recovery" &&
                chat.ActiveProject.Id==another,"a stale window cannot overwrite the draft with a desktop shortcut");
            chat.SaveProjectCopy("Recovered");
            Check(chat.ActiveProject.Id!=another && store.Load(chat.ActiveProject.Id).Draft=="Draft needs recovery" &&
                store.Load(another).Name=="Other window","save a recovery copy after another instance updates the project");
            var pending=chat.CreateWorkspace("Pending summary");
            var remote=new ArcaneServer("http://127.0.0.1:8098",new Fixture {
                Answer="The team shipped 513 units. That is 113 units over the weekly target."
            });
            await remote.Connect(CancellationToken.None);
            chat.SwitchServer(remote);
            chat.ReviewProject=review=>true;
            chat.Prompt.Text="Write a 20-word plain dispatch summary for our manager with the latest total. No code.";
            chat.ChooseFormat(".txt");
            await chat.Send();
            chat.SwitchServer(null);
            Check(CreationAction(chat,"SaveCreation")!=null && chat.History.Last().Creation==null,
                "a completed project reply remains available for review after disconnect");
            chat.Window.Close();
            chat=new ChatWindow(prefs);
            chat.OpenWorkspace(pending);
            CreationAction(chat,"SaveCreation").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Path.GetFileName(chat.History.Last().Creation)=="Dispatch summary.txt" &&
                store.Load(pending).Messages.Last().File==chat.History.Last().Creation,
                "after restart save the pending document without reconnecting");
            var sources=new[]{
                new NamedProject.Source {Name="first",Selected=true,Text=new string('a',4000)+"\nBlueberry note 231"},
                new NamedProject.Source {Name="second",Selected=true,Text="Blueberry note 445\n"+new string('b',4000)},
                new NamedProject.Source {Name="hidden",Selected=false,Text="Blueberry note 999"}
            };
            var extract=ProjectExcerpts.Select(sources,"What about Blueberry?",1500,out string label);
            Check(label.Contains("2 of 2") && label.Contains("excerpts") && extract.Contains("231") &&
                extract.Contains("445") && !extract.Contains("999") && extract.Contains("lines 2"),
                "excerpt budget favors matching lines from each selected document");
        } finally {
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }

    static async Task ProjectBrowserData()
    {
        var root=Directory.CreateDirectory(Path.GetFullPath("build/web-sources-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(root,"settings.txt"),@"Software\ArcaneNoInstallTest"){
            CreationsRoot=Path.Combine(root,"files")
        };
        var files=new Creations(prefs.CreationsRoot);
        var chat=new ChatWindow(prefs);
        var fixture=new Fixture();
        async Task Connect()
        {
            var remote=new ArcaneServer("http://127.0.0.1:8098",fixture);
            await remote.Connect(CancellationToken.None);
            chat.SwitchServer(remote);
        }
        void Import(int units)
        {
            var docs=new ProjectDocuments.Result();
            docs.Files.Add(new ProjectDocuments.Document("units.csv","North,"+units));
            var dialog=chat.SourceDialog(docs);
            ((Button)LogicalTreeHelper.FindLogicalNode(dialog,"SaveSources")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Generate(int units,string label,bool changed,bool share=false)
        {
            ChatWindow.ProjectRequestReview input=null;
            chat.ReviewProject=review=>{
                input=review;
                var window=chat.ProjectReviewWindow(review,()=>{});
                var choice=LogicalTreeHelper.FindLogicalNode(window,"FreshBrowserData") as CheckBox;
                if (changed) Snapshot(window,"projects-data-review",610,550);
                if (share && choice!=null) choice.IsChecked=false;
                window.Close();
                return true;
            };
            fixture.Answer="<html><title>North</title><body><p>"+label+"</p><button id='units'></button>"+
                "<script>const b=document.getElementById('units'); b.textContent=localStorage.getItem('count')||'"+units+
                "'; b.onclick=()=>localStorage.setItem('count',b.textContent=+b.textContent+1)</script></body></html>";
            chat.ChooseFormat(null);
            chat.Prompt.Text=(chat.History.Count==0 ? "Make a dashboard from the current file. " :
                "Update the dashboard with the latest spreadsheet. ")+label;
            Check(((TextBlock)chat.Window.FindName("Privacy")).Text.Contains("Web app"),
                "Auto previews a dashboard as a web app for "+label);
            await chat.Send();
            Check(input!=null && input.OfferFreshData==changed && input.FreshBrowserData==(changed && !share) &&
                input.WebSources!=null && !fixture.Request.Contains(input.WebSources) &&
                chat.History.Last().WebSources==input.WebSources && CreationAction(chat,"SaveCreation")!=null,
                "review browser data locally for "+label);
        }
        string Save(string suffix)
        {
            CreationAction(chat,"SaveCreation").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var path=files.Resolve(chat.History.Last().Creation);
            File.Copy(path,"build/project-"+suffix+".html",true);
            return CreationPreview.ProjectId(File.ReadAllText(path));
        }
        try {
            var id=chat.CreateWorkspace("Weekly shipments");
            await Connect();
            Import(112);
            await Generate(112,"Original",false);
            var first=Save("first");
            chat.SaveProjectCopy("Previous week");
            var copyId=chat.ActiveProject.Id;
            chat.OpenWorkspace(id);
            chat.ReviewProject=review=>true;
            chat.ChooseFormat(".txt");
            chat.Prompt.Text="Write a note about our results";
            fixture.Answer="The dispatch summary.";
            await chat.Send();
            CreationAction(chat,"SaveCreation").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(chat.History.Last().Creation.EndsWith(".txt") &&
                Creations.Intent("Update the dashboard summary","Dispatch.txt")==".txt" &&
                Creations.Intent("Update the summary with this week's figures","Dispatch.html")==".txt" &&
                Creations.Intent("Write a story about a dashboard",null)==".txt" &&
                Creations.Intent("Make it green","Dispatch.py")==".py",
                "a note after a dashboard stays a document and generic edits follow the latest file");
            Import(193);
            await Generate(193,"New figures",true);
            Check(!fixture.Request.Contains("exact storage keys"),"fresh data does not instruct the model to restore old values");
            chat.SwitchServer(null);
            chat.Window.Close();
            chat=new ChatWindow(prefs);
            chat.OpenWorkspace(id);
            var revised=Save("revised");
            Check(first!=null && revised!=null && first!=revised,"fresh data choice survives restart and preserves the first version");
            await Connect();
            Import(193);
            await Generate(193,"New layout",false);
            Check(Save("layout")==revised && fixture.Request.Contains("exact storage keys"),
                "identical reimport and presentation edits retain browser data");
            Import(211);
            await Generate(211,"Keep counters",true,true);
            Check(Save("shared")==revised,"a user can keep existing data across changed inputs");
            chat.OpenWorkspace(copyId);
            await Generate(112,"Older project copy",false);
            Check(Save("copy")==first,"edits in a project copy inherit its own page even if a different version is newer");
            chat.SwitchServer(null);
        } finally {
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }
}
