using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // One length-prefixed exchange per connection. Restrict it to the current
    // Windows account and exclude remote pipe clients. No HTTP or browser route.
    internal sealed class McpPipe : IDisposable
    {
        internal static string Name => "Arcane.Desktop."+WindowsIdentity.GetCurrent().User.Value+"."+System.Diagnostics.Process.GetCurrentProcess().SessionId;
        readonly string name;
        readonly Func<string,object,CancellationToken,Task<object>> dispatch;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly PipeSecurity security=new PipeSecurity();
        readonly Mutex owner;
        readonly SemaphoreSlim slots=new SemaphoreSlim(8);
        int active;

        internal McpPipe(string name,Func<string,object,CancellationToken,Task<object>> dispatch)
        {
            this.name=name;
            this.dispatch=dispatch;
            security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
            owner=new Mutex(false,@"Local\"+name,out bool first);
            if (!first) { owner.Dispose(); throw new IOException("MCP is already active in another Arcane window."); }
            try {
                var listener=Listen();
                _=Task.Run(()=>Accept(listener));
            } catch { owner.Dispose(); throw; }
        }

        NamedPipeServerStream Listen() => new NamedPipeServerStream(name,PipeDirection.InOut,12,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,8192,8192,security);

        async Task Accept(NamedPipeServerStream pending)
        {
            var token=lifetime.Token;
            try {
                while (!token.IsCancellationRequested) {
                    await slots.WaitAsync(token);
                    bool handedOff=false;
                    try {
                        if (pending==null) pending=Listen();
                        using (token.Register(pending.Dispose)) await pending.WaitForConnectionAsync(token);
                        token.ThrowIfCancellationRequested();
                        var connected=pending;
                        pending=null;
                        handedOff=true;
                        _=Handle(connected);
                    } catch (Exception) when (!token.IsCancellationRequested) {
                        pending?.Dispose();
                        pending=null;
                    } finally {
                        if (!handedOff) slots.Release();
                    }
                }
            } catch (Exception) when (token.IsCancellationRequested) {}
            finally { pending?.Dispose(); }
        }

        async Task Handle(NamedPipeServerStream stream)
        {
            using (stream)
            using (var stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using (stop.Token.Register(stream.Dispose)) {
                bool reserved=false;
                try {
                    stop.CancelAfter(10000);
                    var request=await Read(stream,stop.Token);
                    var tool=McpTools.Validate(Json.Str(request,"name"),Json.Get(request,"arguments"));
                    stop.CancelAfter(TimeSpan.FromMinutes(6));
                    if (tool.Name!="arcane_get_status" && tool.Name!="arcane_get_capabilities" && tool.Name!="arcane_cancel") {
                        reserved=Interlocked.CompareExchange(ref active,1,0)==0;
                        if (!reserved) {
                            await Write(stream,McpTools.Failure("busy","Another MCP request is running."),stop.Token);
                            return;
                        }
                    }
                    // The adapter closes its end when the client cancels.
                    var disconnected=stream.ReadAsync(new byte[1],0,1,stop.Token);
                    _=disconnected.ContinueWith(t=>{ _=t.Exception; },TaskContinuationOptions.OnlyOnFaulted);
                    var task=dispatch(tool.Name,Json.Get(request,"arguments"),stop.Token);
                    if (await Task.WhenAny(disconnected,task)==disconnected) stop.Cancel();
                    var response=await task;
                    if (!stop.IsCancellationRequested) {
                        var bytes=Encode(response);
                        // The client can submit its next call as soon as it reads
                        // the reply, before our final write continuation runs.
                        if (reserved) {
                            Interlocked.Exchange(ref active,0);
                            reserved=false;
                        }
                        await WriteBytes(stream,bytes,stop.Token);
                    }
                } catch (Exception) { /* Closed connection or invalid private frame. */ }
                finally {
                    if (reserved) Interlocked.Exchange(ref active,0);
                    slots.Release();
                }
            }
        }

        static async Task ReadBytes(Stream stream,byte[] data,CancellationToken token)
        {
            int offset=0;
            while (offset<data.Length) {
                int count=await stream.ReadAsync(data,offset,data.Length-offset,token);
                if (count==0) throw new EndOfStreamException();
                offset+=count;
            }
        }
        static async Task<object> Read(Stream stream,CancellationToken token)
        {
            var size=new byte[4];
            await ReadBytes(stream,size,token);
            int n=BitConverter.ToInt32(size,0);
            if (n<2 || n>McpTools.MaxFrame) throw new InvalidDataException();
            var bytes=new byte[n];
            await ReadBytes(stream,bytes,token);
            return Json.Read(new UTF8Encoding(false,true).GetString(bytes));
        }
        static byte[] Encode(object value)
        {
            byte[] data=Encoding.UTF8.GetBytes(Json.Write(value));
            if (data.Length>McpTools.MaxFrame)
                data=Encoding.UTF8.GetBytes(Json.Write(McpTools.Failure("too_large","Use a shorter request.")));
            return data;
        }
        static Task Write(Stream stream,object value,CancellationToken token) => WriteBytes(stream,Encode(value),token);
        static async Task WriteBytes(Stream stream,byte[] data,CancellationToken token)
        {
            await stream.WriteAsync(BitConverter.GetBytes(data.Length),0,4,token);
            await stream.WriteAsync(data,0,data.Length,token);
        }

        internal static async Task<object> Call(string name,object request,CancellationToken token)
        {
            using (var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification))
            using (token.Register(client.Dispose)) {
                await client.ConnectAsync(650,token);
                await Write(client,request,token);
                return await Read(client,token);
            }
        }

        public void Dispose()
        {
            lifetime.Cancel();
            owner.Dispose();
        }
    }
}
