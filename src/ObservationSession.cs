using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class ObservedControl
    {
        static readonly string[] Fields={"id","name","role","checked","disabled","selected"};

        internal int Id {get;}
        internal string Name {get;}
        internal string Role {get;}
        internal string Checked {get;}
        internal bool Disabled {get;}
        internal bool? Selected {get;}

        internal bool SameObservation(ObservedControl other) =>
            other!=null && Id==other.Id && Role==other.Role && Name==other.Name &&
            Checked==other.Checked && Disabled==other.Disabled && Selected==other.Selected;

        internal ObservedControl(IDictionary<string,object> node)
        {
            Name=Json.Str(node,"name");
            Role=Json.Str(node,"role");
            if (node.Keys.Except(Fields).Any() || !(Json.Get(node,"id") is int id) || id<=0 ||
                Name==null || Name.Length>1024 || string.IsNullOrWhiteSpace(Role) || Role.Length>64)
                throw new InvalidDataException();
            Id=id;
            if (node.TryGetValue("checked",out object state)) {
                if (state is bool value) Checked=value ? "true" : "false";
                else if (Equals(state,"mixed")) Checked="mixed";
                else throw new InvalidDataException();
            }
            Disabled=Flag(node,"disabled") ?? false;
            Selected=Flag(node,"selected");
        }

        static bool? Flag(IDictionary<string,object> node,string key)
        {
            if (!node.TryGetValue(key,out object value)) return null;
            if (value is bool flag) return flag;
            throw new InvalidDataException();
        }
    }

    // One selected target per child. Only the latest complete scene supplies readable IDs.
    internal sealed class ObservationSession
    {
        readonly string kind;
        readonly Func<string,CancellationToken,Task<string>> exchange;
        readonly Lazy<Task> close;
        readonly SemaphoreSlim serial=new SemaphoreSlim(1,1);
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        int sequence,revision;
        string document;
        bool assisted;
        Dictionary<int,ObservedControl> controls=new Dictionary<int,ObservedControl>();

        internal ObservationSession(string kind,Func<string,CancellationToken,Task<string>> exchange,Func<Task> close)
        {
            if (kind!="browser" && kind!="window") throw new ArgumentException("Unknown observation target.",nameof(kind));
            this.kind=kind;
            this.exchange=exchange ?? throw new ArgumentNullException(nameof(exchange));
            this.close=new Lazy<Task>(close);
        }

        internal Task StartAsync(CancellationToken token) => Start(false,token);
        internal Task StartAssistedAsync(CancellationToken token) => Start(true,token);

        Task Start(bool assist,CancellationToken token) =>
            Request(token,requestId=>new {requestId,op="hello",version=assist ? 2 : 1},result=>{
                string[] allowed=assist ? new[]{"scene","read","apply"} : new[]{"scene","read"};
                if (result.Count!=3 || !Equals(Json.Get(result,"version"),assist ? 2 : 1) || Json.Str(result,"kind")!=kind ||
                    !(Json.Get(result,"operations") is object[] ops) || !ops.SequenceEqual(allowed))
                    throw new InvalidDataException();
                assisted=assist;
                return true;
            },hello:true);

        // Only the one-shot confirmation handler calls this. The helper consumes
        // the event after preflight. Stop invalidates even a queued dispatch.
        internal async Task<string> ApplyAsync(ControlRequest change,CancellationToken token)
        {
            if (!assisted || change==null || change.IsRead) throw new InvalidOperationException();
            string permit=Guid.NewGuid().ToString("N");
            string name=@"Local\ArcaneAssist-"+permit;
            long expires=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+3000;
            bool needsPreparation=kind=="window" || change.Text!=null;
            using (var grant=new EventWaitHandle(true,EventResetMode.AutoReset,name,out bool created))
            using (var prepare=new EventWaitHandle(needsPreparation,EventResetMode.AutoReset,@"Local\ArcanePrepare-"+permit,out bool fresh))
            using (var revoke=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token)) {
                if (!created || !fresh) throw new InvalidOperationException();
                using (revoke.Token.Register(()=>{ grant.Reset(); prepare.Reset(); })) {
                    return await Request(revoke.Token,requestId=>{
                        int id=change.Target.Id;
                        if (!controls.TryGetValue(id,out var node) || node!=change.Target)
                            throw new InvalidDataException();
                        controls.Clear();
                        object value=change.Checked.HasValue ? (object)change.Checked.Value : change.Text;
                        return new {requestId,op="apply",document,revision,id,value,permit,expires};
                    },result=>{
                        string status=Json.Str(result,"status");
                        if (result.Count!=1 || (status!="verified" && status!="unchanged" &&
                            status!="withheld" && status!="unknown")) throw new InvalidDataException();
                        if (status!="unknown") {
                            bool changed=status=="verified";
                            if (grant.WaitOne(0)==changed || (needsPreparation && prepare.WaitOne(0)==changed))
                                throw new InvalidDataException();
                        }
                        return status;
                    }).ConfigureAwait(false);
                }
            }
        }

        internal Task<IReadOnlyList<ObservedControl>> SceneAsync(CancellationToken token) =>
            Request(token,requestId=>new {requestId,op="scene"},AcceptScene);

        internal CancellationToken Closed => lifetime.Token;

        internal IReadOnlyList<ObservedControl> DraftScene(bool source)
        {
            if (kind!=(source ? "browser" : "window") || assisted==source || !serial.Wait(0)) return null;
            try { return lifetime.IsCancellationRequested ? null : controls.Values.ToArray(); }
            finally { serial.Release(); }
        }

        // Recheck the full scene so a newly ambiguous name also invalidates review.
        // Only an identical response can retain the original approved references.
        internal Task<bool> RecheckDraftAsync(ObservedControl selected,CancellationToken token) =>
            Request(token,requestId=>new {requestId,op="scene"},result=>{
                var before=controls;
                int number=revision;
                if (!before.TryGetValue(selected.Id,out var node) || node!=selected) return false;
                var scene=AcceptScene(result);
                if (revision!=number || before.Count!=scene.Count ||
                    scene.Any(item=>!before.TryGetValue(item.Id,out var old) || !item.SameObservation(old))) return false;
                controls=before;
                return true;
            });

        IReadOnlyList<ObservedControl> AcceptScene(IDictionary<string,object> result)
        {
            string next=Json.Str(result,"document");
            if (result.Count!=3 || next==null || !Regex.IsMatch(next,@"\A[A-Za-z0-9_-]{1,128}\z") ||
                (document!=null && document!=next) || !(Json.Get(result,"revision") is int number) ||
                number<revision || !(Json.Get(result,"nodes") is object[] nodes) || nodes.Length>4096)
                throw new InvalidDataException();

            var scene=nodes.Select(node=>new ObservedControl(Json.Map(node))).ToList();
            controls=scene.ToDictionary(node=>node.Id); // Reject duplicate IDs before publishing any controls.
            document=next;
            revision=number;
            return scene.AsReadOnly();
        }

        internal Task<ObservedControl> ReadAsync(int id,CancellationToken token) =>
            Request(token,requestId=>{
                if (!controls.ContainsKey(id)) throw new InvalidDataException();
                return new {requestId,op="read",document,id};
            },result=>{
                var expected=controls[id];
                var node=new ObservedControl(result);
                if (node.Id!=id || node.Name!=expected.Name || node.Role!=expected.Role) throw new InvalidDataException();
                return node;
            });

        async Task<T> Request<T>(CancellationToken token,Func<int,object> request,
            Func<IDictionary<string,object>,T> accept,bool hello=false)
        {
            using (var linked=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token)) {
                var stop=linked.Token;
                await serial.WaitAsync(stop).ConfigureAwait(false);
                try {
                    stop.ThrowIfCancellationRequested();
                    if (hello!=(sequence==0)) throw new InvalidOperationException();
                    int requestId=checked(++sequence);
                    var line=await ExchangeAsync(Json.Write(request(requestId)),stop).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(line) || line.Contains("\n") || line.Contains("\r")) throw new InvalidDataException();
                    // The local child serializes these records. Json.Read collapses duplicate object keys.
                    var reply=Json.Map(Json.Read(line));
                    if (reply.Count!=2 || !Equals(Json.Get(reply,"requestId"),requestId)) throw new InvalidDataException();
                    var result=accept(Json.Map(Json.Get(reply,"result")));
                    stop.ThrowIfCancellationRequested();
                    return result;
                } catch (Exception) {
                    bool cancelled=stop.IsCancellationRequested;
                    await CloseAsync().ConfigureAwait(false);
                    if (cancelled) throw new OperationCanceledException(stop);
                    // Neither raw replies nor parser/transport diagnostics should reach the caller.
                    throw new IOException("Could not verify the observation. Reopen the selected target.");
                } finally { serial.Release(); }
            }
        }

        // A delayed pipe reply cannot hold Stop open or complete a cancelled read.
        async Task<string> ExchangeAsync(string request,CancellationToken stop)
        {
            var reply=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Receive()
            {
                try { reply.TrySetResult(await exchange(request,stop).ConfigureAwait(false)); }
                catch (Exception) { reply.TrySetResult(null); }
            }
            using (stop.Register(()=>reply.TrySetCanceled())) {
                stop.ThrowIfCancellationRequested();
                _=Receive();
                return await reply.Task.ConfigureAwait(false);
            }
        }

        internal async Task CloseAsync()
        {
            try {
                try { lifetime.Cancel(); }
                finally { await close.Value.ConfigureAwait(false); }
            } catch (Exception) { throw new IOException("Could not close the observation session."); }
        }
    }
}
