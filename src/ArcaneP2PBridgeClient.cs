using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Protocol constants, strict parser, and validator for arcane-cap-v1 peer capability advertisements.
    internal static class ArcaneCapabilityProtocol
    {
        internal const string Version = "arcane-cap-v1";
        internal const int MaxPayloadBytes = 64 * 1024;
        internal const int MaxArrayItems = 256;
        internal const int MaxItemLength = 256;
        internal const int MaxContextTokens = 104857600;

        static readonly Regex PeerIdRegex = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static bool IsValidPeerId(string peerId)
        {
            if (string.IsNullOrEmpty(peerId)) return false;
            if (peerId.Contains("..") || peerId.IndexOf('/') >= 0 || peerId.IndexOf('\\') >= 0) return false;
            return PeerIdRegex.IsMatch(peerId);
        }

        internal static bool TryParse(string json, out ArcaneCapabilityAdvertisement advertisement, out string error)
        {
            advertisement = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json)) {
                error = "Empty " + Version + " capability payload.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(json) > MaxPayloadBytes) {
                error = Version + " capability payload exceeded " + MaxPayloadBytes + " byte limit.";
                return false;
            }
            if (ArcaneP2PBridgeClient.HasInvalidBareJsonToken(json)) {
                error = "Invalid bare JSON token in " + Version + " capability payload.";
                return false;
            }

            object obj;
            try {
                obj = Json.Read(json);
            } catch (Exception ex) {
                error = "Invalid JSON in " + Version + " capability payload: " + ex.Message;
                return false;
            }

            return TryParseObject(obj, out advertisement, out error);
        }

        static bool TryParseStringArray(IDictionary<string, object> root, string field, out string[] result, out string error)
        {
            result = Array.Empty<string>();
            error = null;
            object raw;
            if (!root.TryGetValue(field, out raw) || raw == null) return true;
            var arr = raw as object[];
            if (arr == null) {
                error = Version + " field '" + field + "' must be a JSON array of strings.";
                return false;
            }
            if (arr.Length > MaxArrayItems) {
                error = Version + " field '" + field + "' exceeded maximum item count (" + MaxArrayItems + ").";
                return false;
            }
            var items = new List<string>(arr.Length);
            foreach (object elem in arr) {
                string s = elem as string;
                if (s == null || s.Length == 0 || s.Length > MaxItemLength || s.Any(char.IsControl)) {
                    error = Version + " field '" + field + "' contains an invalid string entry.";
                    return false;
                }
                if (field == "endpoints" && s.Any(char.IsWhiteSpace)) {
                    error = Version + " field 'endpoints' entries must not contain whitespace.";
                    return false;
                }
                items.Add(s);
            }
            result = items.ToArray();
            return true;
        }

        static bool TryParseOptionalLabel(IDictionary<string, object> root, string field, out string value, out string error)
        {
            value = "";
            error = null;
            object raw;
            if (!root.TryGetValue(field, out raw) || raw == null) return true;
            string s = raw as string;
            if (s == null || s.Length > 128 || s.Any(char.IsControl)) {
                error = Version + " field '" + field + "' must be a printable string <= 128 chars.";
                return false;
            }
            value = s;
            return true;
        }

        internal static bool TryParseObject(object obj, out ArcaneCapabilityAdvertisement advertisement, out string error)
        {
            advertisement = null;
            error = null;
            var root = obj as IDictionary<string, object>;
            if (root == null) {
                error = Version + " capability payload must be a JSON object.";
                return false;
            }

            string protocol = Json.Str(root, "protocol");
            if (!string.Equals(protocol, Version, StringComparison.Ordinal)) {
                error = "Unsupported capability protocol '" + (protocol ?? "") + "' (expected '" + Version + "').";
                return false;
            }

            string peerId = Json.Str(root, "peer_id");
            if (!IsValidPeerId(peerId)) {
                error = Version + " capability payload has an invalid or unsafe 'peer_id'.";
                return false;
            }

            string runtime, provider;
            if (!TryParseOptionalLabel(root, "runtime", out runtime, out error) ||
                !TryParseOptionalLabel(root, "provider", out provider, out error))
                return false;

            string[] gpus, models, features, endpoints;
            if (!TryParseStringArray(root, "gpus", out gpus, out error) ||
                !TryParseStringArray(root, "models", out models, out error) ||
                !TryParseStringArray(root, "features", out features, out error) ||
                !TryParseStringArray(root, "endpoints", out endpoints, out error))
                return false;

            bool zeroArchive = false;
            object rawZero;
            if (root.TryGetValue("zero_archive", out rawZero) && rawZero != null) {
                if (!(rawZero is bool bZero)) {
                    error = Version + " field 'zero_archive' must be a boolean.";
                    return false;
                }
                zeroArchive = bZero;
            }

            int maxCtx = 0;
            object rawCtx;
            if (root.TryGetValue("max_ctx", out rawCtx) && rawCtx != null) {
                int parsedCtx;
                if (rawCtx is int ci) parsedCtx = ci;
                else if (rawCtx is long cl && cl >= int.MinValue && cl <= int.MaxValue) parsedCtx = (int)cl;
                else {
                    error = Version + " field 'max_ctx' must be an integer.";
                    return false;
                }
                if (parsedCtx < 0 || parsedCtx > MaxContextTokens) {
                    error = Version + " field 'max_ctx' is out of range.";
                    return false;
                }
                maxCtx = parsedCtx;
            }

            var candidate = new ArcaneCapabilityAdvertisement {
                Protocol = protocol,
                PeerId = peerId,
                Runtime = runtime,
                Provider = provider,
                Gpus = gpus,
                Models = models,
                Features = features,
                ZeroArchive = zeroArchive,
                MaxCtx = maxCtx,
                Endpoints = endpoints
            };
            if (!candidate.Validate(out error)) return false;

            advertisement = candidate;
            return true;
        }
    }

    // Structured arcane-cap-v1 peer capability advertisement.
    internal sealed class ArcaneCapabilityAdvertisement
    {
        internal string Protocol { get; set; } = ArcaneCapabilityProtocol.Version;
        internal string PeerId { get; set; } = "";
        internal string Runtime { get; set; } = "";
        internal string Provider { get; set; } = "";
        internal string[] Gpus { get; set; } = Array.Empty<string>();
        internal string[] Models { get; set; } = Array.Empty<string>();
        internal string[] Features { get; set; } = Array.Empty<string>();
        internal bool ZeroArchive { get; set; }
        internal int MaxCtx { get; set; }
        internal string[] Endpoints { get; set; } = Array.Empty<string>();

        internal static ArcaneCapabilityAdvertisement Build(
            string peerId,
            string runtime = "",
            string provider = "",
            IEnumerable<string> gpus = null,
            IEnumerable<string> models = null,
            IEnumerable<string> features = null,
            bool zeroArchive = false,
            int maxCtx = 0,
            IEnumerable<string> endpoints = null)
        {
            var ad = new ArcaneCapabilityAdvertisement {
                Protocol = ArcaneCapabilityProtocol.Version,
                PeerId = peerId ?? "",
                Runtime = runtime ?? "",
                Provider = provider ?? "",
                Gpus = (gpus ?? Array.Empty<string>()).ToArray(),
                Models = (models ?? Array.Empty<string>()).ToArray(),
                Features = (features ?? Array.Empty<string>()).ToArray(),
                ZeroArchive = zeroArchive,
                MaxCtx = maxCtx,
                Endpoints = (endpoints ?? Array.Empty<string>()).ToArray()
            };
            string err;
            if (!ad.Validate(out err)) throw new ArgumentException(err);
            return ad;
        }

        internal bool Validate(out string error)
        {
            error = null;
            if (!string.Equals(Protocol, ArcaneCapabilityProtocol.Version, StringComparison.Ordinal)) {
                error = "Capability protocol must be '" + ArcaneCapabilityProtocol.Version + "'.";
                return false;
            }
            if (!ArcaneCapabilityProtocol.IsValidPeerId(PeerId)) {
                error = "Capability peer_id is invalid or unsafe.";
                return false;
            }
            if ((Runtime ?? "").Length > 128 || (Runtime ?? "").Any(char.IsControl)) {
                error = "Capability runtime must be a printable string <= 128 chars.";
                return false;
            }
            if ((Provider ?? "").Length > 128 || (Provider ?? "").Any(char.IsControl)) {
                error = "Capability provider must be a printable string <= 128 chars.";
                return false;
            }
            if (MaxCtx < 0 || MaxCtx > ArcaneCapabilityProtocol.MaxContextTokens) {
                error = "Capability max_ctx must be in 0.." + ArcaneCapabilityProtocol.MaxContextTokens + ".";
                return false;
            }
            foreach (var arrPair in new[] {
                Tuple.Create("gpus", Gpus),
                Tuple.Create("models", Models),
                Tuple.Create("features", Features),
                Tuple.Create("endpoints", Endpoints)
            }) {
                var arr = arrPair.Item2;
                if (arr == null) continue;
                if (arr.Length > ArcaneCapabilityProtocol.MaxArrayItems) {
                    error = "Capability field '" + arrPair.Item1 + "' exceeded max item count.";
                    return false;
                }
                foreach (string s in arr) {
                    if (string.IsNullOrEmpty(s) || s.Length > ArcaneCapabilityProtocol.MaxItemLength || s.Any(char.IsControl)) {
                        error = "Capability field '" + arrPair.Item1 + "' contains an invalid entry.";
                        return false;
                    }
                    if (arrPair.Item1 == "endpoints" && s.Any(char.IsWhiteSpace)) {
                        error = "Capability field 'endpoints' must not contain whitespace.";
                        return false;
                    }
                }
            }
            return true;
        }

        internal Dictionary<string, object> ToMap()
        {
            string err;
            if (!Validate(out err)) throw new InvalidOperationException(err);
            return new Dictionary<string, object> {
                ["protocol"] = Protocol,
                ["peer_id"] = PeerId,
                ["runtime"] = Runtime ?? "",
                ["provider"] = Provider ?? "",
                ["gpus"] = Gpus ?? Array.Empty<string>(),
                ["models"] = Models ?? Array.Empty<string>(),
                ["features"] = Features ?? Array.Empty<string>(),
                ["zero_archive"] = ZeroArchive,
                ["max_ctx"] = MaxCtx,
                ["endpoints"] = Endpoints ?? Array.Empty<string>()
            };
        }

        internal string ToJson()
        {
            string json = Json.Write(ToMap());
            if (Encoding.UTF8.GetByteCount(json) > ArcaneCapabilityProtocol.MaxPayloadBytes)
                throw new InvalidDataException("Serialized " + ArcaneCapabilityProtocol.Version + " advertisement exceeded 64 KiB limit.");
            return json;
        }

        internal bool HasFeature(string feature) =>
            !string.IsNullOrWhiteSpace(feature) && Features != null &&
            Features.Any(f => string.Equals(f, feature.Trim(), StringComparison.OrdinalIgnoreCase));

        internal bool SupportsModel(string modelId) =>
            string.IsNullOrWhiteSpace(modelId) || (Models != null &&
            Models.Any(m => string.Equals(m, modelId.Trim(), StringComparison.Ordinal)));

        internal bool MatchesGpuClass(string gpuClass) =>
            string.IsNullOrWhiteSpace(gpuClass) || (Gpus != null &&
            Gpus.Any(g => g != null && g.IndexOf(gpuClass.Trim(), StringComparison.OrdinalIgnoreCase) >= 0));
    }

    internal sealed class ArcaneCapabilityQuery
    {
        internal string RequiredModel { get; set; }
        internal string[] RequiredFeatures { get; set; } = Array.Empty<string>();
        internal string RequiredGpuClass { get; set; }
        internal bool RequireZeroArchive { get; set; }
        internal int? MinContext { get; set; }
        internal bool RequireArcaneCapV1 { get; set; } = true;
        internal bool RequireAllowlisted { get; set; } = true;
        internal bool ExcludeDraining { get; set; } = true;

        internal ArcaneCapabilityQuery Clone() => new ArcaneCapabilityQuery {
            RequiredModel = RequiredModel,
            RequiredFeatures = RequiredFeatures == null ? Array.Empty<string>() : (string[])RequiredFeatures.Clone(),
            RequiredGpuClass = RequiredGpuClass,
            RequireZeroArchive = RequireZeroArchive,
            MinContext = MinContext,
            RequireArcaneCapV1 = RequireArcaneCapV1,
            RequireAllowlisted = RequireAllowlisted,
            ExcludeDraining = ExcludeDraining
        };
    }

    internal sealed class ArcaneP2PBridgeOptions
    {
        internal string BaseAddress { get; set; } = "http://127.0.0.1:8081";
        internal string BindHost { get; set; } = "127.0.0.1";
        internal int? Port { get; set; }
        internal string Mode { get; set; }
        internal string Room { get; set; }
        internal string NinjaPassword { get; set; }
        internal bool ZeroArchive { get; set; }
        internal string ArchiveDirectory { get; set; }
        internal string LogDirectory { get; set; }
        internal string TranscriptDirectory { get; set; }
        internal string CacheDirectory { get; set; }
        internal string InboxDirectory { get; set; }
        internal string BridgeScriptPath { get; set; }
        internal string[] AllowlistedPeers { get; set; } = Array.Empty<string>();
        internal ArcaneCapabilityAdvertisement LocalCapabilities { get; set; }
        internal TimeSpan? Timeout { get; set; }

        internal void Validate()
        {
            if (ZeroArchive) {
                if (!string.IsNullOrWhiteSpace(ArchiveDirectory))
                    throw new ArgumentException("ArchiveDirectory must be empty when ZeroArchive (--zero-archive) is enabled.", nameof(ArchiveDirectory));
                if (!string.IsNullOrWhiteSpace(LogDirectory))
                    throw new ArgumentException("LogDirectory must be empty when ZeroArchive (--zero-archive) is enabled.", nameof(LogDirectory));
                if (!string.IsNullOrWhiteSpace(TranscriptDirectory))
                    throw new ArgumentException("TranscriptDirectory must be empty when ZeroArchive (--zero-archive) is enabled.", nameof(TranscriptDirectory));
                if (!string.IsNullOrWhiteSpace(CacheDirectory))
                    throw new ArgumentException("CacheDirectory must be empty when ZeroArchive (--zero-archive) is enabled.", nameof(CacheDirectory));
                if (!string.IsNullOrWhiteSpace(InboxDirectory))
                    throw new ArgumentException("InboxDirectory must be empty when ZeroArchive (--zero-archive) is enabled.", nameof(InboxDirectory));
                if (LocalCapabilities != null && !LocalCapabilities.ZeroArchive)
                    throw new ArgumentException("LocalCapabilities.ZeroArchive must be true when ZeroArchive is enabled.", nameof(LocalCapabilities));
            }
            if (!string.IsNullOrWhiteSpace(BindHost)) {
                string host = BindHost.Trim();
                if (host.Any(char.IsControl) || host.Any(char.IsWhiteSpace))
                    throw new ArgumentException("Invalid BindHost.", nameof(BindHost));
                IPAddress ip;
                bool isLoopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                    (IPAddress.TryParse(host, out ip) && IPAddress.IsLoopback(ip));
                if (!isLoopback)
                    throw new ArgumentException("P2P bridge BindHost must be a loopback host (127.0.0.1, ::1, or localhost).", nameof(BindHost));
            }
            if (Port.HasValue && (Port.Value < 1 || Port.Value > 65535))
                throw new ArgumentOutOfRangeException(nameof(Port), "Bridge port must be in 1..65535.");
            if (Mode != null && (Mode.Any(char.IsControl) || Mode.Length > 32))
                throw new ArgumentException("Invalid bridge mode.", nameof(Mode));
            if (Room != null && (Room.Any(char.IsControl) || Room.Length > 128))
                throw new ArgumentException("Invalid room identifier.", nameof(Room));
            if (NinjaPassword != null && NinjaPassword.Any(char.IsControl))
                throw new ArgumentException("NINJA_PASSWORD must not contain control characters.", nameof(NinjaPassword));
            if (BridgeScriptPath != null && BridgeScriptPath.Any(char.IsControl))
                throw new ArgumentException("BridgeScriptPath must not contain control characters.", nameof(BridgeScriptPath));
            if (AllowlistedPeers != null) {
                foreach (string peer in AllowlistedPeers) {
                    if (!ArcaneCapabilityProtocol.IsValidPeerId(peer))
                        throw new ArgumentException("Invalid allowlisted peer ID: " + peer, nameof(AllowlistedPeers));
                }
            }
            if (LocalCapabilities != null) {
                string capErr;
                if (!LocalCapabilities.Validate(out capErr))
                    throw new ArgumentException(capErr, nameof(LocalCapabilities));
            }
        }
    }

    // Typed peer metadata matching GET /v1/p2p/peers from tools/arcane_p2p_bridge.py.
    internal sealed class P2PBridgePeer
    {
        internal string Id { get; set; }
        internal bool Online { get; set; }
        internal string Status { get; set; }
        internal string[] Models { get; set; } = Array.Empty<string>();
        internal string[] Features { get; set; } = Array.Empty<string>();
        internal double? EwmaRttMs { get; set; }
        internal string Gpu { get; set; }
        internal string Lane { get; set; }
        internal bool Allowlisted { get; set; }
        internal bool ZeroArchive { get; set; }
        internal int? MaxContext { get; set; }
        internal double? LastSeenAgeSeconds { get; set; }
        internal ArcaneCapabilityAdvertisement Capabilities { get; set; }

        internal bool HasArcaneCapV1 =>
            Capabilities != null && string.Equals(Capabilities.Protocol, ArcaneCapabilityProtocol.Version, StringComparison.Ordinal);

        internal bool EffectiveZeroArchive =>
            Capabilities != null ? Capabilities.ZeroArchive : ZeroArchive;

        internal int EffectiveMaxContext =>
            Capabilities != null && Capabilities.MaxCtx > 0 ? Capabilities.MaxCtx : (MaxContext ?? 0);

        internal bool SupportsModel(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId)) return true;
            string needle = modelId.Trim();
            if (Models != null && Models.Any(m => string.Equals(m, needle, StringComparison.Ordinal))) return true;
            return Capabilities != null && Capabilities.SupportsModel(needle);
        }

        internal bool SupportsFeature(string feature)
        {
            if (string.IsNullOrWhiteSpace(feature)) return true;
            string needle = feature.Trim();
            if (Features != null && Features.Any(f => string.Equals(f, needle, StringComparison.OrdinalIgnoreCase))) return true;
            return Capabilities != null && Capabilities.HasFeature(needle);
        }

        internal bool MatchesGpuClass(string gpuClass)
        {
            if (string.IsNullOrWhiteSpace(gpuClass)) return true;
            string needle = gpuClass.Trim();
            if (!string.IsNullOrEmpty(Gpu) && Gpu.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return Capabilities != null && Capabilities.MatchesGpuClass(needle);
        }
    }

    internal sealed class P2PPeersSnapshot
    {
        internal string Object { get; set; }
        internal string Mode { get; set; }
        internal int PeerCount { get; set; }
        internal P2PBridgePeer[] Data { get; set; } = Array.Empty<P2PBridgePeer>();
        internal int OnlinePeerCount => Data == null ? 0 : Data.Count(p => p != null && p.Online);
        internal P2PBridgePeer[] AllowlistedOnlinePeers => Data == null
            ? Array.Empty<P2PBridgePeer>()
            : Data.Where(p => p != null && p.Online && p.Allowlisted).ToArray();
    }

    internal sealed class P2PPeersFetchResult
    {
        internal bool Success { get; set; }
        internal int StatusCode { get; set; }
        internal string Error { get; set; }
        internal P2PPeersSnapshot Snapshot { get; set; }
    }

    internal sealed class P2PPeerCapabilitiesResult
    {
        internal bool Success { get; set; }
        internal int StatusCode { get; set; }
        internal string Error { get; set; }
        internal ArcaneCapabilityAdvertisement[] Capabilities { get; set; } = Array.Empty<ArcaneCapabilityAdvertisement>();
    }

    internal interface IArcaneP2PBridgeClient : IDisposable
    {
        string BaseAddress { get; }
        bool ZeroArchive { get; }
        ArcaneCapabilityAdvertisement LocalCapabilities { get; }

        Task<P2PPeersFetchResult> GetPeersAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task<P2PPeerCapabilitiesResult> GetPeerCapabilitiesAsync(string peerId = null, CancellationToken cancellationToken = default(CancellationToken));
        P2PBridgePeer[] FindMatchingPeers(P2PPeersSnapshot snapshot, ArcaneCapabilityQuery query);
        P2PBridgePeer SelectBestMatchingPeer(P2PPeersSnapshot snapshot, ArcaneCapabilityQuery query);
        void RecordSessionEntry(string key, string value);
        IReadOnlyDictionary<string, string> GetSessionStateSnapshot();
        void ClearSessionState();
    }

    // Loopback-only HTTP client for the Phase 1B arcane_p2p_bridge.py proxy endpoint GET /v1/p2p/peers
    // and arcane-cap-v1 / --zero-archive coordination.
    // Strictly forbids non-loopback targets, redirects, and unbounded bodies; fails gracefully without throwing
    // on unreachable proxies, non-200 replies, timeouts, or malformed payloads.
    internal sealed class ArcaneP2PBridgeClient : IArcaneP2PBridgeClient
    {
        internal const string PeersPath = "/v1/p2p/peers";
        internal const string CapabilitiesPath = "/v1/p2p/capabilities";
        internal const string ZeroArchiveHeaderName = "X-Arcane-Zero-Archive";
        internal const int MaxResponseBytes = 2 * 1024 * 1024;

        readonly HttpClient client;
        readonly bool ownsClient;
        readonly TimeSpan requestTimeout;
        readonly object sessionLock = new object();
        readonly Dictionary<string, string> inMemorySession = new Dictionary<string, string>(StringComparer.Ordinal);
        volatile bool disposed;

        public string BaseAddress => client.BaseAddress.AbsoluteUri.TrimEnd('/');
        public bool ZeroArchive { get; }
        public ArcaneCapabilityAdvertisement LocalCapabilities { get; }

        internal ArcaneP2PBridgeClient(string baseAddress, HttpMessageHandler handler = null, TimeSpan? timeout = null)
            : this(new ArcaneP2PBridgeOptions { BaseAddress = baseAddress, Timeout = timeout }, handler)
        {
        }

        internal ArcaneP2PBridgeClient(ArcaneP2PBridgeOptions options, HttpMessageHandler handler = null)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            options.Validate();

            string baseAddress = options.BaseAddress;
            if (string.IsNullOrWhiteSpace(baseAddress))
                throw new ArgumentException("P2P bridge base address is required.", nameof(options));
            Uri uri;
            if (!Uri.TryCreate(baseAddress.Trim(), UriKind.Absolute, out uri))
                throw new ArgumentException("Invalid P2P bridge base address.", nameof(options));
            if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                uri.AbsolutePath != "/" ||
                !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment)) {
                throw new ArgumentException("P2P bridge base address must be a loopback origin such as http://127.0.0.1:8081.", nameof(options));
            }
            if (!uri.IsLoopback)
                throw new ArgumentException("P2P bridge client only permits loopback addresses (127.0.0.1, ::1, or localhost).", nameof(options));

            ZeroArchive = options.ZeroArchive;
            LocalCapabilities = options.LocalCapabilities;

            requestTimeout = options.Timeout.HasValue && options.Timeout.Value > TimeSpan.Zero
                ? options.Timeout.Value
                : TimeSpan.FromSeconds(5);

            ownsClient = handler == null;
            client = new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            }, disposeHandler: ownsClient) {
                BaseAddress = uri,
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = MaxResponseBytes
            };
        }

        // Builds safe CLI arguments for spawning arcane_p2p_bridge.py.
        // Never places NINJA_PASSWORD (or any secret) on the command line; pass secrets via BuildBridgeEnvironment().
        internal static string BuildBridgeLaunchArguments(ArcaneP2PBridgeOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            options.Validate();

            var args = new List<string>();
            if (!string.IsNullOrWhiteSpace(options.BridgeScriptPath))
                args.Add(AppConnection.Quote(options.BridgeScriptPath.Trim()));

            string bindHost = string.IsNullOrWhiteSpace(options.BindHost) ? "127.0.0.1" : options.BindHost.Trim();
            args.Add("--host");
            args.Add(AppConnection.Quote(bindHost));

            if (options.Port.HasValue) {
                args.Add("--port");
                args.Add(options.Port.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            if (!string.IsNullOrWhiteSpace(options.Mode)) {
                args.Add("--mode");
                args.Add(AppConnection.Quote(options.Mode.Trim()));
            }
            if (options.ZeroArchive) {
                args.Add("--zero-archive");
            } else {
                if (!string.IsNullOrWhiteSpace(options.ArchiveDirectory)) {
                    args.Add("--archive-dir");
                    args.Add(AppConnection.Quote(options.ArchiveDirectory.Trim()));
                }
                if (!string.IsNullOrWhiteSpace(options.LogDirectory)) {
                    args.Add("--log-dir");
                    args.Add(AppConnection.Quote(options.LogDirectory.Trim()));
                }
                if (!string.IsNullOrWhiteSpace(options.TranscriptDirectory)) {
                    args.Add("--transcript-dir");
                    args.Add(AppConnection.Quote(options.TranscriptDirectory.Trim()));
                }
                if (!string.IsNullOrWhiteSpace(options.CacheDirectory)) {
                    args.Add("--cache-dir");
                    args.Add(AppConnection.Quote(options.CacheDirectory.Trim()));
                }
                if (!string.IsNullOrWhiteSpace(options.InboxDirectory)) {
                    args.Add("--inbox-dir");
                    args.Add(AppConnection.Quote(options.InboxDirectory.Trim()));
                }
            }
            if (options.AllowlistedPeers != null) {
                foreach (string peer in options.AllowlistedPeers) {
                    args.Add("--allow-peer");
                    args.Add(AppConnection.Quote(peer));
                }
            }
            return string.Join(" ", args);
        }

        // Builds environment variables for spawning arcane_p2p_bridge.py so NINJA_PASSWORD never leaks via CLI argv.
        internal static IDictionary<string, string> BuildBridgeEnvironment(ArcaneP2PBridgeOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            options.Validate();

            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(options.Room))
                env["NINJA_ROOM"] = options.Room.Trim();
            if (!string.IsNullOrEmpty(options.NinjaPassword))
                env["NINJA_PASSWORD"] = options.NinjaPassword;
            if (options.ZeroArchive)
                env[ArcaneEnvironmentCompat.ZeroArchiveCanonical] = "1";
            return env;
        }

        internal static bool HasInvalidBareJsonToken(string json)
        {
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < json.Length; i++) {
                char c = json[i];
                if (inString) {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') {
                    inString = true;
                    continue;
                }
                if (char.IsLetter(c) && (i == 0 || (!char.IsLetterOrDigit(json[i - 1]) && json[i - 1] != '_'))) {
                    int start = i;
                    while (i + 1 < json.Length && (char.IsLetterOrDigit(json[i + 1]) || json[i + 1] == '_'))
                        i++;
                    string tok = json.Substring(start, i - start + 1);
                    if (tok != "true" && tok != "false" && tok != "null")
                        return true; // Rejects NaN, Infinity, undefined, unquoted identifiers.
                }
            }
            return false;
        }

        static bool TryParseFiniteDouble(object value, bool requireNonNegative, out double? result)
        {
            result = null;
            if (value == null) return true;
            double d;
            if (value is int i) d = i;
            else if (value is long l) d = l;
            else if (value is double dbl) d = dbl;
            else if (value is decimal dec) d = (double)dec;
            else return false;
            if (double.IsNaN(d) || double.IsInfinity(d)) return false;
            if (requireNonNegative && d < 0.0) return false;
            result = d;
            return true;
        }

        static int? ParseNonNegInt(object value)
        {
            if (value is int i && i >= 0) return i;
            if (value is long l && l >= 0 && l <= int.MaxValue) return (int)l;
            return null;
        }

        internal static bool TryParsePeersJson(string json, out P2PPeersSnapshot snapshot, out string error)
        {
            snapshot = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json)) {
                error = "Empty response body from " + PeersPath + ".";
                return false;
            }
            if (HasInvalidBareJsonToken(json)) {
                error = "Invalid JSON token (non-finite constant or unquoted identifier) in " + PeersPath + " response.";
                return false;
            }

            object rootObj;
            try {
                rootObj = Json.Read(json);
            } catch (Exception ex) {
                error = "Invalid JSON from " + PeersPath + ": " + ex.Message;
                return false;
            }

            var root = rootObj as IDictionary<string, object>;
            if (root == null) {
                error = PeersPath + " response must be a JSON object.";
                return false;
            }

            string objType = Json.Str(root, "object");
            if (!string.Equals(objType, "list", StringComparison.Ordinal)) {
                error = "Unexpected object field in " + PeersPath + " response (expected 'list').";
                return false;
            }

            var rawData = Json.Get(root, "data") as object[];
            if (rawData == null) {
                error = PeersPath + " response is missing a 'data' array.";
                return false;
            }

            var peers = new List<P2PBridgePeer>(rawData.Length);
            foreach (object entryObj in rawData) {
                var entry = entryObj as IDictionary<string, object>;
                if (entry == null) {
                    error = PeersPath + " 'data' array contains a non-object entry.";
                    return false;
                }
                string id = Json.Str(entry, "id");
                if (string.IsNullOrWhiteSpace(id)) {
                    error = PeersPath + " peer entry is missing a non-empty 'id'.";
                    return false;
                }

                var rawModels = Json.Get(entry, "models") as object[];
                var models = rawModels == null
                    ? Array.Empty<string>()
                    : rawModels.Where(m => m is string).Cast<string>().Where(s => s.Length > 0).ToArray();

                var rawFeatures = Json.Get(entry, "features") as object[];
                var features = rawFeatures == null
                    ? Array.Empty<string>()
                    : rawFeatures.Where(f => f is string).Cast<string>().Where(s => s.Length > 0).ToArray();

                if (!TryParseFiniteDouble(Json.Get(entry, "ewma_rtt_ms"), requireNonNegative: true, out double? ewmaRtt)) {
                    error = PeersPath + " peer '" + id + "' has invalid or non-finite 'ewma_rtt_ms'.";
                    return false;
                }
                if (!TryParseFiniteDouble(Json.Get(entry, "last_seen_age_s"), requireNonNegative: true, out double? lastSeenAge)) {
                    error = PeersPath + " peer '" + id + "' has invalid or non-finite 'last_seen_age_s'.";
                    return false;
                }

                ArcaneCapabilityAdvertisement cap = null;
                object rawCap = Json.Get(entry, "capabilities");
                if (rawCap != null) {
                    string capErr;
                    if (!ArcaneCapabilityProtocol.TryParseObject(rawCap, out cap, out capErr)) {
                        error = PeersPath + " peer '" + id + "' has invalid capabilities: " + capErr;
                        return false;
                    }
                }

                object rawOnline = Json.Get(entry, "online");
                object rawAllow = Json.Get(entry, "allowlisted");
                object rawZero = Json.Get(entry, "zero_archive");
                peers.Add(new P2PBridgePeer {
                    Id = id,
                    Online = rawOnline is bool bOnline && bOnline,
                    Status = Json.Str(entry, "status") ?? "",
                    Models = models,
                    Features = features,
                    EwmaRttMs = ewmaRtt,
                    Gpu = Json.Str(entry, "gpu") ?? "",
                    Lane = Json.Str(entry, "lane") ?? "",
                    Allowlisted = rawAllow is bool bAllow && bAllow,
                    ZeroArchive = rawZero is bool bZero && bZero,
                    MaxContext = ParseNonNegInt(Json.Get(entry, "max_ctx")),
                    LastSeenAgeSeconds = lastSeenAge,
                    Capabilities = cap
                });
            }

            peers.Sort((a, b) => StringComparer.Ordinal.Compare(a.Id, b.Id));
            int? parsedCount = ParseNonNegInt(Json.Get(root, "peer_count"));
            snapshot = new P2PPeersSnapshot {
                Object = objType,
                Mode = Json.Str(root, "mode") ?? "auto",
                PeerCount = parsedCount ?? peers.Count,
                Data = peers.ToArray()
            };
            return true;
        }

        static double SortableRtt(double? rtt)
        {
            if (!rtt.HasValue || double.IsNaN(rtt.Value) || double.IsInfinity(rtt.Value) || rtt.Value < 0.0)
                return double.MaxValue;
            return rtt.Value;
        }

        // Mirrors deterministic select_peer ordering in tools/arcane_p2p_bridge.py:
        // online, allowlisted, non-draining, model match, ranked by (idle lane first, lowest finite EWMA RTT, id).
        internal static P2PBridgePeer SelectBestPeer(P2PPeersSnapshot snapshot, string modelId = null)
        {
            if (snapshot == null || snapshot.Data == null || snapshot.Data.Length == 0) return null;
            return snapshot.Data
                .Where(p => p != null && p.Online && p.Allowlisted &&
                            !string.Equals(p.Lane, "draining", StringComparison.OrdinalIgnoreCase) &&
                            p.SupportsModel(modelId))
                .OrderBy(p => string.Equals(p.Lane, "idle", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => SortableRtt(p.EwmaRttMs))
                .ThenBy(p => p.Id ?? "", StringComparer.Ordinal)
                .FirstOrDefault();
        }

        // Filters and deterministically ranks peers against an arcane-cap-v1 capability query.
        internal static P2PBridgePeer[] FilterPeersByCapabilities(P2PPeersSnapshot snapshot, ArcaneCapabilityQuery query)
        {
            if (snapshot == null || snapshot.Data == null || snapshot.Data.Length == 0)
                return Array.Empty<P2PBridgePeer>();
            var q = query ?? new ArcaneCapabilityQuery();

            return snapshot.Data
                .Where(p => p != null && p.Online)
                .Where(p => !q.RequireAllowlisted || p.Allowlisted)
                .Where(p => !q.ExcludeDraining || !string.Equals(p.Lane, "draining", StringComparison.OrdinalIgnoreCase))
                .Where(p => !q.RequireArcaneCapV1 || p.HasArcaneCapV1)
                .Where(p => !q.RequireZeroArchive || p.EffectiveZeroArchive)
                .Where(p => p.SupportsModel(q.RequiredModel))
                .Where(p => p.MatchesGpuClass(q.RequiredGpuClass))
                .Where(p => !q.MinContext.HasValue || p.EffectiveMaxContext >= q.MinContext.Value)
                .Where(p => q.RequiredFeatures == null || q.RequiredFeatures.All(p.SupportsFeature))
                .OrderBy(p => string.Equals(p.Lane, "idle", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => SortableRtt(p.EwmaRttMs))
                .ThenBy(p => p.Id ?? "", StringComparer.Ordinal)
                .ToArray();
        }

        public P2PBridgePeer[] FindMatchingPeers(P2PPeersSnapshot snapshot, ArcaneCapabilityQuery query)
        {
            ArcaneCapabilityQuery effective = query == null ? new ArcaneCapabilityQuery() : query.Clone();
            if (ZeroArchive) effective.RequireZeroArchive = true;
            return FilterPeersByCapabilities(snapshot, effective);
        }

        public P2PBridgePeer SelectBestMatchingPeer(P2PPeersSnapshot snapshot, ArcaneCapabilityQuery query) =>
            FindMatchingPeers(snapshot, query).FirstOrDefault();

        public void RecordSessionEntry(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Session key is required.", nameof(key));
            lock (sessionLock) {
                if (disposed) throw new ObjectDisposedException(nameof(ArcaneP2PBridgeClient));
                inMemorySession[key] = value ?? "";
            }
        }

        public IReadOnlyDictionary<string, string> GetSessionStateSnapshot()
        {
            lock (sessionLock) {
                return new Dictionary<string, string>(inMemorySession, StringComparer.Ordinal);
            }
        }

        public void ClearSessionState()
        {
            lock (sessionLock) {
                inMemorySession.Clear();
            }
        }

        void AttachStandardHeaders(HttpRequestMessage req)
        {
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (ZeroArchive)
                req.Headers.TryAddWithoutValidation(ZeroArchiveHeaderName, "1");
        }

        async Task<Tuple<bool, int, string, string>> GetJsonBodyAsync(string pathAndQuery, string label, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                timeoutCts.CancelAfter(requestTimeout);
                try {
                    using (var req = new HttpRequestMessage(HttpMethod.Get, pathAndQuery.TrimStart('/'))) {
                        AttachStandardHeaders(req);
                        using (var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false)) {
                            int status = (int)resp.StatusCode;
                            if (!resp.IsSuccessStatusCode) {
                                return Tuple.Create(false, status, (string)null,
                                    "P2P bridge returned HTTP " + status + " " + resp.ReasonPhrase + " for " + label + ".");
                            }
                            if (resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > MaxResponseBytes) {
                                return Tuple.Create(false, status, (string)null, label + " response exceeded size limit.");
                            }
                            byte[] bytes;
                            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (timeoutCts.Token.Register(() => { try { stream.Dispose(); } catch { } }))
                            using (var ms = new MemoryStream()) {
                                var buf = new byte[16384];
                                int read;
                                while ((read = await stream.ReadAsync(buf, 0, buf.Length, timeoutCts.Token).ConfigureAwait(false)) > 0) {
                                    if (ms.Length + read > MaxResponseBytes)
                                        return Tuple.Create(false, status, (string)null, label + " response exceeded size limit.");
                                    ms.Write(buf, 0, read);
                                }
                                bytes = ms.ToArray();
                            }

                            string text;
                            try {
                                text = new UTF8Encoding(false, true).GetString(bytes);
                            } catch (DecoderFallbackException) {
                                return Tuple.Create(false, status, (string)null, label + " returned invalid UTF-8.");
                            }
                            return Tuple.Create(true, status, text, (string)null);
                        }
                    }
                } catch (OperationCanceledException) {
                    if (cancellationToken.IsCancellationRequested) throw;
                    return Tuple.Create(false, 0, (string)null, "Timed out waiting for P2P bridge " + label + ".");
                } catch (Exception ex) {
                    if (cancellationToken.IsCancellationRequested)
                        throw new OperationCanceledException(ex.Message, ex, cancellationToken);
                    if (timeoutCts.IsCancellationRequested)
                        return Tuple.Create(false, 0, (string)null, "Timed out waiting for P2P bridge " + label + ".");
                    return Tuple.Create(false, 0, (string)null, "Could not reach P2P bridge " + label + ": " + ex.Message);
                }
            }
        }

        public async Task<P2PPeersFetchResult> GetPeersAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            var body = await GetJsonBodyAsync(PeersPath, PeersPath, cancellationToken).ConfigureAwait(false);
            if (!body.Item1) {
                return new P2PPeersFetchResult {
                    Success = false,
                    StatusCode = body.Item2,
                    Error = body.Item4
                };
            }

            if (!TryParsePeersJson(body.Item3, out P2PPeersSnapshot snapshot, out string parseErr)) {
                return new P2PPeersFetchResult {
                    Success = false,
                    StatusCode = body.Item2,
                    Error = parseErr
                };
            }

            return new P2PPeersFetchResult {
                Success = true,
                StatusCode = body.Item2,
                Snapshot = snapshot
            };
        }

        public async Task<P2PPeerCapabilitiesResult> GetPeerCapabilitiesAsync(string peerId = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            string path = CapabilitiesPath;
            if (!string.IsNullOrWhiteSpace(peerId)) {
                string cleanPeer = peerId.Trim();
                if (!ArcaneCapabilityProtocol.IsValidPeerId(cleanPeer)) {
                    return new P2PPeerCapabilitiesResult {
                        Success = false,
                        StatusCode = 0,
                        Error = "Invalid peer_id '" + peerId + "' for " + CapabilitiesPath + "."
                    };
                }
                path = CapabilitiesPath + "?peer_id=" + Uri.EscapeDataString(cleanPeer);
            }

            var body = await GetJsonBodyAsync(path, CapabilitiesPath, cancellationToken).ConfigureAwait(false);
            if (!body.Item1) {
                return new P2PPeerCapabilitiesResult {
                    Success = false,
                    StatusCode = body.Item2,
                    Error = body.Item4
                };
            }

            if (HasInvalidBareJsonToken(body.Item3)) {
                return new P2PPeerCapabilitiesResult {
                    Success = false,
                    StatusCode = body.Item2,
                    Error = "Invalid JSON token in " + CapabilitiesPath + " response."
                };
            }

            object parsed;
            try {
                parsed = Json.Read(body.Item3);
            } catch (Exception ex) {
                return new P2PPeerCapabilitiesResult {
                    Success = false,
                    StatusCode = body.Item2,
                    Error = "Invalid JSON from " + CapabilitiesPath + ": " + ex.Message
                };
            }

            var root = parsed as IDictionary<string, object>;
            if (root == null) {
                return new P2PPeerCapabilitiesResult {
                    Success = false,
                    StatusCode = body.Item2,
                    Error = CapabilitiesPath + " response must be a JSON object."
                };
            }

            var ads = new List<ArcaneCapabilityAdvertisement>();
            object rawData = Json.Get(root, "data");
            if (rawData is object[] arr) {
                foreach (object elem in arr) {
                    ArcaneCapabilityAdvertisement ad;
                    string err;
                    if (!ArcaneCapabilityProtocol.TryParseObject(elem, out ad, out err)) {
                        return new P2PPeerCapabilitiesResult {
                            Success = false,
                            StatusCode = body.Item2,
                            Error = err
                        };
                    }
                    ads.Add(ad);
                }
            } else {
                ArcaneCapabilityAdvertisement single;
                string err;
                if (!ArcaneCapabilityProtocol.TryParseObject(root, out single, out err)) {
                    return new P2PPeerCapabilitiesResult {
                        Success = false,
                        StatusCode = body.Item2,
                        Error = err
                    };
                }
                ads.Add(single);
            }

            return new P2PPeerCapabilitiesResult {
                Success = true,
                StatusCode = body.Item2,
                Capabilities = ads.ToArray()
            };
        }

        public void Dispose()
        {
            lock (sessionLock) {
                disposed = true;
                inMemorySession.Clear();
            }
            client.Dispose();
        }
    }
}
