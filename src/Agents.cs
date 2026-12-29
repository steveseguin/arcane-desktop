using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // This is a dedicated, user-operated Ninja mailbox. It never joins the model's list of apps.
    internal sealed partial class AgentInbox
    {
        internal const int MaxText=4000, MaxPeers=4;
        internal sealed class Ticket
        {
            internal string Scope, Peer, Id, When, Status, Reply;
        }

        readonly string file;
        readonly List<Ticket> tickets=new List<Ticket>();
        AppProfile profile;
        string scope, stateDirectory, roomTag;
        internal string Node, Adapter, Folder, Sender;
        internal string[] Peers=Array.Empty<string>();
        internal IEnumerable<Ticket> Recent => tickets.Where(t=>t.Scope==scope);
        internal bool Online;

        internal AgentInbox(string file)
        {
            this.file=file;
            var saved=File.Exists(file) ? PrivateFile.Read(file) : null;
            Node=Json.Str(saved,"node") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs","node.exe");
            Adapter=Json.Str(saved,"adapter") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"npm\node_modules\@vdoninja\mcp\scripts\vdo-mcp-p2p.js");
            Folder=Json.Str(saved,"folder") ?? "arcane";
            foreach (var item in Items(saved,"tickets").Take(16)) {
                var ticket=new Ticket {Scope=Json.Str(item,"Scope"),Peer=Json.Str(item,"Peer"),Id=Json.Str(item,"Id"),When=Json.Str(item,"When")};
                if (ticket.Scope!=null && Valid(ticket.Peer) && (ticket.Id==null || Valid(ticket.Id))) tickets.Add(ticket);
            }
        }

        void Save() => PrivateFile.Write(file,new {node=Node,adapter=Adapter,folder=Folder,
            tickets=tickets.Select(t=>new {t.Scope,t.Peer,t.Id,t.When}).ToArray()});
        static object[] Items(object data,string key) => Json.Get(data,key) as object[] ?? Array.Empty<object>();
        static bool Valid(string id) => id!=null && Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{1,128}\z");

        // Names only. Never read a room or launch an adapter during discovery.
        internal static string[] LocalIds(string root)
        {
            try {
                return Directory.EnumerateDirectories(root).Where(dir=>Valid(Path.GetFileName(dir)) &&
                    (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0 && File.Exists(Path.Combine(dir,"session.json")))
                    .Select(dir=>Path.GetFileName(dir)).OrderBy(id=>id).Take(32).ToArray();
            } catch (IOException) { return Array.Empty<string>(); }
            catch (UnauthorizedAccessException) { return Array.Empty<string>(); }
        }

        static string LocalFile(string value,string name)
        {
            if (!Regex.IsMatch(value,@"\A[A-Za-z]:[\\/]") || !string.Equals(Path.GetFileName(value),name,StringComparison.OrdinalIgnoreCase)
                || !File.Exists(value)) throw new FileNotFoundException("Choose an installed local "+name+" file.");
            return Path.GetFullPath(value);
        }

        internal void Configure(string node,string adapter,string folder)
        {
            Node=LocalFile(node.Trim(),"node.exe");
            Adapter=LocalFile(adapter.Trim(),"vdo-mcp-p2p.js");
            Folder=folder.Trim();
            string path=Valid(Folder) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ninja-p2p",Folder) : Folder;
            if (!Regex.IsMatch(path,@"\A[A-Za-z]:[\\/]") || !File.Exists(Path.Combine(path,"session.json")))
                throw new ArgumentException("Start Ninja first, then enter its ID or select its session.json file.");
            stateDirectory=Path.GetFullPath(path);
            profile=new AppProfile {Name="Ninja",Program=Node,Arguments=new[]{Adapter,"--state-dir",stateDirectory}};
        }

        internal static string[] Available(object status,object directory)
        {
            if (!Equals(Json.Get(status,"connected"),true) || !Equals(Json.Get(status,"stale"),false)) return Array.Empty<string>();
            return Items(directory,"peers").Where(p=>Equals(Json.Get(p,"connected"),true) && Items(p,"skills").Contains("handoff-v1"))
                .Select(p=>Json.Str(p,"streamId")).Where(id=>Valid(id) && id!=Json.Str(status,"streamId"))
                .Distinct().OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        }

        // A displayed ID is a routing label. Recheck the room and peer snapshot before every send.
        internal async Task Sync(string[] recipients,string request,CancellationToken token,bool remember=true)
        {
            using (var client=new AppConnection(profile)) {
                await client.Discover(token);
                var status=await client.Ninja("p2p_status",new {},token);
                string sender=Json.Str(status,"streamId"),room=Json.Str(status,"room");
                if (!Valid(sender) || string.IsNullOrWhiteSpace(room) || !client.Tools.ContainsKey("p2p_handoff") ||
                    !client.Tools.ContainsKey("p2p_receipt")) throw new IOException("Incompatible sidecar.");
                string key, tag;
                using (var sha=SHA256.Create()) {
                    key=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Json.Write(new[]{stateDirectory.TrimEnd('\\'),sender,room}))));
                    tag=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(room))).Replace("-","").ToLowerInvariant();
                }
                if (scope!=null && scope!=key) throw new IOException("Changed sidecar.");
                var directory=await client.Ninja("p2p_peers",new {},token);
                Online=Equals(Json.Get(status,"connected"),true) && Equals(Json.Get(status,"stale"),false);
                Peers=Available(status,directory);
                Sender=sender;
                token.ThrowIfCancellationRequested();
                if (scope==null) { if (remember) Save(); scope=key; roomTag=tag; }
                if (recipients.Length!=0) {
                    if (recipients.Length>MaxPeers || recipients.Distinct().Count()!=recipients.Length ||
                        recipients.Except(Peers).Any() || string.IsNullOrWhiteSpace(request) || request.Length>MaxText || request.Contains('\0'))
                        throw new IOException("Check the selected peers and message.");
                    foreach (string peer in recipients) await Queue(client,peer,request,token);
                } else {
                    foreach (var ticket in Recent.Where(t=>t.Id!=null)) {
                        try {
                            var result=await client.Ninja("p2p_receipt",new {peer=ticket.Peer,request_id=ticket.Id},token);
                            Receipt(ticket,result,Sender);
                        } catch (IOException) { ticket.Status="Couldn’t check receipt"; ticket.Reply=null; }
                    }
                }
            }
        }

        async Task Queue(AppConnection client,string peer,string request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // If the queue reply is lost we have no idempotent retry. Keep a warning across restarts.
            var ticket=new Ticket {Scope=scope,Peer=peer,When=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")};
            tickets.Insert(0,ticket);
            if (tickets.Count>16) tickets.RemoveAt(16);
            Save();
            var result=await client.Ninja("p2p_handoff",new {peer,request},token);
            string id=Json.Str(result,"request_id");
            if (Json.Str(result,"status")!="queued" || Json.Str(result,"peer")!=peer || !Valid(id))
                throw new IOException("Unknown queue result.");
            ticket.Id=id;
            ticket.Status="Queued";
            Save();
        }

        internal static void Receipt(Ticket ticket,object result,string sender)
        {
            ticket.Reply=null;
            ticket.Status="Unconfirmed";
            if (Json.Str(result,"peer")!=ticket.Peer || Json.Str(result,"requestId")!=ticket.Id) return;
            var replies=Items(result,"receipts").Where(r=>Json.Str(r,"type")=="command_response" &&
                    Json.Str(Json.Get(r,"from"),"streamId")==ticket.Peer && Json.Str(r,"to")==sender)
                .Select(r=>Json.Get(r,"payload")).Where(p=>Json.Str(p,"requestId")==ticket.Id && Json.Get(p,"ok") is bool)
                .Select(p=>new {ok=Json.Flag(p,"ok"),data=Json.Get(p,Json.Flag(p,"ok") ? "result" : "error")})
                .Select(p=>new {p.ok,text=p.data as string ?? Json.Write(p.data)}).Distinct().Take(2).ToArray();
            if (replies.Length>1) { ticket.Status="Conflicting replies · check Ninja"; return; }
            if (replies.Length==1) {
                ticket.Status=replies[0].ok ? "Replied" : "Reported an error";
                string text=replies[0].text;
                ticket.Reply=text.Length>8000 ? text.Substring(0,8000)+"… [shortened]" : text;
                return;
            }
            switch (Json.Str(result,"status")) {
                case "queued": ticket.Status="Queued"; break;
                case "awaiting_receipt": ticket.Status="Waiting for delivery"; break;
                case "stored": ticket.Status="In their inbox · waiting for a reply"; break;
                case "acknowledged": ticket.Status="Acknowledged"; break;
                case "expired": ticket.Status="Delivery expired"; break;
            }
        }
    }
}
