using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Selects a local Ninja sidecar. The room and password stay in fleet.env
    // and only ever reach a child process through its environment.
    internal sealed class FleetConfig
    {
        readonly IDictionary<string,string> values;
        internal readonly string Id, Folder;
        internal bool HasRoom => Value("NINJA_ROOM")!=null;
        internal static string DefaultRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ninja-p2p");

        FleetConfig(IDictionary<string,string> values,string id,string folder) { this.values=values; Id=id; Folder=folder; }
        internal string Value(string key) => values.TryGetValue(key,out var value) && value.Length>0 ? value : null;
        internal static bool ValidId(string id) => id!=null && Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{1,128}\z");

        // The same rules as ninja-p2p --env-file.
        internal static IDictionary<string,string> Parse(string text)
        {
            var result=new Dictionary<string,string>();
            if (string.IsNullOrEmpty(text)) return result;
            foreach (var raw in text.TrimStart('\uFEFF').Split('\n')) {
                string line=raw.Trim();
                if (line.StartsWith("#",StringComparison.Ordinal)) continue;
                line=Regex.Replace(line,@"\Aexport[ \t]+","");
                int split=line.IndexOf('=');
                if (split<=0) continue;
                string key=line.Substring(0,split).Trim(), value=line.Substring(split+1).Trim();
                if (!Regex.IsMatch(key,@"\A[A-Za-z_][A-Za-z0-9_]*\z")) continue;
                if (value.Length>=2 && (value[0]=='"' || value[0]=='\'') && value[value.Length-1]==value[0])
                    value=value.Substring(1,value.Length-2);
                result[key]=value;
            }
            return result;
        }

        // Null when no sidecar can be chosen without guessing which identity to use.
        internal static FleetConfig Load(string root=null,string id=null)
        {
            root=Path.GetFullPath(root ?? DefaultRoot);
            string text="";
            try { text=File.ReadAllText(Path.Combine(root,"fleet.env")); }
            catch (FileNotFoundException) {}
            catch (DirectoryNotFoundException) {}
            var values=Parse(text);
            if (id==null) {
                values.TryGetValue("NINJA_ID",out id);
                if (values.TryGetValue("NINJA_STATE_DIR",out var folder) && !string.IsNullOrWhiteSpace(folder) &&
                    folder.IndexOfAny(Path.GetInvalidPathChars())<0) {
                    try {
                        if (Path.IsPathRooted(folder)) {
                            string full=Path.GetFullPath(folder);
                            string resolvedId=ValidId(id) ? id : Path.GetFileName(full.TrimEnd('\\','/'));
                            if (ValidId(resolvedId)) return new FleetConfig(values,resolvedId,full);
                        }
                    } catch (ArgumentException) {}
                    catch (NotSupportedException) {}
                }
            }
            if (string.IsNullOrEmpty(id)) {
                var ids=AgentInbox.LocalIds(root);
                if (ids.Length>1) ids=ids.Where(item=>new FleetBridge(Path.Combine(root,item)).GetRoster().Live).ToArray();
                id=ids.Length==1 ? ids[0] : null;
            }
            return ValidId(id) ? new FleetConfig(values,id,Path.Combine(root,id)) : null;
        }

        internal void Configure(ProcessStartInfo start)
        {
            if (start==null) throw new ArgumentNullException(nameof(start));
            string args=start.Arguments ?? "";
            foreach (var key in new[]{"NINJA_ROOM","NINJA_PASSWORD"}) {
                string value=Value(key);
                if (value==null) continue;
                if (args.IndexOf(value,StringComparison.Ordinal)>=0) throw new InvalidOperationException(key+" must not be on the command line.");
                start.EnvironmentVariables[key]=value;
            }
        }
    }

    // What an agent says it is working on. Advisory, and valid until its TTL.
    internal sealed class FleetWork
    {
        internal string Task, Repo, Branch, Head, Lane, Gpu, HostBusy;
        internal string[] Owns=Array.Empty<string>(), Dirty=Array.Empty<string>();
        internal double? UpdatedAt, TtlSec;
        internal bool Expired(long now) => TtlSec>0 && UpdatedAt.HasValue && now>UpdatedAt+TtlSec*1000;

        internal static double? Number(object value)
        {
            if (!(value is int || value is long || value is decimal || value is double)) return null;
            double n=Convert.ToDouble(value);
            return double.IsNaN(n) || double.IsInfinity(n) ? (double?)null : n;
        }

        // Null for anything isValidAgentWorkState in ninja-p2p would refuse.
        internal static FleetWork Parse(object data)
        {
            if (!(data is IDictionary<string,object>)) return null;
            bool valid=true;
            string Text(string key) {
                var value=Json.Get(data,key);
                valid&=value==null || value is string;
                return value as string;
            }
            string[] List(string key) {
                var value=Json.Get(data,key);
                if (value==null) return Array.Empty<string>();
                var items=value as object[];
                valid&=items!=null && items.All(item=>item is string);
                return valid ? items.Cast<string>().ToArray() : Array.Empty<string>();
            }
            double? Num(string key) {
                var value=Json.Get(data,key);
                var number=Number(value);
                valid&=value==null || number.HasValue;
                return number;
            }
            var work=new FleetWork {Task=Text("task"),Repo=Text("repo"),Branch=Text("branch"),Head=Text("head"),
                Lane=Text("lane"),Gpu=Text("gpu"),HostBusy=Text("hostBusy"),Owns=List("owns"),Dirty=List("dirty"),
                UpdatedAt=Num("updatedAt"),TtlSec=Num("ttlSec")};
            return valid && !(work.TtlSec<0) ? work : null;
        }

        internal IDictionary<string,object> Data()
        {
            var data=new Dictionary<string,object>();
            void Add(string key,object value) { if (value!=null) data[key]=value; }
            Add("task",Task); Add("repo",Repo); Add("branch",Branch); Add("head",Head); Add("lane",Lane);
            if (Owns?.Length>0) data["owns"]=Owns;
            if (Dirty?.Length>0) data["dirty"]=Dirty;
            Add("gpu",Gpu); Add("hostBusy",HostBusy);
            data["updatedAt"]=(long)(UpdatedAt ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Add("ttlSec",TtlSec);
            return data;
        }
    }

    internal sealed class FleetPeer
    {
        internal string Id, Name, Role, Status, Detail;
        internal bool Online, Self, Expired;
        internal FleetWork Work;
    }

    internal sealed class FleetConflict
    {
        internal string Kind, Repo, PathA, PathB, PeerA, PeerB;
    }

    internal enum FleetHealthState { Unknown, Live, Reconnecting, Stopped }

    internal sealed class FleetHealth
    {
        internal FleetHealthState State;
        internal FleetRoster Roster;
        internal bool Restarted;
        internal int ReconnectAttempts;
        internal int NextRetryMs;
        internal int QueuedPending;
    }

    internal sealed class FleetRoster
    {
        internal string State;
        internal bool Connected;
        internal int Pid;
        internal int QueuedCount;
        internal FleetPeer Self;
        internal FleetPeer[] Peers;
        internal FleetConflict[] Conflicts;
        internal bool Live => State=="live";
    }

    internal sealed class FleetReceipt
    {
        internal string Id, Path;
        internal long CreatedAt;
    }

    internal sealed class FleetMessage
    {
        static readonly HashSet<string> Lifecycle=new HashSet<string> {"peer_discovered","peer_updated","peer_left","leaving"};
        // Kind is "dm" for a direct chat and the event name for an event.
        internal string Id, Type, Kind, From, FromName, To, Text, RequestId, Path;
        internal double Time;
        internal bool? Ok;
        internal object Payload;
        internal bool Notice => Type=="event" && Lifecycle.Contains(Kind);

        internal static FleetMessage Parse(object data,string path)
        {
            var item=Json.Get(data,"envelope");
            var from=Json.Get(item,"from");
            var time=FleetWork.Number(Json.Get(item,"ts"));
            bool Bounded(object source,string key,int max,bool optional=false) {
                var value=Json.Get(source,key);
                return value==null ? optional : value is string text && text.Length>0 && text.Length<=max && !text.Contains('\0');
            }
            if (FleetWork.Number(Json.Get(item,"v"))!=1 || time==null || !Bounded(item,"id",128) || !Bounded(item,"type",64) ||
                !Bounded(from,"streamId",128) || !Bounded(from,"role",64) || !Bounded(from,"name",256) ||
                !Bounded(from,"instanceId",128) || !Bounded(item,"to",128,true) || !Bounded(item,"topic",256,true)) return null;
            var payload=Json.Get(item,"payload");
            var message=new FleetMessage {Id=Json.Str(item,"id"),Type=Json.Str(item,"type"),From=Json.Str(from,"streamId"),
                FromName=Json.Str(from,"name"),To=Json.Str(item,"to"),Time=time.Value,Payload=payload,Path=path,
                RequestId=Json.Str(payload,"requestId"),Ok=Json.Get(payload,"ok") as bool?};
            message.Kind=message.Type;
            switch (message.Type) {
                case "chat":
                    message.Text=Json.Str(payload,"text");
                    if (message.To!=null) message.Kind="dm";
                    break;
                case "handoff": message.Text=Json.Str(payload,"request"); break;
                case "command": message.Text=Json.Str(payload,"command"); break;
                case "command_response": message.Text=Plain(Json.Get(payload,message.Ok==false ? "error" : "result")); break;
                case "event":
                    message.Kind=Json.Str(payload,"kind") ?? "event";
                    message.Text=Json.Str(payload,"name") ?? Json.Str(payload,"text");
                    break;
            }
            message.Text=message.Text ?? "";
            return message;
        }

        // Command results are free-form. Prefer the field a person would read.
        static string Plain(object value)
        {
            if (value==null || value is string) return value as string;
            foreach (var key in new[]{"text","message","reply","summary","answer","status"}) {
                string text=Json.Str(value,key);
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
            return Json.Write(value);
        }
    }

    // Reads and queues files for a running ninja-p2p sidecar. A voice turn needs
    // no child process. Safe to call from any thread.
    internal sealed class FleetBridge : IDisposable
    {
        const int MaxText=32000, StaleMs=20000;
        static readonly object queueLock=new object();
        static long lastQueued;
        readonly object watchLock=new object();
        readonly List<Watcher> watchers=new List<Watcher>();
        bool disposed;
        internal readonly string Folder;

        internal FleetBridge(string folder) { Folder=Path.GetFullPath(folder); }
        internal static FleetBridge Open(string root=null,string id=null)
        {
            var config=FleetConfig.Load(root,id);
            return config==null ? null : new FleetBridge(config.Folder);
        }

        // The sidecar replaces these files by renaming over them. Windows denies
        // that while a file is open and Ninja retries for 100 ms, so read it at
        // once and close it. Allow for a file that is briefly locked here too.
        static object ReadJson(string path)
        {
            for (int attempt=0;;attempt++) {
                try {
                    using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using (var reader=new StreamReader(file,Encoding.UTF8)) return Json.Read(reader.ReadToEnd());
                } catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { return null; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                    if (attempt==3) return null;
                    Thread.Sleep(10);
                }
            }
        }

        static bool Running(object pid)
        {
            if (!(pid is int id) || id<=0) return false;
            try { using (Process.GetProcessById(id)) return true; }
            catch (ArgumentException) { return false; }
        }

        internal FleetRoster GetRoster(long? at=null)
        {
            long now=at ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var session=ReadJson(Path.Combine(Folder,"session.json"));
            var presence=ReadJson(Path.Combine(Folder,"presence.json"));
            var updated=FleetWork.Number(Json.Get(session,"updatedAt"));
            int pid=Json.Get(session,"pid") is int p && p>0 ? p : 0;
            string state=!Running(Json.Get(session,"pid")) ? "stopped" : !(updated>0) || now-updated>StaleMs ? "stale" : "live";
            bool connected=state=="live" && Equals(Json.Get(session,"connected"),true);
            int queued=0;
            try { queued=Directory.GetFiles(Path.Combine(Folder,"outbox"),"*.json").Count(IsJson); }
            catch (DirectoryNotFoundException) {}
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            string Text(object data,string key,string missing) {
                string value=Json.Str(data,key);
                return string.IsNullOrWhiteSpace(value) ? missing : value;
            }
            FleetPeer Peer(object data,object status,string id,bool online) {
                var work=FleetWork.Parse(Json.Get(status,"work"));
                return new FleetPeer {Id=id,Name=Text(data,"name",id),Role=Text(data,"role","unknown"),Online=online,
                    Status=Text(status,"status",online ? "online" : "offline"),Detail=Text(status,"statusDetail",""),
                    Work=work,Expired=work?.Expired(now)==true};
            }
            var self=Peer(session,Text(presence,"status",null)==null ? null : presence,
                Text(session,"streamId",Path.GetFileName(Folder)),state=="live");
            self.Self=true;
            var peers=(ReadJson(Path.Combine(Folder,"peers.json")) as object[] ?? Array.Empty<object>())
                .Where(item=>Text(item,"streamId",null)!=null)
                .Select(item=>Peer(item,item,Json.Str(item,"streamId"),state=="live" && Equals(Json.Get(item,"connected"),true)))
                .OrderByDescending(peer=>peer.Online).ThenBy(peer=>peer.Id,StringComparer.Ordinal).ToArray();
            return new FleetRoster {State=state,Connected=connected,Pid=pid,QueuedCount=queued,Self=self,Peers=peers,
                Conflicts=FindConflicts(peers.Concat(new[]{self}))};
        }

        internal FleetConflict[] GetConflicts() => GetRoster().Conflicts;

        internal static string NormalizePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string path=Regex.Replace(value.Trim().Replace('\\','/'),"/+","/");
            while (path.StartsWith("./",StringComparison.Ordinal)) path=path.Substring(2);
            return path.Length>1 ? path[0]+path.Substring(1).TrimEnd('/') : path;
        }
        static bool Overlap(string a,string b) => a==b || a.StartsWith(b+"/",StringComparison.Ordinal) || b.StartsWith(a+"/",StringComparison.Ordinal);

        // Matches detectPeerWorkConflicts in ninja-p2p, so Arcane, the CLI and the
        // dashboard agree. Claims without a repo are compared with every repo.
        internal static FleetConflict[] FindConflicts(IEnumerable<FleetPeer> peers)
        {
            if (peers==null) return Array.Empty<FleetConflict>();
            string[] Paths(string[] list) => (list ?? Array.Empty<string>()).Where(item=>item!=null).Select(NormalizePath).Where(path=>path.Length>0).Distinct().ToArray();
            var claims=peers.Where(peer=>peer!=null && peer.Work!=null && !peer.Expired && (peer.Self || peer.Online))
                .GroupBy(peer=>peer.Id).Select(group=>group.Last()).OrderBy(peer=>peer.Id,StringComparer.Ordinal)
                .Select(peer=>new {peer.Id,Repo=string.IsNullOrWhiteSpace(peer.Work.Repo) ? null : peer.Work.Repo.Trim(),
                    Owns=Paths(peer.Work.Owns),Dirty=Paths(peer.Work.Dirty)}).ToArray();
            var found=new List<FleetConflict>();
            for (int i=0;i<claims.Length;i++) for (int j=i+1;j<claims.Length;j++) {
                var a=claims[i];
                var b=claims[j];
                if (a.Repo!=null && b.Repo!=null && a.Repo!=b.Repo) continue;
                void Compare(string kind,string idA,string[] left,string idB,string[] right) =>
                    found.AddRange(from pathA in left from pathB in right where Overlap(pathA,pathB)
                        select new FleetConflict {Kind=kind,Repo=a.Repo ?? b.Repo,PathA=pathA,PathB=pathB,PeerA=idA,PeerB=idB});
                Compare("owns_overlap",a.Id,a.Owns,b.Id,b.Owns);
                Compare("owns_dirty_overlap",a.Id,a.Owns,b.Id,b.Dirty);
                Compare("owns_dirty_overlap",b.Id,b.Owns,a.Id,a.Dirty);
            }
            return found.ToArray();
        }

        static void CheckText(string text)
        {
            // Json.Write escapes at least as much as Node, so this stays inside Ninja's limit.
            if (string.IsNullOrWhiteSpace(text) || text.Contains('\0') || Encoding.UTF8.GetByteCount(Json.Write(text))>MaxText)
                throw new ArgumentException("Check the fleet message.");
        }
        static void CheckPeer(string peer)
        {
            if (string.IsNullOrEmpty(peer) || peer.Length>128 || peer.Contains('\0')) throw new ArgumentException("Check the fleet peer.");
        }

        internal FleetReceipt SendChat(string text)
        {
            CheckText(text);
            return Queue(new Dictionary<string,object> {{"kind","chat"},{"text",text}});
        }
        internal FleetReceipt SendDm(string peer,string text)
        {
            CheckPeer(peer);
            CheckText(text);
            return Queue(new Dictionary<string,object> {{"kind","dm"},{"target",peer},{"text",text}});
        }
        internal FleetReceipt SendHandoff(string peer,string request)
        {
            CheckPeer(peer);
            CheckText(request);
            return Queue(new Dictionary<string,object> {{"kind","handoff"},{"target",peer},{"request",request}});
        }
        // Matches `ninja-p2p respond` outbox format: {kind:"response",target,requestId,result?,error?}.
        internal FleetReceipt SendResponse(string peer,string requestId,object result=null,string error=null)
        {
            CheckPeer(peer);
            if (string.IsNullOrEmpty(requestId) || requestId.Length>128 || requestId.Contains('\0'))
                throw new ArgumentException("Check the fleet request ID.");
            if (error!=null && error.Contains('\0')) throw new ArgumentException("Check the fleet error.");
            var action=new Dictionary<string,object> {{"kind","response"},{"target",peer},{"requestId",requestId}};
            if (error!=null) action["error"]=error;
            else if (result!=null) action["result"]=result;
            return Queue(action);
        }
        // Without work, Ninja keeps the current claim. Clear removes it.
        internal FleetReceipt SetWorkStatus(string state,string detail=null,FleetWork work=null,bool clear=false)
        {
            if (string.IsNullOrWhiteSpace(state) || work!=null && clear || work?.TtlSec<0) throw new ArgumentException("Check the fleet status.");
            var action=new Dictionary<string,object> {{"kind","status"},{"status",state},{"detail",detail ?? ""}};
            if (work!=null || clear) action["work"]=work?.Data();
            return Queue(action);
        }

        FleetReceipt Queue(IDictionary<string,object> action)
        {
            // Never create a folder for a sidecar that does not exist.
            // If the folder exists (e.g. sidecar is restarting and replacing session.json),
            // allow a short grace retry before failing so queued requests are not lost.
            string sessionFile=Path.Combine(Folder,"session.json");
            bool hasSession=File.Exists(sessionFile);
            if (!hasSession && Directory.Exists(Folder)) {
                for (int attempt=0;attempt<5 && !hasSession;attempt++) {
                    Thread.Sleep(20);
                    hasSession=File.Exists(sessionFile);
                }
            }
            if (!hasSession) throw new IOException("Start Ninja first.");
            string outbox=Path.Combine(Folder,"outbox");
            Directory.CreateDirectory(outbox);
            var bytes=new byte[12];
            using (var rng=RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            string id=Convert.ToBase64String(bytes).Replace('+','-').Replace('/','_');
            // Ninja sorts by this time. Keep a burst in order, and publish it in order.
            lock (queueLock) {
                long created=lastQueued=Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),lastQueued+1);
                action["id"]=id;
                action["createdAt"]=created;
                string path=Path.Combine(outbox,created+"_"+id+".json"), temp=path+".tmp";
                try {
                    File.WriteAllText(temp,Json.Write(action)+"\n",new UTF8Encoding(false));
                    for (int attempt=0;;attempt++) {
                        // The rename is what wakes the sidecar's outbox watcher.
                        try { File.Move(temp,path); break; }
                        catch (Exception ex) when (attempt<5 && (ex is IOException || ex is UnauthorizedAccessException)) { Thread.Sleep(20); }
                    }
                } finally {
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (IOException) {}
                    catch (UnauthorizedAccessException) {}
                }
                return new FleetReceipt {Id=id,CreatedAt=created,Path=path};
            }
        }

        // Ninja keeps handoffs in their own folder and marks a consumed one with
        // an empty .read directory beside it.
        IEnumerable<string> Pending()
        {
            string[] Files(string name) {
                try { return Directory.GetFiles(Path.Combine(Folder,name),"*.json").Where(IsJson).ToArray(); }
                catch (DirectoryNotFoundException) { return Array.Empty<string>(); }
            }
            return Files("inbox").Concat(Files("handoffs").Where(path=>!Directory.Exists(path+".read")));
        }
        static bool IsJson(string path) => path!=null && path.EndsWith(".json",StringComparison.OrdinalIgnoreCase);

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateDirectoryW(string path,IntPtr security);

        // True for only one reader when several consume the same mailbox.
        internal bool Consume(FleetMessage message)
        {
            if (message==null || string.IsNullOrEmpty(message.Path)) return false;
            if (message.Type=="handoff" && Path.GetFileName(Path.GetDirectoryName(message.Path))=="handoffs") {
                // Directory.CreateDirectory also succeeds when another reader got there first.
                if (CreateDirectoryW(message.Path+".read",IntPtr.Zero)) return true;
                int error=Marshal.GetLastWin32Error();
                if (error==183) return false; // ERROR_ALREADY_EXISTS
                throw new System.ComponentModel.Win32Exception(error);
            }
            string archive=Path.Combine(Folder,"archive"), target=Path.Combine(archive,Path.GetFileName(message.Path));
            Directory.CreateDirectory(archive);
            for (int attempt=0;;attempt++) {
                try {
                    // Two simultaneous renames of one file can both succeed on Windows.
                    // Only one reader can hold this handle, and the rename allows it.
                    using (new FileStream(message.Path,FileMode.Open,FileAccess.ReadWrite,FileShare.Delete)) {
                        File.Delete(target); // An older copy, delivered again after it was read.
                        File.Move(message.Path,target);
                    }
                    break;
                } catch (FileNotFoundException) { return false; }
                catch (Exception ex) when (attempt<10 && (ex is IOException || ex is UnauthorizedAccessException)) { Thread.Sleep(10); }
            }
            message.Path=target;
            return true;
        }

        // Peer join, update and leave notices stay in the inbox unless requested.
        internal FleetMessage[] ReadPendingReplies(bool consume=false,bool includeNotices=false) =>
            Pending().Select(path=>FleetMessage.Parse(ReadJson(path),path))
                .Where(message=>message!=null && (includeNotices || !message.Notice)).OrderBy(message=>message.Time).ToArray()
                .Where(message=>!consume || Consume(message)).ToArray();

        // Reports each message that arrives from now on, once, on a pool thread.
        // It leaves mail in place because another agent may share this sidecar.
        internal IDisposable StartWatching(Action<FleetMessage> onMessage) =>
            StartWatching(onMessage,null);

        internal IDisposable StartWatching(Action<FleetMessage> onMessage,Action<FleetHealth> onHealth,
            int initialBackoffMs=500,int maxBackoffMs=15000,int livePollMs=2000)
        {
            lock (watchLock) if (disposed) throw new ObjectDisposedException(nameof(FleetBridge));
            var watcher=new Watcher(this,onMessage,onHealth,initialBackoffMs,maxBackoffMs,livePollMs);
            lock (watchLock) {
                if (disposed) {
                    watcher.Dispose();
                    throw new ObjectDisposedException(nameof(FleetBridge));
                }
                watchers.Add(watcher);
            }
            return watcher;
        }
        void Unregister(Watcher watcher)
        {
            lock (watchLock) watchers.Remove(watcher);
        }
        public void Dispose()
        {
            Watcher[] active;
            lock (watchLock) {
                disposed=true;
                active=watchers.ToArray();
                watchers.Clear();
            }
            foreach (var watcher in active) watcher.Dispose();
        }

        sealed class Watcher : IDisposable
        {
            readonly FleetBridge bridge;
            readonly Action<FleetMessage> report;
            readonly Action<FleetHealth> healthCallback;
            readonly int initialBackoffMs, maxBackoffMs, livePollMs;
            readonly HashSet<string> seen;
            readonly ConcurrentQueue<string> arrived=new ConcurrentQueue<string>();
            readonly Dictionary<string,FileSystemWatcher> folders=new Dictionary<string,FileSystemWatcher>();
            readonly Timer timer;
            readonly object stateLock=new object();
            readonly object healthLock=new object();
            int signals;
            int backoffMs, reconnectAttempts, lastPid;
            bool everLive;
            string lastHealthSignature;
            FleetHealthState lastState=FleetHealthState.Unknown;
            volatile bool stopped;

            internal Watcher(FleetBridge bridge,Action<FleetMessage> report,Action<FleetHealth> healthCallback,
                int initialBackoffMs,int maxBackoffMs,int livePollMs)
            {
                this.bridge=bridge;
                this.report=report;
                this.healthCallback=healthCallback;
                this.initialBackoffMs=Math.Max(20,initialBackoffMs);
                this.maxBackoffMs=Math.Max(this.initialBackoffMs,maxBackoffMs);
                this.livePollMs=Math.Max(20,livePollMs);
                backoffMs=this.initialBackoffMs;
                seen=new HashSet<string>(bridge.Pending().Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
                Attach();
                // Single-shot timer rescheduled after each check so exponential backoff
                // during sidecar drops/restarts is deterministic and non-overlapping.
                timer=new Timer(_=>OnTick(),null,Timeout.Infinite,Timeout.Infinite);
                if (!stopped) timer.Change(0,Timeout.Infinite);
            }

            void OnTick()
            {
                if (stopped) return;
                int delay=livePollMs;
                try {
                    Attach();
                    Signal();
                    delay=CheckHealth();
                } catch (Exception) {
                    delay=Math.Min(maxBackoffMs,backoffMs);
                } finally {
                    if (!stopped) {
                        try { timer.Change(delay,Timeout.Infinite); }
                        catch (ObjectDisposedException) {}
                    }
                }
            }

            static string RosterSignature(FleetRoster r,FleetHealthState state,int attempts)
            {
                var peerSig=string.Join(";",(r.Peers ?? Array.Empty<FleetPeer>())
                    .Select(p=>p.Id+":"+(p.Online?"1":"0")+":"+p.Status+":"+p.Detail+":"+(p.Work?.Task ?? "")+":"+(p.Work?.Repo ?? "")+":"+string.Join(",",p.Work?.Owns ?? Array.Empty<string>())));
                var conflictSig=string.Join(";",(r.Conflicts ?? Array.Empty<FleetConflict>())
                    .Select(c=>c.Kind+":"+c.PeerA+":"+c.PeerB+":"+c.PathA+":"+c.PathB));
                return state+"|"+r.State+"|"+(r.Connected?"1":"0")+"|"+r.Pid+"|"+r.QueuedCount+"|"+attempts+"|"+peerSig+"|"+conflictSig;
            }

            int CheckHealth(bool advanceBackoff=true)
            {
                lock (healthLock) {
                    if (stopped) return livePollMs;
                    FleetRoster current;
                    try { current=bridge.GetRoster(); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                        current=new FleetRoster {State="stopped",Peers=Array.Empty<FleetPeer>(),Conflicts=Array.Empty<FleetConflict>()};
                    }
                    FleetHealth update=null;
                    int nextDelay;
                    bool reattach=false;
                    lock (stateLock) {
                        bool live=current.Live;
                        bool restarted=false;
                        FleetHealthState nextState;
                        if (live) {
                            restarted=everLive && ((lastPid>0 && current.Pid>0 && current.Pid!=lastPid) || lastState==FleetHealthState.Reconnecting || lastState==FleetHealthState.Stopped);
                            if (restarted) reattach=true;
                            everLive=true;
                            lastPid=current.Pid;
                            backoffMs=initialBackoffMs;
                            reconnectAttempts=0;
                            nextState=FleetHealthState.Live;
                            nextDelay=livePollMs;
                        } else {
                            nextState=everLive ? FleetHealthState.Reconnecting : FleetHealthState.Stopped;
                            if (advanceBackoff || reconnectAttempts==0) {
                                reconnectAttempts++;
                                nextDelay=backoffMs;
                                backoffMs=Math.Min(maxBackoffMs,backoffMs>int.MaxValue/2 ? int.MaxValue : backoffMs*2);
                            } else nextDelay=backoffMs;
                        }
                        string sig=RosterSignature(current,nextState,reconnectAttempts);
                        if (restarted || nextState!=lastState || !string.Equals(sig,lastHealthSignature,StringComparison.Ordinal)) {
                            lastState=nextState;
                            lastHealthSignature=sig;
                            if (healthCallback!=null) {
                                update=new FleetHealth {
                                    State=nextState,
                                    Roster=current,
                                    Restarted=restarted,
                                    ReconnectAttempts=reconnectAttempts,
                                    NextRetryMs=nextDelay,
                                    QueuedPending=current.QueuedCount
                                };
                            }
                        }
                    }
                    if (reattach) {
                        // Sidecar restarted or recovered: drop stale watcher handles and re-attach cleanly.
                        ResetWatchers();
                        Attach();
                        Signal();
                    }
                    if (update!=null && !stopped) healthCallback(update);
                    return nextDelay;
                }
            }

            void ResetWatchers()
            {
                lock (folders) {
                    foreach (var watcher in folders.Values) watcher.Dispose();
                    folders.Clear();
                }
            }

            void Attach()
            {
                lock (folders) {
                    foreach (var name in new[]{"inbox","handoffs","."}) {
                        string path=name=="." ? bridge.Folder : Path.Combine(bridge.Folder,name);
                        if (stopped || folders.ContainsKey(name) || !Directory.Exists(path)) continue;
                        FileSystemWatcher watcher=null;
                        try {
                            watcher=new FileSystemWatcher(path,"*.json") {
                                NotifyFilter=NotifyFilters.FileName | NotifyFilters.LastWrite,
                                InternalBufferSize=65536
                            };
                            void Arrived(object sender,FileSystemEventArgs e) {
                                if (string.IsNullOrEmpty(e.Name) || !IsJson(e.Name)) return;
                                if (name==".") {
                                    if (healthCallback!=null && (
                                        string.Equals(e.Name,"session.json",StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(e.Name,"peers.json",StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(e.Name,"presence.json",StringComparison.OrdinalIgnoreCase))) {
                                        ThreadPool.QueueUserWorkItem(_=>{
                                            try { if (!stopped) CheckHealth(advanceBackoff:false); }
                                            catch (Exception) {}
                                        });
                                    }
                                    return;
                                }
                                if (name=="inbox") arrived.Enqueue(e.Name);
                                Signal();
                            }
                            watcher.Created+=Arrived;
                            if (name==".") watcher.Changed+=Arrived;
                            watcher.Renamed+=(sender,e)=>Arrived(sender,e);
                            watcher.Error+=(sender,e)=>{
                                lock (folders) {
                                    if (folders.TryGetValue(name,out var current) && ReferenceEquals(current,sender)) {
                                        folders.Remove(name);
                                        current.Dispose();
                                    }
                                }
                                Signal();
                            };
                            watcher.EnableRaisingEvents=true;
                            folders[name]=watcher;
                        } catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) { watcher?.Dispose(); }
                    }
                }
            }

            // One scan at a time. A signal during a scan runs another afterwards.
            void Signal()
            {
                if (!stopped && Interlocked.Increment(ref signals)==1) ThreadPool.QueueUserWorkItem(_=>{
                    int handled;
                    do {
                        handled=Volatile.Read(ref signals);
                        if (!stopped) {
                            try { Scan(); }
                            catch (Exception) {}
                        }
                    } while (Interlocked.Add(ref signals,-handled)!=0);
                });
            }

            void Scan()
            {
                string[] pending;
                try { pending=bridge.Pending().ToArray(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return; }
                // A second reader can archive a message before this scan starts.
                var quick=new List<string>();
                while (arrived.TryDequeue(out var name)) quick.Add(name);
                var found=pending.Concat(quick.Select(name=>Path.Combine(bridge.Folder,"inbox",name)))
                    .Where(path=>!string.IsNullOrEmpty(path) && !seen.Contains(Path.GetFileName(path))).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(path=>FleetMessage.Parse(ReadJson(path),path) ?? Archived(path))
                    .Where(message=>message!=null).OrderBy(message=>message.Time).ToArray();
                foreach (var message in found) {
                    if (stopped) return;
                    if (seen.Add(Path.GetFileName(message.Path)) && !message.Notice) report(message);
                }
                if (seen.Count>4096) seen.IntersectWith(pending.Select(Path.GetFileName));
            }

            FleetMessage Archived(string path)
            {
                string archived=Path.Combine(bridge.Folder,"archive",Path.GetFileName(path));
                return FleetMessage.Parse(ReadJson(archived),archived);
            }

            public void Dispose()
            {
                stopped=true;
                bridge.Unregister(this);
                timer.Dispose();
                lock (folders) {
                    foreach (var watcher in folders.Values) watcher.Dispose();
                    folders.Clear();
                }
            }
        }

        // Runs one request through agents/fleet.cjs, for diagnostics and for
        // checking this reader against Node. Voice turns do not need it.
        internal async Task<object> Helper(string node,IDictionary<string,object> request,CancellationToken cancel)
        {
            using (var script=new FileStream(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".cjs"),
                FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,FileOptions.DeleteOnClose))
            using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var code=SpeechPack.Resource("fleet.cjs");
                script.Write(code,0,code.Length);
                script.Flush();
                const string launcher="require(process.argv[1]).main()";
                var start=new ProcessStartInfo {
                    FileName=node,WorkingDirectory=Path.GetDirectoryName(node),
                    Arguments="-e "+AppConnection.Quote(launcher)+" "+AppConnection.Quote(script.Name),
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
                PeerLink.CleanEnvironment(start);
                AppConnection.PlainInput();
                using (var child=Process.Start(start)) {
                    void Stop() {
                        try { if (!child.HasExited) child.Kill(); }
                        catch (InvalidOperationException) {}
                        catch (System.ComponentModel.Win32Exception) {}
                    }
                    using (timeout.Token.Register(Stop)) {
                        try {
                            child.BeginErrorReadLine();
                            var bytes=Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string,object>(request) {["directory"]=Folder})+"\n");
                            await child.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length,timeout.Token);
                            child.StandardInput.Close();
                            string line=await child.StandardOutput.ReadLineAsync();
                            timeout.Token.ThrowIfCancellationRequested();
                            if (line==null) throw new IOException("The fleet helper stopped.");
                            var reply=Json.Read(line);
                            if (!Json.Flag(reply,"ok")) throw new IOException(Json.Str(reply,"error") ?? "The fleet helper failed.");
                            return Json.Get(reply,"result");
                        } finally { Stop(); }
                    }
                }
            }
        }
    }
}
