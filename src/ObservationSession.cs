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
        internal bool Actionable {get;}
        internal bool Follow {get;}
        internal bool? Selected {get;}

        internal bool SameObservation(ObservedControl other) =>
            other!=null && Id==other.Id && Role==other.Role && Name==other.Name &&
            Checked==other.Checked && Disabled==other.Disabled && Selected==other.Selected && Actionable==other.Actionable &&
            Follow==other.Follow;

        internal ObservedControl(IDictionary<string,object> node,bool navigating=false,bool guiding=false)
        {
            Name=Json.Str(node,"name");
            Role=Json.Str(node,"role");
            if (node.Keys.Except(Fields).Any(k=>!(navigating && k=="actionable") && !(guiding && k=="follow")) ||
                !(Json.Get(node,"id") is int id) || id<=0 ||
                Name==null || Name.Length>1024 || string.IsNullOrWhiteSpace(Role) || Role.Length>64)
                throw new InvalidDataException();
            Id=id;
            if (node.TryGetValue("checked",out object state)) {
                if (state is bool value) Checked=value ? "true" : "false";
                else if (Equals(state,"mixed")) Checked="mixed";
                else throw new InvalidDataException();
            }
            Disabled=Flag(node,"disabled") ?? false;
            // Older observer packs exposed radio state without supporting
            // selection. Require an explicit capability on these controls.
            Actionable=Flag(node,"actionable") ?? (Role!="radio" && Role!="option" && Role!="dropdown");
            Selected=Flag(node,"selected");
            Follow=Flag(node,"follow") ?? false;
            if (Follow && (Disabled || !Actionable || Checked!=null ||
                !(Role=="link" || (Role=="tab" && Selected==false)))) throw new InvalidDataException();
        }

        static bool? Flag(IDictionary<string,object> node,string key)
        {
            if (!node.TryGetValue(key,out object value)) return null;
            if (value is bool flag) return flag;
            throw new InvalidDataException();
        }
    }

    // One selected target per child. Only the latest complete scene supplies readable IDs.
    internal sealed class ObservationSession : IDisposable
    {
        readonly string kind;
        readonly Func<string,CancellationToken,Task<string>> exchange;
        readonly Lazy<Task> close;
        readonly SemaphoreSlim serial=new SemaphoreSlim(1,1);
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        int disposed;
        int sequence,revision;
        string document;
        bool assisted,navigating;
        internal string Origin {get; private set;}
        internal bool Browser => kind=="browser";
        internal bool WindowLayers {get;}
        internal string Layer {get; private set;}
        internal string LayerLabel => Layer=="dialog" ? " \u00b7 Modal dialog" : Layer=="menu" ? " \u00b7 Open menu" : "";
        internal bool Guiding {get; private set;}
        internal string[] ScrollDirections {get; private set;}=Array.Empty<string>();
        IReadOnlyList<ObservedControl> published;
        internal IReadOnlyList<ObservedControl> CurrentScene => published;
        internal string Document => document;
        internal int Revision => revision;
        Dictionary<int,ObservedControl> controls=new Dictionary<int,ObservedControl>();

        internal ObservationSession(string kind,Func<string,CancellationToken,Task<string>> exchange,Func<Task> close,
            bool windowLayers=false)
        {
            if (kind!="browser" && kind!="window") throw new ArgumentException("Unknown observation target.",nameof(kind));
            if (windowLayers && kind!="window") throw new ArgumentException("Choose a Windows target.");
            WindowLayers=windowLayers;
            this.kind=kind;
            this.exchange=exchange ?? throw new ArgumentNullException(nameof(exchange));
            this.close=new Lazy<Task>(close);
        }

        internal Task StartAsync(CancellationToken token) => Start(1,token);
        internal Task StartAssistedAsync(CancellationToken token) => Start(2,token);

        internal static bool WebAddress(string url) =>
            !string.IsNullOrWhiteSpace(url) && url.Length<=1800 && !url.Any(c=>char.IsControl(c) || char.IsWhiteSpace(c)) &&
            !url.Contains("\\") && System.Text.Encoding.UTF8.GetByteCount(Json.Write(url))<=3950 &&
            Uri.TryCreate(url,UriKind.Absolute,out var address) && address.UserInfo.Length==0 && address.Port!=0 &&
            (address.Scheme=="http" || address.Scheme=="https") && address.Host.Length>0 &&
            !Regex.IsMatch(url,@"\Ahttps?://[^/?#]*@",RegexOptions.IgnoreCase);

        internal Task StartNavigationAsync(CancellationToken token,string url=null)
            => StartBrowserOrWindow(3,token,url);

        internal Task StartGuideAsync(CancellationToken token,string url=null)
            => StartBrowserOrWindow(4,token,url);

        Task StartBrowserOrWindow(int version,CancellationToken token,string url)
        {
            if (url!=null && (kind!="browser" || !WebAddress(url)))
                throw new ArgumentException("Enter an HTTP or HTTPS address without credentials.");
            return Start(version,token,url);
        }

        Task Start(int version,CancellationToken token,string url=null) =>
            Request(token,requestId=>url==null ? (object)new {requestId,op="hello",version} :
                new {requestId,op="hello",version,url},result=>{
                string[] allowed=version==4 ? new[]{"scene","read","apply","activate","suggest","scroll","follow"} :
                    version==3 ? new[]{"scene","read","apply","activate","suggest","scroll"} :
                    version==2 ? new[]{"scene","read","apply"} : new[]{"scene","read"};
                if ((WindowLayers && version!=4) || result.Count!=3 || !Equals(Json.Get(result,"version"),version) || Json.Str(result,"kind")!=kind ||
                    !(Json.Get(result,"operations") is object[] ops) || !ops.SequenceEqual(allowed))
                    throw new InvalidDataException();
                assisted=version==2;
                navigating=version>=3;
                Guiding=version==4;
                return true;
            },hello:true);

        internal Task<ObservedControl> SuggestAsync(string text,CancellationToken token)
        {
            if (!navigating || string.IsNullOrWhiteSpace(text) || text.Length>512) throw new InvalidOperationException();
            return Request<ObservedControl>(token,requestId=>new {requestId,op="suggest",document,revision,text},result=>{
                if (result.Count!=1 || !result.TryGetValue("id",out object choice)) throw new InvalidDataException();
                if (choice==null) return null;
                if (!(choice is int id) || !controls.TryGetValue(id,out var match)) throw new InvalidDataException();
                return match;
            });
        }

        internal Task<string> ApplyAsync(ControlRequest change,CancellationToken token)
        {
            if (!assisted || change==null || change.IsRead) throw new InvalidOperationException();
            return Dispatch(change.Target,change.Checked.HasValue ? (object)change.Checked.Value : change.Text,token);
        }

        internal Task<string> NavigateAsync(NavigationStep step,CancellationToken token)
        {
            if (!navigating || step==null) throw new InvalidOperationException();
            if (step.ScrollScene!=null) {
                if (!Browser || (step.Operation!="up" && step.Operation!="down")) throw new InvalidOperationException();
                return Dispatch(null,null,token,step);
            }
            if (step.Target==null || !step.Target.Actionable) throw new InvalidOperationException();
            switch (step.Operation) {
                case "activate": return Dispatch(step.Target,null,token);
                case "fill":
                    if (step.Text==null) throw new InvalidOperationException();
                    return Dispatch(step.Target,step.Text,token);
                case "on": case "off": return Dispatch(step.Target,step.Operation=="on",token);
                default: throw new InvalidOperationException();
            }
        }

        internal Task<string> FollowAsync(ObservedControl target,CancellationToken token)
        {
            if (!Guiding || target?.Follow!=true || !NavigationChoices.Candidate(target) ||
                target.Role!=(Browser?"link":"tab")) throw new InvalidOperationException();
            return Dispatch(target,null,token,follow:true);
        }

        // Issue each grant at dispatch, never during planning. The child
        // rechecks its target before consuming it. Stop revokes both events.
        async Task<string> Dispatch(ObservedControl target,object value,CancellationToken token,NavigationStep scroll=null,bool follow=false)
        {
            bool activate=value==null;
            string permit=Guid.NewGuid().ToString("N");
            string name=@"Local\ArcaneAssist-"+permit;
            long expires=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+3000;
            bool needsPreparation=kind=="window" || activate || value is string;
            using (var grant=new EventWaitHandle(true,EventResetMode.AutoReset,name,out bool created))
            using (var prepare=new EventWaitHandle(needsPreparation,EventResetMode.AutoReset,@"Local\ArcanePrepare-"+permit,out bool fresh))
            using (var revoke=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token)) {
                if (!created || !fresh) throw new InvalidOperationException();
                using (revoke.Token.Register(()=>{ grant.Reset(); prepare.Reset(); })) {
                    return await Request(revoke.Token,requestId=>{
                        if (scroll!=null && scroll.ScrollScene!=published) throw new InvalidDataException();
                        published=null;
                        if (scroll!=null) {
                            controls.Clear();
                            return new {requestId,op="scroll",document,revision,direction=scroll.Operation,permit,expires};
                        }
                        int id=target.Id;
                        if (!controls.TryGetValue(id,out var node) || node!=target)
                            throw new InvalidDataException();
                        controls.Clear();
                        if (activate) return new {requestId,op=follow?"follow":"activate",document,revision,id,permit,expires};
                        return new {requestId,op="apply",document,revision,id,value,permit,expires};
                    },result=>{
                        string status=Json.Str(result,"status");
                        if (result.Count!=1 || (status!=(activate ? "dispatched" : "verified") && status!="unchanged" &&
                            status!="withheld" && status!="unknown")) throw new InvalidDataException();
                        if (status!="unknown") {
                            bool changed=status=="verified" || status=="dispatched";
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
            if (navigating || kind!=(source ? "browser" : "window") || assisted==source || !serial.Wait(0)) return null;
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
            bool replaced=document!=null && document!=next;
            string origin=Json.Str(result,"origin");
            string layer=Json.Str(result,"layer");
            bool directions=Guiding && Browser;
            if (result.Count!=(directions || WindowLayers ? 5 : navigating ? 4 : 3) || next==null || !Regex.IsMatch(next,@"\A[A-Za-z0-9_-]{1,128}\z") ||
                (replaced && (!navigating || kind!="browser")) || !(Json.Get(result,"revision") is int number) ||
                number<0 || (!replaced && number<revision) || !(Json.Get(result,"nodes") is object[] nodes) || nodes.Length>4096)
                throw new InvalidDataException();
            if (WindowLayers ? (layer!="window" && layer!="menu" && layer!="dialog") ||
                (Layer!=null && Layer!=layer && revision==number) : result.ContainsKey("layer"))
                throw new InvalidDataException();
            if (navigating && ((kind=="window" ? origin!="" : origin!="about:blank" &&
                (!WebAddress(origin) || new Uri(origin).GetLeftPart(UriPartial.Authority)!=origin)) ||
                (!replaced && document!=null && origin!=Origin))) throw new InvalidDataException();

            if (directions) {
                if (!(Json.Get(result,"scroll") is object[] options) || options.Length>2 ||
                    options.Any(o=>!Equals(o,"up") && !Equals(o,"down")) || options.Distinct().Count()!=options.Length)
                    throw new InvalidDataException();
                ScrollDirections=options.Cast<string>().ToArray();
            }
            var scene=nodes.Select(node=>new ObservedControl(Json.Map(node),navigating,Guiding)).ToList();
            if (scene.Any(n=>n.Follow && n.Role!=(Browser?"link":"tab"))) throw new InvalidDataException();
            controls=scene.ToDictionary(node=>node.Id); // Reject duplicate IDs before publishing any controls.
            document=next;
            Origin=origin;
            Layer=layer;
            revision=number;
            return published=scene.AsReadOnly();
        }

        internal Task<ObservedControl> ReadAsync(int id,CancellationToken token) =>
            Request(token,requestId=>{
                if (!controls.ContainsKey(id)) throw new InvalidDataException();
                return new {requestId,op="read",document,id};
            },result=>{
                var expected=controls[id];
                var node=new ObservedControl(result,navigating,Guiding);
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

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { lifetime.Cancel(); } catch { }
            // Keep lifetime/serial undisposed so in-flight linked tokens and finally { serial.Release(); }
            // never throw ObjectDisposedException (no WaitHandle is accessed).
        }
    }
}
