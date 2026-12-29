using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static string LockerLog(int rows)
    {
        return string.Join("\r\n",Enumerable.Range(1,rows).Select(i=>i==rows-5
            ? "Avery Quinn was assigned locker 47 in the east hall."
            : "Worker "+i.ToString("D3")+" was assigned locker "+(120+i)+" in the west hall."));
    }

    const string LockerQuestion="What is Avery Quinn's locker number? Answer only with the two digits.";

    // Exercise the actual local Project review, worker prompt and visible WPF
    // answer. Each comparison starts in a separate empty project.
    static async Task LocalDocument(string engine,string model)
    {
        var root=Directory.CreateDirectory(Path.GetFullPath("build/document-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(root,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            Engine=Path.GetFullPath(engine),Context=32768,Limit=64
        };
        var chat=new ChatWindow(prefs);
        try {
            using (var load=new CancellationTokenSource())
                await chat.OpenModel(Path.GetFullPath(model),load.Token);
            Check(chat.Engine?.Alive==true && chat.Engine.Caps.Context==32768,"local document model ready at 32K");
            int pid=chat.Engine.ProcessId;
            async Task<int> Lookup(int rows,bool focus,string question,string expected,bool follow=false) {
                if (!follow) {
                    chat.CreateWorkspace("Warehouse "+rows+" "+focus);
                    var file=Path.Combine(root,"assignments.txt");
                    File.WriteAllText(file,LockerLog(rows));
                    var docs=ProjectDocuments.Read(new[]{file});
                    var doc=docs.Files.Single();
                    chat.ActiveProject.Sources.Add(new NamedProject.Source {Name=doc.Name,Text=doc.Text,Selected=true});
                }
                int chars=0;
                chat.ReviewProject=review=>{
                    if (review.FocusLabel==null || !review.Destination.Contains("This PC")) return false;
                    if (!focus) review.ChooseFocus(false);
                    chars=review.Material.Length;
                    return true;
                };
                int before=chat.History.Count;
                chat.Prompt.Text=question;
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var send=chat.Send();
                long first=-1;
                while (!send.IsCompleted) {
                    if (chat.History.Count==before+2 && !string.IsNullOrWhiteSpace(chat.History.Last().Text)) {
                        first=timer.ElapsedMilliseconds;
                        break;
                    }
                    await Task.WhenAny(send,Task.Delay(15));
                }
                await send;
                long done=timer.ElapsedMilliseconds;
                Check(chars>0 && chat.History.Count==before+2 && chat.Engine.Alive && chat.Engine.ProcessId==pid,
                    "reviewed document question completed in the same worker");
                var answer=chat.History.Last().Text.Trim();
                int tokens=chat.Engine.Caps.PromptTokens;
                Console.WriteLine("LOOKUP "+Json.Write(new {rows,focus,follow,chars,tokens,reused=chat.Engine.Restored,
                    first_ms=first<0 ? done : first,done_ms=done,answer,expected}));
                // A sentence can precede the answer. Ignore record numbers and
                // line citations, then check the first independent number.
                var content=Regex.Replace(answer,@"\b(?:worker|lines?)\s+#?\d+\b","",RegexOptions.IgnoreCase);
                Check(Regex.Match(content,@"\b\d+\b").Value==expected &&
                    !chat.History[before].Text.Contains("assigned locker"),"correct lookup without saving excerpts in the question");
                return tokens;
            }
            int broad=await Lookup(90,false,LockerQuestion,"47");
            int focused=await Lookup(90,true,LockerQuestion,"47");
            Check(focused*4<broad,"focus cuts the measured document prompt by at least 75 percent");
            await Lookup(1700,true,LockerQuestion,"47");
            await Lookup(1700,true,"Which locker did Worker 038 get? Answer only with the number.","158",true);
        } finally {
            chat.Unload();
            chat.Window.Close();
            Directory.Delete(root,true);
        }
    }

    static void FocusedSources(ChatWindow chat)
    {
        var file=new NamedProject.Source {Name="assignments.txt",Selected=true,Text=LockerLog(1700)};
        var hidden=new NamedProject.Source {Name="private",Text="Avery Quinn hidden assignment"};
        var sources=new[] {file,hidden};
        string broad=ProjectExcerpts.Select(sources,LockerQuestion,32000,out string label);
        var review=new ChatWindow.ProjectRequestReview {Request=LockerQuestion,Destination="This PC",Material=broad,Summary=label};
        review.OfferFocus(sources,32000);
        var focused=review.Material;
        Check(review.FocusLabel!=null && focused.Length<600 && broad.Length>25000 &&
            focused.Contains("1695  Avery Quinn") && focused.Contains("1694  Worker") && focused.Contains("1696  Worker") &&
            !focused.Contains("hidden") && !focused.Contains("Worker 001") && !focused.Contains("Worker 1697"),
            "local lookup keeps the named record and numbered neighbors, excluding unchecked sources");
        var window=chat.ProjectReviewWindow(review,()=>{throw new Exception("Unexpected send");});
        var toggle=(CheckBox)LogicalTreeHelper.FindLogicalNode(window,"FocusSources");
        var preview=(TextBox)LogicalTreeHelper.FindLogicalNode(window,"SourcePreview");
        Check(toggle.IsChecked==true && preview.Text.Trim()==focused.Trim(),"source preview starts focused");
        toggle.IsChecked=false;
        Check(review.Material==broad && review.Summary==label && preview.Text.Trim()==broad.Trim(),
            "review can restore the original wider selection and attribution");
        toggle.IsChecked=true;
        Check(review.Material==focused && preview.Text.Trim()==focused.Trim(),"preview and outgoing lines switch together");
        var query=(TextBox)LogicalTreeHelper.FindLogicalNode(window,"SourcePhrase");
        var find=(Button)LogicalTreeHelper.FindLogicalNode(window,"FindSourceLines");
        var note=(TextBlock)LogicalTreeHelper.FindLogicalNode(window,"SourceFindStatus");
        void Search(string phrase) {
            query.Text=phrase;
            find.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        toggle.IsChecked=false;
        Search("worker 038");
        string changed=review.Material;
        Check(toggle.IsChecked==true && changed.Contains("38  Worker 038") && !changed.Contains("Avery Quinn") &&
            preview.Text.Trim()==changed.Trim(),"manual search covers checked snapshots and updates preview and outgoing material");
        Search("hidden assignment");
        Check(review.Material==changed && note.Visibility==Visibility.Visible && note.Text.Contains("No whole"),
            "failed searches never include unchecked material or replace the approved selection");
        Search("Worker");
        Check(review.Material==changed && note.Text.Contains("eight"),"manual lookup warns on ambiguous results");
        toggle.IsChecked=false;
        Check(review.Material==broad,"broader preview survives repeated lookups");
        window.Close();
        string Match(string question,int budget=2000) => ProjectExcerpts.Focus(sources,question,budget,out _,out _);
        Check(Match("Which locker did Worker 038 get?").Contains("38  Worker 038 was assigned locker 158") &&
            Match("Find Worker 03")==null && Match(@"Find ""worker 1700""").Contains("1700  Worker 1700"),
            "identifiers use whole terms and quoted text matches without case");
        Check(Match("Compare Avery Quinn and Worker 038")==null && Match("What is the total for Avery Quinn?")==null &&
            Match("What about someone else?")==null && Match(@"Find ""west hall""")==null && Match(LockerQuestion,100)==null &&
            Match("What happened in 2026?")==null,
            "broad, absent, frequent and oversized matches fall back to regular excerpts");
        file.Name="log.csv";
        file.Text="name,room\nB,1\nC,2\nD,3\nAvery Quinn,4\nAvery Quinn,5\nZ,6";
        var rows=Match(LockerQuestion);
        Check(rows.Contains("1  name,room") && !rows.Contains("C,2") && rows.Contains("5  Avery Quinn,4") &&
            rows.Contains("6  Avery Quinn,5") && rows.Contains("4  D,3") && rows.IndexOf("D,3")==rows.LastIndexOf("D,3"),
            "CSV keeps header and merges adjacent matching rows");
        file.Name="log.xlsx";
        file.Text="Sheet West\nA1=hidden\n\nSheet East\n\nA1=Name\tB1=Locker\nA2=B\nA3=C\nA4=D\nA5=Avery Quinn\tB5=47";
        rows=Match(LockerQuestion);
        Check(rows.Contains("4  Sheet East") && rows.Contains("6  A1=Name") && rows.Contains("10  A5=Avery Quinn") &&
            !rows.Contains("Sheet West"),"spreadsheet excerpts keep the corresponding sheet and column labels");
        foreach (var ext in new[]{"pdf","md","markdown","MARKDOWN"}) {
            file.Name="manual."+ext;
            file.Text="Page 1\r\nAvery  \r\n  Quinn\r\nLocker 52\r\nOverleaf";
            rows=Match(LockerQuestion);
            Check(rows!=null && rows.Contains("2  Avery") && rows.Contains("3    Quinn") && rows.Contains("4  Locker 52") &&
                !rows.Contains("Overleaf"),"wrapped "+ext+" prose keeps raw lines and one neighbor on each side");
            file.Text="Avery\n\nQuinn";
            Check(Match(LockerQuestion)==null,ext+" lookup cannot join separate paragraphs");
            file.Text="Avery Quinn,19";
            Check(Match(LockerQuestion)?.Contains("Quinn,19")==true,ext+" lookup still finds single-line names");
        }
        foreach (var ext in new[]{"csv","tsv"}) {
            file.Name="assignments."+ext;
            file.Text="Name\tRoom\nAvery\t  Quinn\t19\nAvery-Q\t12";
            Check(Match(LockerQuestion)?.Contains("Quinn\t19")==true,ext+" search tolerates tabs and uneven spaces");
            file.Text="Name\tRoom\nAvery\nQuinn";
            Check(Match(LockerQuestion)==null,ext+" records never combine into a name");
        }
        Check(ProjectExcerpts.FocusOn(sources,"Avery.*",2000,out _,out _)==null,"manual search treats punctuation literally");
        file.Text=new string('a',8000)+"\nAvery Quinn";
        string bounded=ProjectExcerpts.Select(sources,LockerQuestion,800,out _);
        Check(bounded.Length<=800 && bounded.Contains("Avery Quinn"),"source budget includes instructions and numbered references");

        file.Name="test.json";
        string prefix=new string('A',1400), suffix="marker123 "+new string('B',600);
        file.Text=prefix+suffix;
        string full=ProjectExcerpts.Select(sources,"Find marker123",5000,out label);
        Check(full.Length<=5000 && label.Contains("full text") && full.Contains(prefix) &&
            full.IndexOf(prefix,StringComparison.Ordinal)<full.IndexOf(suffix,StringComparison.Ordinal),
            "a higher-scoring fragment stays after its prefix in a full single-line record");
        bounded=ProjectExcerpts.Select(sources,"Find marker123",1700,out label);
        Check(bounded.Length<=1700 && label.Contains("excerpts only") && bounded.Contains(suffix) && !bounded.Contains(prefix),
            "a tight budget still selects the later matching fragment first");
        file.Text=new string('A',1399)+"\U0001F642 "+suffix+"\nLast row";
        var second=new NamedProject.Source {Name="other.txt",Selected=true,Text="marker123 in another file"};
        full=ProjectExcerpts.Select(new[]{file,second},"Find marker123",5000,out label);
        Check(full.Contains("\U0001F642 marker123") && full.Contains("test.json · lines 1–2") &&
            full.Contains("2  Last row") && full.IndexOf("2  Last row",StringComparison.Ordinal)<
            full.IndexOf("other.txt · lines 1–1",StringComparison.Ordinal),
            "split lines keep surrogate pairs, numbered citations and source order across files");
    }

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
            FocusedSources(chat);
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
