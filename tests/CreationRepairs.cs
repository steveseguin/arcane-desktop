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
    static void WebEditTests()
    {
        const string source="<html>\r\n<script>\nlet count=0;\r</script>\r\n</html>";
        const string line="let count=1;";
        string Edits(params object[] edits) => Json.Write(new {edits});
        string Apply(string text) => WebEdits.Apply(source,text,out _);
        var valid=new {line=3,text=line};
        var commands=Edits(new {line=3,text=" let count=0;"},valid,valid);
        var revised=source.Replace("count=0","count=1");
        var scope=WebEdits.ScriptScope(source,"ReferenceError on line 3 while testing button 1.");
        Check(scope!=null && WebEdits.Numbered(source,scope)=="3: let count=0;\r" &&
            WebEdits.ScriptScope(source,"Line 3, column 44\nReferenceError")?.Contains(3)==true &&
            WebEdits.Apply(source,commands,out _,scope)==revised &&
            WebEdits.Apply(source,Edits(valid,new {line=1,text="<html lang=en>"}),out _,scope)==null &&
            WebEdits.Apply(source,Edits(new {line=3,text="</SCRIPT><p>Outside</p>"}),out _,scope)==null &&
            WebEdits.ScriptScope(source,"Change the background") == null &&
            WebEdits.ScriptScope(source,"ReferenceError on line 3. SyntaxError on line 9.") == null,
            "a localized script error narrows the request and rejects out-of-scope edits atomically");
        Check(WebEdits.Numbered(source)=="1: <html>\r\n2: <script>\n3: let count=0;\r4: </script>\r\n5: </html>" &&
            Apply(commands)==revised && Apply("```json\n"+commands+"\n```")==revised &&
            WebEdits.Diff(source,revised).StartsWith("Line 3"),"line edits deduplicate repeated lines and keep mixed line endings");
        Check(Apply(Edits(valid,new {line=3,text="different"}))==null &&
            Apply(Edits(valid,new {line=6,text="missing"}))==null &&
            Apply(Edits(valid,new {line=0,text="index"}))==null &&
            Apply(Edits(valid,new {line=1,text="a\nb"}))==null && Apply(Edits(new {line=3,text=" let count=0;"}))==null,
            "conflicting, out-of-range, multiline and empty proposals make no changes");
        Check(Apply(Edits(new {line=3,text="if (true) {"}))==null &&
            Apply(Edits(new {line=3,text="const label='}';"}))!=null &&
            Apply(Edits(new {line=3,text="/* unfinished"}))==null &&
            Apply(Edits(new {line=5,text="</body>"}))==null &&
            Apply(Edits(new {line=3,text="</script><script>"}))==null,
            "line edits check page and script boundaries, quoted braces and unmatched delimiters");
        Check(WebEdits.Apply("<html><script>\nif (count > 0) {\nCount--;\n}\n</script></html>",
            Edits(new {line=3,text="count--;},{"}),out _)==null &&
            WebEdits.Apply("<html><style>\nbody {\ncolor:red;\n}\n</style></html>",
                Edits(new {line=3,text="color:blue; [{"}),out _)==null,
            "a replacement statement cannot close and reopen its surrounding block");
        Check(Apply("{oops")==null && Apply(commands+" prose")==null && Apply("[]")==null &&
            Apply(Edits(new {line=3,text="```json"}))==null && Apply(Edits(new {line="3",text=line}))==null &&
            Apply(Edits(new {line=3,text=line,file="elsewhere"}))==null &&
            Apply(Edits(new {line=3,text=new string('a',4097)}))==null &&
            Apply(Edits(Enumerable.Repeat((object)valid,13).ToArray()))==null,
            "malformed, excessive or unrelated edit instructions are rejected as a batch");
        var opt=new Generation { Resume=true };
        var schema=WebEdits.Options(opt,true);
        Check(!schema.Resume && schema.Structured && Json.Str(Json.Read(schema.SchemaText),"type")=="object" &&
            !opt.Structured && opt.Resume && !WebEdits.Options(opt,false).Structured,
            "edit constraints are request-local and do not change chat settings");
    }

    static async Task RepairFlow()
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/repair-test-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest"){
            CreationsRoot=Path.Combine(dir,"files")
        };
        var files=new Creations(prefs.CreationsRoot);
        new SavedChats(prefs.HistoryPath).Save(new[]{new List<Turn>{new Turn("user","private"),new Turn("assistant","answer")}});
        var snapshot=File.ReadAllBytes(prefs.HistoryPath);
        var fixture=new Fixture();
        var chat=new ChatWindow(prefs);
        Button Find(string id) => CreationAction(chat,id);
        void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Click(string id) => Press(Find(id));
        var preview="";
        try {
            var server=new ArcaneServer("http://127.0.0.1:8001",fixture);
            await server.Connect(CancellationToken.None);
            chat.SwitchServer(server);
            const string broken="<html><button id=b>Go</button>\n<script>\nb.addEventListener(' click',()=>alert(1))\n</script></html>";
            fixture.Answer=broken;
            chat.Prompt.Text="Make a web app";
            await chat.Send();
            var messages=((StackPanel)chat.Window.FindName("Messages")).Children;
            var panel=(StackPanel)((Border)messages[messages.Count-1]).Child;
            var expand=panel.Children.OfType<Expander>().Single(b=>AutomationProperties.GetAutomationId(b)=="LocalFix");
            var body=(StackPanel)expand.Content;
            expand.IsExpanded=true;
            Snapshot(chat.Window,"repair-local",900,680);
            var accept=body.Children.OfType<WrapPanel>().Single().Children.OfType<Button>()
                .Single(b=>AutomationProperties.GetAutomationId(b)=="SaveLocalFix");
            Check(Find("CheckCreation")!=null && body.Children.OfType<TextBox>().Single().Text.Contains("Line 3") &&
                !Directory.Exists(files.Root) && fixture.Requests==1,"local fix shows a diff before a server draft is saved");
            string failedPath="";
            try { chat.OpenReview(broken,p=>{ failedPath=p; throw new IOException(); }); } catch (IOException) { }
            chat.OpenReview(broken,p=>preview=p);
            var wrapper=File.ReadAllText(preview);
            Check(!File.Exists(failedPath) && failedPath!="" && CreationPreview.Original(wrapper)==broken &&
                wrapper.Contains("data-arcane-review=\"true\"") && !Directory.Exists(files.Root),
                "temporary previews use a separate viewer and a failed launch leaves no file");
            Press(accept);
            Press(accept);
            var original=chat.History.Last();
            var file=files.Resolve(original.Creation);
            string first=File.ReadAllText(file);
            Check(Creations.Original(first)==broken.Replace("' click'","'click'") &&
                CreationPreview.ProjectId(wrapper)!=CreationPreview.ProjectId(first) &&
                chat.History.Count==4 && files.Recent().Count()==1 && fixture.Requests==1 &&
                snapshot.SequenceEqual(File.ReadAllBytes(prefs.HistoryPath)),"local repair is a single explicit save without contacting the server or persisting server chat");
            Click("EditCreationLines");
            var thread=chat.History;
            chat.SelectChat(new List<Turn>());
            chat.SelectChat(thread);
            chat.Prompt.Text+="Show two.";
            const string replacement="b.addEventListener('click',()=>alert(2))";
            fixture.Answer=Json.Write(new {edits=new[]{new {line=3,text=replacement}}});
            await chat.Send();
            var edited=chat.History.Last();
            Snapshot(chat.Window,"repair-proposed-top",900,680);
            ((ScrollViewer)chat.Window.FindName("Scroll")).ScrollToEnd();
            Snapshot(chat.Window,"repair-proposed",900,680);
            Check(edited.Creation==null && edited.Text==original.Text.Replace("alert(1)","alert(2)") &&
                fixture.Request.Contains("3: b.addEventListener") && fixture.Request.Contains("json_schema") &&
                !fixture.Request.Contains("data-arcane") && !fixture.Request.Contains("Make a web app") &&
                Find("CheckCreation")!=null && Find("DiscardRepair")!=null && Find("SaveCreation")!=null &&
                !chat.Options.Structured && files.Recent().Count()==1,"line request only sends numbered source and instructions, restores parked drafts and stages a full page");
            fixture.Answer="{bad replacement";
            Click("RetryAnswer");
            for (int i=0;i<300 && chat.Prompt.IsReadOnly;i++) await Task.Delay(10);
            Check(chat.History.Last()==edited && Find("SaveCreation")!=null,
                "retrying an edit keeps a usable proposal when the replacement is malformed");
            Click("EditCreationLines");
            fixture.Answer=Json.Write(new {edits=new[]{new {line=3,text=replacement.Replace("alert(2)","alert(5)")}}});
            await chat.Send();
            Check(fixture.Request.Contains("alert(2)") && !fixture.Request.Contains("alert(1)") &&
                chat.History.Last().Text.Contains("alert(5)") && files.Recent().Count()==1,
                "refine a proposal against its own source before saving any version");
            Click("DiscardRepair");
            Check(chat.History.Last()==edited && Find("SaveCreation")!=null && Find("DiscardRepair")!=null,
                "discarding a refinement returns to the preceding review");
            Click("SaveCreation");
            var revised=File.ReadAllText(files.Resolve(edited.Creation));
            Check(files.Recent().Count()==2 && CreationPreview.ProjectId(revised)==CreationPreview.ProjectId(first) &&
                Creations.Original(revised)==edited.Text && File.ReadAllText(file)==first,
                "saving reviewed edits preserves the project key and original version");
            Click("EditCreationLines");
            chat.Prompt.Text+="Use three.";
            fixture.Answer="{bad json";
            await chat.Send();
            Check(Find("SaveCreation")==null && Find("FullPageRepair")!=null && chat.History.Last().Notice.Contains("No file"),
                "invalid edits offer a full-page fallback without a file");
            int requests=fixture.Requests;
            Click("FullPageRepair");
            Check(chat.Prompt.Text.Contains("Use three.") && chat.History.Last()==edited && fixture.Requests==requests,
                "full-page fallback restores the last intact page and prepares a draft");
            fixture.Answer=edited.Text.Replace("alert(2)","alert(3)");
            await chat.Send();
            Check(fixture.Request.Contains("standalone HTML") && !fixture.Request.Contains("json_schema") &&
                Find("DiscardRepair")!=null && Find("CheckCreation")!=null,"full-page repairs support preview and discard without line constraints");
            Click("DiscardRepair");
            Check(chat.History.Last()==edited && files.Recent().Count()==2 && File.ReadAllText(file)==first,
                "discard rolls back only the proposed chat pair");
            Click("EditCreationLines");
            fixture.Answer=Json.Write(new {edits=new[]{new {line=3,text="b.onclick=()=>alert(4)"}}});
            fixture.LengthLimit=true;
            await chat.Send();
            Check(Find("SaveCreation")==null && Find("RetryFile")!=null && chat.History.Last().Notice.Contains("No file"),
                "a truncated edit never applies even when it looks complete");
            fixture.LengthLimit=false;
            Click("RetryFile");
            for (int i=0;i<300 && Find("SaveCreation")==null;i++) await Task.Delay(10);
            Check(chat.History.Last().Text==edited.Text.Replace(replacement,"b.onclick=()=>alert(4)") &&
                files.Recent().Count()==2 && Find("SaveCreation")!=null,"retry reuses the exact repair mode and original page");
            var intermediate=chat.History.Last();
            Click("FixCreation");
            fixture.Answer=intermediate.Text.Replace("alert(4)","alert(5)");
            await chat.Send();
            Click("SaveCreation");
            Check(intermediate.RepairMode==null && intermediate.Creation==null && files.Recent().Count()==3 &&
                Creations.Original(File.ReadAllText(files.Resolve(chat.History.Last().Creation)))==fixture.Answer,
                "saving a chain of proposals keeps only the chosen revision and retires intermediate reviews");
            chat.SwitchServer(null);
            var local=new SavedChats(Path.Combine(dir,"repair-history.dat"));
            var turns=new List<Turn>{
                new Turn("user","Make a page"),new Turn("assistant",original.Text){Creation=original.Creation},
                new Turn("user","Change the number"){RepairMode=ChatWindow.EditLines},
                new Turn("assistant",edited.Text){RepairMode=ChatWindow.EditLines,Building=true}
            };
            local.Save(new[]{turns});
            var restored=local.Load().Single();
            Check(restored.Count==4 && restored.Last().Text==edited.Text && restored.Last().Building &&
                restored[2].RepairMode==ChatWindow.EditLines && restored[3].RepairMode==ChatWindow.EditLines &&
                restored[3].CreationFormat==".html" && restored[3].Creation==null,"preserve pending review controls across a saved chat restart");
            turns.Last().Notice="Truncated";
            local.Save(new[]{turns});
            restored=local.Load().Single();
            Check(restored.Count==2 && restored.Last().Creation==original.Creation && restored.Last().Text==original.Text &&
                turns.Count==4,"a failed repair keeps the previous saved conversation and leaves live history intact");
            var compatible=new Fixture {SingleModel=true};
            using (var api=new ArcaneServer("https://api.openai.com/v1",compatible,compatible:true)) {
                await api.Connect(CancellationToken.None);
                string request=api.Request(new[]{new Turn("user","numbered page")},512,WebEdits.Options(new Generation(),true));
                Check(request.Contains("json_schema") && request.Contains("max_completion_tokens") &&
                    !request.Contains("enable_thinking") && !api.Caps.Json,
                    "line schemas work without a capability advertisement or vendor-specific thinking options on OpenAI");
            }
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
        Check(preview.Length>0 && !File.Exists(preview),"closing the window removes disposable browser previews");
    }
}
