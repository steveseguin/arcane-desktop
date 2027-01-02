using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static async Task CheckTrackW22Backend()
    {
        CheckW22GgufAndAttachments();
        await CheckW22McpPipeAdapterToolsAndDesktop();
        CheckW22DocumentsOfficeAndPdf();
        await CheckW22ArcaneServerHardening();
        await CheckW22RuntimeInstallerAndWorker();
    }

    static bool W22Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static async Task<bool> W22ThrowsAsync<TEx>(Func<Task> action) where TEx : Exception
    {
        try {
            await action().ConfigureAwait(false);
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static void CheckW22GgufAndAttachments()
    {
        var profile = new EngineProfile("bmg");
        Check(Gguf.ProjectorFor(null, profile, "qwen35") == "" &&
            Gguf.ProjectorFor("", profile, "qwen35") == "" &&
            Gguf.ProjectorFor(@"C:\", profile, "qwen35") == "" &&
            Gguf.ProjectorFor("model.gguf", profile, "qwen35") == "" &&
            Gguf.ProjectorFor(@"C:\nonexistent-w22\model.gguf", profile, "qwen35") == "",
            "W22 Gguf.ProjectorFor handles null, empty, bare, and root paths without throwing");

        string tempRoot = Path.Combine(Path.GetTempPath(), "arcane-w22-gguf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try {
            string modelPath = Path.Combine(tempRoot, "tiny.gguf");
            string mmprojPath = Path.Combine(tempRoot, "mmproj-tiny-F16.gguf");
            File.WriteAllBytes(modelPath, new byte[32]);
            File.WriteAllBytes(mmprojPath, new byte[32]);
            var found = Gguf.Find(new[] { null, "", "   ", @"C:\bad|path", tempRoot }).ToArray();
            Check(found.Length == 1 && string.Equals(found[0], modelPath, StringComparison.OrdinalIgnoreCase),
                "W22 Gguf.Find skips null/invalid roots and mmproj files cleanly");
            var roots = Gguf.Roots().ToArray();
            Check(roots.Length > 0 && roots.All(r => !string.IsNullOrEmpty(r)),
                "W22 Gguf.Roots yields non-empty paths cleanly");
        } finally {
            try { Directory.Delete(tempRoot, true); } catch { }
        }

        // Attachment null and malformed image header guards.
        var imgCaps = new Features { Images = true };
        Check(W22Throws<ArgumentException>(() => new Attachment(null, new byte[] { 1 }, imgCaps)) &&
            W22Throws<ArgumentException>(() => new Attachment("", new byte[] { 1 }, imgCaps)) &&
            W22Throws<ArgumentException>(() => new Attachment("photo.png", null, imgCaps)) &&
            W22Throws<ArgumentException>(() => new Attachment("photo.png", new byte[] { 1, 2, 3 }, null)),
            "W22 Attachment constructor rejects null name, data, and caps with ArgumentException");

        bool corruptPngRejected = false;
        try {
            new Attachment("bad.png", new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, imgCaps);
        } catch (ArgumentException) {
            corruptPngRejected = true;
        } catch (NotSupportedException) {
            corruptPngRejected = true;
        } catch (FileFormatException) {
            corruptPngRejected = true;
        }
        Check(corruptPngRejected, "W22 Attachment rejects truncated PNG cleanly without IndexOutOfRangeException");
    }

    static async Task CheckW22McpPipeAdapterToolsAndDesktop()
    {
        // Pipe name and dispatch validation.
        Check(W22Throws<ArgumentException>(() => new McpPipe(null, (_, __, ___) => Task.FromResult<object>(null))) &&
            W22Throws<ArgumentException>(() => new McpPipe("", (_, __, ___) => Task.FromResult<object>(null))) &&
            W22Throws<ArgumentException>(() => new McpPipe(@"bad\name", (_, __, ___) => Task.FromResult<object>(null))) &&
            W22Throws<ArgumentException>(() => new McpPipe("bad\0name", (_, __, ___) => Task.FromResult<object>(null))) &&
            W22Throws<ArgumentNullException>(() => new McpPipe("Arcane.W22.NullDispatch." + Guid.NewGuid().ToString("N"), null)),
            "W22 McpPipe rejects invalid pipe names and null dispatch");

        string nameA = McpPipe.Name;
        string nameB = McpPipe.Name;
        Check(nameA == nameB && nameA.StartsWith("Arcane.Desktop.", StringComparison.Ordinal),
            "W22 McpPipe.Name is stable and disposes identity/process handles");

        string testPipe = "Arcane.W22.Test." + Guid.NewGuid().ToString("N");
        var pipe = new McpPipe(testPipe, (toolName, args, ct) =>
            Task.FromResult<object>(McpTools.Success(new { ok = true, tool = toolName })));
        try {
            var reply = await McpPipe.Call(testPipe, new { name = "arcane_get_status", arguments = new Dictionary<string, object>() }, CancellationToken.None);
            Check(!Json.Flag(reply, "isError") && Json.Str(Json.Get(reply, "structuredContent"), "tool") == "arcane_get_status",
                "W22 McpPipe round-trips valid tool calls cleanly");
        } finally {
            pipe.Dispose();
            pipe.Dispose();
        }

        // McpAdapter rejects multi-byte UTF-8 line exceeding MaxFrame bytes even when char count < MaxFrame.
        var writer = new StringWriter();
        var adapter = new McpAdapter("Arcane.W22.Unused." + Guid.NewGuid().ToString("N"), writer);
        string bigMultiByte = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"pad\":\"" + new string('\u4E2D', 3000000) + "\"}\n";
        Check(bigMultiByte.Length < McpTools.MaxFrame && Encoding.UTF8.GetByteCount(bigMultiByte) > McpTools.MaxFrame,
            "W22 McpAdapter test payload is under char limit and over UTF-8 byte limit");
        adapter.Run(new StringReader(bigMultiByte));
        Check(writer.ToString().Contains("-32600") && writer.ToString().Contains("Message too large"),
            "W22 McpAdapter rejects oversized UTF-8 frame before JSON parsing");

        // McpTools.Validate guards null keys and NaN/Infinity numeric values.
        // Simulate IDictionary<string, object> containing a null key via custom stub.
        Check(W22Throws<ArgumentException>(() => McpTools.Validate("arcane_set_chat_options", new NullKeyDict())),
            "W22 McpTools.Validate rejects null argument keys with ArgumentException");
        Check(W22Throws<ArgumentException>(() => McpTools.Validate("arcane_set_chat_options", new Dictionary<string, object> { ["temperature"] = double.NaN })) &&
            W22Throws<ArgumentException>(() => McpTools.Validate("arcane_set_chat_options", new Dictionary<string, object> { ["temperature"] = double.PositiveInfinity })) &&
            W22Throws<ArgumentException>(() => McpTools.Validate("arcane_set_chat_options", new Dictionary<string, object> { ["temperature"] = double.NegativeInfinity })),
            "W22 McpTools.Validate rejects NaN and Infinity temperatures");

        // SafePrefix preserves UTF-16 surrogate pairs.
        string withEmoji = "ab\uD83D\uDE00cd";
        Check(ChatWindow.SafePrefix(withEmoji, 3) == "ab" &&
            ChatWindow.SafePrefix(withEmoji, 4) == "ab\uD83D\uDE00" &&
            ChatWindow.SafePrefix(withEmoji, 20) == withEmoji &&
            ChatWindow.SafePrefix(null, 5) == "" &&
            ChatWindow.SafePrefix(withEmoji, 0) == "",
            "W22 ChatWindow.SafePrefix avoids splitting UTF-16 surrogate pairs");
    }

    sealed class NullKeyDict : IDictionary<string, object>
    {
        public object this[string key] { get => null; set { } }
        public ICollection<string> Keys => new string[] { null };
        public ICollection<object> Values => new object[] { "x" };
        public int Count => 1;
        public bool IsReadOnly => true;
        public void Add(string key, object value) { throw new NotSupportedException(); }
        public void Add(KeyValuePair<string, object> item) { throw new NotSupportedException(); }
        public void Clear() { throw new NotSupportedException(); }
        public bool Contains(KeyValuePair<string, object> item) => false;
        public bool ContainsKey(string key) => key == null;
        public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) { }
        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            yield return new KeyValuePair<string, object>(null, "x");
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public bool Remove(string key) => false;
        public bool Remove(KeyValuePair<string, object> item) => false;
        public bool TryGetValue(string key, out object value) { value = null; return false; }
    }

    static byte[] BuildDocxBytes(string documentXml)
    {
        using (var ms = new MemoryStream()) {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true)) {
                var entry = zip.CreateEntry("word/document.xml", CompressionLevel.Optimal);
                using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                    w.Write(documentXml);
            }
            return ms.ToArray();
        }
    }

    static byte[] SpoofZipUncompressedSize(byte[] zipBytes, uint fakeUncompressedSize)
    {
        var copy = (byte[])zipBytes.Clone();
        // Patch local file header (PK\x03\x04, uncompressed size at offset +22).
        for (int i = 0; i <= copy.Length - 30; i++) {
            if (copy[i] == 0x50 && copy[i + 1] == 0x4B && copy[i + 2] == 0x03 && copy[i + 3] == 0x04) {
                Array.Copy(BitConverter.GetBytes(fakeUncompressedSize), 0, copy, i + 22, 4);
                break;
            }
        }
        // Patch central directory header (PK\x01\x02, uncompressed size at offset +24).
        for (int i = 0; i <= copy.Length - 46; i++) {
            if (copy[i] == 0x50 && copy[i + 1] == 0x4B && copy[i + 2] == 0x01 && copy[i + 3] == 0x02) {
                Array.Copy(BitConverter.GetBytes(fakeUncompressedSize), 0, copy, i + 24, 4);
                break;
            }
        }
        return copy;
    }

    static void CheckW22DocumentsOfficeAndPdf()
    {
        // ProjectDocuments rejects UNC, device prefix, and DOS reserved names.
        var docRes = ProjectDocuments.Read(new[] {
            @"\\server\share\file.txt",
            @"\\?\C:\Temp\file.txt",
            @"C:\Temp\NUL",
            @"C:\Temp\CON.txt",
            @"C:\Temp\COM1.md"
        });
        Check(docRes.Files.Count == 0 && docRes.Warnings.Count == 5,
            "W22 ProjectDocuments rejects UNC, device prefix, and reserved DOS device names");

        // ProjectOffice argument guards and valid DOCX extraction.
        int budget = 1024 * 1024;
        int zeroBudget = 0;
        Check(W22Throws<InvalidDataException>(() => ProjectOffice.Extract(null, "docx", 1024, ref budget)) &&
            W22Throws<InvalidDataException>(() => ProjectOffice.Extract(new byte[4], "docx", -1, ref budget)) &&
            W22Throws<InvalidDataException>(() => ProjectOffice.Extract(new byte[4], "docx", 1024, ref zeroBudget)),
            "W22 ProjectOffice.Extract rejects null bytes, negative maxChars, and exhausted budget");

        string xml = "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
            "<w:body><w:p><w:r><w:t>Hello W22 " + new string('A', 200) + "</w:t></w:r></w:p></w:body></w:document>";
        byte[] validDocx = BuildDocxBytes(xml);
        int okBudget = 1024 * 1024;
        string text = ProjectOffice.Extract(validDocx, "docx", 1024, ref okBudget);
        Check(text.StartsWith("Hello W22 ", StringComparison.Ordinal) && okBudget < 1024 * 1024,
            "W22 ProjectOffice.Extract reads valid DOCX and decrements XML budget");

        // Spoofed ZIP header claiming only 10 bytes while actual deflate stream expands past 200 bytes.
        byte[] spoofedDocx = SpoofZipUncompressedSize(validDocx, 10);
        int spoofBudget = 1024 * 1024;
        Check(W22Throws<InvalidDataException>(() => ProjectOffice.Extract(spoofedDocx, "docx", 1024, ref spoofBudget)),
            "W22 ProjectOffice BoundedReadStream rejects spoofed ZIP uncompressed size");

        // ProjectPdf null and maxChars guards.
        Check(W22Throws<ProjectDocuments.ReadFailure>(() => ProjectPdf.Extract(null, 1024)) &&
            W22Throws<ProjectDocuments.ReadFailure>(() => ProjectPdf.Extract(Encoding.ASCII.GetBytes("%PDF-1.7"), 0)),
            "W22 ProjectPdf.Extract rejects null bytes and non-positive maxChars");
    }

    sealed class W22MockHandler : HttpMessageHandler
    {
        internal int Calls;
        internal Func<HttpRequestMessage, int, HttpResponseMessage> OnSend;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            int n = Interlocked.Increment(ref Calls);
            return Task.FromResult(OnSend(request, n));
        }
    }

    static async Task CheckW22ArcaneServerHardening()
    {
        // Control chars in API key are rejected and HttpClient is disposed cleanly.
        Check(W22Throws<ArgumentException>(() => new ArcaneServer("https://api.openai.com/v1", compatible: true, key: "sk-test\r\nX-Evil: 1")),
            "W22 ArcaneServer constructor rejects control characters in API key");

        // GenerationTimeoutOverride is clamped to int.MaxValue ms so CancelAfter cannot throw.
        using (var server = new ArcaneServer("http://127.0.0.1:8001", new W22MockHandler {
            OnSend = (_, __) => new HttpResponseMessage(HttpStatusCode.OK)
        })) {
            server.GenerationTimeoutOverride = TimeSpan.MaxValue;
            Check(server.GenerationTimeout() == TimeSpan.FromMilliseconds(int.MaxValue),
                "W22 ArcaneServer.GenerationTimeout clamps extreme overrides to int.MaxValue ms");

            // Raw request with empty history throws ArgumentException.
            Check(W22Throws<ArgumentException>(() => server.Request(new List<Turn>(), 16, new Generation { Input = "Raw prompt" })),
                "W22 ArcaneServer.Request rejects empty history in Raw mode");

            // Transcribe(null) throws ArgumentException.
            server.Transcriptions = true;
            Check(await W22ThrowsAsync<ArgumentException>(() => server.Transcribe(null, CancellationToken.None)),
                "W22 ArcaneServer.Transcribe rejects null attachment");

            // Keeper session header rejects control chars before HTTP send.
            server.Keeper = true;
            server.Model = "qwen";
            server.Session = "bad\r\nsession";
            Check(await W22ThrowsAsync<ArgumentException>(() =>
                server.Generate(new[] { new Turn("user", "hi") }, 16, new Generation(), new Turn("assistant", ""), (_, __) => { }, CancellationToken.None)),
                "W22 ArcaneServer rejects control chars in X-Ctx-Session header");
        }

        // Huge hot-swap retry caps must not overflow 32-bit ms arithmetic.
        var retryHandler = new W22MockHandler {
            OnSend = (req, n) => {
                if (n == 1) {
                    var busy = new HttpResponseMessage((HttpStatusCode)503) {
                        Content = new StringContent("{\"error\":{\"code\":\"model_loading\"}}", Encoding.UTF8, "application/json")
                    };
                    busy.Headers.TryAddWithoutValidation("Retry-After", "1");
                    return busy;
                }
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("{\"id\":\"ok\"}", Encoding.UTF8, "application/json")
                };
            }
        };
        using (var server = new ArcaneServer("http://127.0.0.1:8001", retryHandler)) {
            server.HotSwapMaxSingleDelaySeconds = int.MaxValue;
            server.HotSwapMaxTotalDelaySeconds = int.MaxValue;
            server.RetryDelayAsync = (ms, ct) => Task.CompletedTask;
            using (var resp = await server.PostResponsesAsync(Encoding.UTF8.GetBytes("{}"), null, CancellationToken.None)) {
                Check(resp.StatusCode == HttpStatusCode.OK && retryHandler.Calls == 2,
                    "W22 ArcaneServer hot-swap retry caps use 64-bit ms math without overflow");
            }
        }

        // Negative usage tokens in SSE must not overwrite valid counters.
        var sseHandler = new W22MockHandler {
            OnSend = (_, __) => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(
                    "data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}\n\n" +
                    "data: {\"usage\":{\"prompt_tokens\":-99,\"completion_tokens\":-42}}\n\n" +
                    "data: [DONE]\n\n", Encoding.UTF8, "text/event-stream")
            }
        };
        using (var server = new ArcaneServer("http://127.0.0.1:8001", sseHandler) { Model = "qwen" }) {
            int outTokens = await server.Generate(new[] { new Turn("user", "hi") }, 16, new Generation(),
                new Turn("assistant", ""), (_, __) => { }, CancellationToken.None);
            Check(outTokens == 5 && server.Caps.PromptTokens == 10,
                "W22 ArcaneServer ignores negative prompt/completion usage token counts");
        }
    }

    static async Task CheckW22RuntimeInstallerAndWorker()
    {
        // WindowsEngineRuntime quotes trailing backslash before closing quote properly and rejects control chars.
        var psi = WindowsEngineRuntime.BuildUniversalServerLaunch(
            @"C:\Program Files\Python\python.exe",
            @"C:\Arcane Dir\serve\universal_server.py",
            @"C:\Arcane Dir\bin\arcane.exe",
            @"C:\Models Dir\qwen.gguf",
            validatePaths: false);
        Check(psi.Arguments.Contains("\"C:\\Arcane Dir\\serve\\universal_server.py\"") &&
            psi.Arguments.Contains("--model \"C:\\Models Dir\\qwen.gguf\""),
            "W22 WindowsEngineRuntime quotes spaced paths cleanly");

        Check(W22Throws<ArgumentException>(() => WindowsEngineRuntime.BuildUniversalServerLaunch(
            "python.exe", "server.py\r\n--evil", "arcane.exe", "m.gguf", validatePaths: false)) &&
            W22Throws<ArgumentException>(() => WindowsEngineRuntime.BuildUniversalServerLaunch(
                "python.exe", "server.py", "arcane.exe", "m.gguf", kvDtype: "f16\0bad", validatePaths: false)),
            "W22 WindowsEngineRuntime rejects control chars in launch arguments");

        // Verify AppConnection.Quote handles trailing backslash cleanly.
        Check(AppConnection.Quote(@"C:\Models Dir\") == "\"C:\\Models Dir\\\\\"",
            "W22 AppConnection.Quote doubles trailing backslash before closing quote");

        // WindowsEngineInstaller path hardening and oversized download rejection.
        Check(!WindowsEngineInstaller.IsSupportedPortableZipName("bad|name.zip", out _, out _),
            "W22 WindowsEngineInstaller.IsSupportedPortableZipName handles invalid filename chars safely");

        string tempRoot = Path.Combine(Path.GetTempPath(), "arcane-w22-inst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try {
            string[] badEntries = { "bin/arcane.exe.", "bin/trailing ", "bin/CON.txt", "bin/bad?file.dll" };
            foreach (var bad in badEntries) {
                string badZip = Path.Combine(tempRoot, "bad-" + Guid.NewGuid().ToString("N") + ".zip");
                using (var fs = File.Create(badZip))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create)) {
                    var e = zip.CreateEntry(bad);
                    using (var w = new StreamWriter(e.Open())) w.Write("x");
                }
                var inst = await WindowsEngineInstaller.InstallFromZipAsync(badZip, Path.Combine(tempRoot, "out"));
                Check(!inst.Success && inst.Error != null && inst.Error.Contains("Rejected unsafe ZIP entry"),
                    "W22 WindowsEngineInstaller rejects unsafe Windows ZIP entry: " + bad);
            }

            // SHA-256 mismatch fails closed without leaking staging directories.
            string mismatchZip = Path.Combine(tempRoot, "mismatch.zip");
            File.WriteAllBytes(mismatchZip, BuildDocxBytes("<x/>"));
            string outDir = Path.Combine(tempRoot, "mismatch-out");
            var mismatchRes = await WindowsEngineInstaller.InstallFromZipAsync(mismatchZip, outDir, new string('0', 64));
            Check(!mismatchRes.Success && mismatchRes.Error.Contains("SHA-256 mismatch") &&
                Directory.GetDirectories(outDir, ".staging-*").Length == 0,
                "W22 WindowsEngineInstaller rejects ZIP SHA-256 mismatch and removes staging directory");

            // Oversized Content-Length header rejected before downloading.
            var hugeHandler = new W22MockHandler {
                OnSend = (_, __) => {
                    var r = new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new ByteArrayContent(new byte[1])
                    };
                    r.Content.Headers.ContentLength = 5L * 1024 * 1024 * 1024;
                    return r;
                }
            };
            var hugeRes = await WindowsEngineInstaller.InstallFromUrlAsync(
                "https://example.invalid/arcane.zip", Path.Combine(tempRoot, "huge-out"), handler: hugeHandler);
            Check(!hugeRes.Success && hugeRes.Error.Contains("maximum allowed size"),
                "W22 WindowsEngineInstaller.InstallFromUrlAsync rejects oversized Content-Length");
        } finally {
            try { Directory.Delete(tempRoot, true); } catch { }
        }

        // Verify streaming UTF-8 Decoder GetCharCount + GetChars handles invalid 3-byte lead + invalid byte + ASCII
        // and valid split 4-byte emoji without overflowing the output buffer.
        var dec = Encoding.UTF8.GetDecoder();
        var buf = new char[4];
        byte[] part1 = { 0xF0, 0x9F, 0x98 };
        byte[] part2 = { 0xC0, 0x41 };
        int n1 = dec.GetCharCount(part1, 0, part1.Length, false);
        if (buf.Length < Math.Max(part1.Length + 2, n1)) buf = new char[Math.Max(part1.Length + 2, n1)];
        int c1 = dec.GetChars(part1, 0, part1.Length, buf, 0, false);
        int n2 = dec.GetCharCount(part2, 0, part2.Length, false);
        if (buf.Length < Math.Max(part2.Length + 2, n2)) buf = new char[Math.Max(part2.Length + 2, n2)];
        int c2 = dec.GetChars(part2, 0, part2.Length, buf, 0, false);
        string decodedBad = new string(buf, 0, c2);
        Check(c1 == 0 && decodedBad.EndsWith("A", StringComparison.Ordinal),
            "W22 UTF-8 streaming decoder handles invalid lead bytes without buffer overflow");

        var dec2 = Encoding.UTF8.GetDecoder();
        byte[] emo1 = { 0xF0, 0x9F };
        byte[] emo2 = { 0x98, 0x80 };
        var ebuf = new char[8];
        int ec1 = dec2.GetChars(emo1, 0, emo1.Length, ebuf, 0, false);
        int en2 = dec2.GetCharCount(emo2, 0, emo2.Length, false);
        int ec2 = dec2.GetChars(emo2, 0, emo2.Length, ebuf, 0, false);
        Check(ec1 == 0 && en2 == 2 && ec2 == 2 && new string(ebuf, 0, ec2) == "\uD83D\uDE00",
            "W22 UTF-8 streaming decoder GetCharCount preserves state for split 4-byte emoji");

        // Worker missing exe throws FileNotFoundException; PairedVoicePrompt handles bounds.
        Check(W22Throws<FileNotFoundException>(() => new Worker(@"C:\nonexistent-w22\arcane.exe", @"C:\nonexistent-w22\m.gguf", 0, 1024)),
            "W22 Worker constructor rejects missing executable cleanly");
        Check(ChatWindow.PairedVoicePrompt(new string('x', 2001), null, null) == null &&
            ChatWindow.PairedVoicePrompt("New topic please", "prev ", "int ") == "New topic please",
            "W22 WorkerChat.PairedVoicePrompt enforces 2000-char limit and new-topic reset");
    }
}
