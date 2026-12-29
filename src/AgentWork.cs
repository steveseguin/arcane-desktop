using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class ObserveWork { public string type => "observe"; }

    internal interface IPairedInbox
    {
        DateTime MailChanged { get; }
        string Folder { get; }
        string Sender { get; }
        Task<object> Work(object action,CancellationToken cancel,Action<string> progress=null);
    }

    internal sealed partial class AgentInbox : IPairedInbox
    {
        string IPairedInbox.Folder => Folder;
        string IPairedInbox.Sender => Sender;
        // A hint for visible invitations and jobs. The Node helper still verifies
        // the session and reads all mail through Ninja's public API.
        public DateTime MailChanged {
            get {
                try { return Directory.GetLastWriteTimeUtc(Path.Combine(stateDirectory,"handoffs")); }
                catch (IOException) { return DateTime.MinValue; }
                catch (UnauthorizedAccessException) { return DateTime.MinValue; }
            }
        }

        // A second window must never overwrite a newer approval or resurrect a removed key.
        internal static FileStream LockWork(string file) => new FileStream(file+".lock",
            FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);

        public async Task<object> Work(object action,CancellationToken cancel,Action<string> progress=null)
        {
            if (scope==null) throw new IOException("Connect to Ninja first.");
            string path=Path.ChangeExtension(file,".jobs");
            using (var guard=LockWork(path))
            using (var script=new FileStream(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".cjs"),
                FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,FileOptions.DeleteOnClose))
            using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(progress==null ? 15 : 135));
                var token=timeout.Token;
                token.ThrowIfCancellationRequested();
                var profiles=File.Exists(path) ? PrivateFile.Read(path) : new Dictionary<string,object>();
                // Live streams and read-only progress checks never save a journal.
                // Release the snapshot lock so a different worker can answer in parallel.
                if (progress!=null || action is ObserveWork) guard.Dispose();
                // The executable contains the fixed helper. No keys, room names, job
                // data or user-provided script text go on the command line.
                // A Windows command line is limited to 32K. Keep the fixed helper
                // read-only while Node uses it, and remove it even on cancellation.
                var helper=SpeechPack.Resource("work.cjs");
                script.Write(helper,0,helper.Length);
                script.Flush();
                const string launcher="import('@vdoninja/ninja-p2p/agent-state').then(api=>require(process.argv[1]).main(api)).catch(()=>process.exit(1))";
                var start=new ProcessStartInfo {
                    FileName=Node,WorkingDirectory=Path.GetDirectoryName(Adapter),
                    Arguments="-e "+AppConnection.Quote(launcher)+" "+AppConnection.Quote(script.Name),
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
                AppConnection.PlainInput();
                using (var child=Process.Start(start)) {
                    void Stop() {
                        try { if (!child.HasExited) child.Kill(); }
                        catch (InvalidOperationException) {}
                        catch (System.ComponentModel.Win32Exception) {}
                    }
                    async Task Write(string line) {
                        var bytes=Encoding.UTF8.GetBytes(line+"\n");
                        await child.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length,token);
                        await child.StandardInput.BaseStream.FlushAsync(token);
                    }
                    using (var kill=new Timer(_=>Stop(),null,Timeout.Infinite,Timeout.Infinite))
                    using (token.Register(()=>{
                        if (progress==null) { Stop(); return; }
                        // EOF asks the live helper to notify the worker first.
                        kill.Change(1200,Timeout.Infinite);
                        try { child.StandardInput.Close(); } catch (IOException) {}
                    })) {
                        try {
                            child.BeginErrorReadLine();
                            await Write(Json.Write(new {self=Sender,room=roomTag,directory=stateDirectory,
                                journal=Json.Str(profiles,scope),action}));
                            for (int step=0;step<(progress==null ? 3 : 520);step++) {
                                var line=await child.StandardOutput.ReadLineAsync();
                                token.ThrowIfCancellationRequested();
                                if (line==null) break;
                                var message=Json.Read(line);
                                if (Json.Get(message,"view") is object view) return Json.Map(view);
                                if (progress!=null) {
                                    var part=Json.Str(message,"part");
                                    if (string.IsNullOrEmpty(part) || part.Length>2000) break;
                                    progress(part);
                                    continue;
                                }
                                if (action is ObserveWork) throw new IOException("Unexpected project update.");
                                string journal=Json.Str(message,"journal");
                                if (journal==null || journal.Length>4000000) break;
                                profiles[scope]=journal;
                                PrivateFile.Write(path,profiles);
                                await Write("saved");
                            }
                            throw new IOException("Could not update paired work.");
                        } finally { Stop(); }
                    }
                }
            }
        }
    }
}
