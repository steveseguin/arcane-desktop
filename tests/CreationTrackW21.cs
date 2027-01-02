using ArcaneDesktop;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static async Task CheckTrackW21Backend()
    {
        CheckW21DuplexAndSpeaker();
        await CheckW21LiveVoiceAndSpeech();
        CheckW21MicrophoneAndSpeakerCheck();
        await CheckW21ReplyPlaybackAndVoiceInput();
        CheckW21FleetConfigAndRouter();
        await CheckW21FleetBridgeAndWatcher();
        await CheckW21P2PBridgeClient();
        await CheckW21TurnCoordinator();
    }

    static bool W21Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static async Task<bool> W21ThrowsAsync<TEx>(Func<Task> action) where TEx : Exception
    {
        try {
            await action().ConfigureAwait(false);
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static byte[] W21Pcm(int samples, short value)
    {
        var bytes = new byte[samples * 2];
        for (int i = 0; i < samples; i++) {
            bytes[2 * i] = (byte)value;
            bytes[2 * i + 1] = (byte)(value >> 8);
        }
        return bytes;
    }

    static void CheckW21DuplexAndSpeaker()
    {
        if (DuplexAudio.Available) {
            using (var audio = new DuplexAudio()) {
                Check(W21Throws<ArgumentNullException>(() => audio.Filter(null)),
                    "W21 DuplexAudio.Filter rejects null buffer cleanly");

                // Safe no-ops for null pointer, non-positive sample rate, and < 2 bytes.
                audio.Append(audio, IntPtr.Zero, 320, 16000, 0);
                var small = new short[160];
                var pinSmall = GCHandle.Alloc(small, GCHandleType.Pinned);
                try {
                    audio.Append(audio, pinSmall.AddrOfPinnedObject(), 320, 0, 0);
                    audio.Append(audio, pinSmall.AddrOfPinnedObject(), 320, -16000, 0);
                    audio.Append(audio, pinSmall.AddrOfPinnedObject(), 1, 16000, 0);
                } finally {
                    pinSmall.Free();
                }

                // High rate + large buffer would overflow 32-bit (samples * Rate) and (i * hz).
                var large = new short[140000];
                var pinLarge = GCHandle.Alloc(large, GCHandleType.Pinned);
                try {
                    audio.Append(audio, pinLarge.AddrOfPinnedObject(), large.Length * 2, 48000, 0);
                } finally {
                    pinLarge.Free();
                }
                audio.BeginCapture();
                Check(!audio.RecentPlayback && audio.RecoverOnset() == null,
                    "W21 DuplexAudio.BeginCapture clears RecentPlayback and Append avoids 32-bit overflow");
            }

            // Dispose race: RecoverOnset after Dispose must return null instead of crashing.
            var disposedAudio = new DuplexAudio();
            disposedAudio.Dispose();
            disposedAudio.Dispose();
            Check(disposedAudio.RecoverOnset() == null && W21Throws<ObjectDisposedException>(() => disposedAudio.Filter(new byte[1280])),
                "W21 DuplexAudio.Dispose is idempotent and RecoverOnset returns null after Dispose");
        }

        // Speaker null guard and idempotent Dispose (no native output device required).
        var speaker = new Speaker(CancellationToken.None);
        Check(W21Throws<ArgumentNullException>(() => speaker.Write(16000, null)),
            "W21 Speaker.Write rejects null PCM buffer");
        speaker.Dispose();
        speaker.Dispose();
        Check(W21Throws<ObjectDisposedException>(() => speaker.Write(16000, new byte[64])),
            "W21 Speaker.Dispose is idempotent and Write rejects disposed speaker");

        // SpeechPack missing resource throws FileNotFoundException instead of NullReferenceException.
        Check(W21Throws<FileNotFoundException>(() => SpeechPack.Resource("w21-missing-resource.bin")),
            "W21 SpeechPack.Resource fails with FileNotFoundException for missing resource");

        // PeerMedia.PeerPhoto rejects null safely without division by zero.
        Check(W21Throws<IOException>(() => ChatWindow.PeerPhoto(null)),
            "W21 PeerMedia.PeerPhoto rejects null BitmapSource cleanly");
    }

    static async Task CheckW21LiveVoiceAndSpeech()
    {
        // Non-streaming LiveTranscript.Push throws InvalidOperationException rather than NRE.
        var nonStreaming = new LiveTranscript(_ => "", _ => { }, CancellationToken.None);
        Check(W21Throws<InvalidOperationException>(() => nonStreaming.Push(new byte[1280], true)),
            "W21 LiveTranscript.Push rejects non-streaming recognizer cleanly");

        // AmbiguousPause skips empty/1-byte frames without DivideByZeroException.
        Check(!LiveTranscript.AmbiguousPause("pause", new List<byte[]> { null, new byte[0], new byte[1] }),
            "W21 LiveTranscript.AmbiguousPause ignores null/empty/1-byte frames");

        // LiveTranscript.Start tolerates null decoder output without crashing.
        var nullDecode = new LiveTranscript(_ => null, _ => { }, CancellationToken.None);
        nullDecode.Start(new byte[44], 1);
        string finished = await nullDecode.Finish(new byte[44]);
        Check(finished == null || finished.Length == 0,
            "W21 LiveTranscript.Start tolerates null decoder return value");

        // Streaming LiveTranscript.Push rejects null PCM buffer.
        using (var dummyPack = new SpeechPack("xasr")) {
            var streaming = new LiveTranscript(dummyPack, _ => { }, CancellationToken.None);
            Check(W21Throws<ArgumentNullException>(() => streaming.Push(null, true)),
                "W21 LiveTranscript.Push rejects null PCM buffer");

            // Capture exception must not be masked by streaming reader failure.
            string capturedMsg = null;
            try {
                await streaming.Listen(() => {
                    throw new IOException("w21-mic-disconnect");
                });
            } catch (IOException ex) {
                capturedMsg = ex.Message;
            }
            Check(capturedMsg == "w21-mic-disconnect",
                "W21 LiveTranscript.Listen preserves capture failure over streaming reader fault");
        }

        // LiveSpeech null guard + surrogate boundary at 8192 + cancel drops stale queued phrases.
        var played = new List<string>();
        var live = new LiveSpeech(p => played.Add(p), () => { }, CancellationToken.None);
        live.Push(null, false);
        live.Push(null, true);
        await live.Complete;
        Check(played.Count == 0, "W21 LiveSpeech.Push ignores null answer");

        var surrogateParts = new List<string>();
        var surrogateSpeech = new LiveSpeech(p => surrogateParts.Add(p), () => { }, CancellationToken.None);
        string withSurrogate = new string('a', 8191) + "\uD83D\uDE00" + " tail";
        surrogateSpeech.Push(withSurrogate, true);
        await surrogateSpeech.Complete;
        Check(surrogateParts.Count == 1 && !char.IsHighSurrogate(surrogateParts[0][surrogateParts[0].Length - 1]),
            "W21 LiveSpeech.Push avoids slicing dangling UTF-16 high surrogate at 8192 cap");

        using (var cts = new CancellationTokenSource()) {
            var gate = new ManualResetEventSlim(false);
            var lateParts = new ConcurrentQueue<string>();
            var cancelSpeech = new LiveSpeech(p => {
                lateParts.Enqueue(p);
                gate.Wait(2000);
            }, () => { }, cts.Token);
            cancelSpeech.Push("First sentence finishes here. ", false);
            cancelSpeech.Push("First sentence finishes here. Second sentence must never play.", false);
            cts.Cancel();
            gate.Set();
            try { await cancelSpeech.Complete; } catch (OperationCanceledException) { }
            Check(lateParts.Count <= 1 && !lateParts.Any(p => p.Contains("Second")),
                "W21 LiveSpeech.Push drops stale queued phrases after cancellation");
        }
    }

    static void CheckW21MicrophoneAndSpeakerCheck()
    {
        var utt = new Microphone.Utterance(streaming: true, dictate: false, cleaned: true) { WaitForInterrupt = true };
        Check(W21Throws<ArgumentNullException>(() => utt.Add(null)),
            "W21 Microphone.Utterance.Add rejects null buffer");
        utt.Add(new byte[0]);
        utt.Add(new byte[1]);
        Check(utt.Level == 0.0,
            "W21 Microphone.Utterance.Add handles 0/1-byte frames without DivideByZeroException");

        // TrimPlayback resets state including strong bit cleanly.
        var uttTrim = new Microphone.Utterance(streaming: true, dictate: false, cleaned: true) { WaitForInterrupt = true };
        uttTrim.Add(W21Pcm(640, 2000), speech: true, clearVoice: true);
        uttTrim.Add(W21Pcm(640, 0), speech: false, clearVoice: false);
        Check(uttTrim.TrimPlayback(true) && uttTrim.LastWord == 0 && uttTrim.QuietMs == 0 && !uttTrim.HasSpeech,
            "W21 Microphone.Utterance.TrimPlayback resets state cleanly on playback completion");

        // Huge leading / negative windowMs / negative trailingMs must clamp safely.
        var uttClamp = new Microphone.Utterance(streaming: true, dictate: false, cleaned: false);
        for (int i = 0; i < 40; i++) uttClamp.Add(W21Pcm(640, 0), speech: false);
        using (var ms = new MemoryStream()) {
            var tiny = W21Pcm(640, 500);
            ms.Write(tiny, 0, tiny.Length);
            byte[] win = uttClamp.RecognitionWindow(ms, -100);
            byte[] wave = uttClamp.RecognitionWave(ms, -500);
            int expectedSilentWav = 44 + 16000 * 2 * 3 / 10;
            Check(win != null && win.Length == expectedSilentWav &&
                  wave != null && wave.Length == expectedSilentWav &&
                  win[0] == 'R' && win[1] == 'I' && win[2] == 'F' && win[3] == 'F',
                "W21 Microphone.Utterance.RecognitionWindow/Wave clamp skip and negative durations without ArgumentOutOfRangeException");
        }

        // SpeakerCheck.Measure null guard and non-finite Describe fail-closed guard.
        var sc = new SpeakerCheck();
        sc.Measure(null, null);
        Check(!SpeakerCheck.Describe(false, false, true, double.NaN, 100, 10).Contains("NaN") &&
              !SpeakerCheck.Describe(false, false, true, 10, double.PositiveInfinity, 10).Contains("Infinity") &&
              !SpeakerCheck.Describe(false, false, true, 10, 100, double.NaN).Contains("NaN"),
            "W21 SpeakerCheck.Describe fails closed on NaN/Infinity without emitting non-finite text");
    }

    static async Task CheckW21ReplyPlaybackAndVoiceInput()
    {
        Check(!await ReplyPlayback.Replace(null, null, CancellationToken.None, null),
            "W21 ReplyPlayback.Replace handles null arguments safely");

        // Stress concurrent Mute() and Finish() to verify zero ObjectDisposedException.
        int raceErrors = 0;
        for (int i = 0; i < 120; i++) {
            var rp = new ReplyPlayback(null, CancellationToken.None, () => { }, (_, __) => { });
            rp.Push("Hello world from W21.");
            var muteTask = Task.Run(() => {
                try { rp.Mute(); }
                catch (Exception) { Interlocked.Increment(ref raceErrors); }
            });
            var finishTask = rp.Finish("Hello world from W21.");
            await Task.WhenAll(muteTask, finishTask);
            rp.Mute();
        }
        Check(raceErrors == 0,
            "W21 ReplyPlayback concurrent Mute/Finish stress produces zero ObjectDisposedException");

        // Stress concurrent VoiceInput.SetMuted/Read to verify zero ObjectDisposedException and clean mute semantics.
        int voiceErrors = 0;
        var vi = new VoiceInput(measure: true);
        using (var session = new CancellationTokenSource()) {
            var reader = Task.Run(async () => {
                int attempts = 0;
                try {
                    return await vi.Read(session.Token, async ct => {
                        attempts++;
                        await Task.Delay(5, ct).ConfigureAwait(false);
                        ct.ThrowIfCancellationRequested();
                        if (attempts < 40) throw new OperationCanceledException(ct);
                        return "ok";
                    });
                } catch (OperationCanceledException) {
                    return "cancelled";
                } catch (Exception) {
                    Interlocked.Increment(ref voiceErrors);
                    return "error";
                }
            });
            for (int i = 0; i < 60; i++) {
                vi.SetMuted(i % 2 == 0);
                Thread.Sleep(1);
            }
            session.Cancel();
            string res = await reader;
            Check(voiceErrors == 0 && (res == "cancelled" || res == "ok"),
                "W21 VoiceInput concurrent SetMuted/Read stress produces zero ObjectDisposedException");
        }

        // Verify Read throws OperationCanceledException carrying session token while muted.
        var mutedVi = new VoiceInput();
        mutedVi.SetMuted(true);
        using (var session = new CancellationTokenSource()) {
            bool enteredListen = false;
            var readTask = mutedVi.Read(session.Token, _ => {
                enteredListen = true;
                return Task.FromResult("should-not-run");
            });
            session.Cancel();
            bool tokenMatched = false;
            try {
                await readTask;
            } catch (OperationCanceledException ex) {
                tokenMatched = ex.CancellationToken == session.Token;
            }
            Check(!enteredListen && tokenMatched,
                "W21 VoiceInput.Read never invokes listen while muted and propagates session token on cancel");
        }
    }

    static void CheckW21FleetConfigAndRouter()
    {
        Check(FleetConfig.Parse(null).Count == 0 && FleetConfig.Parse("").Count == 0,
            "W21 FleetConfig.Parse handles null/empty input cleanly");

        string root = Path.Combine(Path.GetTempPath(), "ArcaneW21Cfg_" + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "fleet.env"),
                "NINJA_ID=w21node\nNINJA_ROOM=room-alpha-9\nNINJA_PASSWORD=super-secret-xyz\n");
            var cfg = FleetConfig.Load(root);
            Check(cfg != null && W21Throws<ArgumentNullException>(() => cfg.Configure(null)),
                "W21 FleetConfig.Configure rejects null ProcessStartInfo");

            var psi = new ProcessStartInfo { FileName = "node", Arguments = null };
            cfg.Configure(psi);
            Check(psi.EnvironmentVariables["NINJA_ROOM"] == "room-alpha-9" &&
                  psi.EnvironmentVariables["NINJA_PASSWORD"] == "super-secret-xyz",
                "W21 FleetConfig.Configure handles null Arguments and sets env vars");

            psi.Arguments = "--password super-secret-xyz";
            string exMsg = null;
            try { cfg.Configure(psi); }
            catch (InvalidOperationException ex) { exMsg = ex.Message; }
            Check(exMsg != null && !exMsg.Contains("super-secret-xyz"),
                "W21 FleetConfig.Configure blocks CLI secret leak without echoing secret value");
        } finally {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        Check(FleetBridge.NormalizePath(null) == "",
            "W21 FleetBridge.NormalizePath handles null cleanly");
        var badConflicts = FleetBridge.FindConflicts(new FleetPeer[] {
            null,
            new FleetPeer { Id = "p1", Online = true, Work = new FleetWork { Owns = null, Dirty = new string[] { null, "src/a.cs" } } },
            new FleetPeer { Id = "p2", Online = true, Work = new FleetWork { Owns = new[] { "src/a.cs" }, Dirty = null } }
        });
        Check(badConflicts.Length == 1 && badConflicts[0].Kind == "owns_dirty_overlap",
            "W21 FleetBridge.FindConflicts tolerates null peers and null path entries");

        var dummyBridge = new FleetBridge(Path.Combine(Path.GetTempPath(), "ArcaneW21Missing_" + Guid.NewGuid().ToString("N")));
        Check(!dummyBridge.Consume(null) && !dummyBridge.Consume(new FleetMessage()),
            "W21 FleetBridge.Consume rejects null/empty message safely");

        Check(FleetRouter.Handle("who is online", null) == null &&
              FleetRouter.Dispatch(new FleetIntent { Action = FleetAction.Dm, PeerId = "x", Text = "hi" }, null).Action == FleetAction.Clarify,
            "W21 FleetRouter.Handle/Dispatch tolerate null FleetBridge");

        var partialRoster = new FleetRoster {
            State = "live",
            Connected = true,
            Peers = null,
            Conflicts = null,
            Self = new FleetPeer { Id = "self", Name = "Self", Self = true, Work = new FleetWork { Owns = null } }
        };
        Check(FleetRouter.Route("who is online", partialRoster).Action == FleetAction.Status &&
              FleetRouter.Route("any conflicts", partialRoster).Action == FleetAction.Conflicts &&
              FleetRouter.Route("tell everyone hi", partialRoster).Action == FleetAction.Clarify,
            "W21 FleetRouter.Route tolerates null Peers/Conflicts/Owns on partial roster");

        Check(FleetRouter.Clean("hello world", 0) == "" && FleetRouter.Clean("hello world", -5) == "",
            "W21 FleetRouter.Clean handles non-positive limit without ArgumentOutOfRangeException");
    }

    static async Task CheckW21FleetBridgeAndWatcher()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ArcaneW21Watch_" + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(Path.Combine(folder, "inbox"));
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(folder, "session.json"), Json.Write(new {
                room = "r", streamId = "w21", name = "W21", role = "agent", stateDir = folder,
                pid = Process.GetCurrentProcess().Id, connected = true, updatedAt = now
            }));

            var got = new BlockingCollection<string>();
            int throwOnce = 1;
            using (var bridge = new FleetBridge(folder))
            using (bridge.StartWatching(msg => {
                if (Interlocked.Exchange(ref throwOnce, 0) == 1)
                    throw new InvalidOperationException("simulated callback fault");
                got.Add(msg.Text);
            }, null, initialBackoffMs: 25, maxBackoffMs: int.MaxValue, livePollMs: 40)) {
                void DropMail(string id, string text) {
                    long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    string path = Path.Combine(folder, "inbox", ts + "_" + id + ".json");
                    File.WriteAllText(path, Json.Write(new {
                        envelope = new {
                            v = 1, id = id, type = "chat",
                            from = new { streamId = "peer1", role = "agent", name = "Peer One", instanceId = "i1" },
                            ts = ts, payload = new { text = text }
                        }
                    }));
                }

                DropMail("m1", "first-throws");
                await Task.Delay(120);
                DropMail("m2", "second-survives");
                Check(got.TryTake(out string received, 3000) && received == "second-survives",
                    "W21 FleetBridge.Watcher survives throwing callback and large maxBackoffMs without wedging signals");
            }
        } finally {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    sealed class StallingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { Thread.Sleep(5000); return 0; }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<int>();
            cancellationToken.Register(() => tcs.TrySetException(new ObjectDisposedException("StallingStream")));
            return tcs.Task;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class W21MockHandler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn;
        internal bool Disposed;
        internal W21MockHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) { this.fn = fn; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            fn(request, cancellationToken);
        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    static async Task CheckW21P2PBridgeClient()
    {
        // Reject negative ewma_rtt_ms during JSON parsing.
        string negJson = "{\"object\":\"list\",\"mode\":\"auto\",\"peer_count\":1,\"data\":[" +
            "{\"id\":\"p1\",\"online\":true,\"allowlisted\":true,\"lane\":\"idle\",\"ewma_rtt_ms\":-1.5}]}";
        Check(!ArcaneP2PBridgeClient.TryParsePeersJson(negJson, out _, out _),
            "W21 ArcaneP2PBridgeClient rejects negative ewma_rtt_ms");

        // In-memory NaN / Infinity / negative RTTs must sort behind finite non-negative peers.
        var snap = new P2PPeersSnapshot {
            Data = new[] {
                new P2PBridgePeer { Id = "a-nan", Online = true, Allowlisted = true, Lane = "idle", EwmaRttMs = double.NaN },
                new P2PBridgePeer { Id = "b-neg-inf", Online = true, Allowlisted = true, Lane = "idle", EwmaRttMs = double.NegativeInfinity },
                new P2PBridgePeer { Id = "c-neg", Online = true, Allowlisted = true, Lane = "idle", EwmaRttMs = -5.0 },
                new P2PBridgePeer { Id = "d-good", Online = true, Allowlisted = true, Lane = "idle", EwmaRttMs = 12.0 }
            }
        };
        Check(ArcaneP2PBridgeClient.SelectBestPeer(snap)?.Id == "d-good",
            "W21 ArcaneP2PBridgeClient.SelectBestPeer ranks finite non-negative RTT ahead of NaN/Inf/negative");

        // Secrets stay in environment variables, never in CLI arguments.
        var opts = new ArcaneP2PBridgeOptions {
            BaseAddress = "http://127.0.0.1:8081",
            Room = "secret-room-w21",
            NinjaPassword = "secret-pass-w21",
            ZeroArchive = true
        };
        string cli = ArcaneP2PBridgeClient.BuildBridgeLaunchArguments(opts);
        var env = ArcaneP2PBridgeClient.BuildBridgeEnvironment(opts);
        Check(!cli.Contains("secret-room-w21") && !cli.Contains("secret-pass-w21") &&
              env["NINJA_ROOM"] == "secret-room-w21" && env["NINJA_PASSWORD"] == "secret-pass-w21",
            "W21 ArcaneP2PBridgeClient keeps NINJA_ROOM and NINJA_PASSWORD off CLI arguments");

        // Timeout during body stream disposal returns clean timeout error (not ObjectDisposedException).
        using (var stallHandler = new W21MockHandler((_, __) => {
            var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StreamContent(new StallingStream())
            };
            return Task.FromResult(resp);
        }))
        using (var client = new ArcaneP2PBridgeClient("http://127.0.0.1:8081", stallHandler, TimeSpan.FromMilliseconds(60))) {
            var res = await client.GetPeersAsync(CancellationToken.None);
            Check(!res.Success && res.Error != null && res.Error.IndexOf("Timed out", StringComparison.OrdinalIgnoreCase) >= 0,
                "W21 ArcaneP2PBridgeClient reports clean timeout when body stream is disposed on timeout");
        }

        // RecordSessionEntry after Dispose throws ObjectDisposedException.
        using (var noopHandler = new W21MockHandler((_, __) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)))) {
            var client = new ArcaneP2PBridgeClient("http://127.0.0.1:8081", noopHandler);
            client.RecordSessionEntry("k", "v");
            client.Dispose();
            Check(W21Throws<ObjectDisposedException>(() => client.RecordSessionEntry("k2", "v2")),
                "W21 ArcaneP2PBridgeClient.RecordSessionEntry throws ObjectDisposedException after Dispose");
        }
    }

    static async Task CheckW21TurnCoordinator()
    {
        string ws = Path.Combine(Path.GetTempPath(), "ArcaneW21Ws_" + Guid.NewGuid().ToString("N"));
        string home = Path.Combine(Path.GetTempPath(), "ArcaneW21Home_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ws);
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(ws, "notes.txt"), "hello w21", new UTF8Encoding(false));
        try {
            int requests = 0;
            var shared = new W21MockHandler((req, _) => {
                Interlocked.Increment(ref requests);
                string path = req.RequestUri.AbsolutePath;
                if (path == "/health") {
                    string health = Json.Write(new {
                        status = "ready",
                        model = "w21-model",
                        arch = "qwen35moe",
                        slots = 1,
                        max_context = 32768,
                        tool_dialect = "hermes",
                        capabilities = new { sampling = true, json_schema = true },
                        client_capabilities = new { chat = true, thinking_control = true }
                    });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new StringContent(health, Encoding.UTF8, "application/json")
                    });
                }
                if (path == "/v1/models") {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new StringContent("{\"data\":[{\"id\":\"w21-model\"}]}", Encoding.UTF8, "application/json")
                    });
                }
                if (path == "/v1/chat/completions") {
                    string body = "{\"id\":\"c1\",\"model\":\"w21-model\",\"choices\":[{\"index\":0,\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"hello\"}}]}";
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new StringContent(body, Encoding.UTF8, "application/json")
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            using (var wb = ArcaneWorkbenchServices.CreateDefault(ws, null, home)) {
                try {
                    var coord = new WorkbenchAgentTurnCoordinator(wb, () => shared);
                    var receipt = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                        EndpointUrl = "http://127.0.0.1:8001",
                        Stream = false,
                        Messages = new List<Turn> { new Turn("user", "hi") }
                    });
                    Check(receipt.Succeeded && !shared.Disposed && requests >= 2 && receipt.AssistantText == "hello",
                        "W21 WorkbenchAgentTurnCoordinator does not dispose shared handlerFactory handler during non-stream probe" +
                        (receipt.Succeeded ? "" : " (" + receipt.ErrorCode + ": " + receipt.ErrorMessage + ")"));
                } finally {
                    shared.Dispose();
                }
            }

            // Non-stream response with valid tool_calls[0] + malformed tool_calls[1] must abort staged SWAN draft.
            var badToolHandler = new W21MockHandler((req, _) => {
                string body = "{\"id\":\"c2\",\"model\":\"w21-model\",\"choices\":[{\"index\":0,\"finish_reason\":\"tool_calls\",\"message\":{\"role\":\"assistant\",\"content\":\"\",\"tool_calls\":[" +
                    "{\"id\":\"call_0\",\"type\":\"function\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\"notes.txt\\\"}\"}}," +
                    "\"malformed-entry\"" +
                    "]}}]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
            });
            using (var wb2 = ArcaneWorkbenchServices.CreateDefault(ws, null, home)) {
                try {
                    var coord2 = new WorkbenchAgentTurnCoordinator(wb2, () => badToolHandler);
                    string draftId = "w21-draft-leak-check";
                    var receipt2 = await coord2.ExecuteTurnAsync(new AgentTurnRequest {
                        EndpointUrl = "http://127.0.0.1:8001",
                        Model = "w21-model",
                        Stream = false,
                        DraftId = draftId,
                        ToolsJson = "[{\"type\":\"function\",\"function\":{\"name\":\"read_file\",\"parameters\":{\"type\":\"object\"}}}]",
                        DraftToolName = "read_file",
                        DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                        Messages = new List<Turn> { new Turn("user", "read notes") }
                    });
                    var fin = wb2.SpeculativeSession.Finalize(draftId, "read_file",
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" });
                    Check(!receipt2.Succeeded && !fin.Committed,
                        "W21 WorkbenchAgentTurnCoordinator aborts staged SWAN draft when non-stream tool_calls fails mid-parse");
                } finally {
                    badToolHandler.Dispose();
                }
            }
        } finally {
            if (Directory.Exists(ws)) Directory.Delete(ws, true);
            if (Directory.Exists(home)) Directory.Delete(home, true);
        }
    }
}
