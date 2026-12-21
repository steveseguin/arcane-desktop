using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    // Explicit live benchmark only. No local profiles, engine, or user prompts.
    // The bearer key is read from redirected stdin and only used with OpenAI.
    static async Task CreationBenchmark(string[] args)
    {
        if (args.Length<2 || !Regex.IsMatch(args[1],@"^[a-zA-Z0-9._-]+$") || !Console.IsInputRedirected)
            throw new ArgumentException("Supply --creation-benchmark MODEL [case IDs] and redirect the API key on stdin.");
        string key=Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("Missing key on stdin.");
        var cases=(object[])Json.Read(File.ReadAllText("tests/creation-cases.json"));
        var ids=cases.Select(t=>Json.Str(t,"id")).ToArray();
        if (ids.Any(id=>id==null || !Regex.IsMatch(id,@"^[0-9]{2}-[a-z]+$")) ||
            ids.Distinct().Count()!=ids.Length || args.Skip(2).Except(ids).Any())
            throw new ArgumentException("Expected distinct project IDs from tests/creation-cases.json.");
        var selected=cases.Where(c=>args.Length==2 || args.Skip(2).Contains(Json.Str(c,"id"))).ToArray();
        var root=Directory.CreateDirectory(Path.GetFullPath("build/creation-benchmark-"+Guid.NewGuid().ToString("N"))).FullName;
        Console.WriteLine(root);
        File.WriteAllText(Path.Combine(root,"cases.json"),Json.Write(new {model=args[1],cases=selected}));
        // Use independent chats in each window. Never retry connection or API errors.
        async Task Lane(IEnumerable<object> group)
        {
            foreach (var item in group) {
                using (var server=new ArcaneServer("https://api.openai.com/v1",compatible:true,key:key)) {
                    try { await server.Connect(CancellationToken.None,args[1]); }
                    catch (Exception) { throw new IOException("Could not connect to the selected OpenAI model."); }
                    await Project(server,item);
                }
            }
        }
        async Task Project(ArcaneServer server,object item)
        {
            var id=Json.Str(item,"id");
            var dir=Directory.CreateDirectory(Path.Combine(root,id)).FullName;
            var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
                CreationsRoot=Path.Combine(dir,"files")
            };
            var chat=new ChatWindow(prefs);
            var files=new Creations(prefs.CreationsRoot);
            var ext=Json.Str(item,"format");
            var auto=Creations.Intent(Json.Str(item,"prompt"),null);
            async Task<bool> Send(string stage,string prompt)
            {
                var old=chat.History.LastOrDefault()?.Creation;
                var stamp=old==null ? null : File.ReadAllBytes(files.Resolve(old));
                var before=files.Recent(true).Count();
                var watch=Stopwatch.StartNew();
                chat.Prompt.Text=prompt;
                await chat.Send();
                var answer=chat.History.LastOrDefault();
                if (answer==null || answer.Role!="assistant" || chat.Prompt.Text.Length>0)
                    throw new IOException("No reply for "+id+" "+stage+". Check connection, model access and quota.");
                if (files.Recent(true).Count()!=before) throw new IOException("File saved before review.");
                var firstLimit=answer.HitReplyLimit;
                var firstBudget=answer.ReplyBudget;
                var firstOutput=answer.OutputTokens;
                var retry=CreationAction(chat,"RetryFile");
                if (retry!=null) {
                    retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    while (chat.Prompt.IsReadOnly && watch.Elapsed.TotalMinutes<12) await Task.Delay(100);
                    if (chat.Prompt.IsReadOnly || chat.History.Last()==answer) throw new IOException("Retry failed for "+id);
                    answer=chat.History.Last();
                }
                watch.Stop();
                if (files.Recent(true).Count()!=before) throw new IOException("File saved before review.");
                var save=CreationAction(chat,"SaveCreation");
                if (save!=null) save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string file=answer.Creation;
                var status=answer.CreationFormat!=ext ? "routing" : answer.HitReplyLimit!=0 ? "cutoff" :
                    save==null ? "incomplete" : file==null ? "save failed" : old==file ? "unchanged" : "saved";
                if (file!=null && status=="saved") {
                    var source=File.ReadAllText(files.Resolve(file));
                    if (ext==".html") source=Creations.Original(source);
                    if (Path.GetExtension(file)!=ext || source!=Creations.Source(answer.Text,ext))
                        throw new IOException("Saved source differs for "+id);
                    if (old!=null && (Path.GetDirectoryName(old)!=Path.GetDirectoryName(file) ||
                        !stamp.SequenceEqual(File.ReadAllBytes(files.Resolve(old))))) throw new IOException("Revision lost original for "+id);
                }
                File.WriteAllText(Path.Combine(dir,stage+".json"),Json.Write(new {
                    id,stage,status,file,auto,firstLimit,retried=retry!=null,seconds=watch.Elapsed.TotalSeconds,
                    firstBudget,firstOutput,budget=answer.ReplyBudget,output=answer.OutputTokens,
                    promptTokens=server.Caps.PromptTokens,metrics=answer.Metrics,characters=answer.Text.Length
                }));
                Console.WriteLine(id+" "+stage+" "+status+(retry==null ? "" : " after retry")+" "+(int)watch.Elapsed.TotalSeconds+"s");
                return status=="saved";
            }
            try {
                chat.SwitchServer(server);
                if (auto!=ext) chat.ChooseFormat(ext);
                if (!await Send("first",Json.Str(item,"prompt"))) return;
                if (ext==".html")
                    CreationAction(chat,"FixCreation").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Send("revision",chat.Prompt.Text+Json.Str(item,"change"));
            } finally {
                chat.Window.Close();
            }
        }
        await Task.WhenAll(selected.GroupBy(g=>Array.IndexOf(cases,g)%3).Select(Lane));
    }
}
