using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    const string Brief="The launch phrase is meadow-773. Remember to use metric units.";
    static List<Turn> LongChat()
    {
        var turns=new List<Turn> {new Turn("user",Brief),new Turn("assistant","Understood.")};
        for (int i=1;i<=60;i++) {
            string detail=i==12 ? "The parcel belongs at orchard gate 679." : "Sample inventory entry "+i+".";
            turns.Add(new Turn("user",detail));
            turns.Add(new Turn("assistant","Counted "+i+" cartons. "+string.Concat(Enumerable.Repeat("Box of pencils. ",20))));
        }
        return turns;
    }

    static async Task CheckChatContext()
    {
        var opt=new Generation {SystemPrompt="Use metric units."};
        var picture=TestImage(new Features { Images=true });
        var visual=new[] { new Turn("user","What color?"), new Turn("assistant","Red"),
                           new Turn("user","Translate that color into French.") };
        visual[0].Files.Add(picture);
        var smallContext=new ChatContext(1024);
        Check(smallContext.Prepare(visual,256,opt,imageTokens:f=>f==picture ? (int?)80 : null).Count==3 &&
            smallContext.Shortened==0, "retain a measured small picture for a local follow-up");
        Check(smallContext.Prepare(visual,256,opt).Count==1 &&
            smallContext.Prepare(visual,256,opt,imageTokens:f=>null).Count==1 &&
            smallContext.Prepare(visual,256,opt,imageTokens:f=>950).Count==1,
            "unknown and oversized pictures still use conservative compaction");
        var turns=LongChat();
        var last=new Turn("user","Which gate is the parcel going to?");
        turns.Add(last);
        var full=turns.ToArray();
        var context=new ChatContext(2048);
        var view=context.Prepare(turns,512,opt);
        bool Has(string text) => view.Any(t=>t.Text.Contains(text));
        Check(view.Count<turns.Count && context.Shortened>0 && view.Last()==last && Has(Brief) &&
            Has("orchard gate 679") && Has("entry 60.") && !Has("entry 38.") &&
            turns.SequenceEqual(full) && turns.First().Text==Brief,"compaction recalls early preferences, a relevant detail and recent turns without changing history");
        Check(new ChatContext(32768).Prepare(turns,512,opt)==turns &&
            context.Prepare(turns,512,new Generation{Input="Raw prompt"})==turns,"short and raw requests keep their original inputs");

        var brief="Build the page. "+new string('a',370)+" Dispatch code WREN-482. Preserve the original instructions.";
        var revisions=new[] {
            new Turn("user",brief),new Turn("assistant","<html>"+new string('b',12000)+"</html>"){Creation=@"work\first.html"},
            new Turn("user","Add a button"),new Turn("assistant","<html>Latest page</html>"){Creation=@"work\second.html"},
            new Turn("user","Set the footer")
        };
        var edit=new ChatContext(2048,".html");
        view=edit.Prepare(revisions,512,opt);
        Check(Has(brief) && view.Contains(revisions[3]) && !view.Contains(revisions[1]) &&
            revisions[0].Text==brief && edit.Shortened==1,"use spare context for complete earlier instructions without restoring old pages");
        revisions[0]=new Turn("user","Add the page. "+new string('a',8000)+" Dispatch code WREN-482.");
        revisions[4]=new Turn("user","Add the dispatch code to the page.");
        view=edit.Prepare(revisions,512,opt);
        Check(Has("WREN-482") && view.First().Text.Length<400 && view.Contains(revisions[3]),
            "a short common word does not hide a matching detail near the end of a long request");

        // A worker can tokenize differently from the remote estimate.
        int measures=0;
        view=context.Prepare(turns,512,opt,items=>{measures++;return items.Count*310;});
        Check(measures>=2 && view.Count*310<=1536 && view.Last()==last,"verify the compacted local prompt before prefill");
        var tool=new Turn("assistant",""); tool.Calls.Add(new ToolCall{Id="call",Name="lookup"});
        turns.Add(tool);
        turns.Add(new Turn("tool","return value"){ToolId="call"});
        view=context.Prepare(turns,512,opt);
        Check(view.Skip(view.Count-3).SequenceEqual(turns.Skip(turns.Count-3)) && view.Count<turns.Count,
            "the latest tool request and result remain together");
        turns.Add(new Turn("assistant","Finished"));
        turns.Add(new Turn("user","Next step"));
        view=new ChatContext(160).Prepare(turns,64,opt);
        Check(!view.Any(t=>t.Role=="tool" || t.Calls.Count>0) && view.Last()==turns.Last(),"old tool exchanges are omitted as a unit");

        var old=new Turn("assistant","<html>previous</html>"){Creation=@"project\previous.html"};
        var source=new Turn("assistant","<html>"+new string('z',1800)+"</html>"){Creation=@"project\latest.html"};
        turns.InsertRange(4,new[] {new Turn("user","Create a page"),old,new Turn("user","Add a photo"),source});
        var project=new ChatContext(1024,".html");
        view=project.Prepare(turns,4096,opt);
        Check(view.Contains(source) && !Has("previous</html>") && view.Last()==turns.Last() && source.Text.Length==1813,
            "large edits preserve the latest complete source even when it exceeds the compaction target");
        var enormous=new Turn("user",new string('x',20000));
        turns.Add(enormous);
        view=project.Prepare(turns,512,opt);
        Check(view.Last()==enormous && view.Contains(source),"an oversized edit is never silently clipped");

        var document=new Turn("assistant","The original draft."){Creation=@"draft\original.txt"};
        var notes=new[] {
            new Turn("user","Write a document"),document,
            new Turn("user","Keep a file in Creations."),new Turn("assistant","Saved a copy."){Creation=@"draft\other.txt"},
            new Turn("user","Save my edits to original."),new Turn("assistant",ChatWindow.DocumentEditReceipt){Creation=@"draft\edited.txt"},
            new Turn("user","Write another document"),new Turn("assistant","I cannot do that."){CreationFormat=".txt",FileStatus="No document was saved."},
            new Turn("user","Revise the draft")
        };
        view=new ChatContext(128,".txt").Prepare(notes,64,opt);
        Check(view.Contains(document) && view.Last()==notes.Last() && view.Count==3,
            "imports, editor receipts and refused drafts cannot displace the latest source present in chat");

        // The real Worker talks to the test tokenizer over the same pipe as the
        // engine. No physical GPU or local model is loaded.
        string exe=typeof(Smoke).Assembly.Location;
        using (var worker=new Worker(exe,exe,0,512)) {
            await Task.Run(worker.Load);
            var local=new ChatContext(worker.Caps.Context);
            string answer="";
            bool overflow=false;
            try { await Task.Run(()=>worker.Generate(full,128,t=>answer+=t)); }
            catch (ContextFullException) { overflow=true; }
            await Task.Run(()=>worker.Generate(full,128,t=>answer+=t,compact:local));
            Check(overflow && answer=="A" && local.Shortened>0 && worker.Caps.PromptTokens<=384,
                "the same overflowing local chat completes with automatic compaction");
        }

        var fixture=new Fixture();
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        try {
            var server=new ArcaneServer("http://127.0.0.1:8001",fixture);
            await server.Connect(CancellationToken.None);
            chat.SwitchServer(server);
            chat.Options.SystemPrompt="Preserve the system instruction.";
            var conversation=LongChat();
            chat.SelectChat(conversation);
            async Task Ask(string prompt) { chat.Prompt.Text=prompt; await chat.Send(); }
            bool Sent(string text) => ((object[])Json.Get(Json.Read(fixture.Request),"messages"))
                .Any(m=>Json.Str(m,"content")==text);
            await Ask(last.Text);
            Check(fixture.Request.Contains("Preserve the system instruction.") && fixture.Request.Contains("orchard gate 679") &&
                !fixture.Request.Contains("entry 38.") && conversation.Count==124 && conversation.Last().Notice==null &&
                conversation.Last().ShortenedExchanges>0 && fixture.Requests==1,"Desktop sends one compact prompt and keeps the full transcript");
            server.Keeper=true;
            await Ask("Keep everything");
            Check(fixture.Request.Contains("entry 38.") && fixture.Session!=null && conversation.Last().ShortenedExchanges==0,
                "ctxkeeper receives the full transcript and session");
            server.Keeper=false;
            server.Caps.Context=0;
            chat.ServerContext=32768;
            fixture.RejectContext=fixture.Requests+1;
            await Ask("Recover the latest request");
            Check(fixture.Requests==4 && fixture.Request.Contains("Recover the latest request") && fixture.Request.Contains(Brief) &&
                !fixture.Request.Contains("entry 38.") && conversation.Count==128 && conversation.Last().ShortenedExchanges>0,
                "explicit context rejection retries once with a shorter prompt and no duplicate messages");
            fixture.RejectContext=100;
            await Ask("Please restore my draft");
            Check(fixture.Requests==6 && chat.Prompt.Text=="Please restore my draft" && conversation.Count==128,
                "a second rejection restores the draft and leaves the conversation alone");
            fixture.RejectContext=0;
            fixture.Refuse=true;
            await Ask("Service unavailable");
            Check(fixture.Requests==7 && conversation.Count==128,"other server failures never cause a context retry");
            fixture.Refuse=false;
            fixture.Incomplete=true;
            await Ask("Unfinished stream");
            Check(fixture.Requests==8 && conversation.Last().Notice!=null,"an interrupted stream is never automatically retried");
            fixture.Incomplete=false;
            chat.ServerContext=2048;
            fixture.Answer="<html>revised</html>";
            chat.SelectChat(turns.Take(turns.Count-1).ToList());
            chat.ChooseFormat(".html");
            await Ask("Make the background green");
            Check(Sent(source.Text) && !Sent(old.Text) &&
                CreationAction(chat,"SaveCreation")!=null && chat.History.Last().ShortenedExchanges>0,
                "server revisions retain the full project and still require review before saving");
            prefs.AutoCompact=false;
            chat.SelectChat(LongChat());
            int before=fixture.Requests;
            fixture.RejectContext=before+1;
            await Ask("No automatic changes");
            Check(fixture.Requests==before+1 && fixture.Request.Contains("entry 38.") && chat.Prompt.Text=="No automatic changes",
                "opting out preserves the full request and does not retry a rejected chat");

            prefs.AutoCompact=true;
            server.CanResume=true;
            chat.Options.Resume=true;
            var multimedia=LongChat();
            multimedia[30].Files.Add(TestImage(new Features {Images=true}));
            chat.SelectChat(multimedia);
            await Ask("Back to the parcel.");
            Check(fixture.Checkpoint==null && !fixture.Request.Contains("image_url") && chat.History.Last().ShortenedExchanges>0,
                "dropping an older image cannot make a chat eligible for disk checkpoints");
            chat.SelectChat(new List<Turn> {new Turn("user","Update the file"),source});
            chat.ChooseFormat(".html");
            before=fixture.Requests;
            fixture.RejectContext=before+1;
            await Ask("Add a header");
            Check(fixture.Requests==before+1 && Sent(source.Text) &&
                chat.Prompt.Text=="Add a header" && chat.History.Last()==source,
                "if only the required project and edit remain a rejection preserves both without repeating the request");
        } finally { chat.Window.Close(); }
    }

    // Explicit opt-in. Synthetic messages only. Use a small planning window to
    // exercise both recall and a file revision without filling a hosted model.
    static async Task LiveContext(string model)
    {
        if (!Console.IsInputRedirected) throw new ArgumentException("Redirect the key on stdin.");
        string key=Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("Missing key.");
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/context-"+Guid.NewGuid().ToString("N"))).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(dir,"files")
        };
        using (var server=new ArcaneServer("https://api.openai.com/v1",compatible:true,key:key)) {
            await server.Connect(CancellationToken.None,model);
            var chat=new ChatWindow(prefs);
            try {
                chat.SwitchServer(server);
                server.Caps.Context=0;
                chat.ServerContext=4096;
                var history=LongChat();
                chat.SelectChat(history);
                chat.Prompt.Text="What is the launch phrase, and where should the parcel go? Answer in one line.";
                await chat.Send();
                var reply=history.Last();
                Check(reply.ShortenedExchanges>0 && reply.Text.Contains("meadow-773") && reply.Text.Contains("679") &&
                    history.Count==124,"long chat recalled both facts, "+server.Caps.PromptTokens+" prompt tokens");
                const string source="<html><title>Counter</title><h1>Marigold 471</h1><output id=score>0</output>"+
                    "<button onclick=\"score.value=+score.value+1\">Add</button></html>";
                var file=new Creations(prefs.CreationsRoot).SaveAnswer(null,source,".html");
                history=LongChat();
                history.InsertRange(6,new[] {new Turn("user","Make a counter page with a unique heading and an Add button."),
                    new Turn("assistant",source){Creation=file}});
                chat.SelectChat(history);
                chat.ChooseFormat(".html");
                chat.Prompt.Text="Add a Subtract button to my counter. Keep the exact heading, Add button and initial score.";
                await chat.Send();
                reply=history.Last();
                var save=CreationAction(chat,"SaveCreation");
                Check(reply.ShortenedExchanges>0 && save!=null && reply.Text.Contains("Marigold 471") && reply.Text.Contains("Subtract"),
                    "long revision retained the exact heading, "+server.Caps.PromptTokens+" prompt tokens");
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(reply.Creation!=null && reply.Creation!=file,"reviewed revision saved separately");
                Console.WriteLine(new Creations(prefs.CreationsRoot).Resolve(reply.Creation));
            } finally { chat.Window.Close(); }
        }
    }
}
