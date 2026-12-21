using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task MemoryCheck(string engine,string model)
    {
        string dir=Directory.CreateDirectory(Path.GetFullPath("build/notes-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"test.txt"),@"Software\ArcaneNoInstallTest"){Engine=engine};
        var chat=new ChatWindow(prefs);
        void Edit(string action,string text=null) {
            var dialog=chat.MemoryDialog();
            var panel=(StackPanel)((ScrollViewer)dialog.Content).Content;
            if (text!=null) panel.Children.OfType<TextBox>().Single().Text=text;
            var button=panel.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single(b=>(string)b.Content==action);
            if (!button.IsEnabled) throw new Exception(action+" unavailable");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        try {
            Edit("Save","My favorite fruit is pineapple.");
            chat.Window.Close();
            chat=new ChatWindow(prefs);
            await chat.OpenModel(model);
            for (int i=0;i<3;i++) {
                chat.SelectChat(new List<Turn>());
                if (i==2) Edit("Forget");
                chat.Prompt.Text="What is my favorite fruit? Reply with the fruit or say unknown if I didn't tell you.";
                await chat.Send();
                Check(chat.History.Count==2 && chat.History[1].Text.IndexOf("pineapple",StringComparison.OrdinalIgnoreCase)>=0 == (i<2),
                    i<2 ? "local model recalls saved note in new chat "+(i+1) : "forgotten note absent from a fresh local chat");
            }
        } finally {chat.Window.Close(); Directory.Delete(dir,true);}
    }

    static void CreationFormatChecks(Creations files)
    {
        var prompts=(object[])Json.Read(File.ReadAllText("tests/creation-cases.json"));
        Check(prompts.Length==20 && prompts.All(row=>Creations.Intent(Json.Str(row,"prompt"),null)==Json.Str(row,"format")),
            "Auto recognizes all benchmark prompts even with multiple names for one language");
        Check(Creations.Intent("Write a Python script for Python 3",null)==".py" &&
            Creations.Intent("Write a script in PowerShell or Python",null)==null,
            "repeated language names are distinct from a choice between languages");
        foreach (var prompt in new[] { "Make a tip calculator", "Make a timer", "Make a quiz", "Build a budget web app",
            "Make a landing page", "Make a portfolio site", "I want a website for my bakery", "Help me make a website",
            "Make a to-do list web app", "Make a to-do list that remembers", "Make a habit tracker", "Make an app",
            "Could you please create a counting tool?" })
            Check(Creations.Intent(prompt,null)==".html","web request: "+prompt);
        Check(new[] { "How do I make a game?", "I want to know how a website works", "Set a timer for ten minutes",
            "Open my calendar", "Write a tutorial about a timer", "Make sure the app works", "Make a desktop app",
            "Write a Python or JavaScript script", "Explain this code", "What's a good tracker?" }
            .All(s=>Creations.Intent(s,null)==null),"keep questions, commands and ambiguous languages in chat");
        Check(Creations.Intent("Write a story about a game",null)==".txt" &&
            Creations.Intent("Make a to-do list",null)==".txt","keep ordinary stories and lists as text");

        void Reject(Action action) {
            try { action(); throw new Exception("Unexpected script export"); }
            catch (IOException) {}
        }
        const string request = "Write a Python script to rename photos";
        const string answer = "Here is the code:\r\n```python\r\ndef example():\r\n    print('Hi')\r\n```\r\nReview first.";
        foreach (var sample in new[] {
            new { prompt=request, tag="python", ext=".py" },
            new { prompt="Create a PowerShell script", tag="powershell", ext=".ps1" },
            new { prompt="Write a JS script", tag="javascript", ext=".js" },
            new { prompt="Write a batch file", tag="batch", ext=".bat" } }) {
            string block="```"+sample.tag+"\nexample\n```";
            Check(Creations.Intent(sample.prompt,null)==sample.ext && Creations.ScriptExtension(block)==sample.ext &&
                Creations.Guide(sample.ext).Contains("```"+sample.tag) && Creations.Source(block,sample.ext)=="example",
                "request, guide and single fenced block agree for "+sample.tag);
            Reject(()=>files.Save(null,"Script",sample.ext,Encoding.UTF8.GetBytes("example")));
            Reject(()=>files.SaveAnswer(null,block,sample.ext));
        }
        foreach (var text in new[] { "print('Hi')", "```python\nprint('Hi')", "```\nprint('Hi')\n```",
            "```python\n\n```", "```javascript\nexample\n```", answer+"\n```py\nother\n```" })
            Reject(()=>files.SaveScript(null,text,".py",request));
        Reject(()=>files.SaveScript(null,answer,".exe",request));
        Check(!Directory.Exists(files.Root),"invalid or automatic script exports leave no folders");
        var script=files.SaveScript(null,answer,".py",request);
        var group=Path.GetDirectoryName(script);
        Check(Path.GetFileName(script)=="Rename photos.py" && Creations.Intent("Add comments",script)==".py" &&
            Encoding.UTF8.GetString(files.Read(script,1024))=="def example():\r\n    print('Hi')" &&
            !files.Recent().Any() && files.Recent(true).Single()==script,"script name, indentation, local gallery only");
        Reject(()=>files.Copy(script));
        Check(files.SaveScript(group,answer,".py",request,out var sameScript)==script && sameScript &&
            files.Copy(script,true)!=script,"identical script versions reuse the file and an explicit copy stays separate");
        foreach (var sample in new[] {
            new { prompt="Write a Python script to count words and lines from standard input. Print only two numbers.",
                tag="python", name="Count words and lines.py" },
            new { prompt="Write a PowerShell script that takes a numeric -Miles parameter and prints the Kilometers value as a number.",
                tag="powershell", name="Miles to Kilometers.ps1" },
            new { prompt="Write a JavaScript script for Node.js that takes numbers as arguments and prints only their numeric median.",
                tag="javascript", name="Numeric median.js" },
            new { prompt="Write a Windows batch script that accepts two arguments for a rectangle's width and height and prints only the area.",
                tag="batch", name="Rectangle area.bat" } }) {
            string ext=Path.GetExtension(sample.name);
            string block="```"+sample.tag+"\nexample\n```";
            var first=files.SaveScript(null,block,ext,sample.prompt);
            string project=Path.GetDirectoryName(first);
            var second=files.SaveScript(project,block.Replace("example","second"),ext,"Add a flag");
            var third=files.SaveScript(project,block.Replace("example","third"),ext,"Update the output");
            string stem=Path.GetFileNameWithoutExtension(first);
            Check(Path.GetFileName(first)==sample.name && Path.GetFileName(second)==stem+" (2)"+ext &&
                Path.GetFileName(third)==stem+" (3)"+ext && File.ReadAllText(files.Resolve(first))=="example",
                "script revisions keep the original task name and contents for "+sample.name);
        }
        var separate=files.SaveScript(group,"```python\nprint(42)\n```",".py","Write a Python script to calculate totals");
        Check(Path.GetFileName(separate)=="Calculate totals.py","a new task in the same chat gets a new script name");

        string document=files.SaveAnswer(null,"Sure! Here is a story.\nA kitten slept.",".txt","Write a story about a lost kitten");
        Check(Path.GetFileName(document)=="A lost kitten.txt","name documents by topic instead of a model preamble");
        string folder=Path.GetDirectoryName(document);
        string changed=files.SaveAnswer(folder,"# Found at home\nA kitten woke up.",".txt",null,out var unchanged);
        Check(!unchanged && Path.GetFileName(changed)=="Found at home.txt","keep changed versions with a real heading");
        File.SetLastWriteTimeUtc(files.Resolve(document),DateTime.UtcNow.AddMinutes(-1));
        string restored=files.SaveAnswer(folder,"Sure! Here is a story.\nA kitten slept.",".txt",null,out unchanged);
        Check(!unchanged && restored!=document && restored!=changed,"restoring an older version is a change");
        const string html="<html><h1>Bakery</h1></html>";
        string oldHeader="<!doctype html><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; "+
            "script-src 'unsafe-inline'; img-src data:; media-src data:; base-uri 'none'; form-action 'none'\">";
        string oldPage="<iframe sandbox=\"allow-scripts\" srcdoc=\""+System.Net.WebUtility.HtmlEncode(oldHeader+html)+"\"></iframe>";
        Check(Creations.Original(oldPage)==html,"reopen a generated page saved by the earlier viewer");
        string page=files.SaveAnswer(null,html,".html");
        Check(Path.GetFileName(page)=="Bakery.html" &&
            files.SaveAnswer(Path.GetDirectoryName(page),html,".html",null,out unchanged)==page && unchanged &&
            files.Copy(page)!=page,"skip identical wrapped pages without suppressing explicit copies");
        string revised=files.SaveAnswer(Path.GetDirectoryName(page),html.Replace("Bakery","Café"),".html");
        var id=CreationPreview.ProjectId(File.ReadAllText(files.Resolve(page)));
        Check(id!=null && id==CreationPreview.ProjectId(File.ReadAllText(files.Resolve(revised))) &&
            id!=CreationPreview.ProjectId(Creations.Preview(html)),"new versions retain the project identity and unrelated pages start fresh");
    }

    static async Task CreationChecks()
    {
        Check(ChatWindow.MemoryRequest("Please remember that I prefer tea.",out bool project,out string note)=="add" &&
            !project && note=="I prefer tea." &&
            ChatWindow.MemoryRequest("Remember to use green for this project.",out project,out note)=="add" && project &&
            note=="to use green" && ChatWindow.MemoryRequest("What do you remember about me?",out project,out note)=="show" && !project &&
            ChatWindow.MemoryRequest("Forget everything about this project",out project,out note)=="forget" && project &&
            ChatWindow.MemoryRequest("Remember when it rained?",out project,out note)==null,
            "explicit memory requests distinguish personal notes, project notes and ordinary chat");
        var dir = Directory.CreateDirectory(Path.GetFullPath("build/creations-" + Guid.NewGuid())).FullName;
        var prefs = new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(dir,"Arcane Creations")
        };
        var files = new Creations(prefs.CreationsRoot);
        var chat = new ChatWindow(prefs);
        var win = chat.Window;
        string Current() => chat.History.Last().Creation;
        void Click(string name) => ((Button)win.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        T Field<T>(int index) where T:Control =>
            (T)((DockPanel)((StackPanel)win.FindName("ProjectFields")).Children[index]).Children[1];
        async Task Send(string text) {
            chat.Prompt.Text = text;
            await chat.Send();
            string notice = ((TextBlock)win.FindName("Notice")).Text;
            if (chat.Prompt.Text.Length != 0 || chat.History.Count == 0 || Current() == null)
                throw new Exception(text + " failed. " + notice);
        }
        void Example(string name) => File.Copy(files.Resolve(Current()),"build/" + name + ".html",true);
        try {
            CreationFormatChecks(new Creations(Path.Combine(dir,"formats")));
            Check(!Directory.Exists(files.Root),"no project folders on launch");
            ((Button)win.FindName("Game")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(chat.Prompt.Text == Starter.Game && !Directory.Exists(files.Root),"editable starter before saving");
            await Send(chat.Prompt.Text);
            var game = Current();
            var first = chat.History.Last();
            Check(Starter.Read(files,game).kind == "game" && chat.Engine == null,"offline game in Documents");
            Snapshot(win,"creation");
            Example("game");
            await Send("Make it faster");
            var faster = Current();
            Check(faster != game && Path.GetDirectoryName(faster) == Path.GetDirectoryName(game) &&
                Starter.Read(files,game).speed == 1 && Starter.Read(files,faster).speed == 2,"keep earlier version");
            var original = chat.History;
            var plain=new Generation {SystemPrompt="Existing instruction"};
            chat.SaveNote("*","Use metric units");
            chat.SaveNote(chat.ProjectKey(),"Use the arrow keys");
            var personal=chat.ForPersonalChat(plain,true);
            Check(personal.SystemPrompt.Contains("metric units") && personal.SystemPrompt.Contains("arrow keys") &&
                plain.SystemPrompt=="Existing instruction" && chat.ForPersonalChat(plain,false)==plain,
                "preferences apply to local interactive prompts without mutating shared options");
            var memory=chat.MemoryDialog();
            Snapshot(memory,"memory",490,406);
            memory.Close();
            var reopened=new ChatWindow(prefs);
            reopened.ResumeProject(faster);
            Check(reopened.History.Last().Creation==faster,"resume a project in its original folder when chat saving is off");
            Check(reopened.ForPersonalChat(plain,true).SystemPrompt==personal.SystemPrompt &&
                !File.ReadAllText(Path.Combine(dir,"settings.memory")).Contains("arrow keys"),"encrypted memory persists without saved chats");
            reopened.Window.Close();
            chat.Prompt.Text="An idea for later";
            chat.Prompt.CaretIndex=5;
            chat.Branch(first);
            var branch=chat.ForPersonalChat(plain,true);
            Check(branch.SystemPrompt.Contains("metric units") && !branch.SystemPrompt.Contains("arrow keys"),"a new project has its own notes");
            chat.SaveNote(chat.ProjectKey(),"Branch note");
            Check(chat.History.Count == 2 && original.Count == 4 && Path.GetDirectoryName(Current()) != Path.GetDirectoryName(game),
                "new chat from an earlier message has its own folder");
            await Send("Make it blue");
            Check(Starter.Read(files,Current()).color == "blue" && Starter.Read(files,game).color == "purple","edit copy independently");
            chat.DeleteChat(chat.History);
            var remove = (CheckBox)win.FindName("RemoveFolder");
            Check(remove.IsChecked == false,"deleting a chat keeps files by default");
            Snapshot(win,"delete-chat",844,580);
            remove.IsChecked = true;
            ((Button)win.FindName("ConfirmDelete")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(File.Exists(files.Resolve(game)) && Directory.EnumerateDirectories(Path.Combine(files.Root,Creations.Removed)).Count()==1,
                "reversible removal leaves original intact");
            chat.ResumeProject(faster);
            Check(chat.History==original,"resume returns to the existing chat when available");
            chat.ResumeProject(faster);
            Check(chat.Prompt.Text=="An idea for later" && chat.Prompt.CaretIndex==5,"resuming the active project preserves the draft and cursor");
            chat.SaveNote(chat.ProjectKey(),"");
            chat.SaveNote("*","");
            Check(!File.Exists(Path.Combine(dir,"settings.memory")) && chat.ForPersonalChat(plain,true)==plain,
                "retiring a project forgets its note and forgetting all removes the private file");
            Check(chat.Prompt.Text=="An idea for later" && chat.Prompt.CaretIndex==5,"starting a copy keeps the original draft");
            chat.EditProject(faster);
            Field<ComboBox>(0).SelectedIndex=1;
            Field<ComboBox>(1).SelectedIndex=0;
            Click("ProjectSave");
            Check(Starter.Read(files,Current()).color=="blue" && Starter.Read(files,faster).color=="purple" &&
                chat.Prompt.Text=="An idea for later" && chat.Prompt.CaretIndex==5,"edit game and preserve draft and older file");
            chat.Prompt.Clear();
            chat.SelectChat(new List<Turn>());
            await Send("Plan February 2027");
            var february = Starter.Read(files,Current());
            Check(february.kind == "calendar" && february.month == 2 && february.year == 2027,"plan a named month and year offline");
            Check(new[] {"Plan next month","Plan March","Plan March 27","Plan travel 2027","Plan February 2027 travel"}
                .All(text=>Starter.Match(text,()=>february)==null),"leave other planning requests in chat even with an open calendar");
            Check(Starter.Match("Make a calendar for next month",()=>null)?.kind=="calendar" &&
                Starter.Match("Make a calendar for March",()=>null)?.month==3,"explicit calendar requests still accept relative or yearless dates");
            await CheckCalendarWithKeptFiles(chat,files,prefs);
            chat.SelectChat(new List<Turn>());
            await Send("Make a calendar for February 2028");
            Check(Starter.Read(files,Current()).month == 2,"calendar uses requested month");
            await Send("Add Skating on the 29th");
            Check(Starter.Read(files,Current()).notes[28]=="Skating","add calendar entry by conversation");
            Example("calendar");
            await Send("Add a dentist appointment for February 20 at 3pm");
            Check(Starter.Read(files,Current()).notes[19]=="a dentist appointment at 3pm","natural calendar date and time");
            string before=Current();
            chat.Prompt.Text="Add lunch for May 1 at noon";
            await chat.Send();
            Check(Current()==before && chat.Prompt.Text.Length>0,"unknown date stays a draft");
            Click("ProjectCancel");
            chat.Prompt.Clear();
            chat.EditProject(before);
            Field<TextBox>(2).Text="Book club";
            Snapshot(win,"edit-calendar",844,580);
            Click("ProjectSave");
            var notes=Starter.Read(files,Current()).notes;
            Check(notes[0]=="Book club" && notes[28]=="Skating" && string.IsNullOrEmpty(Starter.Read(files,before).notes[0]),
                "calendar field editing creates a new version without losing plans");
            await Send("Next month");
            Check(Starter.Read(files,Current()).month == 3 && Starter.Read(files,Current()).notes == null,"follow-up month");
            chat.SelectChat(new List<Turn>());
            await Send(Starter.Tray);
            Example("tray");
            await Send("Make it 120 x 75 x 30 mm.");
            Check(Starter.Read(files,Current()).width == 120,"resize printable tray");
            Snapshot(win,"tray-compact",844,580);
            chat.EditProject(Current());
            Field<TextBox>(1).Text="0";
            Click("ProjectSave");
            Check(((Grid)win.FindName("ProjectOverlay")).Visibility==Visibility.Visible,"out-of-range tray stays editable");
            Field<TextBox>(1).Text="130";
            Click("ProjectSave");
            Check(Starter.Read(files,Current()).width==130,"tray dimensions saved");
            chat.Gallery();
            Snapshot(win,"gallery");
            CheckListNavigation(win,"Gallery","LeaveGallery");
            chat.Prompt.Text="Later";
            chat.EditProject(Current());
            Field<TextBox>(2).Text="82";
            Click("ProjectSave");
            Check(Starter.Read(files,Current()).depth==82 && chat.Prompt.Text=="Later",
                "gallery edits update the linked chat without replacing the draft");
            chat.Prompt.Clear();
            chat.ContinueFile(game);
            Check(Current() != game && Starter.Read(files,Current()).kind == "game","reopen creation without saved chats");
            string html="<html><title>My stars</title><body><button onclick=\"this.textContent='Played'\">Play</button></body></html>";
            string preview=files.SaveAnswer(null,"```html\n" + html + "\n```",".html");
            string outer=File.ReadAllText(files.Resolve(preview));
            Check(outer.Contains("sandbox=\"allow-scripts allow-forms\"") && outer.Contains("form-action 'none'") &&
                !outer.Contains("<button") && !outer.Contains("allow-same-origin"),
                "generated HTML remains inside a browser frame");
            File.Copy(files.Resolve(preview),"build/preview.html",true);
            chat.ContinueFile(preview);
            Check(chat.History.Last().Text == html,"reopen generated page source");
            string copiedPage = files.Resolve(Current());
            chat.DeleteChat(chat.History);
            ((Button)win.FindName("ConfirmDelete")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(File.Exists(copiedPage) && chat.History.Count==0,"delete chat only keeps the real file");
            Check(Creations.Intent("Explain how a game works",null)==null && Creations.Intent("Make a racing game",null)==".html" &&
                Creations.Intent("Write me a story about music",null)==".txt" && Creations.Source("<html>unfinished",".html")==null,
                "only complete responses to creation requests are saved");
            int filesBefore = files.Recent().Count();
            foreach (string text in new[] { "I can't write that story.", "I'm unable to assist with that.",
                "Sorry, I cannot help with your request.", "I’m not able to write that poem.", "I'm sorry, but I can't assist with that." }) {
                var answer = new Turn("assistant",text);
                chat.SelectChat(new List<Turn> { new Turn("user","Write me a story"), answer });
                chat.SaveReply(answer,".txt",false);
                Check(Current()==null && answer.Notice==null && files.Recent().Count()==filesBefore,
                    "standalone refusal stays in chat (" + text + ")");
            }
            var refusal = chat.History.Last();
            chat.SaveReply(refusal,".txt",true);
            Check(File.ReadAllText(files.Resolve(Current()))==refusal.Text,"manual document saves keep any answer");
            var letter = new Turn("assistant",refusal.Text + "\nSincerely, Ada");
            chat.SaveReply(letter,".txt",false);
            Check(File.ReadAllText(files.Resolve(letter.Creation))==letter.Text,"a letter can begin with a refusal");
            var story = new Turn("assistant","I can't write that story without a pen.");
            chat.SaveReply(story,".txt",false);
            Check(File.ReadAllText(files.Resolve(story.Creation))==story.Text,"a short story can use the same opening words");
            chat.SelectChat(new List<Turn>());
            string doc=files.SaveAnswer(null,"NUL",".txt");
            Check(File.ReadAllText(files.Resolve(doc))=="NUL","reserved Windows device names replaced");
            chat.EditProject(doc);
            ((TextBox)((StackPanel)win.FindName("ProjectFields")).Children[0]).Text="My new story";
            Click("ProjectSave");
            Check(File.ReadAllText(files.Resolve(Current()))=="My new story" && File.ReadAllText(files.Resolve(doc))=="NUL",
                "document edits preserve previous file");
            string Legacy() => "<script type=\"application/json\" id=\"project\">"+
                Json.Write(new {year=2028,month=2,color="purple",notes})+"</script>";
            Check(Starter.Decode(Legacy()).notes[28]=="Skating","calendar downloads without a project kind can be imported");
            chat.SelectChat(new List<Turn>());
            chat.Prompt.Text="What is this?";
            ((Grid)win.FindName("CameraOverlay")).Visibility=Visibility.Visible;
            ((Image)win.FindName("Viewfinder")).Source=TestImage(new Features{Images=true}).Preview;
            Click("Take");
            Check(((Button)win.FindName("UsePhoto")).Visibility==Visibility.Collapsed,
                "text-only mode keeps camera photos out of inference");
            Click("KeepPhoto");
            Check(chat.Prompt.Text=="What is this?" && Path.GetExtension(Current())==".jpg" &&
                files.Read(Current(),1024*1024)[0]==0xff,"camera save writes a JPEG and keeps the draft");
            chat.Prompt.Clear();
            foreach (var path in new[]{@"..\a.html",@"bad\..\a.html",@"a\b.exe",@"C:\a.html",@"a\b:stream.txt",@"a\CON.txt"}) {
                try { files.Resolve(path); throw new Exception("Unexpected path " + path); }
                catch (IOException) {}
            }
            Check(Computer.Parse("unmute speakers").Mute == false && Computer.Parse("mute").Mute == true &&
                Computer.Parse("Set the volume to 45%").Percent == 45 && Computer.Parse("volume up").Delta == 5 &&
                Computer.Parse("next song").Media == 11 && Computer.Parse("stop music").Media == 13 &&
                Computer.Parse("play").Media == 46 && Computer.Parse("Pause").Media == 47 &&
                Computer.Parse("open http://127.0.0.1:8123/").Address == "http://127.0.0.1:8123/" &&
                Computer.Parse("open example.org/Hello?x=1").Address == "https://example.org/Hello?x=1",
                "direct speaker, playback and browser commands");
            Check(new[]{"Explain how to unmute","play a game","volume 101%","open file:///c:/test","open javascript:alert(1)",
                "Open https://example.org\nthen open another page","open https://user:pass@example.org"}.All(s=>Computer.Parse(s)==null),
                "conversation and other protocols stay out of PC controls");

            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer)) {
                writer.Write(1); writer.Write(2); writer.Write("Old question"); writer.Write("Old answer");
                File.WriteAllBytes(prefs.HistoryPath,ProtectedData.Protect(buffer.ToArray(),null,DataProtectionScope.CurrentUser));
            }
            var store = new SavedChats(prefs.HistoryPath);
            var old = store.Load().Single();
            store.Save(new[]{old,original});
            var loaded = new SavedChats(prefs.HistoryPath).Load();
            Check(loaded[0][1].Text=="Old answer" && loaded[1][1].Creation==game && loaded[1][3].Creation==faster,
                "upgrade protected 0.4 chats and reopen creation links");
        } finally {
            win.Close();
            if (Directory.GetParent(dir).FullName == Path.GetFullPath("build") && Path.GetFileName(dir).StartsWith("creations-"))
                Directory.Delete(dir,true);
        }
    }

    static async Task CheckCalendarWithKeptFiles(ChatWindow chat,Creations files,Preferences prefs)
    {
        var history=chat.History;
        string calendar=history.Last().Creation;
        string folder=Path.GetDirectoryName(calendar);
        const string privateText="Only in the kept file.";
        string Keep(string extension) {
            var path=files.Save(folder,"Reference",extension,Encoding.UTF8.GetBytes(privateText));
            history.Add(new Turn("user","Keep a file in Creations."));
            history.Add(new Turn("assistant","I saved a copy. The file stays out of the model’s chat.") { Creation=path });
            return path;
        }
        bool Offline() => ((TextBlock)chat.Window.FindName("Privacy")).Text.StartsWith("Works offline");
        string note=Keep(".txt");
        File.SetLastWriteTimeUtc(files.Resolve(note),DateTime.UtcNow.AddMinutes(1));
        var reopened=new ChatWindow(prefs);
        try {
            reopened.Gallery();
            var list=((StackPanel)reopened.Window.FindName("Projects")).Children;
            var open=((DockPanel)list[0]).Children.OfType<Button>().Single(b=>Equals(b.Content,"Resume"));
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(reopened.History.Last().Creation==calendar && reopened.History.All(t=>!t.Text.Contains(privateText)),
                "without saved chats the gallery resumes the calendar and leaves the note out of chat");
        } finally { reopened.Window.Close(); }
        chat.Prompt.Text="Draft for later";
        chat.Gallery();
        var projects=((StackPanel)chat.Window.FindName("Projects")).Children;
        var other=(StackPanel)((Expander)projects[2]).Content;
        Check((string)((Button)projects[1]).ToolTip==calendar &&
            other.Children.OfType<Button>().Count(b=>(string)b.ToolTip==note)==1,
            "gallery keeps the calendar visible and lists the newer kept note once");
        var resume=((DockPanel)projects[0]).Children.OfType<Button>().Single(b=>Equals(b.Content,"Resume"));
        resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        File.SetLastWriteTimeUtc(files.Resolve(note),DateTime.UtcNow);
        Check(chat.History==history && chat.Prompt.Text=="Draft for later","resume after keeping a note preserves the calendar chat and draft");
        chat.Prompt.Text="Add a line to the note";
        Check(!Offline(),"ordinary document edits do not open the calendar");
        chat.Prompt.Text="Add piano on the 12th";
        Check(Offline(),"calendar follow-up after a kept note is marked offline");
        await chat.Send();
        var edited=Starter.Read(files,history.Last().Creation);
        Check(edited?.notes?[11]=="piano" && Starter.Read(files,calendar).notes==null &&
            File.ReadAllText(files.Resolve(note))==privateText && history.All(t=>!t.Text.Contains(privateText)),
            "calendar changes preserve the original and keep the note out of chat");
        Keep(".wav");
        chat.Prompt.Text="Next month";
        await chat.Send();
        Check(Starter.Read(files,history.Last().Creation)?.month==3,"kept media does not hide the calendar");
        var document=new Turn("assistant","A new checklist");
        history.Add(new Turn("user","Write a checklist"));
        history.Add(document);
        chat.SaveReply(document,".txt",false);
        chat.Prompt.Text="Add a line on the 12th";
        Check(document.Creation!=null && !Offline(),"a new document remains the active editing target");
        chat.Prompt.Clear();
    }
}
