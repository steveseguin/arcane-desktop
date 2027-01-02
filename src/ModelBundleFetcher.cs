using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class ModelArtifactDownloadResult
    {
        internal string FileName { get; set; }
        internal string Role { get; set; }
        internal string LocalPath { get; set; }
        internal long Bytes { get; set; }
        internal string VerifiedSha256 { get; set; }
        internal string VerificationSource { get; set; } // "pinned" | "hf_lfs_etag" | "existing_verified"
        internal bool ResumedFromPart { get; set; }
        internal bool SkippedExisting { get; set; }
    }

    internal sealed class ModelBundleReadiness
    {
        internal string PresetId { get; set; }
        internal string Directory { get; set; }
        internal string PrimaryModelPath { get; set; }
        internal string[] ShardPaths { get; set; } = Array.Empty<string>();
        internal string DrafterPath { get; set; }
        internal string[] LoraPaths { get; set; } = Array.Empty<string>();
        internal string VisionPath { get; set; }
        internal string AudioPath { get; set; }
        internal string[] TtsPaths { get; set; } = Array.Empty<string>();
        internal string Token2WavDirectory { get; set; }
        internal bool IsPrimaryReady { get; set; }
        internal bool HasDrafter { get; set; }
        internal bool HasLora { get; set; }
        internal bool HasVision { get; set; }
        internal bool HasAudio { get; set; }
        internal bool HasTts { get; set; }
        internal bool HasToken2Wav { get; set; }
        internal bool IsOmni4TowerReady => IsPrimaryReady && HasVision && HasAudio && HasTts && HasToken2Wav;
        internal string[] MissingRequiredFiles { get; set; } = Array.Empty<string>();
        internal string[] MissingOptionalFiles { get; set; } = Array.Empty<string>();
    }

    internal sealed class ModelBundleFetchResult
    {
        internal bool Success { get; set; }
        internal string PresetId { get; set; }
        internal string TargetDirectory { get; set; }
        internal string PreflightStatus { get; set; } = ""; // "passed" | "insufficient_space" | "unknown_size" | "existing_mismatch" | "error"
        internal long EstimatedRemainingBytes { get; set; }
        internal long RequiredFreeBytesWithMargin { get; set; }
        internal ModelArtifactDownloadResult[] Artifacts { get; set; } = Array.Empty<ModelArtifactDownloadResult>();
        internal ModelBundleReadiness Readiness { get; set; }
        internal string Error { get; set; }
    }

    internal sealed class ModelBundleFetchOptions
    {
        internal string BaseOrigin { get; set; } = "https://huggingface.co";
        internal bool IncludeOptional { get; set; } = true;
        internal long MinFreeDiskMarginBytes { get; set; } = ModelBundleFetcher.DefaultFreeDiskMarginBytes;
        internal long? AvailableFreeBytesOverride { get; set; }
        internal Func<long> AvailableFreeBytesProvider { get; set; }
        internal bool AllowHeadSizeProbe { get; set; } = true;
        internal HttpMessageHandler HttpHandler { get; set; }
    }

    internal sealed class LocalImportedModel
    {
        internal string PrimaryPath { get; set; }
        internal string FileName { get; set; }
        internal string Directory { get; set; }
        internal string Architecture { get; set; }
        internal long TotalBytes { get; set; }
        internal string MatchedPresetId { get; set; }
        internal string MatchedPresetName { get; set; }
        internal string[] ShardPaths { get; set; } = Array.Empty<string>();
        internal int ExpectedShardCount { get; set; } = 1;
        internal bool ShardSetValid { get; set; } = true;
        internal string ShardWarning { get; set; }
        internal bool ShardsComplete =>
            ExpectedShardCount >= 1 &&
            ShardSetValid &&
            ShardPaths != null &&
            ShardPaths.Length == ExpectedShardCount;
        internal string DrafterPath { get; set; }
        internal string[] LoraPaths { get; set; } = Array.Empty<string>();
        internal string VisionPath { get; set; }
        internal string AudioPath { get; set; }
        internal string[] TtsPaths { get; set; } = Array.Empty<string>();
        internal string Token2WavDirectory { get; set; }
        internal bool HasDrafter => !string.IsNullOrEmpty(DrafterPath);
        internal bool HasLora => LoraPaths != null && LoraPaths.Length > 0;
        internal bool HasVision => !string.IsNullOrEmpty(VisionPath);
        internal bool IsOmni4TowerReady =>
            ShardsComplete &&
            !string.IsNullOrEmpty(VisionPath) &&
            !string.IsNullOrEmpty(AudioPath) &&
            TtsPaths.Length >= 2 &&
            !string.IsNullOrEmpty(Token2WavDirectory);
    }

    internal sealed class LocalModelScanResult
    {
        internal string RootDirectory { get; set; }
        internal LocalImportedModel[] Models { get; set; } = Array.Empty<LocalImportedModel>();
        internal int ScannedFiles { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
    }

    // Fail-closed, resumable multi-artifact Hugging Face model bundle fetcher.
    // Supports HTTP Range resume on .part files, streaming SHA-256 verification against
    // pinned digests OR strict 64-hex HF LFS ETags (X-Linked-ETag / strong ETag),
    // pre-download >=2 GiB free-disk margin enforcement, and bundle completeness checks.
    internal static class ModelBundleFetcher
    {
        internal const long DefaultFreeDiskMarginBytes = 2L * 1024L * 1024L * 1024L; // 2 GiB safety margin

        static readonly Regex Hex64Pattern = new Regex(
            @"^[0-9a-fA-F]{64}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ContentRangePattern = new Regex(
            @"^bytes\s+(\d+)-(\d+)/(\d+|\*)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static bool IsNonEmptyFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            try { return new FileInfo(path).Length > 0; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static bool IsAllowedOrigin(string origin, out Uri uri, out string error)
        {
            uri = null;
            error = null;
            if (string.IsNullOrWhiteSpace(origin) || !Uri.TryCreate(origin.Trim(), UriKind.Absolute, out uri)) {
                error = "Model download origin must be an absolute URI.";
                return false;
            }
            if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback)
                return true;
            error = "Refusing insecure non-HTTPS model download origin (only https:// or loopback http:// is allowed).";
            return false;
        }

        // Extracts a strict 64-hex SHA-256 from Hugging Face X-Linked-ETag or strong ETag headers.
        // Rejects weak ETags (W/...) and non-64-hex values (fail-closed).
        internal static bool TryExtractVerifiedLfsSha256(HttpResponseMessage response, out string sha256)
        {
            sha256 = null;
            if (response == null) return false;

            if (response.Headers.TryGetValues("X-Linked-ETag", out IEnumerable<string> linked)) {
                foreach (string raw in linked) {
                    if (TryParseStrongSha256Tag(raw, out sha256))
                        return true;
                }
            }

            if (response.Headers.ETag != null && !response.Headers.ETag.IsWeak) {
                if (TryParseStrongSha256Tag(response.Headers.ETag.Tag, out sha256))
                    return true;
            }

            if (response.Headers.TryGetValues("ETag", out IEnumerable<string> etags)) {
                foreach (string raw in etags) {
                    if (TryParseStrongSha256Tag(raw, out sha256))
                        return true;
                }
            }

            return false;
        }

        internal static bool TryParseStrongSha256Tag(string raw, out string sha256)
        {
            sha256 = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
                return false; // Weak ETags are never accepted as cryptographic file digests.
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
                s = s.Substring(1, s.Length - 2).Trim();
            if (!Hex64Pattern.IsMatch(s)) return false;
            sha256 = s.ToLowerInvariant();
            return true;
        }

        internal static string ComputeFileSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path)) {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            }
        }

        static long SaturatingAdd(long a, long b)
        {
            if (a < 0) a = 0;
            if (b < 0) b = 0;
            return a > long.MaxValue - b ? long.MaxValue : a + b;
        }

        static bool HasSafeRelativePath(string rel)
        {
            if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) ||
                rel.IndexOf(':') >= 0 || rel.Any(char.IsControl))
                return false;
            string[] segs = rel.Split('/', '\\');
            for (int i = 0; i < segs.Length; i++) {
                string seg = segs[i];
                if (seg == ".." || SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(seg))
                    return false;
            }
            return true;
        }

        static string SafeArtifactDestPath(string targetRoot, CatalogArtifact artifact)
        {
            if (artifact == null || string.IsNullOrWhiteSpace(artifact.FileName))
                throw new InvalidDataException("Artifact filename is missing.");
            string rel = artifact.RelativeLocalPath;
            if (!HasSafeRelativePath(rel))
                throw new InvalidDataException("Unsafe relative path in artifact metadata: " + rel);
            string fullRoot = Path.GetFullPath(targetRoot);
            string prefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string fullDest = Path.GetFullPath(Path.Combine(fullRoot, rel));
            if (!fullDest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Artifact destination escapes target directory: " + rel);
            return fullDest;
        }

        static string ResolveExistingLocalArtifact(string targetRoot, CatalogArtifact artifact)
        {
            string primary = SafeArtifactDestPath(targetRoot, artifact);
            if (IsNonEmptyFile(primary)) return primary;
            string fullRoot = Path.GetFullPath(targetRoot);
            string prefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            // Also check flat targetRoot if artifact has a LocalSubdir (e.g., user placed files flat).
            if (!string.IsNullOrEmpty(artifact.LocalSubdir) && HasSafeRelativePath(artifact.FileName)) {
                string flat = Path.GetFullPath(Path.Combine(fullRoot, artifact.FileName));
                if (flat.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsNonEmptyFile(flat))
                    return flat;
            }
            if (artifact.LocalAliases != null) {
                foreach (string alias in artifact.LocalAliases) {
                    if (!HasSafeRelativePath(alias)) continue;
                    string cand = Path.GetFullPath(Path.Combine(fullRoot, alias));
                    if (cand.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsNonEmptyFile(cand))
                        return cand;
                }
            }
            return null;
        }

        internal static ModelBundleReadiness InspectBundleReadiness(Catalog preset, string directory)
        {
            var r = new ModelBundleReadiness {
                PresetId = preset?.Id ?? "",
                Directory = string.IsNullOrWhiteSpace(directory) ? "" : Path.GetFullPath(directory)
            };
            if (preset == null || string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return r;

            var shards = new List<string>();
            var loras = new List<string>();
            var tts = new List<string>();
            var missingReq = new List<string>();
            var missingOpt = new List<string>();
            var dflashExpected = 0;
            var dflashFound = 0;
            string dflashDir = null;
            var token2WavExpected = 0;
            var token2WavFound = 0;
            string token2WavDir = null;

            foreach (var art in preset.BundleFiles ?? Array.Empty<CatalogArtifact>()) {
                if (art.Role == "dflash") dflashExpected++;
                if (art.Role == "token2wav") token2WavExpected++;

                string found = ResolveExistingLocalArtifact(r.Directory, art);
                if (found == null) {
                    if (art.Required) missingReq.Add(art.RelativeLocalPath);
                    else missingOpt.Add(art.RelativeLocalPath);
                    continue;
                }

                switch (art.Role) {
                    case "main":
                        r.PrimaryModelPath = found;
                        shards.Insert(0, found);
                        break;
                    case "shard":
                    case "engram":
                        shards.Add(found);
                        break;
                    case "drafter":
                        r.DrafterPath = found;
                        r.HasDrafter = true;
                        break;
                    case "dflash":
                        dflashFound++;
                        dflashDir = Path.GetDirectoryName(found);
                        break;
                    case "lora":
                        loras.Add(found);
                        r.HasLora = true;
                        break;
                    case "vision":
                        r.VisionPath = found;
                        r.HasVision = true;
                        break;
                    case "audio":
                        r.AudioPath = found;
                        r.HasAudio = true;
                        break;
                    case "tts":
                        tts.Add(found);
                        break;
                    case "token2wav":
                        token2WavFound++;
                        token2WavDir = Path.GetDirectoryName(found);
                        break;
                }
            }

            if (dflashExpected > 0 && dflashFound >= dflashExpected && !string.IsNullOrEmpty(dflashDir)) {
                r.DrafterPath = dflashDir;
                r.HasDrafter = true;
            }
            int ttsExpected = (preset.BundleFiles ?? Array.Empty<CatalogArtifact>()).Count(a => a.Role == "tts");
            if (ttsExpected > 0 && tts.Count >= ttsExpected)
                r.HasTts = true;
            if (token2WavExpected > 0 && token2WavFound >= token2WavExpected && !string.IsNullOrEmpty(token2WavDir)) {
                r.Token2WavDirectory = token2WavDir;
                r.HasToken2Wav = true;
            }

            // Require ALL required artifacts (incl. mandatory role="lora" / "vision" sidecars),
            // so callers never silently launch a bare base model missing its required adapter.
            bool allPrimaryPartsPresent = (preset.BundleFiles ?? Array.Empty<CatalogArtifact>())
                .Where(a => a.Required)
                .All(a => ResolveExistingLocalArtifact(r.Directory, a) != null);

            r.IsPrimaryReady = !string.IsNullOrEmpty(r.PrimaryModelPath) && allPrimaryPartsPresent;
            r.ShardPaths = shards.ToArray();
            r.LoraPaths = loras.ToArray();
            r.TtsPaths = tts.ToArray();
            r.MissingRequiredFiles = missingReq.ToArray();
            r.MissingOptionalFiles = missingOpt.ToArray();
            return r;
        }

        internal static async Task<ModelBundleFetchResult> FetchBundleAsync(
            Catalog preset,
            string targetDirectory,
            ModelBundleFetchOptions options = null,
            IProgress<double> progress = null,
            CancellationToken cancellationToken = default)
        {
            var opts = options ?? new ModelBundleFetchOptions();
            var result = new ModelBundleFetchResult {
                PresetId = preset?.Id ?? "",
                TargetDirectory = string.IsNullOrWhiteSpace(targetDirectory) ? "" : Path.GetFullPath(targetDirectory)
            };

            if (preset == null || !preset.HasBundleMetadata) {
                result.Error = "Catalog preset has no bundle artifact metadata.";
                return result;
            }
            if (string.IsNullOrWhiteSpace(targetDirectory)) {
                result.Error = "Target directory is required.";
                return result;
            }
            if (!IsAllowedOrigin(opts.BaseOrigin, out _, out string originErr)) {
                result.Error = originErr;
                return result;
            }

            Directory.CreateDirectory(result.TargetDirectory);
            var selected = preset.BundleFiles
                .Where(a => a.Required || opts.IncludeOptional)
                .ToArray();

            long margin = Math.Max(0L, opts.MinFreeDiskMarginBytes);
            long writtenSoFar = 0;
            Func<long> getFreeBytes = () => {
                if (opts.AvailableFreeBytesProvider != null)
                    return opts.AvailableFreeBytesProvider();
                if (opts.AvailableFreeBytesOverride.HasValue)
                    return Math.Max(0L, opts.AvailableFreeBytesOverride.Value - Interlocked.Read(ref writtenSoFar));
                return new DriveInfo(Path.GetPathRoot(result.TargetDirectory)).AvailableFreeSpace;
            };

            bool disposeClient = opts.HttpHandler == null;
            var client = opts.HttpHandler != null
                ? new HttpClient(opts.HttpHandler, disposeHandler: false)
                : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, disposeHandler: true);

            var downloaded = new List<ModelArtifactDownloadResult>();
            try {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                client.Timeout = TimeSpan.FromMinutes(60);

                // 1. Resolve exact expected lengths (pinned metadata or bodyless HTTP HEAD),
                //    reject unknown sizes and wrong-sized existing files before downloading any body (#15, #21).
                var resolvedSizes = new long[selected.Length];
                var remainingPerArtifact = new long[selected.Length];
                var unknownSizeArtifacts = new List<string>();

                for (int idx = 0; idx < selected.Length; idx++) {
                    cancellationToken.ThrowIfCancellationRequested();
                    var art = selected[idx];
                    string dest = SafeArtifactDestPath(result.TargetDirectory, art);
                    long expectedSize = art.SizeBytes;
                    bool exists = IsNonEmptyFile(dest);
                    long existingLen = exists ? new FileInfo(dest).Length : 0;

                    if (expectedSize <= 0) {
                        if (exists && art.HasPinnedSha256) {
                            string existingSha = ComputeFileSha256(dest);
                            if (string.Equals(existingSha, art.Sha256, StringComparison.OrdinalIgnoreCase)) {
                                resolvedSizes[idx] = existingLen;
                                remainingPerArtifact[idx] = 0;
                                continue;
                            }
                            result.PreflightStatus = "existing_mismatch";
                            result.Error = BuildExistingMismatchMessage(art, existingLen, existingSha);
                            result.Readiness = InspectBundleReadiness(preset, result.TargetDirectory);
                            return result;
                        }
                        if (opts.AllowHeadSizeProbe) {
                            var probe = await ProbeArtifactLengthAsync(client, art, opts.BaseOrigin, cancellationToken).ConfigureAwait(false);
                            if (probe.Ok) {
                                expectedSize = probe.Length;
                            } else {
                                unknownSizeArtifacts.Add(art.RelativeLocalPath + " (" + probe.Reason + ")");
                                continue;
                            }
                        } else {
                            unknownSizeArtifacts.Add(art.RelativeLocalPath + " (unknown size)");
                            continue;
                        }
                    }

                    resolvedSizes[idx] = expectedSize;

                    if (exists) {
                        if (existingLen != expectedSize) {
                            result.PreflightStatus = "existing_mismatch";
                            result.Error = BuildExistingMismatchMessage(art, existingLen, null, expectedSize);
                            result.Readiness = InspectBundleReadiness(preset, result.TargetDirectory);
                            return result;
                        }
                        remainingPerArtifact[idx] = 0;
                        continue;
                    }

                    long existingPart = 0;
                    string part = dest + ".part";
                    if (File.Exists(part)) {
                        try { existingPart = new FileInfo(part).Length; } catch { }
                    }
                    // Corrupt oversized .part will be discarded and re-downloaded from byte 0.
                    remainingPerArtifact[idx] = (existingPart > 0 && existingPart <= expectedSize)
                        ? (expectedSize - existingPart)
                        : expectedSize;
                }

                if (unknownSizeArtifacts.Count > 0) {
                    result.PreflightStatus = "unknown_size";
                    result.Error = "Disk preflight refused: unknown artifact size for " +
                        string.Join(", ", unknownSizeArtifacts) +
                        ". Refusing to treat missing lengths as 0 bytes.";
                    result.Readiness = InspectBundleReadiness(preset, result.TargetDirectory);
                    return result;
                }

                long remainingBytes = 0;
                for (int idx = 0; idx < remainingPerArtifact.Length; idx++)
                    remainingBytes = SaturatingAdd(remainingBytes, remainingPerArtifact[idx]);

                long requiredWithMargin = SaturatingAdd(remainingBytes, margin);
                result.EstimatedRemainingBytes = remainingBytes;
                result.RequiredFreeBytesWithMargin = requiredWithMargin;

                long freeBytes = getFreeBytes();
                if (freeBytes < requiredWithMargin) {
                    result.PreflightStatus = "insufficient_space";
                    result.Error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Insufficient free disk space: need {0:0.00} GiB (including {1:0.00} GiB safety margin), only {2:0.00} GiB available.",
                        requiredWithMargin / (1024.0 * 1024.0 * 1024.0),
                        margin / (1024.0 * 1024.0 * 1024.0),
                        freeBytes / (1024.0 * 1024.0 * 1024.0));
                    result.Readiness = InspectBundleReadiness(preset, result.TargetDirectory);
                    return result;
                }

                result.PreflightStatus = "passed";

                for (int idx = 0; idx < selected.Length; idx++) {
                    cancellationToken.ThrowIfCancellationRequested();
                    long futureRemaining = 0;
                    for (int j = idx + 1; j < remainingPerArtifact.Length; j++)
                        futureRemaining = SaturatingAdd(futureRemaining, remainingPerArtifact[j]);
                    var art = selected[idx];
                    var artRes = await FetchSingleArtifactAsync(
                        client, art, result.TargetDirectory, opts.BaseOrigin,
                        resolvedSizes[idx], futureRemaining, margin, getFreeBytes,
                        bytes => Interlocked.Add(ref writtenSoFar, bytes),
                        disposeClient,
                        cancellationToken).ConfigureAwait(false);
                    downloaded.Add(artRes);
                    progress?.Report((double)(idx + 1) / selected.Length);
                }

                result.Artifacts = downloaded.ToArray();
                result.Readiness = InspectBundleReadiness(preset, result.TargetDirectory);
                result.Success = result.Readiness.MissingRequiredFiles.Length == 0;
                if (!result.Success) {
                    result.Error = "Bundle incomplete after download; missing: " +
                        string.Join(", ", result.Readiness.MissingRequiredFiles);
                }
                return result;
            } catch (OperationCanceledException) {
                throw;
            } catch (Exception ex) {
                result.Artifacts = downloaded.ToArray();
                result.Readiness = InspectBundleReadiness(preset, result.TargetDirectory);
                result.Error = ex.Message;
                if (ex is IOException && ex.Message.StartsWith("Insufficient free disk space", StringComparison.Ordinal))
                    result.PreflightStatus = "insufficient_space";
                else if (ex is InvalidDataException && ex.Message.IndexOf("unknown artifact size", StringComparison.OrdinalIgnoreCase) >= 0)
                    result.PreflightStatus = "unknown_size";
                else if (ex is InvalidDataException && ex.Message.StartsWith("Existing file '", StringComparison.Ordinal))
                    result.PreflightStatus = "existing_mismatch";
                else if (result.PreflightStatus == "passed" || string.IsNullOrEmpty(result.PreflightStatus))
                    result.PreflightStatus = "error";
                return result;
            } finally {
                if (disposeClient) client.Dispose();
            }
        }

        sealed class SizeProbeResult
        {
            internal bool Ok;
            internal long Length;
            internal string Reason;
        }

        const int MaxRedirects = 10;

        static bool IsSafeRedirectTarget(Uri initialUri, Uri targetUri, out string error)
        {
            error = null;
            if (targetUri == null || !targetUri.IsAbsoluteUri) {
                error = "Model server returned an invalid redirect target.";
                return false;
            }
            if (string.Equals(targetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return true;
            bool startedLoopbackHttp = initialUri != null &&
                string.Equals(initialUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                initialUri.IsLoopback;
            if (startedLoopbackHttp &&
                string.Equals(targetUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                targetUri.IsLoopback) {
                return true;
            }
            error = "Model server redirected to an insecure non-HTTPS URL.";
            return false;
        }

        static async Task<HttpResponseMessage> SendWithSafeRedirectsAsync(
            HttpClient client,
            HttpMethod method,
            Uri initialUri,
            long rangeStart,
            bool manualRedirects,
            CancellationToken ct)
        {
            Uri currentUri = initialUri;
            HttpMethod currentMethod = method;
            for (int hop = 0; hop <= MaxRedirects; hop++) {
                using (var req = new HttpRequestMessage(currentMethod, currentUri)) {
                    if (currentMethod == HttpMethod.Get && rangeStart > 0)
                        req.Headers.Range = new RangeHeaderValue(rangeStart, null);
                    HttpResponseMessage resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    int code = (int)resp.StatusCode;
                    bool isRedirect = code == 301 || code == 302 || code == 303 || code == 307 || code == 308;
                    if (manualRedirects && isRedirect) {
                        Uri location = resp.Headers.Location;
                        if (location == null) {
                            resp.Dispose();
                            throw new IOException("Model server returned a redirect without a Location header.");
                        }
                        Uri nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                        if (!IsSafeRedirectTarget(initialUri, nextUri, out string redirErr)) {
                            resp.Dispose();
                            throw new IOException(redirErr);
                        }
                        if (hop == MaxRedirects) {
                            resp.Dispose();
                            throw new IOException("Model server exceeded maximum redirect count.");
                        }
                        if (code == 303 && currentMethod != HttpMethod.Head)
                            currentMethod = HttpMethod.Get;
                        currentUri = nextUri;
                        resp.Dispose();
                        continue;
                    }
                    if (resp.RequestMessage != null && resp.RequestMessage.RequestUri != null) {
                        var finalUri = resp.RequestMessage.RequestUri;
                        if (!IsSafeRedirectTarget(initialUri, finalUri, out string finalErr)) {
                            resp.Dispose();
                            throw new IOException(finalErr);
                        }
                    }
                    return resp;
                }
            }
            throw new IOException("Model server exceeded maximum redirect count.");
        }

        static async Task<SizeProbeResult> ProbeArtifactLengthAsync(
            HttpClient client,
            CatalogArtifact artifact,
            string baseOrigin,
            CancellationToken ct)
        {
            string url = artifact.ResolveDownloadUrl(baseOrigin);
            if (!IsAllowedOrigin(url, out Uri requestUri, out string urlErr))
                return new SizeProbeResult { Ok = false, Reason = urlErr };

            try {
                using (var resp = await SendWithSafeRedirectsAsync(client, HttpMethod.Head, requestUri, 0, manualRedirects: true, ct).ConfigureAwait(false)) {
                    if (!resp.IsSuccessStatusCode)
                        return new SizeProbeResult { Ok = false, Reason = "HEAD HTTP " + (int)resp.StatusCode };
                    if (resp.Content != null && resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > 0)
                        return new SizeProbeResult { Ok = true, Length = resp.Content.Headers.ContentLength.Value };
                    return new SizeProbeResult { Ok = false, Reason = "missing Content-Length on HEAD" };
                }
            } catch (OperationCanceledException) {
                throw;
            } catch (Exception ex) {
                return new SizeProbeResult { Ok = false, Reason = "HEAD failed: " + ex.Message };
            }
        }

        static string BuildExistingMismatchMessage(
            CatalogArtifact artifact,
            long existingLen,
            string existingSha256,
            long expectedSizeOverride = 0)
        {
            long expectedLen = expectedSizeOverride > 0 ? expectedSizeOverride : artifact.SizeBytes;
            var legacyMatch = (artifact.KnownLegacyRevisions ?? Array.Empty<CatalogArtifactRevision>())
                .FirstOrDefault(r =>
                    (r.SizeBytes > 0 && r.SizeBytes == existingLen) ||
                    (!string.IsNullOrEmpty(existingSha256) && !string.IsNullOrEmpty(r.Sha256) &&
                     string.Equals(r.Sha256, existingSha256, StringComparison.OrdinalIgnoreCase)));
            var msg = new StringBuilder();
            msg.Append("Existing file '").Append(artifact.RelativeLocalPath).Append("' ");
            if (!string.IsNullOrEmpty(existingSha256) && artifact.HasPinnedSha256) {
                msg.Append("failed pinned SHA-256 check (found ").Append(existingLen).Append(" bytes, SHA-256 ")
                    .Append(existingSha256).Append("; expected ").Append(expectedLen > 0 ? expectedLen.ToString(CultureInfo.InvariantCulture) : "pinned")
                    .Append(" bytes, revision ").Append(artifact.Revision).Append(", SHA-256 ").Append(artifact.Sha256).Append(").");
            } else {
                msg.Append("has unexpected size ").Append(existingLen).Append(" bytes (expected ")
                    .Append(expectedLen).Append(" bytes for revision ").Append(artifact.Revision).Append(").");
            }
            if (legacyMatch != null) {
                msg.Append(" Matches known alternate revision ").Append(legacyMatch.Revision);
                if (!string.IsNullOrEmpty(legacyMatch.Note))
                    msg.Append(" (").Append(legacyMatch.Note).Append(")");
                msg.Append(".");
            }
            msg.Append(" Existing file was not modified or replaced.");
            return msg.ToString();
        }

        static async Task<ModelArtifactDownloadResult> FetchSingleArtifactAsync(
            HttpClient client,
            CatalogArtifact artifact,
            string targetRoot,
            string baseOrigin,
            long resolvedExpectedSize,
            long futureRemainingBytes,
            long marginBytes,
            Func<long> getFreeBytes,
            Action<long> onBytesWritten,
            bool manualRedirects,
            CancellationToken ct)
        {
            string destPath = SafeArtifactDestPath(targetRoot, artifact);
            string parentDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parentDir))
                Directory.CreateDirectory(parentDir);

            long knownExpectedSize = resolvedExpectedSize > 0 ? resolvedExpectedSize : artifact.SizeBytes;

            // Reuse existing verified file without re-downloading; never silently replace mismatched files.
            if (IsNonEmptyFile(destPath)) {
                long existingLen = new FileInfo(destPath).Length;
                if (artifact.HasPinnedSha256) {
                    string existingSha = ComputeFileSha256(destPath);
                    if (!string.Equals(existingSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase)) {
                        throw new InvalidDataException(BuildExistingMismatchMessage(artifact, existingLen, existingSha, knownExpectedSize));
                    }
                    if (knownExpectedSize > 0 && existingLen != knownExpectedSize) {
                        throw new InvalidDataException(BuildExistingMismatchMessage(artifact, existingLen, existingSha, knownExpectedSize));
                    }
                    return new ModelArtifactDownloadResult {
                        FileName = artifact.FileName,
                        Role = artifact.Role,
                        LocalPath = destPath,
                        Bytes = existingLen,
                        VerifiedSha256 = existingSha,
                        VerificationSource = "existing_verified",
                        SkippedExisting = true
                    };
                }
                if (knownExpectedSize > 0 && existingLen != knownExpectedSize) {
                    throw new InvalidDataException(BuildExistingMismatchMessage(artifact, existingLen, null, knownExpectedSize));
                }
                return new ModelArtifactDownloadResult {
                    FileName = artifact.FileName,
                    Role = artifact.Role,
                    LocalPath = destPath,
                    Bytes = existingLen,
                    VerifiedSha256 = "",
                    VerificationSource = "existing_verified",
                    SkippedExisting = true
                };
            }

            string partPath = destPath + ".part";
            long existingOffset = 0;
            bool hadOversizedPart = false;
            if (File.Exists(partPath)) {
                existingOffset = new FileInfo(partPath).Length;
                if (knownExpectedSize > 0 && existingOffset > knownExpectedSize) {
                    // Corrupt oversized .part: discard before requesting.
                    File.Delete(partPath);
                    existingOffset = 0;
                    hadOversizedPart = true;
                }
            }

            string url = artifact.ResolveDownloadUrl(baseOrigin);
            if (!IsAllowedOrigin(url, out Uri requestUri, out string urlErr))
                throw new InvalidOperationException(urlErr);

            using (var resp = await SendWithSafeRedirectsAsync(client, HttpMethod.Get, requestUri, existingOffset, manualRedirects, ct).ConfigureAwait(false)) {
                    bool resumed = false;
                    long? expectedTotal = knownExpectedSize > 0 ? (long?)knownExpectedSize : null;
                    long priorPartOffset = existingOffset;

                    if (!ValidateResponseLengthAndRangeHeaders(resp, existingOffset, ref expectedTotal, out resumed, out string headerErr)) {
                        if (resp.StatusCode != HttpStatusCode.PartialContent && resp.StatusCode != HttpStatusCode.OK)
                            throw new HttpRequestException("Download failed for '" + artifact.RelativeLocalPath + "': " + headerErr);
                        throw new InvalidDataException(headerErr);
                    }
                    if (!resumed)
                        existingOffset = 0;

                    if (!expectedTotal.HasValue || expectedTotal.Value <= 0) {
                        throw new InvalidDataException(
                            "Refusing download due to unknown artifact size for '" + artifact.RelativeLocalPath + "'.");
                    }

                    // Recheck free space + safety margin right before streaming (#15).
                    // If Range resume fell back to HTTP 200, conservatively reserve the full artifact length
                    // without crediting priorPartOffset so existing .part is preserved on low disk!
                    long neededForThis = resumed
                        ? Math.Max(0L, expectedTotal.Value - existingOffset)
                        : expectedTotal.Value;
                    long totalRequiredNow = SaturatingAdd(SaturatingAdd(neededForThis, Math.Max(0L, futureRemainingBytes)), Math.Max(0L, marginBytes));
                    long curFree = getFreeBytes != null ? getFreeBytes() : long.MaxValue;
                    if (curFree < totalRequiredNow) {
                        string reason = (!resumed && priorPartOffset > 0 && !hadOversizedPart)
                            ? " (server ignored Range resume and returned HTTP 200; preserving partial file)"
                            : "";
                        throw new IOException(string.Format(
                            CultureInfo.InvariantCulture,
                            "Insufficient free disk space before streaming '{0}'{1}: need {2:0.00} GiB (including {3:0.00} GiB safety margin), only {4:0.00} GiB available.",
                            artifact.RelativeLocalPath,
                            reason,
                            totalRequiredNow / (1024.0 * 1024.0 * 1024.0),
                            marginBytes / (1024.0 * 1024.0 * 1024.0),
                            curFree / (1024.0 * 1024.0 * 1024.0)));
                    }

                    // Fail-closed cryptographic verification requirement:
                    // Must have EITHER a pinned 64-hex SHA-256 OR a verified 64-hex HF LFS ETag!
                    bool hasLfsEtag = TryExtractVerifiedLfsSha256(resp, out string lfsSha256);
                    string requiredSha256;
                    string verificationSource;

                    if (artifact.HasPinnedSha256) {
                        if (hasLfsEtag && !string.Equals(lfsSha256, artifact.Sha256, StringComparison.OrdinalIgnoreCase)) {
                            TryDeleteFile(partPath);
                            throw new InvalidDataException(
                                "HF LFS ETag (" + lfsSha256 + ") conflicts with pinned SHA-256 (" + artifact.Sha256 + ") for '" +
                                artifact.RelativeLocalPath + "'.");
                        }
                        requiredSha256 = artifact.Sha256;
                        verificationSource = "pinned";
                    } else if (hasLfsEtag) {
                        requiredSha256 = lfsSha256;
                        verificationSource = "hf_lfs_etag";
                    } else {
                        throw new InvalidDataException(
                            "Refusing unverified download for '" + artifact.RelativeLocalPath +
                            "': neither a pinned SHA-256 nor a valid 64-hex HF LFS ETag (X-Linked-ETag / ETag) was provided.");
                    }

                    FileMode mode = resumed ? FileMode.Append : FileMode.Create;
                    long totalWritten = existingOffset;
                    using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var dst = new FileStream(partPath, mode, FileAccess.Write, FileShare.None, 131072, useAsync: true)) {
                        var buf = new byte[131072];
                        int n;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0) {
                            totalWritten += n;
                            if (expectedTotal.HasValue && totalWritten > expectedTotal.Value) {
                                dst.Close();
                                TryDeleteFile(partPath);
                                throw new InvalidDataException(
                                    "Download for '" + artifact.RelativeLocalPath + "' exceeded expected byte length.");
                            }
                            await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            onBytesWritten?.Invoke(n);
                        }
                    }

                    if (expectedTotal.HasValue && totalWritten != expectedTotal.Value) {
                        // Keep partial file on unexpected truncation ONLY if caller may resume, OR discard?
                        // Fail-closed: never promote truncated .part to final path!
                        throw new InvalidDataException(
                            "Truncated download for '" + artifact.RelativeLocalPath + "' (got " + totalWritten +
                            " bytes, expected " + expectedTotal.Value + " bytes).");
                    }
                    if (totalWritten <= 0) {
                        TryDeleteFile(partPath);
                        throw new InvalidDataException("Downloaded 0 bytes for '" + artifact.RelativeLocalPath + "'.");
                    }

                    // Full end-to-end SHA-256 verification of the completed .part file before atomic promotion.
                    string actualSha256 = ComputeFileSha256(partPath);
                    if (!string.Equals(actualSha256, requiredSha256, StringComparison.OrdinalIgnoreCase)) {
                        TryDeleteFile(partPath);
                        throw new InvalidDataException(
                            "SHA-256 verification failed for '" + artifact.RelativeLocalPath + "' (expected " +
                            requiredSha256 + ", got " + actualSha256 + "). Corrupt download discarded.");
                    }

                    ct.ThrowIfCancellationRequested();
                    if (File.Exists(destPath)) {
                        long concurrentLen = new FileInfo(destPath).Length;
                        string concurrentSha = ComputeFileSha256(destPath);
                        if (string.Equals(concurrentSha, requiredSha256, StringComparison.OrdinalIgnoreCase) &&
                            concurrentLen == totalWritten) {
                            TryDeleteFile(partPath);
                            return new ModelArtifactDownloadResult {
                                FileName = artifact.FileName,
                                Role = artifact.Role,
                                LocalPath = destPath,
                                Bytes = concurrentLen,
                                VerifiedSha256 = concurrentSha,
                                VerificationSource = "existing_verified",
                                SkippedExisting = true
                            };
                        }
                        TryDeleteFile(partPath);
                        throw new InvalidDataException(BuildExistingMismatchMessage(artifact, concurrentLen, concurrentSha, totalWritten));
                    }
                    File.Move(partPath, destPath);

                    return new ModelArtifactDownloadResult {
                        FileName = artifact.FileName,
                        Role = artifact.Role,
                        LocalPath = destPath,
                        Bytes = totalWritten,
                        VerifiedSha256 = actualSha256,
                        VerificationSource = verificationSource,
                        ResumedFromPart = resumed,
                        SkippedExisting = false
                    };
            }
        }

        internal static bool ValidateResponseLengthAndRangeHeaders(
            HttpResponseMessage resp,
            long existingOffset,
            ref long? expectedTotal,
            out bool resumed,
            out string error)
        {
            resumed = false;
            error = null;
            if (resp == null) {
                error = "Missing HTTP response.";
                return false;
            }
            if (resp.StatusCode == HttpStatusCode.PartialContent) {
                if (existingOffset <= 0) {
                    error = "Server returned unexpected HTTP 206 without a Range request.";
                    return false;
                }
                if (!TryParseContentRange(resp, out long rangeStart, out long rangeEnd, out long? rangeTotal)) {
                    error = "Server returned HTTP 206 without a valid Content-Range header.";
                    return false;
                }
                if (rangeStart != existingOffset) {
                    error = "Server Content-Range start " + rangeStart + " did not match requested offset " + existingOffset + ".";
                    return false;
                }
                if (rangeTotal.HasValue) {
                    if (rangeTotal.Value <= 0 || rangeEnd >= rangeTotal.Value) {
                        error = "Server returned an out-of-range Content-Range header.";
                        return false;
                    }
                    if (expectedTotal.HasValue && expectedTotal.Value != rangeTotal.Value) {
                        error = "Content-Range total " + rangeTotal.Value + " does not match expected size " + expectedTotal.Value + ".";
                        return false;
                    }
                    expectedTotal = rangeTotal.Value;
                }
                if (resp.Content != null && resp.Content.Headers.ContentLength.HasValue &&
                    resp.Content.Headers.ContentLength.Value < 0) {
                    error = "Server returned a negative Content-Length header.";
                    return false;
                }
                resumed = true;
                return true;
            }
            if (resp.StatusCode == HttpStatusCode.OK) {
                if (resp.Content != null && resp.Content.Headers.ContentLength.HasValue) {
                    long cl = resp.Content.Headers.ContentLength.Value;
                    if (cl <= 0) {
                        error = "Content-Length " + cl + " must be positive.";
                        return false;
                    }
                    if (expectedTotal.HasValue && expectedTotal.Value != cl) {
                        error = "Content-Length " + cl + " does not match expected size " + expectedTotal.Value + ".";
                        return false;
                    }
                    expectedTotal = cl;
                }
                return true;
            }
            error = "with HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase + ".";
            return false;
        }

        static bool TryParseContentRange(HttpResponseMessage resp, out long start, out long end, out long? total)
        {
            start = end = 0;
            total = null;
            if (resp?.Content == null) return false;
            if (resp.Content.Headers.ContentRange != null &&
                resp.Content.Headers.ContentRange.HasRange &&
                string.Equals(resp.Content.Headers.ContentRange.Unit, "bytes", StringComparison.OrdinalIgnoreCase)) {
                start = resp.Content.Headers.ContentRange.From ?? 0;
                end = resp.Content.Headers.ContentRange.To ?? 0;
                total = resp.Content.Headers.ContentRange.Length;
                return end >= start;
            }
            if (resp.Content.Headers.TryGetValues("Content-Range", out IEnumerable<string> values)) {
                foreach (string v in values) {
                    var m = ContentRangePattern.Match(v.Trim());
                    if (m.Success &&
                        long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out start) &&
                        long.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out end) &&
                        end >= start) {
                        if (m.Groups[3].Value != "*" &&
                            long.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long tot))
                            total = tot;
                        return true;
                    }
                }
            }
            return false;
        }

        static void TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }

    // Zero-copy, strictly read-only local model directory scanner/importer.
    // Discovers GGUF models, multi-shard splits, drafters (DFlash/DSpark/MTP/DBlaze),
    // vision projectors, and MiniCPM-o 5.5 4-tower omni bundles without copying or re-downloading.
    internal static class LocalModelScanner
    {
        static readonly Regex SplitShardPattern = new Regex(
            @"^(?<stem>.+)-(?<index>\d{5})-of-(?<total>\d{5})\.gguf$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly string[] Token2WavRequiredFiles = {
            "encoder.gguf",
            "flow_matching.gguf",
            "flow_extra.gguf",
            "causal_hift.gguf",
            "prompt_cache.gguf"
        };

        static readonly int[] GgufScalarWidths = { 1, 1, 2, 2, 4, 4, 4, 1, 0, 0, 8, 8, 8 };

        internal static bool TryReadGgufArchitecture(string path, out string arch)
        {
            arch = null;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            try {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    if (fs.Length < 24) return false;
                    using (var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true)) {
                        uint magic = br.ReadUInt32();
                        if (magic != 0x46554747u) return false; // "GGUF"
                        uint version = br.ReadUInt32();
                        if (version != 2u && version != 3u) return false;
                        ulong tensorCount = br.ReadUInt64();
                        ulong kvCount = br.ReadUInt64();
                        if (tensorCount > 200000UL || kvCount > 65536UL) return false;

                        for (ulong i = 0; i < kvCount; i++) {
                            if (!TryReadGgufString(br, fs.Length, 1024, out string key)) return false;
                            if (fs.Position + 4 > fs.Length) return false;
                            uint vtype = br.ReadUInt32();
                            if (vtype == 8u && key == "general.architecture") {
                                if (!TryReadGgufString(br, fs.Length, 256, out string val)) return false;
                                arch = val;
                                return !string.IsNullOrWhiteSpace(arch);
                            }
                            if (!TrySkipGgufValue(br, fs, vtype)) return false;
                        }
                    }
                }
            } catch {
                return false;
            }
            return false;
        }

        static bool TryReadGgufString(BinaryReader br, long fileLen, int maxLen, out string value)
        {
            value = null;
            if (br.BaseStream.Position + 8 > fileLen) return false;
            ulong len = br.ReadUInt64();
            if (len > (ulong)maxLen || br.BaseStream.Position + (long)len > fileLen) return false;
            byte[] bytes = br.ReadBytes((int)len);
            if (bytes.Length != (int)len) return false;
            value = Encoding.UTF8.GetString(bytes);
            return true;
        }

        static bool TrySkipGgufValue(BinaryReader br, FileStream fs, uint vtype)
        {
            if (vtype == 8u) {
                if (fs.Position + 8 > fs.Length) return false;
                ulong slen = br.ReadUInt64();
                if (slen > 64UL * 1024UL * 1024UL || fs.Position + (long)slen > fs.Length) return false;
                fs.Seek((long)slen, SeekOrigin.Current);
                return true;
            }
            if (vtype == 9u) {
                if (fs.Position + 12 > fs.Length) return false;
                uint elemType = br.ReadUInt32();
                ulong count = br.ReadUInt64();
                if (count > 2000000UL) return false;
                if (elemType == 8u) {
                    for (ulong i = 0; i < count; i++) {
                        if (!TrySkipGgufValue(br, fs, 8u)) return false;
                    }
                    return true;
                }
                if (elemType >= GgufScalarWidths.Length || GgufScalarWidths[elemType] == 0) return false;
                long skip = (long)GgufScalarWidths[elemType] * (long)count;
                if (skip < 0 || fs.Position + skip > fs.Length) return false;
                fs.Seek(skip, SeekOrigin.Current);
                return true;
            }
            if (vtype >= GgufScalarWidths.Length || GgufScalarWidths[vtype] == 0) return false;
            int w = GgufScalarWidths[vtype];
            if (fs.Position + w > fs.Length) return false;
            fs.Seek(w, SeekOrigin.Current);
            return true;
        }

        static bool IsAuxiliaryGgufName(string fileName)
        {
            string lower = (fileName ?? "").ToLowerInvariant();
            if (lower.StartsWith("mmproj") ||
                lower.StartsWith("dflash") ||
                lower.StartsWith("dspark") ||
                lower.StartsWith("mtp-") ||
                lower.StartsWith("ggml-vocab"))
                return true;
            if (Token2WavRequiredFiles.Contains(lower))
                return true;
            if (lower.Contains("-vision-") || lower.Contains("-audio-") ||
                lower.Contains("-tts-") || lower.Contains("-projector-") ||
                lower.Contains("-adapter-") || lower.Contains("-lora-") ||
                lower.EndsWith("-lora.gguf"))
                return true;
            return false;
        }

        internal static LocalModelScanResult ScanLocalModelDirectory(string rootDirectory, int maxDepth = 4)
        {
            var result = new LocalModelScanResult {
                RootDirectory = string.IsNullOrWhiteSpace(rootDirectory) ? "" : Path.GetFullPath(rootDirectory)
            };
            var warnings = new List<string>();
            if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory)) {
                warnings.Add("Local model directory does not exist.");
                result.Warnings = warnings.ToArray();
                return result;
            }

            var allGgufs = new List<FileInfo>();
            var emptyShardWarnings = new List<string>();
            var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<Tuple<string, int>>();
            queue.Enqueue(Tuple.Create(result.RootDirectory, Math.Max(0, maxDepth)));

            while (queue.Count > 0 && visitedDirs.Count < 400 && allGgufs.Count < 500) {
                var item = queue.Dequeue();
                if (!visitedDirs.Add(item.Item1)) continue;
                try {
                    var di = new DirectoryInfo(item.Item1);
                    if (!di.Exists || (di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (var entry in di.EnumerateFileSystemInfos()) {
                        if ((entry.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) continue;
                        if (entry is DirectoryInfo subDir) {
                            if (item.Item2 > 0) queue.Enqueue(Tuple.Create(subDir.FullName, item.Item2 - 1));
                        } else if (entry is FileInfo fi &&
                                   fi.Extension.Equals(".gguf", StringComparison.OrdinalIgnoreCase)) {
                            if (fi.Length >= 24) {
                                allGgufs.Add(fi);
                            } else if (SplitShardPattern.IsMatch(fi.Name)) {
                                emptyShardWarnings.Add("Ignored empty or truncated GGUF shard '" + fi.FullName + "' (" + fi.Length + " bytes).");
                            }
                        }
                    }
                } catch (IOException ex) {
                    warnings.Add("Skipped unreadable directory '" + item.Item1 + "': " + ex.Message);
                } catch (UnauthorizedAccessException ex) {
                    warnings.Add("Skipped restricted directory '" + item.Item1 + "': " + ex.Message);
                }
            }
            warnings.AddRange(emptyShardWarnings);

            result.ScannedFiles = allGgufs.Count;

            // Group multi-shard sets by (directory, stem, declared total) preserving exact parsed shard indices.
            var shardGroups = new Dictionary<string, List<ShardEntry>>(StringComparer.OrdinalIgnoreCase);
            var shardGroupOrder = new List<string>();
            var singleCandidates = new List<FileInfo>();

            foreach (var fi in allGgufs.OrderBy(f => f.FullName, StringComparer.Ordinal)) {
                if (IsAuxiliaryGgufName(fi.Name)) continue;
                var sm = SplitShardPattern.Match(fi.Name);
                if (sm.Success) {
                    int idx = int.Parse(sm.Groups["index"].Value, CultureInfo.InvariantCulture);
                    int tot = int.Parse(sm.Groups["total"].Value, CultureInfo.InvariantCulture);
                    string key = fi.DirectoryName + "|" + sm.Groups["stem"].Value + "|" + tot;
                    if (!shardGroups.TryGetValue(key, out var list)) {
                        list = new List<ShardEntry>();
                        shardGroups[key] = list;
                        shardGroupOrder.Add(key);
                    }
                    list.Add(new ShardEntry(fi, idx, tot));
                } else {
                    singleCandidates.Add(fi);
                }
            }

            var models = new List<LocalImportedModel>();
            foreach (var fi in singleCandidates) {
                TryReadGgufArchitecture(fi.FullName, out string arch);
                Catalog matched = MatchCatalogPreset(fi.Name, arch);
                var model = new LocalImportedModel {
                    PrimaryPath = fi.FullName,
                    FileName = fi.Name,
                    Directory = fi.DirectoryName,
                    Architecture = arch ?? matched?.Arch ?? "unknown",
                    TotalBytes = fi.Length,
                    MatchedPresetId = matched?.Id,
                    MatchedPresetName = matched?.Name,
                    ShardPaths = new[] { fi.FullName },
                    ExpectedShardCount = 1,
                    ShardSetValid = true
                };
                DiscoverCompanions(model, matched, fi.DirectoryName);
                models.Add(model);
            }

            foreach (string key in shardGroupOrder) {
                var grp = shardGroups[key];
                int declaredTotal = grp[0].DeclaredTotal;
                var firstParts = grp.Where(e => e.Index == 1).OrderBy(e => e.File.FullName, StringComparer.Ordinal).ToList();
                if (firstParts.Count == 0) {
                    warnings.Add("Orphaned GGUF shard group '" + key + "' is missing shard 00001.");
                    continue;
                }

                var primary = firstParts[0].File;
                bool validSet = ValidateShardGroup(
                    grp.Select(e => Tuple.Create(e.File.FullName, e.Index)),
                    declaredTotal,
                    out string[] validatedOrderedPaths,
                    out string groupWarning);

                if (!string.IsNullOrEmpty(groupWarning))
                    warnings.Add(groupWarning);

                string[] recordedPaths = validSet
                    ? validatedOrderedPaths
                    : grp.OrderBy(e => e.Index).ThenBy(e => e.File.FullName, StringComparer.Ordinal).Select(e => e.File.FullName).ToArray();
                long totalBytes = validSet
                    ? grp.Where(e => e.Index >= 1 && e.Index <= declaredTotal).Sum(e => e.File.Length)
                    : grp.Sum(e => e.File.Length);

                TryReadGgufArchitecture(primary.FullName, out string arch);
                Catalog matched = MatchCatalogPreset(primary.Name, arch);

                var model = new LocalImportedModel {
                    PrimaryPath = primary.FullName,
                    FileName = primary.Name,
                    Directory = primary.DirectoryName,
                    Architecture = arch ?? matched?.Arch ?? "unknown",
                    TotalBytes = totalBytes,
                    MatchedPresetId = matched?.Id,
                    MatchedPresetName = matched?.Name,
                    ShardPaths = recordedPaths,
                    ExpectedShardCount = declaredTotal,
                    ShardSetValid = validSet,
                    ShardWarning = groupWarning
                };

                DiscoverCompanions(model, matched, primary.DirectoryName);
                models.Add(model);
            }

            result.Models = models.OrderBy(m => m.PrimaryPath, StringComparer.OrdinalIgnoreCase).ToArray();
            result.Warnings = warnings.ToArray();
            return result;
        }

        sealed class ShardEntry
        {
            internal readonly FileInfo File;
            internal readonly int Index;
            internal readonly int DeclaredTotal;

            internal ShardEntry(FileInfo file, int index, int declaredTotal)
            {
                File = file;
                Index = index;
                DeclaredTotal = declaredTotal;
            }
        }

        // Validates that a split GGUF shard group declares a positive total N and contains
        // exactly one distinct file at every index 1..N (no zero, out-of-range, or duplicate indices).
        internal static bool ValidateShardGroup(
            IEnumerable<Tuple<string, int>> entries,
            int declaredTotal,
            out string[] orderedValidPaths,
            out string warning)
        {
            orderedValidPaths = Array.Empty<string>();
            warning = null;
            var list = (entries ?? Array.Empty<Tuple<string, int>>()).ToList();
            if (list.Count == 0) {
                warning = "Shard group contains no files.";
                return false;
            }
            if (declaredTotal <= 0) {
                warning = "Malformed GGUF shard group '" + Path.GetFileName(list[0].Item1) +
                    "': declared shard total " + declaredTotal + " must be positive.";
                return false;
            }

            var byIndex = new Dictionary<int, string>();
            var invalidReasons = new List<string>();
            foreach (var entry in list.OrderBy(e => e.Item2).ThenBy(e => e.Item1, StringComparer.Ordinal)) {
                int idx = entry.Item2;
                if (idx < 1 || idx > declaredTotal) {
                    invalidReasons.Add("out-of-range shard index " + idx + " (expected 1.." + declaredTotal + ")");
                    continue;
                }
                if (byIndex.ContainsKey(idx)) {
                    invalidReasons.Add("duplicate shard index " + idx + " of " + declaredTotal);
                    continue;
                }
                byIndex[idx] = entry.Item1;
            }

            var missing = new List<int>();
            for (int i = 1; i <= declaredTotal; i++) {
                if (!byIndex.ContainsKey(i))
                    missing.Add(i);
            }
            if (missing.Count > 0)
                invalidReasons.Add("missing shard index(es) [" + string.Join(", ", missing) + "] of " + declaredTotal);

            if (invalidReasons.Count > 0) {
                warning = "Incomplete or malformed GGUF shard group for '" + Path.GetFileName(list[0].Item1) +
                    "': " + string.Join("; ", invalidReasons.Distinct(StringComparer.Ordinal)) + ".";
                return false;
            }

            var ordered = new string[declaredTotal];
            for (int i = 1; i <= declaredTotal; i++)
                ordered[i - 1] = byIndex[i];
            orderedValidPaths = ordered;
            return true;
        }

        // Pure helper exercising full filename parsing + shard group validation (usable even for case-sensitive duplicate tests on NTFS).
        internal static LocalImportedModel[] ValidateShardFileSet(string directory, IEnumerable<string> fileNames)
        {
            var groups = new Dictionary<string, List<Tuple<string, int, int>>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            var results = new List<LocalImportedModel>();

            foreach (string rawName in (fileNames ?? Array.Empty<string>()).OrderBy(n => n, StringComparer.Ordinal)) {
                if (string.IsNullOrWhiteSpace(rawName) || IsAuxiliaryGgufName(rawName)) continue;
                string full = Path.Combine(directory ?? "", rawName);
                var sm = SplitShardPattern.Match(rawName);
                if (!sm.Success) {
                    results.Add(new LocalImportedModel {
                        PrimaryPath = full,
                        FileName = rawName,
                        Directory = directory ?? "",
                        Architecture = "unknown",
                        ShardPaths = new[] { full },
                        ExpectedShardCount = 1,
                        ShardSetValid = true
                    });
                    continue;
                }
                int idx = int.Parse(sm.Groups["index"].Value, CultureInfo.InvariantCulture);
                int tot = int.Parse(sm.Groups["total"].Value, CultureInfo.InvariantCulture);
                string key = (directory ?? "") + "|" + sm.Groups["stem"].Value + "|" + tot;
                if (!groups.TryGetValue(key, out var list)) {
                    list = new List<Tuple<string, int, int>>();
                    groups[key] = list;
                    order.Add(key);
                }
                list.Add(Tuple.Create(full, idx, tot));
            }

            foreach (string key in order) {
                var grp = groups[key];
                int tot = grp[0].Item3;
                var first = grp.Where(e => e.Item2 == 1).OrderBy(e => e.Item1, StringComparer.Ordinal).FirstOrDefault();
                if (first == null) continue;
                bool ok = ValidateShardGroup(grp.Select(e => Tuple.Create(e.Item1, e.Item2)), tot, out string[] ordered, out string warn);
                results.Add(new LocalImportedModel {
                    PrimaryPath = first.Item1,
                    FileName = Path.GetFileName(first.Item1),
                    Directory = directory ?? "",
                    Architecture = "unknown",
                    ShardPaths = ok ? ordered : grp.Select(e => e.Item1).ToArray(),
                    ExpectedShardCount = tot,
                    ShardSetValid = ok,
                    ShardWarning = warn
                });
            }
            return results.ToArray();
        }

        static Catalog MatchCatalogPreset(string fileName, string arch)
        {
            // 1. Exact match against Catalog.FileName or any CatalogArtifact.FileName / LocalAliases.
            foreach (var preset in Catalog.Choices) {
                if (string.Equals(preset.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                    return preset;
                foreach (var art in preset.BundleFiles ?? Array.Empty<CatalogArtifact>()) {
                    if (art.Role != "main") continue;
                    if (string.Equals(art.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                        return preset;
                    if (art.LocalAliases != null &&
                        art.LocalAliases.Any(a => string.Equals(a, fileName, StringComparison.OrdinalIgnoreCase)))
                        return preset;
                }
            }

            // 2. Clean family/prefix fallback for renamed flagship quants (e.g. Qwen4-35B-A3B-*, MiniCPM-o-5_5-*).
            string lower = (fileName ?? "").ToLowerInvariant();
            if (lower.Contains("qwen4-35b")) return Catalog.FindById("qwen4-35b-a3b");
            if (lower.Contains("qwen3.8-27b")) return Catalog.FindById("qwen3.8-27b");
            if (lower.Contains("inkling-2-mini")) return Catalog.FindById("inkling-2-mini");
            if (lower.Contains("muse-glimmer-1.5")) return Catalog.FindById("muse-glimmer-1.5-30b");
            if (lower.Contains("minicpm-o-5_5") || lower.Contains("minicpm-o-5.5")) return Catalog.FindById("minicpm-o-5.5-omni");
            if (lower.Contains("gemma-4-26b")) return Catalog.FindById("gemma-4-26b-a4b");
            if (lower.Contains("gemma-4-12b")) return Catalog.FindById("gemma-4-12b");
            if (lower.Contains("nemochonk") || lower.Contains("mistral-5-nano")) return Catalog.FindById("mistral-5-nano-nemochonk-95b");
            if (lower.Contains("ajax-base") || lower.Contains("ajax-9b")) return Catalog.FindById("ajax-9b");
            if (lower.Contains("deepseek-v4.1-flash")) return Catalog.FindById("deepseek-v4.1-flash-1214");
            if (lower.Contains("qwen3-0.6b")) return Catalog.FindById("qwen3-0.6b-compact");
            return null;
        }

        static void DiscoverCompanions(LocalImportedModel model, Catalog preset, string dir)
        {
            if (preset != null) {
                var ready = ModelBundleFetcher.InspectBundleReadiness(preset, dir);
                if (!string.IsNullOrEmpty(ready.DrafterPath)) model.DrafterPath = ready.DrafterPath;
                if (ready.LoraPaths != null && ready.LoraPaths.Length > 0) model.LoraPaths = ready.LoraPaths;
                if (!string.IsNullOrEmpty(ready.VisionPath)) model.VisionPath = ready.VisionPath;
                if (!string.IsNullOrEmpty(ready.AudioPath)) model.AudioPath = ready.AudioPath;
                if (ready.TtsPaths != null && ready.TtsPaths.Length > 0) model.TtsPaths = ready.TtsPaths;
                if (!string.IsNullOrEmpty(ready.Token2WavDirectory)) model.Token2WavDirectory = ready.Token2WavDirectory;
            }

            // Generic sibling companion discovery (for custom / non-catalog local model folders too).
            try {
                var di = new DirectoryInfo(dir);
                if (!di.Exists || (di.Attributes & FileAttributes.ReparsePoint) != 0) return;

                if (string.IsNullOrEmpty(model.DrafterPath)) {
                    var draftGguf = di.EnumerateFiles("*.gguf")
                        .FirstOrDefault(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length >= 24 && (
                            f.Name.StartsWith("dflash", StringComparison.OrdinalIgnoreCase) ||
                            f.Name.StartsWith("dspark", StringComparison.OrdinalIgnoreCase) ||
                            f.Name.StartsWith("mtp-", StringComparison.OrdinalIgnoreCase)));
                    if (draftGguf != null) {
                        model.DrafterPath = draftGguf.FullName;
                    } else {
                        var dflashDir = di.EnumerateDirectories()
                            .FirstOrDefault(sub =>
                                (sub.Attributes & FileAttributes.ReparsePoint) == 0 &&
                                (sub.Name.IndexOf("dblaze", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sub.Name.IndexOf("dflash", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                IsRegularNonReparseFile(Path.Combine(sub.FullName, "config.json")) &&
                                IsRegularNonReparseFile(Path.Combine(sub.FullName, "model.safetensors")));
                        if (dflashDir != null) model.DrafterPath = dflashDir.FullName;
                    }
                }

                if (string.IsNullOrEmpty(model.VisionPath)) {
                    var mmproj = di.EnumerateFiles("mmproj*.gguf")
                        .FirstOrDefault(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length >= 24);
                    if (mmproj != null) model.VisionPath = mmproj.FullName;
                }

                if (model.LoraPaths == null || model.LoraPaths.Length == 0) {
                    var adapterGgufs = di.EnumerateFiles("*.gguf")
                        .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length >= 24 && (
                            f.Name.IndexOf("-adapter-", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            f.Name.IndexOf("-lora-", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            f.Name.EndsWith("-lora.gguf", StringComparison.OrdinalIgnoreCase)))
                        .Select(f => f.FullName)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    if (adapterGgufs.Length > 0) model.LoraPaths = adapterGgufs;
                }

                // Generic 4-tower omni subdir fallback (vision/, audio/, tts/, token2wav-gguf/).
                if (string.IsNullOrEmpty(model.VisionPath)) {
                    var vDi = new DirectoryInfo(Path.Combine(dir, "vision"));
                    if (vDi.Exists && (vDi.Attributes & FileAttributes.ReparsePoint) == 0) {
                        var vf = vDi.EnumerateFiles("*.gguf").FirstOrDefault(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length >= 24);
                        if (vf != null) model.VisionPath = vf.FullName;
                    }
                }
                if (string.IsNullOrEmpty(model.AudioPath)) {
                    var aDi = new DirectoryInfo(Path.Combine(dir, "audio"));
                    if (aDi.Exists && (aDi.Attributes & FileAttributes.ReparsePoint) == 0) {
                        var af = aDi.EnumerateFiles("*.gguf").FirstOrDefault(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length >= 24);
                        if (af != null) model.AudioPath = af.FullName;
                    }
                }
                if (model.TtsPaths.Length == 0) {
                    var tDi = new DirectoryInfo(Path.Combine(dir, "tts"));
                    if (tDi.Exists && (tDi.Attributes & FileAttributes.ReparsePoint) == 0) {
                        var tfs = tDi.EnumerateFiles("*.gguf")
                            .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length >= 24)
                            .Select(f => f.FullName)
                            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        if (tfs.Length > 0) model.TtsPaths = tfs;
                    }
                }
                if (string.IsNullOrEmpty(model.Token2WavDirectory)) {
                    var wDi = new DirectoryInfo(Path.Combine(dir, "token2wav-gguf"));
                    if (wDi.Exists && (wDi.Attributes & FileAttributes.ReparsePoint) == 0 &&
                        Token2WavRequiredFiles.All(req => IsRegularNonReparseFile(Path.Combine(wDi.FullName, req), 24))) {
                        model.Token2WavDirectory = wDi.FullName;
                    }
                }
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static bool IsRegularNonReparseFile(string path, long minBytes = 1)
        {
            try {
                var fi = new FileInfo(path);
                return fi.Exists && (fi.Attributes & FileAttributes.ReparsePoint) == 0 && fi.Length >= minBytes;
            } catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
