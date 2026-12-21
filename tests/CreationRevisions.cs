using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    // Observe only the synthetic text sent to the model. Never serialize headers.
    sealed class RevisionTrace : DelegatingHandler
    {
        internal string[] Sent;
        internal int Calls;
        internal RevisionTrace() : base(new HttpClientHandler {
            AllowAutoRedirect=false, UseCookies=false, UseProxy=false
        }) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.Method==HttpMethod.Post) {
                var body=Json.Read(await request.Content.ReadAsStringAsync());
                Sent=((object[])Json.Get(body,"messages")).Select(m=>Json.Str(m,"content")).ToArray();
                Calls++;
            }
            return await base.SendAsync(request,token);
        }
    }

    // Opt in explicitly. One window, one conversation, no synthetic filler or model-specific fixes.
    static async Task RevisionBenchmark(string[] args)
    {
        var prompts=((object[])Json.Read(File.ReadAllText("tests/revision-prompts.json"))).Cast<string>().ToArray();
        int port=0, window=0, revisions=prompts.Length-1;
        bool local=args.Length==5;
        if (local) {
            if (!int.TryParse(args[2],out port) || port<1 || port>65535 ||
                !int.TryParse(args[3],out window) || window<512 ||
                !int.TryParse(args[4],out revisions) || revisions<1 || revisions>=prompts.Length)
                throw new ArgumentException("Expected loopback port, planning window and revision count.");
        } else if (args.Length!=2 || !Console.IsInputRedirected) {
            throw new ArgumentException("Supply --revision-benchmark MODEL and redirect the key on stdin, or append PORT WINDOW REVISIONS for loopback.");
        }
        string key=local ? null : Console.ReadLine()?.Trim();
        if (!local && string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Missing key on stdin.");
        var root=Directory.CreateDirectory(Path.GetFullPath("build/revisions-"+Guid.NewGuid().ToString("N"))).FullName;
        Console.WriteLine(root);
        var prefs=new Preferences(Path.Combine(root,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(root,"files")
        };
        var trace=new RevisionTrace();
        string endpoint=local ? "http://127.0.0.1:"+port : "https://api.openai.com/v1";
        using (var server=new ArcaneServer(endpoint,trace,compatible:true,key:key)) {
            await server.Connect(CancellationToken.None,args[1]);
            var chat=new ChatWindow(prefs);
            var files=new Creations(prefs.CreationsRoot);
            var saved=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            try {
                chat.SwitchServer(server);
                if (local && server.Caps.Context==0) chat.ServerContext=window;
                File.WriteAllText(Path.Combine(root,"run.json"),Json.Write(new {
                    model=server.Model,local,reported=server.Caps.Context,estimate=chat.ServerContext,
                    automatic=prefs.AutoCompact,prompts=prompts.Take(revisions+1).ToArray()
                }));
                void VerifyFiles() {
                    if (files.Recent(true).Count()!=saved.Count ||
                        saved.Any(pair=>!pair.Value.SequenceEqual(File.ReadAllBytes(files.Resolve(pair.Key)))))
                        throw new IOException("Unexpected save or change to a previous version.");
                }
                for (int n=0;n<=revisions;n++) {
                    var previous=chat.History.LastOrDefault(t=>t.Creation!=null);
                    chat.ChooseFormat(".html");
                    chat.Prompt.Text=prompts[n];
                    int calls=trace.Calls;
                    var watch=Stopwatch.StartNew();
                    await chat.Send();
                    if (chat.History.Count!=2*(n+1) || chat.Prompt.Text.Length!=0)
                        throw new IOException("No complete turn at revision "+n+". Check model access and connection.");
                    VerifyFiles();
                    var first=chat.History.Last();
                    int firstInput=server.Caps.PromptTokens;
                    var retry=CreationAction(chat,"RetryFile");
                    if (retry!=null && first.FileRetryLimit>0) {
                        retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        while (chat.Prompt.IsReadOnly && watch.Elapsed.TotalMinutes<12) await Task.Delay(100);
                        if (chat.Prompt.IsReadOnly || chat.History.Last()==first) throw new IOException("Retry failed at "+n);
                        VerifyFiles();
                    }
                    var answer=chat.History.Last();
                    var save=CreationAction(chat,"SaveCreation");
                    if (save!=null) save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    string file=answer.Creation;
                    var status=file==null ? (answer.HitReplyLimit!=0 ? "cutoff" : "unsaved") :
                        saved.ContainsKey(file) ? "unchanged" : "saved";
                    if (status=="saved") {
                        var bytes=File.ReadAllBytes(files.Resolve(file));
                        if (Path.GetExtension(file)!=".html" || (previous!=null &&
                            Path.GetDirectoryName(previous.Creation)!=Path.GetDirectoryName(file)) ||
                            Creations.Original(File.ReadAllText(files.Resolve(file)))!=Creations.Source(answer.Text,".html"))
                            throw new IOException("Unexpected saved page at revision "+n);
                        saved.Add(file,bytes);
                    }
                    VerifyFiles();
                    var record=new {
                        n,status,file,seconds=Math.Round(watch.Elapsed.TotalSeconds,2),calls=trace.Calls-calls,
                        firstInput,firstOutput=first.OutputTokens,retried=first!=answer,
                        input=server.Caps.PromptTokens,output=answer.OutputTokens,budget=answer.ReplyBudget,
                        shortened=answer.ShortenedExchanges,history=chat.History.Count,sent=trace.Sent.Length,
                        prior=previous==null || trace.Sent.Contains(previous.Text),
                        dispatch=trace.Sent.Any(t=>t.Contains("WREN-482")),farm=trace.Sent.Any(t=>t.Contains("Alder Ridge"))
                    };
                    File.WriteAllText(Path.Combine(root,n.ToString("00")+".json"),Json.Write(record));
                    Console.WriteLine(Json.Write(record));
                    if (saved.Count==0) throw new IOException("No initial version.");
                }
            } finally { chat.Window.Close(); }
        }
    }
}
