using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed partial class AgentInbox
    {
        // A second window must never overwrite a newer approval or resurrect a removed key.
        internal static FileStream LockWork(string file) => new FileStream(file+".lock",
            FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);

        internal async Task<object> Work(object action,CancellationToken cancel)
        {
            if (scope==null) throw new IOException("Connect to Ninja first.");
            string path=Path.ChangeExtension(file,".jobs");
            using (LockWork(path))
            using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var token=timeout.Token;
                token.ThrowIfCancellationRequested();
                var profiles=File.Exists(path) ? PrivateFile.Read(path) : new Dictionary<string,object>();
                // The executable contains the fixed helper. No keys, room names, job
                // data or user-provided script text go on the command line.
                var script=Encoding.UTF8.GetString(SpeechPack.Resource("work.cjs"));
                var start=new ProcessStartInfo {
                    FileName=Node,WorkingDirectory=Path.GetDirectoryName(Adapter),
                    Arguments="-e "+AppConnection.Quote(script)+" arcane-work-v1",
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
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
                    using (token.Register(Stop)) {
                        try {
                            child.BeginErrorReadLine();
                            await Write(Json.Write(new {self=Sender,room=roomTag,directory=stateDirectory,
                                journal=Json.Str(profiles,scope),action}));
                            for (int step=0;step<3;step++) {
                                var line=await child.StandardOutput.ReadLineAsync();
                                token.ThrowIfCancellationRequested();
                                if (line==null) break;
                                var message=Json.Read(line);
                                if (Json.Get(message,"view") is object view) return Json.Map(view);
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
