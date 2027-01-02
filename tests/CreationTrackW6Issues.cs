using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Controls;

internal static partial class Smoke
{
    sealed class SyntheticBundleHttpHandler : HttpMessageHandler
    {
        internal int HeadRequests;
        internal int GetRequests;
        internal readonly List<string> RequestedUrls = new List<string>();
        internal Func<HttpRequestMessage, HttpResponseMessage> OnRequest;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUrls.Add(request.RequestUri.ToString());
            if (request.Method == HttpMethod.Head) Interlocked.Increment(ref HeadRequests);
            else if (request.Method == HttpMethod.Get) Interlocked.Increment(ref GetRequests);
            var resp = OnRequest(request);
            resp.RequestMessage = request;
            return Task.FromResult(resp);
        }
    }

    static HttpResponseMessage FakeLengthResponse(HttpStatusCode code, long? contentLength, string contentRange = null, byte[] body = null, string etagSha = null)
    {
        var resp = new HttpResponseMessage(code);
        var content = new ByteArrayContent(body ?? Array.Empty<byte>());
        if (contentLength.HasValue)
            content.Headers.ContentLength = contentLength.Value;
        if (!string.IsNullOrEmpty(contentRange))
            content.Headers.TryAddWithoutValidation("Content-Range", contentRange);
        resp.Content = content;
        if (!string.IsNullOrEmpty(etagSha))
            resp.Headers.TryAddWithoutValidation("X-Linked-ETag", "\"" + etagSha + "\"");
        return resp;
    }

    static ArcGpuClassification MakeHealthyB70(int idx)
    {
        return IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_E223&SUBSYS_17018086&REV_00\6&W6B70" + idx + @"&0&0008003" + idx,
            "Intel Arc Pro B70", "32.0.101.9261", "OK", 0);
    }

    static async Task CheckTrackW6Issues()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-track-w6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpRoot);
        try {
            await CheckW6Issue21Gemma26BCanonicalQ8(tmpRoot);
            await CheckW6Issue15UnknownShardPreflight(tmpRoot);
            await CheckW6Issue16HardwareFitAndMultiCard(tmpRoot);
            await CheckW6Issue12FirstRunStarter(tmpRoot);
            await CheckW6CompanionLoraAndCatalogPins(tmpRoot);
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    static async Task CheckW6Issue21Gemma26BCanonicalQ8(string tmpRoot)
    {
        const long oldPlaceholderBytes = 17179869184L;
        const long canonicalQ8Bytes = 27636232928L;
        const long legacyQ8Bytes = 27636230944L;
        const string canonicalRev = "c099eb48e663fd284577b04978a94ffccb261841";
        const string canonicalSha = "d4bf9791d727d7b88aeea89aba309c68086a4d51cf337047c4e51dde7e243058";

        var gemma = Catalog.FindById("gemma-4-26b-a4b");
        var mainArt = gemma.BundleFiles.First(a => a.Role == "main");
        var mmprojArt = gemma.BundleFiles.First(a => a.Role == "vision");

        Check(gemma.FileName == "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf" &&
            gemma.Size == canonicalQ8Bytes &&
            !gemma.HasVerifiedHash &&
            mainArt.Revision == canonicalRev &&
            mainArt.SizeBytes == canonicalQ8Bytes &&
            mainArt.Sha256 == canonicalSha &&
            mainArt.LocalAliases.Length == 0 &&
            mainArt.KnownLegacyRevisions.Any(r => r.Revision == Catalog.Gemma26BLegacyQ8Revision && r.SizeBytes == legacyQ8Bytes) &&
            mmprojArt.Revision == canonicalRev &&
            mmprojArt.SizeBytes == 1194828256L &&
            mmprojArt.HasPinnedSha256 &&
            Catalog.Gemma26BPublisherQ4.FileName == "gemma-4-26B-A4B-it-UD-Q4_K_M.gguf" &&
            Catalog.Gemma26BPublisherQ4.SizeBytes == 16947541728L &&
            Catalog.Gemma26BPublisherQ4.HasPinnedSha256 &&
            mainArt.ResolveDownloadUrl() == "https://huggingface.co/unsloth/gemma-4-26B-A4B-it-GGUF/resolve/" + canonicalRev + "/gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf",
            "W6 #21: Gemma 26B preset metadata, pinned revision, Q8 digest, mmproj, and distinct Q4 artifact are coherent");

        // All 5 HTTP Content-Length / Content-Range header validation cases (no 27 GiB allocation!).
        long? oldExp = oldPlaceholderBytes;
        bool old200 = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.OK, canonicalQ8Bytes), 0, ref oldExp, out _, out string old200Err);
        oldExp = oldPlaceholderBytes;
        bool old206 = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.PartialContent, canonicalQ8Bytes - 1024, "bytes 1024-" + (canonicalQ8Bytes - 1) + "/" + canonicalQ8Bytes),
            1024, ref oldExp, out _, out string old206Err);

        long? newExp200 = mainArt.SizeBytes;
        bool new200 = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.OK, canonicalQ8Bytes), 0, ref newExp200, out bool resumed200, out _);

        long? newExp206 = mainArt.SizeBytes;
        bool new206 = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.PartialContent, canonicalQ8Bytes - 4096, "bytes 4096-" + (canonicalQ8Bytes - 1) + "/" + canonicalQ8Bytes),
            4096, ref newExp206, out bool resumed206, out _);

        long? newExpPlus1 = mainArt.SizeBytes;
        bool newPlus1 = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.OK, canonicalQ8Bytes + 1), 0, ref newExpPlus1, out _, out _);

        long? newExpMinus1 = mainArt.SizeBytes;
        bool newMinus1 = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.PartialContent, canonicalQ8Bytes - 1 - 1024, "bytes 1024-" + (canonicalQ8Bytes - 2) + "/" + (canonicalQ8Bytes - 1)),
            1024, ref newExpMinus1, out _, out _);

        long? newExpOldPlaceholder = mainArt.SizeBytes;
        bool newOldPlaceholder = ModelBundleFetcher.ValidateResponseLengthAndRangeHeaders(
            FakeLengthResponse(HttpStatusCode.OK, oldPlaceholderBytes), 0, ref newExpOldPlaceholder, out _, out _);

        Check(!old200 && old200Err.Contains("17179869184") &&
            !old206 && old206Err.Contains("17179869184") &&
            new200 && !resumed200 && newExp200 == canonicalQ8Bytes &&
            new206 && resumed206 && newExp206 == canonicalQ8Bytes &&
            !newPlus1 && !newMinus1 && !newOldPlaceholder,
            "W6 #21: All 5 Content-Length / Content-Range header cases pass (old 16 GiB rejects 27.6 GB, canonical accepts 200/206, rejects +/-1 and old placeholder)");

        // Disk preflight rejects 20 GiB free (old 16 GiB placeholder falsely passed this!)
        string gemmaDlDir = Path.Combine(tmpRoot, "gemma_dl");
        var handler21 = new SyntheticBundleHttpHandler {
            OnRequest = req => FakeLengthResponse(HttpStatusCode.NotFound, 0)
        };
        var diskLow = await ModelBundleFetcher.FetchBundleAsync(gemma, gemmaDlDir, new ModelBundleFetchOptions {
            IncludeOptional = false,
            AvailableFreeBytesOverride = 20L * 1024L * 1024L * 1024L,
            HttpHandler = handler21
        });
        Check(!diskLow.Success &&
            diskLow.PreflightStatus == "insufficient_space" &&
            diskLow.EstimatedRemainingBytes == canonicalQ8Bytes &&
            diskLow.RequiredFreeBytesWithMargin == canonicalQ8Bytes + ModelBundleFetcher.DefaultFreeDiskMarginBytes &&
            handler21.GetRequests == 0,
            "W6 #21: Gemma 26B disk preflight reserves canonical 25.74 GiB + 2 GiB margin and rejects 20 GiB free before HTTP");

        // Canonical tiny reuse + legacy revision mismatch reported clearly without deleting/replacing file.
        byte[] fakeCanonicalBody = Encoding.UTF8.GetBytes("GEMMA26B-CANONICAL-TINY-FIXTURE");
        string fakeCanonicalSha = Sha256Hex(fakeCanonicalBody);
        byte[] fakeLegacyBody = Encoding.UTF8.GetBytes("GEMMA26B-LEGACY-FIXTURE-3bb10d59");
        var tinyGemma = new Catalog(
            id: "gemma-tiny-21", name: "Gemma Tiny 21", file: "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf",
            source: "unsloth/gemma-4-26B-A4B-it-GGUF", size: fakeCanonicalBody.Length, hash: "",
            tier: Catalog.Tier1, arch: "gemma4", quant: "UD-Q8_K_XL",
            minB70Cards: 1, recommendedB70Cards: 2, maxB70Cards: 2,
            minVramGiB: 20, fullVramGiB: 36, minHostRamGiB: 16,
            recommendedHostCacheMiB: 2048, recommendedKv: "q8_0", recommendedContext: 32768,
            supportsDFlash: false, supportsOmni: false, supportsVision: true, supportsTools: true, supportsThinking: true,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: new[] {
                new CatalogArtifact(
                    "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf",
                    "unsloth/gemma-4-26B-A4B-it-GGUF",
                    revision: canonicalRev,
                    sizeBytes: fakeCanonicalBody.Length,
                    sha256: fakeCanonicalSha,
                    role: "main",
                    required: true,
                    knownLegacyRevisions: new[] {
                        new CatalogArtifactRevision(Catalog.Gemma26BLegacyQ8Revision, fakeLegacyBody.Length, Sha256Hex(fakeLegacyBody), "older revision")
                    })
            });

        string reuseDir = Path.Combine(tmpRoot, "gemma_reuse");
        Directory.CreateDirectory(reuseDir);
        string canonFile = Path.Combine(reuseDir, "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf");
        File.WriteAllBytes(canonFile, fakeCanonicalBody);
        var reuseHandler = new SyntheticBundleHttpHandler { OnRequest = _ => FakeLengthResponse(HttpStatusCode.NotFound, 0) };
        var reused = await ModelBundleFetcher.FetchBundleAsync(tinyGemma, reuseDir, new ModelBundleFetchOptions {
            AvailableFreeBytesOverride = 10L * 1024L * 1024L * 1024L,
            HttpHandler = reuseHandler
        });
        Check(reused.Success && reused.Artifacts.Length == 1 && reused.Artifacts[0].SkippedExisting &&
            reused.Artifacts[0].VerificationSource == "existing_verified" && reuseHandler.GetRequests == 0,
            "W6 #21: Matching canonical Gemma file is reused without HTTP");

        string legacyDir = Path.Combine(tmpRoot, "gemma_legacy");
        Directory.CreateDirectory(legacyDir);
        string legacyFile = Path.Combine(legacyDir, "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf");
        File.WriteAllBytes(legacyFile, fakeLegacyBody);
        var legacyRes = await ModelBundleFetcher.FetchBundleAsync(tinyGemma, legacyDir, new ModelBundleFetchOptions {
            AvailableFreeBytesOverride = 10L * 1024L * 1024L * 1024L,
            HttpHandler = reuseHandler
        });
        Check(!legacyRes.Success &&
            legacyRes.PreflightStatus == "existing_mismatch" &&
            legacyRes.Error.Contains(Catalog.Gemma26BLegacyQ8Revision) &&
            legacyRes.Error.Contains("not modified or replaced") &&
            File.ReadAllBytes(legacyFile).SequenceEqual(fakeLegacyBody),
            "W6 #21: Existing legacy Q8 revision mismatch is reported clearly without modifying or replacing the file");

        // Local Q4 discovery remains intact without falsely claiming canonical Q8 verification.
        string q4Dir = Path.Combine(tmpRoot, "gemma_local_q4");
        string q4Path = Path.Combine(q4Dir, "gemma-4-26b-a4b-Q4_K_M.gguf");
        WriteMinimalGgufFile(q4Path, "gemma4");
        var q4ReadyBundle = ModelBundleFetcher.InspectBundleReadiness(gemma, q4Dir);
        var q4SnapItem = ArcaneOnboardingService.ProbeSystem(null, new[] { q4Dir }, gpuProbeOverride: new ArcGpuProbeResult {
            Adapters = new[] { MakeHealthyB70(0) }, Recommended = MakeHealthyB70(0)
        }, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "gemma-4-26b-a4b");
        Check(!q4ReadyBundle.IsPrimaryReady &&
            q4SnapItem.IsPrimaryReady &&
            !q4SnapItem.IsCanonicalArtifactMatch &&
            !q4SnapItem.HasVerifiedCanonicalDigest &&
            q4SnapItem.SelectedVariant == "Q4_K_M" &&
            string.Equals(q4SnapItem.PrimaryModelPath, q4Path, StringComparison.OrdinalIgnoreCase),
            "W6 #21: Local Q4 file is still discovered under gemma-4-26b-a4b without claiming canonical Q8 verification");
    }

    static async Task CheckW6Issue15UnknownShardPreflight(string tmpRoot)
    {
        // 1. Real catalog DeepSeek preset now pins all 6 shard sizes and SHA-256 digests.
        var realDs = Catalog.FindById("deepseek-v4.1-flash-1214");
        Check(realDs.BundleFiles.Where(a => a.Required).All(a => a.SizeBytes > 0 && a.HasPinnedSha256) &&
            realDs.RequiredBundleBytes == 300475475709L &&
            realDs.Size == 300475475709L,
            "W6 #15: Real DeepSeek catalog preset pins all 6 required shard sizes and SHA-256 digests (300,475,475,709 B)");

        // 2. Synthetic unknown-size 6-shard group mirroring the original #15 bug (shards 2-6 SizeBytes=0/-1).
        var unknownDs = new Catalog(
            id: "ds-unknown-15", name: "DS Unknown 15", file: "ds-00001-of-00006.gguf",
            source: "org/ds-repo", size: 214748364800L, hash: "",
            tier: Catalog.Tier2, arch: "deepseek41", quant: "UD-IQ2_XXS",
            minB70Cards: 1, recommendedB70Cards: 6, maxB70Cards: 6,
            minVramGiB: 28, fullVramGiB: 180, minHostRamGiB: 192,
            recommendedHostCacheMiB: 2048, recommendedKv: "q8_0", recommendedContext: 32768,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: true, supportsThinking: true,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: new[] {
                new CatalogArtifact("ds-00001-of-00006.gguf", "org/ds-repo", "rev1", "UD-IQ2_XXS", "", 5782086L, "", "main", true),
                new CatalogArtifact("ds-00002-of-00006.gguf", "org/ds-repo", "rev1", "UD-IQ2_XXS", "", 0L, "", "shard", true),
                new CatalogArtifact("ds-00003-of-00006.gguf", "org/ds-repo", "rev1", "UD-IQ2_XXS", "", -1L, "", "shard", true),
                new CatalogArtifact("ds-00004-of-00006.gguf", "org/ds-repo", "rev1", "UD-IQ2_XXS", "", 0L, "", "shard", true),
                new CatalogArtifact("ds-00005-of-00006.gguf", "org/ds-repo", "rev1", "UD-IQ2_XXS", "", 0L, "", "shard", true),
                new CatalogArtifact("ds-00006-of-00006.gguf", "org/ds-repo", "rev1", "UD-IQ2_XXS", "", 0L, "", "engram", true),
                new CatalogArtifact("dspark-ds.gguf", "org/ds-repo", "rev1", "", "", 7976914912L, "", "drafter", false)
            });

        // 2a. Missing Content-Length on HEAD fails closed with unknown_size and 0 GET requests.
        var noLenHandler = new SyntheticBundleHttpHandler {
            OnRequest = _ => FakeLengthResponse(HttpStatusCode.OK, null)
        };
        var missLen = await ModelBundleFetcher.FetchBundleAsync(unknownDs, Path.Combine(tmpRoot, "ds_misslen"), new ModelBundleFetchOptions {
            IncludeOptional = false,
            AvailableFreeBytesOverride = 500L * 1024L * 1024L * 1024L,
            HttpHandler = noLenHandler
        });
        Check(!missLen.Success &&
            missLen.PreflightStatus == "unknown_size" &&
            missLen.Error.Contains("ds-00002-of-00006.gguf") &&
            missLen.Error.Contains("ds-00003-of-00006.gguf") &&
            noLenHandler.GetRequests == 0,
            "W6 #15: Unknown-size shards (0/-1) with missing HEAD Content-Length fail closed without treating as 0 bytes");

        // 2b. HEAD returns real 50 GiB shard lengths -> 3 GiB (req only) and 12 GiB (with optional) BOTH rejected before GET!
        long fiftyGiB = 50L * 1024L * 1024L * 1024L;
        var headLenHandler = new SyntheticBundleHttpHandler {
            OnRequest = _ => FakeLengthResponse(HttpStatusCode.OK, fiftyGiB)
        };
        var rej3GiB = await ModelBundleFetcher.FetchBundleAsync(unknownDs, Path.Combine(tmpRoot, "ds_3gib"), new ModelBundleFetchOptions {
            IncludeOptional = false,
            AvailableFreeBytesOverride = 3L * 1024L * 1024L * 1024L,
            HttpHandler = headLenHandler
        });
        var rej12GiB = await ModelBundleFetcher.FetchBundleAsync(unknownDs, Path.Combine(tmpRoot, "ds_12gib"), new ModelBundleFetchOptions {
            IncludeOptional = true,
            AvailableFreeBytesOverride = 12L * 1024L * 1024L * 1024L,
            HttpHandler = headLenHandler
        });
        Check(!rej3GiB.Success && rej3GiB.PreflightStatus == "insufficient_space" &&
            !rej12GiB.Success && rej12GiB.PreflightStatus == "insufficient_space" &&
            rej12GiB.EstimatedRemainingBytes > rej3GiB.EstimatedRemainingBytes &&
            headLenHandler.GetRequests == 0,
            "W6 #15: HEAD-resolved unknown shards reject 3 GiB (required-only) and 12 GiB (with optional drafter) before any GET");

        // 2c. Optional selection: optional unknown-size drafter is ignored when IncludeOptional=false, rejected when true.
        byte[] okBody = Encoding.UTF8.GetBytes("SHARD-PAYLOAD-OK-15");
        string okSha = Sha256Hex(okBody);
        var optPreset = new Catalog(
            id: "opt-unknown-15", name: "Opt Unknown 15", file: "main.gguf",
            source: "org/opt-repo", size: okBody.Length, hash: "",
            tier: Catalog.Tier1, arch: "qwen3", quant: "Q4_K_M",
            minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
            minVramGiB: 1, fullVramGiB: 1, minHostRamGiB: 4,
            recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 8192,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: new[] {
                new CatalogArtifact("main.gguf", "org/opt-repo", "rev1", "", "", 0L, okSha, "main", true),
                new CatalogArtifact("opt-unknown.gguf", "org/opt-repo", "rev1", "", "", 0L, "", "drafter", false)
            });
        var optHandler = new SyntheticBundleHttpHandler {
            OnRequest = req => {
                if (req.RequestUri.AbsolutePath.EndsWith("opt-unknown.gguf", StringComparison.Ordinal))
                    return FakeLengthResponse(HttpStatusCode.NotFound, null);
                if (req.Method == HttpMethod.Head)
                    return FakeLengthResponse(HttpStatusCode.OK, okBody.Length);
                return FakeLengthResponse(HttpStatusCode.OK, okBody.Length, body: okBody, etagSha: okSha);
            }
        };
        var optTrue = await ModelBundleFetcher.FetchBundleAsync(optPreset, Path.Combine(tmpRoot, "opt_true"), new ModelBundleFetchOptions {
            IncludeOptional = true,
            AvailableFreeBytesOverride = 10L * 1024L * 1024L * 1024L,
            HttpHandler = optHandler
        });
        var optFalse = await ModelBundleFetcher.FetchBundleAsync(optPreset, Path.Combine(tmpRoot, "opt_false"), new ModelBundleFetchOptions {
            IncludeOptional = false,
            AvailableFreeBytesOverride = 10L * 1024L * 1024L * 1024L,
            HttpHandler = optHandler
        });
        Check(!optTrue.Success && optTrue.PreflightStatus == "unknown_size" &&
            optFalse.Success && optFalse.PreflightStatus == "passed" && optFalse.Artifacts.Length == 1,
            "W6 #15: Optional unknown-size artifact blocks when IncludeOptional=true and succeeds when IncludeOptional=false");

        // 2d. Wrong-sized existing file is rejected in preflight (never skipped as 0 bytes, never overwritten!).
        string wrongDir = Path.Combine(tmpRoot, "ds_wrong_existing");
        Directory.CreateDirectory(wrongDir);
        string wrongPath = Path.Combine(wrongDir, "main.gguf");
        byte[] wrongData = Encoding.UTF8.GetBytes("WRONG-SIZE");
        File.WriteAllBytes(wrongPath, wrongData);
        var fixedMain = new Catalog(
            id: "fixed-15", name: "Fixed 15", file: "main.gguf",
            source: "org/f15", size: okBody.Length, hash: "",
            tier: Catalog.Tier1, arch: "qwen3", quant: "Q4_K_M",
            minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
            minVramGiB: 1, fullVramGiB: 1, minHostRamGiB: 4,
            recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 8192,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: new[] {
                new CatalogArtifact("main.gguf", "org/f15", "rev1", "", "", okBody.Length, okSha, "main", true)
            });
        var wrongHandler = new SyntheticBundleHttpHandler { OnRequest = _ => FakeLengthResponse(HttpStatusCode.OK, okBody.Length, body: okBody, etagSha: okSha) };
        var wrongRes = await ModelBundleFetcher.FetchBundleAsync(fixedMain, wrongDir, new ModelBundleFetchOptions {
            AvailableFreeBytesOverride = 10L * 1024L * 1024L * 1024L,
            HttpHandler = wrongHandler
        });
        Check(!wrongRes.Success && wrongRes.PreflightStatus == "existing_mismatch" &&
            wrongHandler.GetRequests == 0 && File.ReadAllBytes(wrongPath).SequenceEqual(wrongData),
            "W6 #15: Wrong-sized existing file fails preflight without skipping as zero or overwriting");

        // 2e. Range-ignored HTTP 200 restart reserves conservative full size and preserves .part on low disk!
        byte[] resumeBody = Encoding.UTF8.GetBytes(new string('Z', 1000));
        string resumeSha = Sha256Hex(resumeBody);
        var resumePreset = new Catalog(
            id: "resume-200-15", name: "Resume 200 15", file: "res.gguf",
            source: "org/r15", size: resumeBody.Length, hash: "",
            tier: Catalog.Tier1, arch: "qwen3", quant: "Q4_K_M",
            minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
            minVramGiB: 1, fullVramGiB: 1, minHostRamGiB: 4,
            recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 8192,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: new[] {
                new CatalogArtifact("res.gguf", "org/r15", "rev1", "", "", resumeBody.Length, resumeSha, "main", true)
            });
        string r200Dir = Path.Combine(tmpRoot, "r200_dl");
        Directory.CreateDirectory(r200Dir);
        string r200Part = Path.Combine(r200Dir, "res.gguf.part");
        byte[] partialBytes = resumeBody.Take(600).ToArray();
        File.WriteAllBytes(r200Part, partialBytes);
        var r200Handler = new SyntheticBundleHttpHandler {
            // Ignores Range header and returns full HTTP 200!
            OnRequest = _ => FakeLengthResponse(HttpStatusCode.OK, resumeBody.Length, body: resumeBody, etagSha: resumeSha)
        };
        // Margin=100, free=600 -> preflight passes (needs 400+100=500 <= 600),
        // then 200 fallback needs full 1000+100=1100 > 600 -> MUST reject & keep .part intact!
        var r200Fail = await ModelBundleFetcher.FetchBundleAsync(resumePreset, r200Dir, new ModelBundleFetchOptions {
            MinFreeDiskMarginBytes = 100,
            AvailableFreeBytesOverride = 600,
            HttpHandler = r200Handler
        });
        Check(!r200Fail.Success && r200Fail.PreflightStatus == "insufficient_space" &&
            r200Fail.Error.Contains("HTTP 200") &&
            File.Exists(r200Part) && File.ReadAllBytes(r200Part).SequenceEqual(partialBytes),
            "W6 #15: Range-ignored HTTP 200 restart reserves full space and preserves partial .part file on low disk");

        // 2f. Dynamic disk shrinkage before second artifact fails closed before writing second file.
        byte[] s1 = Encoding.UTF8.GetBytes("SHARD-ONE-DATA");
        byte[] s2 = Encoding.UTF8.GetBytes("SHARD-TWO-DATA");
        var twoShard = new Catalog(
            id: "two-15", name: "Two 15", file: "s1.gguf",
            source: "org/t15", size: s1.Length + s2.Length, hash: "",
            tier: Catalog.Tier1, arch: "qwen3", quant: "Q4_K_M",
            minB70Cards: 1, recommendedB70Cards: 1, maxB70Cards: 1,
            minVramGiB: 1, fullVramGiB: 1, minHostRamGiB: 4,
            recommendedHostCacheMiB: 256, recommendedKv: "q8_0", recommendedContext: 8192,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: new[] {
                new CatalogArtifact("s1.gguf", "org/t15", "rev1", "", "", s1.Length, Sha256Hex(s1), "main", true),
                new CatalogArtifact("s2.gguf", "org/t15", "rev1", "", "", s2.Length, Sha256Hex(s2), "shard", true)
            });
        int freeChecks = 0;
        var dynHandler = new SyntheticBundleHttpHandler {
            OnRequest = req => req.RequestUri.AbsolutePath.EndsWith("s1.gguf", StringComparison.Ordinal)
                ? FakeLengthResponse(HttpStatusCode.OK, s1.Length, body: s1, etagSha: Sha256Hex(s1))
                : FakeLengthResponse(HttpStatusCode.OK, s2.Length, body: s2, etagSha: Sha256Hex(s2))
        };
        string dynDir = Path.Combine(tmpRoot, "dyn_dl");
        var dynFail = await ModelBundleFetcher.FetchBundleAsync(twoShard, dynDir, new ModelBundleFetchOptions {
            MinFreeDiskMarginBytes = 100,
            AvailableFreeBytesProvider = () => ++freeChecks >= 3 ? 10L : 10000L,
            HttpHandler = dynHandler
        });
        Check(!dynFail.Success && dynFail.PreflightStatus == "insufficient_space" &&
            File.Exists(Path.Combine(dynDir, "s1.gguf")) &&
            !File.Exists(Path.Combine(dynDir, "s2.gguf")),
            "W6 #15: Free-space recheck before streaming each artifact catches mid-bundle disk drop");

        // 2g. Adequate space success with HEAD-resolved length.
        var okSix = new Catalog(
            id: "six-ok-15", name: "Six OK 15", file: "ds-00001-of-00006.gguf",
            source: "org/s6", size: 0, hash: "",
            tier: Catalog.Tier2, arch: "deepseek41", quant: "UD-IQ2_XXS",
            minB70Cards: 1, recommendedB70Cards: 6, maxB70Cards: 6,
            minVramGiB: 28, fullVramGiB: 180, minHostRamGiB: 192,
            recommendedHostCacheMiB: 2048, recommendedKv: "q8_0", recommendedContext: 32768,
            supportsDFlash: false, supportsOmni: false, supportsVision: false, supportsTools: false, supportsThinking: false,
            minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease, hardwareNote: "test",
            bundleFiles: Enumerable.Range(1, 6).Select(i =>
                new CatalogArtifact("ds-0000" + i + "-of-00006.gguf", "org/s6", "rev1", "UD-IQ2_XXS", "", 0L, "", i == 1 ? "main" : "shard", true)).ToArray());
        var okSixPayloads = Enumerable.Range(1, 6).ToDictionary(
            i => "ds-0000" + i + "-of-00006.gguf",
            i => Encoding.UTF8.GetBytes("SIX-SHARD-" + i + "-CONTENT"),
            StringComparer.Ordinal);
        var okSixHandler = new SyntheticBundleHttpHandler {
            OnRequest = req => {
                string fn = Path.GetFileName(req.RequestUri.AbsolutePath);
                byte[] b = okSixPayloads[fn];
                return req.Method == HttpMethod.Head
                    ? FakeLengthResponse(HttpStatusCode.OK, b.Length)
                    : FakeLengthResponse(HttpStatusCode.OK, b.Length, body: b, etagSha: Sha256Hex(b));
            }
        };
        var okSixRes = await ModelBundleFetcher.FetchBundleAsync(okSix, Path.Combine(tmpRoot, "six_ok"), new ModelBundleFetchOptions {
            MinFreeDiskMarginBytes = 1024,
            AvailableFreeBytesOverride = 100000,
            HttpHandler = okSixHandler
        });
        Check(okSixRes.Success && okSixRes.PreflightStatus == "passed" &&
            okSixRes.Artifacts.Length == 6 && okSixHandler.HeadRequests == 6 && okSixHandler.GetRequests == 6,
            "W6 #15: Adequate-space 6-shard bundle resolves lengths via bodyless HEAD and downloads/verifies all 6 shards");
    }

    static async Task CheckW6Issue16HardwareFitAndMultiCard(string tmpRoot)
    {
        // 1. FormatCardsArg and BuildUniversalServerLaunch multi-card validation
        Check(WindowsEngineRuntime.FormatCardsArg(new[] { 0 }) == "0" &&
            WindowsEngineRuntime.FormatCardsArg(new[] { 0, 1 }) == "0,1" &&
            WindowsEngineRuntime.FormatCardsArg(new[] { 0, 1, 2, 3, 4, 5 }) == "0,1,2,3,4,5" &&
            WindowsEngineRuntime.FormatCardsArg(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }) == "0,1,2,3,4,5,6,7",
            "W6 #16: FormatCardsArg formats 1..8 distinct indices as comma-separated --cards values");

        bool dupRejected = false, emptyRejected = false, nineRejected = false, negRejected = false;
        try { WindowsEngineRuntime.FormatCardsArg(new[] { 0, 0 }); } catch (ArgumentException) { dupRejected = true; }
        try { WindowsEngineRuntime.FormatCardsArg(Array.Empty<int>()); } catch (ArgumentOutOfRangeException) { emptyRejected = true; }
        try { WindowsEngineRuntime.FormatCardsArg(Enumerable.Range(0, 9)); } catch (ArgumentOutOfRangeException) { nineRejected = true; }
        try { WindowsEngineRuntime.FormatCardsArg(new[] { -1 }); } catch (ArgumentOutOfRangeException) { negRejected = true; }
        Check(dupRejected && emptyRejected && nineRejected && negRejected,
            "W6 #16: FormatCardsArg rejects duplicate, empty, >8, and negative card indices");

        // Setup synthetic verified engine + models
        string zipPath = Path.Combine(tmpRoot, "w6-g31-v212.zip");
        string engRoot = Path.Combine(tmpRoot, "eng_w6");
        CreateSyntheticWin11BundleZip(zipPath, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31");
        Check((await WindowsEngineInstaller.InstallFromZipAsync(zipPath, engRoot)).Success, "W6 #16 setup: install synthetic v2.12 engine");

        var oneB70 = new ArcGpuProbeResult { Adapters = new[] { MakeHealthyB70(0) }, Recommended = MakeHealthyB70(0) };
        var twoB70 = new ArcGpuProbeResult { Adapters = new[] { MakeHealthyB70(0), MakeHealthyB70(1) }, Recommended = MakeHealthyB70(0) };
        var sixB70 = new ArcGpuProbeResult { Adapters = Enumerable.Range(0, 6).Select(MakeHealthyB70).ToArray(), Recommended = MakeHealthyB70(0) };

        // Direct BuildUniversalServerLaunch multi-card argv check
        var psiMulti = WindowsEngineRuntime.BuildUniversalServerLaunch(
            "python", Path.Combine(tmpRoot, "srv.py"), Path.Combine(tmpRoot, "arcane.exe"), Path.Combine(tmpRoot, "m.gguf"),
            cards: new[] { 0, 1, 2, 3, 4, 5 }, validatePaths: false);
        Check(psiMulti.Arguments.Contains("--cards 0,1,2,3,4,5"),
            "W6 #16: BuildUniversalServerLaunch emits exact comma-separated --cards 0,1,2,3,4,5");

        // DeepSeek: 1x32+64GiB fail, 6x32+64GiB EP6 verified_receipt, 1x32+200GiB hybrid estimate
        string dsDir = Path.Combine(tmpRoot, "ds_w6");
        for (int i = 1; i <= 6; i++)
            WriteMinimalGgufFile(Path.Combine(dsDir, "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-0000" + i + "-of-00006.gguf"), "deepseek41");
        var dsFail = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "deepseek-v4.1-flash-1214", engRoot, new[] { dsDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        var dsEp6 = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "deepseek-v4.1-flash-1214", engRoot, new[] { dsDir }, gpuProbeOverride: sixB70, hostRamGiBOverride: 64.0);
        var dsOffload = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "deepseek-v4.1-flash-1214", engRoot, new[] { dsDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 200.0);
        Check(!dsFail.Success && dsFail.StartInfo == null && dsFail.Error.Contains("220 GiB") &&
            dsEp6.Success && dsEp6.Topology == "ep6" && dsEp6.QualificationStatus == "verified_receipt" &&
            dsEp6.StartInfo.Arguments.Contains("--cards 0,1,2,3,4,5") &&
            dsOffload.Success && dsOffload.Topology == "hybrid_host_offload" && dsOffload.QualificationStatus == "estimate" &&
            dsOffload.StartInfo.Arguments.Contains("--cards 0 "),
            "W6 #16: DeepSeek fails 1x32+64GiB, emits EP6 --cards 0,1,2,3,4,5 on 6xB70, and labels 1x32+200GiB as estimate offload");

        // Gemma 26B: 1-card Q4 estimate vs 2-card Q8 TP2 verified_receipt vs 1-card Q8 >32K reject / <=32K estimate
        string gemmaQ4Dir = Path.Combine(tmpRoot, "gemma_q4_w6");
        WriteMinimalGgufFile(Path.Combine(gemmaQ4Dir, "gemma-4-26b-a4b-Q4_K_M.gguf"), "gemma4");
        string gemmaQ8Dir = Path.Combine(tmpRoot, "gemma_q8_w6");
        WriteMinimalGgufFile(Path.Combine(gemmaQ8Dir, "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf"), "gemma4");

        var gemma1Q4 = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ4Dir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        var gemma2Q8 = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ8Dir }, gpuProbeOverride: twoB70, hostRamGiBOverride: 64.0);
        var gemma1Q865k = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ8Dir }, contextLength: 65536, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        var gemma1Q816k = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ8Dir }, contextLength: 16384, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        Check(gemma1Q4.Success && gemma1Q4.ActualVariant == "Q4_K_M" && gemma1Q4.Topology == "single" &&
            gemma1Q4.QualificationStatus == "estimate" && gemma1Q4.StartInfo.Arguments.Contains("--cards 0 ") &&
            gemma2Q8.Success && gemma2Q8.ActualVariant == "UD-Q8_K_XL" && gemma2Q8.Topology == "tp2" &&
            gemma2Q8.QualificationStatus == "verified_receipt" && gemma2Q8.StartInfo.Arguments.Contains("--cards 0,1 ") &&
            !gemma1Q865k.Success && gemma1Q865k.StartInfo == null && gemma1Q865k.Error.Contains("3fc84dced") &&
            gemma1Q816k.Success && gemma1Q816k.QualificationStatus == "estimate" && gemma1Q816k.Warnings.Any(w => w.Contains("5e49dea0")),
            "W6 #16: Gemma 26B distinguishes 1-card Q4 estimate, 2-card Q8 TP2 verified_receipt, 1-card Q8 >32K reject, and <=32K estimate");

        // Qwen4 35B-A3B: XeBit4 verified receipt vs downloaded 33.751 GiB UD-Q4_K_XL estimate (never inherits 472.53 t/s!)
        string q4XeDir = Path.Combine(tmpRoot, "q4_xe_w6");
        WriteMinimalGgufFile(Path.Combine(q4XeDir, "Qwen4-35B-A3B-XeBit4.gguf"), "qwen4exp");
        string q4UdDir = Path.Combine(tmpRoot, "q4_ud_w6");
        WriteMinimalGgufFile(Path.Combine(q4UdDir, "Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf"), "qwen4exp");
        WriteMinimalGgufFile(Path.Combine(q4UdDir, "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"), "qwen4exp");

        var q4XePlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "qwen4-35b-a3b", engRoot, new[] { q4XeDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        var q4UdPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "qwen4-35b-a3b", engRoot, new[] { q4UdDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        var q4UdLowRam = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "qwen4-35b-a3b", engRoot, new[] { q4UdDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 8.0);
        Check(q4XePlan.Success && q4XePlan.ActualVariant == "XeBit4" && q4XePlan.QualificationStatus == "verified_receipt" &&
            q4UdPlan.Success && q4UdPlan.ActualVariant == "UD-Q4_K_XL" &&
            q4UdPlan.ActualModelBytes == 36239364384L &&
            q4UdPlan.QualificationStatus == "estimate" &&
            q4UdPlan.Topology == "hybrid_host_offload" &&
            q4UdPlan.Warnings.Any(w => w.Contains("4ed8b483") && w.Contains("472.53")) &&
            !q4UdLowRam.Success && q4UdLowRam.StartInfo == null,
            "W6 #16: Qwen4 distinguishes XeBit4 verified receipt from 33.751 GiB UD-Q4_K_XL shards and blocks insufficient RAM");

        // Invalid explicit card overrides fail closed with StartInfo == null.
        var badIdx = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ8Dir }, gpuProbeOverride: oneB70, cards: new[] { 0, 1 }, hostRamGiBOverride: 64.0);
        var overMax = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ8Dir }, gpuProbeOverride: sixB70, cards: new[] { 0, 1, 2 }, hostRamGiBOverride: 64.0);
        var dupCard = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "gemma-4-26b-a4b", engRoot, new[] { gemmaQ8Dir }, gpuProbeOverride: twoB70, cards: new[] { 0, 0 }, hostRamGiBOverride: 64.0);
        Check(!badIdx.Success && badIdx.StartInfo == null &&
            !overMax.Success && overMax.StartInfo == null &&
            !dupCard.Success && dupCard.StartInfo == null,
            "W6 #16: Invalid, out-of-range, over-max, and duplicate explicit --cards fail closed with no ProcessStartInfo");
    }

    static async Task CheckW6Issue12FirstRunStarter(string tmpRoot)
    {
        var flagship0 = Catalog.Choices[0];
        var starter = Catalog.FindCompactStarter();
        var reordered = Catalog.Choices.Reverse().ToArray();
        var starterLast = Catalog.Choices.Where(c => c != starter).Concat(new[] { starter }).ToArray();
        var noStarter = Catalog.Choices.Where(c => c.Tier != Catalog.TierCompact).ToArray();

        // 1. Flagship at index 0 stays unpinned and Fetch still fails closed.
        bool fetchRejected = false;
        try { await flagship0.Fetch(tmpRoot, null, CancellationToken.None); }
        catch (InvalidOperationException) { fetchRejected = true; }
        Check(flagship0.Id == "qwen4-35b-a3b" &&
            !flagship0.CanDirectDownload &&
            fetchRejected &&
            starter != null &&
            starter.Id == Catalog.CompactStarterId &&
            starter.CanDirectDownload,
            "W6 #12: Index 0 flagship stays non-direct-downloadable with digest refusal intact while FindCompactStarter selects Qwen3 0.6B");

        // 2. Order-independent starter lookup & TaskAdvice.Setup for both Xe-LPG (1) and B70 (2).
        Check(Catalog.FindCompactStarter(reordered) == starter &&
            Catalog.FindCompactStarter(starterLast) == starter &&
            Catalog.FindCompactStarter(noStarter) == null &&
            TaskAdvice.Setup(true, 1, false, starterLast).Contains(starter.Name) &&
            !TaskAdvice.Setup(true, 1, false, starterLast).Contains(flagship0.Name) &&
            TaskAdvice.Setup(true, 2, false, reordered).Contains(starter.Name) &&
            TaskAdvice.Setup(true, 2, false, reordered).Contains("experimental") &&
            TaskAdvice.Setup(true, 1, false, noStarter).Contains("verified bundle"),
            "W6 #12: FindCompactStarter and TaskAdvice.Setup ignore catalog order for Xe-LPG and B70 and degrade cleanly when absent");

        // 3. Library action contract: only pinned standalone compact starter gets enabled Download / Download and open.
        string startLabel = Catalog.DescribeLibraryAction(starter, false, true, out bool startEn, out string startSuffix);
        string localLabel = Catalog.DescribeLibraryAction(starter, true, false, out bool localEn, out _);
        string flagLabel = Catalog.DescribeLibraryAction(flagship0, false, false, out bool flagEn, out string flagSuffix);
        var ajax = Catalog.FindById("ajax-9b");
        string ajaxLabel = Catalog.DescribeLibraryAction(ajax, false, false, out bool ajaxEn, out _);
        Check(startLabel == "Download and open" && startEn && startSuffix == "" &&
            localLabel == "Found locally" && !localEn &&
            flagLabel == "Use bundle / local" && !flagEn && flagSuffix.Contains("verified bundle") &&
            !ajax.CanDirectDownload && ajaxLabel == "Use bundle / local" && !ajaxEn,
            "W6 #12: Library action enables download only for pinned standalone compact starter and guides flagships (incl. Ajax-9B) to bundle/local/server");

        // 4. Actual WPF Library rows confirm flagships are disabled and Qwen3 0.6B stays enabled.
        string uiDir = Path.Combine(tmpRoot, "ui_w6_12");
        Directory.CreateDirectory(uiDir);
        var prefs = new Preferences(Path.Combine(uiDir, "settings.txt"), @"Software\ArcaneNoInstallTest") { CreationsRoot = Path.Combine(uiDir, "files") };
        var chat = new ChatWindow(prefs);
        try {
            chat.ShowLibrary(true);
            await chat.Scan();
            var catalogPanel = (StackPanel)chat.Window.FindName("CatalogRows");
            var buttons = catalogPanel.Children.OfType<Border>()
                .Select(b => (Button)((DockPanel)b.Child).Children[0])
                .ToArray();
            var q4Btn = buttons.FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "Fetch-" + flagship0.FileName);
            var starterBtn = buttons.FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "Fetch-" + starter.FileName);
            string notice = ((TextBlock)chat.Window.FindName("Notice"))?.Text ?? "";
            string diag = "count=" + buttons.Length +
                " q4=" + (q4Btn == null ? "null" : (q4Btn.IsEnabled + ":" + q4Btn.Content)) +
                " starter=" + (starterBtn == null ? "null" : (starterBtn.IsEnabled + ":" + starterBtn.Content)) +
                " notice=" + notice;
            bool starterPresentLocally = Gguf.Find(Gguf.Roots()).Any(p =>
                string.Equals(Path.GetFileName(p), starter.FileName, StringComparison.OrdinalIgnoreCase) &&
                new FileInfo(p).Length == starter.Size);
            bool starterOk = starterBtn != null && (starterPresentLocally
                ? (!starterBtn.IsEnabled && starterBtn.Content.ToString() == "Found locally")
                : (starterBtn.IsEnabled && (starterBtn.Content.ToString() == "Download" || starterBtn.Content.ToString() == "Download and open")));
            Check(q4Btn != null && !q4Btn.IsEnabled && q4Btn.Content.ToString() == "Use bundle / local" && starterOk,
                "W6 #12: WPF Library disables unpinned flagship Download button while handling Qwen3 0.6B starter accurately (" + diag + ")");
        } finally {
            chat.Window.Close();
        }
    }

    static async Task CheckW6CompanionLoraAndCatalogPins(string tmpRoot)
    {
        // 1. qwen3.8-27b catalog pin + supportsVision drift fix
        var q38 = Catalog.FindById("qwen3.8-27b");
        var q38Main = q38.BundleFiles.First(a => a.Role == "main");
        var q38Vis = q38.BundleFiles.First(a => a.Role == "vision");
        Check(q38.SupportsVision &&
            q38.Size == 16564259744L &&
            q38Main.SizeBytes == 16564259744L &&
            q38Main.Sha256 == "1bce504dfecd84153666928a41d8a66706f0158d3a317bc519b672819d7dc529" &&
            q38Vis.SizeBytes == 931146432L &&
            q38Vis.Sha256 == "83ee4f4f205fa514161778c41df1ea14144faa0f713510893b63c2395f5c2d53",
            "W6 companion: qwen3.8-27b pins exact 16.56 GB main + mmproj-BF16 SHA-256 and enables SupportsVision");

        // 2. Setup v2.12 engine for Ajax-9B auto-attach & SkyCUA double-lora guard
        string zipPath = Path.Combine(tmpRoot, "w6-lora-v212.zip");
        string engRoot = Path.Combine(tmpRoot, "eng_w6_lora");
        CreateSyntheticWin11BundleZip(zipPath, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31");
        Check((await WindowsEngineInstaller.InstallFromZipAsync(zipPath, engRoot)).Success, "W6 companion setup: install v2.12 engine");
        var oneB70 = new ArcGpuProbeResult { Adapters = new[] { MakeHealthyB70(0) }, Recommended = MakeHealthyB70(0) };

        // 2a. Ajax-9B complete -> preferLora unset (null) auto-attaches required --lora (default scale 1.0, no :2.0) + --vision!
        string ajaxFullDir = Path.Combine(tmpRoot, "ajax_full_w6");
        WriteMinimalGgufFile(Path.Combine(ajaxFullDir, "ajax-base-Q4_K_M.gguf"), "qwen35");
        WriteMinimalGgufFile(Path.Combine(ajaxFullDir, "ajax-adapter-f32.gguf"), "qwen35");
        WriteMinimalGgufFile(Path.Combine(ajaxFullDir, "mmproj-ajax-f16.gguf"), "clip");
        var ajaxAuto = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "ajax-9b", engRoot, new[] { ajaxFullDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        var ajaxOptOut = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "ajax-9b", engRoot, new[] { ajaxFullDir }, gpuProbeOverride: oneB70, preferLora: false, hostRamGiBOverride: 64.0);
        Check(ajaxAuto.Success && ajaxAuto.LoraSpecs.Length == 1 &&
            ajaxAuto.StartInfo.Arguments.Contains("--lora ") &&
            !ajaxAuto.StartInfo.Arguments.Contains(":2") &&
            ajaxAuto.StartInfo.Arguments.Contains("--vision ") &&
            ajaxOptOut.Success && ajaxOptOut.LoraSpecs.Length == 0 &&
            !ajaxOptOut.StartInfo.Arguments.Contains("--lora "),
            "W6 companion: preferLora=null auto-attaches mandatory role=lora + vision while explicit preferLora=false opts out");

        // 2b. Ajax-9B missing mandatory ajax-adapter-f32.gguf -> IsPrimaryReady=false & launch refused (never bare base!)
        string ajaxBareDir = Path.Combine(tmpRoot, "ajax_bare_w6");
        WriteMinimalGgufFile(Path.Combine(ajaxBareDir, "ajax-base-Q4_K_M.gguf"), "qwen35");
        WriteMinimalGgufFile(Path.Combine(ajaxBareDir, "mmproj-ajax-f16.gguf"), "clip");
        var ajaxBareReady = ModelBundleFetcher.InspectBundleReadiness(Catalog.FindById("ajax-9b"), ajaxBareDir);
        var ajaxBarePlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
            "ajax-9b", engRoot, new[] { ajaxBareDir }, gpuProbeOverride: oneB70, hostRamGiBOverride: 64.0);
        Check(!ajaxBareReady.IsPrimaryReady &&
            ajaxBareReady.MissingRequiredFiles.Contains("ajax-adapter-f32.gguf") &&
            !ajaxBarePlan.Success && ajaxBarePlan.StartInfo == null &&
            ajaxBarePlan.Error.Contains("ajax-adapter-f32.gguf"),
            "W6 companion: Missing mandatory role=lora blocks IsPrimaryReady and refuses bare-base launch");

        // 2c. Pre-merged SkyCUA double-apply guard (direct helper + BuildVerifiedLaunchPlan guard path)
        string skyDir = Path.Combine(tmpRoot, "skycua_merged_w6");
        string skyMergedFile = Path.Combine(skyDir, "SkyCUA-27B-UD-Q4_K_M.gguf");
        WriteMinimalGgufFile(skyMergedFile, "qwen35");
        var skyLoraPath = Path.Combine(skyDir, "SkyCUA-27B-LoRA-F16.gguf");
        WriteMinimalGgufFile(skyLoraPath, "qwen35");
        string guardErr = ArcaneOnboardingService.CheckLoraDoubleApplyGuard(skyMergedFile, new[] { skyLoraPath });
        string q38Ok = ArcaneOnboardingService.CheckLoraDoubleApplyGuard(Path.Combine(skyDir, "Qwen3.8-27B-UD-Q4_K_M.gguf"), new[] { skyLoraPath });
        string emptyOk = ArcaneOnboardingService.CheckLoraDoubleApplyGuard(skyMergedFile, Array.Empty<string>());
        Check(guardErr != null && guardErr.Contains("Double-apply guard") &&
            q38Ok == null && emptyOk == null &&
            Catalog.IsPreMergedSkyCuaModel(skyMergedFile) &&
            Catalog.IsPreMergedSkyCuaModel("SkyCUA-27B-UD-Q6_K.gguf") &&
            Catalog.IsPreMergedSkyCuaModel("SkyCUA-27B-UD-IQ4_XS.gguf") &&
            !Catalog.IsPreMergedSkyCuaModel("SkyCUA-27B-LoRA-F16.gguf") &&
            !Catalog.IsPreMergedSkyCuaModel("Qwen3.8-27B-UD-Q4_K_M.gguf"),
            "W6 companion: SkyCUA pre-merged double-LoRA guard rejects --lora on pre-merged UD quants while allowing unmerged base");
    }
}
