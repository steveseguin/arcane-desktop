using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Chrome native messaging on Windows. One offer, then one read-only request
    // at a time. Keep listening while idle so closing the tab revokes its view.
    internal sealed class TabConnection
    {
        const int RequestLimit=4096,ReplyLimit=1024*1024;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        readonly object gate=new object();
        readonly Stream input,output;
        readonly int timeout;
        int next;
        Frame pending;
        Task closing;
        internal event Action Disconnected;

        sealed class Frame
        {
            internal int Id;
            internal bool Accepting,Flushed;
            internal string Reply;
            internal readonly TaskCompletionSource<string> Done=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal void Complete() {
                if (Flushed && Reply!=null) Done.TrySetResult(Reply);
            }
        }

        internal TabConnection(Stream input,Stream output) : this(input,output,10000) {}

        internal TabConnection(Stream input,Stream output,int timeoutMs)
        {
            this.input=input ?? throw new ArgumentNullException(nameof(input));
            this.output=output ?? throw new ArgumentNullException(nameof(output));
            if (timeoutMs<1 || timeoutMs>10000) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
            timeout=timeoutMs;
        }

        internal Task<string> OfferAsync(CancellationToken token) => Transfer(true,null,token);
        internal Task<string> ExchangeAsync(string line,CancellationToken token) => Transfer(false,line,token);
        internal Task CloseAsync() => End(false);

        async Task<string> Transfer(bool offer,string line,CancellationToken token)
        {
            Frame frame;
            lock (gate) {
                if (closing!=null) throw new IOException("The tab connection ended.");
                if (pending!=null || offer!=(next==0)) throw new InvalidOperationException();
                pending=frame=new Frame {Id=next++,Accepting=offer,Flushed=offer};
            }
            using (var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                deadline.CancelAfter(timeout);
                using (deadline.Token.Register(()=>{ _=End(true,frame); })) {
                    try {
                        token.ThrowIfCancellationRequested();
                        if (offer) _=Task.Factory.StartNew(ReadLoop,CancellationToken.None,
                            TaskCreationOptions.LongRunning,TaskScheduler.Default);
                        else _=Task.Run(()=>Write(frame,line));
                        string reply=await frame.Done.Task.ConfigureAwait(false);
                        lock (gate) {
                            if (closing!=null || deadline.IsCancellationRequested) throw new IOException();
                            pending=null;
                        }
                        return reply;
                    } catch (Exception) {
                        _=End(true,frame);
                        token.ThrowIfCancellationRequested();
                        if (deadline.IsCancellationRequested) throw new TimeoutException("The tab did not respond.");
                        throw new IOException("Could not verify the tab connection.");
                    }
                }
            }
        }

        static string Offer(string line)
        {
            var data=Json.Map(Json.Read(line));
            string origin=Json.Str(data,"origin");
            // The offer has only ASCII tokens. A round trip rejects duplicate keys.
            if (data.Count!=2 || !Equals(Json.Get(data,"version"),1) ||
                !Regex.IsMatch(origin ?? "",@"\Ahttps?://(?:[a-z0-9.-]{1,253}|\[[0-9a-f:.]{2,45}\])(?::[1-9][0-9]{0,4})?\z") ||
                !Uri.TryCreate(origin,UriKind.Absolute,out var url) || url.HostNameType==UriHostNameType.Basic ||
                // Framework may expand a valid compressed IPv6 literal in GetLeftPart.
                (url.HostNameType!=UriHostNameType.IPv6 && url.GetLeftPart(UriPartial.Authority)!=origin) ||
                Json.Write(data)!=line.Replace(" ","").Replace("\t","")) throw new InvalidDataException();
            return origin;
        }

        static bool ValidRequest(string line,int id)
        {
            if (string.IsNullOrEmpty(line) || line.Length>RequestLimit || Utf8.GetByteCount(line)>RequestLimit)
                return false;
            var data=Json.Map(Json.Read(line));
            if (!Equals(Json.Get(data,"requestId"),id) || Json.Write(data)!=line) return false;
            string op=Json.Str(data,"op");
            if (id==1) return op=="hello" && data.Count==3 && Equals(Json.Get(data,"version"),1);
            if (op=="scene") return data.Count==2;
            return op=="read" && data.Count==4 && Json.Get(data,"id") is int node && node>0 &&
                Regex.IsMatch(Json.Str(data,"document") ?? "",@"\A[A-Za-z0-9_-]{1,128}\z");
        }

        void Write(Frame frame,string line)
        {
            try {
                if (!ValidRequest(line,frame.Id)) throw new InvalidDataException();
                int size=Utf8.GetByteCount(line);
                var bytes=new byte[4+size];
                for (int i=0;i<4;i++) bytes[i]=(byte)(size>>(8*i));
                Utf8.GetBytes(line,0,line.Length,bytes,4);
                lock (gate) {
                    if (closing!=null) return;
                    frame.Accepting=true;
                }
                output.Write(bytes,0,bytes.Length);
                output.Flush();
                lock (gate) {
                    frame.Flushed=true;
                    frame.Complete();
                }
            } catch (Exception) { _=End(true,frame); }
        }

        void Fill(byte[] bytes,int offset)
        {
            while (offset<bytes.Length) {
                int read=input.Read(bytes,offset,bytes.Length-offset);
                if (read<=0) throw new EndOfStreamException();
                offset+=read;
            }
        }

        void ReadLoop()
        {
            try {
                var header=new byte[4];
                while (true) {
                    if (input.Read(header,0,1)!=1) throw new EndOfStreamException();
                    Frame frame;
                    lock (gate) {
                        if (closing!=null) return;
                        frame=pending;
                        if (frame==null || !frame.Accepting) throw new InvalidDataException();
                        frame.Accepting=false;
                    }
                    Fill(header,1);
                    int length=header[0] | header[1]<<8 | header[2]<<16 | header[3]<<24;
                    if (length<=0 || length>ReplyLimit) throw new InvalidDataException();
                    var bytes=new byte[length];
                    Fill(bytes,0);
                    string line=Utf8.GetString(bytes);
                    if (line.Length==0 || line[0]!='{' || line[line.Length-1]!='}' ||
                        line.IndexOfAny(new[]{'\r','\n','\0'})>=0) throw new InvalidDataException();
                    if (frame.Id==0) line=Offer(line);
                    else {
                        var data=Json.Map(Json.Read(line));
                        if (data.Count!=2 || !Equals(Json.Get(data,"requestId"),frame.Id) ||
                            (!data.ContainsKey("result") && !data.ContainsKey("error"))) throw new InvalidDataException();
                    }
                    lock (gate) {
                        if (closing!=null) return;
                        frame.Reply=line;
                        frame.Complete();
                    }
                }
            } catch (Exception) { _=End(true); }
        }

        // Desktop stdio can ignore cancellation, including inside Dispose.
        // Invalidate the exchange first and never block the dispatcher on cleanup.
        Task End(bool notify,Frame expected=null)
        {
            lock (gate) {
                if (closing!=null) return closing;
                if (expected!=null && expected!=pending) return Task.CompletedTask;
                pending?.Done.TrySetCanceled();
                pending=null;
                closing=Task.WhenAny(Task.WhenAll(DisposeStream(input),DisposeStream(output)),Task.Delay(500));
            }
            if (notify) Disconnected?.Invoke();
            return closing;
        }

        static Task DisposeStream(Stream stream) => Task.Run(()=>{
            try { stream.Dispose(); } catch (Exception) {}
        });
    }
}
