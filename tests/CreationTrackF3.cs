using ArcaneDesktop;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class MockRealtimeTransport : IRealtimeTransport
    {
        readonly BlockingCollection<object> inbound = new BlockingCollection<object>();
        internal readonly List<string> SentPayloads = new List<string>();
        internal Uri ConnectedUri { get; private set; }
        internal IDictionary<string, string> Headers { get; private set; }
        internal Action<string, MockRealtimeTransport> OnSend;
        internal Func<Uri, Task> OnConnect;
        internal int ConnectCalls;
        internal bool ClosedByClient;
        internal bool Disposed;
        WebSocketState state = WebSocketState.None;

        public WebSocketState State => Disposed ? WebSocketState.Closed : state;

        internal void EnqueueText(string json) => inbound.Add(RealtimeTransportFrame.FromText(json));
        internal void EnqueueBinary(byte[] bytes) => inbound.Add(RealtimeTransportFrame.FromBinary(bytes));
        internal void EnqueueClose() => inbound.Add(RealtimeTransportFrame.FromClose());
        internal void EnqueueError(Exception ex) => inbound.Add(ex);

        public async Task ConnectAsync(Uri uri, IDictionary<string, string> headers, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref ConnectCalls);
            if (OnConnect != null) await OnConnect(uri).ConfigureAwait(false);
            ConnectedUri = uri;
            Headers = headers == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
            state = WebSocketState.Open;
        }

        public Task SendTextAsync(string payload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (state != WebSocketState.Open) throw new InvalidOperationException("Mock transport is not open.");
            lock (SentPayloads) SentPayloads.Add(payload);
            OnSend?.Invoke(payload, this);
            return Task.CompletedTask;
        }

        public Task<RealtimeTransportFrame> ReceiveAsync(CancellationToken cancellationToken)
        {
            return Task.Run(() => {
                object item = inbound.Take(cancellationToken);
                if (item is Exception ex) throw ex;
                var frame = (RealtimeTransportFrame)item;
                if (frame.MessageType == WebSocketMessageType.Close)
                    state = WebSocketState.CloseReceived;
                return frame;
            }, cancellationToken);
        }

        public Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken)
        {
            ClosedByClient = true;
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
            Disposed = true;
            state = WebSocketState.Closed;
            inbound.CompleteAdding();
        }
    }

    static async Task CheckTrackF3Backend()
    {
        await CheckTrackF3OmniRealtimeClient();
        await CheckTrackF3P2PBridgeClient();
    }

    static async Task CheckTrackF3OmniRealtimeClient()
    {
        // 1. URL normalization, HTTP->WS derivation, and loopback-only cleartext ws:// enforcement.
        Check(OmniRealtimeClient.NormalizeRealtimeUri("http://127.0.0.1:8001").AbsoluteUri == "ws://127.0.0.1:8001/v1/realtime" &&
            OmniRealtimeClient.NormalizeRealtimeUri("http://localhost:8001/v1", "minicpm-o-5.5", "ga").AbsoluteUri ==
                "ws://localhost:8001/v1/realtime?model=minicpm-o-5.5&protocol=ga" &&
            OmniRealtimeClient.NormalizeRealtimeUri("https://remote.example.com", "qwen4", videoPolicy: "exact_slice_cache").AbsoluteUri ==
                "wss://remote.example.com/v1/realtime?model=qwen4&video_policy=exact_slice_cache" &&
            OmniRealtimeClient.NormalizeRealtimeUri("wss://remote.example.com/custom/rt").AbsoluteUri ==
                "wss://remote.example.com/custom/rt" &&
            OmniRealtimeClient.NormalizeRealtimeUri("ws://[::1]:8001/v1/realtime").AbsoluteUri ==
                "ws://[::1]:8001/v1/realtime",
            "F3 OmniRealtimeClient.NormalizeRealtimeUri derives /v1/realtime and preserves wss/loopback schemes");

        bool remoteWsRejected = false;
        try { OmniRealtimeClient.NormalizeRealtimeUri("ws://example.com/v1/realtime"); }
        catch (ArgumentException) { remoteWsRejected = true; }
        bool remoteHttpRejected = false;
        try { OmniRealtimeClient.NormalizeRealtimeUri("http://example.com"); }
        catch (ArgumentException) { remoteHttpRejected = true; }
        bool userInfoRejected = false;
        try { OmniRealtimeClient.NormalizeRealtimeUri("wss://user:pass@example.com/v1/realtime"); }
        catch (ArgumentException) { userInfoRejected = true; }
        bool fragmentRejected = false;
        try { OmniRealtimeClient.NormalizeRealtimeUri("ws://127.0.0.1:8001/v1/realtime#frag"); }
        catch (ArgumentException) { fragmentRejected = true; }
        bool badSchemeRejected = false;
        try { OmniRealtimeClient.NormalizeRealtimeUri("ftp://127.0.0.1:8001"); }
        catch (ArgumentException) { badSchemeRejected = true; }
        Check(remoteWsRejected && remoteHttpRejected && userInfoRejected && fragmentRejected && badSchemeRejected,
            "F3 OmniRealtimeClient rejects remote cleartext ws/http, embedded creds, fragments, and invalid schemes");

        // 2. Client event DTO builders & protocol validation.
        var sessCfg = new OmniSessionConfig {
            Model = "minicpm-o-5.5",
            Modalities = new[] { "text", "audio" },
            Voice = "af_heart",
            Instructions = "Be concise.",
            InputAudioFormat = "pcm16",
            OutputAudioFormat = "pcm16",
            PreserveThinking = true,
            ZeroArchive = true,
            TurnDetection = new OmniTurnDetectionConfig {
                Type = "server_vad",
                Threshold = 0.5,
                PrefixPaddingMs = 200,
                SilenceDurationMs = 450,
                CreateResponse = true,
                InterruptResponse = true
            }
        };
        var sessObj = Json.Read(OmniRealtimeProtocol.SerializeSessionUpdate(sessCfg));
        var sessBody = Json.Get(sessObj, "session");
        Check(Json.Str(sessObj, "type") == "session.update" &&
            Json.Str(sessBody, "voice") == "af_heart" &&
            Json.Str(sessBody, "input_audio_format") == "pcm16" &&
            Json.Str(sessBody, "output_audio_format") == "pcm16" &&
            Equals(Json.Get(sessBody, "preserve_thinking"), true) &&
            Equals(Json.Get(sessBody, "zero_archive"), true) &&
            Json.Str(Json.Get(sessBody, "turn_detection"), "type") == "server_vad",
            "F3 OmniRealtimeProtocol serializes session.update with preserve_thinking, zero_archive, pcm16, and server_vad");

        var itemJson = OmniRealtimeProtocol.SerializeConversationItemCreate(new OmniConversationItem {
            Role = "user",
            Content = new[] {
                OmniContentPart.InputText("Describe this image and clip."),
                OmniContentPart.InputImageBytes(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, "image/jpeg", "high"),
                OmniContentPart.InputAudio(new byte[] { 1, 0, 2, 0 }, "pcm16", "hello")
            }
        });
        var itemObj = Json.Read(itemJson);
        var parts = Json.Get(Json.Get(itemObj, "item"), "content") as object[];
        Check(Json.Str(itemObj, "type") == "conversation.item.create" && parts != null && parts.Length == 3 &&
            Json.Str(parts[0], "type") == "input_text" &&
            Json.Str(parts[1], "type") == "input_image" && Json.Str(parts[1], "image_url").StartsWith("data:image/jpeg;base64,") &&
            Json.Str(parts[2], "type") == "input_audio" && Json.Str(parts[2], "format") == "pcm16",
            "F3 OmniRealtimeProtocol serializes multimodal text/image/audio conversation.item.create");

        bool oddPcmRejected = false;
        try { OmniRealtimeProtocol.SerializeInputAudioAppend(new byte[] { 1, 2, 3 }); }
        catch (ArgumentException) { oddPcmRejected = true; }
        bool oversizeAudioRejected = false;
        try { OmniRealtimeProtocol.SerializeInputAudioAppend(new byte[10], maxAudioChunkBytes: 8); }
        catch (ArgumentOutOfRangeException) { oversizeAudioRejected = true; }
        Check(oddPcmRejected && oversizeAudioRejected,
            "F3 OmniRealtimeProtocol rejects odd-length PCM16 and oversized audio chunks");

        // 3. Server event parsing & malformed/oversized/unknown-event handling.
        Check(OmniRealtimeProtocol.TryParseServerEvent("{\"type\":\"arcane.future_ping\",\"extra\":42}", out var unknownEv, out _) &&
            !unknownEv.IsKnownEvent && unknownEv.Type == "arcane.future_ping",
            "F3 OmniRealtimeProtocol tolerates unknown future server events gracefully");
        Check(!OmniRealtimeProtocol.TryParseServerEvent("not-json", out _, out _) &&
            !OmniRealtimeProtocol.TryParseServerEvent("{\"type\":\"response.done\",\"x\":NaN}", out _, out _) &&
            !OmniRealtimeProtocol.TryParseServerEvent("{\"type\":\"response.audio.delta\",\"delta\":\"!!!bad-b64!!!\"}", out _, out _) &&
            !OmniRealtimeProtocol.TryParseServerEvent("{\"type\":\"session.created\"}", out _, out _, maxTextBytes: 8),
            "F3 OmniRealtimeProtocol rejects malformed JSON, bare NaN, invalid base64, and oversized text frames");

        // 4. Full stateful lifecycle via mock IRealtimeTransport: handshake, session.update, PCM16 append/commit,
        //    speech_started/stopped, response.audio.delta decode, barge-in response.cancel stale suppression, errors.
        var transport = new MockRealtimeTransport();
        var sessionEv = new TaskCompletionSource<OmniSessionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var speechStartEv = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var speechStopEv = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var audioChunks = new ConcurrentQueue<byte[]>();
        var staleLeaked = false;
        var freshAudioDone = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var freshTranscript = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var freshText = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var doneEv = new TaskCompletionSource<Tuple<string, string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverErrEv = new TaskCompletionSource<Tuple<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var malformedErrEv = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var staleSeenCount = 0;

        transport.OnSend = (raw, t) => {
            var obj = Json.Read(raw);
            string kind = Json.Str(obj, "type");
            if (kind == "session.update") {
                t.EnqueueText(Json.Write(new {
                    type = "session.created",
                    session = new {
                        id = "sess_f3_1",
                        model = "minicpm-o-5.5",
                        voice = "af_heart",
                        modalities = new[] { "text", "audio" },
                        input_audio_format = "pcm16",
                        output_audio_format = "pcm16",
                        preserve_thinking = true,
                        zero_archive = true,
                        turn_detection = new { type = "server_vad" }
                    }
                }));
                t.EnqueueText(Json.Write(new {
                    type = "session.updated",
                    session = new {
                        id = "sess_f3_1",
                        model = "minicpm-o-5.5",
                        voice = "af_heart",
                        zero_archive = true
                    }
                }));
            } else if (kind == "input_audio_buffer.commit") {
                t.EnqueueText(Json.Write(new { type = "input_audio_buffer.speech_started", audio_start_ms = 120, item_id = "item_u1" }));
                t.EnqueueText(Json.Write(new { type = "input_audio_buffer.speech_stopped", audio_end_ms = 890, item_id = "item_u1" }));
            } else if (kind == "response.cancel") {
                string cancelledPid = Json.Str(obj, "prompt_id");
                // Inject stale packets: explicit cancelled prompt_id, cancelled response_id, AND unscoped packet.
                t.EnqueueText(Json.Write(new {
                    type = "response.audio.delta",
                    prompt_id = cancelledPid,
                    response_id = "resp_stale_1",
                    delta = Convert.ToBase64String(new byte[] { 0x7F, 0x7F, 0x7F, 0x7F })
                }));
                t.EnqueueText(Json.Write(new {
                    type = "response.text.delta",
                    response_id = "resp_stale_1",
                    delta = "STALE_TEXT"
                }));
                t.EnqueueText(Json.Write(new {
                    type = "response.audio_transcript.delta",
                    delta = "STALE_UNSCOPED"
                }));
                t.EnqueueText(Json.Write(new {
                    type = "response.done",
                    prompt_id = cancelledPid,
                    response = new { id = "resp_stale_1", status = "cancelled" }
                }));
            } else if (kind == "response.create") {
                string pid = Json.Str(obj, "prompt_id");
                if (pid == "prompt_f3_2") {
                    t.EnqueueText(Json.Write(new { type = "unknown.telemetry", info = "ok" }));
                    t.EnqueueText("{broken json");
                    t.EnqueueText(Json.Write(new {
                        type = "error",
                        error = new { code = "rate_limit", message = "slow down" }
                    }));
                    t.EnqueueText(Json.Write(new {
                        type = "response.audio.delta",
                        prompt_id = pid,
                        response_id = "resp_fresh_2",
                        delta = Convert.ToBase64String(new byte[] { 0x01, 0x00, 0x02, 0x00, 0x03, 0x00 })
                    }));
                    t.EnqueueText(Json.Write(new {
                        type = "response.audio_transcript.delta",
                        prompt_id = pid,
                        response_id = "resp_fresh_2",
                        delta = "Hello back."
                    }));
                    t.EnqueueText(Json.Write(new {
                        type = "response.text.delta",
                        prompt_id = pid,
                        response_id = "resp_fresh_2",
                        delta = "Fresh omni answer"
                    }));
                    t.EnqueueText(Json.Write(new {
                        type = "response.done",
                        prompt_id = pid,
                        response = new { id = "resp_fresh_2", status = "completed" }
                    }));
                }
            }
        };

        IOmniRealtimeClient rt = new OmniRealtimeClient(() => transport);
        using (rt) {
            rt.EventReceived += ev => { if (ev.IsStale) Interlocked.Increment(ref staleSeenCount); };
            rt.SessionUpdated += s => { if (s.Id == "sess_f3_1") sessionEv.TrySetResult(s); };
            rt.SpeechStarted += (ms, _) => speechStartEv.TrySetResult(ms);
            rt.SpeechStopped += (ms, _) => speechStopEv.TrySetResult(ms);
            rt.AudioDelta += (pid, pcm) => {
                if (pid != "prompt_f3_2") staleLeaked = true;
                else { audioChunks.Enqueue(pcm); freshAudioDone.TrySetResult(pcm); }
            };
            rt.AudioTranscriptDelta += (pid, d) => {
                if (pid != "prompt_f3_2" || d.Contains("STALE")) staleLeaked = true;
                else freshTranscript.TrySetResult(d);
            };
            rt.TextDelta += (pid, d) => {
                if (pid != "prompt_f3_2" || d.Contains("STALE")) staleLeaked = true;
                else freshText.TrySetResult(d);
            };
            rt.ResponseDone += (rid, pid, status) => doneEv.TrySetResult(Tuple.Create(rid, pid, status));
            rt.ErrorReceived += (code, msg) => {
                if (code == "rate_limit") serverErrEv.TrySetResult(Tuple.Create(code, msg));
                if (code == "malformed_event") malformedErrEv.TrySetResult(msg);
            };

            await rt.ConnectAsync("http://127.0.0.1:8001", "sk-f3-secret", sessCfg);
            Check(rt.IsConnected &&
                rt.ConnectedUri.AbsoluteUri == "ws://127.0.0.1:8001/v1/realtime?model=minicpm-o-5.5" &&
                transport.Headers["Authorization"] == "Bearer sk-f3-secret",
                "F3 OmniRealtimeClient connects with derived /v1/realtime URI and Authorization Bearer header");

            await rt.AppendAudioAsync(new byte[] { 10, 0, 20, 0, 30, 0 });
            await rt.CommitAudioAsync();
            await rt.ClearAudioAsync();
            await rt.SendUserTextAsync("Hi omni");

            string p1 = await rt.CreateResponseAsync(new OmniResponseOptions { PromptId = "prompt_f3_1" });
            await rt.CancelResponseAsync();
            Check(p1 == "prompt_f3_1" && rt.ActivePromptId == null,
                "F3 OmniRealtimeClient barge-in CancelResponseAsync clears active prompt");

            // Give mock transport a moment to drain stale frames before starting prompt_f3_2.
            await Task.Delay(100);
            string p2 = await rt.CreateResponseAsync(new OmniResponseOptions { PromptId = "prompt_f3_2" });
            Check(p2 == "prompt_f3_2", "F3 OmniRealtimeClient starts fresh replacement response after barge-in");

            await Task.WhenAll(
                Task.WhenAny(sessionEv.Task, Task.Delay(3000)),
                Task.WhenAny(speechStartEv.Task, Task.Delay(3000)),
                Task.WhenAny(speechStopEv.Task, Task.Delay(3000)),
                Task.WhenAny(freshAudioDone.Task, Task.Delay(3000)),
                Task.WhenAny(freshTranscript.Task, Task.Delay(3000)),
                Task.WhenAny(freshText.Task, Task.Delay(3000)),
                Task.WhenAny(doneEv.Task, Task.Delay(3000)),
                Task.WhenAny(serverErrEv.Task, Task.Delay(3000)),
                Task.WhenAny(malformedErrEv.Task, Task.Delay(3000)));

            Check(sessionEv.Task.IsCompleted && sessionEv.Task.Result.ZeroArchive == true &&
                rt.CurrentSession != null && rt.CurrentSession.ZeroArchive == true &&
                speechStartEv.Task.IsCompleted && speechStartEv.Task.Result == 120 &&
                speechStopEv.Task.IsCompleted && speechStopEv.Task.Result == 890,
                "F3 OmniRealtimeClient processes session.created/updated and speech_started/stopped events");
            Check(!staleLeaked && staleSeenCount >= 4 && rt.DroppedStaleEventCount >= 4,
                "F3 OmniRealtimeClient suppresses stale audio/text/transcript/done packets after barge-in response.cancel");
            Check(freshAudioDone.Task.IsCompleted &&
                freshAudioDone.Task.Result.SequenceEqual(new byte[] { 0x01, 0x00, 0x02, 0x00, 0x03, 0x00 }) &&
                freshTranscript.Task.IsCompleted && freshTranscript.Task.Result == "Hello back." &&
                freshText.Task.IsCompleted && freshText.Task.Result == "Fresh omni answer" &&
                doneEv.Task.IsCompleted && doneEv.Task.Result.Item1 == "resp_fresh_2" &&
                doneEv.Task.Result.Item2 == "prompt_f3_2" && doneEv.Task.Result.Item3 == "completed" &&
                rt.LastCompletedPromptId == "prompt_f3_2",
                "F3 OmniRealtimeClient decodes live PCM16 audio delta, transcript, text delta, and response.done");
            Check(serverErrEv.Task.IsCompleted && serverErrEv.Task.Result.Item1 == "rate_limit" &&
                malformedErrEv.Task.IsCompleted && rt.ProtocolErrorCount >= 1,
                "F3 OmniRealtimeClient surfaces both server error events and malformed frames without crashing");

            await rt.CloseAsync();
        }

        // 5. Reconnect with exponential backoff & session.update replay.
        int factoryCount = 0;
        var recordedDelays = new List<TimeSpan>();
        var reconnectedTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        MockRealtimeTransport lastCreated = null;
        var rtOpts = new OmniRealtimeClientOptions {
            AutoReconnect = true,
            MaxReconnectAttempts = 3,
            ReconnectInitialDelay = TimeSpan.FromMilliseconds(50),
            ReconnectMaxDelay = TimeSpan.FromMilliseconds(150),
            ReconnectBackoffFactor = 2.0,
            ReconnectDelayAsync = (d, ct) => {
                lock (recordedDelays) recordedDelays.Add(d);
                return Task.CompletedTask;
            }
        };
        using (var rtRec = new OmniRealtimeClient(() => {
            int n = Interlocked.Increment(ref factoryCount);
            var t = new MockRealtimeTransport();
            lastCreated = t;
            if (n == 2) {
                t.OnConnect = _ => Task.FromException(new IOException("transient failure"));
            }
            return t;
        }, rtOpts)) {
            rtRec.Reconnected += attempt => reconnectedTcs.TrySetResult(attempt);
            await rtRec.ConnectAsync("http://127.0.0.1:8001", "sk-rec", new OmniSessionConfig { Voice = "af_sky", ZeroArchive = true });
            // Drop transport #1 unexpectedly; transport #2 fails to connect; transport #3 succeeds and replays session.update.
            var firstTransport = lastCreated;
            firstTransport.EnqueueError(new IOException("socket dropped"));
            await Task.WhenAny(reconnectedTcs.Task, Task.Delay(3000));
            Check(reconnectedTcs.Task.IsCompleted && rtRec.ReconnectCount == 1 &&
                factoryCount == 3 &&
                recordedDelays.Count == 2 &&
                recordedDelays[0] == TimeSpan.FromMilliseconds(50) &&
                recordedDelays[1] == TimeSpan.FromMilliseconds(100) &&
                lastCreated.SentPayloads.Any(p => p.Contains("session.update") && p.Contains("af_sky")),
                "F3 OmniRealtimeClient reconnects with exponential backoff and replays session.update");
            await rtRec.CloseAsync();
        }

        // 6. Oversized frame rejection surfaces frame_too_large error and disconnects cleanly.
        var bigTransport = new MockRealtimeTransport();
        var bigErrTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discTcs = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var rtBig = new OmniRealtimeClient(() => bigTransport)) {
            rtBig.ErrorReceived += (code, msg) => { if (code == "frame_too_large") bigErrTcs.TrySetResult(msg); };
            rtBig.Disconnected += ex => discTcs.TrySetResult(ex);
            await rtBig.ConnectAsync("http://127.0.0.1:8001");
            bigTransport.EnqueueError(new InvalidDataException("Inbound realtime Text frame exceeded 8388608 byte limit."));
            await Task.WhenAll(
                Task.WhenAny(bigErrTcs.Task, Task.Delay(3000)),
                Task.WhenAny(discTcs.Task, Task.Delay(3000)));
            Check(bigErrTcs.Task.IsCompleted && discTcs.Task.IsCompleted && discTcs.Task.Result is InvalidDataException,
                "F3 OmniRealtimeClient reports oversized inbound frames via frame_too_large and disconnects");
        }
    }

    static async Task CheckTrackF3P2PBridgeClient()
    {
        // 1. arcane-cap-v1 advertisement builder, JSON roundtrip, and strict validation.
        var ad = ArcaneCapabilityAdvertisement.Build(
            peerId: "prov-b70-alpha",
            runtime: "arcane-v2.13",
            provider: "b70-local",
            gpus: new[] { "Intel Arc Pro B70 32GB" },
            models: new[] { "qwen4-35b-a3b", "minicpm-o-5.5" },
            features: new[] { "omni", "realtime", "zero_archive" },
            zeroArchive: true,
            maxCtx: 131072,
            endpoints: new[] { "/v1/chat/completions", "/v1/realtime" });
        string adJson = ad.ToJson();
        Check(ArcaneCapabilityProtocol.TryParse(adJson, out var parsedAd, out string adErr) &&
            adErr == null &&
            parsedAd.Protocol == "arcane-cap-v1" &&
            parsedAd.PeerId == "prov-b70-alpha" &&
            parsedAd.Runtime == "arcane-v2.13" &&
            parsedAd.Provider == "b70-local" &&
            parsedAd.ZeroArchive &&
            parsedAd.MaxCtx == 131072 &&
            parsedAd.HasFeature("realtime") &&
            parsedAd.MatchesGpuClass("b70") &&
            parsedAd.SupportsModel("minicpm-o-5.5") &&
            parsedAd.Endpoints.SequenceEqual(new[] { "/v1/chat/completions", "/v1/realtime" }),
            "F3 arcane-cap-v1 advertisement roundtrips cleanly through JSON serialization and strict validation");

        string oversizedCap = "{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"p1\",\"runtime\":\"" +
            new string('a', ArcaneCapabilityProtocol.MaxPayloadBytes + 16) + "\"}";
        Check(!ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v2\",\"peer_id\":\"p1\"}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"../escape\"}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"bad\\nid\"}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"a/b\"}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"p1\",\"zero_archive\":\"yes\"}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"p1\",\"max_ctx\":-1}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse("{\"protocol\":\"arcane-cap-v1\",\"peer_id\":\"p1\",\"max_ctx\":NaN}", out _, out _) &&
            !ArcaneCapabilityProtocol.TryParse(oversizedCap, out _, out _),
            "F3 arcane-cap-v1 validator rejects bad versions, traversal/control peer IDs, wrong types, NaN, and oversized payloads");

        // 2. Peer capability matching & zero_archive policy enforcement.
        string peersWithCapsJson = Json.Write(new {
            @object = "list",
            mode = "auto",
            peer_count = 4,
            data = new object[] {
                new {
                    id = "peer-no-za",
                    online = true, status = "idle", lane = "idle", allowlisted = true, ewma_rtt_ms = 5.0,
                    models = new[] { "minicpm-o-5.5" }, gpu = "B70",
                    capabilities = new {
                        protocol = "arcane-cap-v1", peer_id = "peer-no-za",
                        gpus = new[] { "B70" }, models = new[] { "minicpm-o-5.5" },
                        features = new[] { "realtime", "omni" }, zero_archive = false, max_ctx = 65536
                    }
                },
                new {
                    id = "peer-za-slow",
                    online = true, status = "idle", lane = "idle", allowlisted = true, ewma_rtt_ms = 28.0,
                    models = new[] { "minicpm-o-5.5" }, gpu = "B70",
                    capabilities = new {
                        protocol = "arcane-cap-v1", peer_id = "peer-za-slow",
                        gpus = new[] { "B70" }, models = new[] { "minicpm-o-5.5" },
                        features = new[] { "realtime", "omni" }, zero_archive = true, max_ctx = 131072
                    }
                },
                new {
                    id = "peer-za-fast",
                    online = true, status = "idle", lane = "idle", allowlisted = true, ewma_rtt_ms = 11.0,
                    models = new[] { "minicpm-o-5.5" }, gpu = "B70",
                    capabilities = new {
                        protocol = "arcane-cap-v1", peer_id = "peer-za-fast",
                        gpus = new[] { "B70" }, models = new[] { "minicpm-o-5.5" },
                        features = new[] { "realtime", "omni" }, zero_archive = true, max_ctx = 131072
                    }
                },
                new {
                    id = "peer-legacy",
                    online = true, status = "idle", lane = "idle", allowlisted = true, ewma_rtt_ms = 2.0,
                    models = new[] { "minicpm-o-5.5" }, gpu = "Xe-LPG"
                }
            }
        });
        Check(ArcaneP2PBridgeClient.TryParsePeersJson(peersWithCapsJson, out var capSnap, out string snapErr) &&
            snapErr == null && capSnap.Data.Length == 4,
            "F3 ArcaneP2PBridgeClient parses /v1/p2p/peers entries carrying embedded arcane-cap-v1 capabilities");

        var query = new ArcaneCapabilityQuery {
            RequiredModel = "minicpm-o-5.5",
            RequiredFeatures = new[] { "realtime", "omni" },
            RequiredGpuClass = "b70",
            MinContext = 65536,
            RequireZeroArchive = true
        };
        var matched = ArcaneP2PBridgeClient.FilterPeersByCapabilities(capSnap, query);
        Check(matched.Select(p => p.Id).SequenceEqual(new[] { "peer-za-fast", "peer-za-slow" }),
            "F3 capability matcher filters by arcane-cap-v1, model, features, GPU class, ctx, and excludes zero_archive=false peers");

        // 3. --zero-archive CLI arg builder, no NINJA_PASSWORD leak, archive-dir rejection, and safe quoting.
        var zaOpts = new ArcaneP2PBridgeOptions {
            BridgeScriptPath = @"C:\Program Files\Arcane Desktop\tools\arcane_p2p_bridge.py",
            BindHost = "127.0.0.1",
            Port = 8081,
            Mode = "p2p",
            Room = "team-room-1",
            NinjaPassword = "CANARY_SUPER_SECRET_PASSWORD_99",
            ZeroArchive = true,
            AllowlistedPeers = new[] { "peer-za-fast" },
            LocalCapabilities = ad
        };
        string cliArgs = ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(zaOpts);
        var env = ArcaneP2PBridgeClient.BuildBridgeEnvironment(zaOpts);
        Check(cliArgs.Contains("--zero-archive") &&
            cliArgs.Contains("\"C:\\Program Files\\Arcane Desktop\\tools\\arcane_p2p_bridge.py\"") &&
            cliArgs.Contains("--allow-peer \"peer-za-fast\"") &&
            !cliArgs.Contains("CANARY_SUPER_SECRET_PASSWORD_99") &&
            !cliArgs.Contains("NINJA_PASSWORD") &&
            !cliArgs.Contains("--password") &&
            env["NINJA_ROOM"] == "team-room-1" &&
            env["NINJA_PASSWORD"] == "CANARY_SUPER_SECRET_PASSWORD_99" &&
            env["ARCANE_ZERO_ARCHIVE"] == "1",
            "F3 BuildBridgeLaunchArguments emits --zero-archive with safe quoting and keeps NINJA_PASSWORD strictly in env");

        foreach (Action badConfig in new Action[] {
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions { ZeroArchive = true, ArchiveDirectory = @"C:\tmp\arch" }),
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions { ZeroArchive = true, LogDirectory = @"C:\tmp\logs" }),
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions { ZeroArchive = true, TranscriptDirectory = @"C:\tmp\tx" }),
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions { ZeroArchive = true, CacheDirectory = @"C:\tmp\cache" }),
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions { ZeroArchive = true, InboxDirectory = @"C:\tmp\inbox" }),
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions { BindHost = "0.0.0.0" }),
            () => ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(new ArcaneP2PBridgeOptions {
                ZeroArchive = true,
                LocalCapabilities = ArcaneCapabilityAdvertisement.Build("p1", zeroArchive: false)
            })
        }) {
            bool threw = false;
            try { badConfig(); } catch (ArgumentException) { threw = true; }
            Check(threw, "F3 zero-archive / loopback guard rejects unsafe bridge option configuration");
        }

        // 4. Loopback mock HTTP server verifying X-Arcane-Zero-Archive: 1 header, GET /v1/p2p/peers,
        //    GET /v1/p2p/capabilities, zero-archive routing enforcement, and in-memory session clear on Dispose().
        string baseUrl = "http://127.0.0.1:" + FreePort();
        var seenHeaders = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        using (var listener = new HttpListener()) {
            listener.Prefixes.Add(baseUrl + "/");
            listener.Start();
            var serverTask = Task.Run(async () => {
                for (int i = 0; i < 3; i++) {
                    var ctx = await listener.GetContextAsync().ConfigureAwait(false);
                    seenHeaders[ctx.Request.RawUrl] = ctx.Request.Headers[ArcaneP2PBridgeClient.ZeroArchiveHeaderName];
                    byte[] body;
                    if (ctx.Request.RawUrl.StartsWith("/v1/p2p/peers", StringComparison.Ordinal)) {
                        body = Encoding.UTF8.GetBytes(peersWithCapsJson);
                    } else if (ctx.Request.RawUrl.StartsWith("/v1/p2p/capabilities", StringComparison.Ordinal)) {
                        body = Encoding.UTF8.GetBytes(adJson);
                    } else {
                        ctx.Response.StatusCode = 404;
                        body = Encoding.UTF8.GetBytes("{}");
                    }
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.Close(body, false);
                }
            });

            IArcaneP2PBridgeClient zaClient = new ArcaneP2PBridgeClient(new ArcaneP2PBridgeOptions {
                BaseAddress = baseUrl,
                ZeroArchive = true,
                LocalCapabilities = ad
            });
            var peersRes = await zaClient.GetPeersAsync();
            var capsRes = await zaClient.GetPeerCapabilitiesAsync("prov-b70-alpha");
            var badPeerRes = await zaClient.GetPeerCapabilitiesAsync("../escape");

            // Non-zero-archive query is automatically escalated to RequireZeroArchive=true by a ZeroArchive client!
            var relaxedQuery = new ArcaneCapabilityQuery { RequiredModel = "minicpm-o-5.5", RequireZeroArchive = false };
            var chosen = zaClient.SelectBestMatchingPeer(peersRes.Snapshot, relaxedQuery);

            zaClient.RecordSessionEntry("last_peer", chosen?.Id ?? "");
            Check(zaClient.GetSessionStateSnapshot()["last_peer"] == "peer-za-fast" &&
                peersRes.Success && peersRes.Snapshot.PeerCount == 4 &&
                capsRes.Success && capsRes.Capabilities.Length == 1 && capsRes.Capabilities[0].PeerId == "prov-b70-alpha" &&
                !badPeerRes.Success && badPeerRes.Error.Contains("Invalid peer_id") &&
                seenHeaders["/v1/p2p/peers"] == "1" &&
                seenHeaders["/v1/p2p/capabilities?peer_id=prov-b70-alpha"] == "1" &&
                chosen != null && chosen.Id == "peer-za-fast" && !relaxedQuery.RequireZeroArchive,
                "F3 ZeroArchive IArcaneP2PBridgeClient sends X-Arcane-Zero-Archive: 1, fetches arcane-cap-v1, and enforces zero-archive routing");

            // Backwards-compatible constructor omits X-Arcane-Zero-Archive header.
            using (var legacyClient = new ArcaneP2PBridgeClient(baseUrl)) {
                var legacyPeers = await legacyClient.GetPeersAsync();
                Check(legacyPeers.Success && !legacyClient.ZeroArchive && seenHeaders["/v1/p2p/peers"] == null,
                    "F3 legacy ArcaneP2PBridgeClient constructor preserves backwards compatibility without X-Arcane-Zero-Archive header");
            }

            await serverTask;
            zaClient.Dispose();
            Check(zaClient.GetSessionStateSnapshot().Count == 0,
                "F3 ArcaneP2PBridgeClient.Dispose clears in-memory session state");
        }
    }
}
