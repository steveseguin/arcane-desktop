using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static async Task CheckTrackW23Backend()
    {
        await CheckW23ModelBundleFetcherAndScanner();
        CheckW23LocalModelCacheScanner();
        CheckW23SupportBundleExporter();
        CheckW23ModelSecurityPreflight();
        CheckW23ZeroDupAndCodingAgent();
        await CheckW23AppConnectionAndProfiles();
        await CheckW23OmniAndProtocol();
        CheckW23HistoryMemoryAndWebEdits();
    }

    sealed class W23MockHttpHandler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler;
        internal W23MockHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            this.handler = handler;
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return handler(request, cancellationToken);
        }
    }

    sealed class W23FakeRealtimeTransport : IRealtimeTransport
    {
        internal WebSocketState CurrentState = WebSocketState.Open;
        internal bool FailSend;
        readonly TaskCompletionSource<RealtimeTransportFrame> holdTcs = new TaskCompletionSource<RealtimeTransportFrame>();
        readonly Queue<RealtimeTransportFrame> incoming = new Queue<RealtimeTransportFrame>();
        internal W23FakeRealtimeTransport(params RealtimeTransportFrame[] frames)
        {
            foreach (var f in frames) incoming.Enqueue(f);
        }
        public WebSocketState State => CurrentState;
        public Task ConnectAsync(Uri uri, IDictionary<string, string> headers, CancellationToken cancellationToken)
        {
            CurrentState = WebSocketState.Open;
            return Task.CompletedTask;
        }
        public Task SendTextAsync(string payload, CancellationToken cancellationToken)
        {
            if (FailSend) throw new IOException("simulated send failure");
            return Task.CompletedTask;
        }
        public Task<RealtimeTransportFrame> ReceiveAsync(CancellationToken cancellationToken)
        {
            if (incoming.Count > 0) return Task.FromResult(incoming.Dequeue());
            cancellationToken.Register(() => holdTcs.TrySetCanceled(cancellationToken));
            return holdTcs.Task;
        }
        public Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription, CancellationToken cancellationToken)
        {
            CurrentState = WebSocketState.Closed;
            holdTcs.TrySetResult(RealtimeTransportFrame.FromClose(closeStatus, statusDescription));
            return Task.CompletedTask;
        }
        public void Abort()
        {
            CurrentState = WebSocketState.Aborted;
            holdTcs.TrySetCanceled();
        }
        public void Dispose()
        {
            CurrentState = WebSocketState.Closed;
            holdTcs.TrySetCanceled();
        }
    }

    static bool W23TryCreateJunction(string linkPath, string targetDir)
    {
        try {
            var psi = new ProcessStartInfo {
                FileName = "cmd.exe",
                Arguments = "/c mklink /J \"" + linkPath + "\" \"" + targetDir + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi)) {
                if (proc == null) return false;
                proc.WaitForExit(5000);
                return proc.ExitCode == 0 && Directory.Exists(linkPath);
            }
        } catch {
            return false;
        }
    }

    static void W23DeleteJunctionSafe(string linkPath)
    {
        try {
            if (Directory.Exists(linkPath))
                Directory.Delete(linkPath, false);
        } catch { }
    }

    static string W23Sha256(byte[] data)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
    }

    static async Task CheckW23ModelBundleFetcherAndScanner()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-mbf-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "arcane-w23-mbf-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        Directory.CreateDirectory(outside);
        try {
            // 1. HTTPS -> HTTP loopback downgrade redirect rejected.
            byte[] payload = Encoding.UTF8.GetBytes("GGUF-W23-TEST");
            string sha = W23Sha256(payload);
            var preset = new Catalog(
                id: "w23-bundle",
                name: "W23 Bundle",
                file: "w23.gguf",
                source: "org/repo",
                size: payload.Length,
                hash: sha,
                tier: Catalog.Tier1,
                arch: "qwen4exp",
                quant: "Q4_K_M",
                minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
                minVramGiB: 4, fullVramGiB: 4, minHostRamGiB: 4,
                recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 4096,
                supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "test",
                bundleFiles: new[] {
                    new CatalogArtifact("w23.gguf", "org/repo", "rev1", "", "", payload.Length, sha, "main", true)
                });

            var downgradeHandler = new W23MockHttpHandler((req, _) => {
                var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                    RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:9999/downgraded"),
                    Content = new ByteArrayContent(payload)
                };
                resp.Content.Headers.ContentLength = payload.Length;
                resp.Headers.TryAddWithoutValidation("X-Linked-ETag", "\"" + sha + "\"");
                return Task.FromResult(resp);
            });
            var downRes = await ModelBundleFetcher.FetchBundleAsync(preset, Path.Combine(tmp, "down"), new ModelBundleFetchOptions {
                BaseOrigin = "https://huggingface.co",
                HttpHandler = downgradeHandler,
                AvailableFreeBytesOverride = 100L * 1024 * 1024 * 1024
            });
            Check(!downRes.Success && downRes.Error != null && downRes.Error.Contains("insecure non-HTTPS"),
                "W23 ModelBundleFetcher rejects HTTPS->HTTP downgrade even to loopback");

            // 2. Overflow-safe saturating disk preflight math.
            var hugePreset = new Catalog(
                id: "w23-huge",
                name: "W23 Huge",
                file: "huge1.gguf",
                source: "org/repo",
                size: 1,
                hash: "",
                tier: Catalog.Tier1,
                arch: "qwen4exp",
                quant: "Q4_K_M",
                minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
                minVramGiB: 4, fullVramGiB: 4, minHostRamGiB: 4,
                recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 4096,
                supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "test",
                bundleFiles: new[] {
                    new CatalogArtifact("huge1.gguf", "org/repo", "rev1", "", "", long.MaxValue - 10, "", "main", true),
                    new CatalogArtifact("huge2.gguf", "org/repo", "rev1", "", "", long.MaxValue - 10, "", "shard", true)
                });
            var hugeRes = await ModelBundleFetcher.FetchBundleAsync(hugePreset, Path.Combine(tmp, "huge"), new ModelBundleFetchOptions {
                BaseOrigin = "https://huggingface.co",
                HttpHandler = downgradeHandler,
                AvailableFreeBytesOverride = 1024L * 1024 * 1024
            });
            Check(!hugeRes.Success && hugeRes.PreflightStatus == "insufficient_space" &&
                hugeRes.RequiredFreeBytesWithMargin == long.MaxValue,
                "W23 ModelBundleFetcher saturates huge remaining-byte totals without wrapping negative");

            // 3. Reserved DOS device name / ADS / traversal alias rejected.
            var badArt = new Catalog(
                id: "w23-badpath",
                name: "W23 BadPath",
                file: "CON.gguf",
                source: "org/repo",
                size: 10,
                hash: "",
                tier: Catalog.Tier1,
                arch: "qwen4exp",
                quant: "Q4_K_M",
                minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
                minVramGiB: 4, fullVramGiB: 4, minHostRamGiB: 4,
                recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 4096,
                supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "test",
                bundleFiles: new[] {
                    new CatalogArtifact("CON.gguf", "org/repo", "rev1", "", "", 10, "", "main", true)
                });
            Check(W22Throws<InvalidDataException>(() => ModelBundleFetcher.InspectBundleReadiness(badArt, tmp)),
                "W23 ModelBundleFetcher rejects Windows reserved DOS device names in artifact paths");

            var adsArt = new Catalog(
                id: "w23-ads",
                name: "W23 ADS",
                file: "m.gguf:stream",
                source: "org/repo",
                size: 10,
                hash: "",
                tier: Catalog.Tier1,
                arch: "qwen4exp",
                quant: "Q4_K_M",
                minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
                minVramGiB: 4, fullVramGiB: 4, minHostRamGiB: 4,
                recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 4096,
                supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "test",
                bundleFiles: new[] {
                    new CatalogArtifact("m.gguf:stream", "org/repo", "rev1", "", "", 10, "", "main", true)
                });
            Check(W22Throws<InvalidDataException>(() => ModelBundleFetcher.InspectBundleReadiness(adsArt, tmp)),
                "W23 ModelBundleFetcher rejects NTFS ADS colon in artifact paths");

            // 4. Concurrent mismatched file created mid-download is NOT deleted during promotion.
            string raceDir = Path.Combine(tmp, "race");
            Directory.CreateDirectory(raceDir);
            string raceDest = Path.Combine(raceDir, "w23.gguf");
            byte[] userBytes = Encoding.UTF8.GetBytes("USER-OWNED-FILE");
            var raceHandler = new W23MockHttpHandler((req, _) => {
                File.WriteAllBytes(raceDest, userBytes);
                var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                    RequestMessage = req,
                    Content = new ByteArrayContent(payload)
                };
                resp.Content.Headers.ContentLength = payload.Length;
                resp.Headers.TryAddWithoutValidation("X-Linked-ETag", "\"" + sha + "\"");
                return Task.FromResult(resp);
            });
            var raceRes = await ModelBundleFetcher.FetchBundleAsync(preset, raceDir, new ModelBundleFetchOptions {
                BaseOrigin = "https://huggingface.co",
                HttpHandler = raceHandler,
                AvailableFreeBytesOverride = 100L * 1024 * 1024 * 1024
            });
            Check(!raceRes.Success && File.Exists(raceDest) && File.ReadAllBytes(raceDest).SequenceEqual(userBytes),
                "W23 ModelBundleFetcher never deletes a mismatched existing file appearing during download");

            // 5. Content-Range / Content-Length header validation.
            long? expTotal = 100;
            bool resumed;
            string hdrErr;
            var nullContentResp = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = null };
            Check(!ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(nullContentResp, 10, ref expTotal, out resumed, out hdrErr),
                "W23 ValidateResponseLengthAndRangeHeaders rejects HTTP 206 with null Content");

            var badRangeResp = new HttpResponseMessage(HttpStatusCode.PartialContent) {
                Content = new ByteArrayContent(new byte[10])
            };
            badRangeResp.Content.Headers.TryAddWithoutValidation("Content-Range", "bytes 10-100/100");
            expTotal = 100;
            Check(!ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(badRangeResp, 10, ref expTotal, out resumed, out hdrErr),
                "W23 ValidateResponseLengthAndRangeHeaders rejects out-of-range end==total Content-Range");

            var zeroLenOk = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) };
            zeroLenOk.Content.Headers.ContentLength = 0;
            expTotal = null;
            Check(!ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(zeroLenOk, 0, ref expTotal, out resumed, out hdrErr),
                "W23 ValidateResponseLengthAndRangeHeaders rejects HTTP 200 with Content-Length 0");

            // 6. LocalModelScanner skips reparse-point vision/ subdirectory.
            string modelDir = Path.Combine(tmp, "local");
            Directory.CreateDirectory(modelDir);
            WriteMinimalGgufFile(Path.Combine(modelDir, "custom.gguf"), "llama");
            WriteMinimalGgufFile(Path.Combine(outside, "vis.gguf"), "clip");
            string visionJunction = Path.Combine(modelDir, "vision");
            if (W23TryCreateJunction(visionJunction, outside)) {
                try {
                    var scan = LocalModelScanner.ScanLocalModelDirectory(modelDir);
                    Check(scan.Models.Length == 1 && !scan.Models[0].HasVision,
                        "W23 LocalModelScanner skips reparse-point vision directory during companion discovery");
                } finally {
                    W23DeleteJunctionSafe(visionJunction);
                }
            }
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
            try { Directory.Delete(outside, true); } catch { }
        }
    }

    static void CheckW23LocalModelCacheScanner()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-cache-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "arcane-w23-cache-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        Directory.CreateDirectory(outside);
        try {
            // 1. Reserved DOS device name sanitized in ReferencePlan.
            string lmsDir = Path.Combine(tmp, "lms");
            Directory.CreateDirectory(lmsDir);
            WriteMinimalGgufFile(Path.Combine(lmsDir, "CON.gguf"), "llama");
            var scanner = new LocalModelCacheScanner();
            var report = scanner.Scan(new LocalModelCacheScanOptions {
                Roots = new[] { new LocalModelCacheRoot { Source = "lmstudio", Path = lmsDir } },
                ReferenceDirectory = Path.Combine(tmp, "refs")
            });
            var plan = report.ReferencePlan.FirstOrDefault();
            Check(plan != null && !SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(Path.GetFileName(plan.RefPath)),
                "W23 LocalModelCacheScanner avoids Windows reserved DOS device names in ReferencePlan.RefPath");

            // 2. Nested models/ junction escape rejected in ScanLmStudioRoot.
            string escLms = Path.Combine(tmp, "esc-lms");
            Directory.CreateDirectory(escLms);
            WriteMinimalGgufFile(Path.Combine(outside, "secret.gguf"), "llama");
            string escModels = Path.Combine(escLms, "models");
            if (W23TryCreateJunction(escModels, outside)) {
                try {
                    var escRep = scanner.Scan(new LocalModelCacheScanOptions {
                        Roots = new[] { new LocalModelCacheRoot { Source = "lmstudio", Path = escLms } }
                    });
                    Check(escRep.Models.Length == 0 && escRep.Rejected.Any(r => r.ReasonCode == "SYMLINK_ESCAPE"),
                        "W23 LocalModelCacheScanner blocks escaping junction at LM Studio nested models/ dir");
                } finally {
                    W23DeleteJunctionSafe(escModels);
                }
            }

            // 3. Nested hub/ junction escape rejected in ScanHuggingFaceRoot.
            string escHf = Path.Combine(tmp, "esc-hf");
            Directory.CreateDirectory(escHf);
            string escHub = Path.Combine(escHf, "hub");
            if (W23TryCreateJunction(escHub, outside)) {
                try {
                    var escRep = scanner.Scan(new LocalModelCacheScanOptions {
                        Roots = new[] { new LocalModelCacheRoot { Source = "huggingface", Path = escHf } }
                    });
                    Check(escRep.Models.Length == 0 && escRep.Rejected.Any(r => r.ReasonCode == "SYMLINK_ESCAPE"),
                        "W23 LocalModelCacheScanner blocks escaping junction at Hugging Face nested hub/ dir");
                } finally {
                    W23DeleteJunctionSafe(escHub);
                }
            }
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
            try { Directory.Delete(outside, true); } catch { }
        }
    }

    static void CheckW23SupportBundleExporter()
    {
        var exporter = new SupportBundleExporterService();
        var doc = exporter.BuildBundle(new SupportBundleExportRequest {
            CustomNotes = new[] {
                @"jsonPath=""C:\\Users\\AliceSmith\\models\\secret.gguf""",
                "unixPath=[/home/bob:/usr/bin]"
            },
            ScrubLocalUserPaths = true,
            GeneratedAtUtc = new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero)
        });
        Check(doc.SecretLeakAuditPassed &&
            !doc.BundleJson.Contains("AliceSmith") &&
            doc.BundleJson.Contains("<USER>") &&
            doc.CustomNotes[1] == "unixPath=[/home/<USER>:/usr/bin]",
            "W23 SupportBundleExporterService scrubs JSON-escaped Windows user paths and preserves Unix delimiters");

        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-sup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            var badDirRes = exporter.WriteBundleToDirectory(doc, Path.Combine(tmp, "CON", "out"), tmp);
            Check(!badDirRes.Written && badDirRes.ErrorCode == "blocked_reserved_device_name",
                "W23 SupportBundleExporterService rejects reserved DOS device name directory segments");

            var ok1 = exporter.WriteBundleToDirectory(doc, tmp, tmp, "w23-bundle");
            var ok2 = exporter.WriteBundleToDirectory(doc, tmp, tmp, "w23-bundle");
            Check(ok1.Written && ok2.Written && File.Exists(ok2.JsonPath) && File.Exists(ok2.MarkdownPath),
                "W23 SupportBundleExporterService writes and atomically replaces bundle files");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static void CheckW23ModelSecurityPreflight()
    {
        var svc = new ModelSecurityPreflightService();
        Check(ModelSecurityPreflightService.ContainsPathTraversal(@"sub/..\model.gguf") &&
            ModelSecurityPreflightService.ContainsPathTraversal(@"sub\../model.gguf") &&
            ModelSecurityPreflightService.IsUnsafeRelativePath("model.gguf:stream") &&
            ModelSecurityPreflightService.IsUnsafeRelativePath("sub/CON.gguf") &&
            ModelSecurityPreflightService.IsUnsafeRelativePath(@"sub/..\model.gguf"),
            "W23 ModelSecurityPreflightService blocks mixed-separator traversal, ADS colons, and DOS device names");

        // Invalid size_bytes must produce a finding, not crash.
        string manifestBadSize = "{\"version\":\"2.12.0\",\"files\":[{\"path\":\"a.bin\",\"sha256\":\"" +
            new string('a', 64) + "\",\"size_bytes\":\"not-a-number\"}]}";
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-preflight-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "arcane-w23-preflight-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        Directory.CreateDirectory(outside);
        try {
            File.WriteAllBytes(Path.Combine(tmp, "a.bin"), new byte[] { 1, 2, 3 });
            var badSizeRes = svc.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = manifestBadSize,
                BaseDirectory = tmp,
                VerifyFilesOnDisk = true,
                TrustedPublicKeyBytes = new byte[32],
                DetachedSignatureBytes = new byte[64]
            });
            Check(badSizeRes.HasFindingCode("MANIFEST_FILE_SIZE_INVALID"),
                "W23 VerifyManifest emits MANIFEST_FILE_SIZE_INVALID instead of crashing on malformed size_bytes");

            // Reparse-point escape in VerifyManifest files[].
            File.WriteAllBytes(Path.Combine(outside, "b.bin"), new byte[] { 4, 5, 6 });
            string junc = Path.Combine(tmp, "linkdir");
            if (W23TryCreateJunction(junc, outside)) {
                try {
                    string mJunc = "{\"version\":\"2.12.0\",\"files\":[{\"path\":\"linkdir/b.bin\",\"sha256\":\"" +
                        W23Sha256(new byte[] { 4, 5, 6 }) + "\"}]}";
                    var jRes = svc.VerifyManifest(new ManifestVerificationRequest {
                        ManifestJson = mJunc,
                        BaseDirectory = tmp,
                        VerifyFilesOnDisk = true,
                        TrustedPublicKeyBytes = new byte[32],
                        DetachedSignatureBytes = new byte[64]
                    });
                    Check(jRes.HasFindingCode("PATH_TRAVERSAL"),
                        "W23 VerifyManifest blocks files reached through a reparse point");
                } finally {
                    W23DeleteJunctionSafe(junc);
                }
            }
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
            try { Directory.Delete(outside, true); } catch { }
        }

        // Jinja FoldConst overflow, surrogate codepoint, chained replace, and range() overflow checks.
        var f1 = svc.AnalyzeJinjaTemplate("{% set x = 'ab' * 9223372036854775807 %}{{ x }}");
        var f2 = svc.AnalyzeJinjaTemplate("{% set x = '' * 9223372036854775807 %}{{ chr(55296) }}{{ '\\U0000D800' }}");
        var f3 = svc.AnalyzeJinjaTemplate("{% set x = ('a' * 1000).replace('a', 'bbbbbbbbbb') %}{{ x }}");
        var f4 = svc.AnalyzeJinjaTemplate("{% for i in range(-9223372036854775808, 9223372036854775807) %}{{ i }}{% endfor %}");
        var f5 = svc.AnalyzeJinjaTemplate("{% for i in range(10, 0, -9223372036854775808) %}{{ i }}{% endfor %}");
        Check(f1.Any(f => f.Code == "JINJA_DOS_ALLOC") &&
            f2 != null &&
            f3 != null &&
            f4.Any(f => f.Code == "JINJA_DOS_LOOP") &&
            f5 != null,
            "W23 AnalyzeJinjaTemplate handles huge repeat overflow, UTF-16 surrogates, replace cap, and range() int64 extremes safely");
    }

    static void CheckW23ZeroDupAndCodingAgent()
    {
        // ZeroDupImportPlanService overflow safety & reserved DOS / empty target names.
        var matchConPreset = new Catalog(
            id: "w23-con",
            name: "W23 Con Match",
            file: "CON.gguf",
            source: "org/repo",
            size: 100,
            hash: "",
            tier: Catalog.Tier1,
            arch: "qwen3",
            quant: "Q4_K_M",
            minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
            minVramGiB: 4, fullVramGiB: 4, minHostRamGiB: 4,
            recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 4096,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
            hardwareNote: "test");
        var report = new LocalModelCacheScanReport {
            Summary = new LocalModelCacheScanSummary { TotalReclaimableBytesIfLinked = long.MaxValue - 5 },
            Models = new[] {
                new CacheModelRecord {
                    Id = "m1",
                    DisplayName = "Qwen3 0.6B",
                    Source = "lmstudio",
                    EntryPath = "CON.gguf",
                    ResolvedPath = @"C:\cache\CON.gguf",
                    SizeBytes = long.MaxValue - 2,
                    Architecture = "qwen3"
                },
                new CacheModelRecord {
                    Id = "m2",
                    DisplayName = "Neg",
                    Source = "lmstudio",
                    EntryPath = "..",
                    ResolvedPath = @"C:\cache\neg.gguf",
                    SizeBytes = -500,
                    Architecture = "unknown"
                }
            }
        };
        var plan = new ZeroDupImportPlanService().BuildImportPlanFromReport(report, null, new ZeroDupImportPlanOptions {
            AllowFilenameOnlyMatch = true,
            AllowSizeOnlyMatch = false,
            CatalogEntries = new[] { matchConPreset }
        });
        Check(plan.Summary.DownloadBytesSaved == long.MaxValue - 2 &&
            plan.Summary.CombinedBytesSaved == long.MaxValue &&
            !SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(Path.GetFileName(plan.Items[0].TargetRefPath)) &&
            Path.GetFileName(plan.Items[1].TargetRefPath) != "..",
            "W23 ZeroDupImportPlanService saturates huge totals, clamps negatives, and sanitizes TargetRefPath");

        // CodingAgentConfigGenerator host validation.
        Check(CodingAgentConfigGenerator.NormalizeHost("127.0.0.1") == "127.0.0.1" &&
            CodingAgentConfigGenerator.NormalizeHost("::1") == "::1" &&
            CodingAgentConfigGenerator.NormalizeHost("my-box.local") == "my-box.local" &&
            W22Throws<ArgumentException>(() => CodingAgentConfigGenerator.NormalizeHost("127.0.0.1:9999")) &&
            W22Throws<ArgumentException>(() => CodingAgentConfigGenerator.NormalizeHost("foo:bar")) &&
            W22Throws<ArgumentException>(() => CodingAgentConfigGenerator.NormalizeHost("-bad.host")) &&
            W22Throws<ArgumentException>(() => CodingAgentConfigGenerator.NormalizeHost("bad.host.")),
            "W23 CodingAgentConfigGenerator rejects port-in-host and malformed DNS names while preserving IPv4/IPv6/DNS");
    }

    static async Task CheckW23AppConnectionAndProfiles()
    {
        // AppProfile.Parse rejects ADS colon and control chars in command path.
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            string adsJson = "{\"mcpServers\":{\"x\":{\"command\":\"C:\\\\a\\\\b:c.exe\"}}}";
            string ctrlJson = "{\"mcpServers\":{\"x\":{\"command\":\"C:\\\\a\\\\b\\r\\nc.exe\"}}}";
            Check(W22Throws<ArgumentException>(() => AppProfile.Parse("testapp", adsJson)) &&
                W22Throws<ArgumentException>(() => AppProfile.Parse("testapp", ctrlJson)),
                "W23 AppProfile.Parse rejects NTFS ADS and control characters in executable path");

            // Invalid Mcp-Session-Id rejected (multiple values or CR/LF).
            var profile = AppProfile.Parse("testapp", "http://127.0.0.1:18080/mcp");
            int reqNum = 0;
            var badSessHandler = new W23MockHttpHandler((req, _) => {
                reqNum++;
                var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":" + reqNum +
                        ",\"result\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{\"tools\":{}}}}",
                        Encoding.UTF8, "application/json")
                };
                resp.Headers.TryAddWithoutValidation("Mcp-Session-Id", "sess1");
                resp.Headers.TryAddWithoutValidation("Mcp-Session-Id", "sess2");
                return Task.FromResult(resp);
            });
            using (var conn = new AppConnection(profile, badSessHandler)) {
                Check(await W22ThrowsAsync<IOException>(() => conn.Discover(CancellationToken.None)),
                    "W23 AppConnection rejects duplicate Mcp-Session-Id headers with IOException");
            }

            // Duplicate tool names do not throw ArgumentException during Discover.
            int dupSeq = 0;
            var dupToolHandler = new W23MockHttpHandler((req, _) => {
                dupSeq++;
                string body;
                if (dupSeq == 1) {
                    body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{\"tools\":{}}}}";
                } else if (dupSeq == 2) {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
                } else {
                    body = "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":{\"tools\":[{\"name\":\"ping\"},{\"name\":\"ping\"}]}}";
                }
                var resp = new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                if (dupSeq == 1) resp.Headers.TryAddWithoutValidation("Mcp-Session-Id", "valid-sess_1");
                return Task.FromResult(resp);
            });
            using (var conn = new AppConnection(profile, dupToolHandler)) {
                await conn.Discover(CancellationToken.None);
                Check(conn.Tools.Count == 1 && conn.Tools.ContainsKey("ping"),
                    "W23 AppConnection deduplicates repeated tool names during tools/list");
                conn.Dispose();
                conn.Dispose();
            }

            // ConnectionBook round-trip and missing file tolerance.
            string bookPath = Path.Combine(tmp, "test.connections");
            var book = new ConnectionBook(bookPath);
            var cp = new ConnectionProfile("http://127.0.0.1:8001", "qwen4");
            book.Update(cp);
            var reloaded = new ConnectionBook(bookPath);
            Check(reloaded.Saved.Count == 1 && reloaded.Saved[0].Same(cp),
                "W23 ConnectionBook persists and reloads profile cleanly");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static async Task CheckW23OmniAndProtocol()
    {
        // 1. ClientWebSocketRealtimeTransport rejects control chars in headers.
        using (var ws = new ClientWebSocketRealtimeTransport()) {
            bool rejected = await W22ThrowsAsync<ArgumentException>(() => ws.ConnectAsync(
                new Uri("ws://127.0.0.1:9/v1/realtime"),
                new Dictionary<string, string> { ["Authorization"] = "Bearer abc\r\nX-Evil: 1" },
                CancellationToken.None));
            Check(rejected, "W23 ClientWebSocketRealtimeTransport rejects CRLF in request headers");
        }

        // 2. OmniRealtimeClient restores ActivePromptId on send failure.
        var failTransport = new W23FakeRealtimeTransport { FailSend = true };
        using (var client = new OmniRealtimeClient(() => failTransport)) {
            await client.ConnectAsync("ws://127.0.0.1:8001/v1/realtime");
            Check(await W22ThrowsAsync<IOException>(() => client.CreateResponseAsync(new OmniResponseOptions { PromptId = "p_fail" })) &&
                client.ActivePromptId == null,
                "W23 OmniRealtimeClient restores ActivePromptId when response.create send fails");
        }

        // 3. OmniRealtimeClient handles 0 * Infinity == NaN reconnect backoff without throwing ArgumentException.
        int calls = 0;
        var dropTransport = new W23FakeRealtimeTransport(RealtimeTransportFrame.FromClose());
        var reconnectedTcs = new TaskCompletionSource<int>();
        var opts = new OmniRealtimeClientOptions {
            AutoReconnect = true,
            MaxReconnectAttempts = 3,
            ReconnectInitialDelay = TimeSpan.Zero,
            ReconnectMaxDelay = TimeSpan.FromSeconds(1),
            ReconnectBackoffFactor = 1e100,
            ReconnectDelayAsync = (d, ct) => Task.CompletedTask
        };
        using (var client = new OmniRealtimeClient(() => {
            calls++;
            return calls == 1 ? dropTransport : new W23FakeRealtimeTransport();
        }, opts)) {
            client.Reconnected += a => reconnectedTcs.TrySetResult(a);
            await client.ConnectAsync("ws://127.0.0.1:8001/v1/realtime");
            var done = await Task.WhenAny(reconnectedTcs.Task, Task.Delay(2000));
            Check(done == reconnectedTcs.Task && client.ReconnectCount >= 1,
                "W23 OmniRealtimeClient reconnect backoff handles 0*Infinity NaN safely");
        }

        // 4. Concurrent SendJsonAsync + Dispose race does not leak unhandled exceptions from sendLock/cts.
        var raceTransport = new W23FakeRealtimeTransport();
        using (var client = new OmniRealtimeClient(() => raceTransport)) {
            await client.ConnectAsync("ws://127.0.0.1:8001/v1/realtime");
            var sends = new List<Task>();
            for (int i = 0; i < 8; i++) {
                sends.Add(Task.Run(async () => {
                    try { await client.SendUserTextAsync("ping").ConfigureAwait(false); }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                    catch (OperationCanceledException) { }
                }));
            }
            client.Dispose();
            await Task.WhenAll(sends);
            Check(true, "W23 OmniRealtimeClient concurrent send and Dispose exits cleanly via lease refcount");
        }

        // 5. ArcaneRealtimeProtocol URL credentials, frame overflow, manifest size & reparse point checks.
        var vidOpts = new RealtimeVideoSessionOptions();
        Check(W22Throws<ArgumentException>(() => vidOpts.BuildRealtimeUri("https://user:pass@127.0.0.1:8001")) &&
            W22Throws<ArgumentException>(() => vidOpts.BuildRealtimeUri("http://127.0.0.1:8001\r\n")) &&
            W22Throws<ArgumentOutOfRangeException>(() => RealtimeVideoEvents.SerializeAppendFrame(2000000000, 2000000000, new byte[0], 0)),
            "W23 ArcaneRealtimeProtocol rejects URL UserInfo/control chars and overflowing RGB frame dimensions");

        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-proto-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "arcane-w23-proto-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        Directory.CreateDirectory(outside);
        try {
            File.WriteAllBytes(Path.Combine(outside, "bin.exe"), new byte[] { 1, 2, 3 });
            string goodSha = W23Sha256(new byte[] { 1, 2, 3 });
            var adsManifest = new Dictionary<string, object> {
                ["binaries"] = new Dictionary<string, object> {
                    ["eng"] = new Dictionary<string, object> { ["path"] = "arcane.exe:ads", ["sha256"] = goodSha }
                }
            };
            var conManifest = new Dictionary<string, object> {
                ["binaries"] = new Dictionary<string, object> {
                    ["eng"] = new Dictionary<string, object> { ["path"] = "CON.exe", ["sha256"] = goodSha }
                }
            };
            string err;
            Check(!ArcaneReleaseVersion.VerifyManifestBinaries(tmp, adsManifest, out err) &&
                !ArcaneReleaseVersion.VerifyManifestBinaries(tmp, conManifest, out err),
                "W23 ArcaneReleaseVersion.VerifyManifestBinaries blocks ADS colons and DOS device names");

            string junc = Path.Combine(tmp, "jbin");
            if (W23TryCreateJunction(junc, outside)) {
                try {
                    var jManifest = new Dictionary<string, object> {
                        ["binaries"] = new Dictionary<string, object> {
                            ["eng"] = new Dictionary<string, object> { ["path"] = "jbin/bin.exe", ["sha256"] = goodSha }
                        }
                    };
                    Check(!ArcaneReleaseVersion.VerifyManifestBinaries(tmp, jManifest, out err) &&
                        err != null && err.Contains("reparse point"),
                        "W23 ArcaneReleaseVersion.VerifyManifestBinaries blocks reparse-point traversal");
                } finally {
                    W23DeleteJunctionSafe(junc);
                }
            }

            string bigManifest = Path.Combine(tmp, "manifest.json");
            using (var fs = File.Create(bigManifest)) fs.SetLength(5L * 1024 * 1024);
            string tag;
            Check(!ArcaneReleaseVersion.VerifyReleaseManifestFile(tmp, bigManifest, out tag, out err) &&
                err != null && err.Contains("out of bounds"),
                "W23 ArcaneReleaseVersion.VerifyReleaseManifestFile rejects oversized manifest files");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
            try { Directory.Delete(outside, true); } catch { }
        }
    }

    static void CheckW23HistoryMemoryAndWebEdits()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w23-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            // 1. SavedChats rejects truncated 1-byte DPAPI payload with InvalidDataException.
            string histPath = Path.Combine(tmp, "chats.hist");
            File.WriteAllBytes(histPath, ProtectedData.Protect(new byte[] { 0x01 }, null, DataProtectionScope.CurrentUser));
            var chats = new SavedChats(histPath);
            Check(W22Throws<InvalidDataException>(() => chats.Load()),
                "W23 SavedChats.Load rejects truncated DPAPI payload with InvalidDataException");

            // 2. PrivateFile atomic write/read/delete and >4 MiB bound.
            string memPath = Path.Combine(tmp, "test.memory");
            PrivateFile.Write(memPath, new Dictionary<string, object> { ["*"] = "metric units" });
            using (new FileStream(memPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                var loaded = PrivateFile.Read(memPath);
                Check(Equals(loaded["*"], "metric units"),
                    "W23 PrivateFile.Read succeeds concurrently with shared readers");
            }
            PrivateFile.Delete(memPath);
            Check(!File.Exists(memPath), "W23 PrivateFile.Delete removes file cleanly under write lock");

            string hugeMem = Path.Combine(tmp, "huge.memory");
            using (var fs = File.Create(hugeMem)) fs.SetLength(5L * 1024 * 1024);
            Check(W22Throws<InvalidDataException>(() => PrivateFile.Read(hugeMem)),
                "W23 PrivateFile.Read rejects oversized files (>4 MiB)");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }

        // 3. WebEdits null safety and oversized request guard.
        string oversizedReq = new string('x', WebEdits.MaxPage + 10);
        Check(WebEdits.ScriptScope(null, null) == null &&
            WebEdits.ScriptScope("<script>\nlet a = 1;\n</script>", null) == null &&
            WebEdits.ScriptScope("<script>\nlet a = 1;\n</script>", oversizedReq) == null &&
            WebEdits.Numbered(null) == "" &&
            WebEdits.Diff(null, null) == null,
            "W23 WebEdits handles null inputs and oversized requests safely");
    }
}
