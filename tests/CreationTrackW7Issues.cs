using ArcaneDesktop;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class W7MockHttpHandler : HttpMessageHandler
    {
        internal object HealthBody;
        internal Dictionary<string, string> HealthHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal int PostCount;
        internal Func<HttpRequestMessage, int, HttpResponseMessage> PostHandler;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath == "/health") {
                var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(Json.Write(HealthBody), Encoding.UTF8, "application/json")
                };
                foreach (var kv in HealthHeaders)
                    resp.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                return Task.FromResult(resp);
            }
            if (request.Method == HttpMethod.Post) {
                int call = Interlocked.Increment(ref PostCount);
                if (PostHandler != null) return Task.FromResult(PostHandler(request, call));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    sealed class W7ChunkedAsyncSseStream : Stream
    {
        readonly byte[][] chunks;
        readonly bool stallAtEnd;
        readonly TaskCompletionSource<bool> releaseStall = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<bool> stalledAtEndTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int chunkIndex;
        int chunkOffset;
        int asyncReads;
        internal int AsyncReads => Volatile.Read(ref asyncReads);
        internal int LateReadsAfterCancel;
        internal bool CancelObserved;
        internal Task StalledAtEnd => stalledAtEndTcs.Task;

        internal W7ChunkedAsyncSseStream(string[] lines, bool stallAtEnd = false)
        {
            chunks = lines.Select(l => Encoding.UTF8.GetBytes(l)).ToArray();
            this.stallAtEnd = stallAtEnd;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int off, int count) => ReadAsync(buffer, off, count, CancellationToken.None).GetAwaiter().GetResult();

        public override async Task<int> ReadAsync(byte[] buffer, int off, int count, CancellationToken ct)
        {
            if (CancelObserved) Interlocked.Increment(ref LateReadsAfterCancel);
            // Force genuinely asynchronous completion on every single chunk (unlike StringContent/MemoryStream).
            await Task.Delay(0, CancellationToken.None).ConfigureAwait(false);
            await Task.Yield();
            Interlocked.Increment(ref asyncReads);

            while (chunkIndex < chunks.Length) {
                var cur = chunks[chunkIndex];
                int avail = cur.Length - chunkOffset;
                if (avail > 0) {
                    int take = Math.Min(count, avail);
                    Buffer.BlockCopy(cur, chunkOffset, buffer, off, take);
                    chunkOffset += take;
                    if (chunkOffset >= cur.Length) {
                        chunkIndex++;
                        chunkOffset = 0;
                    }
                    return take;
                }
                chunkIndex++;
                chunkOffset = 0;
            }
            if (stallAtEnd) {
                stalledAtEndTcs.TrySetResult(true);
                // Deliberately ignore ct and Dispose to verify StreamLineCancelWaiter unwinds promptly.
                await releaseStall.Task.ConfigureAwait(false);
            }
            return 0;
        }

        internal void ReleaseStall() => releaseStall.TrySetResult(true);
        public override long Seek(long o, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int off, int count) => throw new NotSupportedException();
    }

    sealed class W7FaultAfterCancelStream : Stream
    {
        readonly TaskCompletionSource<bool> entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<bool> faultNow = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Entered => entered.Task;
        internal void TriggerFault() => faultNow.TrySetResult(true);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int off, int count) => ReadAsync(buffer, off, count, CancellationToken.None).GetAwaiter().GetResult();
        public override async Task<int> ReadAsync(byte[] buffer, int off, int count, CancellationToken ct)
        {
            entered.TrySetResult(true);
            await faultNow.Task.ConfigureAwait(false);
            throw new IOException("late underlying read fault");
        }
        public override long Seek(long o, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int off, int count) => throw new NotSupportedException();
    }

    static async Task CheckTrackW7Issues()
    {
        CheckW7Issue3WrappedMarkdown();
        CheckW7Issue4SplitLineOrder();
        await CheckW7Issue8ReasoningEffortPreservation();
        await CheckW7Issue9BoundedSseCancelWaiter();
        await CheckW7Issue10ApiVsReleaseVersion();
        await CheckW7Issue11RealtimeNativeResponseIds();
        await CheckW7Issue13RealtimeVideoPolicyRace();
    }

    static void CheckW7Issue3WrappedMarkdown()
    {
        var file = new NamedProject.Source { Selected = true };
        var sources = new[] { file };
        string Match() => ProjectExcerpts.Focus(sources, "What is Avery Quinn's locker number?", 2000, out _, out _);

        foreach (var ext in new[] { "md", "markdown", "MARKDOWN" }) {
            file.Name = "notes." + ext;
            file.Text = "Page 1\r\nAvery \r\n Quinn\r\nLocker 52";
            string wrapped = Match();
            Check(wrapped != null && wrapped.Contains("2  Avery") && wrapped.Contains("3   Quinn") && wrapped.Contains("4  Locker 52"),
                "W7 #3: ." + ext + " wrapped-phrase lookup matches adjacent-line Avery Quinn");

            file.Text = "Avery Quinn, locker 52";
            Check(Match()?.Contains("Avery Quinn, locker 52") == true,
                "W7 #3: ." + ext + " same-line control matches");

            file.Text = "Avery\n\nQuinn";
            Check(Match() == null,
                "W7 #3: ." + ext + " does not match across blank line");
        }
        foreach (var ext in new[] { "csv", "tsv" }) {
            file.Name = "table." + ext;
            file.Text = "Name\tLocker\nAvery\t  Quinn\t52";
            Check(Match()?.Contains("Quinn\t52") == true,
                "W7 #3: ." + ext + " same-row whitespace match works");
            file.Text = "Name\tLocker\nAvery\nQuinn";
            Check(Match() == null,
                "W7 #3: ." + ext + " does not match across table rows");
        }
    }

    static void CheckW7Issue4SplitLineOrder()
    {
        string prefix = new string('A', 1400);
        string suffix = "marker123 " + new string('B', 600);
        var file = new NamedProject.Source { Name = "test.json", Selected = true, Text = prefix + suffix };
        string full = ProjectExcerpts.Select(new[] { file }, "find marker123", 5000, out string summary);
        Check(full.Length <= 5000 && summary.Contains("full text") &&
            full.IndexOf(prefix, StringComparison.Ordinal) >= 0 &&
            full.IndexOf(prefix, StringComparison.Ordinal) < full.IndexOf(suffix, StringComparison.Ordinal),
            "W7 #4: full coverage places lower-scoring prefix before higher-scoring suffix on same split line");

        string tight = ProjectExcerpts.Select(new[] { file }, "find marker123", 1700, out string tightSummary);
        Check(tight.Length <= 1700 && tightSummary.Contains("excerpts only") &&
            tight.Contains(suffix) && !tight.Contains(prefix),
            "W7 #4: partial budget still prioritizes query-relevant suffix over earlier low-score chunk");

        file.Text = new string('A', 1399) + "\U0001F642 " + suffix + "\nLine 2 tail";
        var second = new NamedProject.Source { Name = "b.txt", Selected = true, Text = "marker123 second file" };
        string combined = ProjectExcerpts.Select(new[] { file, second }, "find marker123", 5000, out _);
        bool hasLoneSurrogate = false;
        for (int i = 0; i < combined.Length; i++) {
            char c = combined[i];
            if (char.IsHighSurrogate(c) && (i + 1 >= combined.Length || !char.IsLowSurrogate(combined[i + 1]))) hasLoneSurrogate = true;
            if (char.IsLowSurrogate(c) && (i == 0 || !char.IsHighSurrogate(combined[i - 1]))) hasLoneSurrogate = true;
        }
        Check(!hasLoneSurrogate && combined.Contains("\U0001F642 marker123") &&
            combined.Contains("test.json · lines 1–2") &&
            combined.IndexOf("2  Line 2 tail", StringComparison.Ordinal) < combined.IndexOf("b.txt · lines 1–1", StringComparison.Ordinal),
            "W7 #4: split line preserves valid surrogate pairs, multiline citations, and multi-file order");
    }

    static async Task CheckW7Issue8ReasoningEffortPreservation()
    {
        var token = CancellationToken.None;
        var baseMsgs = new[] { new { role = "user", content = "hi" } };
        var mock = new W7MockHttpHandler {
            HealthBody = new {
                status = "ready", model = "Qwen4-35B-A3B", arch = "qwen4exp", max_context = 32768,
                client_capabilities = new { chat = true, thinking_control = true, json_schema = true }
            }
        };

        using (var host = new ArcaneServer("http://127.0.0.1:8088", mock)) {
            await host.Connect(token);
            var q4Model = new BrowserModel("Qwen4-35B-A3B", "qwen4exp", new Features { Thinking = true, Sampling = true, Json = true });
            var museModel = new BrowserModel("Muse-Glimmer", "muse-glimmer", new Features { Thinking = true, Sampling = true, Json = true });
            var inkModel = new BrowserModel("Inkling-2", "inkling2", new Features { Thinking = true, Sampling = true, Json = true });
            var dsModel = new BrowserModel("DeepSeek-V4.1", "deepseek41", new Features { Thinking = true, Sampling = true, Json = true });
            var lfmModel = new BrowserModel("lfm2.5-24b-a2b", "lfm2moe", new Features { Thinking = true, Sampling = true, Json = true });

            IDictionary<string, object> BuildReq(object body, BrowserModel m, ArcaneServer srv = null) {
                var parsed = new ChatRequest(Json.Read(Json.Write(body)), m);
                return Json.Map(Json.Read((srv ?? host).Request(parsed.Turns, 64, parsed.Options)));
            }

            // Distinct outgoing JSON payloads for low, high, xhigh + aliases.
            var lowReq = BuildReq(new { messages = baseMsgs, reasoning_effort = "low" }, q4Model);
            var minReq = BuildReq(new { messages = baseMsgs, reasoning_effort = "minimal" }, q4Model);
            var medReq = BuildReq(new { messages = baseMsgs, reasoning_effort = "medium" }, q4Model);
            var highReq = BuildReq(new { messages = baseMsgs, reasoning_effort = "high" }, q4Model);
            var xhighReq = BuildReq(new { messages = baseMsgs, reasoning_effort = "xhigh" }, q4Model);
            var maxReq = BuildReq(new { messages = baseMsgs, reasoning_effort = "max" }, q4Model);
            Check(Equals(lowReq["enable_thinking"], true) && Equals(lowReq["reasoning_effort"], "low") &&
                Equals(minReq["reasoning_effort"], "low") &&
                Equals(medReq["reasoning_effort"], "high") &&
                Equals(highReq["enable_thinking"], true) && Equals(highReq["reasoning_effort"], "high") &&
                Equals(xhighReq["enable_thinking"], true) && Equals(xhighReq["reasoning_effort"], "xhigh") &&
                Equals(maxReq["reasoning_effort"], "xhigh") &&
                !Equals(lowReq["reasoning_effort"], highReq["reasoning_effort"]) &&
                !Equals(highReq["reasoning_effort"], xhighReq["reasoning_effort"]),
                "W7 #8: Qwen4 preserves distinct low, high, xhigh reasoning_effort payloads (and maps minimal/medium/max aliases)");

            // Precedence: chat_template_kwargs > top-level > nested reasoning.effort; blank ctk falls through.
            var nestedReq = BuildReq(new { messages = baseMsgs, reasoning = new { effort = "xhigh" } }, q4Model);
            var ctkWinReq = BuildReq(new {
                messages = baseMsgs,
                reasoning_effort = "xhigh",
                reasoning = new { effort = "high" },
                chat_template_kwargs = new { reasoning_effort = "low" }
            }, q4Model);
            var blankFallthrough = BuildReq(new {
                messages = baseMsgs,
                reasoning = new { effort = "low" },
                chat_template_kwargs = new { reasoning_effort = "  " }
            }, q4Model);
            Check(Equals(nestedReq["reasoning_effort"], "xhigh") &&
                Equals(ctkWinReq["reasoning_effort"], "low") &&
                Equals(blankFallthrough["reasoning_effort"], "low"),
                "W7 #8: chat_template_kwargs overrides top-level and nested reasoning.effort, with blank fallthrough");

            // Engine precedence: explicit enable_thinking false/true vs reasoning_effort; unset and true-only defaults.
            var falseWins = BuildReq(new { messages = baseMsgs, enable_thinking = false, reasoning_effort = "xhigh" }, q4Model);
            var trueOverridesOff = BuildReq(new { messages = baseMsgs, enable_thinking = true, reasoning_effort = "off" }, q4Model);
            var trueKeepsLow = BuildReq(new { messages = baseMsgs, enable_thinking = true, reasoning_effort = "low" }, q4Model);
            var unsetReq = BuildReq(new { messages = baseMsgs }, q4Model);
            var trueOnlyReq = BuildReq(new { messages = baseMsgs, enable_thinking = true }, q4Model);
            Check(Equals(falseWins["enable_thinking"], false) && Equals(falseWins["reasoning_effort"], "none") &&
                Equals(trueOverridesOff["enable_thinking"], true) && Equals(trueOverridesOff["reasoning_effort"], "high") &&
                Equals(trueKeepsLow["enable_thinking"], true) && Equals(trueKeepsLow["reasoning_effort"], "low") &&
                !unsetReq.ContainsKey("enable_thinking") && !unsetReq.ContainsKey("reasoning_effort") &&
                Equals(trueOnlyReq["enable_thinking"], true) && !trueOnlyReq.ContainsKey("reasoning_effort"),
                "W7 #8: engine precedence honored for enable_thinking false/true vs effort, unset omission, and true-only default");

            // Muse keeps medium distinct.
            var museMed = BuildReq(new { messages = baseMsgs, reasoning_effort = "medium" }, museModel);
            Check(Equals(museMed["enable_thinking"], true) && Equals(museMed["reasoning_effort"], "medium"),
                "W7 #8: muse-glimmer preserves distinct medium effort");

            // Model-specific numeric budgets: Inkling-2 [0, 0.99] and DeepSeek-V4.1 int 1..100.
            var inkOff = BuildReq(new { messages = baseMsgs, reasoning_effort = 0.0 }, inkModel);
            var inkNum = BuildReq(new { messages = baseMsgs, reasoning_effort = 0.35 }, inkModel);
            var dsInt = BuildReq(new { messages = baseMsgs, reasoning_effort = 60 }, dsModel);
            var dsStr = BuildReq(new { messages = baseMsgs, reasoning_effort = "42" }, dsModel);
            Check(Equals(inkOff["enable_thinking"], false) && Equals(inkOff["reasoning_effort"], "none") &&
                Equals(inkNum["enable_thinking"], true) && Convert.ToDouble(inkNum["reasoning_effort"]) == 0.35 &&
                !(inkNum["reasoning_effort"] is string) &&
                Equals(dsInt["enable_thinking"], true) && Equals(dsInt["reasoning_effort"], 60) &&
                Equals(dsStr["enable_thinking"], true) && Equals(dsStr["reasoning_effort"], 42),
                "W7 #8: Inkling-2 decimal budgets (0/0.35) and DeepSeek-V4.1 integer budgets (60/\"42\") serialize as exact JSON numbers");

            // Rejection policy: unsupported fine effort on boolean-only model, out-of-range numeric budgets, bool effort.
            bool Rejects400(object body, BrowserModel m, string expectedCode = null) {
                try { _ = new ChatRequest(Json.Read(Json.Write(body)), m); return false; }
                catch (ServiceError ex) { return ex.Status == 400 && (expectedCode == null || ex.Code == expectedCode); }
            }
            var lfmHigh = BuildReq(new { messages = baseMsgs, reasoning_effort = "high" }, lfmModel);
            Check(Equals(lfmHigh["enable_thinking"], true) && !lfmHigh.ContainsKey("reasoning_effort") &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = "low" }, lfmModel, "unsupported_input") &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = "xhigh" }, lfmModel, "unsupported_input") &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = 0.5 }, q4Model, "unsupported_input") &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = 1.0 }, inkModel) &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = -0.1 }, inkModel) &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = 0 }, dsModel) &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = 101 }, dsModel) &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = 0.5 }, dsModel) &&
                Rejects400(new { messages = baseMsgs, reasoning_effort = true }, q4Model),
                "W7 #8: boolean-only models reject fine efforts with unsupported_input, and numeric bounds/types fail closed with HTTP 400");

            // Structured JSON + Off allowed; Raw + ReasoningEffort rejected; external OpenAI omits local-only fields.
            var jsonOff = BuildReq(new { messages = baseMsgs, reasoning_effort = "none", response_format = new { type = "json_object" } }, q4Model);
            bool rawRejected = false;
            try { host.Request(new[] { new Turn("user", "raw") }, 32, new Generation { Input = "Raw prompt", ReasoningEffort = "low" }); }
            catch (ArgumentException) { rawRejected = true; }
            Check(Equals(jsonOff["enable_thinking"], false) && Equals(jsonOff["reasoning_effort"], "none") && rawRejected,
                "W7 #8: structured JSON keeps Off override and raw completions reject ReasoningEffort");

            using (var oai = new ArcaneServer("https://api.openai.com", mock, compatible: true, key: "sk-test")) {
                oai.Model = "gpt-test";
                oai.Caps.Thinking = true;
                var oaiReq = Json.Map(Json.Read(oai.Request(new[] { new Turn("user", "hi") }, 32,
                    new Generation { Thinking = "On", ReasoningEffort = "low" })));
                Check(!oaiReq.ContainsKey("enable_thinking") && !oaiReq.ContainsKey("reasoning_effort"),
                    "W7 #8: external OpenAI chat requests omit local-only enable_thinking/reasoning_effort fields");
            }
        }
    }

    static async Task CheckW7Issue9BoundedSseCancelWaiter()
    {
        var turns = new[] { new Turn("user", "stream") };

        // 1. Direct StreamLineCancelWaiter unit checks: single registration, zero retained active waiter, pre-expired timeout vs user cancel.
        using (var timeoutCts = new CancellationTokenSource())
        using (var userCts = new CancellationTokenSource())
        using (var waiter = new ArcaneServer.StreamLineCancelWaiter(timeoutCts.Token, userCts.Token)) {
            Check(waiter.RegistrationCount == 1 && !waiter.HasActiveWaiter,
                "W7 #9: StreamLineCancelWaiter holds exactly 1 token registration");
            timeoutCts.Cancel();
            bool preExpiredWasTimeout = false;
            using (var sr = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes("line\n")))) {
                try { await waiter.ReadLineAsync(sr); }
                catch (TimeoutException) { preExpiredWasTimeout = true; }
            }
            Check(preExpiredWasTimeout && !waiter.HasActiveWaiter,
                "W7 #9: pre-expired server deadline throws TimeoutException (not OperationCanceledException)");
        }
        using (var userCts = new CancellationTokenSource()) {
            userCts.Cancel();
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(userCts.Token))
            using (var waiter = new ArcaneServer.StreamLineCancelWaiter(timeoutCts.Token, userCts.Token))
            using (var sr = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes("line\n")))) {
                bool preUserCanceled = false;
                try { await waiter.ReadLineAsync(sr); }
                catch (OperationCanceledException) { preUserCanceled = true; }
                Check(preUserCanceled, "W7 #9: pre-canceled user token throws OperationCanceledException");
            }
        }

        // 2. Late fault observation after cancel won (must not trigger unobserved task exception).
        var faultStream = new W7FaultAfterCancelStream();
        using (var userCts = new CancellationTokenSource())
        using (var waiter = new ArcaneServer.StreamLineCancelWaiter(userCts.Token, userCts.Token))
        using (var sr = new StreamReader(faultStream)) {
            var readTask = waiter.ReadLineAsync(sr);
            await Task.WhenAny(faultStream.Entered, Task.Delay(2000));
            userCts.Cancel();
            bool canceled = false;
            try { await readTask; }
            catch (OperationCanceledException) { canceled = true; }
            faultStream.TriggerFault();
            await Task.Delay(25);
            Check(canceled && !waiter.HasActiveWaiter, "W7 #9: late read fault after cancel is safely absorbed without hanging");
        }

        // 3. Long genuinely-async segmented stream (2,500 data + comment + blank lines) uses exactly 1 cancellation registration.
        var sseLines = new List<string>(2502);
        var expected = new StringBuilder();
        for (int i = 0; i < 1500; i++) {
            string tok = "t" + (i % 10);
            expected.Append(tok);
            sseLines.Add("data: {\"choices\":[{\"delta\":{\"content\":\"" + tok + "\"}}]}\n");
            if (i % 3 == 0) sseLines.Add(": keepalive\n");
            sseLines.Add("\n");
        }
        sseLines.Add("data: [DONE]\n\n");
        var longStream = new W7ChunkedAsyncSseStream(sseLines.ToArray());

        var mock = new W7MockHttpHandler {
            HealthBody = new {
                status = "ready", model = "m", arch = "qwen4exp", max_context = 32768,
                client_capabilities = new { chat = true, thinking_control = true }
            },
            PostHandler = (_, __) => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StreamContent(longStream)
            }
        };
        using (var host = new ArcaneServer("http://127.0.0.1:8089", mock)) {
            await host.Connect(CancellationToken.None);
            var got = new StringBuilder();
            await host.Generate(turns, 16, new Generation(), new Turn("assistant", ""), (s, _) => got.Append(s), CancellationToken.None);
            Check(got.ToString() == expected.ToString() &&
                longStream.AsyncReads >= 2500 &&
                host.LastStreamCancelRegistrations == 1 &&
                mock.PostCount == 1,
                "W7 #9: 1,500 data + 500 comment + 1,500 blank async SSE lines complete intact with 1 cancellation registration");

            // 4. Stall after progress -> prompt user cancel, no duplicate generation, no late writes.
            mock.PostCount = 0;
            var cancelStream = new W7ChunkedAsyncSseStream(new[] {
                "data: {\"choices\":[{\"delta\":{\"content\":\"first\"}}]}\n\n"
            }, stallAtEnd: true);
            mock.PostHandler = (_, __) => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StreamContent(cancelStream)
            };
            using (var cts = new CancellationTokenSource()) {
                var partial = new StringBuilder();
                int writesAfterCancel = 0;
                bool userCanceled = false;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var genTask = host.Generate(turns, 16, new Generation(), new Turn("assistant", ""), (s, _) => {
                    if (cts.IsCancellationRequested) Interlocked.Increment(ref writesAfterCancel);
                    partial.Append(s);
                }, cts.Token);
                await Task.WhenAny(cancelStream.StalledAtEnd, Task.Delay(2000));
                cancelStream.CancelObserved = true;
                cts.Cancel();
                try { await genTask; }
                catch (OperationCanceledException) { userCanceled = true; }
                sw.Stop();
                cancelStream.ReleaseStall();
                Check(userCanceled && partial.ToString() == "first" && writesAfterCancel == 0 &&
                    mock.PostCount == 1 && sw.ElapsedMilliseconds < 2000,
                    "W7 #9: stalled stream user cancel throws OperationCanceledException promptly with zero retries or late writes");
            }

            // 5. Stall after progress -> server deadline throws TimeoutException (NOT OperationCanceledException).
            mock.PostCount = 0;
            var deadlineStream = new W7ChunkedAsyncSseStream(new[] {
                "data: {\"choices\":[{\"delta\":{\"content\":\"before-timeout\"}}]}\n\n"
            }, stallAtEnd: true);
            mock.PostHandler = (_, __) => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StreamContent(deadlineStream)
            };
            host.GenerationTimeoutOverride = TimeSpan.FromMilliseconds(120);
            try {
                bool timedOut = false;
                var partial = new StringBuilder();
                try {
                    await host.Generate(turns, 16, new Generation(), new Turn("assistant", ""), (s, _) => partial.Append(s), CancellationToken.None);
                } catch (TimeoutException) { timedOut = true; }
                deadlineStream.ReleaseStall();
                Check(timedOut && partial.ToString() == "before-timeout" && mock.PostCount == 1,
                    "W7 #9: stalled stream server deadline throws TimeoutException with zero duplicate resubmission");
            } finally {
                host.GenerationTimeoutOverride = null;
            }
        }
    }

    static async Task CheckW7Issue10ApiVsReleaseVersion()
    {
        // 1. Numeric tuple minimum predicate vs sorting tiebreak.
        Check(ArcaneReleaseVersion.IsAtLeast("2.11.0", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            ArcaneReleaseVersion.IsAtLeast("2.11.1", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            ArcaneReleaseVersion.IsAtLeast("2.12.0", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            ArcaneReleaseVersion.IsAtLeast("arcane-v2.11-universal", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            !ArcaneReleaseVersion.IsAtLeast("arcane-v2.10-universal", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            !ArcaneReleaseVersion.IsAtLeast("2.9.9", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            !ArcaneReleaseVersion.IsAtLeast("0.5.0-arcane", ArcaneReleaseVersion.RecommendedEngineRelease) &&
            ArcaneReleaseVersion.Compare("2.11.0", "arcane-v2.11-universal") < 0,
            "W7 #10: IsAtLeast uses numeric tuples (bare 2.11.0 satisfies v2.11) while Compare keeps sorting tiebreak");

        // VerifyReleaseManifestFile accepts bare "2.11.0" against recommended minimum.
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w7-10-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            byte[] bin = Encoding.UTF8.GetBytes("bin-211");
            File.WriteAllBytes(Path.Combine(tmp, "engine.bin"), bin);
            string sha = Sha256Hex(bin);
            string manifest = Path.Combine(tmp, "manifest.json");
            File.WriteAllText(manifest, Json.Write(new {
                release = "2.11.0",
                binaries = new { engine = new { path = "engine.bin", sha256 = sha } }
            }), Encoding.UTF8);
            Check(ArcaneReleaseVersion.VerifyReleaseManifestFile(tmp, manifest, out string tag, out _, ArcaneReleaseVersion.RecommendedEngineRelease) &&
                tag == "2.11.0",
                "W7 #10: VerifyReleaseManifestFile accepts bare 2.11.0 release against arcane-v2.11-universal minimum");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }

        // 2. Direct /health shapes through ArcaneServer + LocalApi /health.
        var mock = new W7MockHttpHandler();
        var speech = new Speech();
        using (var upstream = new ArcaneServer("http://127.0.0.1:8012", mock))
        using (var api = new LocalApi(new ServiceOptions { Port = FreePort() }, speech, (_, __) => { }))
        using (var client = Browser(api)) {
            api.Upstream = upstream;

            // (a) Pinned published v2.11 direct /health shape: version="0.5.0-arcane" ONLY.
            mock.HealthBody = new {
                status = "ready", version = "0.5.0-arcane", model = "Qwen4-35B-A3B", arch = "qwen4exp",
                max_context = 65536, client_capabilities = new { chat = true, thinking_control = true }
            };
            await upstream.Connect(CancellationToken.None);
            var hPinned = Json.Read(await client.GetStringAsync("health"));
            var endpointsPinned = ((object[])Json.Get(hPinned, "endpoints")).Cast<string>().ToArray();
            Check(upstream.ApiVersion == "0.5.0-arcane" &&
                upstream.ReleaseVersion == null &&
                upstream.ServerVersion == null &&
                upstream.IsV211Compatible == null &&
                !upstream.IsAtLeastV211 &&
                upstream.SupportsResponsesApi &&
                Json.Str(hPinned, "api_version") == "0.5.0-arcane" &&
                Json.Get(hPinned, "release_version") == null &&
                Json.Get(hPinned, "server_version") == null &&
                Equals(Json.Get(hPinned, "release_known"), false) &&
                Json.Get(hPinned, "v211_compatible") == null &&
                endpointsPinned.Contains("/v1/messages") && endpointsPinned.Contains("/v1/responses"),
                "W7 #10: pinned /health (version=0.5.0-arcane only) keeps API and release separate, reports unknown compatibility, and keeps proxy routes");

            // (b) Verified arcane_version tag alongside API version.
            mock.HealthBody = new {
                status = "ready", version = "0.5.0-arcane", arcane_version = "arcane-v2.11-universal",
                model = "Qwen4-35B-A3B", arch = "qwen4exp", max_context = 65536,
                client_capabilities = new { chat = true }
            };
            await upstream.Connect(CancellationToken.None);
            var hTag = Json.Read(await client.GetStringAsync("health"));
            Check(upstream.ApiVersion == "0.5.0-arcane" &&
                upstream.ReleaseVersion == "arcane-v2.11-universal" &&
                upstream.IsV211Compatible == true &&
                Equals(Json.Get(hTag, "release_known"), true) &&
                Equals(Json.Get(hTag, "v211_compatible"), true),
                "W7 #10: explicit arcane_version=arcane-v2.11-universal reports verified v2.11 compatibility");

            // (c) Bare release_version="2.11.0" + version="0.5.0-arcane".
            mock.HealthBody = new {
                status = "ready", version = "0.5.0-arcane", release_version = "2.11.0",
                model = "Qwen4-35B-A3B", arch = "qwen4exp", max_context = 65536,
                client_capabilities = new { chat = true }
            };
            await upstream.Connect(CancellationToken.None);
            var hBare = Json.Read(await client.GetStringAsync("health"));
            Check(upstream.ReleaseVersion == "2.11.0" && upstream.IsV211Compatible == true &&
                Equals(Json.Get(hBare, "v211_compatible"), true),
                "W7 #10: bare release_version=2.11.0 reports v211_compatible=true");

            // (d) Later release_version="2.12.3".
            mock.HealthBody = new {
                status = "ready", version = "0.5.0-arcane", release_version = "2.12.3",
                model = "Qwen4-35B-A3B", arch = "qwen4exp", max_context = 65536,
                client_capabilities = new { chat = true }
            };
            await upstream.Connect(CancellationToken.None);
            Check(upstream.IsV211Compatible == true, "W7 #10: later release_version=2.12.3 satisfies v2.11 minimum");

            // (e) Known older engine_version="arcane-v2.10-universal".
            mock.HealthBody = new {
                status = "ready", version = "0.5.0-arcane", engine_version = "arcane-v2.10-universal",
                model = "Qwen4-35B-A3B", arch = "qwen4exp", max_context = 65536,
                client_capabilities = new { chat = true }
            };
            await upstream.Connect(CancellationToken.None);
            var hOld = Json.Read(await client.GetStringAsync("health"));
            Check(upstream.ApiVersion == "0.5.0-arcane" &&
                upstream.ReleaseVersion == "arcane-v2.10-universal" &&
                upstream.IsV211Compatible == false &&
                !upstream.SupportsResponsesApi &&
                Equals(Json.Get(hOld, "release_known"), true) &&
                Equals(Json.Get(hOld, "v211_compatible"), false),
                "W7 #10: known older engine_version=arcane-v2.10-universal reports incompatible without conflating API version");

            // (f) Header-only generic API version (no version or release JSON fields).
            mock.HealthBody = new {
                status = "ready", model = "Qwen4-35B-A3B", arch = "qwen4exp", max_context = 65536,
                client_capabilities = new { chat = true }
            };
            mock.HealthHeaders["X-Arcane-Version"] = "0.5.0-arcane";
            await upstream.Connect(CancellationToken.None);
            Check(upstream.ApiVersion == "0.5.0-arcane" &&
                upstream.ReleaseVersion == null &&
                upstream.IsV211Compatible == null,
                "W7 #10: header-only X-Arcane-Version populates ApiVersion while leaving ReleaseVersion unknown");
        }
    }

    static async Task CheckW7Issue11RealtimeNativeResponseIds()
    {
        // Strict native Arcane server key allowlist (mirrors realtime_bridge.py _RESPONSE_KEYS — rejects metadata!).
        var allowedResponseKeys = new HashSet<string>(StringComparer.Ordinal) {
            "instructions", "voice", "modalities", "output_modalities",
            "temperature", "max_response_output_tokens", "max_output_tokens",
            "conversation", "audio", "input"
        };

        using (var wsMock = new LoopbackWsMockServer()) {
            var metadataRejected = false;
            var createPayloads = new ConcurrentQueue<object>();
            var cancelPayloads = new ConcurrentQueue<object>();
            var sawFirstCreate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCancelA = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCreateB = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCreateC = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCancelC = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCreateErr = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCreateD = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawCancelNotActive = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var mode = "first";
            int seq = 0;

            wsMock.OnClientText = (raw, srv) => {
                var obj = Json.Read(raw);
                string kind = Json.Str(obj, "type");
                string eid = Json.Str(obj, "event_id");
                if (kind == "response.create") {
                    createPayloads.Enqueue(obj);
                    if (Json.Get(obj, "response") is IDictionary<string, object> rdict) {
                        foreach (var k in rdict.Keys) {
                            if (!allowedResponseKeys.Contains(k)) {
                                metadataRejected = true;
                                srv.SendText(Json.Write(new {
                                    type = "error",
                                    event_id = eid,
                                    error = new { code = "unsupported_value", param = "response." + k, message = "Unsupported option " + k }
                                }));
                                return;
                            }
                        }
                    }
                    if (mode == "first") {
                        // Pure native wire shape: response.created/deltas/done carry ONLY response_id / response.id (NO prompt_id!).
                        srv.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_native_1", status = "in_progress" } }));
                        srv.SendText(Json.Write(new { type = "response.audio.delta", response_id = "resp_native_1", delta = Convert.ToBase64String(new byte[] { 5, 6 }) }));
                        srv.SendText(Json.Write(new { type = "response.audio_transcript.delta", response_id = "resp_native_1", delta = "native transcript" }));
                        srv.SendText(Json.Write(new { type = "response.text.delta", response_id = "resp_native_1", delta = "native text" }));
                        srv.SendText(Json.Write(new { type = "response.done", response = new { id = "resp_native_1", status = "completed" } }));
                        sawFirstCreate.TrySetResult(true);
                    } else if (mode == "race_a") {
                        // Hold response.created(resp_A) until cancel A AND create B have both been sent!
                        mode = "race_b";
                    } else if (mode == "race_b") {
                        sawCreateB.TrySetResult(eid);
                    } else if (mode == "known_cancel") {
                        srv.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_C", status = "in_progress" } }));
                        sawCreateC.TrySetResult(eid);
                    } else if (mode == "create_err") {
                        srv.SendText(Json.Write(new {
                            type = "error",
                            event_id = eid,
                            error = new { code = "server_error", param = "response.instructions", message = "create rejected" }
                        }));
                        sawCreateErr.TrySetResult(eid);
                    } else if (mode == "cancel_err_guard") {
                        srv.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_D", status = "in_progress" } }));
                        sawCreateD.TrySetResult(eid);
                    } else if (mode == "failed_done") {
                        srv.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_F", status = "in_progress" } }));
                        srv.SendText(Json.Write(new {
                            type = "response.done",
                            response = new { id = "resp_F", status = "failed", status_details = new { error = new { code = "model_error", message = "boom" } } }
                        }));
                    } else if (mode == "stress") {
                        string rid = "resp_s_" + Interlocked.Increment(ref seq);
                        srv.SendText(Json.Write(new { type = "response.created", response = new { id = rid, status = "in_progress" } }));
                        srv.SendText(Json.Write(new { type = "response.done", response = new { id = rid, status = "completed" } }));
                    }
                } else if (kind == "response.cancel") {
                    cancelPayloads.Enqueue(obj);
                    if (mode == "race_b") sawCancelA.TrySetResult(eid);
                    else if (mode == "known_cancel") sawCancelC.TrySetResult(Json.Str(obj, "response_id"));
                    else if (mode == "cancel_err_guard") {
                        srv.SendText(Json.Write(new {
                            type = "error",
                            event_id = eid,
                            error = new { code = "response_cancel_not_active", param = "response_id", message = "already done" }
                        }));
                        sawCancelNotActive.TrySetResult(true);
                    }
                }
            };

            using (var rt = new ArcaneRealtimeClient()) {
                var textLog = new ConcurrentQueue<Tuple<string, string>>();
                var audioLog = new ConcurrentQueue<Tuple<string, byte[]>>();
                var transcriptLog = new ConcurrentQueue<Tuple<string, string>>();
                var doneLog = new ConcurrentQueue<Tuple<string, string>>();
                var errLog = new ConcurrentQueue<Tuple<string, string>>();
                var srvInitEvents = new ConcurrentQueue<RealtimeServerEvent>();
                var unknownRespEvents = new ConcurrentQueue<RealtimeServerEvent>();
                var firstDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var bDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var fDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var srvDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var cCreated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var dCreated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var errSeen = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var stressDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                int stressCompleted = 0;

                rt.TextDelta += (pid, d) => textLog.Enqueue(Tuple.Create(pid, d));
                rt.AudioDelta += (pid, b) => audioLog.Enqueue(Tuple.Create(pid, b));
                rt.AudioTranscriptDelta += (pid, d) => transcriptLog.Enqueue(Tuple.Create(pid, d));
                rt.ResponseDone += (rid, pid) => {
                    doneLog.Enqueue(Tuple.Create(rid, pid));
                    if (rid == "resp_native_1") firstDone.TrySetResult(true);
                    if (rid == "resp_B") bDone.TrySetResult(true);
                    if (rid == "resp_F") fDone.TrySetResult(true);
                    if (rid == "resp_srv") srvDone.TrySetResult(true);
                    if (rid != null && rid.StartsWith("resp_s_", StringComparison.Ordinal) && Interlocked.Increment(ref stressCompleted) == 160)
                        stressDone.TrySetResult(true);
                };
                rt.ErrorReceived += (c, m) => {
                    errLog.Enqueue(Tuple.Create(c, m));
                    errSeen.TrySetResult(c + ":" + m);
                };
                rt.EventReceived += ev => {
                    if (ev.Type == "response.created" && ev.ResponseId == "resp_C") cCreated.TrySetResult(true);
                    if (ev.Type == "response.created" && ev.ResponseId == "resp_D") dCreated.TrySetResult(true);
                    if (ev.ResponseId == "resp_srv") srvInitEvents.Enqueue(ev);
                    if (ev.ResponseId == "resp_stranger") unknownRespEvents.Enqueue(ev);
                };

                await rt.ConnectAsync(wsMock.UriFor("/v1/realtime"), null, null, CancellationToken.None);

                // 1. First create (native shape, NO response.metadata, NO prompt_id in server events).
                string p1 = await rt.CreateResponseAsync("prompt_1", instructions: "Be brief.", modalities: new[] { "text", "audio" });
                await Task.WhenAny(firstDone.Task, Task.Delay(4000));
                object firstEnv;
                createPayloads.TryPeek(out firstEnv);
                var firstRespObj = Json.Get(firstEnv, "response") as IDictionary<string, object>;
                Check(!metadataRejected && firstRespObj != null && !firstRespObj.ContainsKey("metadata") &&
                    p1 == "prompt_1" && firstDone.Task.IsCompleted &&
                    textLog.Any(x => x.Item1 == "prompt_1" && x.Item2 == "native text") &&
                    audioLog.Any(x => x.Item1 == "prompt_1" && x.Item2.SequenceEqual(new byte[] { 5, 6 })) &&
                    transcriptLog.Any(x => x.Item1 == "prompt_1" && x.Item2 == "native transcript") &&
                    rt.ActivePromptId == null && rt.LastCompletedPromptId == "prompt_1",
                    "W7 #11: response.create omits unsupported response.metadata and correlates native response_id events without prompt_id");

                // 2. Cancel-before-created + immediate replacement B while A's late deltas/done arrive without prompt_id.
                mode = "race_a";
                await rt.CreateResponseAsync("prompt_A");
                await rt.CancelResponseAsync(); // resp_A NOT created yet!
                await Task.WhenAny(sawCancelA.Task, Task.Delay(2000));
                await rt.CreateResponseAsync("prompt_B");
                await Task.WhenAny(sawCreateB.Task, Task.Delay(2000));

                // Now server emits A's delayed created + deltas + cancelled done, then B's created + fresh text + done (zero prompt_id!).
                wsMock.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_A", status = "in_progress" } }));
                wsMock.SendText(Json.Write(new { type = "response.text.delta", response_id = "resp_A", delta = "OLD_A_TEXT" }));
                wsMock.SendText(Json.Write(new { type = "response.audio.delta", response_id = "resp_A", delta = Convert.ToBase64String(new byte[] { 9, 9 }) }));
                wsMock.SendText(Json.Write(new { type = "response.done", response = new { id = "resp_A", status = "cancelled" } }));
                // Inject unknown response_id while B is active -> must NEVER steal prompt_B!
                wsMock.SendText(Json.Write(new { type = "response.text.delta", response_id = "resp_stranger", delta = "STRANGER" }));
                await Task.Delay(40);
                bool bStillActiveAfterOldDone = rt.ActivePromptId == "prompt_B";
                wsMock.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_B", status = "in_progress" } }));
                wsMock.SendText(Json.Write(new { type = "response.text.delta", response_id = "resp_B", delta = "FRESH_B_TEXT" }));
                wsMock.SendText(Json.Write(new { type = "response.done", response = new { id = "resp_B", status = "completed" } }));
                await Task.WhenAny(bDone.Task, Task.Delay(4000));
                Check(bStillActiveAfterOldDone && bDone.Task.IsCompleted &&
                    !textLog.Any(x => x.Item2 == "OLD_A_TEXT") &&
                    !audioLog.Any(x => x.Item2.SequenceEqual(new byte[] { 9, 9 })) &&
                    textLog.Any(x => x.Item1 == "prompt_B" && x.Item2 == "FRESH_B_TEXT") &&
                    doneLog.Any(x => x.Item1 == "resp_B" && x.Item2 == "prompt_B") &&
                    !doneLog.Any(x => x.Item1 == "resp_A") &&
                    unknownRespEvents.Any(ev => ev.ResponseId == "resp_stranger" && ev.PromptId == null) &&
                    rt.LastCompletedPromptId == "prompt_B" && rt.ActivePromptId == null,
                    "W7 #11: cancel-before-created + late A deltas/done never leak into B, never clear B, and unknown response_id never steals B");

                // 3. Cancel after response.created sends actual server response_id.
                mode = "known_cancel";
                await rt.CreateResponseAsync("prompt_C");
                await Task.WhenAny(cCreated.Task, Task.Delay(2000));
                await rt.CancelResponseAsync();
                await Task.WhenAny(sawCancelC.Task, Task.Delay(2000));
                Check(sawCancelC.Task.IsCompleted && sawCancelC.Task.Result == "resp_C" && rt.ActivePromptId == null,
                    "W7 #11: response.cancel sends actual server response_id when known");

                // 4. Server create error clears active prompt; stale response_cancel_not_active error does NOT clear active replacement.
                mode = "create_err";
                await rt.CreateResponseAsync("prompt_ERR");
                await Task.WhenAny(errSeen.Task, Task.Delay(2000));
                await Task.Delay(30);
                bool clearedAfterCreateErr = rt.ActivePromptId == null && rt.ActiveResponseId == null;

                mode = "cancel_err_guard";
                await rt.CreateResponseAsync("prompt_D");
                await Task.WhenAny(dCreated.Task, Task.Delay(2000));
                wsMock.SendText(Json.Write(new {
                    type = "error",
                    error = new { code = "response_cancel_not_active", param = "response_id", message = "late cancel error" }
                }));
                await Task.Delay(30);
                bool dSurvivedCancelErr = rt.ActivePromptId == "prompt_D" && rt.ActiveResponseId == "resp_D";
                wsMock.SendText(Json.Write(new { type = "response.done", response = new { id = "resp_D", status = "completed" } }));
                await Task.Delay(30);
                Check(clearedAfterCreateErr && dSurvivedCancelErr && rt.ActivePromptId == null,
                    "W7 #11: create error clears active prompt while response_cancel_not_active never clears replacement");

                // 5. response.done status=failed clears active prompt and emits ErrorReceived.
                mode = "failed_done";
                await rt.CreateResponseAsync("prompt_F");
                await Task.WhenAny(fDone.Task, Task.Delay(2000));
                await Task.Delay(20);
                Check(fDone.Task.IsCompleted && rt.ActivePromptId == null &&
                    errLog.Any(e => e.Item1 == "model_error" && e.Item2 == "boom"),
                    "W7 #11: response.done status=failed clears active prompt and emits ErrorReceived");

                // 6. Idle server-initiated response (no local pending create).
                string lastBeforeSrv = rt.LastCompletedPromptId;
                wsMock.SendText(Json.Write(new { type = "response.created", response = new { id = "resp_srv", status = "in_progress" } }));
                wsMock.SendText(Json.Write(new { type = "response.text.delta", response_id = "resp_srv", delta = "VAD hello" }));
                wsMock.SendText(Json.Write(new { type = "response.done", response = new { id = "resp_srv", status = "completed" } }));
                await Task.WhenAny(srvDone.Task, Task.Delay(2000));
                Check(srvDone.Task.IsCompleted &&
                    srvInitEvents.All(ev => ev.PromptId == null && ev.IsServerInitiated) &&
                    textLog.Any(x => x.Item1 == null && x.Item2 == "VAD hello") &&
                    rt.LastCompletedPromptId == lastBeforeSrv && rt.ActivePromptId == null,
                    "W7 #11: idle server-initiated response stays unattributed with IsServerInitiated=true");

                // 7. Bounded per-connection tracking (> MaxTrackedResponses = 128).
                mode = "stress";
                for (int i = 0; i < 160; i++)
                    await rt.CreateResponseAsync("prompt_s_" + i);
                await Task.WhenAny(stressDone.Task, Task.Delay(5000));
                Check(stressDone.Task.IsCompleted && rt.LastCompletedPromptId == "prompt_s_159" && rt.ActivePromptId == null,
                    "W7 #11: 160 sequential native turns succeed cleanly with bounded per-connection maps");

                await rt.CloseAsync();
            }
        }
    }

    static async Task CheckW7Issue13RealtimeVideoPolicyRace()
    {
        using (var wsMock = new LoopbackWsMockServer()) {
            var policyEvents = new ConcurrentQueue<string>();
            var holdAck = false;
            var ackReleased = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var updateSawEventId = new ConcurrentQueue<string>();
            var rejectNextUpdate = false;
            var sendInvalidNextUpdate = false;
            var fastAckReceivedBeforeSendResume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            wsMock.OnClientText = (raw, srv) => {
                var obj = Json.Read(raw);
                if (Json.Str(obj, "type") != "session.update") return;
                string eid = Json.Str(obj, "event_id");
                string reqPol = Json.Str(Json.Get(Json.Get(obj, "session"), "video"), "policy");
                updateSawEventId.Enqueue(reqPol);

                if (rejectNextUpdate) {
                    rejectNextUpdate = false;
                    srv.SendText(Json.Write(new {
                        type = "error",
                        event_id = eid,
                        error = new { code = "unsupported_value", param = "session.video.policy", message = "rejected" }
                    }));
                    return;
                }
                if (sendInvalidNextUpdate) {
                    sendInvalidNextUpdate = false;
                    srv.SendText(Json.Write(new {
                        type = "session.updated",
                        session = new { video = new { policy = "totally_invalid_policy" } }
                    }));
                    return;
                }
                string norm = reqPol == ArcaneVideoPolicy.AdaptiveOverview ? ArcaneVideoPolicy.Adaptive : reqPol;
                if (holdAck) {
                    Task.Run(async () => {
                        await ackReleased.Task.ConfigureAwait(false);
                        srv.SendText(Json.Write(new {
                            type = "session.updated",
                            session = new { video = new { policy = norm } }
                        }));
                    });
                } else {
                    srv.SendText(Json.Write(new {
                        type = "session.updated",
                        session = new { video = new { policy = norm } }
                    }));
                }
            };

            using (var rt = new ArcaneRealtimeClient()) {
                var evCount = 0;
                var waiters = new ConcurrentDictionary<int, TaskCompletionSource<string>>();
                Task<string> WaitForEvent(int n) => waiters.GetOrAdd(n, _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                rt.VideoPolicyUpdated += p => {
                    policyEvents.Enqueue(p);
                    int idx = Interlocked.Increment(ref evCount);
                    if (p == ArcaneVideoPolicy.Adaptive && rt.RequestedVideoPolicy == ArcaneVideoPolicy.AdaptiveOverview)
                        fastAckReceivedBeforeSendResume.TrySetResult(true);
                    waiters.GetOrAdd(idx, _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult(p);
                };

                // 1. Initial unconfirmed state with fresh client (no session.created yet).
                using (var wsInit = new LoopbackWsMockServer())
                using (var rtInit = new ArcaneRealtimeClient()) {
                    var initCreated = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    rtInit.VideoPolicyUpdated += p => initCreated.TrySetResult(p);
                    await rtInit.ConnectAsync(wsInit.UriFor("/v1/realtime"), null, new RealtimeVideoSessionOptions(), CancellationToken.None);
                    bool initiallyUnconfirmed = rtInit.RequestedVideoPolicy == ArcaneVideoPolicy.Full &&
                        rtInit.ActiveVideoPolicy == null && !rtInit.IsVideoPolicyConfirmed;
                    wsInit.SendText(Json.Write(new {
                        type = "session.created",
                        session = new { video = new { policy = ArcaneVideoPolicy.Full } }
                    }));
                    await Task.WhenAny(initCreated.Task, Task.Delay(2000));
                    Check(initiallyUnconfirmed && initCreated.Task.IsCompleted &&
                        rtInit.ActiveVideoPolicy == ArcaneVideoPolicy.Full && rtInit.IsVideoPolicyConfirmed,
                        "W7 #13: initial state is explicitly unconfirmed (null) until valid session.created confirms it");
                    await rtInit.CloseAsync();
                }

                // Connect main client for update ordering / barrier / error / rollback tests.
                var initOpts = new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.ExactSliceCache };
                await rt.ConnectAsync(wsMock.UriFor("/v1/realtime"), null, initOpts, CancellationToken.None);
                await Task.WhenAny(WaitForEvent(1), Task.Delay(2000));

                // 2. Deterministic barrier: force server session.updated("adaptive") BEFORE UpdateSessionAsync send continuation resumes!
                string reqDuringBarrier = null;
                string activeDuringBarrier = null;
                bool confirmedDuringBarrier = false;
                rt.SendPipelineForTest = async (payload, sendCore, ct) => {
                    await sendCore().ConfigureAwait(false);
                    if (payload.Contains("adaptive_overview")) {
                        await Task.WhenAny(fastAckReceivedBeforeSendResume.Task, Task.Delay(4000)).ConfigureAwait(false);
                        reqDuringBarrier = rt.RequestedVideoPolicy;
                        activeDuringBarrier = rt.ActiveVideoPolicy;
                        confirmedDuringBarrier = rt.IsVideoPolicyConfirmed;
                    }
                };
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.AdaptiveOverview });
                rt.SendPipelineForTest = null;
                Check(fastAckReceivedBeforeSendResume.Task.IsCompleted &&
                    reqDuringBarrier == ArcaneVideoPolicy.AdaptiveOverview &&
                    activeDuringBarrier == ArcaneVideoPolicy.Adaptive &&
                    confirmedDuringBarrier &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.AdaptiveOverview &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Adaptive &&
                    rt.IsVideoPolicyConfirmed,
                    "W7 #13: fast server ack before send continuation is never overwritten (requested=adaptive_overview, active=adaptive)");

                // 3. Ack-after-send: ActiveVideoPolicy stays "adaptive" until delayed server ack arrives.
                holdAck = true;
                int beforeOverviewEv = Volatile.Read(ref evCount);
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Overview });
                bool stayedAdaptiveBeforeAck = rt.RequestedVideoPolicy == ArcaneVideoPolicy.Overview &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Adaptive;
                ackReleased.TrySetResult(true);
                await Task.WhenAny(WaitForEvent(beforeOverviewEv + 1), Task.Delay(4000));
                holdAck = false;
                Check(stayedAdaptiveBeforeAck &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.Overview &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Overview,
                    "W7 #13: ack-after-send keeps prior confirmed policy until valid session.updated arrives");

                // 4. Server rejection & invalid policy telemetry preserve prior confirmed policy ("overview").
                int countBeforeReject = Volatile.Read(ref evCount);
                rejectNextUpdate = true;
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Full });
                await Task.Delay(40);
                sendInvalidNextUpdate = true;
                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.ExactSliceCache });
                await Task.Delay(40);
                Check(rt.ActiveVideoPolicy == ArcaneVideoPolicy.Overview &&
                    Volatile.Read(ref evCount) == countBeforeReject,
                    "W7 #13: rejected session.update and invalid video.policy telemetry preserve prior confirmed policy");

                // 5. Send failure rolls back RequestedVideoPolicy without mutating ActiveVideoPolicy.
                string prevReqBeforeFail = rt.RequestedVideoPolicy;
                rt.SendPipelineForTest = (_, __, ___) => throw new IOException("simulated socket write failure");
                bool sendFailed = false;
                try { await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Full }); }
                catch (IOException) { sendFailed = true; }
                rt.SendPipelineForTest = null;
                Check(sendFailed && rt.RequestedVideoPolicy == prevReqBeforeFail &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Overview,
                    "W7 #13: send failure rolls back RequestedVideoPolicy and preserves prior confirmed ActiveVideoPolicy");

                // 6. Two overlapping updates serialize strictly in order via sessionUpdateLock.
                int countBeforeSeq = Volatile.Read(ref evCount);
                var firstInSend = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseFirstSend = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                rt.SendPipelineForTest = async (payload, sendCore, ct) => {
                    if (payload.Contains("\"full\"")) {
                        firstInSend.TrySetResult(true);
                        await Task.WhenAny(releaseFirstSend.Task, Task.Delay(4000)).ConfigureAwait(false);
                    }
                    await sendCore().ConfigureAwait(false);
                };
                var t1 = rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Full });
                await Task.WhenAny(firstInSend.Task, Task.Delay(2000));
                var t2 = rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.AdaptiveOverview });
                await Task.Delay(30);
                bool serializedWhileFirstInFlight = rt.RequestedVideoPolicy == ArcaneVideoPolicy.Full && !t2.IsCompleted;
                releaseFirstSend.TrySetResult(true);
                await Task.WhenAll(t1, t2);
                rt.SendPipelineForTest = null;
                await Task.WhenAny(WaitForEvent(countBeforeSeq + 2), Task.Delay(4000));
                Check(serializedWhileFirstInFlight &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.AdaptiveOverview &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Adaptive &&
                    ArcaneVideoPolicy.AreEquivalent(rt.RequestedVideoPolicy, rt.ActiveVideoPolicy),
                    "W7 #13: concurrent sequential updates serialize cleanly and preserve adaptive_overview -> adaptive equivalence");

                await rt.CloseAsync();
            }
        }
    }
}
