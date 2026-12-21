using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

internal static partial class Smoke
{
    static Button CreationAction(ChatWindow chat,string id)
    {
        var messages=((StackPanel)chat.Window.FindName("Messages")).Children;
        var panel=(StackPanel)((Border)messages[messages.Count-1]).Child;
        return panel.Children.OfType<Button>().Concat(panel.Children.OfType<WrapPanel>().SelectMany(p=>p.Children.OfType<Button>()))
            .SingleOrDefault(b=>AutomationProperties.GetAutomationId(b)==id);
    }

    // Optional live test. Keep both pages in build for manual inspection.
    static async Task LiveCreation(string host)
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/live-file-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(dir,"Creations")
        };
        var chat=new ChatWindow(prefs);
        try {
            using (var server=new ArcaneServer(host)) {
                await server.Connect(CancellationToken.None);
                chat.SwitchServer(server);
                chat.Prompt.Text="Make a counter web app that remembers the score using localStorage. Start at 0. "+
                    "Use one button called Add and show the score in an output with id score.";
                await chat.Send();
                var answer=chat.History.LastOrDefault();
                Check(answer?.Role=="assistant" && answer.Creation==null && answer.Notice==null &&
                    !Directory.Exists(prefs.CreationsRoot),"complete unsaved page from "+server.Model+" "+
                    (answer?.Notice ?? ((TextBlock)chat.Window.FindName("Notice")).Text));
                Snapshot(chat.Window,"live-creation",900,680);
                void Click(string id) => CreationAction(chat,id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click("SaveCreation");
                var files=new Creations(prefs.CreationsRoot);
                string path=files.Resolve(answer.Creation);
                Check(Creations.Original(File.ReadAllText(path))==Creations.Source(answer.Text,".html"),
                    "saved HTML matches the server response");
                File.Copy(path,"build/live-creation.html",true);
                Click("FixCreation");
                chat.Prompt.Text+="Ensure each Add click increments the score exactly once. Remove any duplicate event handlers. "+
                    "Use only an onclick property. Do not use addEventListener. Keep the same storage key and add a Reset button.";
                await chat.Send();
                Check(CreationAction(chat,"SaveCreation")!=null,"revised page ready for review");
                Click("SaveCreation");
                string updated=files.Resolve(chat.History.Last().Creation);
                Check(updated!=path && File.Exists(path) && Path.GetDirectoryName(updated)==Path.GetDirectoryName(path) &&
                    CreationPreview.ProjectId(File.ReadAllText(updated))==CreationPreview.ProjectId(File.ReadAllText(path)),
                    "revision keeps both pages in the same project");
                File.Copy(updated,"build/live-revision.html",true);
                chat.SwitchServer(null);
            }
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
    }

    static async Task ServerCreations()
    {
        CreationHints();
        WebEditTests();
        await RepairFlow();
        Check(ChatWindow.FileBudget(4096,true)==4096 && ChatWindow.FileBudget(0,true)==4096 &&
            ChatWindow.FileBudget(2048,true)==2048 && ChatWindow.FileBudget(32768,false)==2048 &&
            ChatWindow.FileBudget(0,false)==2048,"file budgets distinguish worker context from a proxy's upstream context");
        Check(ChatWindow.LargerFileLimit(2048,4096,300)==3796 && ChatWindow.LargerFileLimit(2048,4096,2048)==0 &&
            ChatWindow.LargerFileLimit(2048,0,0)==4096 && ChatWindow.LargerFileLimit(8192,0,0)==0,
            "file retries use remaining context when reported and stop at the largest budget");
        const string badEvent="button.addEventListener(' click', increment)";
        const string swapped="for(const [a,b] of Object.entries(names)) { values[b]=localStorage.getItem(a) } localStorage.setItem(names.total, n)";
        Check(WebAppCheck.Review("<html>\n<script type=\"module\">\n"+swapped+"</script></html>")?.StartsWith("Line 3.")==true &&
            WebAppCheck.Review("<script>"+swapped.Replace("[a,b]","[b,a]")+"</script>")==null,
            "source hint distinguishes reversed storage reads from a matching key map");
        Check(WebAppCheck.Review("<p>"+badEvent+"</p><!--<script>"+badEvent+"</script>--><script type='application/json'>"+
            badEvent+"</script><script>// "+badEvent+"\n/* "+badEvent+" */\nlet s=\""+badEvent+"\";\n"+
            badEvent.Replace(" click","click")+"</script>")==null &&
            WebAppCheck.Review("<script>"+new string(' ',140000)+badEvent+"</script>")==null,
            "source hints skip prose, comments, strings, valid listeners and oversized responses");
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/server-files-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(dir,"Creations")
        };
        var files=new Creations(prefs.CreationsRoot);
        new SavedChats(prefs.HistoryPath).Save(new[]{new List<Turn>{new Turn("user","private"),new Turn("assistant","local")}});
        var snapshot=File.ReadAllBytes(prefs.HistoryPath);
        var fixture=new Fixture();
        var chat=new ChatWindow(prefs);
        Button Find(string id) => CreationAction(chat,id);
        void Click(string id) => Find(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Send(string prompt,string answer)
        {
            fixture.Answer=answer;
            chat.Prompt.Text=prompt;
            await chat.Send();
        }
        bool Budget(int n) => fixture.Request.Contains("\"max_tokens\":"+n);
        try {
            chat.Prompt.Text="private draft";
            chat.ChooseFormat(".txt");
            var server=new ArcaneServer("http://127.0.0.1:8001",fixture);
            await server.Connect(CancellationToken.None);
            server.Caps.Context=16384;
            chat.SwitchServer(server);
            const string page="<html><title>Counter</title><body>Zero</body></html>";
            await Send("Make a tip calculator",page);
            Check(Budget(4096) && chat.History.Last().ReplyBudget==4096 && chat.History.Last().OutputTokens==7 &&
                !fixture.Request.Contains("exact storage keys") &&
                fixture.Request.Contains("standalone HTML") && !fixture.Request.Contains("private") &&
                chat.History.Last().Creation==null && Find("SaveCreation")!=null && !Directory.Exists(files.Root),
                "file budget and private server preview without automatic writes");
            Click("SaveCreation");
            string file=chat.History.Last().Creation;
            Check(Creations.Original(File.ReadAllText(files.Resolve(file)))==page &&
                File.ReadAllBytes(prefs.HistoryPath).SequenceEqual(snapshot),"save one server file without touching local history");
            var previous=fixture.Request;
            Click("FixCreation");
            Check(fixture.Request==previous && chat.Prompt.Text.StartsWith("Fix the web page") &&
                ((Button)chat.Window.FindName("Make")).Content.ToString().Contains("Web app"),
                "ask for a fix prepares a draft without sending anything");
            await Send(chat.Prompt.Text+"Make the button green",page);
            Check(fixture.Request.Contains("exact storage keys") && !fixture.Request.Contains("data-arcane-project"),
                "page revisions ask to preserve existing data without sending viewer code");
            Click("SaveCreation");
            Check(chat.History.Last().Creation==file && chat.History.Last().FileStatus.Contains("No changes") &&
                files.Recent().Count()==1,"repeated server answer keeps the original file");
            chat.SelectChat(new List<Turn>());
            const string broken="<html><script>\n"+badEvent+" // do not include this text</script></html>";
            await Send("Make a timer",broken);
            previous=fixture.Request;
            chat.Prompt.Text="My draft";
            Click("FixCreation");
            Check(chat.Prompt.Text=="My draft","repair never overwrites an existing draft");
            chat.Prompt.Clear();
            Click("FixCreation");
            Check(chat.Prompt.Text.Contains("Line 2.") && chat.Prompt.Text.Contains("event name") &&
                !chat.Prompt.Text.Contains("do not include") && fixture.Request==previous &&
                chat.History.Last().Text==broken && chat.History.Last().Notice==null && chat.History.Last().FileStatus==null &&
                chat.History.Last().Creation==null && files.Recent().Count()==1,
                "unsaved server page gets an editable repair hint without sending, saving or changing the source");
            await Send(chat.Prompt.Text,page);
            Check(fixture.Request.Contains("do not include this text") && fixture.Request.Contains("exact storage keys") &&
                Find("SaveCreation")!=null && chat.History.Last().Creation==null,
                "repair includes the unsaved page, asks to keep storage keys and leaves the new answer unsaved");
            await Send("What is two plus two?","Four");
            Check(Budget(512) && Find("SaveCreation")==null,"normal chat keeps its original limit");
            chat.ChooseFormat("");
            await Send("Make a timer","Here is an idea.");
            Check(Budget(512) && !fixture.Request.Contains("standalone HTML") &&
                chat.History.Last().Notice==null,"chat-only override bypasses file routing");
            chat.ChooseFormat(".html");
            fixture.LengthLimit=true;
            await Send("A clock",page);
            Check(chat.History.Last().Notice.Contains("No file was saved") && chat.History.Last().HitReplyLimit==4096 &&
                Find("SaveCreation")==null && Find("RetryFile")!=null,"even a closed page truncated by server has no save offer");
            fixture.LengthLimit=false;
            Click("RetryFile");
            for (int i=0;i<300 && Find("SaveCreation")==null;i++) await Task.Delay(10);
            Check(Budget(8192) && Find("SaveCreation")!=null && chat.History.Last().CreationFormat==".html",
                "larger retry keeps the chosen format for one answer");
            await Send("Make a quiz","<html>partial");
            Check(Budget(4096) && chat.History.Last().Notice.Contains("No file was saved") && Find("SaveCreation")==null,
                "incomplete file has a visible explanation");
            server.Keeper=true;
            chat.SelectChat(new List<Turn>());
            await Send("Make a timer",page);
            Check(Budget(2048) && fixture.Session!=null,"ctxkeeper keeps its conservative reply reserve and chat session");
            server.Keeper=false;
            fixture.LengthLimit=true;
            fixture.EmptyReply=true;
            chat.SelectChat(new List<Turn>());
            await Send("Make a timer","");
            Check(chat.History.Count==2 && chat.History.Last().HitReplyLimit==4096 &&
                Find("RetryFile")!=null && Find("SaveCreation")==null,"length stop before visible text offers a larger retry");
            fixture.EmptyReply=false;
            server.Caps.Context=50; // Fixture usage arrives last with 43 input and 7 output.
            await Send("Make a timer","<html>");
            Check(chat.History.Last().Notice.Contains("filled the model") && Find("RetryFile")==null &&
                chat.History.Last().HitReplyLimit==0,"full context after streamed usage does not suggest a larger reply");
            server.Caps.Context=16384;
            fixture.LengthLimit=false;
            chat.SelectChat(new List<Turn>());
            chat.EditOptions(chat.Options,256);
            chat.ApplyOptions();
            await Send("Write a Python script to count files","Example\n```python\nprint(1)\n```");
            Check(Budget(256) && Find("SaveCreation")!=null && files.Recent(true).Count()==1,
                "custom budget respected and script needs explicit save");
            Click("SaveCreation");
            var script=chat.History.Last().Creation;
            Check(script.EndsWith(".py") && File.ReadAllText(files.Resolve(script))=="print(1)" &&
                files.Recent(true).Count()==2 && files.Recent().Count()==1,"script saves clean code and stays out of the generic file list");
            chat.SwitchServer(null);
            Check(chat.Prompt.Text=="private draft" && ((Button)chat.Window.FindName("Make")).Content.ToString().Contains("Document") &&
                File.ReadAllBytes(prefs.HistoryPath).SequenceEqual(snapshot),"return to the original local draft and format");
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
    }
}
