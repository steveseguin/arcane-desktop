using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // A private room only provides discovery. Work still requires a fresh
    // exchange of keys and explicit matching-code confirmation at both ends.
    internal sealed class PeerLink : IDisposable
    {
        readonly string record,root;
        readonly PeerPack pack;
        readonly bool hosting;
        Process child;
        FileStream guard;
        string secret;
        internal string Id { get; private set; }
        internal string Target { get; set; }
        internal long Reconnected { get; private set; }
        internal string Home => Path.Combine(root,"sessions",Id);
        internal string Folder => hosting ? Path.Combine(Home,"ninja") : Home;
        internal string Node => pack.Node;
        internal string SharedModel => Saved ? Json.Str(PrivateFile.Read(record),"model") : null;
        internal string Invite => "arcane:join/"+Id+"/"+secret;
        internal bool Saved => File.Exists(record);
        internal bool Running => child!=null && !child.HasExited;
        internal bool Installed => pack.Ready;
        internal Action<ProcessStartInfo> ConfigureTransport { private get; set; }

        internal PeerLink(string file,PeerPack tools=null,bool hosting=false) {
            this.hosting=hosting;
            record=Path.ChangeExtension(file,".room");
            string directory=Path.GetDirectoryName(file);
            root=Path.Combine(directory,"Connections");
            pack=tools ?? new PeerPack(directory);
        }

        // A second identity in the same room keeps the worker's inbox and
        // approvals separate from the person's manual requests.
        internal PeerLink ForSharing() {
            if (!Running || hosting) throw new InvalidOperationException();
            return new PeerLink(Path.Combine(Folder,"sharing","host.txt"),pack,true) {ConfigureTransport=ConfigureTransport};
        }
        internal static void CleanEnvironment(ProcessStartInfo start) {
            start.EnvironmentVariables.Clear();
            foreach (var key in new[]{"SystemRoot","TEMP","TMP","PATH","USERPROFILE","LOCALAPPDATA"}) {
                string val=Environment.GetEnvironmentVariable(key);
                if (val!=null) start.EnvironmentVariables[key]=val;
            }
        }
        static Match Parse(string invite) => Regex.Match(invite.Trim(),@"\Aarcane:join/((?:pc|ai)-[a-f0-9]{8})/([a-f0-9]{32})\z");
        internal static bool Valid(string invite) => invite!=null && invite.Length<=100 && Parse(invite).Success;
        static string RandomHex(int length) {
            var bytes=new byte[length];
            using (var rng=RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
        }
        void OpenRoom(string invite) {
            if (Saved) {
                var saved=PrivateFile.Read(record);
                string previous=Json.Str(saved,"invite");
                if (invite!=null || !Valid(previous)) throw new InvalidDataException();
                var parts=Parse(previous);
                Id=parts.Groups[1].Value;
                secret=parts.Groups[2].Value;
                Target=null;
            } else {
                if (invite!=null && !Valid(invite)) throw new InvalidDataException();
                var parts=invite==null ? null : Parse(invite);
                Id=(hosting ? "ai-" : "pc-")+RandomHex(4);
                secret=parts==null ? RandomHex(16) : parts.Groups[2].Value;
                Target=parts?.Groups[1].Value;
            }
        }
        internal async Task Connect(AgentInbox inbox,string invite,IProgress<string> progress,CancellationToken token,string model=null) {
            if (Running) {
                inbox.Configure(pack.Node,pack.Adapter,Folder);
                return;
            }
            if (guard!=null) throw new IOException("Already connecting.");
            Dispose();
            Directory.CreateDirectory(root);
            guard=AgentInbox.LockWork(record);
            bool created=false;
            try {
                if (hosting && (string.IsNullOrEmpty(model) || Saved && !string.Equals(SharedModel,model,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException();
                OpenRoom(invite);
                if (hosting!=Id.StartsWith("ai-",StringComparison.Ordinal)) throw new InvalidDataException();
                string room;
                using (var sha=SHA256.Create())
                    room="arc"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(secret)),0,12).Replace("-","").ToLowerInvariant();
                await Task.Run(()=>pack.Install(progress,token),token);
                token.ThrowIfCancellationRequested();
                progress.Report("Connecting to the private room\u2026");
                if (!Saved && Directory.Exists(Home)) throw new IOException("A session with that ID already exists.");
                created=!Saved;
                Directory.CreateDirectory(Folder);
                // Start the foreground CLI directly. It exits on pipe closure
                // even if Desktop stops unexpectedly. Never run 'start' or a shell.
                const string launcher="process.stdin.once('end',()=>{setTimeout(()=>process.exit(),950).unref();"+
                    "if(!process.emit('SIGTERM'))process.exit()});process.stdin.resume();"+
                    "import(require('node:url').pathToFileURL(process.argv[1]).href)";
                var start=new ProcessStartInfo {
                    FileName=pack.Node,WorkingDirectory=Path.GetDirectoryName(pack.Node),
                    Arguments="-e "+AppConnection.Quote(launcher)+" "+AppConnection.Quote(pack.AgentCli())+
                        " agent --id "+Id+" --name "+Id+" --state-dir "+AppConnection.Quote(Folder),
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true
                };
                // Do not inherit an operator's Ninja wake hooks, shared folders,
                // relay overrides or other agent settings from the parent shell.
                CleanEnvironment(start);
                start.EnvironmentVariables["NINJA_ROOM"]=room;
                start.EnvironmentVariables["NINJA_PASSWORD"]=secret;
                ConfigureTransport?.Invoke(start);
                AppConnection.PlainInput();
                child=Process.Start(start);
                if (child==null) throw new IOException("Could not start Ninja.");
                child.BeginOutputReadLine();
                child.BeginErrorReadLine();
                var session=Path.Combine(Folder,"session.json");
                for (int i=0;i<150 && Running;i++) {
                    await Task.Delay(150,token);
                    if (!File.Exists(session)) continue;
                    object state;
                    try {
                        using (var file=new FileStream(session,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                        using (var reader=new StreamReader(file,Encoding.UTF8))
                            state=Json.Read(reader.ReadToEnd());
                    }
                    catch (FileNotFoundException) { continue; }
                    catch (DirectoryNotFoundException) { continue; }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    catch (ArgumentException) { continue; }
                    var pid=FleetWork.Number(Json.Get(state,"pid"));
                    if (Json.Str(state,"streamId")!=Id || Json.Str(state,"room")!=room ||
                        pid!=child.Id || !Json.Flag(state,"connected")) continue;
                    inbox?.Configure(pack.Node,pack.Adapter,Folder);
                    Reconnected=Saved ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : 0;
                    if (!Saved) PrivateFile.Write(record,new {invite=Invite,model});
                    return;
                }
                throw new IOException("Ninja did not connect.");
            } catch {
                Dispose();
                if (created) RemoveSession(Id);
                throw;
            }
        }
        // Only a newly generated ID or one recovered from a valid room
        // record can select a directory. Never follow a manual Ninja path.
        void RemoveSession(string id) {
            string sessions=Path.GetFullPath(Path.Combine(root,"sessions"));
            string path=Path.GetFullPath(Path.Combine(sessions,id));
            if (!Directory.Exists(path)) return;
            if (Path.GetDirectoryName(path)!=sessions) throw new IOException();
            foreach (var directory in new[]{root,sessions,path})
                if ((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0) throw new IOException();
            Directory.Delete(path,true);
        }
        internal void Forget() {
            Dispose();
            using (AgentInbox.LockWork(record)) {
                string invite=null;
                try { invite=Json.Str(PrivateFile.Read(record),"invite"); }
                catch (CryptographicException) {} // A damaged record can still be reset.
                if (Valid(invite)) RemoveSession(Parse(invite).Groups[1].Value);
                File.Delete(record);
            }
        }
        public void Dispose() {
            try {
                if (Running) {
                    try { child.StandardInput.Close(); }
                    catch (IOException) {}
                    if (!child.WaitForExit(1200)) { child.Kill(); child.WaitForExit(3000); }
                }
            } catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
            finally {
                child?.Dispose();
                child=null;
                guard?.Dispose();
                guard=null;
                secret=null;
                Target=null;
            }
        }
    }
}
