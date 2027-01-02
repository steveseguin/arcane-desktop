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
        internal string EventId { get; set; }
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
        internal string ResponseStatus { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string ErrorParam { get; set; }
        internal bool IsStalePrompt { get; set; }
        internal bool IsServerInitiated { get; set; }
    }

    // Async ClientWebSocket client for Arcane's /v1/realtime duplex voice + camera/screen streaming API
    // (MiniCPM-o 5.5 --omni, built on top of ArcaneRealtimeProtocol.cs DTOs).
    internal sealed class ArcaneRealtimeClient : IDisposable
    {
        const int ReceiveBufferBytes = 16384;
        const int MaxMessageBytes = 16 * 1024 * 1024;
        const int MaxTrackedResponses = 128;

        sealed class TurnBinding
        {
            internal string PromptId;
            internal string ResponseId;
            internal string CreateEventId;
            internal bool Cancelled;
            internal bool Done;
            internal bool ServerInitiated;
        }

        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        readonly SemaphoreSlim sessionUpdateLock = new SemaphoreSlim(1, 1);
        readonly SemaphoreSlim turnLock = new SemaphoreSlim(1, 1);
        readonly object stateLock = new object();

        readonly Queue<TurnBinding> pendingCreates = new Queue<TurnBinding>();
        readonly Dictionary<string, TurnBinding> responseMap = new Dictionary<string, TurnBinding>(StringComparer.Ordinal);
        readonly Queue<string> responseOrder = new Queue<string>();
        readonly Dictionary<string, TurnBinding> promptMap = new Dictionary<string, TurnBinding>(StringComparer.Ordinal);
        readonly Queue<string> promptOrder = new Queue<string>();
        readonly Dictionary<string, TurnBinding> pendingCreateEvents = new Dictionary<string, TurnBinding>(StringComparer.Ordinal);
        readonly Queue<string> pendingCreateEventOrder = new Queue<string>();
        readonly HashSet<string> pendingCancelEvents = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> pendingCancelEventOrder = new Queue<string>();
        readonly HashSet<string> cancelledPrompts = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> cancelledPromptOrder = new Queue<string>();
        readonly HashSet<string> cancelledResponses = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> cancelledResponseOrder = new Queue<string>();
        readonly Dictionary<string, Tuple<string, long>> pendingSessionUpdates = new Dictionary<string, Tuple<string, long>>(StringComparer.Ordinal);
        readonly Queue<string> pendingSessionUpdateOrder = new Queue<string>();

        TurnBinding activeTurn;
        long sessionUpdateSeq;
        long eventCounter;
        ClientWebSocket socket;
        CancellationTokenSource lifetimeCts;
        Task receiveTask;
        int lockRefCount = 1;
        volatile bool disposed;

        // Optional deterministic test seam wrapping the outbound send operation (null in production).
        internal Func<string, Func<Task>, CancellationToken, Task> SendPipelineForTest { get; set; }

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
        // Null until confirmed by valid server session.created or session.updated telemetry.
        internal string ActiveVideoPolicy { get; private set; }
        internal bool IsVideoPolicyConfirmed { get; private set; }
        internal string ActivePromptId { get; private set; }
        internal string ActiveResponseId { get; private set; }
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
                    ActiveVideoPolicy = null;
                    IsVideoPolicyConfirmed = false;
                    receiveTask = Task.Run(() => ReceiveLoopAsync(ws, cts.Token));
                }

                if (initialVideo != null &&
                    (ArcaneVideoPolicy.IsOptInNonDefault(opts.Policy) ||
                     opts.KeyframeIntervalFrames.HasValue ||
                     opts.KeyframeIntervalMs.HasValue ||
                     opts.MaxPendingFrames.HasValue)) {
                    if (!TryEnterLockOp())
                        throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
                    bool acquired = false;
                    try {
                        await sessionUpdateLock.WaitAsync(token).ConfigureAwait(false);
                        acquired = true;
                        ThrowIfDisposed();
                        await SendJsonAsync(opts.SerializeSessionUpdate(), token).ConfigureAwait(false);
                    } finally {
                        if (acquired) sessionUpdateLock.Release();
                        ExitLockOp();
                    }
                }
            } catch {
                lock (stateLock) {
                    if (ReferenceEquals(socket, ws)) {
                        socket = null;
                        lifetimeCts = null;
                        ConnectedUri = null;
                        RequestedVideoPolicy = ArcaneVideoPolicy.Full;
                        ActiveVideoPolicy = null;
                        IsVideoPolicyConfirmed = false;
                        receiveTask = null;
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

            string eventId = NextEventId();
            string payload = Json.Write(new Dictionary<string, object> {
                ["event_id"] = eventId,
                ["type"] = "session.update",
                ["session"] = session
            });

            if (!TryEnterLockOp())
                throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
            bool acquired = false;
            string prevRequested;
            long seq;
            try {
                await sessionUpdateLock.WaitAsync(token).ConfigureAwait(false);
                acquired = true;
                ThrowIfDisposed();
                lock (stateLock) {
                    prevRequested = RequestedVideoPolicy;
                    seq = ++sessionUpdateSeq;
                    RequestedVideoPolicy = opts.Policy;
                    pendingSessionUpdates[eventId] = Tuple.Create(prevRequested, seq);
                    pendingSessionUpdateOrder.Enqueue(eventId);
                    while (pendingSessionUpdateOrder.Count > MaxTrackedResponses)
                        pendingSessionUpdates.Remove(pendingSessionUpdateOrder.Dequeue());
                }
                try {
                    await SendJsonAsync(payload, token).ConfigureAwait(false);
                } catch {
                    lock (stateLock) {
                        pendingSessionUpdates.Remove(eventId);
                        if (sessionUpdateSeq == seq)
                            RequestedVideoPolicy = prevRequested;
                    }
                    throw;
                }
                // Confirmed ActiveVideoPolicy is updated strictly by valid server telemetry
                // (session.created / session.updated), never by the post-send continuation.
            } finally {
                if (acquired) sessionUpdateLock.Release();
                ExitLockOp();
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

            // Never send unsupported response.metadata to native Arcane /v1/realtime.
            var responseObj = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(instructions)) responseObj["instructions"] = instructions;
            if (modalities != null && modalities.Length > 0) responseObj["modalities"] = modalities;

            string eventId = NextEventId();
            var envelope = new Dictionary<string, object> {
                ["event_id"] = eventId,
                ["type"] = "response.create",
                ["prompt_id"] = id
            };
            if (responseObj.Count > 0) envelope["response"] = responseObj;
            string payload = Json.Write(envelope);

            var binding = new TurnBinding {
                PromptId = id,
                CreateEventId = eventId
            };
            if (!TryEnterLockOp())
                throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
            bool acquired = false;
            try {
                await turnLock.WaitAsync(token).ConfigureAwait(false);
                acquired = true;
                ThrowIfDisposed();
                lock (stateLock) {
                    activeTurn = binding;
                    ActivePromptId = id;
                    ActiveResponseId = null;
                    pendingCreates.Enqueue(binding);
                    while (pendingCreates.Count > MaxTrackedResponses) {
                        var dropped = pendingCreates.Dequeue();
                        if (dropped.CreateEventId != null)
                            pendingCreateEvents.Remove(dropped.CreateEventId);
                    }
                    MapPromptLocked(id, binding);
                    pendingCreateEvents[eventId] = binding;
                    pendingCreateEventOrder.Enqueue(eventId);
                    while (pendingCreateEventOrder.Count > MaxTrackedResponses)
                        pendingCreateEvents.Remove(pendingCreateEventOrder.Dequeue());
                }
                try {
                    await SendJsonAsync(payload, token).ConfigureAwait(false);
                } catch {
                    lock (stateLock) {
                        binding.Done = true;
                        pendingCreateEvents.Remove(eventId);
                        RemovePendingCreateLocked(binding);
                        if (ReferenceEquals(activeTurn, binding)) {
                            activeTurn = null;
                            ActivePromptId = null;
                            ActiveResponseId = null;
                        }
                    }
                    throw;
                }
                return id;
            } finally {
                if (acquired) turnLock.Release();
                ExitLockOp();
            }
        }

        internal async Task CancelResponseAsync(CancellationToken token = default(CancellationToken))
        {
            ThrowIfDisposed();
            string eventId = NextEventId();
            string cancelledPromptId = null;
            string cancelledResponseId = null;
            if (!TryEnterLockOp())
                throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
            bool acquired = false;
            try {
                await turnLock.WaitAsync(token).ConfigureAwait(false);
                acquired = true;
                ThrowIfDisposed();
                lock (stateLock) {
                    if (activeTurn != null) {
                        activeTurn.Cancelled = true;
                        cancelledPromptId = activeTurn.PromptId;
                        cancelledResponseId = activeTurn.ResponseId;
                        MarkPromptCancelledLocked(cancelledPromptId);
                        MarkResponseCancelledLocked(cancelledResponseId);
                        activeTurn = null;
                        ActivePromptId = null;
                        ActiveResponseId = null;
                    } else if (!string.IsNullOrEmpty(ActiveResponseId)) {
                        cancelledResponseId = ActiveResponseId;
                        MarkResponseCancelledLocked(cancelledResponseId);
                        ActiveResponseId = null;
                    }
                    pendingCancelEvents.Add(eventId);
                    pendingCancelEventOrder.Enqueue(eventId);
                    while (pendingCancelEventOrder.Count > MaxTrackedResponses)
                        pendingCancelEvents.Remove(pendingCancelEventOrder.Dequeue());
                }
                var body = new Dictionary<string, object> {
                    ["event_id"] = eventId,
                    ["type"] = "response.cancel"
                };
                if (!string.IsNullOrEmpty(cancelledResponseId)) body["response_id"] = cancelledResponseId;
                if (!string.IsNullOrEmpty(cancelledPromptId)) body["prompt_id"] = cancelledPromptId;
                await SendJsonAsync(Json.Write(body), token).ConfigureAwait(false);
            } finally {
                if (acquired) turnLock.Release();
                ExitLockOp();
            }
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
                    if (!TryEnterLockOp()) return;
                    bool acquired = false;
                    try {
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                            timeout.CancelAfter(TimeSpan.FromSeconds(3));
                            await sendLock.WaitAsync(timeout.Token).ConfigureAwait(false);
                            acquired = true;
                            if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
                                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "client_close", timeout.Token).ConfigureAwait(false);
                        }
                    } finally {
                        if (acquired) sendLock.Release();
                        ExitLockOp();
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
                Func<Task> sendCore = async () => {
                    if (!TryEnterLockOp())
                        throw new ObjectDisposedException(nameof(ArcaneRealtimeClient));
                    bool acquired = false;
                    try {
                        await sendLock.WaitAsync(linked.Token).ConfigureAwait(false);
                        acquired = true;
                        ThrowIfDisposed();
                        if (ws.State != WebSocketState.Open)
                            throw new InvalidOperationException("Realtime WebSocket closed before send.");
                        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, linked.Token)
                            .ConfigureAwait(false);
                    } finally {
                        if (acquired) sendLock.Release();
                        ExitLockOp();
                    }
                };
                var pipeline = SendPipelineForTest;
                if (pipeline != null)
                    await pipeline(json, sendCore, linked.Token).ConfigureAwait(false);
                else
                    await sendCore().ConfigureAwait(false);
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

        string NextEventId() => "evt_" + Interlocked.Increment(ref eventCounter);

        void MapResponseLocked(string responseId, TurnBinding binding)
        {
            if (string.IsNullOrEmpty(responseId) || binding == null) return;
            if (!responseMap.ContainsKey(responseId)) {
                responseOrder.Enqueue(responseId);
                while (responseOrder.Count > MaxTrackedResponses)
                    responseMap.Remove(responseOrder.Dequeue());
            }
            responseMap[responseId] = binding;
        }

        void MapPromptLocked(string promptId, TurnBinding binding)
        {
            if (string.IsNullOrEmpty(promptId) || binding == null) return;
            if (!promptMap.ContainsKey(promptId)) {
                promptOrder.Enqueue(promptId);
                while (promptOrder.Count > MaxTrackedResponses)
                    promptMap.Remove(promptOrder.Dequeue());
            }
            promptMap[promptId] = binding;
        }

        void RemovePendingCreateLocked(TurnBinding target)
        {
            if (target == null || pendingCreates.Count == 0) return;
            int n = pendingCreates.Count;
            for (int i = 0; i < n; i++) {
                var item = pendingCreates.Dequeue();
                if (!ReferenceEquals(item, target))
                    pendingCreates.Enqueue(item);
            }
        }

        void MarkPromptCancelledLocked(string promptId)
        {
            if (string.IsNullOrEmpty(promptId)) return;
            if (cancelledPrompts.Add(promptId)) {
                cancelledPromptOrder.Enqueue(promptId);
                while (cancelledPromptOrder.Count > MaxTrackedResponses)
                    cancelledPrompts.Remove(cancelledPromptOrder.Dequeue());
            }
        }

        void MarkResponseCancelledLocked(string responseId)
        {
            if (string.IsNullOrEmpty(responseId)) return;
            if (cancelledResponses.Add(responseId)) {
                cancelledResponseOrder.Enqueue(responseId);
                while (cancelledResponseOrder.Count > MaxTrackedResponses)
                    cancelledResponses.Remove(cancelledResponseOrder.Dequeue());
            }
        }

        TurnBinding CorrelateLocked(string respId, string explicitPromptId, out string promptId, out bool stale, out bool serverInitiated)
        {
            TurnBinding binding = null;
            serverInitiated = false;
            if (!string.IsNullOrEmpty(respId) && responseMap.TryGetValue(respId, out var byResp)) {
                binding = byResp;
                promptId = !string.IsNullOrEmpty(explicitPromptId) ? explicitPromptId : byResp.PromptId;
                serverInitiated = byResp.ServerInitiated && string.IsNullOrEmpty(promptId);
                stale = byResp.Cancelled ||
                    (!string.IsNullOrEmpty(promptId) && cancelledPrompts.Contains(promptId)) ||
                    cancelledResponses.Contains(respId);
                return binding;
            }
            if (!string.IsNullOrEmpty(explicitPromptId)) {
                promptMap.TryGetValue(explicitPromptId, out binding);
                if (binding != null && !string.IsNullOrEmpty(respId) && string.IsNullOrEmpty(binding.ResponseId)) {
                    binding.ResponseId = respId;
                    MapResponseLocked(respId, binding);
                }
                promptId = explicitPromptId;
                stale = (binding != null && binding.Cancelled) ||
                    cancelledPrompts.Contains(explicitPromptId) ||
                    (!string.IsNullOrEmpty(respId) && cancelledResponses.Contains(respId));
                return binding;
            }
            if (!string.IsNullOrEmpty(respId)) {
                // Unknown response_id without prompt_id: NEVER reassign to current ActivePromptId.
                promptId = null;
                stale = cancelledResponses.Contains(respId);
                serverInitiated = !stale;
                return null;
            }
            // Neither response_id nor prompt_id: do not fabricate attribution onto ActivePromptId.
            promptId = null;
            stale = false;
            return null;
        }

        void SendLateCancelIfNeeded(string responseId)
        {
            if (string.IsNullOrEmpty(responseId) || disposed) return;
            string eventId = NextEventId();
            lock (stateLock) {
                pendingCancelEvents.Add(eventId);
                pendingCancelEventOrder.Enqueue(eventId);
                while (pendingCancelEventOrder.Count > MaxTrackedResponses)
                    pendingCancelEvents.Remove(pendingCancelEventOrder.Dequeue());
            }
            string payload = Json.Write(new Dictionary<string, object> {
                ["event_id"] = eventId,
                ["type"] = "response.cancel",
                ["response_id"] = responseId
            });
            _ = Task.Run(async () => {
                try { await SendJsonAsync(payload, CancellationToken.None).ConfigureAwait(false); }
                catch { }
            });
        }

        void DispatchMessage(string json)
        {
            object obj;
            try { obj = Json.Read(json); }
            catch { return; }
            if (!(obj is IDictionary<string, object>)) return;

            string kind = Json.Str(obj, "type") ?? "";
            string eventId = Json.Str(obj, "event_id");
            var respObj = Json.Get(obj, "response");
            string respId = Json.Str(obj, "response_id") ?? Json.Str(respObj, "id");
            string explicitPromptId = Json.Str(obj, "prompt_id")
                ?? Json.Str(Json.Get(respObj, "metadata"), "prompt_id")
                ?? Json.Str(Json.Get(obj, "metadata"), "prompt_id");

            if (kind == "session.created" || kind == "session.updated") {
                var sess = Json.Get(obj, "session");
                string rawPolicy = Json.Str(Json.Get(sess, "video"), "policy")
                    ?? Json.Str(Json.Get(obj, "video"), "policy")
                    ?? Json.Str(sess, "video_policy");
                string normPolicy = ArcaneVideoPolicy.NormalizeTelemetry(rawPolicy);
                var sessEv = new RealtimeServerEvent {
                    Type = kind,
                    EventId = eventId,
                    RawJson = json,
                    ResponseId = respId,
                    PromptId = explicitPromptId,
                    SessionVideoPolicy = normPolicy
                };
                if (normPolicy != null) {
                    lock (stateLock) {
                        if (!string.IsNullOrEmpty(eventId))
                            pendingSessionUpdates.Remove(eventId);
                        // Accept server-normalized policies (e.g. requested "adaptive_overview" -> reported "adaptive").
                        ActiveVideoPolicy = normPolicy;
                        IsVideoPolicyConfirmed = true;
                    }
                    SafeInvoke(() => EventReceived?.Invoke(sessEv));
                    SafeInvoke(() => VideoPolicyUpdated?.Invoke(normPolicy));
                    return;
                }
                SafeInvoke(() => EventReceived?.Invoke(sessEv));
                return;
            }

            if (kind == "response.created") {
                string createdPromptId = null;
                bool createdStale = false;
                bool createdServerInit = false;
                string lateCancelRespId = null;
                lock (stateLock) {
                    TurnBinding binding = null;
                    if (!string.IsNullOrEmpty(respId) && responseMap.TryGetValue(respId, out var existing)) {
                        binding = existing;
                    } else if (!string.IsNullOrEmpty(explicitPromptId) && promptMap.TryGetValue(explicitPromptId, out var byPrompt)) {
                        binding = byPrompt;
                        RemovePendingCreateLocked(binding);
                    } else if (pendingCreates.Count > 0) {
                        binding = pendingCreates.Dequeue();
                        if (binding.CreateEventId != null)
                            pendingCreateEvents.Remove(binding.CreateEventId);
                    }

                    if (binding != null) {
                        if (!string.IsNullOrEmpty(respId)) {
                            binding.ResponseId = respId;
                            MapResponseLocked(respId, binding);
                        }
                        createdPromptId = binding.PromptId;
                        createdStale = binding.Cancelled ||
                            (!string.IsNullOrEmpty(createdPromptId) && cancelledPrompts.Contains(createdPromptId)) ||
                            (!string.IsNullOrEmpty(respId) && cancelledResponses.Contains(respId));
                        if (createdStale) {
                            MarkResponseCancelledLocked(respId);
                            if (ReferenceEquals(activeTurn, binding)) {
                                activeTurn = null;
                                ActivePromptId = null;
                                ActiveResponseId = null;
                            }
                            lateCancelRespId = respId;
                        } else if (ReferenceEquals(activeTurn, binding)) {
                            ActiveResponseId = respId;
                        }
                    } else {
                        // Server-initiated response (e.g., VAD turn) with no local pending create.
                        createdServerInit = true;
                        if (!string.IsNullOrEmpty(respId)) {
                            var serverBinding = new TurnBinding {
                                PromptId = null,
                                ResponseId = respId,
                                ServerInitiated = true
                            };
                            MapResponseLocked(respId, serverBinding);
                            if (activeTurn == null)
                                ActiveResponseId = respId;
                        }
                    }
                }
                if (lateCancelRespId != null)
                    SendLateCancelIfNeeded(lateCancelRespId);
                var createdEv = new RealtimeServerEvent {
                    Type = kind,
                    EventId = eventId,
                    RawJson = json,
                    ResponseId = respId,
                    PromptId = createdPromptId,
                    IsStalePrompt = createdStale,
                    IsServerInitiated = createdServerInit
                };
                SafeInvoke(() => EventReceived?.Invoke(createdEv));
                return;
            }

            if (kind == "error") {
                var err = Json.Get(obj, "error");
                string errCode = Json.Str(err, "code") ?? Json.Str(obj, "code");
                string errMsg = Json.Str(err, "message") ?? Json.Str(obj, "message") ?? "Realtime server error";
                string errParam = Json.Str(err, "param") ?? Json.Str(obj, "param");
                string errPromptId = explicitPromptId;
                lock (stateLock) {
                    if (!string.IsNullOrEmpty(eventId) && pendingCancelEvents.Remove(eventId)) {
                        // Cancel error (e.g. response_cancel_not_active) must never clear a replacement active turn.
                    } else if (!string.IsNullOrEmpty(eventId) && pendingSessionUpdates.TryGetValue(eventId, out var failedUpdate)) {
                        pendingSessionUpdates.Remove(eventId);
                        // Rejected session.update reverts RequestedVideoPolicy (when still latest)
                        // and preserves prior confirmed ActiveVideoPolicy.
                        if (sessionUpdateSeq == failedUpdate.Item2)
                            RequestedVideoPolicy = failedUpdate.Item1;
                    } else if (!string.IsNullOrEmpty(eventId) && pendingCreateEvents.TryGetValue(eventId, out var failedCreate)) {
                        pendingCreateEvents.Remove(eventId);
                        failedCreate.Done = true;
                        RemovePendingCreateLocked(failedCreate);
                        errPromptId = failedCreate.PromptId;
                        if (ReferenceEquals(activeTurn, failedCreate)) {
                            activeTurn = null;
                            ActivePromptId = null;
                            ActiveResponseId = null;
                        }
                    } else if (errCode != "response_cancel_not_active" &&
                               (errParam == null || !errParam.StartsWith("session.", StringComparison.Ordinal))) {
                        if (!string.IsNullOrEmpty(respId) && responseMap.TryGetValue(respId, out var errByResp)) {
                            errByResp.Done = true;
                            errPromptId = errByResp.PromptId;
                            RemovePendingCreateLocked(errByResp);
                            if (ReferenceEquals(activeTurn, errByResp)) {
                                activeTurn = null;
                                ActivePromptId = null;
                                ActiveResponseId = null;
                            }
                        } else if (!string.IsNullOrEmpty(explicitPromptId) && promptMap.TryGetValue(explicitPromptId, out var errByPrompt)) {
                            errByPrompt.Done = true;
                            RemovePendingCreateLocked(errByPrompt);
                            if (ReferenceEquals(activeTurn, errByPrompt)) {
                                activeTurn = null;
                                ActivePromptId = null;
                                ActiveResponseId = null;
                            }
                        } else if (string.IsNullOrEmpty(respId) && string.IsNullOrEmpty(explicitPromptId) &&
                                   activeTurn != null &&
                                   ((errParam != null && errParam.StartsWith("response.", StringComparison.Ordinal)) ||
                                    string.IsNullOrEmpty(activeTurn.ResponseId))) {
                            errPromptId = activeTurn.PromptId;
                            activeTurn.Done = true;
                            if (activeTurn.CreateEventId != null)
                                pendingCreateEvents.Remove(activeTurn.CreateEventId);
                            RemovePendingCreateLocked(activeTurn);
                            activeTurn = null;
                            ActivePromptId = null;
                            ActiveResponseId = null;
                        }
                    }
                }
                var errEv = new RealtimeServerEvent {
                    Type = kind,
                    EventId = eventId,
                    RawJson = json,
                    ResponseId = respId,
                    PromptId = errPromptId,
                    ErrorCode = errCode,
                    ErrorMessage = errMsg,
                    ErrorParam = errParam
                };
                SafeInvoke(() => EventReceived?.Invoke(errEv));
                SafeInvoke(() => ErrorReceived?.Invoke(errCode, errMsg));
                return;
            }

            if (RealtimeVideoEvents.TryParseProcessedEvent(obj, out var processed)) {
                var vpEv = new RealtimeServerEvent {
                    Type = kind,
                    EventId = eventId,
                    RawJson = json,
                    ResponseId = respId,
                    PromptId = explicitPromptId,
                    VideoProcessed = processed
                };
                SafeInvoke(() => EventReceived?.Invoke(vpEv));
                SafeInvoke(() => VideoProcessed?.Invoke(processed));
                return;
            }

            if (kind == RealtimeVideoEvents.TypeHdRequested) {
                var hdEv = new RealtimeServerEvent {
                    Type = kind,
                    EventId = eventId,
                    RawJson = json,
                    ResponseId = respId,
                    PromptId = explicitPromptId,
                    HdRequestedReason = Json.Str(obj, "reason"),
                    HdPending = Json.Flag(obj, "pending_hd")
                };
                SafeInvoke(() => EventReceived?.Invoke(hdEv));
                SafeInvoke(() => HdRequested?.Invoke(hdEv.HdRequestedReason, hdEv.HdPending));
                return;
            }

            string promptId;
            bool stale;
            bool serverInitiated;
            TurnBinding correlated;
            lock (stateLock) {
                correlated = CorrelateLocked(respId, explicitPromptId, out promptId, out stale, out serverInitiated);
            }

            var ev = new RealtimeServerEvent {
                Type = kind,
                EventId = eventId,
                RawJson = json,
                ResponseId = respId,
                PromptId = promptId,
                IsStalePrompt = stale,
                IsServerInitiated = serverInitiated
            };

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
                string status = Json.Str(respObj, "status") ?? Json.Str(obj, "status");
                ev.ResponseStatus = status;
                bool statusCancelled = string.Equals(status, "cancelled", StringComparison.OrdinalIgnoreCase);
                bool statusFailed = string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase);
                if (statusFailed) {
                    var detailsErr = Json.Get(Json.Get(respObj, "status_details"), "error");
                    ev.ErrorCode = Json.Str(detailsErr, "code") ?? "response_failed";
                    ev.ErrorMessage = Json.Str(detailsErr, "message") ?? "Realtime response failed";
                }
                lock (stateLock) {
                    if (correlated != null) {
                        correlated.Done = true;
                        if (statusCancelled) correlated.Cancelled = true;
                        if (correlated.CreateEventId != null)
                            pendingCreateEvents.Remove(correlated.CreateEventId);
                        RemovePendingCreateLocked(correlated);
                    }
                    if (statusCancelled) {
                        MarkPromptCancelledLocked(promptId);
                        MarkResponseCancelledLocked(respId);
                    }
                    bool matchesActiveTurn = activeTurn != null && (
                        (correlated != null && ReferenceEquals(activeTurn, correlated)) ||
                        (!string.IsNullOrEmpty(respId) && string.Equals(activeTurn.ResponseId, respId, StringComparison.Ordinal)) ||
                        (!string.IsNullOrEmpty(promptId) && string.Equals(activeTurn.PromptId, promptId, StringComparison.Ordinal)));
                    if (matchesActiveTurn) {
                        activeTurn = null;
                        ActivePromptId = null;
                        ActiveResponseId = null;
                    } else if (activeTurn == null && !string.IsNullOrEmpty(respId) &&
                               string.Equals(ActiveResponseId, respId, StringComparison.Ordinal)) {
                        ActiveResponseId = null;
                    }
                    if (!stale && !statusCancelled && !statusFailed && !string.IsNullOrEmpty(promptId))
                        LastCompletedPromptId = promptId;
                }
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!stale && statusFailed)
                    SafeInvoke(() => ErrorReceived?.Invoke(ev.ErrorCode, ev.ErrorMessage));
                if (!stale)
                    SafeInvoke(() => ResponseDone?.Invoke(respId, promptId));
                return;
            }

            SafeInvoke(() => EventReceived?.Invoke(ev));
        }

        static void SafeInvoke(Action action)
        {
            try { action(); } catch { }
        }

        bool TryEnterLockOp()
        {
            while (true) {
                int cur = Volatile.Read(ref lockRefCount);
                if (cur <= 0) return false;
                if (Interlocked.CompareExchange(ref lockRefCount, cur + 1, cur) == cur)
                    return true;
            }
        }

        void ExitLockOp()
        {
            if (Interlocked.Decrement(ref lockRefCount) == 0) {
                try { sendLock.Dispose(); } catch { }
                try { sessionUpdateLock.Dispose(); } catch { }
                try { turnLock.Dispose(); } catch { }
            }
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
                receiveTask = null;
                ConnectedUri = null;
            }
            try { cts?.Cancel(); } catch { }
            try { ws?.Abort(); } catch { }
            try { ws?.Dispose(); } catch { }
            try { cts?.Dispose(); } catch { }
            ExitLockOp();
        }
    }
}
