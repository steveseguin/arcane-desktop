using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Pure non-UI protocol constants, DTOs, and wire serializers/parsers for arcane-v2.11-universal
    // vision telemetry (Wave FA), /v1/realtime video policies + request_hd, and /health host-cache budget (Waves EV/EW).
    internal static class ArcaneVideoPolicy
    {
        internal const string Full = "full";
        internal const string ExactSliceCache = "exact_slice_cache";
        internal const string AdaptiveOverview = "adaptive_overview";
        internal const string Adaptive = "adaptive";
        internal const string Overview = "overview";
        internal const string ReducedSlice = "reduced_slice";

        static readonly HashSet<string> ValidRealtimePolicies = new HashSet<string>(StringComparer.Ordinal) {
            Full, ExactSliceCache, AdaptiveOverview, Adaptive, Overview
        };

        static readonly HashSet<string> ValidTelemetryPolicies = new HashSet<string>(StringComparer.Ordinal) {
            Full, ExactSliceCache, AdaptiveOverview, Adaptive, Overview, ReducedSlice
        };

        internal static string Normalize(string raw, bool defaultToFull = true)
        {
            if (string.IsNullOrWhiteSpace(raw)) {
                if (defaultToFull) return Full;
                throw new ArgumentException("Video policy is required.", nameof(raw));
            }
            string normalized = raw.Trim().ToLowerInvariant();
            if (!ValidRealtimePolicies.Contains(normalized))
                throw new ArgumentException(
                    "Unsupported video policy '" + raw + "'; expected full, exact_slice_cache, adaptive_overview, adaptive, or overview.",
                    nameof(raw));
            return normalized;
        }

        internal static string NormalizeTelemetry(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string normalized = raw.Trim().ToLowerInvariant();
            return ValidTelemetryPolicies.Contains(normalized) ? normalized : null;
        }

        // universal_server.py normalizes "adaptive_overview" -> "adaptive" in session.updated (173db7d8).
        internal static string CanonicalServerPolicy(string raw)
        {
            string norm = NormalizeTelemetry(raw);
            if (norm == null) return null;
            return string.Equals(norm, AdaptiveOverview, StringComparison.Ordinal) ? Adaptive : norm;
        }

        internal static bool AreEquivalent(string requested, string serverReported)
        {
            string a = CanonicalServerPolicy(requested);
            string b = CanonicalServerPolicy(serverReported);
            return a != null && b != null && string.Equals(a, b, StringComparison.Ordinal);
        }

        internal static bool IsOptInNonDefault(string policy) =>
            !string.Equals(Normalize(policy), Full, StringComparison.Ordinal);
    }

    internal sealed class VisionTelemetry
    {
        internal string VisionPolicy { get; private set; }
        internal string ScopeLabel { get; private set; }
        internal int? EffectiveMaxSliceNums { get; private set; }
        internal int? Rows { get; private set; }
        internal bool? Cached { get; private set; }
        internal double? EncodeMs { get; private set; }
        internal double? VitMs { get; private set; }
        internal int? SliceHits { get; private set; }
        internal int? SliceMisses { get; private set; }
        internal double? SliceCacheMs { get; private set; }

        internal bool HasAnyData =>
            VisionPolicy != null || ScopeLabel != null || EffectiveMaxSliceNums.HasValue ||
            Rows.HasValue || Cached.HasValue || EncodeMs.HasValue || VitMs.HasValue ||
            SliceHits.HasValue || SliceMisses.HasValue || SliceCacheMs.HasValue;

        internal static int? ParseNonNegInt(object value)
        {
            if (value is int i && i >= 0) return i;
            if (value is long l && l >= 0 && l <= int.MaxValue) return (int)l;
            return null;
        }

        internal static int? ParseSignedInt(object value)
        {
            if (value is int i) return i;
            if (value is long l && l >= int.MinValue && l <= int.MaxValue) return (int)l;
            return null;
        }

        internal static bool? ParseBool(object value)
        {
            if (value is bool b) return b;
            return null;
        }

        internal static double? ParseNonNegDouble(object value)
        {
            double d;
            if (value is int i) d = i;
            else if (value is long l) d = l;
            else if (value is double dbl) d = dbl;
            else if (value is decimal dec) d = (double)dec;
            else return null;
            return d >= 0 && !double.IsNaN(d) && !double.IsInfinity(d) ? (double?)d : null;
        }

        internal static double? ParsePosDouble(object value)
        {
            var d = ParseNonNegDouble(value);
            return d.HasValue && d.Value > 0 ? d : null;
        }

        internal static VisionTelemetry FromHeaders(HttpResponseMessage response)
        {
            if (response == null) return null;
            string First(string name) => response.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

            var t = new VisionTelemetry();
            string rawPolicy = First("X-Arcane-Vision-Policy");
            t.VisionPolicy = ArcaneVideoPolicy.NormalizeTelemetry(rawPolicy);
            if (int.TryParse(First("X-Arcane-Max-Slice-Nums"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cap) && cap > 0)
                t.EffectiveMaxSliceNums = cap;
            if (int.TryParse(First("X-Arcane-Vision-Rows"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rows) && rows >= 0)
                t.Rows = rows;
            string cached = First("X-Arcane-Vision-Cached");
            if (cached == "1" || string.Equals(cached, "true", StringComparison.OrdinalIgnoreCase)) t.Cached = true;
            else if (cached == "0" || string.Equals(cached, "false", StringComparison.OrdinalIgnoreCase)) t.Cached = false;
            if (double.TryParse(First("X-Arcane-Vision-Encode-Ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out double enc) &&
                enc >= 0 && !double.IsNaN(enc) && !double.IsInfinity(enc))
                t.EncodeMs = enc;
            if (double.TryParse(First("X-Arcane-Vision-Vit-Ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out double vit) &&
                vit >= 0 && !double.IsNaN(vit) && !double.IsInfinity(vit))
                t.VitMs = vit;
            if (int.TryParse(First("X-Arcane-Vision-Slice-Hits"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hits) && hits >= 0)
                t.SliceHits = hits;
            if (int.TryParse(First("X-Arcane-Vision-Slice-Misses"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int misses) && misses >= 0)
                t.SliceMisses = misses;

            if (!t.HasAnyData) return null;
            if (t.VisionPolicy == null) t.VisionPolicy = ArcaneVideoPolicy.Full;
            return t;
        }

        internal static VisionTelemetry FromPayload(object visionMeta, VisionTelemetry existing = null)
        {
            if (visionMeta == null) return existing;
            var map = visionMeta as IDictionary<string, object>;
            if (map == null) return existing;

            var t = existing ?? new VisionTelemetry();
            string payloadPolicy = ArcaneVideoPolicy.NormalizeTelemetry(Json.Str(visionMeta, "vision_policy"));
            if (payloadPolicy != null) t.VisionPolicy = payloadPolicy;
            string scope = Json.Str(visionMeta, "scope_label");
            if (!string.IsNullOrWhiteSpace(scope)) t.ScopeLabel = scope.Trim();

            var cap = ParseNonNegInt(Json.Get(visionMeta, "effective_max_slice_nums"));
            if (cap.HasValue && cap.Value > 0) t.EffectiveMaxSliceNums = cap;
            var rows = ParseNonNegInt(Json.Get(visionMeta, "rows"));
            if (rows.HasValue) t.Rows = rows;
            var cached = ParseBool(Json.Get(visionMeta, "cached"));
            if (cached.HasValue) t.Cached = cached;
            var enc = ParseNonNegDouble(Json.Get(visionMeta, "vision_encode_ms"));
            if (enc.HasValue) t.EncodeMs = enc;
            var vit = ParseNonNegDouble(Json.Get(visionMeta, "vit_gpu_ms"));
            if (vit.HasValue) t.VitMs = vit;

            // Never fabricate slice-cache hits/misses/latency when absent or null pre-Wave-7 C++.
            var hits = ParseNonNegInt(Json.Get(visionMeta, "slice_cache_hits"));
            if (hits.HasValue) t.SliceHits = hits;
            var misses = ParseNonNegInt(Json.Get(visionMeta, "slice_cache_misses"));
            if (misses.HasValue) t.SliceMisses = misses;
            var scMs = ParseNonNegDouble(Json.Get(visionMeta, "slice_cache_ms"));
            if (scMs.HasValue) t.SliceCacheMs = scMs;

            if (!t.HasAnyData) return existing;
            if (t.VisionPolicy == null) t.VisionPolicy = ArcaneVideoPolicy.Full;
            return t;
        }
    }

    internal sealed class HostCacheBudgetSnapshot
    {
        internal string Status { get; private set; }
        internal string CapSource { get; private set; }
        internal string BudgetScope { get; private set; }
        internal bool? ExplicitOverride { get; private set; }
        internal int? LiveMemAvailableMiB { get; private set; }
        internal int? StartupMemAvailableMiB { get; private set; }
        internal int? PerReplicaCapMiB { get; private set; }
        internal int? AggregateCapMiB { get; private set; }
        internal int? HeadroomAfterCapMiB { get; private set; }
        internal double? PrefillStallTimeoutSeconds { get; private set; }
        internal string EvaluatedAtUtc { get; private set; }
        internal string Warning { get; private set; }

        internal static HostCacheBudgetSnapshot FromHealth(object health)
        {
            if (health == null) return null;
            var budget = Json.Get(health, "host_cache_budget");
            var prefillTimeout = VisionTelemetry.ParsePosDouble(Json.Get(health, "prefill_stall_timeout_s"));
            var topLiveMem = VisionTelemetry.ParseNonNegInt(Json.Get(health, "live_mem_available_mib"));
            if (budget == null && !prefillTimeout.HasValue && !topLiveMem.HasValue) return null;

            return new HostCacheBudgetSnapshot {
                Status = Json.Str(budget, "status"),
                CapSource = Json.Str(budget, "cap_source"),
                BudgetScope = Json.Str(budget, "budget_scope"),
                ExplicitOverride = VisionTelemetry.ParseBool(Json.Get(budget, "explicit_override")),
                LiveMemAvailableMiB = topLiveMem ?? VisionTelemetry.ParseNonNegInt(Json.Get(budget, "live_mem_available_mib")),
                StartupMemAvailableMiB = VisionTelemetry.ParseNonNegInt(Json.Get(budget, "mem_available_mib")),
                PerReplicaCapMiB = VisionTelemetry.ParseNonNegInt(Json.Get(budget, "per_replica_cap_mib")),
                AggregateCapMiB = VisionTelemetry.ParseNonNegInt(Json.Get(budget, "aggregate_cap_mib")),
                HeadroomAfterCapMiB = VisionTelemetry.ParseSignedInt(Json.Get(budget, "headroom_after_cap_mib")),
                PrefillStallTimeoutSeconds = prefillTimeout,
                EvaluatedAtUtc = Json.Str(budget, "evaluated_at_utc"),
                Warning = Json.Str(budget, "warning")
            };
        }
    }

    internal sealed class RealtimeVideoSessionOptions
    {
        string policy = ArcaneVideoPolicy.Full;
        internal string Policy
        {
            get => policy;
            set => policy = ArcaneVideoPolicy.Normalize(value, defaultToFull: true);
        }

        internal int? KeyframeIntervalFrames { get; set; }
        internal int? KeyframeIntervalMs { get; set; }
        internal int? MaxPendingFrames { get; set; }

        internal void Validate()
        {
            policy = ArcaneVideoPolicy.Normalize(policy, defaultToFull: true);
            if (KeyframeIntervalFrames.HasValue && KeyframeIntervalFrames.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(KeyframeIntervalFrames), "keyframe_interval_frames must be >= 1.");
            if (KeyframeIntervalMs.HasValue && KeyframeIntervalMs.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(KeyframeIntervalMs), "keyframe_interval_ms must be >= 1.");
            if (MaxPendingFrames.HasValue && (MaxPendingFrames.Value < 1 || MaxPendingFrames.Value > 32))
                throw new ArgumentOutOfRangeException(nameof(MaxPendingFrames), "max_pending_frames must be in 1..32.");
        }

        internal Uri BuildRealtimeUri(string serverAddress, string model = null, string wireProtocol = null, bool includeDefaultPolicy = false)
        {
            Validate();
            if (string.IsNullOrWhiteSpace(serverAddress))
                throw new ArgumentException("Server address is required.", nameof(serverAddress));
            if (serverAddress.Any(char.IsControl))
                throw new ArgumentException("Server address must not contain control characters.", nameof(serverAddress));
            string trimmed = serverAddress.Trim();
            var baseUri = new Uri(trimmed, UriKind.Absolute);
            if (!string.IsNullOrEmpty(baseUri.UserInfo))
                throw new ArgumentException("Server address must not contain embedded credentials.", nameof(serverAddress));
            string wsScheme;
            if (baseUri.Scheme == "http" || baseUri.Scheme == "ws") wsScheme = "ws";
            else if (baseUri.Scheme == "https" || baseUri.Scheme == "wss") wsScheme = "wss";
            else throw new ArgumentException("Unsupported scheme for realtime URI: " + baseUri.Scheme, nameof(serverAddress));

            var queryParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(model))
                queryParts.Add("model=" + Uri.EscapeDataString(model.Trim()));
            if (!string.IsNullOrWhiteSpace(wireProtocol)) {
                string proto = wireProtocol.Trim().ToLowerInvariant();
                if (proto != "ga" && proto != "p3a" && proto != "beta")
                    throw new ArgumentException("Unsupported realtime wire protocol: " + wireProtocol, nameof(wireProtocol));
                queryParts.Add("protocol=" + Uri.EscapeDataString(proto));
            }
            if (includeDefaultPolicy || ArcaneVideoPolicy.IsOptInNonDefault(policy))
                queryParts.Add("video_policy=" + Uri.EscapeDataString(policy));

            var builder = new UriBuilder(baseUri) {
                Scheme = wsScheme,
                Path = "/v1/realtime",
                Query = string.Join("&", queryParts),
                Fragment = ""
            };
            return builder.Uri;
        }

        internal string SerializeSessionUpdate()
        {
            Validate();
            var video = new Dictionary<string, object> {
                ["policy"] = policy
            };
            if (KeyframeIntervalFrames.HasValue)
                video["keyframe_interval_frames"] = KeyframeIntervalFrames.Value;
            if (KeyframeIntervalMs.HasValue)
                video["keyframe_interval_ms"] = KeyframeIntervalMs.Value;
            if (MaxPendingFrames.HasValue)
                video["max_pending_frames"] = MaxPendingFrames.Value;

            return Json.Write(new Dictionary<string, object> {
                ["type"] = "session.update",
                ["session"] = new Dictionary<string, object> {
                    ["video"] = video
                }
            });
        }
    }

    internal sealed class RealtimeVideoProcessedEvent
    {
        internal string EventType { get; set; }
        internal int? FrameSeq { get; set; }
        internal string FrameId { get; set; }
        internal string ImageId { get; set; }
        internal long? TimestampMs { get; set; }
        internal string Policy { get; set; }
        internal string ScopeLabel { get; set; }
        internal int? MaxSliceNums { get; set; }
        internal bool? IsFreshFullDetail { get; set; }
        internal bool? IsHdFrame { get; set; }
        internal string HdReason { get; set; }
        internal int? CachedSlices { get; set; }
        internal int? TotalSlices { get; set; }
        internal bool? EngineSliceCacheSupported { get; set; }
        internal int? EngineSliceHits { get; set; }
        internal int? EngineSliceMisses { get; set; }
        internal double? EngineSliceCacheMs { get; set; }
        internal int? VitBatchYields { get; set; }
        internal int? PrefillChunkYields { get; set; }
    }

    internal static class RealtimeVideoEvents
    {
        internal const string TypeAppend = "input_video_buffer.append";
        internal const string TypeRequestHd = "input_video_buffer.request_hd";
        internal const string TypeClear = "input_video_buffer.clear";
        internal const string TypeReset = "input_video_buffer.reset";
        internal const string TypeProcessed = "input_video_buffer.processed";
        internal const string TypeCommitted = "input_video_buffer.committed";
        internal const string TypeHdRequested = "input_video_buffer.hd_requested";

        internal static string SerializeRequestHd(string reason = "on_demand")
        {
            string clean = string.IsNullOrWhiteSpace(reason) ? "on_demand" : reason.Trim();
            if (clean.Length > 128 || clean.Any(char.IsControl))
                throw new ArgumentException("HD request reason must be <= 128 printable characters.", nameof(reason));
            return Json.Write(new Dictionary<string, object> {
                ["type"] = TypeRequestHd,
                ["reason"] = clean
            });
        }

        internal static string SerializeAppendFrame(
            int width,
            int height,
            byte[] rgbBytes,
            long timestampMs,
            bool requestHd = false,
            string hdReason = null)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "Frame dimensions must be positive.");
            if (rgbBytes == null)
                throw new ArgumentNullException(nameof(rgbBytes));
            if ((long)width > long.MaxValue / 3L / height)
                throw new ArgumentOutOfRangeException(nameof(width), "Frame dimensions overflow payload length.");
            long expected = (long)width * height * 3;
            if (rgbBytes.LongLength != expected)
                throw new ArgumentException("RGB24 payload length must equal width * height * 3.", nameof(rgbBytes));
            if (timestampMs < 0)
                throw new ArgumentOutOfRangeException(nameof(timestampMs), "timestamp_ms must be non-negative.");

            var payload = new Dictionary<string, object> {
                ["type"] = TypeAppend,
                ["width"] = width,
                ["height"] = height,
                ["timestamp_ms"] = timestampMs,
                ["rgb_base64"] = Convert.ToBase64String(rgbBytes)
            };
            if (requestHd) {
                payload["request_hd"] = true;
                if (!string.IsNullOrWhiteSpace(hdReason)) {
                    string clean = hdReason.Trim();
                    if (clean.Length > 128 || clean.Any(char.IsControl))
                        throw new ArgumentException("hd_reason must be <= 128 printable characters.", nameof(hdReason));
                    payload["hd_reason"] = clean;
                }
            }
            return Json.Write(payload);
        }

        internal static string SerializeClear() =>
            Json.Write(new Dictionary<string, object> { ["type"] = TypeClear });

        internal static string SerializeReset() =>
            Json.Write(new Dictionary<string, object> { ["type"] = TypeReset });

        static long? ParseNonNegLong(object value)
        {
            if (value is int i && i >= 0) return i;
            if (value is long l && l >= 0) return l;
            return null;
        }

        internal static bool TryParseProcessedEvent(string json, out RealtimeVideoProcessedEvent parsed)
        {
            parsed = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            object obj;
            try { obj = Json.Read(json); }
            catch (Exception) { return false; }
            return TryParseProcessedEvent(obj, out parsed);
        }

        internal static bool TryParseProcessedEvent(object obj, out RealtimeVideoProcessedEvent parsed)
        {
            parsed = null;
            if (obj == null) return false;
            string kind = Json.Str(obj, "type");
            if (kind != TypeProcessed && kind != TypeCommitted) return false;

            string rawPolicy = Json.Str(obj, "policy");
            string normPolicy = ArcaneVideoPolicy.NormalizeTelemetry(rawPolicy) ?? ArcaneVideoPolicy.Full;
            parsed = new RealtimeVideoProcessedEvent {
                EventType = kind,
                FrameSeq = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "frame_seq")),
                FrameId = Json.Str(obj, "frame_id"),
                ImageId = Json.Str(obj, "image_id"),
                TimestampMs = ParseNonNegLong(Json.Get(obj, "timestamp_ms")),
                Policy = normPolicy,
                ScopeLabel = Json.Str(obj, "scope_label"),
                MaxSliceNums = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "max_slice_nums")),
                IsFreshFullDetail = VisionTelemetry.ParseBool(Json.Get(obj, "is_fresh_full_detail")),
                IsHdFrame = VisionTelemetry.ParseBool(Json.Get(obj, "is_hd_frame")),
                HdReason = Json.Str(obj, "hd_reason"),
                CachedSlices = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "cached_slices")),
                TotalSlices = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "total_slices")),
                EngineSliceCacheSupported = VisionTelemetry.ParseBool(Json.Get(obj, "engine_slice_cache_supported")),
                EngineSliceHits = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "engine_slice_hits")),
                EngineSliceMisses = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "engine_slice_misses")),
                EngineSliceCacheMs = VisionTelemetry.ParseNonNegDouble(Json.Get(obj, "engine_slice_cache_ms")),
                VitBatchYields = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "vit_batch_yields")),
                PrefillChunkYields = VisionTelemetry.ParseNonNegInt(Json.Get(obj, "prefill_chunk_yields"))
            };
            return true;
        }

        internal static bool TryParseHdRequestedEvent(string json, out string reason, out bool pendingHd)
        {
            reason = null;
            pendingHd = false;
            if (string.IsNullOrWhiteSpace(json)) return false;
            object obj;
            try { obj = Json.Read(json); }
            catch (Exception) { return false; }
            if (Json.Str(obj, "type") != TypeHdRequested) return false;
            reason = Json.Str(obj, "reason");
            pendingHd = Json.Flag(obj, "pending_hd");
            return true;
        }
    }

    // Pure non-UI numeric semver comparator and manifest SHA-256 verifier for Arcane release bundles
    // (guarantees arcane-v2.11.1 > arcane-v2.11 > arcane-v2.10 > arcane-v2.9 instead of lexicographic '9' > '1').
    internal static class ArcaneReleaseVersion
    {
        internal const string RecommendedEngineRelease = "arcane-v2.11-universal";
        internal const string V212EngineRelease = "arcane-v2.12-universal";
        const long MaxManifestBytes = 4L * 1024L * 1024L;

        static readonly Regex VersionPattern = new Regex(
            @"(?:^|[^A-Za-z0-9])v?(\d+)\.(\d+)(?:\.(\d+))?(?=[^0-9]|$)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static bool IsAtLeast(string version, string minimum = RecommendedEngineRelease)
        {
            if (!TryParse(version, out int aMaj, out int aMin, out int aPat)) return false;
            if (!TryParse(minimum ?? RecommendedEngineRelease, out int bMaj, out int bMin, out int bPat)) return false;
            int c = aMaj.CompareTo(bMaj);
            if (c != 0) return c > 0;
            c = aMin.CompareTo(bMin);
            if (c != 0) return c > 0;
            return aPat.CompareTo(bPat) >= 0;
        }

        internal static bool VerifyReleaseManifestFile(
            string bundleRoot,
            string manifestPath,
            out string releaseTag,
            out string error,
            string minimumRelease = null)
        {
            releaseTag = null;
            error = null;
            if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath)) {
                error = "Release manifest file not found.";
                return false;
            }
            try {
                FileAttributes mAttrs = File.GetAttributes(manifestPath);
                if ((mAttrs & FileAttributes.ReparsePoint) != 0) {
                    error = "Release manifest must not be a reparse point.";
                    return false;
                }
                long mLen = new FileInfo(manifestPath).Length;
                if (mLen <= 0 || mLen > MaxManifestBytes) {
                    error = "Release manifest size is out of bounds.";
                    return false;
                }
            } catch (Exception ex) {
                error = "Cannot inspect release manifest: " + ex.Message;
                return false;
            }
            object manifest;
            try {
                manifest = Json.Read(File.ReadAllText(manifestPath, Encoding.UTF8));
            } catch (Exception ex) {
                error = "Invalid release manifest JSON: " + ex.Message;
                return false;
            }
            if (!(manifest is IDictionary<string, object>)) {
                error = "Release manifest must be a JSON object.";
                return false;
            }
            releaseTag = Json.Str(manifest, "release")
                ?? Json.Str(manifest, "version")
                ?? Json.Str(manifest, "tag");
            if (!TryParse(releaseTag, out _, out _, out _)) {
                error = "Release manifest is missing a valid semver version/release tag.";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(minimumRelease) && !IsAtLeast(releaseTag, minimumRelease)) {
                error = "Release '" + releaseTag + "' is older than required minimum '" + minimumRelease + "'.";
                return false;
            }
            return VerifyManifestBinaries(bundleRoot, manifest, out error);
        }

        internal static string SelectNewestVerifiedBundle(
            IEnumerable<string> bundleDirs,
            out string selectedVersion,
            out string error,
            string minimumRelease = null)
        {
            selectedVersion = null;
            error = null;
            if (bundleDirs == null) {
                error = "No release bundle directories supplied.";
                return null;
            }
            var candidates = new List<Tuple<string, string>>();
            foreach (var dir in bundleDirs) {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                string name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                candidates.Add(Tuple.Create(dir, name ?? dir));
            }
            candidates.Sort((x, y) => Compare(y.Item2, x.Item2));
            string lastError = "No verified release bundle found.";
            foreach (var pair in candidates) {
                string manifestPath = Path.Combine(pair.Item1, "manifest.json");
                if (VerifyReleaseManifestFile(pair.Item1, manifestPath, out string tag, out string verifyErr, minimumRelease)) {
                    selectedVersion = tag;
                    error = null;
                    return pair.Item1;
                }
                lastError = verifyErr ?? lastError;
            }
            error = lastError;
            return null;
        }

        internal static bool TryParse(string text, out int major, out int minor, out int patch)
        {
            major = minor = patch = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var match = VersionPattern.Match(text);
            if (!match.Success) return false;
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out major)) return false;
            if (!int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out minor)) return false;
            if (match.Groups[3].Success &&
                !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patch)) return false;
            return true;
        }

        internal static int Compare(string a, string b)
        {
            bool ha = TryParse(a, out int aMaj, out int aMin, out int aPat);
            bool hb = TryParse(b, out int bMaj, out int bMin, out int bPat);
            if (ha != hb) return ha ? 1 : -1;
            if (ha) {
                int c = aMaj.CompareTo(bMaj);
                if (c != 0) return c;
                c = aMin.CompareTo(bMin);
                if (c != 0) return c;
                c = aPat.CompareTo(bPat);
                if (c != 0) return c;
            }
            return StringComparer.Ordinal.Compare(a ?? "", b ?? "");
        }

        internal static string[] OrderNewestFirst(IEnumerable<string> names)
        {
            if (names == null) return Array.Empty<string>();
            var list = names.Where(n => n != null).ToList();
            list.Sort((x, y) => Compare(y, x));
            return list.ToArray();
        }

        internal static bool VerifyManifestBinaries(string bundleRoot, object manifest, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(bundleRoot) || !Directory.Exists(bundleRoot)) {
                error = "Release bundle directory not found.";
                return false;
            }
            var binaries = Json.Get(manifest, "binaries") as IDictionary<string, object>;
            if (binaries == null || binaries.Count == 0) {
                error = "Release manifest is missing a binaries map.";
                return false;
            }
            string rootFull = Path.GetFullPath(bundleRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            foreach (var kv in binaries) {
                string rel = Json.Str(kv.Value, "path");
                string expected = Json.Str(kv.Value, "sha256");
                if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) ||
                    rel.IndexOf(':') >= 0 || rel.Any(char.IsControl)) {
                    error = "Invalid binary path in manifest for '" + kv.Key + "'.";
                    return false;
                }
                string[] segs = rel.Split('/', '\\');
                if (segs.Any(s => s == ".." || SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(s))) {
                    error = "Manifest binary path escapes bundle root: '" + rel + "'.";
                    return false;
                }
                string candidate;
                try {
                    candidate = Path.GetFullPath(Path.Combine(bundleRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                } catch (Exception) {
                    error = "Invalid binary path in manifest for '" + kv.Key + "'.";
                    return false;
                }
                if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) {
                    error = "Manifest binary path escapes bundle root: '" + rel + "'.";
                    return false;
                }
                if (!File.Exists(candidate)) {
                    error = "Missing binary '" + rel + "' in release bundle.";
                    return false;
                }
                try {
                    string check = candidate;
                    string rootTrimmed = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    while (!string.IsNullOrEmpty(check) &&
                           !string.Equals(check.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), rootTrimmed, StringComparison.OrdinalIgnoreCase)) {
                        if ((File.GetAttributes(check) & FileAttributes.ReparsePoint) != 0) {
                            error = "Manifest binary path traverses a reparse point: '" + rel + "'.";
                            return false;
                        }
                        string parent = Path.GetDirectoryName(check);
                        if (string.IsNullOrEmpty(parent) || string.Equals(parent, check, StringComparison.OrdinalIgnoreCase)) break;
                        check = parent;
                    }
                } catch (Exception ex) {
                    error = "Cannot inspect binary '" + rel + "' in release bundle: " + ex.Message;
                    return false;
                }
                if (string.IsNullOrWhiteSpace(expected) || expected.Length != 64) {
                    error = "Missing or invalid SHA-256 digest in manifest for '" + rel + "'.";
                    return false;
                }
                string actual;
                try {
                    using (var sha = SHA256.Create())
                    using (var stream = File.OpenRead(candidate)) {
                        actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                    }
                } catch (IOException ex) {
                    error = "Cannot read binary '" + rel + "' in release bundle: " + ex.Message;
                    return false;
                } catch (UnauthorizedAccessException ex) {
                    error = "Access denied reading binary '" + rel + "' in release bundle: " + ex.Message;
                    return false;
                }
                if (!string.Equals(actual, expected.Trim().ToLowerInvariant(), StringComparison.Ordinal)) {
                    error = "SHA-256 mismatch for '" + rel + "' (expected " + expected + ", got " + actual + ").";
                    return false;
                }
            }
            return true;
        }
    }
}
