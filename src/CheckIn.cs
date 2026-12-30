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

        internal sealed class FleetSummary
        {
            internal string Room;
            internal string ConnectionState;
            internal int OnlinePeers;
            internal int NeedsAttention;
            internal int Conflicts;
            internal int QueuedPending;
            internal string[] Peers=Array.Empty<string>();
            internal string[] Alerts=Array.Empty<string>();
            internal string[] Completions=Array.Empty<string>();
            internal DateTime Updated;
        }

        internal Project[] Projects=Array.Empty<Project>();
        internal bool Missing;
        internal object Remote;
        internal FleetSummary Fleet;
        internal string Problem;
        internal DateTime Checked;
        const RegexOptions Match=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        internal static string Clean(string text) => Regex.Replace((text ?? "").Replace('’','\''),@"\s+"," ").Trim().TrimEnd('.','?','!','。','？','！').Trim();
        internal static bool Command(string text) => Regex.IsMatch(text ?? "",@"^\s*/btw(?:\s|$)",Match);
        static string Query(string text) => Regex.Replace(Clean(text),
            @"^(?:(?:/btw|hey arcane|arcane|by the way|(?:slash )?b[. ]*t[. ]*w\.?|please)(?:[, :]+|$)){1,3}","",Match);
        internal static bool Quiet(string text) => Regex.IsMatch(Query(text),
            @"^(stop|stop (?:reading|speaking|talking)|quiet|hold on|wait|hang on|pause|cancel|mute(?: the)? reply|pause audio|give me a second|one moment)(?:,? please)?$",Match);
        internal static bool End(string text) => Regex.IsMatch(Query(text),
            @"^(?:stop listening|(?:end|stop|close) voice (?:chat|mode))$",Match);
        internal static bool Previous(string text) => Regex.IsMatch(Query(text),
            @"^(?:return|go back|switch back) to (?:the |my )?previous project$",Match);
        internal static bool Switch(string text) => Previous(text) || Regex.IsMatch(Query(text),
            @"^(?:switch (?:projects? )?to|open project) .+$",Match);

        // Match only standalone local controls. "Stop the server" is still a question for chat.
        const string General=@"^(?:status(?: update)?|progress(?: report| update)?|what(?:'?s| is) (?:the )?(?:status|progress|running)|how(?:'?s| is) it going|how are (?:things|we doing|my projects doing)|are you still working|what are you (?:doing|working on)|any (?:news|updates|progress)|how(?:'?s| is) (?:the )?(?:work|project) going|what(?:'?s| is) happening)(?: right now)?$";
        const string Named=@"^(?:(?:(?:what(?:'?s| is) the )?(?:status|progress) (?:on|for|of)|any (?:updates|progress) (?:on|for)|switch (?:projects? )?to|open project) (.+)|how(?:'?s| is) (.+) doing)$";
        internal static bool ListProjects(string text) => Regex.IsMatch(Query(text),
            @"^(?:show|list)(?: me)?(?: my| all| all my)? projects?(?:,? please)?$",Match);
        // Nemotron 3.5 can hear "paired" as "peered". Accept that spelling
        // only in a complete, read-only request for the computer list.
        internal static bool ListComputers(string text) => Regex.IsMatch(Query(text),
            @"^(?:list|show)(?: me)?(?: my| all| all my)? (?:(?:paired|peered) )?computers(?:,? please)?$",Match);
        internal static bool ListFleet(string text) => Regex.IsMatch(Query(text),
            @"^(?:(?:show|list)(?: me)?(?: the)? fleet|fleet(?: status| summary| overview)?|what(?:'?s| is)(?: the)? fleet status|how(?:'?s| is) the fleet(?: doing)?)(?:,? please)?$",Match);
        const string Requests=@"(?:what needs (?:me|my attention)|needs (?:me|you|my attention))";
        const string Running=@"what(?:'?s| is) running";
        const string Blocked=@"what(?:'?s| is) blocked";
        static Match Blockers(string text) => Regex.Match(Query(text),"^"+Blocked+@"(?: on (.+))?$",Match);
        // A machine-scoped question reads only the observed mailbox. Never use
        // its target as a switch command, a task recipient or a connection.
        static Match ComputerQuery(string text) => Regex.Match(Query(text),
            @"^(?:(?:"+Running+"|"+Requests+@"|(?:show )?paired work) on|(?:"+Blocked+@" on|status (?:on|for)) (?:paired )?computer) (.+)$",Match);
        internal static bool Needs(string text) => Regex.IsMatch(Query(text),
            @"^"+Requests+@"(?: right now| on .+)?$",Match);
        internal static bool Aside(string text)
        {
            if (Command(text) || Regex.IsMatch(Clean(text),@"^slash b[. ]*t[. ]*w\.?(?:[, :]+|$)",Match)) return true;
            string query=Query(text);
            return Needs(text) || Previous(text) || ListProjects(text) || ListComputers(text) || ListFleet(text) ||
                ComputerQuery(text).Success || Blockers(text).Success ||
                Regex.IsMatch(query,General,Match) || Regex.IsMatch(query,Named,Match);
        }
        internal static string Topic(string query)
        {
            string s=Query(query);
            if (ListComputers(query) || ComputerQuery(query).Success) return "";
            if (ListFleet(query)) return "";
            var blocked=Blockers(query);
            if (blocked.Success) return blocked.Groups[1].Value;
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
            return Names(Topic(query));
        }

        IEnumerable<Project> Names(string topic)
        {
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
        static bool ConflictJob(object job) => !Json.Flag(job,"ended") &&
            string.Equals(Json.Str(job,"status"),"conflict",StringComparison.OrdinalIgnoreCase);
        internal int NeedCount => Rows("jobs").Count(Incoming);
        internal int ConflictCount => Math.Max(0,Fleet?.Conflicts ?? 0)+Rows("jobs").Count(ConflictJob);
        internal int NeedsAttentionCount => NeedCount+Math.Max(0,Fleet?.NeedsAttention ?? 0)+ConflictCount;
        internal int OnlinePeerCount => Math.Max(Computers().Count(Online),Math.Max(0,Fleet?.OnlinePeers ?? 0));

        internal static string FormatProactiveNotice(int needsAttention,int conflicts,string detail=null)
        {
            int needs=Math.Max(0,needsAttention);
            int conflictCount=Math.Max(0,conflicts);
            string note=string.IsNullOrWhiteSpace(detail) ? null : detail.Trim();
            if (needs==0 && conflictCount==0 && note==null) return "";
            string head;
            if (needs>0 && conflictCount>0)
                head=(needs==1 ? "1 item" : needs+" items")+" and "+(conflictCount==1 ? "1 conflict" : conflictCount+" conflicts")+" need your attention";
            else if (conflictCount>0)
                head=conflictCount==1 ? "1 conflict needs your attention" : conflictCount+" conflicts need your attention";
            else if (needs>0)
                head=needs==1 ? "1 item needs your attention" : needs+" items need your attention";
            else
                head=note;
            string combined=head==note || note==null ? head : head+": "+note;
            char tail=combined[combined.Length-1];
            return tail=='.' || tail=='!' || tail=='?' ? combined : combined+".";
        }

        internal string FormatProactiveNotice()
        {
            int needs=NeedCount+Math.Max(0,Fleet?.NeedsAttention ?? 0);
            int conflicts=ConflictCount;
            if (needs==0 && conflicts==0) return "";
            string detail=(Fleet?.Alerts ?? Array.Empty<string>()).FirstOrDefault(a=>!string.IsNullOrWhiteSpace(a));
            if (detail==null) detail=Jobs(needs:true).FirstOrDefault();
            return FormatProactiveNotice(needs,conflicts,detail);
        }

        internal string AttentionSignature()
        {
            if (NeedsAttentionCount<=0) return "";
            var parts=new List<string> {
                "n="+(NeedCount+Math.Max(0,Fleet?.NeedsAttention ?? 0)),
                "c="+ConflictCount
            };
            var jobKeys=Rows("jobs")
                .Where(j=>Incoming(j) || ConflictJob(j))
                .Select(j=>(Json.Str(j,"pair") ?? "")+":"+(Json.Str(j,"peer") ?? "")+":"+(Json.Str(j,"localProject") ?? "")+":"+(Json.Str(j,"status") ?? ""))
                .OrderBy(k=>k,StringComparer.Ordinal);
            parts.AddRange(jobKeys);
            if (Fleet?.Alerts!=null) {
                var alertKeys=Fleet.Alerts
                    .Select(Clean)
                    .Where(a=>a.Length>0)
                    .OrderBy(a=>a,StringComparer.OrdinalIgnoreCase);
                foreach (var alert in alertKeys) parts.Add("a="+alert.ToLowerInvariant());
            }
            return string.Join("|",parts);
        }

        static string ComputerName(object pair) => string.IsNullOrWhiteSpace(Json.Str(pair,"label")) ?
            Json.Str(pair,"peer") : Json.Str(pair,"label");
        bool Online(object pair) => Json.Flag(Remote,"connected") && Json.Flag(pair,"online");
        string MailTime => Checked==default(DateTime) ? "" : "Local mailbox checked "+Checked.ToString("T")+".";
        IEnumerable<object> Computers() => Rows("pairs").Where(p=>!string.IsNullOrEmpty(Json.Str(p,"id")) &&
            (Json.Str(p,"phase")==null || Json.Str(p,"phase")=="paired"));
        bool HasFleetData => Fleet!=null && (Fleet.OnlinePeers>0 || Fleet.NeedsAttention>0 || Fleet.Conflicts>0 ||
            !string.IsNullOrWhiteSpace(Fleet.ConnectionState) ||
            (Fleet.Peers!=null && Fleet.Peers.Any(p=>!string.IsNullOrWhiteSpace(p))) ||
            (Fleet.Alerts!=null && Fleet.Alerts.Any(a=>!string.IsNullOrWhiteSpace(a))) ||
            (Fleet.Completions!=null && Fleet.Completions.Any(c=>!string.IsNullOrWhiteSpace(c))));

        string FleetLine()
        {
            if (!HasFleetData) return null;
            string name=string.IsNullOrWhiteSpace(Fleet.Room) ? "Fleet" : Fleet.Room.Trim();
            if (string.Equals(Fleet.ConnectionState,"reconnecting",StringComparison.OrdinalIgnoreCase)) {
                string pending=Fleet.QueuedPending>0 ? " · "+Fleet.QueuedPending+" queued" : "";
                return name+" · reconnecting"+pending+".";
            }
            if (string.Equals(Fleet.ConnectionState,"stopped",StringComparison.OrdinalIgnoreCase) && Fleet.OnlinePeers==0) {
                string pending=Fleet.QueuedPending>0 ? " · "+Fleet.QueuedPending+" queued" : "";
                return name+" · offline"+pending+".";
            }
            var parts=new List<string> {
                name,
                Fleet.OnlinePeers==1 ? "1 peer online" : Fleet.OnlinePeers+" peers online"
            };
            if (Fleet.NeedsAttention>0) parts.Add(Fleet.NeedsAttention+" needs you");
            if (Fleet.Conflicts>0) parts.Add(Fleet.Conflicts+(Fleet.Conflicts==1 ? " conflict" : " conflicts"));
            return string.Join(" · ",parts)+".";
        }

        string FleetStatusText(bool brief)
        {
            var lines=new List<string>();
            string summary=FleetLine();
            if (summary!=null) lines.Add(summary);
            if (Fleet?.Alerts!=null) {
                var alerts=Fleet.Alerts.Where(a=>!string.IsNullOrWhiteSpace(a)).Select(a=>a.Trim()).ToArray();
                int limit=brief ? 3 : 10;
                lines.AddRange(alerts.Take(limit));
                if (alerts.Length>limit) lines.Add((alerts.Length-limit)+" more fleet alerts.");
            }
            if (Fleet?.Completions!=null) {
                var completions=Fleet.Completions.Where(c=>!string.IsNullOrWhiteSpace(c)).Select(c=>c.Trim()).ToArray();
                int limit=brief ? 2 : 8;
                lines.AddRange(completions.Take(limit));
                if (completions.Length>limit) lines.Add((completions.Length-limit)+" more peer completions.");
            }
            if (Fleet?.Peers!=null) {
                var peers=Fleet.Peers.Where(p=>!string.IsNullOrWhiteSpace(p)).Select(p=>p.Trim()).ToArray();
                int limit=brief ? 5 : 15;
                lines.AddRange(peers.Take(limit));
                if (peers.Length>limit) lines.Add((peers.Length-limit)+" more fleet peers.");
            }
            if (Problem==null && Computers().Any()) lines.Add(ComputerList(brief));
            else if (lines.Count==0) lines.Add(Problem ?? "No fleet room or paired computers connected.");
            return string.Join(brief ? "  " : "\n",lines);
        }

        string ComputerList(bool brief)
        {
            if (Problem!=null) return Problem;
            var machines=Computers().ToArray();
            if (machines.Length==0) return "No paired computers in this mailbox.";
            var jobs=Rows("jobs");
            int limit=brief ? 5 : 30;
            var lines=machines.Take(limit).Select(pair=>{
                string name=ComputerName(pair),peer=Json.Str(pair,"peer");
                if (!brief && !string.Equals(peer,name,StringComparison.OrdinalIgnoreCase)) name+=" ("+peer+")";
                int count=jobs.Count(j=>Json.Str(j,"pair")==Json.Str(pair,"id") && !Json.Flag(j,"ended"));
                return name+" · "+(Online(pair) ? "online" : "offline, last known")+" · "+count+" open.";
            }).ToList();
            if (machines.Length>limit) lines.Add((machines.Length-limit)+" more in Paired work.");
            if (brief && MailTime.Length>0) lines.Add(MailTime);
            return string.Join(brief ? "  " : "\n",lines);
        }

        internal string[] Jobs(string project=null,bool needs=false,string computer=null,bool active=false,bool blocked=false)
        {
            var pairs=Rows("pairs");
            object Owner(object job) => pairs.FirstOrDefault(p=>Json.Str(p,"id")==Json.Str(job,"pair"));
            bool Waiting(object job) {
                var status=Json.Str(job,"status");
                return status=="failed" || (!Json.Flag(job,"ended") &&
                    (status=="waiting" || status=="review" || !Online(Owner(job))));
            }
            return Rows("jobs").Where(j=>(project==null || Json.Str(j,"localProject")==project) &&
                (computer==null || Json.Str(j,"pair")==computer) && (!active || !Json.Flag(j,"ended")) &&
                (!needs || Incoming(j)) && (!blocked || Waiting(j)))
                .OrderBy(j=>Json.Flag(j,"ended")).ThenByDescending(j=>Json.Flag(j,"incoming")).Select(j=>{
                    var pair=Owner(j);
                    var name=Json.Str(pair,"label");
                    if (string.IsNullOrWhiteSpace(name)) name=Json.Str(j,"peer");
                    bool incoming=Json.Flag(j,"incoming");
                    string status=Json.Str(j,"status");
                    var projectName=Projects.FirstOrDefault(p=>p.Id==Json.Str(j,"localProject"))?.Name;
                    bool offline=!Online(pair);
                    string role=Json.Str(j,"role");
                    return (projectName==null || project!=null ? "" : projectName+" · ")+(incoming ? "From " : "To ")+name+
                        (string.IsNullOrEmpty(role) ? "" : " · "+role)+" · "+
                        (offline ? "offline, last known · " : "")+ChatWindow.WorkStatus(status,incoming,false);
                }).ToArray();
        }

        internal string Answer(string query,string current,bool brief=false,string focus=null,string activeProject=null)
        {
            if (ListComputers(query)) return ComputerList(brief);
            Project p=null;
            if (focus==null && ListFleet(query)) {
                var fleetProjects=string.Equals(Query(query),"fleet",StringComparison.OrdinalIgnoreCase)
                    ? Names("fleet").Take(2).ToArray() : Array.Empty<Project>();
                if (fleetProjects.Length==1) p=fleetProjects[0];
                else return FleetStatusText(brief);
            }
            if (p==null) p=focus==null ? Find(query) : Projects.FirstOrDefault(x=>x.Id==focus);
            string topic=Topic(query),machine=ComputerQuery(query).Groups[1].Value;
            // An exact local name takes precedence over splitting "Orchard on Studio".
            if (focus==null && machine=="" && topic!="" && !Switch(query) && Aside(query) && !Matches(query).Any()) {
                int split=topic.LastIndexOf(" on ",StringComparison.OrdinalIgnoreCase);
                if (split>0) {
                    machine=topic.Substring(split+4);
                    topic=topic.Substring(0,split);
                    var matches=Names(topic).Take(2).ToArray();
                    p=matches.Length==1 ? matches[0] : null;
                }
            }
            if (p==null && topic!="") return Names(topic).Any() ?
                "Several projects match. Choose one from the project picker." :
                "No project matches. Say “list projects” or use the project picker.";
            if (ListProjects(query))
                return Projects.Length==0 ? "No saved projects." : "Projects include "+string.Join(", ",Projects.Take(brief ? 5 : 20).Select(x=>x.Name))+".";
            bool needs=Needs(query);
            bool blocked=Blockers(query).Success;
            bool active=Regex.IsMatch(Query(query),"^"+Running+@"(?: right now| on .+)?$",Match);
            object computer=null;
            if (machine!="") {
                if (Problem!=null) return Problem;
                bool Same(string name) => string.Equals(Clean(name),machine,StringComparison.OrdinalIgnoreCase);
                var candidates=Computers().Where(c=>Same(ComputerName(c)) || Same(Json.Str(c,"peer"))).Take(2).ToArray();
                if (candidates.Length==0) return "No paired computer matches. Try “list computers”.";
                if (candidates.Length>1) return "Several computers match. Use the unique peer name shown in Computers.";
                computer=candidates[0];
            }
            var jobs=Jobs(p?.Id,needs,Json.Str(computer,"id"),active,blocked);
            var lines=new List<string>();
            if (computer!=null) {
                lines.Add((p==null ? "" : p.Name+" · ")+ComputerName(computer)+" · "+
                    (Online(computer) ? "online." : "offline, last known."));
            } else if (p!=null) {
                if (brief && p.Id==activeProject && !string.IsNullOrEmpty(current)) lines.Add(current);
                lines.Add(p.Name+" · "+p.Replies+(p.Replies==1 ? " saved reply" : " saved replies")+" · "+
                    p.Sources+(p.Sources==1 ? " source" : " sources")+(p.Draft ? " · draft" : "")+
                    (brief ? "." : " · saved "+p.Saved.ToLocalTime().ToString("g")));
                if (!brief && !string.IsNullOrEmpty(p.Last)) lines.Add("Last saved reply · "+p.Last);
            } else if (!needs && !string.IsNullOrEmpty(current)) lines.Add(current);
            bool fleetAttention=computer==null && p==null && HasFleetData &&
                (Fleet.NeedsAttention>0 || Fleet.Conflicts>0 || (Fleet.Alerts!=null && Fleet.Alerts.Any(a=>!string.IsNullOrWhiteSpace(a))));
            if ((needs || blocked) && fleetAttention) {
                string fleetLine=FleetLine();
                if (fleetLine!=null) lines.Add(fleetLine);
                if (Fleet.Alerts!=null)
                    lines.AddRange(Fleet.Alerts.Where(a=>!string.IsNullOrWhiteSpace(a)).Select(a=>a.Trim()).Take(brief ? 2 : 10));
            } else if (!needs && !blocked && !active && computer==null && p==null) {
                string fleetLine=FleetLine();
                if (fleetLine!=null) lines.Add(fleetLine);
            }
            if (Problem!=null) {
                if (!((needs || blocked) && fleetAttention)) lines.Add(Problem);
            } else if (jobs.Length==0) {
                if (computer==null && Remote!=null && !Json.Flag(Remote,"connected")) lines.Add("Offline. Last known mailbox status.");
                if (!((needs || blocked) && fleetAttention))
                    lines.Add(needs ? "No open incoming requests." : active ? "No open paired tasks." :
                        blocked ? "No waiting, failed or offline tasks in this mailbox view." : "No paired tasks here.");
            }
            else {
                int limit=brief ? 3 : 30;
                if (blocked) lines.Add("Waiting, failed or offline tasks in this mailbox.");
                if (needs && !brief) lines.Add("Open Paired work to respond to these requests.");
                lines.AddRange(jobs.Take(limit));
                if (jobs.Length>limit) lines.Add((jobs.Length-limit)+" more in Paired work.");
            }
            if (brief && MailTime.Length>0) lines.Add(MailTime);
            if (Missing) lines.Add("Some local projects couldn’t be read.");
            return string.Join(brief ? "  " : "\n",lines);
        }
    }

    internal sealed class AttentionTracker
    {
        string lastSignature;
        internal int NeedsAttentionCount { get; private set; }
        internal int ConflictCount { get; private set; }
        internal int OnlinePeerCount { get; private set; }
        internal string LastNotice { get; private set; }

        internal string FormatProactiveNotice(CheckIn snapshot)
        {
            if (snapshot==null) { Reset(); return null; }
            OnlinePeerCount=snapshot.OnlinePeerCount;
            ConflictCount=snapshot.ConflictCount;
            NeedsAttentionCount=snapshot.NeedsAttentionCount;
            if (NeedsAttentionCount<=0) {
                lastSignature=null;
                LastNotice=null;
                return null;
            }
            string sig=snapshot.AttentionSignature();
            if (string.Equals(sig,lastSignature,StringComparison.Ordinal)) return null;
            lastSignature=sig;
            LastNotice=snapshot.FormatProactiveNotice();
            return LastNotice;
        }

        internal string FormatProactiveNotice(int onlinePeers,int needsAttention,int conflicts,string detail=null)
        {
            OnlinePeerCount=Math.Max(0,onlinePeers);
            int needs=Math.Max(0,needsAttention);
            ConflictCount=Math.Max(0,conflicts);
            NeedsAttentionCount=needs+ConflictCount;
            if (NeedsAttentionCount<=0) {
                lastSignature=null;
                LastNotice=null;
                return null;
            }
            string cleanDetail=CheckIn.Clean(detail);
            string sig=needs+"|"+ConflictCount+"|"+cleanDetail.ToLowerInvariant();
            if (string.Equals(sig,lastSignature,StringComparison.Ordinal)) return null;
            lastSignature=sig;
            LastNotice=CheckIn.FormatProactiveNotice(needs,ConflictCount,
                string.IsNullOrEmpty(cleanDetail) ? null : detail.Trim());
            return LastNotice;
        }

        internal void Reset()
        {
            lastSignature=null;
            LastNotice=null;
            NeedsAttentionCount=0;
            ConflictCount=0;
            OnlinePeerCount=0;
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

        internal async Task<string> QuickStatus(string query,IPairedInbox inbox,CancellationToken token,Func<string> live=null)
        {
            var check=new CheckIn { Fleet=CurrentFleetSummary() };
            var projects=Task.Run(()=>CheckIn.Read(projectStore,token),token);
            var mail=CheckIn.ListProjects(query) ? Task.CompletedTask :
                Task.Run(()=>ReadPairedStatus(check,inbox,token),token);
            await Task.WhenAll(projects,mail);
            token.ThrowIfCancellationRequested();
            check.Projects=projects.Result.Projects;
            check.Missing=projects.Result.Missing;
            if (!CheckIn.ListFleet(query) && check.Find(query)==null) {
                var bridge=EnsureFleetBridge();
                if (bridge!=null) {
                    string stripped=CheckIn.Command(query) ? Regex.Replace(query,@"^\s*/btw(?:[, :]+|$)","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Trim() : query;
                    if (!string.IsNullOrWhiteSpace(stripped)) {
                        var intent=FleetRouter.Route(stripped,bridge.GetRoster());
                        // Strictly read-only: /btw and voice asides never queue or send fleet messages.
                        if (intent!=null && !intent.Sends && !string.IsNullOrWhiteSpace(intent.Speech))
                            return intent.Speech;
                    }
                }
            }
            return check.Answer(query,(live==null || CheckIn.Topic(query)!="" ? "" : live()+"  ")+HereStatus(),true,
                activeProject:workspace?.Id);
        }
    }
}
