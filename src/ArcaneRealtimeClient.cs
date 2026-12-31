using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Typed inbound event decoded from /v1/realtime WebSocket JSON frames.
    internal sealed class RealtimeServerEvent
    {
        internal string Type { get; set; }
        internal string RawJson { get; set; }
        internal string ResponseId { get; set; }
        internal string PromptId { get; set; }
        internal string TextDelta { get; set; }
        internal string TranscriptDelta { get; set; }
        internal byte[] AudioPcmBytes { get; set; }
        internal RealtimeVideoProcessedEvent VideoProcessed { get; set; }
        internal string HdRequestedReason { get; set; }
        internal bool HdPending { get; set; }
        internal string SessionVideoPolicy { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal bool IsStalePrompt { get; set; }
    }

    // Async ClientWebSocket client for Arcane's /v1/realtime duplex voice + camera/screen streaming API
    // (MiniCPM-o 5.5 --omni, built on top of ArcaneRealtimeProtocol.cs DTOs).
    internal sealed class ArcaneRealtimeClient : IDisposable
    {
        const int ReceiveBufferBytes = 16384;
        const int MaxMessageBytes = 16 * 1024 * 1024;

        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        readonly object stateLock = new object();
        readonly HashSet<string> cancelledPrompts = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> cancelledOrder = new Queue<string>();

        ClientWebSocket socket;
        CancellationTokenSource lifetimeCts;
        Task receiveTask;
        bool disposed;

        internal bool IsConnected
        {
            get {
                lock (stateLock) {
                    return !disposed && socket != null && socket.State == WebSocketState.Open;
                }
            }
        }

        internal Uri ConnectedUri { get; private set; }
        internal string RequestedVideoPolicy { get; private set; } = ArcaneVideoPolicy.Full;
        internal string ActiveVideoPolicy { get; private set; } = ArcaneVideoPolicy.Full;
        internal string ActivePromptId { get; private set; }
        internal string LastCompletedPromptId { get; private set; }

        internal event Action<RealtimeServerEvent> EventReceived;
        internal event Action<string, string> TextDelta;
        internal event Action<string, byte[]> AudioDelta;
        internal event Action<string, string> AudioTranscriptDelta;
        internal event Action<RealtimeVideoProcessedEvent> VideoProcessed;
        internal event Action<string, bool> HdRequested;
        internal event Action<string> VideoPolicyUpdated;
        internal event Action<string, string> ResponseDone;
        internal event Action<string, string> ErrorReceived;
        internal event Action<Exception> Disconnected;

        internal Task ConnectAsync(
            ArcaneServer server,
            RealtimeVideoSessionOptions videoOptions = null,
            string wireProtocol = null,
            string bearerToken = null,
            CancellationToken token = default(CancellationToken))
        {
            if (server == null) throw new ArgumentNullException(nameof(server));
            var opts = videoOptions ?? new RealtimeVideoSessionOptions();
            Uri uri = server.RealtimeUri(opts, wireProtocol);
            return ConnectAsync(uri, bearerToken, opts, token);
        }

        internal async Task ConnectAsync(
            Uri uri,
            string bearerToken = null,
            RealtimeVideoSessionOptions initialVideo = null,
            CancellationToken token = default(CancellationToken))
        {
            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            if (uri == null) throw new ArgumentNullException(nameof(uri));
            if (uri.Scheme != "ws" && uri.Scheme != "wss")
                throw new ArgumentException("Realtime URI must use ws or wss scheme.", nameof(uri));

            var opts = initialVideo ?? new RealtimeVideoSessionOptions();
            opts.Validate();

            ClientWebSocket ws = new ClientWebSocket();
            CancellationTokenSource cts = new CancellationTokenSource();
            try {
                if (!string.IsNullOrWhiteSpace(bearerToken)) {
                    string clean = bearerToken.Trim();
                    if (clean.Any(char.IsControl))
                        throw new ArgumentException("Bearer token must not contain control characters.", nameof(bearerToken));
                    ws.Options.SetRequestHeader("Authorization", "Bearer " + clean);
                }
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cts.Token)) {
                    try {
                        await ws.ConnectAsync(uri, linked.Token).ConfigureAwait(false);
                    } catch (WebSocketException) when (token.IsCancellationRequested) {
                        token.ThrowIfCancellationRequested();
                    }
                }

                lock (stateLock) {
                    if (disposed) {
                        ws.Dispose();
                        cts.Dispose();
                        throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
                    }
                    if (socket != null) {
                        ws.Dispose();
                        cts.Dispose();
                        throw new InvalidOperationException("Realtime client is already connected.");
                    }
                    socket = ws;
                    lifetimeCts = cts;
                    ConnectedUri = uri;
                    RequestedVideoPolicy = opts.Policy;
                    ActiveVideoPolicy = opts.Policy;
                    receiveTask = Task.Run(() => ReceiveLoopAsync(ws, cts.Token));
                }

                if (initialVideo != null &&
                    (ArcaneVideoPolicy.IsOptInNonDefault(opts.Policy) ||
                     opts.KeyframeIntervalFrames.HasValue ||
                     opts.KeyframeIntervalMs.HasValue ||
                     opts.MaxPendingFrames.HasValue)) {
                    await SendJsonAsync(opts.SerializeSessionUpdate(), token).ConfigureAwait(false);
                }
            } catch {
                lock (stateLock) {
                    if (ReferenceEquals(socket, ws)) {
                        socket = null;
                        lifetimeCts = null;
                    }
                }
                try { cts.Cancel(); } catch { }
                try { ws.Dispose(); } catch { }
                try { cts.Dispose(); } catch { }
                throw;
            }
        }

        internal async Task UpdateSessionAsync(
            RealtimeVideoSessionOptions videoOptions,
            string instructions = null,
            string voice = null,
            string[] modalities = null,
            CancellationToken token = default(CancellationToken))
        {
            ThrowIfDisposed();
            var opts = videoOptions ?? new RealtimeVideoSessionOptions();
            opts.Validate();

            var video = new Dictionary<string, object> {
                ["policy"] = opts.Policy
            };
            if (opts.KeyframeIntervalFrames.HasValue)
                video["keyframe_interval_frames"] = opts.KeyframeIntervalFrames.Value;
            if (opts.KeyframeIntervalMs.HasValue)
                video["keyframe_interval_ms"] = opts.KeyframeIntervalMs.Value;
            if (opts.MaxPendingFrames.HasValue)
                video["max_pending_frames"] = opts.MaxPendingFrames.Value;

            var session = new Dictionary<string, object> {
                ["video"] = video
            };
            if (!string.IsNullOrWhiteSpace(instructions)) session["instructions"] = instructions;
            if (!string.IsNullOrWhiteSpace(voice)) session["voice"] = voice.Trim();
            if (modalities != null && modalities.Length > 0) session["modalities"] = modalities;

            string payload = Json.Write(new Dictionary<string, object> {
                ["type"] = "session.update",
                ["session"] = session
            });
            await SendJsonAsync(payload, token).ConfigureAwait(false);
            lock (stateLock) {
                RequestedVideoPolicy = opts.Policy;
                ActiveVideoPolicy = opts.Policy;
            }
        }

        internal Task AppendAudioAsync(byte[] pcm16Bytes, CancellationToken token = default(CancellationToken))
        {
            if (pcm16Bytes == null) throw new ArgumentNullException(nameof(pcm16Bytes));
            if (pcm16Bytes.Length == 0) return Task.CompletedTask;
            string payload = Json.Write(new Dictionary<string, object> {
                ["type"] = "input_audio_buffer.append",
                ["audio"] = Convert.ToBase64String(pcm16Bytes)
            });
            return SendJsonAsync(payload, token);
        }

        internal Task CommitAudioAsync(CancellationToken token = default(CancellationToken)) =>
            SendJsonAsync(Json.Write(new Dictionary<string, object> { ["type"] = "input_audio_buffer.commit" }), token);

        internal Task ClearAudioAsync(CancellationToken token = default(CancellationToken)) =>
            SendJsonAsync(Json.Write(new Dictionary<string, object> { ["type"] = "input_audio_buffer.clear" }), token);

        internal Task AppendVideoFrameAsync(
            int width,
            int height,
            byte[] rgb24Bytes,
            long timestampMs,
            bool requestHd = false,
            string hdReason = null,
            CancellationToken token = default(CancellationToken))
        {
            string payload = RealtimeVideoEvents.SerializeAppendFrame(
                width, height, rgb24Bytes, timestampMs, requestHd, hdReason);
            return SendJsonAsync(payload, token);
        }

        internal Task RequestHdAsync(string reason = "on_demand", CancellationToken token = default(CancellationToken)) =>
            SendJsonAsync(RealtimeVideoEvents.SerializeRequestHd(reason), token);

        internal Task ClearVideoBufferAsync(CancellationToken token = default(CancellationToken)) =>
            SendJsonAsync(RealtimeVideoEvents.SerializeClear(), token);

        internal Task ResetVideoBufferAsync(CancellationToken token = default(CancellationToken)) =>
            SendJsonAsync(RealtimeVideoEvents.SerializeReset(), token);

        internal Task SendUserTextAsync(string text, CancellationToken token = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("User text must not be empty.", nameof(text));
            string payload = Json.Write(new Dictionary<string, object> {
                ["type"] = "conversation.item.create",
                ["item"] = new Dictionary<string, object> {
                    ["type"] = "message",
                    ["role"] = "user",
                    ["content"] = new object[] {
                        new Dictionary<string, object> {
                            ["type"] = "input_text",
                            ["text"] = text
                        }
                    }
                }
            });
            return SendJsonAsync(payload, token);
        }

        internal async Task<string> CreateResponseAsync(
            string promptId = null,
            string instructions = null,
            string[] modalities = null,
            CancellationToken token = default(CancellationToken))
        {
            ThrowIfDisposed();
            string id = string.IsNullOrWhiteSpace(promptId)
                ? "prompt_" + Guid.NewGuid().ToString("N").Substring(0, 16)
                : promptId.Trim();
            if (id.Length > 128 || id.Any(char.IsControl))
                throw new ArgumentException("prompt_id must be <= 128 printable characters.", nameof(promptId));

            var responseObj = new Dictionary<string, object> {
                ["metadata"] = new Dictionary<string, object> { ["prompt_id"] = id }
            };
            if (!string.IsNullOrWhiteSpace(instructions)) responseObj["instructions"] = instructions;
            if (modalities != null && modalities.Length > 0) responseObj["modalities"] = modalities;

            string payload = Json.Write(new Dictionary<string, object> {
                ["type"] = "response.create",
                ["prompt_id"] = id,
                ["response"] = responseObj
            });
            lock (stateLock) {
                ActivePromptId = id;
            }
            await SendJsonAsync(payload, token).ConfigureAwait(false);
            return id;
        }

        internal async Task CancelResponseAsync(CancellationToken token = default(CancellationToken))
        {
            ThrowIfDisposed();
            string cancelledId = null;
            lock (stateLock) {
                if (!string.IsNullOrEmpty(ActivePromptId)) {
                    cancelledId = ActivePromptId;
                    MarkPromptCancelledLocked(cancelledId);
                    ActivePromptId = null;
                }
            }
            var body = new Dictionary<string, object> { ["type"] = "response.cancel" };
            if (!string.IsNullOrEmpty(cancelledId)) body["prompt_id"] = cancelledId;
            await SendJsonAsync(Json.Write(body), token).ConfigureAwait(false);
        }

        internal async Task ResetSessionAsync(CancellationToken token = default(CancellationToken))
        {
            await CancelResponseAsync(token).ConfigureAwait(false);
            await ClearAudioAsync(token).ConfigureAwait(false);
            await ResetVideoBufferAsync(token).ConfigureAwait(false);
        }

        internal async Task CloseAsync(CancellationToken token = default(CancellationToken))
        {
            ClientWebSocket ws;
            CancellationTokenSource cts;
            Task loop;
            lock (stateLock) {
                ws = socket;
                cts = lifetimeCts;
                loop = receiveTask;
            }
            if (ws == null) return;
            try {
                if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived) {
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        timeout.CancelAfter(TimeSpan.FromSeconds(3));
                        await sendLock.WaitAsync(timeout.Token).ConfigureAwait(false);
                        try {
                            if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
                                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "client_close", timeout.Token).ConfigureAwait(false);
                        } finally {
                            sendLock.Release();
                        }
                    }
                }
            } catch {
                try { ws.Abort(); } catch { }
            } finally {
                try { cts?.Cancel(); } catch { }
                if (loop != null) {
                    try { await Task.WhenAny(loop, Task.Delay(1500)).ConfigureAwait(false); } catch { }
                }
            }
        }

        internal async Task SendJsonAsync(string json, CancellationToken token = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(json)) throw new ArgumentException("Payload must not be empty.", nameof(json));
            ClientWebSocket ws;
            CancellationTokenSource cts;
            lock (stateLock) {
                ws = socket;
                cts = lifetimeCts;
            }
            if (ws == null || cts == null || ws.State != WebSocketState.Open)
                throw new InvalidOperationException("Realtime WebSocket is not connected.");

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cts.Token)) {
                await sendLock.WaitAsync(linked.Token).ConfigureAwait(false);
                try {
                    ThrowIfDisposed();
                    if (ws.State != WebSocketState.Open)
                        throw new InvalidOperationException("Realtime WebSocket closed before send.");
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, linked.Token)
                        .ConfigureAwait(false);
                } finally {
                    sendLock.Release();
                }
            }
        }

        async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken cancel)
        {
            var buffer = new byte[ReceiveBufferBytes];
            Exception terminalError = null;
            try {
                while (!cancel.IsCancellationRequested && ws.State == WebSocketState.Open) {
                    using (var ms = new MemoryStream()) {
                        WebSocketReceiveResult result;
                        do {
                            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), cancel).ConfigureAwait(false);
                            if (result.MessageType == WebSocketMessageType.Close)
                                return;
                            if (result.Count > 0) {
                                if (ms.Length + result.Count > MaxMessageBytes)
                                    throw new InvalidDataException("Realtime WebSocket message exceeded 16 MiB limit.");
                                ms.Write(buffer, 0, result.Count);
                            }
                        } while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Text) {
                            string json = Encoding.UTF8.GetString(ms.ToArray());
                            DispatchMessage(json);
                        }
                    }
                }
            } catch (OperationCanceledException) {
            } catch (ObjectDisposedException) {
            } catch (Exception ex) {
                terminalError = ex;
            } finally {
                try { Disconnected?.Invoke(terminalError); } catch { }
            }
        }

        void MarkPromptCancelledLocked(string promptId)
        {
            if (string.IsNullOrEmpty(promptId)) return;
            if (cancelledPrompts.Add(promptId)) {
                cancelledOrder.Enqueue(promptId);
                while (cancelledOrder.Count > 64)
                    cancelledPrompts.Remove(cancelledOrder.Dequeue());
            }
        }

        bool IsPromptCancelled(string promptId)
        {
            if (string.IsNullOrEmpty(promptId)) return false;
            lock (stateLock) {
                return cancelledPrompts.Contains(promptId);
            }
        }

        void DispatchMessage(string json)
        {
            object obj;
            try { obj = Json.Read(json); }
            catch { return; }
            if (!(obj is IDictionary<string, object>)) return;

            string kind = Json.Str(obj, "type") ?? "";
            var respObj = Json.Get(obj, "response");
            string respId = Json.Str(obj, "response_id") ?? Json.Str(respObj, "id");
            string promptId = Json.Str(obj, "prompt_id")
                ?? Json.Str(Json.Get(respObj, "metadata"), "prompt_id")
                ?? Json.Str(Json.Get(obj, "metadata"), "prompt_id");

            if (string.IsNullOrEmpty(promptId)) {
                lock (stateLock) {
                    promptId = ActivePromptId;
                }
            }

            bool stale = IsPromptCancelled(promptId);
            var ev = new RealtimeServerEvent {
                Type = kind,
                RawJson = json,
                ResponseId = respId,
                PromptId = promptId,
                IsStalePrompt = stale
            };

            if (kind == "session.created" || kind == "session.updated") {
                var sess = Json.Get(obj, "session");
                string rawPolicy = Json.Str(Json.Get(sess, "video"), "policy")
                    ?? Json.Str(Json.Get(obj, "video"), "policy")
                    ?? Json.Str(sess, "video_policy");
                string normPolicy = ArcaneVideoPolicy.NormalizeTelemetry(rawPolicy);
                if (normPolicy != null) {
                    ev.SessionVideoPolicy = normPolicy;
                    lock (stateLock) {
                        // Accept server-normalized policies (e.g. requested "adaptive_overview" -> reported "adaptive").
                        ActiveVideoPolicy = normPolicy;
                    }
                    SafeInvoke(() => EventReceived?.Invoke(ev));
                    SafeInvoke(() => VideoPolicyUpdated?.Invoke(normPolicy));
                    return;
                }
            }

            if (RealtimeVideoEvents.TryParseProcessedEvent(obj, out var processed)) {
                ev.VideoProcessed = processed;
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => VideoProcessed?.Invoke(processed));
                return;
            }

            if (kind == RealtimeVideoEvents.TypeHdRequested) {
                ev.HdRequestedReason = Json.Str(obj, "reason");
                ev.HdPending = Json.Flag(obj, "pending_hd");
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => HdRequested?.Invoke(ev.HdRequestedReason, ev.HdPending));
                return;
            }

            if (kind == "response.text.delta" || kind == "response.output_text.delta") {
                string delta = Json.Str(obj, "delta") ?? "";
                ev.TextDelta = delta;
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!stale && delta.Length > 0)
                    SafeInvoke(() => TextDelta?.Invoke(promptId, delta));
                return;
            }

            if (kind == "response.audio_transcript.delta" || kind == "response.output_audio_transcript.delta") {
                string delta = Json.Str(obj, "delta") ?? "";
                ev.TranscriptDelta = delta;
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!stale && delta.Length > 0)
                    SafeInvoke(() => AudioTranscriptDelta?.Invoke(promptId, delta));
                return;
            }

            if (kind == "response.audio.delta" || kind == "response.output_audio.delta") {
                string b64 = Json.Str(obj, "delta");
                if (!string.IsNullOrEmpty(b64)) {
                    try { ev.AudioPcmBytes = Convert.FromBase64String(b64); }
                    catch (FormatException) { }
                }
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!stale && ev.AudioPcmBytes != null && ev.AudioPcmBytes.Length > 0)
                    SafeInvoke(() => AudioDelta?.Invoke(promptId, ev.AudioPcmBytes));
                return;
            }

            if (kind == "response.done") {
                lock (stateLock) {
                    if (!string.IsNullOrEmpty(promptId)) {
                        LastCompletedPromptId = promptId;
                        if (string.Equals(ActivePromptId, promptId, StringComparison.Ordinal))
                            ActivePromptId = null;
                    }
                }
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!stale)
                    SafeInvoke(() => ResponseDone?.Invoke(respId, promptId));
                return;
            }

            if (kind == "error") {
                var err = Json.Get(obj, "error");
                ev.ErrorCode = Json.Str(err, "code") ?? Json.Str(obj, "code");
                ev.ErrorMessage = Json.Str(err, "message") ?? Json.Str(obj, "message") ?? "Realtime server error";
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => ErrorReceived?.Invoke(ev.ErrorCode, ev.ErrorMessage));
                return;
            }

            SafeInvoke(() => EventReceived?.Invoke(ev));
        }

        static void SafeInvoke(Action action)
        {
            try { action(); } catch { }
        }

        void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
        }

        public void Dispose()
        {
            ClientWebSocket ws;
            CancellationTokenSource cts;
            lock (stateLock) {
                if (disposed) return;
                disposed = true;
                ws = socket;
                cts = lifetimeCts;
                socket = null;
                lifetimeCts = null;
            }
            try { cts?.Cancel(); } catch { }
            try { ws?.Abort(); } catch { }
            try { ws?.Dispose(); } catch { }
            try { cts?.Dispose(); } catch { }
            try { sendLock.Dispose(); } catch { }
        }
    }
}
