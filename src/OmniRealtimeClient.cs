using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Frame exchanged over an injectable realtime WebSocket transport.
    internal sealed class RealtimeTransportFrame
    {
        internal WebSocketMessageType MessageType { get; set; }
        internal string Text { get; set; }
        internal byte[] Binary { get; set; }
        internal WebSocketCloseStatus? CloseStatus { get; set; }
        internal string CloseDescription { get; set; }

        internal static RealtimeTransportFrame FromText(string text) =>
            new RealtimeTransportFrame { MessageType = WebSocketMessageType.Text, Text = text ?? "" };

        internal static RealtimeTransportFrame FromBinary(byte[] bytes) =>
            new RealtimeTransportFrame { MessageType = WebSocketMessageType.Binary, Binary = bytes ?? Array.Empty<byte>() };

        internal static RealtimeTransportFrame FromClose(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure, string description = "") =>
            new RealtimeTransportFrame { MessageType = WebSocketMessageType.Close, CloseStatus = status, CloseDescription = description ?? "" };
    }

    // Transport abstraction allowing deterministic Smoke testing of /v1/realtime without a live audio server.
    internal interface IRealtimeTransport : IDisposable
    {
        WebSocketState State { get; }
        Task ConnectAsync(Uri uri, IDictionary<string, string> headers, CancellationToken cancellationToken);
        Task SendTextAsync(string payload, CancellationToken cancellationToken);
        Task<RealtimeTransportFrame> ReceiveAsync(CancellationToken cancellationToken);
        Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken);
        void Abort();
    }

    // Default ClientWebSocket implementation enforcing bounded message frame sizes and strict UTF-8 decoding.
    internal sealed class ClientWebSocketRealtimeTransport : IRealtimeTransport
    {
        const int ReceiveChunkBytes = 16384;

        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly int maxTextBytes;
        readonly int maxBinaryBytes;
        int disposedFlag;

        internal ClientWebSocketRealtimeTransport(
            int maxTextBytes = OmniRealtimeClient.DefaultMaxTextMessageBytes,
            int maxBinaryBytes = OmniRealtimeClient.DefaultMaxAudioChunkBytes)
        {
            if (maxTextBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxTextBytes));
            if (maxBinaryBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBinaryBytes));
            this.maxTextBytes = maxTextBytes;
            this.maxBinaryBytes = maxBinaryBytes;
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        }

        bool IsDisposed => Volatile.Read(ref disposedFlag) != 0;

        public WebSocketState State
        {
            get {
                if (IsDisposed) return WebSocketState.Closed;
                try { return socket.State; }
                catch (ObjectDisposedException) { return WebSocketState.Closed; }
            }
        }

        public async Task ConnectAsync(Uri uri, IDictionary<string, string> headers, CancellationToken cancellationToken)
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(ClientWebSocketRealtimeTransport));
            if (uri == null) throw new ArgumentNullException(nameof(uri));
            if (headers != null) {
                foreach (var kv in headers) {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                    if (kv.Key.Any(char.IsControl) || kv.Value.Any(char.IsControl))
                        throw new ArgumentException("WebSocket request headers must not contain control characters.", nameof(headers));
                    socket.Options.SetRequestHeader(kv.Key, kv.Value);
                }
            }
            try {
                await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
            } catch (WebSocketException) when (cancellationToken.IsCancellationRequested) {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        public Task SendTextAsync(string payload, CancellationToken cancellationToken)
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(ClientWebSocketRealtimeTransport));
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            if (bytes.Length > maxTextBytes)
                throw new InvalidDataException("Outbound realtime text frame exceeded " + maxTextBytes + " byte limit.");
            return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
        }

        public async Task<RealtimeTransportFrame> ReceiveAsync(CancellationToken cancellationToken)
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(ClientWebSocketRealtimeTransport));
            var buffer = new byte[ReceiveChunkBytes];
            using (var ms = new MemoryStream()) {
                WebSocketMessageType firstType = WebSocketMessageType.Text;
                bool haveType = false;
                int limit = maxTextBytes;
                WebSocketReceiveResult result;
                do {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) {
                        return RealtimeTransportFrame.FromClose(
                            result.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            result.CloseStatusDescription ?? "");
                    }
                    if (!haveType) {
                        firstType = result.MessageType;
                        limit = firstType == WebSocketMessageType.Binary ? maxBinaryBytes : maxTextBytes;
                        haveType = true;
                    }
                    if (result.Count > 0) {
                        if (ms.Length + result.Count > limit) {
                            throw new InvalidDataException(
                                "Inbound realtime " + firstType + " frame exceeded " + limit + " byte limit.");
                        }
                        ms.Write(buffer, 0, result.Count);
                    }
                } while (!result.EndOfMessage);

                byte[] payload = ms.ToArray();
                if (firstType == WebSocketMessageType.Binary)
                    return RealtimeTransportFrame.FromBinary(payload);

                string text;
                try {
                    text = new UTF8Encoding(false, true).GetString(payload);
                } catch (DecoderFallbackException ex) {
                    throw new InvalidDataException("Inbound realtime text frame contained invalid UTF-8.", ex);
                }
                return RealtimeTransportFrame.FromText(text);
            }
        }

        public Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken)
        {
            if (IsDisposed) return Task.CompletedTask;
            WebSocketState st;
            try { st = socket.State; }
            catch (ObjectDisposedException) { return Task.CompletedTask; }
            if (st != WebSocketState.Open && st != WebSocketState.CloseReceived)
                return Task.CompletedTask;
            return socket.CloseAsync(closeStatus, statusDescription ?? "", cancellationToken);
        }

        public void Abort()
        {
            try { socket.Abort(); } catch { }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposedFlag, 1) != 0) return;
            try { socket.Abort(); } catch { }
            try { socket.Dispose(); } catch { }
        }
    }

    internal sealed class OmniTurnDetectionConfig
    {
        internal string Type { get; set; } = "server_vad";
        internal double? Threshold { get; set; }
        internal int? PrefixPaddingMs { get; set; }
        internal int? SilenceDurationMs { get; set; }
        internal bool? CreateResponse { get; set; }
        internal bool? InterruptResponse { get; set; }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Type) || Type.Any(char.IsControl) || Type.Length > 64)
                throw new ArgumentException("turn_detection.type must be a non-empty printable token.", nameof(Type));
            if (Threshold.HasValue && (double.IsNaN(Threshold.Value) || double.IsInfinity(Threshold.Value) || Threshold.Value < 0.0 || Threshold.Value > 1.0))
                throw new ArgumentOutOfRangeException(nameof(Threshold), "turn_detection.threshold must be in [0.0, 1.0].");
            if (PrefixPaddingMs.HasValue && PrefixPaddingMs.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(PrefixPaddingMs), "prefix_padding_ms must be >= 0.");
            if (SilenceDurationMs.HasValue && SilenceDurationMs.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(SilenceDurationMs), "silence_duration_ms must be >= 0.");
        }

        internal Dictionary<string, object> ToMap()
        {
            Validate();
            var map = new Dictionary<string, object> {
                ["type"] = Type.Trim()
            };
            if (Threshold.HasValue) map["threshold"] = Threshold.Value;
            if (PrefixPaddingMs.HasValue) map["prefix_padding_ms"] = PrefixPaddingMs.Value;
            if (SilenceDurationMs.HasValue) map["silence_duration_ms"] = SilenceDurationMs.Value;
            if (CreateResponse.HasValue) map["create_response"] = CreateResponse.Value;
            if (InterruptResponse.HasValue) map["interrupt_response"] = InterruptResponse.Value;
            return map;
        }
    }

    internal sealed class OmniSessionConfig
    {
        internal string Model { get; set; }
        internal string[] Modalities { get; set; }
        internal string Voice { get; set; }
        internal string Instructions { get; set; }
        internal string InputAudioFormat { get; set; } = "pcm16";
        internal string OutputAudioFormat { get; set; } = "pcm16";
        internal OmniTurnDetectionConfig TurnDetection { get; set; }
        internal bool? PreserveThinking { get; set; }
        internal bool? ZeroArchive { get; set; }
        internal RealtimeVideoSessionOptions Video { get; set; }
        internal Dictionary<string, object> ExtraSessionFields { get; set; }
        internal Dictionary<string, object> ExtraVideoFields { get; set; }

        static readonly HashSet<string> AllowedAudioFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "pcm16", "pcm24", "g711_ulaw", "g711_alaw"
        };

        internal void Validate()
        {
            if (Model != null && (string.IsNullOrWhiteSpace(Model) || Model.Any(char.IsControl) || Model.Length > 128))
                throw new ArgumentException("session.model must be a printable identifier <= 128 chars.", nameof(Model));
            if (Voice != null && (string.IsNullOrWhiteSpace(Voice) || Voice.Any(char.IsControl) || Voice.Length > 64))
                throw new ArgumentException("session.voice must be a printable identifier <= 64 chars.", nameof(Voice));
            if (Modalities != null) {
                foreach (string m in Modalities) {
                    if (string.IsNullOrWhiteSpace(m) || m.Any(char.IsControl))
                        throw new ArgumentException("session.modalities entries must be non-empty printable strings.", nameof(Modalities));
                }
            }
            if (!string.IsNullOrWhiteSpace(InputAudioFormat) && !AllowedAudioFormats.Contains(InputAudioFormat.Trim()))
                throw new ArgumentException("Unsupported input_audio_format: " + InputAudioFormat, nameof(InputAudioFormat));
            if (!string.IsNullOrWhiteSpace(OutputAudioFormat) && !AllowedAudioFormats.Contains(OutputAudioFormat.Trim()))
                throw new ArgumentException("Unsupported output_audio_format: " + OutputAudioFormat, nameof(OutputAudioFormat));
            TurnDetection?.Validate();
            Video?.Validate();
        }

        internal OmniSessionConfig Clone() => new OmniSessionConfig {
            Model = Model,
            Modalities = Modalities == null ? null : (string[])Modalities.Clone(),
            Voice = Voice,
            Instructions = Instructions,
            InputAudioFormat = InputAudioFormat,
            OutputAudioFormat = OutputAudioFormat,
            TurnDetection = TurnDetection == null ? null : new OmniTurnDetectionConfig {
                Type = TurnDetection.Type,
                Threshold = TurnDetection.Threshold,
                PrefixPaddingMs = TurnDetection.PrefixPaddingMs,
                SilenceDurationMs = TurnDetection.SilenceDurationMs,
                CreateResponse = TurnDetection.CreateResponse,
                InterruptResponse = TurnDetection.InterruptResponse
            },
            PreserveThinking = PreserveThinking,
            ZeroArchive = ZeroArchive,
            Video = Video == null ? null : new RealtimeVideoSessionOptions {
                Policy = Video.Policy,
                KeyframeIntervalFrames = Video.KeyframeIntervalFrames,
                KeyframeIntervalMs = Video.KeyframeIntervalMs,
                MaxPendingFrames = Video.MaxPendingFrames
            },
            ExtraSessionFields = ExtraSessionFields == null ? null : new Dictionary<string, object>(ExtraSessionFields, StringComparer.Ordinal),
            ExtraVideoFields = ExtraVideoFields == null ? null : new Dictionary<string, object>(ExtraVideoFields, StringComparer.Ordinal)
        };

        internal Dictionary<string, object> ToSessionMap()
        {
            Validate();
            var session = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(Model)) session["model"] = Model.Trim();
            if (Modalities != null && Modalities.Length > 0) session["modalities"] = Modalities.Select(m => m.Trim().ToLowerInvariant()).ToArray();
            if (!string.IsNullOrWhiteSpace(Voice)) session["voice"] = Voice.Trim();
            if (Instructions != null) session["instructions"] = Instructions;
            if (!string.IsNullOrWhiteSpace(InputAudioFormat)) session["input_audio_format"] = InputAudioFormat.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(OutputAudioFormat)) session["output_audio_format"] = OutputAudioFormat.Trim().ToLowerInvariant();
            if (TurnDetection != null) session["turn_detection"] = TurnDetection.ToMap();
            if (PreserveThinking.HasValue) session["preserve_thinking"] = PreserveThinking.Value;
            if (ZeroArchive.HasValue) session["zero_archive"] = ZeroArchive.Value;
            if (Video != null || (ExtraVideoFields != null && ExtraVideoFields.Count > 0)) {
                var videoMap = new Dictionary<string, object>(StringComparer.Ordinal);
                if (Video != null) {
                    videoMap["policy"] = Video.Policy;
                    if (Video.KeyframeIntervalFrames.HasValue) videoMap["keyframe_interval_frames"] = Video.KeyframeIntervalFrames.Value;
                    if (Video.KeyframeIntervalMs.HasValue) videoMap["keyframe_interval_ms"] = Video.KeyframeIntervalMs.Value;
                    if (Video.MaxPendingFrames.HasValue) videoMap["max_pending_frames"] = Video.MaxPendingFrames.Value;
                }
                if (ExtraVideoFields != null) {
                    foreach (var kv in ExtraVideoFields) {
                        if (!string.IsNullOrWhiteSpace(kv.Key)) videoMap[kv.Key] = kv.Value;
                    }
                }
                session["video"] = videoMap;
            }
            if (ExtraSessionFields != null) {
                foreach (var kv in ExtraSessionFields) {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !session.ContainsKey(kv.Key))
                        session[kv.Key] = kv.Value;
                }
            }
            return session;
        }
    }

    internal sealed class OmniSessionSnapshot
    {
        internal string Id { get; set; }
        internal string Model { get; set; }
        internal string Voice { get; set; }
        internal string[] Modalities { get; set; } = Array.Empty<string>();
        internal string Instructions { get; set; }
        internal string InputAudioFormat { get; set; }
        internal string OutputAudioFormat { get; set; }
        internal string TurnDetectionType { get; set; }
        internal bool? PreserveThinking { get; set; }
        internal bool? ZeroArchive { get; set; }
        internal string VideoPolicy { get; set; }
    }

    internal sealed class OmniContentPart
    {
        internal string Type { get; set; }
        internal string Text { get; set; }
        internal string ImageUrl { get; set; }
        internal string Detail { get; set; }
        internal string AudioBase64 { get; set; }
        internal string AudioFormat { get; set; }
        internal string Transcript { get; set; }

        internal static OmniContentPart InputText(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return new OmniContentPart { Type = "input_text", Text = text };
        }

        internal static OmniContentPart InputImage(string imageUrlOrDataUri, string detail = null)
        {
            if (string.IsNullOrWhiteSpace(imageUrlOrDataUri))
                throw new ArgumentException("Image URL or data URI is required.", nameof(imageUrlOrDataUri));
            if (imageUrlOrDataUri.Any(char.IsControl))
                throw new ArgumentException("Image URL must not contain control characters.", nameof(imageUrlOrDataUri));
            if (detail != null) {
                string d = detail.Trim().ToLowerInvariant();
                if (d != "auto" && d != "low" && d != "high")
                    throw new ArgumentException("Unsupported image detail level: " + detail, nameof(detail));
                detail = d;
            }
            return new OmniContentPart { Type = "input_image", ImageUrl = imageUrlOrDataUri.Trim(), Detail = detail };
        }

        internal static OmniContentPart InputImageBytes(byte[] imageBytes, string mimeType = "image/jpeg", string detail = null)
        {
            if (imageBytes == null || imageBytes.Length == 0)
                throw new ArgumentException("Image bytes must not be empty.", nameof(imageBytes));
            if (imageBytes.Length > 6 * 1024 * 1024)
                throw new ArgumentOutOfRangeException(nameof(imageBytes), "Image payload exceeds 6 MiB raw limit for 8 MiB text frames.");
            string mime = string.IsNullOrWhiteSpace(mimeType) ? "image/jpeg" : mimeType.Trim().ToLowerInvariant();
            if (!mime.StartsWith("image/", StringComparison.Ordinal) || mime.Any(char.IsControl) || mime.Contains(";"))
                throw new ArgumentException("MIME type must be a simple image/* type.", nameof(mimeType));
            return InputImage("data:" + mime + ";base64," + Convert.ToBase64String(imageBytes), detail);
        }

        internal static OmniContentPart InputAudio(byte[] pcmBytes, string format = "pcm16", string transcript = null)
        {
            if (pcmBytes == null || pcmBytes.Length == 0)
                throw new ArgumentException("Audio bytes must not be empty.", nameof(pcmBytes));
            if (pcmBytes.Length > OmniRealtimeClient.DefaultMaxAudioChunkBytes)
                throw new ArgumentOutOfRangeException(nameof(pcmBytes), "Audio chunk exceeds 16 MiB limit.");
            string fmt = string.IsNullOrWhiteSpace(format) ? "pcm16" : format.Trim().ToLowerInvariant();
            if (fmt == "pcm16" && (pcmBytes.Length % 2) != 0)
                throw new ArgumentException("PCM16 audio payload length must be even (2 bytes per sample).", nameof(pcmBytes));
            return new OmniContentPart {
                Type = "input_audio",
                AudioBase64 = Convert.ToBase64String(pcmBytes),
                AudioFormat = fmt,
                Transcript = transcript
            };
        }

        internal Dictionary<string, object> ToMap()
        {
            if (string.IsNullOrWhiteSpace(Type))
                throw new ArgumentException("Content part type is required.");
            var map = new Dictionary<string, object> { ["type"] = Type };
            if (Type == "input_text" || Type == "text") {
                map["text"] = Text ?? "";
            } else if (Type == "input_image") {
                if (string.IsNullOrWhiteSpace(ImageUrl))
                    throw new ArgumentException("input_image part requires ImageUrl.");
                map["image_url"] = ImageUrl;
                if (!string.IsNullOrEmpty(Detail)) map["detail"] = Detail;
            } else if (Type == "input_audio") {
                if (string.IsNullOrEmpty(AudioBase64))
                    throw new ArgumentException("input_audio part requires AudioBase64.");
                map["audio"] = AudioBase64;
                map["format"] = string.IsNullOrWhiteSpace(AudioFormat) ? "pcm16" : AudioFormat;
                if (!string.IsNullOrEmpty(Transcript)) map["transcript"] = Transcript;
            } else {
                throw new ArgumentException("Unsupported conversation content part type: " + Type);
            }
            return map;
        }
    }

    internal sealed class OmniConversationItem
    {
        internal string Id { get; set; }
        internal string Type { get; set; } = "message";
        internal string Role { get; set; } = "user";
        internal OmniContentPart[] Content { get; set; } = Array.Empty<OmniContentPart>();

        internal Dictionary<string, object> ToMap()
        {
            if (string.IsNullOrWhiteSpace(Role) || (Role != "user" && Role != "assistant" && Role != "system"))
                throw new ArgumentException("Conversation item role must be user, assistant, or system.", nameof(Role));
            if (Content == null || Content.Length == 0)
                throw new ArgumentException("Conversation item must contain at least one content part.", nameof(Content));
            if (Id != null && (Id.Length > 128 || Id.Any(char.IsControl)))
                throw new ArgumentException("Conversation item id must be <= 128 printable chars.", nameof(Id));
            var map = new Dictionary<string, object> {
                ["type"] = string.IsNullOrWhiteSpace(Type) ? "message" : Type.Trim(),
                ["role"] = Role,
                ["content"] = Content.Select(p => {
                    if (p == null) throw new ArgumentException("Conversation item content contains a null part.");
                    return (object)p.ToMap();
                }).ToArray()
            };
            if (!string.IsNullOrWhiteSpace(Id)) map["id"] = Id.Trim();
            return map;
        }
    }

    internal sealed class OmniResponseOptions
    {
        internal string PromptId { get; set; }
        internal string Instructions { get; set; }
        internal string[] Modalities { get; set; }
        internal string Voice { get; set; }
        internal string OutputAudioFormat { get; set; }
        internal int? MaxOutputTokens { get; set; }
        internal Dictionary<string, object> Metadata { get; set; }
    }

    internal sealed class OmniRealtimeServerEvent
    {
        internal string Type { get; set; }
        internal string EventId { get; set; }
        internal string RawJson { get; set; }
        internal string ResponseId { get; set; }
        internal string PromptId { get; set; }
        internal string ItemId { get; set; }
        internal int? AudioStartMs { get; set; }
        internal int? AudioEndMs { get; set; }
        internal OmniSessionSnapshot Session { get; set; }
        internal byte[] AudioPcmBytes { get; set; }
        internal string TranscriptDelta { get; set; }
        internal string TextDelta { get; set; }
        internal string ResponseStatus { get; set; }
        internal RealtimeVideoProcessedEvent VideoProcessed { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorType { get; set; }
        internal string ErrorMessage { get; set; }
        internal string ErrorParam { get; set; }
        internal bool IsKnownEvent { get; set; }
        internal bool IsStale { get; set; }
    }

    internal sealed class OmniRealtimeClientOptions
    {
        internal int MaxTextMessageBytes { get; set; } = OmniRealtimeClient.DefaultMaxTextMessageBytes;
        internal int MaxAudioChunkBytes { get; set; } = OmniRealtimeClient.DefaultMaxAudioChunkBytes;
        internal bool AutoReconnect { get; set; }
        internal int MaxReconnectAttempts { get; set; } = 3;
        internal TimeSpan ReconnectInitialDelay { get; set; } = TimeSpan.FromMilliseconds(250);
        internal TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(10);
        internal double ReconnectBackoffFactor { get; set; } = 2.0;
        internal Func<TimeSpan, CancellationToken, Task> ReconnectDelayAsync { get; set; }

        internal void Validate()
        {
            if (MaxTextMessageBytes <= 0) throw new ArgumentOutOfRangeException(nameof(MaxTextMessageBytes));
            if (MaxAudioChunkBytes <= 0) throw new ArgumentOutOfRangeException(nameof(MaxAudioChunkBytes));
            if (MaxReconnectAttempts < 0) throw new ArgumentOutOfRangeException(nameof(MaxReconnectAttempts));
            if (ReconnectInitialDelay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ReconnectInitialDelay));
            if (ReconnectMaxDelay < ReconnectInitialDelay)
                throw new ArgumentOutOfRangeException(nameof(ReconnectMaxDelay), "ReconnectMaxDelay must be >= ReconnectInitialDelay.");
            if (double.IsNaN(ReconnectBackoffFactor) || double.IsInfinity(ReconnectBackoffFactor) || ReconnectBackoffFactor < 1.0)
                throw new ArgumentOutOfRangeException(nameof(ReconnectBackoffFactor), "ReconnectBackoffFactor must be finite and >= 1.0.");
        }
    }

    // Builders & strict parsers for Arcane's /v1/realtime client and server JSON envelopes.
    internal static class OmniRealtimeProtocol
    {
        static readonly HashSet<string> KnownServerEvents = new HashSet<string>(StringComparer.Ordinal) {
            "session.created",
            "session.updated",
            "input_audio_buffer.speech_started",
            "input_audio_buffer.speech_stopped",
            "response.audio.delta",
            "response.output_audio.delta",
            "response.audio_transcript.delta",
            "response.output_audio_transcript.delta",
            "response.text.delta",
            "response.output_text.delta",
            "response.done",
            "error",
            RealtimeVideoEvents.TypeProcessed,
            RealtimeVideoEvents.TypeCommitted
        };

        internal static bool HasInvalidBareJsonToken(string json)
        {
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < json.Length; i++) {
                char c = json[i];
                if (inString) {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') {
                    inString = true;
                    continue;
                }
                if (char.IsLetter(c) && (i == 0 || (!char.IsLetterOrDigit(json[i - 1]) && json[i - 1] != '_'))) {
                    int start = i;
                    while (i + 1 < json.Length && (char.IsLetterOrDigit(json[i + 1]) || json[i + 1] == '_'))
                        i++;
                    string tok = json.Substring(start, i - start + 1);
                    if (tok != "true" && tok != "false" && tok != "null")
                        return true;
                }
            }
            return false;
        }

        internal static string SerializeSessionUpdate(OmniSessionConfig config, string eventId = null)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            var msg = new Dictionary<string, object> {
                ["type"] = "session.update",
                ["session"] = config.ToSessionMap()
            };
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }

        internal static string SerializeInputAudioAppend(
            byte[] pcm16Bytes,
            int maxAudioChunkBytes = OmniRealtimeClient.DefaultMaxAudioChunkBytes,
            string eventId = null)
        {
            if (pcm16Bytes == null) throw new ArgumentNullException(nameof(pcm16Bytes));
            if (pcm16Bytes.Length == 0) throw new ArgumentException("PCM16 audio chunk must not be empty.", nameof(pcm16Bytes));
            if (pcm16Bytes.Length > maxAudioChunkBytes)
                throw new ArgumentOutOfRangeException(nameof(pcm16Bytes), "PCM16 audio chunk exceeded " + maxAudioChunkBytes + " byte limit.");
            if ((pcm16Bytes.Length % 2) != 0)
                throw new ArgumentException("PCM16 audio payload length must be even (2 bytes per sample).", nameof(pcm16Bytes));

            var msg = new Dictionary<string, object> {
                ["type"] = "input_audio_buffer.append",
                ["audio"] = Convert.ToBase64String(pcm16Bytes)
            };
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }

        internal static string SerializeInputAudioCommit(string eventId = null)
        {
            var msg = new Dictionary<string, object> { ["type"] = "input_audio_buffer.commit" };
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }

        internal static string SerializeInputAudioClear(string eventId = null)
        {
            var msg = new Dictionary<string, object> { ["type"] = "input_audio_buffer.clear" };
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }

        internal static string SerializeConversationItemCreate(OmniConversationItem item, string previousItemId = null, string eventId = null)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            var msg = new Dictionary<string, object> {
                ["type"] = "conversation.item.create",
                ["item"] = item.ToMap()
            };
            if (!string.IsNullOrWhiteSpace(previousItemId)) msg["previous_item_id"] = previousItemId.Trim();
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }

        internal static string SerializeResponseCreate(string promptId, OmniResponseOptions options = null, string eventId = null)
        {
            if (string.IsNullOrWhiteSpace(promptId) || promptId.Length > 128 || promptId.Any(char.IsControl))
                throw new ArgumentException("prompt_id must be 1..128 printable characters.", nameof(promptId));

            var metadata = new Dictionary<string, object>(StringComparer.Ordinal);
            if (options != null && options.Metadata != null) {
                foreach (var kv in options.Metadata) metadata[kv.Key] = kv.Value;
            }
            metadata["prompt_id"] = promptId.Trim();

            var response = new Dictionary<string, object> {
                ["metadata"] = metadata
            };
            if (options != null) {
                if (!string.IsNullOrWhiteSpace(options.Instructions)) response["instructions"] = options.Instructions;
                if (options.Modalities != null && options.Modalities.Length > 0) response["modalities"] = options.Modalities;
                if (!string.IsNullOrWhiteSpace(options.Voice)) response["voice"] = options.Voice.Trim();
                if (!string.IsNullOrWhiteSpace(options.OutputAudioFormat)) response["output_audio_format"] = options.OutputAudioFormat.Trim().ToLowerInvariant();
                if (options.MaxOutputTokens.HasValue) {
                    if (options.MaxOutputTokens.Value < 1)
                        throw new ArgumentOutOfRangeException(nameof(options), "max_output_tokens must be >= 1.");
                    response["max_output_tokens"] = options.MaxOutputTokens.Value;
                }
            }

            var msg = new Dictionary<string, object> {
                ["type"] = "response.create",
                ["prompt_id"] = promptId.Trim(),
                ["response"] = response
            };
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }

        internal static string SerializeResponseCancel(
            string responseId = null,
            string promptId = null,
            string eventId = null,
            IDictionary<string, object> extraFields = null)
        {
            var msg = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "response.cancel" };
            if (!string.IsNullOrWhiteSpace(responseId)) msg["response_id"] = responseId.Trim();
            if (!string.IsNullOrWhiteSpace(promptId)) msg["prompt_id"] = promptId.Trim();
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            if (extraFields != null) {
                foreach (var kv in extraFields) {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !msg.ContainsKey(kv.Key))
                        msg[kv.Key] = kv.Value;
                }
            }
            return Json.Write(msg);
        }

        static OmniSessionSnapshot ParseSessionSnapshot(object sessObj, object rootObj)
        {
            if (!(sessObj is IDictionary<string, object>)) return null;
            var rawModalities = Json.Get(sessObj, "modalities") as object[];
            string[] modalities = rawModalities == null
                ? Array.Empty<string>()
                : rawModalities.Where(m => m is string).Cast<string>().ToArray();
            string rawPolicy = Json.Str(Json.Get(sessObj, "video"), "policy")
                ?? Json.Str(Json.Get(rootObj, "video"), "policy")
                ?? Json.Str(sessObj, "video_policy");
            return new OmniSessionSnapshot {
                Id = Json.Str(sessObj, "id"),
                Model = Json.Str(sessObj, "model"),
                Voice = Json.Str(sessObj, "voice"),
                Modalities = modalities,
                Instructions = Json.Str(sessObj, "instructions"),
                InputAudioFormat = Json.Str(sessObj, "input_audio_format"),
                OutputAudioFormat = Json.Str(sessObj, "output_audio_format"),
                TurnDetectionType = Json.Str(Json.Get(sessObj, "turn_detection"), "type"),
                PreserveThinking = VisionTelemetry.ParseBool(Json.Get(sessObj, "preserve_thinking")),
                ZeroArchive = VisionTelemetry.ParseBool(Json.Get(sessObj, "zero_archive")),
                VideoPolicy = ArcaneVideoPolicy.NormalizeTelemetry(rawPolicy)
            };
        }

        internal static bool TryParseServerEvent(
            string json,
            out OmniRealtimeServerEvent parsed,
            out string error,
            int maxTextBytes = OmniRealtimeClient.DefaultMaxTextMessageBytes,
            int maxAudioBytes = OmniRealtimeClient.DefaultMaxAudioChunkBytes)
        {
            parsed = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json)) {
                error = "Empty realtime server event frame.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(json) > maxTextBytes) {
                error = "Realtime server event exceeded " + maxTextBytes + " byte text frame limit.";
                return false;
            }
            if (HasInvalidBareJsonToken(json)) {
                error = "Realtime server event contains an invalid bare JSON token.";
                return false;
            }

            object obj;
            try {
                obj = Json.Read(json);
            } catch (Exception ex) {
                error = "Malformed realtime server event JSON: " + ex.Message;
                return false;
            }

            var root = obj as IDictionary<string, object>;
            if (root == null) {
                error = "Realtime server event must be a JSON object.";
                return false;
            }

            string type = Json.Str(root, "type");
            if (string.IsNullOrWhiteSpace(type)) {
                error = "Realtime server event is missing a non-empty 'type' field.";
                return false;
            }

            var respObj = Json.Get(root, "response");
            string respId = Json.Str(root, "response_id") ?? Json.Str(respObj, "id");
            string promptId = Json.Str(root, "prompt_id")
                ?? Json.Str(Json.Get(respObj, "metadata"), "prompt_id")
                ?? Json.Str(Json.Get(root, "metadata"), "prompt_id");

            var ev = new OmniRealtimeServerEvent {
                Type = type,
                EventId = Json.Str(root, "event_id"),
                RawJson = json,
                ResponseId = respId,
                PromptId = promptId,
                ItemId = Json.Str(root, "item_id"),
                IsKnownEvent = KnownServerEvents.Contains(type)
            };

            if (type == "session.created" || type == "session.updated") {
                ev.Session = ParseSessionSnapshot(Json.Get(root, "session"), root);
            } else if (type == "input_audio_buffer.speech_started") {
                ev.AudioStartMs = VisionTelemetry.ParseNonNegInt(Json.Get(root, "audio_start_ms"));
            } else if (type == "input_audio_buffer.speech_stopped") {
                ev.AudioEndMs = VisionTelemetry.ParseNonNegInt(Json.Get(root, "audio_end_ms"));
            } else if (type == "response.audio.delta" || type == "response.output_audio.delta") {
                string b64 = Json.Str(root, "delta");
                if (b64 == null) {
                    error = type + " is missing a string 'delta' field.";
                    return false;
                }
                if (b64.Length > 0) {
                    long estimatedDecoded = ((long)b64.Length * 3) / 4;
                    if (estimatedDecoded > maxAudioBytes + 4) {
                        error = type + " audio payload exceeded " + maxAudioBytes + " byte chunk limit.";
                        return false;
                    }
                    byte[] decoded;
                    try {
                        decoded = Convert.FromBase64String(b64);
                    } catch (FormatException) {
                        error = type + " contains invalid base64 audio data.";
                        return false;
                    }
                    if (decoded.Length > maxAudioBytes) {
                        error = type + " decoded audio payload exceeded " + maxAudioBytes + " byte chunk limit.";
                        return false;
                    }
                    ev.AudioPcmBytes = decoded;
                } else {
                    ev.AudioPcmBytes = Array.Empty<byte>();
                }
            } else if (type == "response.audio_transcript.delta" || type == "response.output_audio_transcript.delta") {
                ev.TranscriptDelta = Json.Str(root, "delta") ?? "";
            } else if (type == "response.text.delta" || type == "response.output_text.delta") {
                ev.TextDelta = Json.Str(root, "delta") ?? "";
            } else if (type == "response.done") {
                ev.ResponseStatus = Json.Str(respObj, "status") ?? Json.Str(root, "status") ?? "completed";
            } else if (type == "error") {
                var errObj = Json.Get(root, "error");
                ev.ErrorCode = Json.Str(errObj, "code") ?? Json.Str(root, "code");
                ev.ErrorType = Json.Str(errObj, "type") ?? Json.Str(root, "error_type");
                ev.ErrorMessage = Json.Str(errObj, "message") ?? Json.Str(root, "message") ?? "Realtime server error";
                ev.ErrorParam = Json.Str(errObj, "param") ?? Json.Str(root, "param");
            } else if (RealtimeVideoEvents.TryParseProcessedEvent(root, out RealtimeVideoProcessedEvent videoEv)) {
                ev.VideoProcessed = videoEv;
            }

            parsed = ev;
            return true;
        }
    }

    internal interface IOmniRealtimeClient : IDisposable
    {
        bool IsConnected { get; }
        Uri ConnectedUri { get; }
        string ActivePromptId { get; }
        string ActiveResponseId { get; }
        string LastCompletedPromptId { get; }
        OmniSessionSnapshot CurrentSession { get; }
        int DroppedStaleEventCount { get; }
        int ProtocolErrorCount { get; }
        int ReconnectCount { get; }

        event Action<OmniRealtimeServerEvent> EventReceived;
        event Action<OmniSessionSnapshot> SessionUpdated;
        event Action<int?, string> SpeechStarted;
        event Action<int?, string> SpeechStopped;
        event Action<string, byte[]> AudioDelta;
        event Action<string, string> AudioTranscriptDelta;
        event Action<string, string> TextDelta;
        event Action<string, string, string> ResponseDone;
        event Action<string, string> ErrorReceived;
        event Action<int, TimeSpan, Exception> Reconnecting;
        event Action<int> Reconnected;
        event Action<Exception> Disconnected;

        Task ConnectAsync(
            string endpointOrBaseUrl,
            string apiKey = null,
            OmniSessionConfig initialSession = null,
            string model = null,
            string wireProtocol = null,
            CancellationToken cancellationToken = default(CancellationToken));
        Task UpdateSessionAsync(OmniSessionConfig session, CancellationToken cancellationToken = default(CancellationToken));
        Task AppendAudioAsync(byte[] pcm16Bytes, CancellationToken cancellationToken = default(CancellationToken));
        Task CommitAudioAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task ClearAudioAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task CreateConversationItemAsync(OmniConversationItem item, CancellationToken cancellationToken = default(CancellationToken));
        Task SendUserTextAsync(string text, CancellationToken cancellationToken = default(CancellationToken));
        Task<string> CreateResponseAsync(OmniResponseOptions options = null, CancellationToken cancellationToken = default(CancellationToken));
        Task CancelResponseAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task CloseAsync(CancellationToken cancellationToken = default(CancellationToken));
    }

    // Stateful /v1/realtime Omni client supporting loopback-enforced ws:// vs wss:// URL safety,
    // injectable IRealtimeTransport, PCM16 duplex streaming, barge-in stale-packet suppression,
    // bounded frame validation, and configurable reconnect with exponential backoff.
    internal sealed class OmniRealtimeClient : IOmniRealtimeClient
    {
        internal const int DefaultMaxTextMessageBytes = 8 * 1024 * 1024;
        internal const int DefaultMaxAudioChunkBytes = 16 * 1024 * 1024;
        const int MaxCancelledHistory = 128;

        sealed class CtsLease
        {
            internal readonly CancellationTokenSource Source = new CancellationTokenSource();
            int refs = 1;

            internal bool TryRetain()
            {
                while (true) {
                    int cur = Volatile.Read(ref refs);
                    if (cur <= 0) return false;
                    if (Interlocked.CompareExchange(ref refs, cur + 1, cur) == cur) return true;
                }
            }

            internal void Cancel()
            {
                try { Source.Cancel(); }
                catch (ObjectDisposedException) { }
            }

            internal void Release()
            {
                if (Interlocked.Decrement(ref refs) == 0) {
                    try { Source.Dispose(); } catch { }
                }
            }
        }

        readonly Func<IRealtimeTransport> transportFactory;
        readonly OmniRealtimeClientOptions options;
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        readonly object stateLock = new object();
        readonly HashSet<string> cancelledPromptIds = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> cancelledPromptOrder = new Queue<string>();
        readonly HashSet<string> cancelledResponseIds = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> cancelledResponseOrder = new Queue<string>();

        int sendLockRefs = 1;
        IRealtimeTransport transport;
        CtsLease lifetimeLease;
        Task receiveTask;
        IDictionary<string, string> connectHeaders;
        OmniSessionConfig lastSessionConfig;
        bool suppressUnscopedDeltas;
        bool clientClosing;
        bool disposed;
        int droppedStaleEventCount;
        int protocolErrorCount;
        int reconnectCount;

        public bool IsConnected
        {
            get {
                lock (stateLock) {
                    return !disposed && transport != null && transport.State == WebSocketState.Open;
                }
            }
        }

        public Uri ConnectedUri { get; private set; }
        public string ActivePromptId { get; private set; }
        public string ActiveResponseId { get; private set; }
        public string LastCompletedPromptId { get; private set; }
        public OmniSessionSnapshot CurrentSession { get; private set; }
        public int DroppedStaleEventCount => Volatile.Read(ref droppedStaleEventCount);
        public int ProtocolErrorCount => Volatile.Read(ref protocolErrorCount);
        public int ReconnectCount => Volatile.Read(ref reconnectCount);

        public event Action<OmniRealtimeServerEvent> EventReceived;
        public event Action<OmniSessionSnapshot> SessionUpdated;
        public event Action<int?, string> SpeechStarted;
        public event Action<int?, string> SpeechStopped;
        public event Action<string, byte[]> AudioDelta;
        public event Action<string, string> AudioTranscriptDelta;
        public event Action<string, string> TextDelta;
        public event Action<string, string, string> ResponseDone;
        public event Action<string, string> ErrorReceived;
        public event Action<int, TimeSpan, Exception> Reconnecting;
        public event Action<int> Reconnected;
        public event Action<Exception> Disconnected;

        internal OmniRealtimeClient(
            Func<IRealtimeTransport> transportFactory = null,
            OmniRealtimeClientOptions options = null)
        {
            this.options = options ?? new OmniRealtimeClientOptions();
            this.options.Validate();
            this.transportFactory = transportFactory ??
                (() => new ClientWebSocketRealtimeTransport(this.options.MaxTextMessageBytes, this.options.MaxAudioChunkBytes));
        }

        // Derives /v1/realtime from http(s):// or normalizes ws(s):// while forbidding cleartext ws:// to non-loopback hosts.
        internal static Uri NormalizeRealtimeUri(
            string endpointOrBaseUrl,
            string model = null,
            string wireProtocol = null,
            string videoPolicy = null)
        {
            if (string.IsNullOrWhiteSpace(endpointOrBaseUrl))
                throw new ArgumentException("Realtime endpoint URL is required.", nameof(endpointOrBaseUrl));
            string trimmed = endpointOrBaseUrl.Trim();
            if (trimmed.Any(char.IsControl))
                throw new ArgumentException("Realtime endpoint URL must not contain control characters.", nameof(endpointOrBaseUrl));

            Uri parsed;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out parsed))
                throw new ArgumentException("Invalid realtime endpoint URL.", nameof(endpointOrBaseUrl));
            if (!string.IsNullOrEmpty(parsed.UserInfo))
                throw new ArgumentException("Realtime endpoint URL must not contain embedded credentials.", nameof(endpointOrBaseUrl));
            if (!string.IsNullOrEmpty(parsed.Fragment))
                throw new ArgumentException("Realtime endpoint URL must not contain a fragment.", nameof(endpointOrBaseUrl));

            string scheme = parsed.Scheme.ToLowerInvariant();
            string wsScheme;
            bool isHttpBase = false;
            if (scheme == "http") { wsScheme = "ws"; isHttpBase = true; }
            else if (scheme == "https") { wsScheme = "wss"; isHttpBase = true; }
            else if (scheme == "ws") wsScheme = "ws";
            else if (scheme == "wss") wsScheme = "wss";
            else throw new ArgumentException("Unsupported realtime URL scheme: " + parsed.Scheme, nameof(endpointOrBaseUrl));

            if (wsScheme == "ws" && !parsed.IsLoopback)
                throw new ArgumentException("Cleartext ws:// is only permitted for loopback hosts; use wss:// for remote endpoints.", nameof(endpointOrBaseUrl));

            string path = parsed.AbsolutePath;
            if (string.IsNullOrEmpty(path) || path == "/") {
                path = "/v1/realtime";
            } else if (isHttpBase) {
                string cleanPath = path.TrimEnd('/');
                if (cleanPath.EndsWith("/v1/realtime", StringComparison.OrdinalIgnoreCase)) path = cleanPath;
                else if (cleanPath.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) path = cleanPath + "/realtime";
                else path = cleanPath + "/v1/realtime";
            }

            var queryParts = new List<string>();
            if (!string.IsNullOrEmpty(parsed.Query)) {
                string existing = parsed.Query.TrimStart('?');
                if (existing.Length > 0) queryParts.Add(existing);
            }
            if (!string.IsNullOrWhiteSpace(model)) {
                string m = model.Trim();
                if (m.Any(char.IsControl)) throw new ArgumentException("Model name must not contain control characters.", nameof(model));
                queryParts.Add("model=" + Uri.EscapeDataString(m));
            }
            if (!string.IsNullOrWhiteSpace(wireProtocol)) {
                string proto = wireProtocol.Trim().ToLowerInvariant();
                if (proto != "ga" && proto != "p3a" && proto != "beta")
                    throw new ArgumentException("Unsupported realtime wire protocol: " + wireProtocol, nameof(wireProtocol));
                queryParts.Add("protocol=" + Uri.EscapeDataString(proto));
            }
            if (!string.IsNullOrWhiteSpace(videoPolicy)) {
                string normPol = ArcaneVideoPolicy.Normalize(videoPolicy, defaultToFull: false);
                if (ArcaneVideoPolicy.IsOptInNonDefault(normPol))
                    queryParts.Add("video_policy=" + Uri.EscapeDataString(normPol));
            }

            var builder = new UriBuilder(parsed) {
                Scheme = wsScheme,
                Path = path,
                Query = string.Join("&", queryParts),
                Fragment = ""
            };
            return builder.Uri;
        }

        public async Task ConnectAsync(
            string endpointOrBaseUrl,
            string apiKey = null,
            OmniSessionConfig initialSession = null,
            string model = null,
            string wireProtocol = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            string effectiveModel = model ?? initialSession?.Model;
            string videoPolicy = initialSession?.Video?.Policy;
            Uri uri = NormalizeRealtimeUri(endpointOrBaseUrl, effectiveModel, wireProtocol, videoPolicy);
            initialSession?.Validate();

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(apiKey)) {
                string cleanKey = apiKey.Trim();
                if (cleanKey.Any(char.IsControl))
                    throw new ArgumentException("API key must not contain control characters.", nameof(apiKey));
                headers["Authorization"] = "Bearer " + cleanKey;
            }

            IRealtimeTransport t = transportFactory();
            if (t == null) throw new InvalidOperationException("Realtime transport factory returned null.");
            CtsLease lease = null;
            bool receiveLoopStarted = false;

            try {
                lease = new CtsLease();
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.Source.Token)) {
                    await t.ConnectAsync(uri, headers, linked.Token).ConfigureAwait(false);
                }

                lock (stateLock) {
                    if (disposed) {
                        t.Dispose();
                        lease.Release();
                        lease = null;
                        throw new ObjectDisposedException(nameof(OmniRealtimeClient));
                    }
                    if (transport != null) {
                        t.Dispose();
                        lease.Release();
                        lease = null;
                        throw new InvalidOperationException("OmniRealtimeClient is already connected.");
                    }
                    if (!lease.TryRetain()) {
                        t.Dispose();
                        throw new InvalidOperationException("Failed to initialize realtime cancellation lease.");
                    }
                    transport = t;
                    lifetimeLease = lease;
                    connectHeaders = headers;
                    ConnectedUri = uri;
                    lastSessionConfig = initialSession?.Clone();
                    clientClosing = false;
                    receiveLoopStarted = true;
                    try {
                        receiveTask = Task.Run(() => ReceiveLoopAsync(t, lease));
                    } catch {
                        receiveLoopStarted = false;
                        lease.Release();
                        throw;
                    }
                }

                if (initialSession != null) {
                    await SendJsonAsync(OmniRealtimeProtocol.SerializeSessionUpdate(initialSession), cancellationToken)
                        .ConfigureAwait(false);
                }
            } catch {
                CtsLease toCancel = null;
                lock (stateLock) {
                    if (ReferenceEquals(transport, t)) {
                        transport = null;
                        toCancel = lifetimeLease;
                        lifetimeLease = null;
                    }
                }
                if (toCancel != null) {
                    toCancel.Cancel();
                    toCancel.Release();
                } else if (lease != null && !receiveLoopStarted) {
                    lease.Cancel();
                    lease.Release();
                }
                try { t.Dispose(); } catch { }
                throw;
            }
        }

        public async Task UpdateSessionAsync(OmniSessionConfig session, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (session == null) throw new ArgumentNullException(nameof(session));
            string payload = OmniRealtimeProtocol.SerializeSessionUpdate(session);
            await SendJsonAsync(payload, cancellationToken).ConfigureAwait(false);
            lock (stateLock) {
                lastSessionConfig = session.Clone();
            }
        }

        public Task AppendAudioAsync(byte[] pcm16Bytes, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (pcm16Bytes == null) throw new ArgumentNullException(nameof(pcm16Bytes));
            if (pcm16Bytes.Length == 0) return Task.CompletedTask;
            string payload = OmniRealtimeProtocol.SerializeInputAudioAppend(pcm16Bytes, options.MaxAudioChunkBytes);
            return SendJsonAsync(payload, cancellationToken);
        }

        public Task CommitAudioAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return SendJsonAsync(OmniRealtimeProtocol.SerializeInputAudioCommit(), cancellationToken);
        }

        public Task ClearAudioAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return SendJsonAsync(OmniRealtimeProtocol.SerializeInputAudioClear(), cancellationToken);
        }

        public Task CreateConversationItemAsync(OmniConversationItem item, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            string payload = OmniRealtimeProtocol.SerializeConversationItemCreate(item);
            return SendJsonAsync(payload, cancellationToken);
        }

        public Task SendUserTextAsync(string text, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("User text must not be empty.", nameof(text));
            return CreateConversationItemAsync(new OmniConversationItem {
                Role = "user",
                Content = new[] { OmniContentPart.InputText(text) }
            }, cancellationToken);
        }

        public async Task<string> CreateResponseAsync(OmniResponseOptions responseOptions = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            string id = string.IsNullOrWhiteSpace(responseOptions?.PromptId)
                ? "prompt_" + Guid.NewGuid().ToString("N").Substring(0, 16)
                : responseOptions.PromptId.Trim();
            string payload = OmniRealtimeProtocol.SerializeResponseCreate(id, responseOptions);
            string prevPrompt;
            string prevResp;
            bool prevSuppress;
            lock (stateLock) {
                prevPrompt = ActivePromptId;
                prevResp = ActiveResponseId;
                prevSuppress = suppressUnscopedDeltas;
                ActivePromptId = id;
                ActiveResponseId = null;
                suppressUnscopedDeltas = false;
            }
            try {
                await SendJsonAsync(payload, cancellationToken).ConfigureAwait(false);
            } catch {
                lock (stateLock) {
                    if (string.Equals(ActivePromptId, id, StringComparison.Ordinal)) {
                        ActivePromptId = prevPrompt;
                        ActiveResponseId = prevResp;
                        suppressUnscopedDeltas = prevSuppress;
                    }
                }
                throw;
            }
            return id;
        }

        public Task CancelResponseAsync(CancellationToken cancellationToken = default(CancellationToken)) =>
            CancelResponseAsync(null, cancellationToken);

        internal async Task CancelResponseAsync(
            IDictionary<string, object> extraFields,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            string cancelledPrompt;
            string cancelledResp;
            lock (stateLock) {
                cancelledPrompt = ActivePromptId;
                cancelledResp = ActiveResponseId;
                MarkCancelledLocked(cancelledPromptIds, cancelledPromptOrder, cancelledPrompt);
                MarkCancelledLocked(cancelledResponseIds, cancelledResponseOrder, cancelledResp);
                ActivePromptId = null;
                ActiveResponseId = null;
                suppressUnscopedDeltas = true;
            }
            string payload = OmniRealtimeProtocol.SerializeResponseCancel(cancelledResp, cancelledPrompt, null, extraFields);
            await SendJsonAsync(payload, cancellationToken).ConfigureAwait(false);
        }

        internal Task SendRawJsonAsync(string json, CancellationToken cancellationToken = default(CancellationToken)) =>
            SendJsonAsync(json, cancellationToken);

        bool TryRetainSendLock()
        {
            while (true) {
                int cur = Volatile.Read(ref sendLockRefs);
                if (cur <= 0) return false;
                if (Interlocked.CompareExchange(ref sendLockRefs, cur + 1, cur) == cur) return true;
            }
        }

        void ReleaseSendLockRef()
        {
            if (Interlocked.Decrement(ref sendLockRefs) == 0) {
                try { sendLock.Dispose(); } catch { }
            }
        }

        public async Task CloseAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            IRealtimeTransport t;
            CtsLease lease;
            Task loop;
            lock (stateLock) {
                clientClosing = true;
                t = transport;
                lease = lifetimeLease;
                loop = receiveTask;
            }
            if (t == null) return;
            bool hasSendRef = false;
            bool lockHeld = false;
            try {
                if (t.State == WebSocketState.Open || t.State == WebSocketState.CloseReceived) {
                    hasSendRef = TryRetainSendLock();
                    if (hasSendRef) {
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                            timeout.CancelAfter(TimeSpan.FromSeconds(3));
                            await sendLock.WaitAsync(timeout.Token).ConfigureAwait(false);
                            lockHeld = true;
                            if (t.State == WebSocketState.Open || t.State == WebSocketState.CloseReceived)
                                await t.CloseAsync(WebSocketCloseStatus.NormalClosure, "client_close", timeout.Token).ConfigureAwait(false);
                        }
                    } else {
                        t.Abort();
                    }
                }
            } catch {
                t.Abort();
            } finally {
                if (lockHeld) {
                    try { sendLock.Release(); } catch (ObjectDisposedException) { }
                }
                if (hasSendRef) ReleaseSendLockRef();
                lease?.Cancel();
                if (loop != null) {
                    try { await Task.WhenAny(loop, Task.Delay(1500)).ConfigureAwait(false); } catch { }
                }
            }
        }

        async Task SendJsonAsync(string json, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(json)) throw new ArgumentException("Payload must not be empty.", nameof(json));
            if (Encoding.UTF8.GetByteCount(json) > options.MaxTextMessageBytes)
                throw new InvalidDataException("Outbound realtime payload exceeded " + options.MaxTextMessageBytes + " byte limit.");

            IRealtimeTransport t;
            CtsLease lease = null;
            bool hasSendRef = false;
            lock (stateLock) {
                if (disposed) throw new ObjectDisposedException(nameof(OmniRealtimeClient));
                t = transport;
                if (t != null && lifetimeLease != null && lifetimeLease.TryRetain()) {
                    lease = lifetimeLease;
                    hasSendRef = TryRetainSendLock();
                }
            }
            if (t == null || lease == null || t.State != WebSocketState.Open) {
                lease?.Release();
                throw new InvalidOperationException("OmniRealtimeClient is not connected.");
            }
            if (!hasSendRef) {
                lease.Release();
                throw new ObjectDisposedException(nameof(OmniRealtimeClient));
            }

            bool lockHeld = false;
            try {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.Source.Token)) {
                    await sendLock.WaitAsync(linked.Token).ConfigureAwait(false);
                    lockHeld = true;
                    ThrowIfDisposed();
                    lock (stateLock) {
                        t = transport;
                    }
                    if (t == null || t.State != WebSocketState.Open)
                        throw new InvalidOperationException("OmniRealtimeClient closed before send.");
                    await t.SendTextAsync(json, linked.Token).ConfigureAwait(false);
                }
            } finally {
                if (lockHeld) {
                    try { sendLock.Release(); } catch (ObjectDisposedException) { }
                }
                lease.Release();
                ReleaseSendLockRef();
            }
        }

        async Task ReceiveLoopAsync(IRealtimeTransport currentTransport, CtsLease lease)
        {
            CancellationToken cancel = lease.Source.Token;
            Exception terminalError = null;
            bool allowReconnect = options.AutoReconnect;
            IRealtimeTransport active = currentTransport;

            try {
                while (!cancel.IsCancellationRequested) {
                    terminalError = null;
                    bool cleanClose = false;
                    try {
                        while (!cancel.IsCancellationRequested && active.State == WebSocketState.Open) {
                            RealtimeTransportFrame frame = await active.ReceiveAsync(cancel).ConfigureAwait(false);
                            if (frame == null || frame.MessageType == WebSocketMessageType.Close) {
                                cleanClose = true;
                                break;
                            }
                            if (frame.MessageType == WebSocketMessageType.Binary) {
                                if (frame.Binary != null && frame.Binary.Length > options.MaxAudioChunkBytes)
                                    throw new InvalidDataException("Inbound binary audio frame exceeded " + options.MaxAudioChunkBytes + " byte limit.");
                                continue;
                            }
                            if (frame.MessageType == WebSocketMessageType.Text) {
                                DispatchTextFrame(frame.Text);
                            }
                        }
                    } catch (OperationCanceledException) {
                        break;
                    } catch (ObjectDisposedException) {
                        break;
                    } catch (InvalidDataException ex) {
                        terminalError = ex;
                        allowReconnect = false;
                        Interlocked.Increment(ref protocolErrorCount);
                        SafeInvoke(() => ErrorReceived?.Invoke("frame_too_large", ex.Message));
                    } catch (Exception ex) {
                        terminalError = ex;
                    }

                    bool closing;
                    lock (stateLock) {
                        closing = clientClosing || disposed;
                    }
                    if (closing || cancel.IsCancellationRequested) break;
                    if (cleanClose && !options.AutoReconnect) break;

                    if (allowReconnect && options.AutoReconnect) {
                        IRealtimeTransport reconnected = await TryReconnectAsync(active, terminalError, cancel).ConfigureAwait(false);
                        if (reconnected != null) {
                            active = reconnected;
                            continue;
                        }
                    }
                    break;
                }

                SafeInvoke(() => Disconnected?.Invoke(terminalError));
            } finally {
                lease.Release();
            }
        }

        async Task<IRealtimeTransport> TryReconnectAsync(IRealtimeTransport failedTransport, Exception cause, CancellationToken cancel)
        {
            var delayFn = options.ReconnectDelayAsync ?? ((d, ct) => Task.Delay(d, ct));
            double initMs = options.ReconnectInitialDelay.TotalMilliseconds;
            double maxMs = options.ReconnectMaxDelay.TotalMilliseconds;
            for (int attempt = 1; attempt <= options.MaxReconnectAttempts; attempt++) {
                if (cancel.IsCancellationRequested) return null;
                double multiplier = Math.Pow(options.ReconnectBackoffFactor, attempt - 1);
                double rawMs = initMs * multiplier;
                double clampedMs;
                if (double.IsNaN(rawMs) || double.IsInfinity(rawMs) || rawMs < 0.0)
                    clampedMs = initMs == 0.0 ? 0.0 : maxMs;
                else
                    clampedMs = Math.Min(maxMs, rawMs);
                TimeSpan delay = TimeSpan.FromMilliseconds(clampedMs);

                SafeInvoke(() => Reconnecting?.Invoke(attempt, delay, cause));
                try {
                    await delayFn(delay, cancel).ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    return null;
                }

                IRealtimeTransport next = null;
                try {
                    next = transportFactory();
                    if (next == null) continue;
                    Uri uri;
                    IDictionary<string, string> headers;
                    OmniSessionConfig replaySession;
                    lock (stateLock) {
                        if (clientClosing || disposed) {
                            next.Dispose();
                            return null;
                        }
                        uri = ConnectedUri;
                        headers = connectHeaders;
                        replaySession = lastSessionConfig?.Clone();
                    }

                    await next.ConnectAsync(uri, headers, cancel).ConfigureAwait(false);
                    lock (stateLock) {
                        if (clientClosing || disposed) {
                            next.Dispose();
                            return null;
                        }
                        transport = next;
                    }
                    try { failedTransport?.Dispose(); } catch { }
                    failedTransport = next;
                    Interlocked.Increment(ref reconnectCount);

                    if (replaySession != null) {
                        await SendJsonAsync(OmniRealtimeProtocol.SerializeSessionUpdate(replaySession), cancel)
                            .ConfigureAwait(false);
                    }
                    SafeInvoke(() => Reconnected?.Invoke(attempt));
                    return next;
                } catch (OperationCanceledException) {
                    try { next?.Dispose(); } catch { }
                    return null;
                } catch (Exception ex) {
                    cause = ex;
                    lock (stateLock) {
                        if (ReferenceEquals(transport, next))
                            transport = null;
                    }
                    try { next?.Dispose(); } catch { }
                }
            }
            return null;
        }

        static void MarkCancelledLocked(HashSet<string> set, Queue<string> order, string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (set.Add(id)) {
                order.Enqueue(id);
                while (order.Count > MaxCancelledHistory)
                    set.Remove(order.Dequeue());
            }
        }

        void DispatchTextFrame(string json)
        {
            OmniRealtimeServerEvent ev;
            string parseError;
            if (!OmniRealtimeProtocol.TryParseServerEvent(json, out ev, out parseError, options.MaxTextMessageBytes, options.MaxAudioChunkBytes)) {
                Interlocked.Increment(ref protocolErrorCount);
                SafeInvoke(() => ErrorReceived?.Invoke("malformed_event", parseError));
                return;
            }

            bool isStale = false;
            string effectivePromptId = ev.PromptId;
            string effectiveResponseId = ev.ResponseId;

            if (ev.Type == "response.audio.delta" || ev.Type == "response.output_audio.delta" ||
                ev.Type == "response.audio_transcript.delta" || ev.Type == "response.output_audio_transcript.delta" ||
                ev.Type == "response.text.delta" || ev.Type == "response.output_text.delta" ||
                ev.Type == "response.done") {
                lock (stateLock) {
                    bool explicitPromptCancelled = !string.IsNullOrEmpty(ev.PromptId) && cancelledPromptIds.Contains(ev.PromptId);
                    bool explicitRespCancelled = !string.IsNullOrEmpty(ev.ResponseId) && cancelledResponseIds.Contains(ev.ResponseId);
                    bool unscopedAfterCancel = string.IsNullOrEmpty(ev.PromptId) && string.IsNullOrEmpty(ev.ResponseId) && suppressUnscopedDeltas;

                    if (explicitPromptCancelled || explicitRespCancelled || unscopedAfterCancel) {
                        isStale = true;
                        if (!string.IsNullOrEmpty(ev.ResponseId) && explicitPromptCancelled)
                            MarkCancelledLocked(cancelledResponseIds, cancelledResponseOrder, ev.ResponseId);
                    } else {
                        if (string.IsNullOrEmpty(effectivePromptId)) effectivePromptId = ActivePromptId;
                        if (!string.IsNullOrEmpty(ev.ResponseId) && ActiveResponseId == null && !string.IsNullOrEmpty(ActivePromptId))
                            ActiveResponseId = ev.ResponseId;
                        if (string.IsNullOrEmpty(effectiveResponseId)) effectiveResponseId = ActiveResponseId;
                        if (ev.Type == "response.done") {
                            if (!string.IsNullOrEmpty(effectivePromptId)) {
                                LastCompletedPromptId = effectivePromptId;
                                if (string.Equals(ActivePromptId, effectivePromptId, StringComparison.Ordinal)) {
                                    ActivePromptId = null;
                                    ActiveResponseId = null;
                                }
                            } else if (!string.IsNullOrEmpty(effectiveResponseId) &&
                                       string.Equals(ActiveResponseId, effectiveResponseId, StringComparison.Ordinal)) {
                                ActiveResponseId = null;
                            }
                        }
                    }
                }
            }

            ev.PromptId = effectivePromptId;
            ev.ResponseId = effectiveResponseId;
            ev.IsStale = isStale;
            if (isStale) Interlocked.Increment(ref droppedStaleEventCount);

            if ((ev.Type == "session.created" || ev.Type == "session.updated") && ev.Session != null) {
                lock (stateLock) {
                    CurrentSession = ev.Session;
                }
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => SessionUpdated?.Invoke(ev.Session));
                return;
            }

            if (ev.Type == "input_audio_buffer.speech_started") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => SpeechStarted?.Invoke(ev.AudioStartMs, ev.ItemId));
                return;
            }

            if (ev.Type == "input_audio_buffer.speech_stopped") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => SpeechStopped?.Invoke(ev.AudioEndMs, ev.ItemId));
                return;
            }

            if (ev.Type == "response.audio.delta" || ev.Type == "response.output_audio.delta") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!isStale && ev.AudioPcmBytes != null && ev.AudioPcmBytes.Length > 0)
                    SafeInvoke(() => AudioDelta?.Invoke(effectivePromptId, ev.AudioPcmBytes));
                return;
            }

            if (ev.Type == "response.audio_transcript.delta" || ev.Type == "response.output_audio_transcript.delta") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!isStale && !string.IsNullOrEmpty(ev.TranscriptDelta))
                    SafeInvoke(() => AudioTranscriptDelta?.Invoke(effectivePromptId, ev.TranscriptDelta));
                return;
            }

            if (ev.Type == "response.text.delta" || ev.Type == "response.output_text.delta") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!isStale && !string.IsNullOrEmpty(ev.TextDelta))
                    SafeInvoke(() => TextDelta?.Invoke(effectivePromptId, ev.TextDelta));
                return;
            }

            if (ev.Type == "response.done") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                if (!isStale)
                    SafeInvoke(() => ResponseDone?.Invoke(effectiveResponseId, effectivePromptId, ev.ResponseStatus));
                return;
            }

            if (ev.Type == "error") {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                SafeInvoke(() => ErrorReceived?.Invoke(ev.ErrorCode, ev.ErrorMessage));
                return;
            }

            // Unknown or passthrough events are delivered safely without failing the loop.
            SafeInvoke(() => EventReceived?.Invoke(ev));
        }

        static void SafeInvoke(Action action)
        {
            try { action(); } catch { }
        }

        void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(OmniRealtimeClient));
        }

        public void Dispose()
        {
            IRealtimeTransport t;
            CtsLease lease;
            lock (stateLock) {
                if (disposed) return;
                disposed = true;
                clientClosing = true;
                t = transport;
                lease = lifetimeLease;
                transport = null;
                lifetimeLease = null;
            }
            lease?.Cancel();
            try { t?.Abort(); } catch { }
            try { t?.Dispose(); } catch { }
            lease?.Release();
            ReleaseSendLockRef();
        }
    }
}
