using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal enum ArcaneCapV1PeerStatus
    {
        Online,
        Busy,
        Stale,
        Offline
    }

    internal sealed class ArcaneCapV1GpuInfo
    {
        internal string Name { get; set; } = "";
        internal double VramGb { get; set; }
    }

    internal sealed class ArcaneCapV1PeerEntry
    {
        internal string Schema { get; set; } = ArcaneCapV1PeerListService.SchemaId;
        internal string PeerId { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string Runtime { get; set; } = "";
        internal string Provider { get; set; } = "";
        internal string Host { get; set; } = "";
        internal ArcaneCapV1GpuInfo[] Gpus { get; set; } = Array.Empty<ArcaneCapV1GpuInfo>();
        internal double TotalVramGb { get; set; }
        internal string[] Models { get; set; } = Array.Empty<string>();
        internal string[] Capabilities { get; set; } = Array.Empty<string>();
        internal ArcaneCapV1PeerStatus Status { get; set; }
        internal string RawStatus { get; set; } = "";
        internal DateTimeOffset? LastSeenUtc { get; set; }
        internal double? LatencyMs { get; set; }
        internal bool IsStale { get; set; }

        internal bool HasCapability(string capability) =>
            !string.IsNullOrWhiteSpace(capability) && Capabilities != null &&
            Capabilities.Any(c => string.Equals(c, capability.Trim(), StringComparison.OrdinalIgnoreCase));

        internal bool SupportsModel(string modelId) =>
            string.IsNullOrWhiteSpace(modelId) || (Models != null &&
            Models.Any(m => string.Equals(m, modelId.Trim(), StringComparison.Ordinal)));

        internal ArcaneCapV1PeerEntry CloneWithStatus(ArcaneCapV1PeerStatus nextStatus, bool isStale) =>
            new ArcaneCapV1PeerEntry {
                Schema = Schema,
                PeerId = PeerId,
                DisplayName = DisplayName,
                Runtime = Runtime,
                Provider = Provider,
                Host = Host,
                Gpus = Gpus,
                TotalVramGb = TotalVramGb,
                Models = Models,
                Capabilities = Capabilities,
                Status = nextStatus,
                RawStatus = RawStatus,
                LastSeenUtc = LastSeenUtc,
                LatencyMs = LatencyMs,
                IsStale = isStale
            };

        internal ArcaneCapabilityAdvertisement ToAdvertisement() =>
            ArcaneCapabilityAdvertisement.Build(
                peerId: PeerId,
                runtime: Runtime,
                provider: Provider,
                gpus: (Gpus ?? Array.Empty<ArcaneCapV1GpuInfo>()).Select(g => g.Name).Where(n => !string.IsNullOrEmpty(n)),
                models: Models,
                features: Capabilities,
                zeroArchive: HasCapability("zero_archive"),
                maxCtx: 0,
                endpoints: string.IsNullOrEmpty(Host) ? Array.Empty<string>() : new[] { Host });
    }

    internal sealed class ArcaneCapV1PeerListSnapshot
    {
        internal string Schema { get; set; } = ArcaneCapV1PeerListService.SchemaId;
        internal DateTimeOffset? GeneratedAtUtc { get; set; }
        internal ArcaneCapV1PeerEntry[] Peers { get; set; } = Array.Empty<ArcaneCapV1PeerEntry>();
        internal int OnlineCount => Peers == null ? 0 : Peers.Count(p => p.Status == ArcaneCapV1PeerStatus.Online);
        internal int BusyCount => Peers == null ? 0 : Peers.Count(p => p.Status == ArcaneCapV1PeerStatus.Busy);
        internal int StaleCount => Peers == null ? 0 : Peers.Count(p => p.Status == ArcaneCapV1PeerStatus.Stale);
        internal int OfflineCount => Peers == null ? 0 : Peers.Count(p => p.Status == ArcaneCapV1PeerStatus.Offline);
    }

    internal sealed class ArcaneCapV1PeerFilter
    {
        internal string[] RequiredCapabilities { get; set; } = Array.Empty<string>();
        internal string RequiredModel { get; set; }
        internal double? MinVramGb { get; set; }
        internal bool IncludeBusy { get; set; } = true;
        internal bool IncludeStale { get; set; }
        internal bool IncludeOffline { get; set; }
        internal TimeSpan? StaleTtl { get; set; }
        internal DateTimeOffset? AsOfUtc { get; set; }
    }

    internal sealed class ArcaneCapV1FetchResult
    {
        internal bool Success { get; set; }
        internal int StatusCode { get; set; }
        internal string ErrorCode { get; set; }
        internal string Error { get; set; }
        internal ArcaneCapV1PeerListSnapshot Snapshot { get; set; }
    }

    internal sealed class ArcaneCapV1PeerListOptions
    {
        internal bool AllowRemoteEndpoint { get; set; }
        internal TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);
        internal int MaxPayloadBytes { get; set; } = ArcaneCapV1PeerListService.DefaultMaxPayloadBytes;
        internal TimeSpan DefaultStaleTtl { get; set; } = TimeSpan.FromSeconds(60);

        internal void Validate()
        {
            if (Timeout <= TimeSpan.Zero || Timeout > TimeSpan.FromSeconds(60))
                throw new ArgumentOutOfRangeException(nameof(Timeout), "Timeout must be > 0 and <= 60 seconds.");
            if (MaxPayloadBytes < 256 || MaxPayloadBytes > ArcaneCapV1PeerListService.MaxAllowedPayloadBytes)
                throw new ArgumentOutOfRangeException(nameof(MaxPayloadBytes), "MaxPayloadBytes must be in 256..4194304.");
            if (DefaultStaleTtl <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(DefaultStaleTtl), "DefaultStaleTtl must be positive.");
        }
    }

    internal interface IArcaneCapV1PeerListService : IDisposable
    {
        Task<ArcaneCapV1FetchResult> FetchPeersAsync(
            string endpointUrl,
            DateTimeOffset? asOfUtc = null,
            TimeSpan? staleTtl = null,
            CancellationToken cancellationToken = default(CancellationToken));
        ArcaneCapV1FetchResult ParseSnapshotJson(
            string json,
            DateTimeOffset? asOfUtc = null,
            TimeSpan? staleTtl = null);
        ArcaneCapV1PeerListSnapshot ApplyStaleness(
            ArcaneCapV1PeerListSnapshot snapshot,
            DateTimeOffset asOfUtc,
            TimeSpan staleTtl);
        ArcaneCapV1PeerEntry[] FilterAndSortPeers(
            ArcaneCapV1PeerListSnapshot snapshot,
            ArcaneCapV1PeerFilter filter = null);
    }

    // Pure-C# service for fetching, validating, pruning, and deterministically ranking
    // arcane-cap-v1 P2P peer lists from local sidecar HTTP/JSON endpoints or snapshot files.
    // Enforces strict loopback-only SSRF guards by default (matching MiniCpmOmniSessionService),
    // bounded timeouts, payload size caps, duplicate-key rejection, and non-finite JSON token checks.
    internal sealed class ArcaneCapV1PeerListService : IArcaneCapV1PeerListService
    {
        internal const string SchemaId = ArcaneCapabilityProtocol.Version;
        internal const string DefaultPeersPath = "/v1/fleet/peers";
        internal const int DefaultMaxPayloadBytes = 512 * 1024;
        internal const int MaxAllowedPayloadBytes = 4 * 1024 * 1024;
        internal const int MaxPeersCount = 512;
        internal const int MaxGpusPerPeer = 64;
        internal const int MaxModelsPerPeer = 256;
        internal const int MaxCapabilitiesPerPeer = 128;

        readonly ArcaneCapV1PeerListOptions options;
        readonly HttpClient client;

        internal ArcaneCapV1PeerListService(ArcaneCapV1PeerListOptions options = null, HttpMessageHandler handler = null)
        {
            this.options = options ?? new ArcaneCapV1PeerListOptions();
            this.options.Validate();

            client = new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            }, disposeHandler: handler == null) {
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = this.options.MaxPayloadBytes
            };
        }

        internal static bool TryValidateEndpointUri(
            string endpointUrl,
            bool allowRemoteEndpoint,
            out Uri validatedUri,
            out string errorCode,
            out string errorMessage)
        {
            validatedUri = null;
            errorCode = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(endpointUrl)) {
                errorCode = "invalid_uri";
                errorMessage = "Peer-list endpoint URL is required.";
                return false;
            }
            string trimmed = endpointUrl.Trim();
            if (trimmed.Any(char.IsControl)) {
                errorCode = "invalid_uri";
                errorMessage = "Peer-list endpoint URL must not contain control characters.";
                return false;
            }

            Uri parsed;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out parsed)) {
                errorCode = "invalid_uri";
                errorMessage = "Invalid peer-list endpoint URL.";
                return false;
            }
            if (!string.IsNullOrEmpty(parsed.UserInfo)) {
                errorCode = "invalid_uri";
                errorMessage = "Peer-list endpoint URL must not contain embedded credentials.";
                return false;
            }
            if (!string.IsNullOrEmpty(parsed.Fragment)) {
                errorCode = "invalid_uri";
                errorMessage = "Peer-list endpoint URL must not contain a fragment.";
                return false;
            }
            if (MiniCpmOmniSessionService.IsWildcardHost(parsed.Host) ||
                MiniCpmOmniSessionService.IsWildcardHost(parsed.DnsSafeHost)) {
                errorCode = "non_loopback_rejected";
                errorMessage = "Wildcard hosts are rejected for arcane-cap-v1 peer-list endpoints.";
                return false;
            }

            string scheme = parsed.Scheme.ToLowerInvariant();
            bool isHttp = scheme == "http";
            bool isHttps = scheme == "https";
            if (!isHttp && !isHttps) {
                errorCode = "invalid_uri";
                errorMessage = "Unsupported peer-list URL scheme '" + parsed.Scheme + "'.";
                return false;
            }

            bool isLoopback = MiniCpmOmniSessionService.IsStrictLoopbackHost(parsed);
            if (!isLoopback) {
                if (!allowRemoteEndpoint) {
                    errorCode = "non_loopback_rejected";
                    errorMessage = "Non-loopback peer-list endpoint rejected; only 127.0.0.1, localhost, and [::1] are permitted by default.";
                    return false;
                }
                if (isHttp) {
                    errorCode = "non_loopback_rejected";
                    errorMessage = "Non-loopback cleartext http:// peer-list endpoint rejected; remote endpoints must use https://.";
                    return false;
                }
            }

            validatedUri = parsed;
            return true;
        }

        internal static Uri ValidateEndpointUri(string endpointUrl, bool allowRemoteEndpoint = false)
        {
            Uri uri;
            string code;
            string msg;
            if (!TryValidateEndpointUri(endpointUrl, allowRemoteEndpoint, out uri, out code, out msg))
                throw new ArgumentException(msg, nameof(endpointUrl));
            return uri;
        }

        static bool TryParseFiniteDouble(object raw, bool requireNonNegative, out double? value)
        {
            value = null;
            if (raw == null) return true;
            double d;
            if (raw is int i) d = i;
            else if (raw is long l) d = l;
            else if (raw is double dbl) d = dbl;
            else if (raw is decimal dec) d = (double)dec;
            else return false;
            if (double.IsNaN(d) || double.IsInfinity(d)) return false;
            if (requireNonNegative && d < 0.0) return false;
            value = d;
            return true;
        }

        static bool TryParseStatus(string raw, out ArcaneCapV1PeerStatus status)
        {
            status = ArcaneCapV1PeerStatus.Offline;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw) {
                case "online": status = ArcaneCapV1PeerStatus.Online; return true;
                case "busy": status = ArcaneCapV1PeerStatus.Busy; return true;
                case "stale": status = ArcaneCapV1PeerStatus.Stale; return true;
                case "offline": status = ArcaneCapV1PeerStatus.Offline; return true;
                default: return false;
            }
        }

        static bool TryParseUtcTimestamp(IDictionary<string, object> obj, string field, out DateTimeOffset? ts, out string error)
        {
            ts = null;
            error = null;
            object raw;
            if (!obj.TryGetValue(field, out raw) || raw == null) return true;
            string s = raw as string;
            if (string.IsNullOrWhiteSpace(s) || s.Length < 10 || s.Length > 64 || s.Any(char.IsControl) || s.IndexOf('-') < 0) {
                error = "Field '" + field + "' must be an ISO-8601 UTC timestamp string.";
                return false;
            }
            DateTimeOffset parsed;
            if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed)) {
                error = "Field '" + field + "' is not a valid ISO-8601 timestamp: '" + s + "'.";
                return false;
            }
            ts = parsed.ToUniversalTime();
            return true;
        }

        static bool TryParseOptionalText(IDictionary<string, object> obj, string field, int maxLen, bool forbidWhitespace, out string value, out string error)
        {
            value = "";
            error = null;
            object raw;
            if (!obj.TryGetValue(field, out raw) || raw == null) return true;
            string s = raw as string;
            if (s == null || s.Length > maxLen || s.Any(char.IsControl) || (forbidWhitespace && s.Any(char.IsWhiteSpace))) {
                error = "Field '" + field + "' must be a printable string <= " + maxLen + " chars.";
                return false;
            }
            value = s;
            return true;
        }

        static bool TryParseStringList(IDictionary<string, object> obj, string field, int maxItems, int maxItemLen, out string[] list, out string error)
        {
            list = Array.Empty<string>();
            error = null;
            object raw;
            if (!obj.TryGetValue(field, out raw) || raw == null) return true;
            var arr = raw as object[];
            if (arr == null) {
                error = "Field '" + field + "' must be a JSON array of strings.";
                return false;
            }
            if (arr.Length > maxItems) {
                error = "Field '" + field + "' exceeded max item count (" + maxItems + ").";
                return false;
            }
            var result = new List<string>(arr.Length);
            foreach (object elem in arr) {
                string s = elem as string;
                if (string.IsNullOrWhiteSpace(s) || s.Length > maxItemLen || s.Any(char.IsControl)) {
                    error = "Field '" + field + "' contains an invalid string entry.";
                    return false;
                }
                result.Add(s.Trim());
            }
            list = result.ToArray();
            return true;
        }

        static bool TryParseGpus(IDictionary<string, object> obj, out ArcaneCapV1GpuInfo[] gpus, out double totalVramGb, out string error)
        {
            gpus = Array.Empty<ArcaneCapV1GpuInfo>();
            totalVramGb = 0.0;
            error = null;

            object raw;
            if (obj.TryGetValue("gpus", out raw) && raw != null) {
                var arr = raw as object[];
                if (arr == null) {
                    error = "Field 'gpus' must be a JSON array.";
                    return false;
                }
                if (arr.Length > MaxGpusPerPeer) {
                    error = "Field 'gpus' exceeded max item count (" + MaxGpusPerPeer + ").";
                    return false;
                }
                var list = new List<ArcaneCapV1GpuInfo>(arr.Length);
                foreach (object elem in arr) {
                    if (elem is string s) {
                        if (string.IsNullOrWhiteSpace(s) || s.Length > 128 || s.Any(char.IsControl)) {
                            error = "Field 'gpus' contains an invalid GPU string entry.";
                            return false;
                        }
                        list.Add(new ArcaneCapV1GpuInfo { Name = s.Trim(), VramGb = 0.0 });
                    } else if (elem is IDictionary<string, object> gpuMap) {
                        string name;
                        if (!TryParseOptionalText(gpuMap, "name", 128, false, out name, out error) || string.IsNullOrWhiteSpace(name)) {
                            error = error ?? "GPU object must include a non-empty 'name'.";
                            return false;
                        }
                        double? vramGb;
                        if (!TryParseFiniteDouble(Json.Get(gpuMap, "vram_gb"), true, out vramGb)) {
                            error = "GPU '" + name + "' has invalid 'vram_gb'.";
                            return false;
                        }
                        double? vramMb;
                        if (!TryParseFiniteDouble(Json.Get(gpuMap, "vram_mb"), true, out vramMb)) {
                            error = "GPU '" + name + "' has invalid 'vram_mb'.";
                            return false;
                        }
                        double resolvedGb = vramGb ?? (vramMb.HasValue ? vramMb.Value / 1024.0 : 0.0);
                        list.Add(new ArcaneCapV1GpuInfo { Name = name.Trim(), VramGb = resolvedGb });
                        totalVramGb += resolvedGb;
                    } else {
                        error = "Field 'gpus' entries must be strings or objects.";
                        return false;
                    }
                }
                gpus = list.ToArray();
            }

            double? explicitTotal;
            if (!TryParseFiniteDouble(Json.Get(obj, "total_vram_gb"), true, out explicitTotal)) {
                error = "Field 'total_vram_gb' must be a finite non-negative number.";
                return false;
            }
            if (explicitTotal.HasValue) totalVramGb = explicitTotal.Value;
            return true;
        }

        static int HealthRank(ArcaneCapV1PeerStatus status)
        {
            switch (status) {
                case ArcaneCapV1PeerStatus.Online: return 0;
                case ArcaneCapV1PeerStatus.Busy: return 1;
                case ArcaneCapV1PeerStatus.Stale: return 2;
                default: return 3;
            }
        }

        public ArcaneCapV1PeerListSnapshot ApplyStaleness(
            ArcaneCapV1PeerListSnapshot snapshot,
            DateTimeOffset asOfUtc,
            TimeSpan staleTtl)
        {
            if (snapshot == null) return null;
            DateTimeOffset now = asOfUtc.ToUniversalTime();
            TimeSpan ttl = staleTtl > TimeSpan.Zero ? staleTtl : options.DefaultStaleTtl;

            var updated = new List<ArcaneCapV1PeerEntry>((snapshot.Peers ?? Array.Empty<ArcaneCapV1PeerEntry>()).Length);
            foreach (var peer in snapshot.Peers ?? Array.Empty<ArcaneCapV1PeerEntry>()) {
                if (peer == null) continue;
                bool expired = peer.LastSeenUtc.HasValue && (now - peer.LastSeenUtc.Value) > ttl;
                if (peer.Status == ArcaneCapV1PeerStatus.Stale) {
                    updated.Add(peer.CloneWithStatus(ArcaneCapV1PeerStatus.Stale, true));
                } else if (expired && (peer.Status == ArcaneCapV1PeerStatus.Online || peer.Status == ArcaneCapV1PeerStatus.Busy)) {
                    updated.Add(peer.CloneWithStatus(ArcaneCapV1PeerStatus.Stale, true));
                } else {
                    updated.Add(peer.CloneWithStatus(peer.Status, peer.IsStale));
                }
            }

            return new ArcaneCapV1PeerListSnapshot {
                Schema = snapshot.Schema,
                GeneratedAtUtc = snapshot.GeneratedAtUtc,
                Peers = updated.ToArray()
            };
        }

        public ArcaneCapV1PeerEntry[] FilterAndSortPeers(
            ArcaneCapV1PeerListSnapshot snapshot,
            ArcaneCapV1PeerFilter filter = null)
        {
            if (snapshot == null || snapshot.Peers == null || snapshot.Peers.Length == 0)
                return Array.Empty<ArcaneCapV1PeerEntry>();

            var f = filter ?? new ArcaneCapV1PeerFilter();
            ArcaneCapV1PeerListSnapshot effective = snapshot;
            if (f.AsOfUtc.HasValue || f.StaleTtl.HasValue) {
                effective = ApplyStaleness(
                    snapshot,
                    f.AsOfUtc ?? DateTimeOffset.UtcNow,
                    f.StaleTtl ?? options.DefaultStaleTtl);
            }

            string[] reqCaps = (f.RequiredCapabilities ?? Array.Empty<string>())
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .ToArray();

            return effective.Peers
                .Where(p => p != null)
                .Where(p => {
                    if (p.Status == ArcaneCapV1PeerStatus.Online) return true;
                    if (p.Status == ArcaneCapV1PeerStatus.Busy) return f.IncludeBusy;
                    if (p.Status == ArcaneCapV1PeerStatus.Stale) return f.IncludeStale;
                    return f.IncludeOffline;
                })
                .Where(p => reqCaps.All(p.HasCapability))
                .Where(p => p.SupportsModel(f.RequiredModel))
                .Where(p => !f.MinVramGb.HasValue || p.TotalVramGb >= f.MinVramGb.Value)
                .OrderBy(p => HealthRank(p.Status))
                .ThenByDescending(p => p.Capabilities == null ? 0 : p.Capabilities.Length)
                .ThenBy(p => p.LatencyMs.HasValue ? p.LatencyMs.Value : double.MaxValue)
                .ThenBy(p => p.PeerId ?? "", StringComparer.Ordinal)
                .ToArray();
        }

        public ArcaneCapV1FetchResult ParseSnapshotJson(
            string json,
            DateTimeOffset? asOfUtc = null,
            TimeSpan? staleTtl = null)
        {
            if (string.IsNullOrWhiteSpace(json)) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_json",
                    Error = "Empty arcane-cap-v1 peer-list payload."
                };
            }
            if (Encoding.UTF8.GetByteCount(json) > options.MaxPayloadBytes) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "payload_too_large",
                    Error = "arcane-cap-v1 peer-list payload exceeded " + options.MaxPayloadBytes + " byte limit."
                };
            }
            if (ArcaneP2PBridgeClient.HasInvalidBareJsonToken(json)) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_json",
                    Error = "Invalid bare JSON token (such as NaN, Infinity, or undefined) in arcane-cap-v1 payload."
                };
            }
            string dupPath;
            if (CatalogV2Validator.TryFindDuplicateJsonKey(json, out dupPath)) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "duplicate_json_key",
                    Error = "Duplicate JSON key '" + dupPath + "' in arcane-cap-v1 payload."
                };
            }

            object parsed;
            try {
                parsed = Json.Read(json);
            } catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_json",
                    Error = "Malformed JSON in arcane-cap-v1 payload: " + ex.Message
                };
            }

            var root = parsed as IDictionary<string, object>;
            if (root == null) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_schema",
                    Error = "arcane-cap-v1 peer-list root must be a JSON object."
                };
            }

            string schema = Json.Str(root, "schema");
            if (!string.Equals(schema, SchemaId, StringComparison.Ordinal)) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_schema",
                    Error = "Unsupported peer-list schema '" + (schema ?? "") + "' (expected '" + SchemaId + "')."
                };
            }

            DateTimeOffset? generatedAt;
            string tsErr;
            if (!TryParseUtcTimestamp(root, "generated_at_utc", out generatedAt, out tsErr)) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_schema",
                    Error = tsErr
                };
            }

            var rawPeers = Json.Get(root, "peers") as object[];
            if (rawPeers == null) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_schema",
                    Error = "arcane-cap-v1 peer-list payload is missing a 'peers' array."
                };
            }
            if (rawPeers.Length > MaxPeersCount) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = "invalid_schema",
                    Error = "arcane-cap-v1 'peers' array exceeded max count (" + MaxPeersCount + ")."
                };
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var peers = new List<ArcaneCapV1PeerEntry>(rawPeers.Length);

            for (int i = 0; i < rawPeers.Length; i++) {
                var entry = rawPeers[i] as IDictionary<string, object>;
                if (entry == null) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer entry at index " + i + " must be a JSON object."
                    };
                }

                object rawPeerSchema;
                if (entry.TryGetValue("schema", out rawPeerSchema) && rawPeerSchema != null) {
                    if (!(rawPeerSchema is string ps) || !string.Equals(ps, SchemaId, StringComparison.Ordinal)) {
                        return new ArcaneCapV1FetchResult {
                            Success = false,
                            ErrorCode = "invalid_schema",
                            Error = "Peer entry at index " + i + " has unsupported schema (expected '" + SchemaId + "')."
                        };
                    }
                }

                string peerId = Json.Str(entry, "peer_id");
                if (!ArcaneCapabilityProtocol.IsValidPeerId(peerId)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer entry at index " + i + " has an invalid or unsafe 'peer_id'."
                    };
                }
                if (!seenIds.Add(peerId)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Duplicate peer_id '" + peerId + "' in arcane-cap-v1 peer list."
                    };
                }

                string displayName, runtime, provider, host, fieldErr;
                if (!TryParseOptionalText(entry, "display_name", 128, false, out displayName, out fieldErr) ||
                    !TryParseOptionalText(entry, "runtime", 128, false, out runtime, out fieldErr) ||
                    !TryParseOptionalText(entry, "provider", 128, false, out provider, out fieldErr) ||
                    !TryParseOptionalText(entry, "host", 253, true, out host, out fieldErr)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer '" + peerId + "': " + fieldErr
                    };
                }

                ArcaneCapV1GpuInfo[] gpus;
                double totalVramGb;
                if (!TryParseGpus(entry, out gpus, out totalVramGb, out fieldErr)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer '" + peerId + "': " + fieldErr
                    };
                }

                string[] models, capabilities;
                if (!TryParseStringList(entry, "models", MaxModelsPerPeer, 256, out models, out fieldErr) ||
                    !TryParseStringList(entry, "capabilities", MaxCapabilitiesPerPeer, 64, out capabilities, out fieldErr)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer '" + peerId + "': " + fieldErr
                    };
                }

                string rawStatus = Json.Str(entry, "status");
                ArcaneCapV1PeerStatus status;
                if (!TryParseStatus(rawStatus, out status)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer '" + peerId + "' has invalid 'status' (expected online, busy, stale, or offline)."
                    };
                }

                DateTimeOffset? lastSeen;
                if (!TryParseUtcTimestamp(entry, "last_seen_utc", out lastSeen, out fieldErr)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer '" + peerId + "': " + fieldErr
                    };
                }

                double? latencyMs;
                if (!TryParseFiniteDouble(Json.Get(entry, "latency_ms"), true, out latencyMs)) {
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "invalid_schema",
                        Error = "Peer '" + peerId + "' has invalid or negative 'latency_ms'."
                    };
                }

                peers.Add(new ArcaneCapV1PeerEntry {
                    Schema = SchemaId,
                    PeerId = peerId,
                    DisplayName = string.IsNullOrEmpty(displayName) ? peerId : displayName,
                    Runtime = runtime,
                    Provider = provider,
                    Host = host,
                    Gpus = gpus,
                    TotalVramGb = totalVramGb,
                    Models = models,
                    Capabilities = capabilities,
                    Status = status,
                    RawStatus = rawStatus,
                    LastSeenUtc = lastSeen,
                    LatencyMs = latencyMs,
                    IsStale = status == ArcaneCapV1PeerStatus.Stale
                });
            }

            var snapshot = new ArcaneCapV1PeerListSnapshot {
                Schema = SchemaId,
                GeneratedAtUtc = generatedAt,
                Peers = peers.ToArray()
            };

            if (asOfUtc.HasValue || staleTtl.HasValue) {
                snapshot = ApplyStaleness(
                    snapshot,
                    asOfUtc ?? DateTimeOffset.UtcNow,
                    staleTtl ?? options.DefaultStaleTtl);
            }

            return new ArcaneCapV1FetchResult {
                Success = true,
                Snapshot = snapshot
            };
        }

        public async Task<ArcaneCapV1FetchResult> FetchPeersAsync(
            string endpointUrl,
            DateTimeOffset? asOfUtc = null,
            TimeSpan? staleTtl = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Uri uri;
            string uriErrCode;
            string uriErrMsg;
            if (!TryValidateEndpointUri(endpointUrl, options.AllowRemoteEndpoint, out uri, out uriErrCode, out uriErrMsg)) {
                return new ArcaneCapV1FetchResult {
                    Success = false,
                    ErrorCode = uriErrCode,
                    Error = uriErrMsg
                };
            }

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                timeoutCts.CancelAfter(options.Timeout);
                try {
                    using (var req = new HttpRequestMessage(HttpMethod.Get, uri)) {
                        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                        using (var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false)) {
                            int status = (int)resp.StatusCode;
                            if (!resp.IsSuccessStatusCode) {
                                return new ArcaneCapV1FetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    ErrorCode = "http_error",
                                    Error = "Peer-list endpoint returned HTTP " + status + " " + resp.ReasonPhrase + "."
                                };
                            }
                            if (resp.Content.Headers.ContentLength.HasValue &&
                                resp.Content.Headers.ContentLength.Value > options.MaxPayloadBytes) {
                                return new ArcaneCapV1FetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    ErrorCode = "payload_too_large",
                                    Error = "Peer-list response exceeded " + options.MaxPayloadBytes + " byte limit."
                                };
                            }

                            byte[] bytes;
                            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (timeoutCts.Token.Register(() => { try { stream.Dispose(); } catch { } }))
                            using (var ms = new MemoryStream()) {
                                var buf = new byte[16384];
                                int read;
                                while ((read = await stream.ReadAsync(buf, 0, buf.Length, timeoutCts.Token).ConfigureAwait(false)) > 0) {
                                    if (ms.Length + read > options.MaxPayloadBytes) {
                                        return new ArcaneCapV1FetchResult {
                                            Success = false,
                                            StatusCode = status,
                                            ErrorCode = "payload_too_large",
                                            Error = "Peer-list response exceeded " + options.MaxPayloadBytes + " byte limit."
                                        };
                                    }
                                    ms.Write(buf, 0, read);
                                }
                                bytes = ms.ToArray();
                            }

                            string text;
                            try {
                                text = new UTF8Encoding(false, true).GetString(bytes);
                            } catch (DecoderFallbackException) {
                                return new ArcaneCapV1FetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    ErrorCode = "invalid_utf8",
                                    Error = "Peer-list endpoint returned invalid UTF-8."
                                };
                            }

                            var parsed = ParseSnapshotJson(text, asOfUtc, staleTtl);
                            parsed.StatusCode = status;
                            return parsed;
                        }
                    }
                } catch (OperationCanceledException) {
                    if (cancellationToken.IsCancellationRequested) throw;
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "timeout",
                        Error = "Timed out waiting for arcane-cap-v1 peer-list endpoint."
                    };
                } catch (Exception ex) {
                    if (cancellationToken.IsCancellationRequested)
                        throw new OperationCanceledException(ex.Message, ex, cancellationToken);
                    return new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = "io_error",
                        Error = "Could not reach arcane-cap-v1 peer-list endpoint: " + ex.Message
                    };
                }
            }
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }
}
