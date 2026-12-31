using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    // A private child process runs the same journal, approvals and queue as
    // the separate worker. Its only inference interface is this pair of pipes.
    internal sealed class ModelHost : IDisposable
    {
        readonly List<FileStream> files=new List<FileStream>();
        readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly DispatcherTimer monitor=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        readonly PeerLink parent;
        readonly ChatWindow chat;
        readonly string temp=Path.Combine(Path.GetTempPath(),"Arcane-host-"+Guid.NewGuid().ToString("N"));
        internal readonly PeerLink Link;
        internal readonly BrowserModel Model;
        internal object State { get; private set; }
        internal bool Stopped { get; private set; }
        internal event Action Changed;
        Process worker;
        StreamWriter pipe;
        CancellationTokenSource active;
        int turn;

        internal ModelHost(ChatWindow chat,PeerLink parent,BrowserModel selected) {
            this.chat=chat;
            this.parent=parent;
            Link=parent.ForSharing();
            Model=selected;
            monitor.Tick+=(_,e)=>{ if (!parent.Running || !Link.Running || worker.HasExited) Dispose(); };
        }

        internal async Task Start(string path,IProgress<string> progress,CancellationToken cancel) {
            await Link.Connect(null,Link.Saved ? null : parent.Invite,progress,cancel,path);
            if (Stopped || !parent.Running) { Link.Dispose(); throw new OperationCanceledException(); }
            cancel.ThrowIfCancellationRequested();
            progress.Report("Starting the shared model…");
            Directory.CreateDirectory(temp);
            foreach (var script in new[]{"work.cjs","worker.cjs","host.cjs"}) {
                var file=new FileStream(Path.Combine(temp,script),FileMode.CreateNew,FileAccess.Write,FileShare.Read,
                    4096,FileOptions.DeleteOnClose);
                files.Add(file);
                var data=SpeechPack.Resource(script);
                file.Write(data,0,data.Length);
                file.Flush();
            }
            const string launch="import('@vdoninja/ninja-p2p/agent-state').then(api=>require(process.argv[1]).main(api)).catch(()=>process.exit(1))";
            var start=new ProcessStartInfo {
                FileName=Link.Node,WorkingDirectory=Path.GetDirectoryName(Link.Node),
                Arguments="-e "+AppConnection.Quote(launch)+" "+AppConnection.Quote(Path.Combine(temp,"host.cjs")),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
            };
            PeerLink.CleanEnvironment(start);
            AppConnection.PlainInput();
            worker=Process.Start(start);
            worker.BeginErrorReadLine();
            pipe=new StreamWriter(worker.StandardInput.BaseStream,new UTF8Encoding(false)) {AutoFlush=true};
            // Only a display name crosses the pairing protocol. The protected
            // local record above binds resumption to the selected file path.
            string name=Regex.Replace(Model.Name,@"[^a-zA-Z0-9._+-]","-").Trim('-','.','_','+');
            if (name.Length==0) name="Arcane";
            Send(new {home=Link.Home,model=name.Substring(0,Math.Min(128,name.Length))});
            _=Read();
            await Task.WhenAny(ready.Task,Task.Delay(15000,cancel));
            cancel.ThrowIfCancellationRequested();
            if (!ready.Task.IsCompleted || !ready.Task.Result || Stopped) throw new IOException();
            monitor.Start();
        }

        internal void Send(object message) {
            var writer=pipe;
            if (Stopped || writer==null) return;
            try { writer.WriteLine(Json.Write(message)); }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { Dispose(); }
        }

        async Task Read() {
            try {
                while (!Stopped) {
                    string line=await worker.StandardOutput.ReadLineAsync();
                    if (line==null || Stopped) break;
                    var msg=Json.Read(line);
                    string type=Json.Str(msg,"type");
                    if (type=="state") {
                        State=msg;
                        ready.TrySetResult(true);
                        Changed?.Invoke();
                    } else {
                        int id=Convert.ToInt32(Json.Get(msg,"id"));
                        if (type=="cancel" && id==turn) active?.Cancel();
                        if (type=="ask") _=Answer(id,Json.Str(msg,"prompt"),Json.Flag(msg,"live"));
                    }
                }
            } catch (Exception) { /* A closed or invalid pipe stops the share. */ }
            finally { Dispose(); }
        }

        async Task Answer(int id,string prompt,bool live) {
            if (active!=null || string.IsNullOrWhiteSpace(prompt) || prompt.Length>2000) {
                Send(new {type="reply",id});
                return;
            }
            turn=id;
            using (var source=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
                active=source;
                string value=null;
                try {
                    var partial=new Progress<string>(part=>{
                        if (turn==id && active==source && !Stopped && part.Length<=2000)
                            Send(new {type="part",id,value=part});
                    });
                    value=await chat.AnswerPeer(Model,prompt,live ? partial : null,source.Token);
                } catch (Exception) { /* Never send diagnostics or a partial answer as a result. */ }
                finally {
                    active=null;
                    Send(new {type="reply",id,value=source.IsCancellationRequested ? null : value});
                }
            }
        }

        public void Dispose() {
            if (Stopped) return;
            Stopped=true;
            ready.TrySetResult(false);
            monitor.Stop();
            active?.Cancel();
            try {
                if (worker!=null && !worker.HasExited) {
                    worker.StandardInput.Close();
                    if (!worker.WaitForExit(900)) { worker.Kill(); worker.WaitForExit(); }
                }
            } catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
            finally {
                pipe?.Dispose();
                pipe=null;
                worker?.Dispose();
                foreach (var file in files) file.Dispose();
                try { Directory.Delete(temp); } catch (IOException) {} catch (UnauthorizedAccessException) {}
                Link.Dispose();
                Changed?.Invoke();
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        internal ModelHost Sharing;
        internal async Task<string> AnswerPeer(BrowserModel selected,string prompt,IProgress<string> live,CancellationToken token) {
            while (Busy || Editing) await Task.Delay(180,token);
            if (Sharing?.Model!=selected || Sharing.Stopped || selected!=browserModel || server!=null || closing)
                throw new OperationCanceledException();
            var request=new ChatRequest(Json.Read(Json.Write(new {
                messages=new[]{new {role="user",content=prompt}},max_tokens=256
            })),selected);
            if (live!=null) {
                string soFar="";
                request.Delta=part=>live.Report(soFar+=part);
            }
            await ServeChat(request,token,"Answering a paired PC…");
            return request.Reason=="stop" ? request.Answer.Trim() : null;
        }
    }
}
