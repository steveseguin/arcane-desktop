using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class LoopbackHfMockServer : IDisposable
    {
        readonly HttpListener listener;
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly Task loopTask;
        internal readonly string Origin;
        internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> LinkedEtags = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> RawEtags = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> TruncateToBytes = new Dictionary<string, int>(StringComparer.Ordinal);
        internal int RequestCount;
        internal int RangeRequestCount;

        internal LoopbackHfMockServer()
        {
            int port;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Origin = "http://127.0.0.1:" + port;
            listener = new HttpListener();
            listener.Prefixes.Add(Origin + "/");
            listener.Start();
            loopTask = Task.Run(() => ServeAsync(cts.Token));
        }

        async Task ServeAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested) {
                HttpListenerContext ctx;
                try {
                    ctx = await listener.GetContextAsync().ConfigureAwait(false);
                } catch {
                    break;
                }
                Interlocked.Increment(ref RequestCount);
                try {
                    string path = ctx.Request.Url.AbsolutePath;
                    if (!Files.TryGetValue(path, out byte[] payload)) {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                        continue;
                    }

                    if (LinkedEtags.TryGetValue(path, out string linked))
                        ctx.Response.Headers["X-Linked-ETag"] = linked;
                    if (RawEtags.TryGetValue(path, out string rawEtag))
                        ctx.Response.Headers["ETag"] = rawEtag;

                    int start = 0;
                    string rangeHdr = ctx.Request.Headers["Range"];
                    if (!string.IsNullOrEmpty(rangeHdr) && rangeHdr.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) {
                        Interlocked.Increment(ref RangeRequestCount);
                        string spec = rangeHdr.Substring(6).Trim();
                        int dash = spec.IndexOf('-');
                        if (dash > 0 && int.TryParse(spec.Substring(0, dash), out int parsedStart) && parsedStart >= 0 && parsedStart < payload.Length) {
                            start = parsedStart;
                            ctx.Response.StatusCode = 206;
                            ctx.Response.Headers["Content-Range"] = "bytes " + start + "-" + (payload.Length - 1) + "/" + payload.Length;
                        } else {
                            ctx.Response.StatusCode = 416;
                            ctx.Response.Close();
                            continue;
                        }
                    } else {
                        ctx.Response.StatusCode = 200;
                    }

                    int remaining = payload.Length - start;
                    ctx.Response.ContentLength64 = remaining;
                    int toSend = remaining;
                    if (TruncateToBytes.TryGetValue(path, out int trunc) && trunc < toSend)
                        toSend = trunc;

                    await ctx.Response.OutputStream.WriteAsync(payload, start, toSend, token).ConfigureAwait(false);
                    if (toSend < remaining) {
                        // Force abrupt drop to simulate truncated TCP stream.
                        ctx.Response.Abort();
                    } else {
                        ctx.Response.OutputStream.Close();
                        ctx.Response.Close();
                    }
                } catch {
                    try { ctx.Response.Abort(); } catch { }
                }
            }
        }

        public void Dispose()
        {
            cts.Cancel();
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
            try { loopTask.Wait(1000); } catch { }
            cts.Dispose();
        }
    }

    static string Sha256Hex(byte[] data)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
    }

    static void WriteMinimalGgufFile(string path, string arch)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var bw = new BinaryWriter(fs, Encoding.UTF8)) {
            bw.Write(0x46554747u); // "GGUF"
            bw.Write(3u);          // version 3
            bw.Write(1UL);         // 1 tensor
            bw.Write(1UL);         // 1 metadata KV
            byte[] key = Encoding.UTF8.GetBytes("general.architecture");
            bw.Write((ulong)key.Length);
            bw.Write(key);
            bw.Write(8u);          // GGUF_TYPE_STRING
            byte[] val = Encoding.UTF8.GetBytes(arch);
            bw.Write((ulong)val.Length);
            bw.Write(val);
            byte[] tname = Encoding.UTF8.GetBytes("token_embd.weight");
            bw.Write((ulong)tname.Length);
            bw.Write(tname);
            bw.Write(1u);          // 1 dim
            bw.Write(16UL);        // dim[0]
            bw.Write(0u);          // F32
            bw.Write(0UL);         // offset
            bw.Write(new byte[64]);
        }
    }

    static async Task CheckWaveHLModelBundleAndLocalImport()
    {
        // 1. Multi-artifact bundle metadata across all Catalog entries.
        Check(Catalog.Choices.All(c => c.HasBundleMetadata &&
            c.BundleFiles.All(a => a.ResolveDownloadUrl().StartsWith("https://huggingface.co/", StringComparison.Ordinal))),
            "All Catalog presets declare valid Hugging Face multi-artifact bundle metadata");

        var q4 = Catalog.FindById("qwen4-35b-a3b");
        Check(q4.BundleFiles.Count(a => a.Role == "main" || a.Role == "shard") == 2 &&
            q4.BundleFiles.Count(a => a.Role == "dflash" && a.HasPinnedSha256) == 2 &&
            q4.BundleFiles.Any(a => a.Role == "vision"),
            "Qwen4 35B-A3B bundle declares 2 pinned shards, 2 pinned DBlaze-V4 DFlash-2 files, and vision companion");

        var omni = Catalog.FindById("minicpm-o-5.5-omni");
        Check(omni.BundleFiles.Length == 10 &&
            omni.BundleFiles.All(a => a.HasPinnedSha256 && a.Required) &&
            omni.BundleFiles.Count(a => a.Role == "token2wav") == 5 &&
            omni.BundleFiles.Count(a => a.Role == "tts") == 2,
            "MiniCPM-o 5.5 Live Omni bundle declares all 10 pinned-SHA-256 4-tower companion files");

        var ds = Catalog.FindById("deepseek-v4.1-flash-1214");
        Check(ds.BundleFiles.Count(a => a.Role == "main" || a.Role == "shard" || a.Role == "engram") == 6 &&
            ds.BundleFiles.Any(a => a.Role == "drafter" && a.HasPinnedSha256),
            "DeepSeek V4.1 Flash 1214 bundle declares 6 shards (incl. engram) + pinned DSpark drafter");

        // 2. Live loopback HTTP server tests: multi-file bundle fetch, Range resume, LFS ETag & pinned SHA verification, fail-closed checks.
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-wave-hl-" + Guid.NewGuid().ToString("N"));
        string dlDir = Path.Combine(tmpRoot, "bundle_dl");
        Directory.CreateDirectory(tmpRoot);
        try {
            byte[] mainBytes = Encoding.UTF8.GetBytes("GGUF-MAIN-SHARD-1:" + new string('A', 20000));
            byte[] shardBytes = Encoding.UTF8.GetBytes("GGUF-SHARD-2:" + new string('B', 16000));
            byte[] draftBytes = Encoding.UTF8.GetBytes("GGUF-DRAFTER:" + new string('D', 8000));
            byte[] visBytes = Encoding.UTF8.GetBytes("GGUF-VISION:" + new string('V', 6000));

            string mainSha = Sha256Hex(mainBytes);
            string shardSha = Sha256Hex(shardBytes);
            string draftSha = Sha256Hex(draftBytes);
            string visSha = Sha256Hex(visBytes);

            var testPreset = new Catalog(
                id: "hl-test-bundle",
                name: "HL Test Multi-Artifact Bundle",
                file: "test-model-00001-of-00002.gguf",
                source: "org/test-repo",
                size: mainBytes.Length + shardBytes.Length,
                hash: "",
                tier: Catalog.Tier1,
                arch: "qwen4exp",
                quant: "UD-Q4_K_XL",
                minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 2,
                minVramGiB: 16, fullVramGiB: 16, minHostRamGiB: 16,
                recommendedHostCacheMiB: 1024, recommendedKv: "q8_0", recommendedContext: 32768,
                supportsDFlash: true, supportsOmni: false, supportsVision: true, supportsTools: true, supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Loopback test bundle",
                bundleFiles: new[] {
                    new CatalogArtifact("test-model-00001-of-00002.gguf", "org/test-repo", "rev1", "UD-Q4_K_XL", "", mainBytes.Length, mainSha, "main", true),
                    new CatalogArtifact("test-model-00002-of-00002.gguf", "org/test-repo", "rev1", "UD-Q4_K_XL", "", shardBytes.Length, "", "shard", true),
                    new CatalogArtifact("dflash-test.gguf", "org/test-repo", "rev1", "", "", draftBytes.Length, "", "drafter", false),
                    new CatalogArtifact("mmproj-BF16.gguf", "org/test-repo", "rev1", "", "", visBytes.Length, visSha, "vision", false)
                });

            using (var server = new LoopbackHfMockServer()) {
                server.Files["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00001-of-00002.gguf"] = mainBytes;
                server.Files["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf"] = shardBytes;
                server.Files["/org/test-repo/resolve/rev1/dflash-test.gguf"] = draftBytes;
                server.Files["/org/test-repo/resolve/rev1/mmproj-BF16.gguf"] = visBytes;

                // Artifact 2 verified via HF X-Linked-ETag; Artifact 3 verified via strong 64-hex ETag.
                server.LinkedEtags["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf"] = "\"" + shardSha + "\"";
                server.RawEtags["/org/test-repo/resolve/rev1/dflash-test.gguf"] = "\"" + draftSha + "\"";

                // 2a. Pre-download free-disk check (fail-closed BEFORE any HTTP request when below >=2 GiB margin).
                var lowDisk = await ModelBundleFetcher.FetchBundleAsync(testPreset, dlDir, new ModelBundleFetchOptions {
                    BaseOrigin = server.Origin,
                    AvailableFreeBytesOverride = 512L * 1024L * 1024L // 0.5 GiB < 2 GiB safety margin
                });
                Check(!lowDisk.Success && lowDisk.Error.Contains("Insufficient free disk space") && server.RequestCount == 0,
                    "ModelBundleFetcher enforces >=2 GiB free-disk margin before issuing any HTTP download");

                // 2b. Reject insecure non-loopback plaintext http:// origin fail-closed.
                var badOrigin = await ModelBundleFetcher.FetchBundleAsync(testPreset, dlDir, new ModelBundleFetchOptions {
                    BaseOrigin = "http://untrusted.example.com",
                    AvailableFreeBytesOverride = 100L * 1024L * 1024L * 1024L
                });
                Check(!badOrigin.Success && badOrigin.Error.Contains("insecure non-HTTPS"),
                    "ModelBundleFetcher refuses non-loopback plaintext http:// origins");

                // 2c. Pre-seed .part file for main shard to prove real HTTP Range 206 resume + end-to-end SHA-256 verification!
                Directory.CreateDirectory(dlDir);
                string mainPart = Path.Combine(dlDir, "test-model-00001-of-00002.gguf.part");
                File.WriteAllBytes(mainPart, mainBytes.Take(8192).ToArray());

                double lastProg = 0;
                var okFetch = await ModelBundleFetcher.FetchBundleAsync(testPreset, dlDir, new ModelBundleFetchOptions {
                    BaseOrigin = server.Origin,
                    IncludeOptional = true,
                    AvailableFreeBytesOverride = 100L * 1024L * 1024L * 1024L
                }, new SyncProgress<double>(p => lastProg = p));

                Check(okFetch.Success &&
                    lastProg == 1.0 &&
                    server.RangeRequestCount == 1 &&
                    okFetch.Artifacts.Length == 4 &&
                    okFetch.Artifacts[0].ResumedFromPart &&
                    okFetch.Artifacts[0].VerificationSource == "pinned" &&
                    okFetch.Artifacts[1].VerificationSource == "hf_lfs_etag" &&
                    okFetch.Artifacts[2].VerificationSource == "hf_lfs_etag" &&
                    okFetch.Readiness.IsPrimaryReady &&
                    okFetch.Readiness.HasDrafter &&
                    okFetch.Readiness.HasVision &&
                    File.ReadAllBytes(okFetch.Readiness.PrimaryModelPath).SequenceEqual(mainBytes) &&
                    Directory.GetFiles(dlDir, "*.part").Length == 0,
                    "ModelBundleFetcher resumes .part via HTTP 206 Range, verifies pinned + HF LFS ETag SHA-256, and promotes all 4 artifacts");

                // 2d. Re-running FetchBundleAsync skips already-verified files with 0 new HTTP requests.
                int reqBeforeSkip = server.RequestCount;
                var skipFetch = await ModelBundleFetcher.FetchBundleAsync(testPreset, dlDir, new ModelBundleFetchOptions {
                    BaseOrigin = server.Origin,
                    IncludeOptional = true,
                    AvailableFreeBytesOverride = 100L * 1024L * 1024L * 1024L
                });
                Check(skipFetch.Success &&
                    server.RequestCount == reqBeforeSkip &&
                    skipFetch.Artifacts.All(a => a.SkippedExisting),
                    "ModelBundleFetcher skips already-verified local bundle files without re-downloading");

                // 2e. Fail-closed: corrupt SHA-256 mismatch discards .part and never promotes final file.
                string corruptDir = Path.Combine(tmpRoot, "corrupt_dl");
                server.LinkedEtags["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf"] = "\"" + new string('e', 64) + "\"";
                var badShaRes = await ModelBundleFetcher.FetchBundleAsync(testPreset, corruptDir, new ModelBundleFetchOptions {
                    BaseOrigin = server.Origin,
                    IncludeOptional = false,
                    AvailableFreeBytesOverride = 100L * 1024L * 1024L * 1024L
                });
                Check(!badShaRes.Success &&
                    badShaRes.Error.Contains("SHA-256 verification failed") &&
                    !File.Exists(Path.Combine(corruptDir, "test-model-00002-of-00002.gguf")) &&
                    !File.Exists(Path.Combine(corruptDir, "test-model-00002-of-00002.gguf.part")),
                    "ModelBundleFetcher fails closed on SHA-256 mismatch and discards corrupt .part without promoting");

                // 2f. Fail-closed: unpinned artifact with weak ETag W/"..." or missing LFS SHA-256 is rejected.
                string weakDir = Path.Combine(tmpRoot, "weak_dl");
                server.LinkedEtags.Remove("/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf");
                server.RawEtags["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf"] = "W/\"" + shardSha + "\"";
                var weakRes = await ModelBundleFetcher.FetchBundleAsync(testPreset, weakDir, new ModelBundleFetchOptions {
                    BaseOrigin = server.Origin,
                    IncludeOptional = false,
                    AvailableFreeBytesOverride = 100L * 1024L * 1024L * 1024L
                });
                Check(!weakRes.Success &&
                    weakRes.Error.Contains("neither a pinned SHA-256 nor a valid 64-hex HF LFS ETag") &&
                    !File.Exists(Path.Combine(weakDir, "test-model-00002-of-00002.gguf")),
                    "ModelBundleFetcher refuses unpinned downloads lacking a strong 64-hex HF LFS ETag");

                // 2g. Fail-closed: truncated stream is never promoted to final path.
                string truncDir = Path.Combine(tmpRoot, "trunc_dl");
                server.RawEtags.Remove("/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf");
                server.LinkedEtags["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf"] = "\"" + shardSha + "\"";
                server.TruncateToBytes["/org/test-repo/resolve/rev1/UD-Q4_K_XL/test-model-00002-of-00002.gguf"] = 4096;
                var truncRes = await ModelBundleFetcher.FetchBundleAsync(testPreset, truncDir, new ModelBundleFetchOptions {
                    BaseOrigin = server.Origin,
                    IncludeOptional = false,
                    AvailableFreeBytesOverride = 100L * 1024L * 1024L * 1024L
                });
                Check(!truncRes.Success &&
                    !File.Exists(Path.Combine(truncDir, "test-model-00002-of-00002.gguf")),
                    "ModelBundleFetcher refuses to promote truncated downloads");
            }

            // 3. MiniCPM-o 5.5 4-tower readiness check (9/10 incomplete -> 10/10 IsOmni4TowerReady).
            string omniDir = Path.Combine(tmpRoot, "omni_local");
            foreach (var art in omni.BundleFiles.Take(9)) {
                string fp = Path.Combine(omniDir, art.RelativeLocalPath);
                WriteMinimalGgufFile(fp, art.Role == "main" ? "qwen35moe" : "minicpmo5");
            }
            var omni9 = ModelBundleFetcher.InspectBundleReadiness(omni, omniDir);
            Check(!omni9.IsOmni4TowerReady && omni9.MissingRequiredFiles.Length == 1 &&
                omni9.MissingRequiredFiles[0].Contains("prompt_cache.gguf"),
                "InspectBundleReadiness reports incomplete MiniCPM-o 5.5 4-tower bundle with exact missing file");

            var tenth = omni.BundleFiles[9];
            WriteMinimalGgufFile(Path.Combine(omniDir, tenth.RelativeLocalPath), "minicpmo5");
            var omni10 = ModelBundleFetcher.InspectBundleReadiness(omni, omniDir);
            Check(omni10.IsOmni4TowerReady && omni10.MissingRequiredFiles.Length == 0 &&
                omni10.HasVision && omni10.HasAudio && omni10.HasTts && omni10.HasToken2Wav,
                "InspectBundleReadiness reports IsOmni4TowerReady=true when all 10 4-tower files are present");

            // 4. Zero-copy local model folder scanner (synthetic multi-model tree: Qwen4 2-shard + DBlaze, MiniCPM-o 4-tower, custom GGUF).
            string localRoot = Path.Combine(tmpRoot, "user_models");
            string q4Dir = Path.Combine(localRoot, "qwen4");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf"), "qwen4exp");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"), "qwen4exp");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "mmproj-BF16.gguf"), "clip");
            Directory.CreateDirectory(Path.Combine(q4Dir, "DBlaze-V4-Qwen4-35B-A3B"));
            File.WriteAllText(Path.Combine(q4Dir, "DBlaze-V4-Qwen4-35B-A3B", "config.json"), "{}");
            File.WriteAllText(Path.Combine(q4Dir, "DBlaze-V4-Qwen4-35B-A3B", "model.safetensors"), "SAFETENSORS");

            string customDir = Path.Combine(localRoot, "custom");
            WriteMinimalGgufFile(Path.Combine(customDir, "gemma-4-E4B-it-Q8_0.gguf"), "gemma4");

            // Also copy our 10-file omni folder under localRoot to test end-to-end 4-tower discovery.
            string omniSub = Path.Combine(localRoot, "minicpmo");
            foreach (var art in omni.BundleFiles)
                WriteMinimalGgufFile(Path.Combine(omniSub, art.RelativeLocalPath), art.Role == "main" ? "qwen35moe" : "minicpmo5");

            var scan = LocalModelScanner.ScanLocalModelDirectory(localRoot);
            var scannedQ4 = scan.Models.FirstOrDefault(m => m.MatchedPresetId == "qwen4-35b-a3b");
            var scannedOmni = scan.Models.FirstOrDefault(m => m.MatchedPresetId == "minicpm-o-5.5-omni");
            var scannedCustom = scan.Models.FirstOrDefault(m => m.FileName == "gemma-4-E4B-it-Q8_0.gguf");

            Check(scan.Models.Length == 3 &&
                scannedQ4 != null && scannedQ4.ShardsComplete && scannedQ4.ShardPaths.Length == 2 &&
                scannedQ4.HasDrafter && scannedQ4.HasVision && scannedQ4.Architecture == "qwen4exp" &&
                scannedOmni != null && scannedOmni.IsOmni4TowerReady &&
                scannedCustom != null && scannedCustom.Architecture == "gemma4",
                "LocalModelScanner discovers multi-shard Qwen4+DBlaze, 4-tower MiniCPM-o 5.5, and custom GGUF zero-copy without listing auxiliary files");

            // 5. Read-only live scan against real C:\Users\Steve\models\gemma-4-E4B-it-Q8_0.gguf when present on host.
            string realModelsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "models");
            string realGemma = Path.Combine(realModelsDir, "gemma-4-E4B-it-Q8_0.gguf");
            if (File.Exists(realGemma)) {
                var realScan = LocalModelScanner.ScanLocalModelDirectory(realModelsDir, maxDepth: 1);
                var foundReal = realScan.Models.FirstOrDefault(m => string.Equals(m.FileName, "gemma-4-E4B-it-Q8_0.gguf", StringComparison.OrdinalIgnoreCase));
                Check(foundReal != null && foundReal.Architecture == "gemma4" && foundReal.TotalBytes == new FileInfo(realGemma).Length,
                    "LocalModelScanner reads real local gemma-4-E4B-it-Q8_0.gguf header and byte size read-only");
            }
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }
    }
}
