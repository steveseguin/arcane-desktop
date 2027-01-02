using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Typed peer metadata matching GET /v1/p2p/peers from tools/arcane_p2p_bridge.py.
    internal sealed class P2PBridgePeer
    {
        internal string Id { get; set; }
        internal bool Online { get; set; }
        internal string Status { get; set; }
        internal string[] Models { get; set; } = Array.Empty<string>();
        internal double? EwmaRttMs { get; set; }
        internal string Gpu { get; set; }
        internal string Lane { get; set; }
        internal bool Allowlisted { get; set; }
        internal double? LastSeenAgeSeconds { get; set; }

        internal bool SupportsModel(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId)) return true;
            return Models != null && Models.Any(m => string.Equals(m, modelId.Trim(), StringComparison.Ordinal));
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

    // Loopback-only HTTP client for the Phase 1B arcane_p2p_bridge.py proxy endpoint GET /v1/p2p/peers.
    // Strictly forbids non-loopback targets, redirects, and unbounded bodies; fails gracefully without throwing
    // on unreachable proxies, non-200 replies, timeouts, or malformed payloads.
    internal sealed class ArcaneP2PBridgeClient : IDisposable
    {
        internal const string PeersPath = "/v1/p2p/peers";
        internal const int MaxResponseBytes = 2 * 1024 * 1024;

        readonly HttpClient client;
        readonly bool ownsClient;
        readonly TimeSpan requestTimeout;

        internal string BaseAddress => client.BaseAddress.AbsoluteUri.TrimEnd('/');

        internal ArcaneP2PBridgeClient(string baseAddress, HttpMessageHandler handler = null, TimeSpan? timeout = null)
        {
            if (string.IsNullOrWhiteSpace(baseAddress))
                throw new ArgumentException("P2P bridge base address is required.", nameof(baseAddress));
            Uri uri;
            if (!Uri.TryCreate(baseAddress.Trim(), UriKind.Absolute, out uri))
                throw new ArgumentException("Invalid P2P bridge base address.", nameof(baseAddress));
            if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                uri.AbsolutePath != "/" ||
                !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment)) {
                throw new ArgumentException("P2P bridge base address must be a loopback origin such as http://127.0.0.1:8081.", nameof(baseAddress));
            }
            if (!uri.IsLoopback)
                throw new ArgumentException("P2P bridge client only permits loopback addresses (127.0.0.1, ::1, or localhost).", nameof(baseAddress));

            requestTimeout = timeout.HasValue && timeout.Value > TimeSpan.Zero
                ? timeout.Value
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

        static bool HasInvalidBareJsonToken(string json)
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

                if (!TryParseFiniteDouble(Json.Get(entry, "ewma_rtt_ms"), requireNonNegative: false, out double? ewmaRtt)) {
                    error = PeersPath + " peer '" + id + "' has invalid or non-finite 'ewma_rtt_ms'.";
                    return false;
                }
                if (!TryParseFiniteDouble(Json.Get(entry, "last_seen_age_s"), requireNonNegative: true, out double? lastSeenAge)) {
                    error = PeersPath + " peer '" + id + "' has invalid or non-finite 'last_seen_age_s'.";
                    return false;
                }

                object rawOnline = Json.Get(entry, "online");
                object rawAllow = Json.Get(entry, "allowlisted");
                peers.Add(new P2PBridgePeer {
                    Id = id,
                    Online = rawOnline is bool bOnline && bOnline,
                    Status = Json.Str(entry, "status") ?? "",
                    Models = models,
                    EwmaRttMs = ewmaRtt,
                    Gpu = Json.Str(entry, "gpu") ?? "",
                    Lane = Json.Str(entry, "lane") ?? "",
                    Allowlisted = rawAllow is bool bAllow && bAllow,
                    LastSeenAgeSeconds = lastSeenAge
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
                .ThenBy(p => p.EwmaRttMs.HasValue ? p.EwmaRttMs.Value : double.MaxValue)
                .ThenBy(p => p.Id ?? "", StringComparer.Ordinal)
                .FirstOrDefault();
        }

        internal async Task<P2PPeersFetchResult> GetPeersAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                timeoutCts.CancelAfter(requestTimeout);
                try {
                    using (var req = new HttpRequestMessage(HttpMethod.Get, PeersPath.TrimStart('/'))) {
                        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                        using (var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false)) {
                            int status = (int)resp.StatusCode;
                            if (!resp.IsSuccessStatusCode) {
                                return new P2PPeersFetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    Error = "P2P bridge returned HTTP " + status + " " + resp.ReasonPhrase + " for " + PeersPath + "."
                                };
                            }
                            if (resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > MaxResponseBytes) {
                                return new P2PPeersFetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    Error = PeersPath + " response exceeded size limit."
                                };
                            }
                            byte[] bytes;
                            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (timeoutCts.Token.Register(() => { try { stream.Dispose(); } catch { } }))
                            using (var ms = new MemoryStream()) {
                                var buf = new byte[16384];
                                int read;
                                while ((read = await stream.ReadAsync(buf, 0, buf.Length, timeoutCts.Token).ConfigureAwait(false)) > 0) {
                                    if (ms.Length + read > MaxResponseBytes) {
                                        return new P2PPeersFetchResult {
                                            Success = false,
                                            StatusCode = status,
                                            Error = PeersPath + " response exceeded size limit."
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
                                return new P2PPeersFetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    Error = PeersPath + " returned invalid UTF-8."
                                };
                            }

                            if (!TryParsePeersJson(text, out P2PPeersSnapshot snapshot, out string parseErr)) {
                                return new P2PPeersFetchResult {
                                    Success = false,
                                    StatusCode = status,
                                    Error = parseErr
                                };
                            }

                            return new P2PPeersFetchResult {
                                Success = true,
                                StatusCode = status,
                                Snapshot = snapshot
                            };
                        }
                    }
                } catch (OperationCanceledException) {
                    if (cancellationToken.IsCancellationRequested) throw;
                    return new P2PPeersFetchResult {
                        Success = false,
                        StatusCode = 0,
                        Error = "Timed out waiting for P2P bridge " + PeersPath + "."
                    };
                } catch (Exception ex) {
                    if (cancellationToken.IsCancellationRequested)
                        throw new OperationCanceledException(ex.Message, ex, cancellationToken);
                    return new P2PPeersFetchResult {
                        Success = false,
                        StatusCode = 0,
                        Error = "Could not reach P2P bridge " + PeersPath + ": " + ex.Message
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
