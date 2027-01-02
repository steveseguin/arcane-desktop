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
        readonly object pipeLock=new object();
        internal readonly PeerLink Link;
        internal readonly BrowserModel Model;
        internal readonly ArcaneServer Upstream;
        internal bool IsRemoteBacked => Upstream!=null;
        internal object State { get; private set; }
        internal bool Stopped => Volatile.Read(ref stopped)!=0;
        internal event Action Changed;
        Process worker;
        StreamWriter pipe;
        CancellationTokenSource active;
        int stopped;
        int turn;

        internal ModelHost(ChatWindow chat,PeerLink parent,BrowserModel selected)
            : this(chat,parent,selected,null) { }

        internal ModelHost(ChatWindow chat,PeerLink parent,ArcaneServer upstream)
            : this(chat,parent,BuildUpstreamModel(upstream),upstream) { }

        ModelHost(ChatWindow chat,PeerLink parent,BrowserModel selected,ArcaneServer upstream) {
            this.chat=chat;
            this.parent=parent;
            Link=parent.ForSharing();
            Model=selected;
            Upstream=upstream;
            monitor.Tick+=(_,e)=>{ if (Stopped || !parent.Running || !Link.Running || WorkerExited()) Dispose(); };
        }

        bool WorkerExited() {
            var current=worker;
            if (current==null) return true;
            try { return current.HasExited; }
            catch (InvalidOperationException) { return true; }
        }

        internal static BrowserModel BuildUpstreamModel(ArcaneServer upstream) {
            if (upstream==null) throw new ArgumentNullException(nameof(upstream));
            if (string.IsNullOrWhiteSpace(upstream.Model))
                throw new InvalidOperationException("Connect to an Arcane server with a loaded model before sharing.");
            return new BrowserModel(upstream.Model,upstream.Arch ?? "arcane",upstream.Caps);
        }

        // Stable pairing identity key for remote 1x/6x B70 ArcaneServer shares (binds approvals to server+model).
        internal static string RemoteShareKey(ArcaneServer upstream) {
            if (upstream==null || string.IsNullOrWhiteSpace(upstream.Model))
                throw new ArgumentException("Connected ArcaneServer with a loaded model is required.",nameof(upstream));
            return "server:"+upstream.Address+"#"+upstream.Model.Trim();
        }

        internal static bool CanShareTarget(
            BrowserModel selected,
            BrowserModel activeLocal,
            ArcaneServer activeServer,
            ArcaneServer boundUpstream,
            bool stopped,
            bool closing) {
            if (stopped || closing) return false;
            if (boundUpstream!=null)
                return ReferenceEquals(activeServer,boundUpstream) && !string.IsNullOrWhiteSpace(boundUpstream.Model);
            return activeServer==null && selected!=null && ReferenceEquals(selected,activeLocal);
        }

        internal bool IsTargetActive(BrowserModel activeLocal,string activeModelPath,ArcaneServer activeServer,bool appsAllowed) {
            if (!appsAllowed || Stopped) return false;
            if (Upstream!=null)
                return ReferenceEquals(activeServer,Upstream) && !string.IsNullOrWhiteSpace(Upstream.Model);
            return activeServer==null && ReferenceEquals(Model,activeLocal) && activeModelPath!=null;
        }

        internal static async Task<string> AnswerViaUpstreamAsync(
            ArcaneServer upstream,
            string prompt,
            IProgress<string> live,
            CancellationToken token,
            int maxTokens=512) {
            if (upstream==null) throw new ArgumentNullException(nameof(upstream));
            if (string.IsNullOrWhiteSpace(prompt)) throw new ArgumentException("Prompt is required.",nameof(prompt));
            token.ThrowIfCancellationRequested();
            var turns=new List<Turn> { new Turn("user",prompt) };
            var reply=new Turn("assistant","");
            var opt=new Generation();
            string soFar="";
            await upstream.Generate(turns,maxTokens,opt,reply,(chunk,thought)=>{
                if (thought || string.IsNullOrEmpty(chunk)) return;
                reply.Text+=chunk;
                if (live!=null) {
                    soFar+=chunk;
                    live.Report(soFar);
                }
            },token).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(upstream.Status) && string.IsNullOrWhiteSpace(reply.Text))
                return null;
            return string.IsNullOrWhiteSpace(reply.Text) ? null : reply.Text.Trim();
        }

        internal Task StartRemote(IProgress<string> progress,CancellationToken cancel) {
            if (Upstream==null) throw new InvalidOperationException("StartRemote requires an ArcaneServer-backed ModelHost.");
            return Start(RemoteShareKey(Upstream),progress,cancel);
        }

        internal async Task Start(string path,IProgress<string> progress,CancellationToken cancel) {
            await Link.Connect(null,Link.Saved ? null : parent.Invite,progress,cancel,path);
            if (Stopped || !parent.Running) { Dispose(); throw new OperationCanceledException(); }
            try {
                cancel.ThrowIfCancellationRequested();
                progress.Report("Starting the shared model\u2026");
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
                if (worker==null) throw new IOException("Could not start the shared model worker.");
                worker.BeginErrorReadLine();
                lock (pipeLock) {
                    pipe=new StreamWriter(worker.StandardInput.BaseStream,new UTF8Encoding(false)) {AutoFlush=true};
                }
                // Only a display name crosses the pairing protocol. The protected
                // local record above binds resumption to the selected file path or remote server key.
                string name=Regex.Replace(Model?.Name ?? "Arcane",@"[^a-zA-Z0-9._+-]","-").Trim('-','.','_','+');
                if (name.Length==0) name="Arcane";
                Send(new {home=Link.Home,model=name.Substring(0,Math.Min(128,name.Length))});
                _=Read();
                await Task.WhenAny(ready.Task,Task.Delay(15000,cancel));
                cancel.ThrowIfCancellationRequested();
                if (!ready.Task.IsCompleted || !ready.Task.Result || Stopped) throw new IOException();
                monitor.Start();
            } catch {
                Dispose();
                throw;
            }
        }

        internal void Send(object message) {
            bool failed=false;
            lock (pipeLock) {
                if (Stopped || pipe==null) return;
                try { pipe.WriteLine(Json.Write(message)); }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { failed=true; }
            }
            if (failed) Dispose();
        }

        async Task Read() {
            try {
                while (!Stopped) {
                    var currentWorker=worker;
                    if (currentWorker==null) break;
                    string line=await currentWorker.StandardOutput.ReadLineAsync();
                    if (line==null || Stopped) break;
                    var msg=Json.Read(line);
                    string type=Json.Str(msg,"type");
                    if (type=="state") {
                        State=msg;
                        ready.TrySetResult(true);
                        Changed?.Invoke();
                    } else {
                        int id=Convert.ToInt32(Json.Get(msg,"id"));
                        if (type=="cancel" && id==Volatile.Read(ref turn)) {
                            var current=Volatile.Read(ref active);
                            try { current?.Cancel(); } catch (ObjectDisposedException) { }
                        }
                        if (type=="ask") _=Answer(id,Json.Str(msg,"prompt"),Json.Flag(msg,"live"));
                    }
                }
            } catch (Exception) { /* A closed or invalid pipe stops the share. */ }
            finally { Dispose(); }
        }

        async Task Answer(int id,string prompt,bool live) {
            if (string.IsNullOrWhiteSpace(prompt) || prompt.Length>2000) {
                Send(new {type="reply",id});
                return;
            }
            using (var source=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
                if (Interlocked.CompareExchange(ref active,source,null)!=null) {
                    Send(new {type="reply",id});
                    return;
                }
                Volatile.Write(ref turn,id);
                string value=null;
                try {
                    var partial=new Progress<string>(part=>{
                        if (Volatile.Read(ref turn)==id && ReferenceEquals(Volatile.Read(ref active),source) && !Stopped && part!=null && part.Length<=2000)
                            Send(new {type="part",id,value=part});
                    });
                    value=await chat.AnswerPeer(Model,Upstream,prompt,live ? partial : null,source.Token);
                } catch (Exception) { /* Never send diagnostics or a partial answer as a result. */ }
                finally {
                    Interlocked.CompareExchange(ref active,null,source);
                    Send(new {type="reply",id,value=source.IsCancellationRequested ? null : value});
                }
            }
        }

        public void Dispose() {
            if (Interlocked.Exchange(ref stopped,1)!=0) return;
            ready.TrySetResult(false);
            monitor.Stop();
            var currentActive=Interlocked.Exchange(ref active,null);
            try { currentActive?.Cancel(); } catch (ObjectDisposedException) { }
            var currentWorker=worker;
            try {
                if (currentWorker!=null && !currentWorker.HasExited) {
                    try { currentWorker.StandardInput.Close(); }
                    catch (IOException) {}
                    catch (ObjectDisposedException) {}
                    catch (InvalidOperationException) {}
                    if (!currentWorker.WaitForExit(900)) {
                        currentWorker.Kill();
                        currentWorker.WaitForExit(3000);
                    }
                }
            } catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
            finally {
                lock (pipeLock) {
                    try { pipe?.Dispose(); } catch (IOException) {} catch (ObjectDisposedException) {}
                    pipe=null;
                }
                currentWorker?.Dispose();
                foreach (var file in files) {
                    try { file.Dispose(); } catch (IOException) {} catch (ObjectDisposedException) {}
                }
                files.Clear();
                try { if (Directory.Exists(temp)) Directory.Delete(temp,true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
                Link.Dispose();
                Changed?.Invoke();
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        internal ModelHost Sharing;

        internal Task<string> AnswerPeer(BrowserModel selected,string prompt,IProgress<string> live,CancellationToken token) =>
            AnswerPeer(selected,null,prompt,live,token);

        internal async Task<string> AnswerPeer(BrowserModel selected,ArcaneServer upstream,string prompt,IProgress<string> live,CancellationToken token) {
            while (Busy || Editing) await Task.Delay(180,token);
            var host=Sharing;
            var bound=upstream ?? host?.Upstream;
            if (host==null || !ModelHost.CanShareTarget(selected,browserModel,server,bound,host.Stopped,closing))
                throw new OperationCanceledException();
            if (bound!=null)
                return await ModelHost.AnswerViaUpstreamAsync(bound,prompt,live,token);
            var request=new ChatRequest(Json.Read(Json.Write(new {
                messages=new[]{new {role="user",content=prompt}},max_tokens=256
            })),selected);
            if (live!=null) {
                string soFar="";
                request.Delta=part=>live.Report(soFar+=part);
            }
            await ServeChat(request,token,"Answering a paired PC\u2026");
            return request.Reason=="stop" ? request.Answer.Trim() : null;
        }
    }
}
