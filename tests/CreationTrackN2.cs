using ArcaneDesktop;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    // Minimal RFC 6455 WebSocket loopback mock server bound to 127.0.0.1:0 (zero URL ACLs, ephemeral port).
    sealed class LoopbackWebSocketMockServer : IDisposable
    {
        const string WsGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

        readonly TcpListener listener;
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly ConcurrentBag<TcpClient> clients = new ConcurrentBag<TcpClient>();
        readonly Task acceptTask;
        bool disposed;

        internal int Port { get; }
        internal string RequestPathAndQuery { get; private set; }
        internal string WsBaseUrl => "ws://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture);
        internal string WsRealtimeUrl => WsBaseUrl + "/v1/realtime";
        internal ConcurrentQueue<string> ReceivedTextFrames { get; } = new ConcurrentQueue<string>();
        internal Action<string, Func<string, Task>> OnTextFrame;

        internal LoopbackWebSocketMockServer()
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            acceptTask = Task.Run(AcceptLoopAsync);
        }

        async Task AcceptLoopAsync()
        {
            try {
                while (!cts.IsCancellationRequested) {
                    TcpClient tcp = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    tcp.NoDelay = true;
                    clients.Add(tcp);
                    _ = Task.Run(() => HandleClientAsync(tcp, cts.Token));
                }
            } catch (ObjectDisposedException) {
            } catch (SocketException) {
            }
        }

        static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
        {
            int total = 0;
            while (total < count) {
                int n = await stream.ReadAsync(buffer, offset + total, count - total, ct).ConfigureAwait(false);
                if (n == 0) return total;
                total += n;
            }
            return total;
        }

        static async Task<string> ReadHttpHeaderBlockAsync(Stream stream, CancellationToken ct)
        {
            var buf = new byte[1];
            var ms = new MemoryStream();
            while (ms.Length < 16384) {
                int n = await stream.ReadAsync(buf, 0, 1, ct).ConfigureAwait(false);
                if (n == 0) break;
                ms.WriteByte(buf[0]);
                if (ms.Length >= 4) {
                    byte[] arr = ms.ToArray();
                    int len = arr.Length;
                    if (arr[len - 4] == '\r' && arr[len - 3] == '\n' && arr[len - 2] == '\r' && arr[len - 1] == '\n')
                        return Encoding.ASCII.GetString(arr);
                }
            }
            return "";
        }

        static async Task SendServerFrameAsync(Stream stream, SemaphoreSlim writeLock, byte opcode, byte[] payload, CancellationToken ct)
        {
            byte[] data = payload ?? Array.Empty<byte>();
            using (var ms = new MemoryStream()) {
                ms.WriteByte((byte)(0x80 | (opcode & 0x0F)));
                if (data.Length < 126) {
                    ms.WriteByte((byte)data.Length);
                } else if (data.Length <= ushort.MaxValue) {
                    ms.WriteByte(126);
                    ms.WriteByte((byte)((data.Length >> 8) & 0xFF));
                    ms.WriteByte((byte)(data.Length & 0xFF));
                } else {
                    ms.WriteByte(127);
                    long len64 = data.Length;
                    for (int s = 56; s >= 0; s -= 8)
                        ms.WriteByte((byte)((len64 >> s) & 0xFF));
                }
                if (data.Length > 0)
                    ms.Write(data, 0, data.Length);
                byte[] frameBytes = ms.ToArray();

                await writeLock.WaitAsync(ct).ConfigureAwait(false);
                try {
                    await stream.WriteAsync(frameBytes, 0, frameBytes.Length, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                } finally {
                    writeLock.Release();
                }
            }
        }

        async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            using (tcp)
            using (NetworkStream stream = tcp.GetStream())
            using (var writeLock = new SemaphoreSlim(1, 1)) {
                try {
                    string reqHeaders = await ReadHttpHeaderBlockAsync(stream, ct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(reqHeaders)) return;
                    string[] lines = reqHeaders.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length == 0) return;
                    string[] reqLine = lines[0].Split(' ');
                    if (reqLine.Length >= 2)
                        RequestPathAndQuery = reqLine[1];

                    string wsKey = null;
                    foreach (string line in lines) {
                        if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)) {
                            wsKey = line.Substring("Sec-WebSocket-Key:".Length).Trim();
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(wsKey)) return;

                    string accept;
                    using (var sha1 = SHA1.Create()) {
                        byte[] hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(wsKey + WsGuid));
                        accept = Convert.ToBase64String(hash);
                    }
                    string upgrade =
                        "HTTP/1.1 101 Switching Protocols\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
                    byte[] upgradeBytes = Encoding.ASCII.GetBytes(upgrade);
                    await stream.WriteAsync(upgradeBytes, 0, upgradeBytes.Length, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);

                    Func<string, Task> sendText = msg =>
                        SendServerFrameAsync(stream, writeLock, 0x1, Encoding.UTF8.GetBytes(msg), ct);

                    var hdr = new byte[2];
                    MemoryStream fragStream = null;
                    while (!ct.IsCancellationRequested) {
                        int got = await ReadExactAsync(stream, hdr, 0, 2, ct).ConfigureAwait(false);
                        if (got < 2) break;

                        bool fin = (hdr[0] & 0x80) != 0;
                        int opcode = hdr[0] & 0x0F;
                        bool masked = (hdr[1] & 0x80) != 0;
                        long payloadLen = hdr[1] & 0x7F;

                        if (payloadLen == 126) {
                            var ext = new byte[2];
                            if (await ReadExactAsync(stream, ext, 0, 2, ct).ConfigureAwait(false) < 2) break;
                            payloadLen = (ext[0] << 8) | ext[1];
                        } else if (payloadLen == 127) {
                            var ext = new byte[8];
                            if (await ReadExactAsync(stream, ext, 0, 8, ct).ConfigureAwait(false) < 8) break;
                            payloadLen = 0;
                            for (int i = 0; i < 8; i++)
                                payloadLen = (payloadLen << 8) | ext[i];
                        }
                        if (payloadLen < 0 || payloadLen > 16 * 1024 * 1024) break;

                        var maskKey = new byte[4];
                        if (masked && await ReadExactAsync(stream, maskKey, 0, 4, ct).ConfigureAwait(false) < 4)
                            break;

                        var payload = new byte[(int)payloadLen];
                        if (payload.Length > 0 && await ReadExactAsync(stream, payload, 0, payload.Length, ct).ConfigureAwait(false) < payload.Length)
                            break;
                        if (masked) {
                            for (int i = 0; i < payload.Length; i++)
                                payload[i] = (byte)(payload[i] ^ maskKey[i & 3]);
                        }

                        if (opcode == 0x8) {
                            await SendServerFrameAsync(stream, writeLock, 0x8, Array.Empty<byte>(), ct).ConfigureAwait(false);
                            break;
                        }
                        if (opcode == 0x9) {
                            await SendServerFrameAsync(stream, writeLock, 0xA, payload, ct).ConfigureAwait(false);
                            continue;
                        }
                        if (opcode == 0x1 || opcode == 0x0) {
                            if (opcode == 0x1 && fin && fragStream == null) {
                                string text = Encoding.UTF8.GetString(payload);
                                ReceivedTextFrames.Enqueue(text);
                                OnTextFrame?.Invoke(text, sendText);
                            } else {
                                if (fragStream == null) fragStream = new MemoryStream();
                                if (payload.Length > 0) fragStream.Write(payload, 0, payload.Length);
                                if (fin) {
                                    string text = Encoding.UTF8.GetString(fragStream.ToArray());
                                    fragStream.Dispose();
                                    fragStream = null;
                                    ReceivedTextFrames.Enqueue(text);
                                    OnTextFrame?.Invoke(text, sendText);
                                }
                            }
                        }
                    }
                    fragStream?.Dispose();
                } catch (OperationCanceledException) {
                } catch (IOException) {
                } catch (SocketException) {
                } catch (ObjectDisposedException) {
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { cts.Cancel(); } catch { }
            try { listener.Stop(); } catch { }
            while (clients.TryTake(out var c)) {
                try { c.Close(); } catch { }
            }
            try { acceptTask.Wait(1000); } catch { }
            try { cts.Dispose(); } catch { }
        }
    }

    // Minimal HTTP/1.1 loopback mock server bound to 127.0.0.1:0 (zero URL ACLs, ephemeral port).
    sealed class LoopbackHttpMockServer : IDisposable
    {
        readonly TcpListener listener;
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly ConcurrentBag<TcpClient> clients = new ConcurrentBag<TcpClient>();
        readonly Task acceptTask;
        readonly Func<string, Tuple<int, string>> handler;
        bool disposed;

        internal int Port { get; }
        internal Uri BaseUri => new Uri("http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture));
        internal ConcurrentQueue<string> RequestTargets { get; } = new ConcurrentQueue<string>();

        internal LoopbackHttpMockServer(Func<string, Tuple<int, string>> handler)
        {
            this.handler = handler;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            acceptTask = Task.Run(AcceptLoopAsync);
        }

        async Task AcceptLoopAsync()
        {
            try {
                while (!cts.IsCancellationRequested) {
                    TcpClient tcp = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    tcp.NoDelay = true;
                    clients.Add(tcp);
                    _ = Task.Run(() => HandleClientAsync(tcp, cts.Token));
                }
            } catch (ObjectDisposedException) {
            } catch (SocketException) {
            }
        }

        async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            using (tcp)
            using (NetworkStream stream = tcp.GetStream()) {
                try {
                    var buf = new byte[1];
                    var ms = new MemoryStream();
                    while (ms.Length < 16384 && !ct.IsCancellationRequested) {
                        int n = await stream.ReadAsync(buf, 0, 1, ct).ConfigureAwait(false);
                        if (n == 0) return;
                        ms.WriteByte(buf[0]);
                        if (ms.Length >= 4) {
                            byte[] arr = ms.ToArray();
                            int len = arr.Length;
                            if (arr[len - 4] == '\r' && arr[len - 3] == '\n' && arr[len - 2] == '\r' && arr[len - 1] == '\n')
                                break;
                        }
                    }
                    string rawHeaders = Encoding.ASCII.GetString(ms.ToArray());
                    string[] lines = rawHeaders.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length == 0) return;
                    string[] reqLine = lines[0].Split(' ');
                    string target = reqLine.Length >= 2 ? reqLine[1] : "/";
                    RequestTargets.Enqueue(target);

                    Tuple<int, string> reply = handler(target) ?? Tuple.Create(404, "{\"error\":\"not_found\"}");
                    int code = reply.Item1;
                    string reason = code == 200 ? "OK" : code == 404 ? "Not Found" : "Error";
                    byte[] body = Encoding.UTF8.GetBytes(reply.Item2 ?? "{}");
                    string head =
                        "HTTP/1.1 " + code + " " + reason + "\r\n" +
                        "Content-Type: application/json; charset=utf-8\r\n" +
                        "Content-Length: " + body.Length + "\r\n" +
                        "Connection: close\r\n\r\n";
                    byte[] headBytes = Encoding.ASCII.GetBytes(head);
                    await stream.WriteAsync(headBytes, 0, headBytes.Length, ct).ConfigureAwait(false);
                    await stream.WriteAsync(body, 0, body.Length, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                } catch (OperationCanceledException) {
                } catch (IOException) {
                } catch (SocketException) {
                } catch (ObjectDisposedException) {
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { cts.Cancel(); } catch { }
            try { listener.Stop(); } catch { }
            while (clients.TryTake(out var c)) {
                try { c.Close(); } catch { }
            }
            try { acceptTask.Wait(1000); } catch { }
            try { cts.Dispose(); } catch { }
        }
    }

    sealed class GatingRealtimeTransport : IRealtimeTransport
    {
        readonly TaskCompletionSource<bool> firstSendEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<bool> releaseFirstSend = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly BlockingCollection<RealtimeTransportFrame> inbound = new BlockingCollection<RealtimeTransportFrame>();
        int videoSends;
        WebSocketState state = WebSocketState.None;

        internal readonly List<long> SentFrameSeqs = new List<long>();
        internal Task FirstSendEntered => firstSendEntered.Task;
        internal void ReleaseFirstSend() => releaseFirstSend.TrySetResult(true);

        public WebSocketState State => state;

        public Task ConnectAsync(Uri uri, IDictionary<string, string> headers, CancellationToken cancellationToken)
        {
            state = WebSocketState.Open;
            return Task.CompletedTask;
        }

        public async Task SendTextAsync(string payload, CancellationToken cancellationToken)
        {
            var obj = Json.Read(payload);
            if (Json.Str(obj, "type") == MiniCpmOmniSessionService.InputImageBufferAppendType) {
                int idx = Interlocked.Increment(ref videoSends);
                object seqObj = Json.Get(obj, "frame_seq");
                long seq = seqObj is int si ? si : seqObj is long sl ? sl : -1;
                lock (SentFrameSeqs) SentFrameSeqs.Add(seq);
                if (idx == 1) {
                    firstSendEntered.TrySetResult(true);
                    await releaseFirstSend.Task.ConfigureAwait(false);
                }
            }
        }

        public Task<RealtimeTransportFrame> ReceiveAsync(CancellationToken cancellationToken) =>
            Task.Run(() => inbound.Take(cancellationToken), cancellationToken);

        public Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken)
        {
            state = WebSocketState.Closed;
            try { inbound.Add(RealtimeTransportFrame.FromClose(closeStatus, statusDescription)); } catch { }
            return Task.CompletedTask;
        }

        public void Abort()
        {
            state = WebSocketState.Aborted;
            try { inbound.Add(RealtimeTransportFrame.FromClose(WebSocketCloseStatus.EndpointUnavailable, "abort")); } catch { }
        }

        public void Dispose()
        {
            state = WebSocketState.Closed;
            try { releaseFirstSend.TrySetResult(true); } catch { }
            inbound.CompleteAdding();
        }
    }

    static async Task CheckTrackN2Backend()
    {
        await CheckTrackN2UriAndPresetValidation();
        await CheckTrackN2LiveWebSocketRealtime();
        await CheckTrackN2DeterministicFrameBackpressure();
        await CheckTrackN2LiveHttpNServiceIntegration();
        await CheckTrackN2DesktopServicesWiring();
    }

    static Task CheckTrackN2UriAndPresetValidation()
    {
        // Preset policy selector: Balanced (5.12 FPS, FP16 LayerNorm, max_slice_nums=9) vs Lossless (2.72 FPS, FP32 LayerNorm, max_slice_nums=9)
        var bal = MiniCpmOmniPreset.Balanced();
        var balCache = MiniCpmOmniPreset.Balanced(exactSliceCache: true);
        var loss = MiniCpmOmniPreset.Lossless();
        var lossCache = MiniCpmOmniPreset.FromId("lossless", exactSliceCache: true);
        Check(bal.Id == "balanced" && Math.Abs(bal.TargetFps - 5.12) < 1e-6 && bal.LayerNormDtype == "fp16" &&
            bal.MaxSliceNums == 9 && !bal.ExactSliceCache && bal.VideoPolicy == "full" &&
            balCache.ExactSliceCache && balCache.VideoPolicy == "exact_slice_cache" &&
            loss.Id == "lossless" && Math.Abs(loss.TargetFps - 2.72) < 1e-6 && loss.LayerNormDtype == "fp32" &&
            loss.MaxSliceNums == 9 && !loss.ExactSliceCache && loss.VideoPolicy == "full" &&
            lossCache.Id == "lossless" && lossCache.ExactSliceCache && lossCache.VideoPolicy == "exact_slice_cache",
            "N2 Preset: Balanced (5.12 FPS, FP16, max_slice_nums=9) and Lossless (2.72 FPS, FP32, max_slice_nums=9) distinguish cleanly with optional exact_slice_cache");

        bool badPresetRejected = false;
        try { MiniCpmOmniPreset.FromId("turbo_lossy"); }
        catch (ArgumentException) { badPresetRejected = true; }
        Check(badPresetRejected, "N2 Preset: unknown preset ID fails closed");

        // Strict loopback-only WebSocket URI validation
        Check(MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("ws://127.0.0.1:8001/v1/realtime").AbsoluteUri == "ws://127.0.0.1:8001/v1/realtime" &&
            MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("ws://localhost:8001/v1/realtime").AbsoluteUri == "ws://localhost:8001/v1/realtime" &&
            MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("ws://[::1]:8001/v1/realtime").AbsoluteUri == "ws://[::1]:8001/v1/realtime" &&
            MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("wss://127.0.0.1:8443/v1/realtime").AbsoluteUri == "wss://127.0.0.1:8443/v1/realtime" &&
            MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("wss://remote.example.com/v1/realtime", allowRemoteWss: true).AbsoluteUri == "wss://remote.example.com/v1/realtime",
            "N2 URI: allows ws://127.0.0.1, ws://localhost, ws://[::1], loopback wss://, and opted-in remote wss://");

        string[] rejectedUris = {
            "ws://example.com:8001/v1/realtime",
            "ws://192.168.1.50:8001/v1/realtime",
            "http://example.com:8001",
            "ws://0.0.0.0:8001/v1/realtime",
            "ws://[::]:8001/v1/realtime",
            "ws://*:8001/v1/realtime",
            "ws://localhost.evil.com:8001/v1/realtime",
            "wss://remote.example.com/v1/realtime",
            "https://remote.example.com",
            "ws://user:pass@127.0.0.1:8001/v1/realtime",
            "ws://127.0.0.1:8001/v1/realtime#frag"
        };
        foreach (string badUri in rejectedUris) {
            bool rejected = false;
            try { MiniCpmOmniSessionService.ValidateRealtimeEndpointUri(badUri, allowRemoteWss: false); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "N2 URI: rejects unsafe/non-loopback/wildcard URI '" + badUri + "' fail-closed");
        }

        bool remoteWildcardWssRejected = false;
        try { MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("wss://0.0.0.0:8443/v1/realtime", allowRemoteWss: true); }
        catch (ArgumentException) { remoteWildcardWssRejected = true; }
        bool remoteWildcardV6Rejected = false;
        try { MiniCpmOmniSessionService.ValidateRealtimeEndpointUri("wss://[::]:8443/v1/realtime", allowRemoteWss: true); }
        catch (ArgumentException) { remoteWildcardV6Rejected = true; }
        Check(remoteWildcardWssRejected && remoteWildcardV6Rejected,
            "N2 URI: wildcard wss:// hosts remain rejected even when allowRemoteWss=true");

        return Task.CompletedTask;
    }

    static async Task CheckTrackN2LiveWebSocketRealtime()
    {
        using (var wsServer = new LoopbackWebSocketMockServer()) {
            var sessionUpdates = new ConcurrentQueue<object>();
            var imageFrames = new ConcurrentQueue<object>();
            var audioAppends = new ConcurrentQueue<object>();
            var commits = 0;
            var cancels = new ConcurrentQueue<object>();
            var turn1DeltasDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var turn2Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var losslessUpdateSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var videoSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var commitSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            wsServer.OnTextFrame = (raw, send) => {
                var obj = Json.Read(raw);
                string kind = Json.Str(obj, "type");
                if (kind == "session.update") {
                    sessionUpdates.Enqueue(obj);
                    var vid = Json.Get(Json.Get(obj, "session"), "video");
                    string presetId = Json.Str(vid, "preset");
                    string policy = Json.Str(vid, "policy");
                    _ = send(Json.Write(new {
                        type = "session.updated",
                        session = new {
                            id = "sess_n2_live",
                            model = "minicpm-o-5.5",
                            voice = "af_heart",
                            zero_archive = true,
                            video = new { policy = policy }
                        }
                    }));
                    if (presetId == "lossless") losslessUpdateSeen.TrySetResult(true);
                } else if (kind == MiniCpmOmniSessionService.InputImageBufferAppendType) {
                    imageFrames.Enqueue(obj);
                    videoSeen.TrySetResult(true);
                } else if (kind == "input_audio_buffer.append") {
                    audioAppends.Enqueue(obj);
                } else if (kind == "input_audio_buffer.commit") {
                    Interlocked.Increment(ref commits);
                    commitSeen.TrySetResult(true);
                } else if (kind == "response.create") {
                    string pid = Json.Str(obj, "prompt_id");
                    object epochObj = Json.Get(Json.Get(Json.Get(obj, "response"), "metadata"), "turn_epoch");
                    long epoch = epochObj is int ei ? ei : epochObj is long el ? el : 0;
                    if (pid == "n2_turn_1") {
                        _ = Task.Run(async () => {
                            await send(Json.Write(new {
                                type = "response.text.delta",
                                prompt_id = pid,
                                response_id = "resp_n2_1",
                                turn_epoch = epoch,
                                delta = "Turn1 live "
                            }));
                            await send(Json.Write(new {
                                type = "response.audio.delta",
                                prompt_id = pid,
                                response_id = "resp_n2_1",
                                turn_epoch = epoch,
                                delta = Convert.ToBase64String(new byte[] { 0x11, 0x00, 0x22, 0x00 })
                            }));
                            turn1DeltasDone.TrySetResult(true);
                        });
                    } else if (pid == "n2_turn_2") {
                        _ = Task.Run(async () => {
                            // Inject a delayed stale turn-1 packet DURING turn 2 -> MUST be suppressed!
                            await send(Json.Write(new {
                                type = "response.text.delta",
                                prompt_id = "n2_turn_1",
                                response_id = "resp_n2_1",
                                turn_epoch = 1,
                                delta = "LATE_EPOCH1_LEAK"
                            }));
                            await send(Json.Write(new {
                                type = "response.text.delta",
                                prompt_id = pid,
                                response_id = "resp_n2_2",
                                turn_epoch = epoch,
                                delta = "Turn2 fresh answer"
                            }));
                            await send(Json.Write(new {
                                type = "response.audio.delta",
                                prompt_id = pid,
                                response_id = "resp_n2_2",
                                turn_epoch = epoch,
                                delta = Convert.ToBase64String(new byte[] { 0x33, 0x00, 0x44, 0x00 })
                            }));
                            await send(Json.Write(new {
                                type = "response.done",
                                prompt_id = pid,
                                turn_epoch = epoch,
                                response = new { id = "resp_n2_2", status = "completed" }
                            }));
                            turn2Done.TrySetResult(true);
                        });
                    }
                } else if (kind == "response.cancel") {
                    cancels.Enqueue(obj);
                    string cancelledPid = Json.Str(obj, "prompt_id");
                    string cancelledRid = Json.Str(obj, "response_id");
                    object cancelledEpochObj = Json.Get(obj, "cancelled_turn_epoch");
                    long cEpoch = cancelledEpochObj is int ci ? ci : cancelledEpochObj is long cl ? cl : 1;
                    _ = Task.Run(async () => {
                        // Emit four different stale post-cancel packets -> ZERO may leak through!
                        await send(Json.Write(new {
                            type = "response.text.delta",
                            prompt_id = cancelledPid,
                            response_id = cancelledRid,
                            turn_epoch = cEpoch,
                            delta = "STALE_POST_CANCEL_TEXT"
                        }));
                        await send(Json.Write(new {
                            type = "response.audio.delta",
                            prompt_id = cancelledPid,
                            response_id = cancelledRid,
                            turn_epoch = cEpoch,
                            delta = Convert.ToBase64String(new byte[] { 0x7E, 0x7E, 0x7E, 0x7E })
                        }));
                        await send(Json.Write(new {
                            type = "response.text.delta",
                            turn_epoch = cEpoch,
                            response_id = "resp_unseen_stale",
                            delta = "STALE_BY_EPOCH_ONLY"
                        }));
                        await send(Json.Write(new {
                            type = "response.audio_transcript.delta",
                            delta = "STALE_UNSCOPED"
                        }));
                        await send(Json.Write(new {
                            type = "response.done",
                            prompt_id = cancelledPid,
                            turn_epoch = cEpoch,
                            response = new { id = cancelledRid, status = "cancelled" }
                        }));
                        cancelSeen.TrySetResult(true);
                    });
                }
            };

            var opts = new MiniCpmOmniSessionOptions {
                MaxQueuedVideoFrames = 2,
                MaxImageFrameBytes = 1024 * 64,
                Voice = "af_heart",
                ZeroArchive = true
            };
            var receivedTexts = new ConcurrentQueue<Tuple<string, long, string>>();
            var receivedAudio = new ConcurrentQueue<Tuple<string, long, byte[]>>();
            var receivedDone = new ConcurrentQueue<Tuple<string, string, long, string>>();
            var receivedTranscripts = new ConcurrentQueue<Tuple<string, long, string>>();
            var losslessSessionConfirmed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var turn2ClientDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            using (IMiniCpmOmniSessionService svc = new MiniCpmOmniSessionService(options: opts)) {
                svc.SessionUpdated += s => {
                    if (s.VideoPolicy == "exact_slice_cache") losslessSessionConfirmed.TrySetResult(true);
                };
                svc.TextDelta += (pid, ep, txt) => receivedTexts.Enqueue(Tuple.Create(pid, ep, txt));
                svc.AudioDelta += (pid, ep, pcm) => receivedAudio.Enqueue(Tuple.Create(pid, ep, pcm));
                svc.AudioTranscriptDelta += (pid, ep, tr) => receivedTranscripts.Enqueue(Tuple.Create(pid, ep, tr));
                svc.ResponseDone += (rid, pid, ep, st) => {
                    receivedDone.Enqueue(Tuple.Create(rid, pid, ep, st));
                    if (pid == "n2_turn_2") turn2ClientDone.TrySetResult(true);
                };

                // 1. Live RFC 6455 handshake + Balanced (5.12 FPS, FP16 LayerNorm, max_slice_nums=9)
                await svc.ConnectAsync(wsServer.WsRealtimeUrl, MiniCpmOmniPreset.Balanced(exactSliceCache: false));
                Check(svc.IsConnected &&
                    svc.ConnectedUri.AbsoluteUri == wsServer.WsRealtimeUrl + "?model=minicpm-o-5.5" &&
                    wsServer.RequestPathAndQuery == "/v1/realtime?model=minicpm-o-5.5",
                    "N2 Live WS: completes real RFC 6455 handshake to /v1/realtime without duplicate query params");

                // 2. Switch live to Lossless (2.72 FPS, FP32 LayerNorm, max_slice_nums=9, exact_slice_cache=true)
                await svc.UpdatePresetAsync(MiniCpmOmniPreset.Lossless(exactSliceCache: true));
                await Task.WhenAny(losslessUpdateSeen.Task, Task.Delay(3000));
                await Task.WhenAny(losslessSessionConfirmed.Task, Task.Delay(3000));

                var updates = sessionUpdates.ToArray();
                Check(updates.Length == 2, "N2 Live WS: server received Balanced and Lossless session.update frames");
                var uBalVid = Json.Get(Json.Get(updates[0], "session"), "video");
                var uLossVid = Json.Get(Json.Get(updates[1], "session"), "video");
                Check(Json.Str(uBalVid, "preset") == "balanced" &&
                    Equals(Json.Get(uBalVid, "max_slice_nums"), 9) &&
                    Json.Str(uBalVid, "layernorm_dtype") == "fp16" &&
                    Math.Abs(Convert.ToDouble(Json.Get(uBalVid, "target_fps"), CultureInfo.InvariantCulture) - 5.12) < 1e-6 &&
                    Equals(Json.Get(uBalVid, "exact_slice_cache"), false) &&
                    Json.Str(uBalVid, "policy") == "full" &&
                    Json.Str(uLossVid, "preset") == "lossless" &&
                    Equals(Json.Get(uLossVid, "max_slice_nums"), 9) &&
                    Json.Str(uLossVid, "layernorm_dtype") == "fp32" &&
                    Math.Abs(Convert.ToDouble(Json.Get(uLossVid, "target_fps"), CultureInfo.InvariantCulture) - 2.72) < 1e-6 &&
                    Equals(Json.Get(uLossVid, "exact_slice_cache"), true) &&
                    Json.Str(uLossVid, "policy") == "exact_slice_cache" &&
                    losslessSessionConfirmed.Task.IsCompleted,
                    "N2 Live WS: verifies exact Balanced (5.12 FPS, FP16) & Lossless (2.72 FPS, FP32) + exact_slice_cache wire payloads");

                // 3. Video frame append (with size-cap rejection!) + audio append & commit
                bool oversizeRejected = false;
                try {
                    await svc.AppendVideoFrameAsync(new MiniCpmOmniVideoFrame {
                        ImageBytes = new byte[opts.MaxImageFrameBytes + 1],
                        MimeType = "image/jpeg",
                        TimestampMs = 100
                    });
                } catch (ArgumentOutOfRangeException) { oversizeRejected = true; }
                Check(oversizeRejected, "N2 Live WS: oversized input_image_buffer.append frame is rejected before sending");

                await svc.AppendVideoFrameAsync(new MiniCpmOmniVideoFrame {
                    ImageBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0xFF, 0xD9 },
                    MimeType = "image/jpeg",
                    TimestampMs = 250,
                    Width = 1920,
                    Height = 1080
                });
                await svc.AppendAudioAsync(new byte[] { 1, 0, 2, 0, 3, 0, 4, 0 });
                await svc.CommitAudioAsync();
                await Task.WhenAll(
                    Task.WhenAny(videoSeen.Task, Task.Delay(3000)),
                    Task.WhenAny(commitSeen.Task, Task.Delay(3000)));
                var imgArr = imageFrames.ToArray();
                var audArr = audioAppends.ToArray();
                Check(imgArr.Length == 1 &&
                    Json.Str(imgArr[0], "type") == "input_image_buffer.append" &&
                    Equals(Json.Get(imgArr[0], "width"), 1920) &&
                    Equals(Json.Get(imgArr[0], "height"), 1080) &&
                    audArr.Length == 1 && commits == 1,
                    "N2 Live WS: sends 1080p input_image_buffer.append, PCM16 input_audio_buffer.append, and commit");

                // 4. Turn 1 streaming -> immediate barge-in response.cancel -> verify zero stale deltas leak -> Turn 2
                await svc.CreateResponseAsync(new OmniResponseOptions { PromptId = "n2_turn_1" });
                long turn1Epoch = svc.CurrentTurnEpoch;
                await Task.WhenAny(turn1DeltasDone.Task, Task.Delay(3000));
                await Task.Delay(60); // let live turn-1 deltas dispatch

                await svc.CancelResponseAsync();
                long cancelEpoch = svc.CurrentTurnEpoch;
                await Task.WhenAny(cancelSeen.Task, Task.Delay(3000));
                await Task.Delay(120); // give client receive loop time to consume & discard stale frames

                await svc.CreateResponseAsync(new OmniResponseOptions { PromptId = "n2_turn_2" });
                long turn2Epoch = svc.CurrentTurnEpoch;
                await Task.WhenAny(turn2Done.Task, Task.Delay(3000));
                await Task.WhenAny(turn2ClientDone.Task, Task.Delay(3000));
                await Task.Delay(60);

                var allTexts = receivedTexts.ToArray();
                var allAudio = receivedAudio.ToArray();
                var allTranscripts = receivedTranscripts.ToArray();
                var allDone = receivedDone.ToArray();
                var cancelArr = cancels.ToArray();
                Check(turn1Epoch == 1 && cancelEpoch == 2 && turn2Epoch == 3 &&
                    cancelArr.Length == 1 &&
                    Equals(Json.Get(cancelArr[0], "cancelled_turn_epoch"), 1) &&
                    Equals(Json.Get(cancelArr[0], "turn_epoch"), 2) &&
                    allTexts.All(t => !t.Item3.Contains("STALE") && !t.Item3.Contains("LATE_EPOCH1")) &&
                    allTranscripts.Length == 0 &&
                    allAudio.All(a => !a.Item3.SequenceEqual(new byte[] { 0x7E, 0x7E, 0x7E, 0x7E })) &&
                    allDone.Count(d => d.Item2 == "n2_turn_1") == 0 &&
                    allTexts.Any(t => t.Item1 == "n2_turn_1" && t.Item2 == 1 && t.Item3 == "Turn1 live ") &&
                    allTexts.Any(t => t.Item1 == "n2_turn_2" && t.Item2 == 3 && t.Item3 == "Turn2 fresh answer") &&
                    allAudio.Any(a => a.Item1 == "n2_turn_2" && a.Item2 == 3 && a.Item3.SequenceEqual(new byte[] { 0x33, 0x00, 0x44, 0x00 })) &&
                    allDone.Any(d => d.Item1 == "resp_n2_2" && d.Item2 == "n2_turn_2" && d.Item3 == 3 && d.Item4 == "completed") &&
                    svc.DroppedStaleEventCount >= 5,
                    "N2 Live WS: barge-in response.cancel advances monotonic turn epoch and drops ALL stale post-cancel & late-epoch deltas");

                // 5. Real loopback tight burst through bounded video queue
                int baseImages = imageFrames.Count;
                for (int i = 1; i <= 16; i++) {
                    bool ok = svc.EnqueueVideoFrame(new MiniCpmOmniVideoFrame {
                        ImageBytes = new byte[] { 0xFF, 0xD8, (byte)i, 0xFF, 0xD9 },
                        TimestampMs = 1000 + i * 33,
                        FrameSeq = 100 + i,
                        Width = 1920,
                        Height = 1080
                    });
                    Check(ok, "N2 Live WS: EnqueueVideoFrame accepted frame " + i);
                }
                await svc.FlushVideoQueueAsync();
                await Task.Delay(100);
                int liveFramesDelivered = imageFrames.Count - baseImages;
                Check(svc.PendingVideoFrameCount == 0 &&
                    svc.EnqueuedVideoFrameCount == 16 &&
                    svc.SentVideoFrameCount + svc.DroppedVideoFrameCount == 16 + 1 && // +1 direct AppendVideoFrameAsync earlier
                    liveFramesDelivered >= 1,
                    "N2 Live WS: bounded video queue flushes cleanly with exact accounted sent+dropped count");

                await svc.CloseAsync();
                Check(!svc.IsConnected, "N2 Live WS: CloseAsync shuts down live WebSocket session cleanly");
            }
        }
    }

    static async Task CheckTrackN2DeterministicFrameBackpressure()
    {
        var transport = new GatingRealtimeTransport();
        var droppedSeqs = new List<long>();
        var opts = new MiniCpmOmniSessionOptions { MaxQueuedVideoFrames = 2 };

        using (var svc = new MiniCpmOmniSessionService(() => transport, opts)) {
            svc.VideoFrameDropped += f => { lock (droppedSeqs) droppedSeqs.Add(f.FrameSeq); };
            await svc.ConnectAsync("ws://127.0.0.1:8001/v1/realtime", MiniCpmOmniPreset.Balanced());

            // Frame 1 enters SendTextAsync and blocks; queue fills with [2, 3], then 4 drops 2, 5 drops 3, 6 drops 4 -> keeps [5, 6].
            svc.EnqueueVideoFrame(new MiniCpmOmniVideoFrame { ImageBytes = new byte[] { 1, 2 }, FrameSeq = 1, TimestampMs = 10 });
            await Task.WhenAny(transport.FirstSendEntered, Task.Delay(3000));
            for (long seq = 2; seq <= 6; seq++) {
                svc.EnqueueVideoFrame(new MiniCpmOmniVideoFrame { ImageBytes = new byte[] { 1, 2 }, FrameSeq = seq, TimestampMs = seq * 10 });
            }
            Check(svc.PendingVideoFrameCount == 2 && svc.DroppedVideoFrameCount == 3,
                "N2 Backpressure: queue stays strictly bounded at 2 and drops 3 stale intermediate frames");

            transport.ReleaseFirstSend();
            await svc.FlushVideoQueueAsync();

            Check(droppedSeqs.SequenceEqual(new long[] { 2, 3, 4 }) &&
                transport.SentFrameSeqs.SequenceEqual(new long[] { 1, 5, 6 }) &&
                svc.SentVideoFrameCount == 3 && svc.DroppedVideoFrameCount == 3 &&
                svc.PendingVideoFrameCount == 0,
                "N2 Backpressure: drops stale frames [2,3,4] and delivers fresh frames [1,5,6] in order");

            await svc.CloseAsync();
        }
    }

    static async Task CheckTrackN2LiveHttpNServiceIntegration()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "arcane-n2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try {
            int mockPort = 0;
            using (var httpServer = new LoopbackHttpMockServer(target => {
                string path = target.Split('?')[0];
                if (path == "/v1/doctor") {
                    return Tuple.Create(200, Json.Write(new {
                        schema_version = 2,
                        os = "windows",
                        b70_count = 1,
                        free_b70_cards = new[] { 0 },
                        supported_arc_count = 1,
                        free_supported_arc_cards = new[] { 0 },
                        checks_v2 = new object[] {
                            new { id = "win11_b70_driver", status = "pass", summary = "Driver 32.0.101.9261 OK", remediation = "" },
                            new { id = "ze_loader_conflict", status = "pass", summary = "Single ze_loader.dll 1.37", remediation = "" },
                            new { id = "win11_wddm_commit_budget", status = "warn", summary = "Commit limit relies on system-managed pagefile auto-grow", remediation = "Ensure free NVMe space." },
                            new { id = "b65_super_disambiguation", status = "skip", summary = "Single B70 detected", remediation = "" },
                            new { id = "amd_opencl_pal_subgroup_canary", status = "skip", summary = "Intel GPU active", remediation = "" }
                        }
                    }));
                }
                if (path == "/v1/fit") {
                    bool fullPle = target.Contains("ple_vram=full");
                    int reqVram = fullPle ? 33563 : 24040;
                    int reqCommit = fullPle ? 35957 : 26329;
                    return Tuple.Create(200, Json.Write(new {
                        @object = "hardware_fit",
                        fit = fullPle ? "no_fit" : "warn",
                        gpu_vram_mb = 32768,
                        required_vram_mb = reqVram,
                        vmm_reserved_va_mb = 0,
                        hpc_budget_mb = 1024,
                        required_commit_mb = reqCommit,
                        commit_limit_mb = 24000,
                        commit_avail_mb = 21000,
                        pagefile_system_managed = true,
                        ple_vram = fullPle ? "full" : "host",
                        host_mapped_ple_mib = fullPle ? 0.0 : 9523.2,
                        formula = FitCheckerService.DellT2CommitFormula,
                        slots = 1,
                        ctx = 32768,
                        kv = "f16",
                        mode = "lossless",
                        model = "agent-venus-35ba3b",
                        warnings = fullPle
                            ? new[] { "VRAM exceeded when PLE is forced into VRAM." }
                            : new[] { "System-managed pagefile can auto-grow to satisfy WDDM commit." },
                        remediation = new[] { "Keep free NVMe space for Windows system-managed pagefile." }
                    }));
                }
                if (path == "/v1/connect/exporters") {
                    string baseRoot = "http://127.0.0.1:" + mockPort.ToString(CultureInfo.InvariantCulture);
                    string baseV1 = baseRoot + "/v1";
                    return Tuple.Create(200, Json.Write(new {
                        @object = "connect_exporters_bundle",
                        schema_version = 1,
                        security_audit = "passed",
                        base_root = baseRoot,
                        base_v1 = baseV1,
                        ollama_base_url = baseRoot,
                        codex = new { target_path = "~/.codex/config.toml", auth_mode = "none", toml = "model = \"live-n2\"\nbase_url = \"" + baseV1 + "\"\n" },
                        claude_code = new { target_path = "~/.claude/settings.json", auth_mode = "local_placeholder", settings = new { env = new { ANTHROPIC_BASE_URL = baseRoot, ANTHROPIC_AUTH_TOKEN = "arcane-local" } } },
                        opencode = new { target_path = "opencode.jsonc", auth_mode = "local_placeholder", jsonc = "// live n2\n{}", parsed = new { } },
                        cline = new { target_path = "~/.cline/data/settings/cline_settings.json", auth_mode = "local_placeholder", settings = new { } },
                        odysseus = new { target_path = "docker-compose.arcane.yml", auth_mode = "none", docker_compose_override_yaml = "services: {}\n", endpoints = new { } },
                        ssn = new { app = "ssn", ssapp_min_version = "0.4.40", tts_endpoint = baseV1 + "/audio/speech" }
                    }));
                }
                return Tuple.Create(404, "{\"error\":\"not_found\"}");
            })) {
                mockPort = httpServer.Port;
                var liveFit = new FitCheckerService();
                var liveDoctor = new DoctorProbeService();
                var liveConnect = new ConnectExporterService();

                // 1. Live GET /v1/fit (R9D pagefile_system_managed=true warn + PLE separation vs ple_vram=full no_fit)
                var fitHost = await liveFit.CheckFitAsync(httpServer.BaseUri, new FitCheckRequest {
                    Model = "agent-venus-35ba3b",
                    Slots = 1,
                    Ctx = 32768,
                    Kv = "f16",
                    Mode = "lossless",
                    PleVramMode = "host"
                });
                var fitFull = await liveFit.CheckFitAsync(httpServer.BaseUri, new FitCheckRequest {
                    Model = "agent-venus-35ba3b",
                    Slots = 1,
                    Ctx = 32768,
                    Kv = "f16",
                    Mode = "lossless",
                    PleVramMode = "full"
                });
                Check(fitHost.Source == "server" && fitHost.Fit == "warn" && fitHost.Fits &&
                    fitHost.PagefileSystemManaged == true &&
                    fitHost.HasAdvisory("WDDM_COMMIT_PAGEFILE_AUTOGROW") &&
                    fitHost.HostMappedPleMiB.HasValue && Math.Abs(fitHost.HostMappedPleMiB.Value - 9523.2) < 0.01 &&
                    fitFull.Source == "server" && fitFull.Fit == "no_fit" && !fitFull.Fits,
                    "N2 Live HTTP /v1/fit: verifies R9D pagefile_system_managed=true warn + PLE host separation vs full no_fit");

                // 2. Live GET /v1/doctor -> DoctorProbeService.ParseDoctorJsonV2
                string doctorJson;
                using (var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(5) }) {
                    doctorJson = await hc.GetStringAsync(new Uri(httpServer.BaseUri, "/v1/doctor"));
                }
                var doctorReport = liveDoctor.ParseDoctorJsonV2(doctorJson);
                var findings = doctorReport.ClassifyKeyFindings();
                Check(doctorReport.SchemaVersion == 2 && doctorReport.B70Count == 1 &&
                    findings.Win11B70Driver?.Status == "pass" &&
                    findings.ZeLoaderConflict?.Status == "pass" &&
                    findings.Win11WddmCommitBudget?.Status == "warn" &&
                    findings.PassCount == 2 && findings.WarnCount == 1 && findings.FailCount == 0,
                    "N2 Live HTTP /v1/doctor: DoctorProbeService parses live schema v2 report and classifies key findings");

                // 3. Live GET /v1/connect/exporters via ExportWithFallbackAsync
                var target = new ConnectTarget {
                    Host = "127.0.0.1",
                    Port = httpServer.Port,
                    ModelId = "agent-venus-35ba3b",
                    ContextLength = 32768
                };
                var liveExporters = await liveConnect.ExportWithFallbackAsync(httpServer.BaseUri, target);
                Check(liveExporters.Source == "live" &&
                    liveExporters.Exports.Count == 6 &&
                    liveExporters.Codex.Content.Contains("live-n2") &&
                    liveExporters.Ssn != null,
                    "N2 Live HTTP /v1/connect/exporters: ExportWithFallbackAsync hits live server and parses all 6 apps");

                // 4. ZeroDupImportPlanService + DesktopReadinessService + WorkloadPresetCatalog wired together end-to-end
                string lmsDir = Path.Combine(tmpDir, "lmstudio", "org", "ajax");
                string refDir = Path.Combine(tmpDir, "refs_must_not_exist");
                Directory.CreateDirectory(lmsDir);
                byte[] ajaxBytes = BuildTestGgufBytes("qwen35", "Ajax-9B", paddingBytes: 1024);
                File.WriteAllBytes(Path.Combine(lmsDir, "ajax-base-Q4_K_M.gguf"), ajaxBytes);
                var scanOpts = new LocalModelCacheScanOptions {
                    Roots = new[] { new LocalModelCacheRoot { Source = "lmstudio", Path = Path.Combine(tmpDir, "lmstudio") } },
                    ReferenceDirectory = refDir,
                    HashMode = "full"
                };
                var zeroDupSvc = new ZeroDupImportPlanService();
                var readinessSvc = new DesktopReadinessService(liveFit, liveDoctor, zeroDupSvc);
                var snapshot = readinessSvc.BuildProductionReadinessSnapshot(
                    configuredEngineExe: null,
                    installedEngineExe: null,
                    selectedLocalModelPath: null,
                    libraryRoots: new string[0],
                    localPort: httpServer.Port,
                    activeModelId: "agent-venus-35ba3b",
                    vramGiBOverride: 32.0,
                    hostRamGiBOverride: 32.0,
                    memoryCommitOverride: new WindowsMemoryCommitSnapshot {
                        Measured = true, TotalPhysicalGiB = 32.0, AvailablePhysicalGiB = 24.0,
                        CommitLimitGiB = 64.0, CommitAvailableGiB = 56.0
                    },
                    fitCheckRequest: new FitCheckRequest {
                        Model = "agent-venus-35ba3b",
                        ModelGb = 32.77,
                        GpuVramMb = 32768,
                        CommitLimitMb = 24000,
                        CommitAvailMb = 21000,
                        PhysTotalMb = 32768,
                        PagefileSystemManaged = true,
                        Slots = 1,
                        Ctx = 32768,
                        Kv = "f16",
                        Mode = "lossless"
                    },
                    doctorReportOverride: doctorReport);
                snapshot.ZeroDupImportPlan = readinessSvc.BuildZeroDupImportPlan(scanOpts);

                var presetBadges = WorkloadPresetCatalog.EvaluateAllFits(
                    liveFit, gpuVramMb: 32768, commitLimitMb: 65536, commitAvailMb: 57344, physTotalMb: 32768, pagefileSystemManaged: true);
                var codingExports = WorkloadPresetCatalog.Coding.BuildConnectExports(liveConnect, port: httpServer.Port);
                string snapshotJson = Json.Write(snapshot.ToPublicJsonObject());

                Check(!Directory.Exists(refDir) &&
                    snapshot.ZeroDupImportPlan.ReadOnly &&
                    snapshot.ZeroDupImportPlan.Summary.DownloadBytesSaved == ajaxBytes.Length &&
                    snapshotJson.Contains("\"zero_dup_import_plan\""),
                    "N2 End-to-End: ZeroDupImportPlanService stays strictly read-only and serializes download savings into SystemReadinessSnapshot");
                Check(snapshot.Diagnostics != null &&
                    snapshot.Diagnostics.FitResult != null &&
                    snapshot.Diagnostics.FitResult.Fit == "warn" &&
                    snapshot.Diagnostics.FitResult.PagefileSystemManaged == true &&
                    snapshot.Diagnostics.FitResult.HasAdvisory("WDDM_COMMIT_PAGEFILE_AUTOGROW") &&
                    snapshot.Diagnostics.FitResult.HasAdvisory("PLE_HOST_MAPPED"),
                    "N2 End-to-End: DesktopReadinessService preserves PagefileSystemManaged=true (R9D warn) and PLE_HOST_MAPPED separation");
                Check(snapshot.Diagnostics.DoctorFindings != null &&
                    snapshot.Diagnostics.DoctorFindings.WarnCount == 1 &&
                    presetBadges.Length == 4 &&
                    presetBadges.First(b => b.PresetId == WorkloadPresetCatalog.CodingId).FitResult.HasAdvisory("PLE_HOST_MAPPED") &&
                    codingExports.Length == 5,
                    "N2 End-to-End: DoctorProbeService findings, WorkloadPresetCatalog fit badges, and ConnectExporterService exports integrate cleanly");

                // Keep stopped target reference for offline fallback check below.
                Check(httpServer.RequestTargets.Any(t => t.StartsWith("/v1/doctor", StringComparison.Ordinal)) &&
                    httpServer.RequestTargets.Any(t => t.StartsWith("/v1/fit", StringComparison.Ordinal)) &&
                    httpServer.RequestTargets.Any(t => t.StartsWith("/v1/connect/exporters", StringComparison.Ordinal)),
                    "N2 Live HTTP: loopback mock server served /v1/doctor, /v1/fit, and /v1/connect/exporters");
            }

            // 5. After mock server is stopped -> ExportWithFallbackAsync falls back cleanly offline!
            var deadUri = new Uri("http://127.0.0.1:" + mockPort.ToString(CultureInfo.InvariantCulture));
            var fallbackExporters = await new ConnectExporterService(timeout: TimeSpan.FromSeconds(2))
                .ExportWithFallbackAsync(deadUri, new ConnectTarget {
                    Host = "127.0.0.1",
                    Port = mockPort,
                    ModelId = "agent-venus-35ba3b",
                    ContextLength = 32768
                });
            Check(fallbackExporters.Source == "offline_fallback" &&
                fallbackExporters.SecurityAuditPassed &&
                fallbackExporters.Exports.Count == 6 &&
                !string.IsNullOrEmpty(fallbackExporters.FallbackReason),
                "N2 Offline Fallback: after server stops, ConnectExporterService.ExportWithFallbackAsync falls back cleanly to audited offline exporters");
        } finally {
            SafeDeleteJunctionOrDir(tmpDir);
        }
    }

    static Task CheckTrackN2DesktopServicesWiring()
    {
        var chat = FreshWindow();
        try {
            Check(chat.MiniCpmOmniSessionService != null &&
                chat.ReadinessService != null &&
                chat.ZeroDupImportPlanService != null &&
                chat.ConnectExporterService != null,
                "N2 Wiring: ChatWindow exposes MiniCpmOmniSessionService alongside ReadinessService, ZeroDupImportPlanService, and ConnectExporterService");
        } finally {
            chat.Window.Close();
        }
        return Task.CompletedTask;
    }
}
