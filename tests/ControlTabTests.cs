using ArcaneDesktop;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static class ControlTabTests
{
    static readonly CancellationToken None=CancellationToken.None;
    static readonly string Hello=Json.Write(new {requestId=1,op="hello",version=1});
    static readonly string Welcome=Json.Write(new {requestId=1,result=new {version=1,kind="browser",operations=new[]{"scene","read"}}});
    static byte[] Frame(byte[] data) => BitConverter.GetBytes(data.Length).Concat(data).ToArray();
    static byte[] Frame(string text) => Frame(Encoding.UTF8.GetBytes(text));
    static byte[] Offer(string origin="https://example.org") => Frame(Json.Write(new {version=1,origin}));

    static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception("Tab connection: "+name);
    }

    static async Task Reject<T>(Task task) where T:Exception
    {
        Check(await Task.WhenAny(task,Task.Delay(2500))==task,"operation hung");
        try { await task; }
        catch (T) { return; }
        throw new Exception("Expected "+typeof(T).Name);
    }

    // Fragment every prefix and payload. An empty queue blocks like Chrome's stdin.
    sealed class Input : MemoryStream
    {
        readonly BlockingCollection<byte[]> chunks=new BlockingCollection<byte[]>();
        byte[] chunk;
        int index;
        internal void Send(byte[] bytes) => chunks.Add(bytes);
        internal void Eof() => chunks.CompleteAdding();
        public override int Read(byte[] buffer,int offset,int count)
        {
            if (chunk==null || index==chunk.Length) {
                if (!chunks.TryTake(out chunk,Timeout.Infinite)) return 0;
                index=0;
            }
            int take=Math.Min(2,Math.Min(count,chunk.Length-index));
            Buffer.BlockCopy(chunk,index,buffer,offset,take);
            index+=take;
            return take;
        }
        protected override void Dispose(bool disposing) { if (disposing) Eof(); base.Dispose(disposing); }
    }

    sealed class Output : MemoryStream
    {
        internal Action<string> Receive;
        internal int Writes;
        public override void Write(byte[] buffer,int offset,int count)
        {
            Writes++;
            Check(count>4 && count<=4100 && BitConverter.ToInt32(buffer,offset)==count-4,"outgoing size");
            Receive(new UTF8Encoding(false,true).GetString(buffer,offset+4,count-4));
        }
    }

    static async Task RoundTrip(bool extra)
    {
        var input=new Input();
        var output=new Output();
        var tab=new TabConnection(input,output);
        var ended=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        tab.Disconnected+=()=>ended.TrySetResult(true);
        string origin=extra ? "http://127.0.0.1:8080" : "https://[::1]:8443";
        input.Send(Offer(origin));
        Check(await tab.OfferAsync(None)==origin && output.Writes==0,"offer is passive");
        var node=new {id=4,role="heading",name="Résumé"};
        output.Receive=line=>{
            if (output.Writes==1 && line==Hello) input.Send(Frame(Welcome));
            else if (output.Writes==2 && line==Json.Write(new {requestId=2,op="scene"}))
                input.Send(Frame(Json.Write(new {requestId=2,result=new {document="doc",revision=1,nodes=new[]{node}}})));
            else if (output.Writes==3 && line==Json.Write(new {requestId=3,op="read",document="doc",id=4}))
                input.Send(Frame(Json.Write(new {requestId=3,result=node})));
            else throw new InvalidDataException();
        };
        var session=new ObservationSession("browser",tab.ExchangeAsync,tab.CloseAsync);
        await session.StartAsync(None);
        Check((await session.SceneAsync(None)).Single().Name==node.name &&
            (await session.ReadAsync(4,None)).Name==node.name,"version one scene and targeted read");
        if (extra) input.Send(new byte[]{1}); else input.Eof();
        Check(await Task.WhenAny(ended.Task,Task.Delay(2500))==ended.Task,"idle byte or EOF did not revoke the tab");
        await Reject<IOException>(tab.ExchangeAsync(Json.Write(new {requestId=4,op="scene"}),None));
        Check(output.Writes==3,"no output after disconnect");
        await session.CloseAsync();
    }

    static async Task Invalid()
    {
        foreach (var bytes in new[]{
            new byte[4],BitConverter.GetBytes(-1),BitConverter.GetBytes(1048577),Frame(new byte[]{0xff}),
            Frame("{}"),Frame("{\"version\":1,\"version\":1,\"origin\":\"https://example.org\"}"),
            Frame(Json.Write(new {version=2,origin="https://example.org"})),
            Frame(Json.Write(new {version=1,origin="https://example.org",title="extra"})),
            Offer("file:///test"),Offer("https://user@example.org"),Offer("https://example.org/"),
            Offer("https://example.org?q"),Offer("https://example.org#x"),Offer("https://héllo.example"),
            Offer("http://example.org:65536"),Offer("https://example.org\n")
        }) {
            var input=new Input();
            var output=new Output();
            var tab=new TabConnection(input,output);
            input.Send(bytes);
            await Reject<IOException>(tab.OfferAsync(None));
            Check(output.Writes==0,"invalid offer received a response");
            await tab.CloseAsync();
        }
        foreach (var bytes in new[]{new byte[]{1,0},new byte[]{3,0,0,0,123}})
            await Reject<IOException>(new TabConnection(new MemoryStream(bytes),Stream.Null).OfferAsync(None));

        foreach (var line in new[]{new string('a',4097),Hello+"\n",Json.Write(new {requestId=1,op="hello",version=2}),
            Json.Write(new {requestId=1,op="apply"}),Hello}) {
            var input=new Input();
            var output=new Output {Receive=_=>input.Send(Frame(Json.Write(new {requestId=2,result=new {}})))};
            var tab=new TabConnection(input,output);
            input.Send(Offer());
            await tab.OfferAsync(None);
            await Reject<IOException>(tab.ExchangeAsync(line,None));
            Check(output.Writes==(line==Hello ? 1 : 0),"invalid outgoing request or mismatched reply");
            await tab.CloseAsync();
        }
    }

    static async Task Interrupt()
    {
        var silent=new TabConnection(new Input(),Stream.Null,100);
        await Reject<TimeoutException>(silent.OfferAsync(None));
        await silent.CloseAsync();
        foreach (bool cancel in new[]{true,false}) {
            var input=new Input();
            var output=new Output();
            var tab=new TabConnection(input,output,cancel ? 10000 : 500);
            input.Send(Offer());
            await tab.OfferAsync(None);
            var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var stop=new CancellationTokenSource()) {
                output.Receive=_=>{
                    input.Send(Frame(Welcome));
                    entered.TrySetResult(true);
                    release.Task.Wait(4000); // A blocked write cannot publish even an early reply.
                };
                try {
                    var pending=tab.ExchangeAsync(Hello,stop.Token);
                    Check(await Task.WhenAny(entered.Task,Task.Delay(2000))==entered.Task,"writer did not start");
                    if (cancel) {
                        // The short timeout can expire before a busy dispatcher resumes.
                        await Reject<InvalidOperationException>(tab.ExchangeAsync(Hello,None));
                        stop.Cancel();
                        await Reject<OperationCanceledException>(pending);
                    } else await Reject<TimeoutException>(pending);
                    await Reject<IOException>(tab.ExchangeAsync(Hello,None));
                    Check(output.Writes==1,"no request replay");
                } finally {
                    release.TrySetResult(true);
                    await tab.CloseAsync();
                }
            }
        }
    }

    static async Task Inspector(bool stopBeforeRead)
    {
        var input=new Input();
        var requests=new ConcurrentQueue<string>();
        var output=new Output {Receive=requests.Enqueue};
        var tab=new TabConnection(input,output);
        var window=new TabInspector(tab) {Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        bool closed=false;
        window.Closed+=(_,e)=>closed=true;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(window,name);
        void Click(Button button) {
            window.UpdateLayout();
            Check(button.IsEnabled && button.IsVisible,"unavailable "+button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        try {
            window.Show();
            var origin=Find<TextBlock>("TabOrigin");
            var status=Find<TextBlock>("TabStatus");
            var read=Find<Button>("TabRead");
            var selected=Find<Button>("TabSelected");
            var rows=Find<ListBox>("TabRows");
            async Task Wait(Func<bool> ready,string step) {
                var timer=Stopwatch.StartNew();
                while (!ready()) {
                    Check(!closed && timer.ElapsedMilliseconds<5000,step+". "+status.Text);
                    await Task.Delay(15);
                }
            }
            async Task Reply(string expected,string result) {
                await Wait(()=>!requests.IsEmpty,"waiting for "+expected);
                Check(requests.TryDequeue(out var actual) && actual==expected,"expected "+expected);
                input.Send(Frame(result));
            }

            input.Send(Offer());
            await Wait(()=>origin.Text=="https://example.org" && read.IsEnabled,"origin offer");
            Check(output.Writes==0 && rows.Items.Count==0 && !selected.IsEnabled,"only the origin before approval");
            if (stopBeforeRead) {
                Click(Find<Button>("TabStop"));
                await Wait(()=>closed,"Stop");
                Check(output.Writes==0 && rows.Items.Count==0,"Stop before approval sends nothing");
                return;
            }

            var heading=new {id=4,role="heading",name="Preferences"};
            object Captions(bool value) => new {id=7,role="checkbox",name="Captions",@checked=value};
            Click(read);
            await Reply(Hello,Welcome);
            await Reply(Json.Write(new {requestId=2,op="scene"}),Json.Write(new {requestId=2,
                result=new {document="doc",revision=1,nodes=new[]{heading,Captions(false)}}}));
            await Wait(()=>read.IsEnabled && rows.Items.Count==2,"first scene");
            var unchanged=rows.Items[0];
            Check(unchanged.ToString().Contains(heading.name) && rows.Items[1].ToString().Contains("Captions") &&
                rows.Items[1].ToString().Contains(" unchecked"),"the approved scene projects both labels and checkbox state");
            rows.SelectedIndex=1;
            Click(selected);
            await Reply(Json.Write(new {requestId=3,op="read",document="doc",id=7}),
                Json.Write(new {requestId=3,result=Captions(true)}));
            await Wait(()=>read.IsEnabled,"selected reread");
            Check(rows.Items[0]==unchanged && rows.SelectedIndex==1 && rows.Items[1].ToString().Contains("Captions") &&
                rows.Items[1].ToString().Contains(" checked"),"only the selected checkbox is refreshed");
            Click(read);
            await Reply(Json.Write(new {requestId=4,op="scene"}),Json.Write(new {requestId=4,
                result=new {document="doc",revision=2,nodes=new[]{heading,Captions(false)}}}));
            await Wait(()=>read.IsEnabled,"changed row");
            Check(rows.Items[0]==unchanged && rows.SelectedIndex<0 && !selected.IsEnabled &&
                rows.Items[1].ToString().Contains(" unchecked"),"refresh replaces a state change and drops selection");
            var previous=rows.Items[1];
            Click(read);
            var replacement=new {id=9,role="checkbox",name="Captions",@checked=false};
            await Reply(Json.Write(new {requestId=5,op="scene"}),Json.Write(new {requestId=5,
                result=new {document="doc",revision=3,nodes=new object[]{heading,replacement}}}));
            await Wait(()=>read.IsEnabled,"replacement with identical label");
            Check(rows.Items[1]!=previous && ((ChatWindow.ControlRow)rows.Items[1]).Id==9,
                "a replacement never inherits a matching row's old ID");
            Click(read);
            await Reply(Json.Write(new {requestId=6,op="scene"}),Json.Write(new {requestId=6,
                result=new {document="doc",revision=4,nodes=new[]{heading}}}));
            await Wait(()=>read.IsEnabled && rows.Items.Count==1,"scene refresh");
            Check(rows.Items[0].ToString().Contains(heading.name) && output.Writes==6,"refresh sends only scene");
            input.Eof();
            await Wait(()=>closed,"tab disconnect");
            Check(rows.Items.Count==0 && origin.Text=="" && status.Text=="" && output.Writes==6,
                "disconnect clears the view without another request");
        } finally {
            if (!closed) window.Close();
            await tab.CloseAsync();
        }
    }

    internal static async Task Run()
    {
        await RoundTrip(false);
        await RoundTrip(true);
        await Invalid();
        await Interrupt();
        await Inspector(true);
        await Inspector(false);
        Console.WriteLine("PASS passive tab offer, native frames, deadlines, inspector approval, refresh and revocation");
    }
}
