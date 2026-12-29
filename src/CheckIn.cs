using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // A progress question never acquires a chat slot or becomes a prompt.
    internal sealed class CheckIn
    {
        internal sealed class Project
        {
            internal string Id,Name,Last,PickerHint;
            internal int Replies,Sources;
            internal bool Draft;
            internal DateTime Saved;
            public override string ToString() => Name+PickerHint;
        }

        internal Project[] Projects=Array.Empty<Project>();
        internal bool Missing;
        internal object Remote;
        internal string Problem;
        internal DateTime Checked;
        const RegexOptions Match=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        internal static string Clean(string text) => Regex.Replace((text ?? "").Replace('’','\''),@"\s+"," ").Trim().TrimEnd('.','?','!','。','？','！').Trim();
        internal static bool Command(string text) => Regex.IsMatch(text ?? "",@"^\s*/btw(?:\s|$)",Match);
        static string Query(string text) => Regex.Replace(Clean(text),
            @"^(?:(?:/btw|hey arcane|arcane|by the way|(?:slash )?b[. ]*t[. ]*w\.?|please)(?:[, :]+|$)){1,3}","",Match);
        internal static bool Quiet(string text) => Regex.IsMatch(Query(text),
            @"^(stop|stop (?:reading|speaking|talking)|quiet|hold on|wait|hang on|pause|mute(?: the)? reply|pause audio|give me a second|one moment)(?:,? please)?$",Match);
        internal static bool End(string text) => Regex.IsMatch(Query(text),
            @"^(?:stop listening|(?:end|stop|close) voice (?:chat|mode))$",Match);
        internal static bool Switch(string text) => Regex.IsMatch(Query(text),
            @"^(?:switch (?:projects? )?to|open project) .+$",Match);

        // Match only standalone local controls. "Stop the server" is still a question for chat.
        const string General=@"^(?:status(?: update)?|progress(?: report| update)?|what(?:'?s| is) (?:the )?(?:status|progress|running)|how(?:'?s| is) it going|how are (?:things|we doing|my projects doing)|are you still working|what are you (?:doing|working on)|any (?:news|updates|progress)|how(?:'?s| is) (?:the )?(?:work|project) going|what(?:'?s| is) happening)(?: right now)?$";
        const string Named=@"^(?:(?:(?:what(?:'?s| is) the )?(?:status|progress) (?:on|for|of)|any (?:updates|progress) (?:on|for)|switch (?:projects? )?to|open project) (.+)|how(?:'?s| is) (.+) doing)$";
        internal static bool ListProjects(string text) => Regex.IsMatch(Query(text),
            @"^(?:show|list)(?: me)?(?: my| all| all my)? projects?(?:,? please)?$",Match);
        internal static bool Needs(string text) => Regex.IsMatch(Query(text),
            @"^(?:what needs (?:me|my attention)|needs (?:me|you|my attention))(?: right now)?$",Match);
        internal static bool Aside(string text)
        {
            if (Command(text) || Regex.IsMatch(Clean(text),@"^slash b[. ]*t[. ]*w\.?(?:[, :]+|$)",Match)) return true;
            string query=Query(text);
            return Needs(text) || ListProjects(text) || Regex.IsMatch(query,General,Match) || Regex.IsMatch(query,Named,Match);
        }
        internal static string Topic(string query)
        {
            string s=Query(query);
            var found=Regex.Match(s,Named,Match);
            if (found.Success) return Clean(found.Groups[1].Value+found.Groups[2].Value);
            return Needs(query) || ListProjects(query) || Regex.IsMatch(s,General,Match) ? "" : s;
        }

        internal static CheckIn Read(ProjectStore store,CancellationToken token,Project[] previous=null)
        {
            var result=new CheckIn();
            var list=new List<Project>();
            var cached=previous?.ToDictionary(p=>p.Id);
            try {
                foreach (var id in store.Ids()) {
                    token.ThrowIfCancellationRequested();
                    try {
                        DateTime saved=File.GetLastWriteTimeUtc(store.FileFor(id));
                        if (cached!=null && cached.TryGetValue(id,out var row) && row.Saved==saved) {
                            list.Add(row);
                            continue;
                        }
                        var p=store.Load(id);
                        string last=p.Messages.Count>=2 ? Clean(p.Messages[p.Messages.Count-1].Text) : "";
                        list.Add(new Project {Id=id,Name=p.Name,Sources=p.Sources.Count(x=>x.Selected),
                            Replies=p.Messages.Count/2,Draft=!string.IsNullOrWhiteSpace(p.Draft),
                            Last=last.Length<=220 ? last : last.Substring(0,217)+"…",
                            Saved=saved});
                    } catch (Exception) when (!token.IsCancellationRequested) { result.Missing=true; }
                }
            } catch (Exception) when (!token.IsCancellationRequested) { result.Missing=true; }
            result.Projects=list.ToArray();
            return result;
        }

        internal IEnumerable<Project> Matches(string query)
        {
            var topic=Topic(query);
            if (topic.Length==0) return Enumerable.Empty<Project>();
            return Projects.Where(p=>string.Equals(Clean(p.Name),topic,StringComparison.OrdinalIgnoreCase));
        }

        internal Project Find(string query)
        {
            var candidates=Matches(query).Take(2).ToArray();
            return candidates.Length==1 ? candidates[0] : null;
        }
        object[] Rows(string key) => Json.Get(Remote,key) as object[] ?? Array.Empty<object>();
        static bool Incoming(object job) => Json.Flag(job,"incoming") && !Json.Flag(job,"ended");
        internal int NeedCount => Rows("jobs").Count(Incoming);

        internal string[] Jobs(string project=null,bool needs=false)
        {
            var pairs=Rows("pairs");
            return Rows("jobs").Where(j=>(project==null || Json.Str(j,"localProject")==project) &&
                (!needs || Incoming(j)))
                .OrderBy(j=>Json.Flag(j,"ended")).ThenByDescending(j=>Json.Flag(j,"incoming")).Select(j=>{
                    var pair=pairs.FirstOrDefault(p=>Json.Str(p,"id")==Json.Str(j,"pair"));
                    var name=Json.Str(pair,"label");
                    if (string.IsNullOrWhiteSpace(name)) name=Json.Str(j,"peer");
                    bool incoming=Json.Flag(j,"incoming");
                    string status=Json.Str(j,"status");
                    var projectName=Projects.FirstOrDefault(p=>p.Id==Json.Str(j,"localProject"))?.Name;
                    bool offline=!Json.Flag(Remote,"connected") || !Json.Flag(pair,"online");
                    string role=Json.Str(j,"role");
                    return (projectName==null || project!=null ? "" : projectName+" · ")+(incoming ? "From " : "To ")+name+
                        (string.IsNullOrEmpty(role) ? "" : " · "+role)+" · "+
                        (offline ? "offline, last known · " : "")+ChatWindow.WorkStatus(status,incoming,false);
                }).ToArray();
        }

        internal string Answer(string query,string current,bool brief=false,string focus=null)
        {
            var p=focus==null ? Find(query) : Projects.FirstOrDefault(x=>x.Id==focus);
            if (p==null && Topic(query)!="") return Matches(query).Any() ?
                "Several projects match. Choose one from the project picker." :
                "No project matches. Say “list projects” or use the project picker.";
            if (ListProjects(query))
                return Projects.Length==0 ? "No saved projects." : "Projects include "+string.Join(", ",Projects.Take(brief ? 5 : 20).Select(x=>x.Name))+".";
            bool needs=Needs(query);
            var jobs=Jobs(p?.Id,needs);
            var lines=new List<string>();
            if (p!=null) {
                lines.Add(p.Name+" · "+p.Replies+(p.Replies==1 ? " saved reply" : " saved replies")+" · "+
                    p.Sources+(p.Sources==1 ? " source" : " sources")+(p.Draft ? " · draft" : "")+
                    (brief ? "." : " · saved "+p.Saved.ToLocalTime().ToString("g")));
                if (!brief && !string.IsNullOrEmpty(p.Last)) lines.Add("Last saved reply · "+p.Last);
            } else if (!needs && !string.IsNullOrEmpty(current)) lines.Add(current);
            if (Problem!=null) lines.Add(Problem);
            else if (jobs.Length==0) {
                if (Remote!=null && !Json.Flag(Remote,"connected")) lines.Add("Offline. Last known mailbox status.");
                lines.Add(needs ? "No open incoming requests." : "No paired tasks here.");
            }
            else {
                int limit=brief ? 3 : 30;
                if (needs && !brief) lines.Add("Open Paired work to respond to these requests.");
                lines.AddRange(jobs.Take(limit));
                if (jobs.Length>limit) lines.Add((jobs.Length-limit)+" more in Paired work.");
            }
            if (Missing) lines.Add("Some local projects couldn’t be read.");
            return string.Join(brief ? "  " : "\n",lines);
        }
    }

    internal sealed partial class ChatWindow
    {
        internal async Task ReadPairedStatus(CheckIn check,IPairedInbox inbox,CancellationToken token)
        {
            using (var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(4000);
                try {
                    if (inbox==null) {
                        var path=Path.ChangeExtension(settings.ServicePath,".agents");
                        if (!File.Exists(path)) { check.Problem="No paired connection configured."; return; }
                        var savedInbox=new AgentInbox(path);
                        savedInbox.Configure(savedInbox.Node,savedInbox.Adapter,savedInbox.Folder);
                        await savedInbox.Sync(Array.Empty<string>(),null,limit.Token,remember:false).ConfigureAwait(false);
                        inbox=savedInbox;
                    }
                    var view=await inbox.Work(new ObserveWork(),limit.Token).ConfigureAwait(false);
                    limit.Token.ThrowIfCancellationRequested();
                    check.Remote=view;
                    check.Checked=DateTime.Now;
                    check.Problem=null;
                } catch (Exception) {
                    token.ThrowIfCancellationRequested();
                    check.Problem="Paired status unavailable. Reconnect or try again.";
                }
            }
        }

        string HereStatus()
        {
            var name=workspace?.Name ?? "This chat";
            if (Busy) {
                var turn=History.LastOrDefault();
                return name+(turn?.Role=="assistant" && turn.Text.Length>0 ?
                    " is replying. "+turn.Text.Length+" characters so far." : " is working.");
            }
            return name+" is idle. "+History.Count(t=>t.Role=="assistant")+" replies.";
        }

        // Paired sessions and local progress never use an external speech endpoint.
        string LocalVoice => services.Voice==Speech.Native ? Speech.Auto : services.Voice;
        bool LocalPiper => speech.Piper.Ready && (LocalVoice==Speech.Auto || LocalVoice==Speech.Neural);

        // Keep the microphone live during the local aside too. The audio token
        // has no connection to generation or to any durable task.
        async Task<string> ReadAside(string summary,Action<string> display,CancellationToken token,DuplexAudio duplex,VoiceInput input=null)
        {
            using (var speaking=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                var audio=speaking.Token;
                var output=Task.Run(()=>{
                    try { SpeakNow(summary,LocalVoice,"",audio,duplex); }
                    catch (Exception) { } // The on-screen answer remains available.
                    finally { speaking.Cancel(); }
                });
                async Task<string> Listen(CancellationToken micToken) {
                    bool active=true;
                    var transcript=MicrophoneTranscript(services.EnglishVoice,micToken,text=>
                        Window.Dispatcher.BeginInvoke(new Action(()=>{
                            if (active && !micToken.IsCancellationRequested) display(text);
                        })),warm:true);
                    input?.Track(transcript);
                    try {
                        return await Microphone.Listen(micToken,_=>{},false,transcript,()=>speaking.Cancel(),null,audio,duplex);
                    } finally { active=false; }
                }
                try {
                    return await (input==null ? Listen(token) : input.Read(token,Listen));
                } finally {
                    speaking.Cancel();
                    await output;
                }
            }
        }

        async Task<string> QuickStatus(string query,IPairedInbox inbox,CancellationToken token)
        {
            var check=await Task.Run(()=>CheckIn.Read(projectStore,token),token);
            if (!CheckIn.ListProjects(query))
                await Task.Run(()=>ReadPairedStatus(check,inbox,token),token);
            token.ThrowIfCancellationRequested();
            return check.Answer(query,HereStatus(),true);
        }
    }
}
