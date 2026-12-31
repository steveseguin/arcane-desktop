using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class SseNoTrailingBlankLineApp : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var input = Json.Read(await request.Content.ReadAsStringAsync());
            var method = Json.Str(input, "method");
            if (method == "notifications/initialized") return new HttpResponseMessage(HttpStatusCode.Accepted);
            object result;
            if (method == "initialize") result = new { protocolVersion = "2025-06-18", capabilities = new { tools = new { } } };
            else if (method == "tools/list") result = new { tools = new[] { new { name = "ping", description = "Ping", inputSchema = new { type = "object" } } } };
            else throw new Exception("Unexpected RPC " + method);
            string json = Json.Write(new { jsonrpc = "2.0", id = Json.Get(input, "id"), result });
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Content = method == "tools/list"
                ? new StringContent("data: " + json + "\n", Encoding.UTF8, "text/event-stream")
                : new StringContent(json, Encoding.UTF8, "application/json");
            return response;
        }
    }

    static async Task CheckCoreReliability(bool reportAllFailures = false)
    {
        var failures = new List<string>();
        async Task RunCase(string name, Func<Task> body)
        {
            try { await body(); }
            catch (Exception ex) {
                if (!reportAllFailures) throw;
                failures.Add(name + ": " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine("FAIL " + name + " -> " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // 1. SavedChats V4 early-turn RepairMode round-trip
        await RunCase("HistoryV4EarlyPending", () => {
            var dir = Directory.CreateDirectory(Path.GetFullPath("build/rel-hist-" + Guid.NewGuid().ToString("N"))).FullName;
            try {
                var path = Path.Combine(dir, "history.bin");
                var store = new SavedChats(path);
                var chat = new List<Turn> {
                    new Turn("user", "Fix") { RepairMode = ChatWindow.FixPage },
                    new Turn("assistant", "<html/>") { RepairMode = ChatWindow.FixPage }
                };
                store.Save(new[] { chat });
                var loaded = new SavedChats(path).Load();
                Check(loaded.Count == 1 && loaded[0].Count == 2,
                    "SavedChats round-trips early-turn RepairMode without corrupting V4 history");
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            return Task.CompletedTask;
        });

        // 2. ProjectOffice chartsheet, extLst trailing <f>/<v>, <rPh> phonetic runs, <col>, <w:vanish w:val="0"/>
        await RunCase("ProjectOfficeHardening", () => {
            var dir = Directory.CreateDirectory(Path.GetFullPath("build/rel-office-" + Guid.NewGuid().ToString("N"))).FullName;
            string Pack(string name, params string[] parts) {
                var file = Path.Combine(dir, name);
                using (var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create)) {
                    for (int i = 0; i < parts.Length; i += 2)
                        using (var w = new StreamWriter(zip.CreateEntry(parts[i]).Open())) w.Write(parts[i + 1]);
                }
                return file;
            }
            const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            try {
                string chartBook = Pack("chart.xlsx",
                    "xl/workbook.xml", "<workbook xmlns:r='" + rel + "'><sheets><sheet name='Data' r:id='a'/><sheet name='Chart1' r:id='b'/></sheets></workbook>",
                    "xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='a' Target='worksheets/sheet1.xml'/><Relationship Id='b' Target='chartsheets/sheet1.xml'/></Relationships>",
                    "xl/worksheets/sheet1.xml", "<worksheet><sheetData><row><c r='A1' t='inlineStr'><is><t>Northland</t></is></c></row></sheetData></worksheet>",
                    "xl/chartsheets/sheet1.xml", "<chartsheet/>");
                int budget = 1024 * 1024;
                string chartText = ProjectOffice.Extract(File.ReadAllBytes(chartBook), "xlsx", ProjectDocuments.MaxChars, ref budget);
                Check(chartText.Contains("A1=Northland"), "XLSX skips chart sheets instead of failing the workbook");

                string extBook = Pack("extlst.xlsx",
                    "xl/workbook.xml", "<workbook xmlns:r='" + rel + "'><sheets><sheet name='S1' r:id='a'/></sheets></workbook>",
                    "xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='a' Target='worksheets/sheet1.xml'/></Relationships>",
                    "xl/sharedStrings.xml", "<sst><si><t>東京</t><rPh sb='0' eb='2'><t>トウキョウ</t></rPh></si></sst>",
                    "xl/worksheets/sheet1.xml", "<worksheet xmlns:x14='urn:x14' xmlns:xm='urn:xm'><sheetData><row><c r='A1' t='s'><v>0</v></c><c r='B1' s='1'/></row></sheetData><extLst><ext><x14:sparkline><xm:f>S1!A1:A1</xm:f><v>9</v></x14:sparkline></ext></extLst></worksheet>");
                budget = 1024 * 1024;
                string extText = ProjectOffice.Extract(File.ReadAllBytes(extBook), "xlsx", ProjectDocuments.MaxChars, ref budget);
                Check(extText.Contains("A1=東京") && !extText.Contains("トウキョウ") && !extText.Contains("no cached formula"),
                    "XLSX ignores extLst elements after sheetData and skips rPh phonetic guides");

                string badCol = Pack("badcol.xlsx",
                    "xl/workbook.xml", "<workbook xmlns:r='" + rel + "'><sheets><sheet name='S1' r:id='a'/></sheets></workbook>",
                    "xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='a' Target='worksheets/sheet1.xml'/></Relationships>",
                    "xl/worksheets/sheet1.xml", "<worksheet><cols><col hidden='1'/></cols><sheetData/></worksheet>");
                budget = 1024 * 1024;
                bool badColInvalidData = false;
                try { ProjectOffice.Extract(File.ReadAllBytes(badCol), "xlsx", ProjectDocuments.MaxChars, ref budget); }
                catch (InvalidDataException) { badColInvalidData = true; }
                Check(badColInvalidData, "malformed XLSX col attributes throw InvalidDataException");

                string docx = Pack("vanish.docx", "word/document.xml",
                    "<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body><w:p>" +
                    "<w:r><w:rPr><w:vanish w:val='0'/></w:rPr><w:t>Visible</w:t></w:r>" +
                    "<w:r><w:rPr><w:vanish/></w:rPr><w:t>Secret</w:t><w:tab/></w:r>" +
                    "<w:r><w:t>End</w:t></w:r></w:p></w:body></w:document>");
                budget = 1024 * 1024;
                string docText = ProjectOffice.Extract(File.ReadAllBytes(docx), "docx", ProjectDocuments.MaxChars, ref budget);
                Check(docText == "VisibleEnd", "DOCX preserves vanish val=0 text and omits tabs from hidden runs");
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            return Task.CompletedTask;
        });

        // 3. ProjectDocuments shared-write read & UTF-32 BE BOM
        await RunCase("ProjectDocumentsOpenAndUtf32Be", () => {
            var dir = Directory.CreateDirectory(Path.GetFullPath("build/rel-docs-" + Guid.NewGuid().ToString("N"))).FullName;
            try {
                string openPath = Path.Combine(dir, "open.txt");
                File.WriteAllText(openPath, "held open by editor", Encoding.UTF8);
                using (new FileStream(openPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
                    var res = ProjectDocuments.Read(new[] { openPath });
                    Check(res.Files.Count == 1 && res.Files[0].Text == "held open by editor" && res.Warnings.Count == 0,
                        "ProjectDocuments reads files currently open for write with FileShare.Read");
                }
                string utf32be = Path.Combine(dir, "wide-be.txt");
                File.WriteAllText(utf32be, "Café 42", new UTF32Encoding(true, true));
                var resBe = ProjectDocuments.Read(new[] { utf32be });
                Check(resBe.Files.Count == 1 && resBe.Files[0].Text == "Café 42",
                    "ProjectDocuments decodes UTF-32 BE files with BOM");
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            return Task.CompletedTask;
        });

        // 4. LocalApi non-ASCII multipart filename + case-insensitive Content-Type/boundary
        await RunCase("LocalApiMultipartAndMediaType", async () => {
            var chat = FreshWindow();
            try {
                using (var api = new LocalApi(new ServiceOptions { Port = FreePort() }, chat.speech, (job, ct) => { job.Answer = "ok"; }))
                using (var client = Browser(api)) {
                    api.Selected = new BrowserModel("test-model", "qwen3", new Features { Context = 4096 });
                    using (var req = new HttpRequestMessage(HttpMethod.Post, "v1/chat/completions")) {
                        req.Content = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}]}"));
                        req.Content.Headers.TryAddWithoutValidation("Content-Type", "Application/JSON");
                        using (var resp = await client.SendAsync(req)) {
                            Check(resp.StatusCode == HttpStatusCode.OK, "LocalApi accepts case-insensitive Application/JSON media type");
                        }
                    }
                    using (var req = new HttpRequestMessage(HttpMethod.Post, "v1/audio/transcriptions")) {
                        var body = Encoding.UTF8.GetBytes(
                            "--abc\r\nContent-Disposition: form-data; name=\"file\"; filename=\"café.wav\"\r\nContent-Type: audio/wav\r\n\r\nRIFF\0\0\0\0WAVE\r\n--abc--\r\n");
                        req.Content = new ByteArrayContent(body);
                        req.Content.Headers.TryAddWithoutValidation("Content-Type", "Multipart/Form-Data; BOUNDARY=abc");
                        using (var resp = await client.SendAsync(req)) {
                            string err = await resp.Content.ReadAsStringAsync();
                            Check(resp.StatusCode != HttpStatusCode.UnsupportedMediaType &&
                                  resp.StatusCode != HttpStatusCode.BadRequest,
                                "LocalApi parses case-insensitive Multipart/Form-Data boundary and non-ASCII UTF-8 filename (" + (int)resp.StatusCode + ": " + err + ")");
                        }
                    }
                }
            } finally { chat.Window.Close(); }
        });

        // 5. FleetBridge watcher GC/unregister, post-dispose StartWatching, FleetWork NaN/Inf, FleetConfig bad path
        await RunCase("FleetBridgeLifecycleAndParsing", () => {
            var dir = Directory.CreateDirectory(Path.GetFullPath("build/rel-fleet-" + Guid.NewGuid().ToString("N"))).FullName;
            try {
                using (var bridge = new FleetBridge(dir)) {
                    WeakReference MakeAndDispose() {
                        var w = bridge.StartWatching(_ => { });
                        var wr = new WeakReference(w);
                        w.Dispose();
                        return wr;
                    }
                    var weak = MakeAndDispose();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    Check(!weak.IsAlive, "disposed FleetBridge watcher is unregistered and collectable");
                }
                var dead = new FleetBridge(dir);
                dead.Dispose();
                bool threwDisposed = false;
                try { dead.StartWatching(_ => { }); }
                catch (ObjectDisposedException) { threwDisposed = true; }
                Check(threwDisposed, "disposed FleetBridge rejects StartWatching with ObjectDisposedException");

                Check(FleetWork.Parse(new Dictionary<string, object> { ["ttlSec"] = double.NaN }) == null &&
                      FleetWork.Parse(new Dictionary<string, object> { ["updatedAt"] = double.PositiveInfinity }) == null,
                    "FleetWork.Parse rejects NaN and Infinity");

                File.WriteAllText(Path.Combine(dir, "fleet.env"), "NINJA_STATE_DIR=C:\\bad|dir\n");
                Check(FleetConfig.Load(dir) == null, "FleetConfig.Load ignores invalid NINJA_STATE_DIR path characters");
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            return Task.CompletedTask;
        });

        // 6. McpAdapter CRLF blank line + EOF without newline + McpTools.Validate non-object ArgumentException
        await RunCase("McpAdapterAndToolsValidation", () => {
            var sw = new StringWriter();
            new McpAdapter("unused", sw).Run(new StringReader("\r\n{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\r\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}"));
            var lines = sw.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Check(lines.Length == 2 &&
                  Equals(Json.Get(Json.Read(lines[0]), "id"), 1) && Json.Get(Json.Read(lines[0]), "error") == null &&
                  Equals(Json.Get(Json.Read(lines[1]), "id"), 2) && Json.Get(Json.Read(lines[1]), "error") == null,
                "McpAdapter ignores blank CRLF lines and flushes trailing EOF frame without newline");

            bool argEx = false;
            try { McpTools.Validate("arcane_get_status", new object[0]); }
            catch (ArgumentException) { argEx = true; }
            Check(argEx, "McpTools.Validate throws ArgumentException on non-object arguments");
            return Task.CompletedTask;
        });

        // 7. AppConnection SSE final event without trailing blank line before EOF
        await RunCase("AppConnectionSseEofFlush", async () => {
            var profile = AppProfile.Parse("SseTest", "https://example.test/mcp");
            using (var conn = new AppConnection(profile, new SseNoTrailingBlankLineApp())) {
                await conn.Discover(CancellationToken.None);
                Check(conn.Tools.ContainsKey("ping"), "AppConnection flushes final SSE event on EOF without trailing blank line");
            }
        });

        // 8. DesktopServices.ExpireIdle releases speech.Base and speech.BaseEn
        await RunCase("ExpireIdleBaseWhisper", () => {
            var chat = FreshWindow();
            try {
                var procField = typeof(SpeechPack).GetField("process", BindingFlags.Instance | BindingFlags.NonPublic);
                var lastField = typeof(SpeechPack).GetField("last", BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var pack in new[] { chat.speech.Base, chat.speech.BaseEn }) {
                    procField.SetValue(pack, new Process());
                    lastField.SetValue(pack, DateTime.UtcNow.AddHours(-2));
                }
                chat.ExpireIdle(DateTime.UtcNow);
                Check(!chat.speech.Base.Loaded && !chat.speech.BaseEn.Loaded,
                    "ExpireIdle releases whisper-base and whisper-base.en workers");
            } finally { chat.Window.Close(); }
            return Task.CompletedTask;
        });

        // 9. ObservationPipe RemoveTree cleans read-only files in browserTemp
        await RunCase("ObservationPipeReadOnlyTemp", async () => {
            var roPipe = new ObservationPipe(typeof(ObservationPipeTests).Assembly.Location,
                new[] { "--observation-pipe-child", "a b \"quoted\"\\", "", "", "--browser" });
            string roTemp = await roPipe.ExchangeAsync("\"readonly\"", CancellationToken.None);
            await roPipe.CloseAsync();
            Check(!Directory.Exists(roTemp), "ObservationPipe CloseAsync deletes read-only browser temp files");
        });

        // 10. Generation.Validate clears stale Tools/Schema and wraps deep ToolText recursion limit
        await RunCase("GenerationValidateStaleAndDeep", () => {
            var toolCaps = new Features { Tools = true, Json = true };
            var g = new Generation {
                Format = "JSON schema",
                SchemaText = "{\"type\":\"object\"}"
            };
            g.Validate(toolCaps);
            var clearedSchema = g.Copy();
            clearedSchema.Format = "Text";
            clearedSchema.Validate(toolCaps);
            Check(clearedSchema.Schema == null, "Generation.Validate clears stale Schema when Format returns to Text");

            var gt = new Generation { ToolText = "[{\"type\":\"function\",\"function\":{\"name\":\"ping\"}}]" };
            gt.Validate(toolCaps);
            var clearedTools = gt.Copy();
            clearedTools.ToolText = "";
            clearedTools.Validate(toolCaps);
            Check(clearedTools.Tools == null, "Generation.Validate clears stale Tools when ToolText is emptied");

            bool deepArgEx = false;
            try { new Generation { ToolText = new string('[', 50) + new string(']', 50) }.Validate(toolCaps); }
            catch (ArgumentException) { deepArgEx = true; }
            Check(deepArgEx, "Generation.Validate wraps deep ToolText recursion failure in ArgumentException");
            return Task.CompletedTask;
        });

        // 11. ChatWindow.SaveNote missing parent dir + PrivateFile.Write concurrent safety
        await RunCase("MemorySaveNoteAndPrivateFileConcurrency", () => {
            var dir = Path.GetFullPath("build/rel-mem-" + Guid.NewGuid().ToString("N"));
            try {
                var prefs = new Preferences(Path.Combine(dir, "missing-sub", "settings.txt"), @"Software\ArcaneNoInstallTest");
                var win = new ChatWindow(prefs);
                try {
                    win.SaveNote("*", "");
                    Check(true, "SaveNote clearing empty memory succeeds when parent directory does not exist");
                } finally { win.Window.Close(); }

                Directory.CreateDirectory(dir);
                bool allOk = true;
                for (int i = 0; i < 20; i++) {
                    string target = Path.Combine(dir, "concurrent-" + i + ".dat");
                    using (var barrier = new Barrier(2)) {
                        var t1 = Task.Run(() => { barrier.SignalAndWait(); PrivateFile.Write(target, new { worker = 1, i }); });
                        var t2 = Task.Run(() => { barrier.SignalAndWait(); PrivateFile.Write(target, new { worker = 2, i }); });
                        Task.WaitAll(t1, t2);
                    }
                    var readBack = PrivateFile.Read(target);
                    allOk &= readBack.ContainsKey("worker");
                }
                Check(allOk, "concurrent PrivateFile.Write completes cleanly across 20 barrier-synchronized races");
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            return Task.CompletedTask;
        });

        // 12. Worker empty Raw prompt ArgumentException + partial UTF-8 decoder flush on @@DONE
        await RunCase("WorkerEmptyPromptAndPartialUtf8Flush", async () => {
            string exe = typeof(Smoke).Assembly.Location;
            string partialModel = Path.GetFullPath("build/rel-" + Guid.NewGuid().ToString("N") + ".partial-utf8-fixture.gguf");
            File.WriteAllBytes(partialModel, new byte[] { 0 });
            try {
                using (var worker = new Worker(exe, partialModel, 0, 512, null)) {
                    await Task.Run(worker.Load);
                    bool rawArgEx = false;
                    try {
                        worker.Generate(new[] { new Turn("user", "") }, 8, _ => { }, new Generation { Input = "Raw prompt" });
                    } catch (ArgumentException) { rawArgEx = true; }
                    Check(rawArgEx, "Worker.Generate rejects empty Raw prompt encoding with ArgumentException");

                    var output = new StringBuilder();
                    int n = worker.Generate(new[] { new Turn("user", "hello") }, 8, s => output.Append(s));
                    Check(n == 1 && output.ToString() == "\uFFFD",
                        "Worker.Generate flushes incomplete UTF-8 sequence at @@DONE");
                }
            } finally { File.Delete(partialModel); }
        });

        if (failures.Count > 0)
            throw new Exception(failures.Count + " core reliability checks failed:\n - " + string.Join("\n - ", failures));
    }
}
