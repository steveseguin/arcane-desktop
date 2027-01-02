using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal enum MiniCpmOmniPresetMode
    {
        Balanced,
        Lossless
    }

    // Preset policy selector for MiniCPM-o 5.5 1080p Omni sessions over /v1/realtime.
    // Explicitly separates Balanced (5.12 FPS, FP16 LayerNorm, max_slice_nums=9)
    // from Lossless (2.72 FPS, FP32 LayerNorm, max_slice_nums=9), with optional exact_slice_cache.
    internal sealed class MiniCpmOmniPreset
    {
        internal const string BalancedId = "balanced";
        internal const string LosslessId = "lossless";
        internal const double BalancedFps = 5.12;
        internal const double LosslessFps = 2.72;
        internal const string BalancedLayerNorm = "fp16";
        internal const string LosslessLayerNorm = "fp32";
        internal const int DefaultMaxSliceNums = 9;

        internal MiniCpmOmniPresetMode Mode { get; set; } = MiniCpmOmniPresetMode.Balanced;
        internal string Id { get; set; } = BalancedId;
        internal string DisplayName { get; set; } = "Balanced (5.12 FPS, FP16 LayerNorm)";
        internal double TargetFps { get; set; } = BalancedFps;
        internal string LayerNormDtype { get; set; } = BalancedLayerNorm;
        internal int MaxSliceNums { get; set; } = DefaultMaxSliceNums;
        internal bool ExactSliceCache { get; set; }

        internal int FrameIntervalMs => TargetFps > 0.0
            ? Math.Max(1, (int)Math.Round(1000.0 / TargetFps))
            : 195;

        internal string VideoPolicy => ExactSliceCache
            ? ArcaneVideoPolicy.ExactSliceCache
            : ArcaneVideoPolicy.Full;

        internal static MiniCpmOmniPreset Balanced(bool exactSliceCache = false) => new MiniCpmOmniPreset {
            Mode = MiniCpmOmniPresetMode.Balanced,
            Id = BalancedId,
            DisplayName = "Balanced (5.12 FPS, FP16 LayerNorm)",
            TargetFps = BalancedFps,
            LayerNormDtype = BalancedLayerNorm,
            MaxSliceNums = DefaultMaxSliceNums,
            ExactSliceCache = exactSliceCache
        };

        internal static MiniCpmOmniPreset Lossless(bool exactSliceCache = false) => new MiniCpmOmniPreset {
            Mode = MiniCpmOmniPresetMode.Lossless,
            Id = LosslessId,
            DisplayName = "Lossless (2.72 FPS, FP32 LayerNorm)",
            TargetFps = LosslessFps,
            LayerNormDtype = LosslessLayerNorm,
            MaxSliceNums = DefaultMaxSliceNums,
            ExactSliceCache = exactSliceCache
        };

        internal static MiniCpmOmniPreset FromMode(MiniCpmOmniPresetMode mode, bool exactSliceCache = false)
        {
            if (mode == MiniCpmOmniPresetMode.Balanced) return Balanced(exactSliceCache);
            if (mode == MiniCpmOmniPresetMode.Lossless) return Lossless(exactSliceCache);
            throw new ArgumentOutOfRangeException(nameof(mode), "Unsupported MiniCPM-o preset mode: " + mode);
        }

        internal static MiniCpmOmniPreset FromId(string presetId, bool exactSliceCache = false)
        {
            if (string.IsNullOrWhiteSpace(presetId))
                throw new ArgumentException("Preset ID is required ('balanced' or 'lossless').", nameof(presetId));
            string norm = presetId.Trim().ToLowerInvariant();
            if (norm == BalancedId) return Balanced(exactSliceCache);
            if (norm == LosslessId) return Lossless(exactSliceCache);
            throw new ArgumentException("Unsupported MiniCPM-o preset '" + presetId + "'; expected 'balanced' or 'lossless'.", nameof(presetId));
        }

        internal MiniCpmOmniPreset Clone() => new MiniCpmOmniPreset {
            Mode = Mode,
            Id = Id,
            DisplayName = DisplayName,
            TargetFps = TargetFps,
            LayerNormDtype = LayerNormDtype,
            MaxSliceNums = MaxSliceNums,
            ExactSliceCache = ExactSliceCache
        };

        internal void Validate()
        {
            if (Mode == MiniCpmOmniPresetMode.Balanced) {
                if (!string.Equals(Id, BalancedId, StringComparison.Ordinal))
                    throw new ArgumentException("Balanced preset ID must be 'balanced'.", nameof(Id));
                if (!string.Equals(LayerNormDtype, BalancedLayerNorm, StringComparison.Ordinal))
                    throw new ArgumentException("Balanced preset requires FP16 LayerNorm ('fp16').", nameof(LayerNormDtype));
                if (Math.Abs(TargetFps - BalancedFps) > 0.001)
                    throw new ArgumentException("Balanced preset requires TargetFps = 5.12.", nameof(TargetFps));
            } else if (Mode == MiniCpmOmniPresetMode.Lossless) {
                if (!string.Equals(Id, LosslessId, StringComparison.Ordinal))
                    throw new ArgumentException("Lossless preset ID must be 'lossless'.", nameof(Id));
                if (!string.Equals(LayerNormDtype, LosslessLayerNorm, StringComparison.Ordinal))
                    throw new ArgumentException("Lossless preset requires FP32 LayerNorm ('fp32').", nameof(LayerNormDtype));
                if (Math.Abs(TargetFps - LosslessFps) > 0.001)
                    throw new ArgumentException("Lossless preset requires TargetFps = 2.72.", nameof(TargetFps));
            } else {
                throw new ArgumentException("Unsupported MiniCPM-o preset mode: " + Mode, nameof(Mode));
            }

            if (MaxSliceNums < 1 || MaxSliceNums > DefaultMaxSliceNums)
                throw new ArgumentOutOfRangeException(nameof(MaxSliceNums), "max_slice_nums must be in 1..9.");
        }

        internal Dictionary<string, object> ToVideoMetadata(int maxPendingFrames)
        {
            Validate();
            if (maxPendingFrames < 1 || maxPendingFrames > 32)
                throw new ArgumentOutOfRangeException(nameof(maxPendingFrames), "max_pending_frames must be in 1..32.");
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["preset"] = Id,
                ["target_fps"] = TargetFps,
                ["frame_interval_ms"] = FrameIntervalMs,
                ["layernorm_dtype"] = LayerNormDtype,
                ["max_slice_nums"] = MaxSliceNums,
                ["exact_slice_cache"] = ExactSliceCache,
                ["max_pending_frames"] = maxPendingFrames
            };
        }
    }

    internal sealed class MiniCpmOmniVideoFrame
    {
        internal byte[] ImageBytes { get; set; }
        internal string MimeType { get; set; } = "image/jpeg";
        internal long TimestampMs { get; set; }
        internal long FrameSeq { get; set; }
        internal int? Width { get; set; }
        internal int? Height { get; set; }
        internal bool RequestHd { get; set; }
        internal string HdReason { get; set; }

        internal void Validate(int maxImageFrameBytes = MiniCpmOmniSessionService.DefaultMaxImageFrameBytes)
        {
            if (maxImageFrameBytes <= 0 || maxImageFrameBytes > MiniCpmOmniSessionService.MaxAllowedImageFrameBytes)
                throw new ArgumentOutOfRangeException(nameof(maxImageFrameBytes));
            if (ImageBytes == null || ImageBytes.Length == 0)
                throw new ArgumentException("Video frame image bytes must not be empty.", nameof(ImageBytes));
            if (ImageBytes.Length > maxImageFrameBytes) {
                throw new ArgumentOutOfRangeException(
                    nameof(ImageBytes),
                    "Video frame image bytes (" + ImageBytes.Length + ") exceeded cap of " + maxImageFrameBytes + " bytes.");
            }
            if (TimestampMs < 0)
                throw new ArgumentOutOfRangeException(nameof(TimestampMs), "timestamp_ms must be >= 0.");
            if (FrameSeq < 0)
                throw new ArgumentOutOfRangeException(nameof(FrameSeq), "frame_seq must be >= 0.");
            string mime = string.IsNullOrWhiteSpace(MimeType) ? "image/jpeg" : MimeType.Trim().ToLowerInvariant();
            if (!mime.StartsWith("image/", StringComparison.Ordinal) || mime.Any(char.IsControl) || mime.Contains(";"))
                throw new ArgumentException("Video frame MIME type must be a simple image/* type.", nameof(MimeType));
            if (Width.HasValue && (Width.Value < 1 || Width.Value > 4096))
                throw new ArgumentOutOfRangeException(nameof(Width), "Video frame width must be in 1..4096.");
            if (Height.HasValue && (Height.Value < 1 || Height.Value > 4096))
                throw new ArgumentOutOfRangeException(nameof(Height), "Video frame height must be in 1..4096.");
            if (RequestHd && !string.IsNullOrWhiteSpace(HdReason)) {
                string clean = HdReason.Trim();
                if (clean.Length > 128 || clean.Any(char.IsControl))
                    throw new ArgumentException("hd_reason must be <= 128 printable characters.", nameof(HdReason));
            }
        }

        internal string SerializeInputImageBufferAppend(
            int maxImageFrameBytes = MiniCpmOmniSessionService.DefaultMaxImageFrameBytes,
            string eventId = null)
        {
            Validate(maxImageFrameBytes);
            string mime = string.IsNullOrWhiteSpace(MimeType) ? "image/jpeg" : MimeType.Trim().ToLowerInvariant();
            var msg = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["type"] = MiniCpmOmniSessionService.InputImageBufferAppendType,
                ["image"] = Convert.ToBase64String(ImageBytes),
                ["mime_type"] = mime,
                ["frame_seq"] = FrameSeq,
                ["timestamp_ms"] = TimestampMs
            };
            if (Width.HasValue) msg["width"] = Width.Value;
            if (Height.HasValue) msg["height"] = Height.Value;
            if (RequestHd) {
                msg["request_hd"] = true;
                if (!string.IsNullOrWhiteSpace(HdReason))
                    msg["hd_reason"] = HdReason.Trim();
            }
            if (!string.IsNullOrWhiteSpace(eventId)) msg["event_id"] = eventId.Trim();
            return Json.Write(msg);
        }
    }

    internal sealed class MiniCpmOmniSessionOptions
    {
        internal const string DefaultModelName = "minicpm-o-5.5";

        internal string Model { get; set; } = DefaultModelName;
        internal string[] Modalities { get; set; } = new[] { "text", "audio" };
        internal string Voice { get; set; }
        internal string Instructions { get; set; }
        internal string InputAudioFormat { get; set; } = "pcm16";
        internal string OutputAudioFormat { get; set; } = "pcm16";
        internal OmniTurnDetectionConfig TurnDetection { get; set; } = new OmniTurnDetectionConfig {
            Type = "server_vad",
            CreateResponse = true,
            InterruptResponse = true
        };
        internal bool? PreserveThinking { get; set; }
        internal bool? ZeroArchive { get; set; } = true;
        internal int TargetWidth { get; set; } = 1920;
        internal int TargetHeight { get; set; } = 1080;
        internal bool AllowRemoteWss { get; set; }
        internal int MaxQueuedVideoFrames { get; set; } = 2;
        internal int MaxImageFrameBytes { get; set; } = MiniCpmOmniSessionService.DefaultMaxImageFrameBytes;
        internal OmniRealtimeClientOptions ClientOptions { get; set; } = new OmniRealtimeClientOptions();

        internal void Validate()
        {
            if (TargetWidth < 1 || TargetWidth > 4096)
                throw new ArgumentOutOfRangeException(nameof(TargetWidth), "TargetWidth must be in 1..4096.");
            if (TargetHeight < 1 || TargetHeight > 4096)
                throw new ArgumentOutOfRangeException(nameof(TargetHeight), "TargetHeight must be in 1..4096.");
            if (MaxQueuedVideoFrames < 1 || MaxQueuedVideoFrames > 32)
                throw new ArgumentOutOfRangeException(nameof(MaxQueuedVideoFrames), "MaxQueuedVideoFrames must be in 1..32.");
            if (MaxImageFrameBytes <= 0 || MaxImageFrameBytes > MiniCpmOmniSessionService.MaxAllowedImageFrameBytes)
                throw new ArgumentOutOfRangeException(nameof(MaxImageFrameBytes), "MaxImageFrameBytes must be in 1..6291456.");
            (ClientOptions ?? new OmniRealtimeClientOptions()).Validate();
            TurnDetection?.Validate();
        }
    }

    internal interface IMiniCpmOmniSessionService : IDisposable
    {
        bool IsConnected { get; }
        Uri ConnectedUri { get; }
        MiniCpmOmniPreset CurrentPreset { get; }
        OmniSessionSnapshot CurrentSession { get; }
        string ActivePromptId { get; }
        string ActiveResponseId { get; }
        string LastCompletedPromptId { get; }
        long CurrentTurnEpoch { get; }
        int PendingVideoFrameCount { get; }
        long EnqueuedVideoFrameCount { get; }
        long SentVideoFrameCount { get; }
        long DroppedVideoFrameCount { get; }
        long DroppedStaleEventCount { get; }
        int ProtocolErrorCount { get; }

        event Action<OmniRealtimeServerEvent> EventReceived;
        event Action<OmniSessionSnapshot> SessionUpdated;
        event Action<int?, string> SpeechStarted;
        event Action<int?, string> SpeechStopped;
        event Action<string, long, byte[]> AudioDelta;
        event Action<string, long, string> AudioTranscriptDelta;
        event Action<string, long, string> TextDelta;
        event Action<string, string, long, string> ResponseDone;
        event Action<MiniCpmOmniVideoFrame> VideoFrameDropped;
        event Action<string, string> ErrorReceived;
        event Action<Exception> Disconnected;

        Task ConnectAsync(
            string endpointOrBaseUrl,
            MiniCpmOmniPreset preset = null,
            string apiKey = null,
            string wireProtocol = null,
            CancellationToken cancellationToken = default(CancellationToken));
        Task UpdatePresetAsync(MiniCpmOmniPreset preset, CancellationToken cancellationToken = default(CancellationToken));
        bool EnqueueVideoFrame(MiniCpmOmniVideoFrame frame);
        Task AppendVideoFrameAsync(MiniCpmOmniVideoFrame frame, CancellationToken cancellationToken = default(CancellationToken));
        Task ClearVideoQueueAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task FlushVideoQueueAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task AppendAudioAsync(byte[] pcm16Bytes, CancellationToken cancellationToken = default(CancellationToken));
        Task CommitAudioAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task ClearAudioAsync(CancellationToken cancellationToken = default(CancellationToken));
        Task SendUserTextAsync(string text, CancellationToken cancellationToken = default(CancellationToken));
        Task<string> CreateResponseAsync(OmniResponseOptions options = null, CancellationToken cancellationToken = default(CancellationToken));
        Task CancelResponseAsync(bool clearPendingVideoQueue = false, CancellationToken cancellationToken = default(CancellationToken));
        Task CloseAsync(CancellationToken cancellationToken = default(CancellationToken));
    }

    // Live MiniCPM-o 5.5 1080p Omni session service built on top of OmniRealtimeClient.
    // Enforces strict loopback-only ws:// URI validation (wss:// remote requires explicit opt-in),
    // Balanced (5.12 FPS, FP16 LayerNorm) vs Lossless (2.72 FPS, FP32 LayerNorm) presets with
    // max_slice_nums=9 + optional exact_slice_cache, bounded frame-drop video backpressure,
    // size-capped input_image_buffer.append, PCM16 audio append/commit, and immediate barge-in
    // response.cancel with monotonic turn-epoch filtering.
    internal sealed class MiniCpmOmniSessionService : IMiniCpmOmniSessionService
    {
        internal const string InputImageBufferAppendType = "input_image_buffer.append";
        internal const int DefaultMaxImageFrameBytes = 4 * 1024 * 1024;
        internal const int MaxAllowedImageFrameBytes = 6 * 1024 * 1024;
        const int MaxEpochHistory = 128;

        readonly Func<IRealtimeTransport> transportFactory;
        readonly MiniCpmOmniSessionOptions options;
        readonly object stateLock = new object();
        readonly object queueLock = new object();
        readonly LinkedList<MiniCpmOmniVideoFrame> videoQueue = new LinkedList<MiniCpmOmniVideoFrame>();
        readonly Dictionary<string, long> promptEpochs = new Dictionary<string, long>(StringComparer.Ordinal);
        readonly Queue<string> promptEpochOrder = new Queue<string>();
        readonly Dictionary<string, long> responseEpochs = new Dictionary<string, long>(StringComparer.Ordinal);
        readonly Queue<string> responseEpochOrder = new Queue<string>();
        readonly SemaphoreSlim videoSignal = new SemaphoreSlim(0);

        OmniRealtimeClient client;
        CancellationTokenSource videoPumpCts;
        Task videoPumpTask;
        TaskCompletionSource<bool> queueIdleTcs;
        MiniCpmOmniPreset currentPreset = MiniCpmOmniPreset.Balanced();
        bool pumpInFlight;
        long turnEpoch;
        long minAcceptedEpoch;
        long? activeTurnEpoch;
        bool acceptingDeltas;
        bool bargeInActive;
        long nextFrameSeq;
        long enqueuedVideoFrames;
        long sentVideoFrames;
        long droppedVideoFrames;
        long droppedEpochStaleEvents;
        bool disposed;

        public bool IsConnected
        {
            get {
                lock (stateLock) {
                    return !disposed && client != null && client.IsConnected;
                }
            }
        }

        public Uri ConnectedUri
        {
            get {
                lock (stateLock) { return client?.ConnectedUri; }
            }
        }

        public MiniCpmOmniPreset CurrentPreset
        {
            get {
                lock (stateLock) { return currentPreset.Clone(); }
            }
        }

        public OmniSessionSnapshot CurrentSession
        {
            get {
                lock (stateLock) { return client?.CurrentSession; }
            }
        }

        public string ActivePromptId
        {
            get {
                lock (stateLock) { return client?.ActivePromptId; }
            }
        }

        public string ActiveResponseId
        {
            get {
                lock (stateLock) { return client?.ActiveResponseId; }
            }
        }

        public string LastCompletedPromptId
        {
            get {
                lock (stateLock) { return client?.LastCompletedPromptId; }
            }
        }

        public long CurrentTurnEpoch => Interlocked.Read(ref turnEpoch);

        public int PendingVideoFrameCount
        {
            get {
                lock (queueLock) { return videoQueue.Count; }
            }
        }

        public long EnqueuedVideoFrameCount => Interlocked.Read(ref enqueuedVideoFrames);
        public long SentVideoFrameCount => Interlocked.Read(ref sentVideoFrames);
        public long DroppedVideoFrameCount => Interlocked.Read(ref droppedVideoFrames);

        public long DroppedStaleEventCount
        {
            get {
                OmniRealtimeClient c;
                lock (stateLock) { c = client; }
                return (c == null ? 0L : c.DroppedStaleEventCount) + Interlocked.Read(ref droppedEpochStaleEvents);
            }
        }

        public int ProtocolErrorCount
        {
            get {
                OmniRealtimeClient c;
                lock (stateLock) { c = client; }
                return c == null ? 0 : c.ProtocolErrorCount;
            }
        }

        public event Action<OmniRealtimeServerEvent> EventReceived;
        public event Action<OmniSessionSnapshot> SessionUpdated;
        public event Action<int?, string> SpeechStarted;
        public event Action<int?, string> SpeechStopped;
        public event Action<string, long, byte[]> AudioDelta;
        public event Action<string, long, string> AudioTranscriptDelta;
        public event Action<string, long, string> TextDelta;
        public event Action<string, string, long, string> ResponseDone;
        public event Action<MiniCpmOmniVideoFrame> VideoFrameDropped;
        public event Action<string, string> ErrorReceived;
        public event Action<Exception> Disconnected;

        internal MiniCpmOmniSessionService(
            Func<IRealtimeTransport> transportFactory = null,
            MiniCpmOmniSessionOptions options = null)
        {
            this.transportFactory = transportFactory;
            this.options = options ?? new MiniCpmOmniSessionOptions();
            this.options.Validate();
        }

        internal static bool IsWildcardHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return true;
            string cleaned = host.Trim();
            if (cleaned == "*" || cleaned == "0.0.0.0" || cleaned == "::" || cleaned == "[::]" ||
                cleaned == "0:0:0:0:0:0:0:0" || cleaned == "[0:0:0:0:0:0:0:0]") {
                return true;
            }
            string unbracketed = (cleaned.StartsWith("[", StringComparison.Ordinal) && cleaned.EndsWith("]", StringComparison.Ordinal))
                ? cleaned.Substring(1, cleaned.Length - 2)
                : cleaned;
            IPAddress ip;
            if (IPAddress.TryParse(unbracketed, out ip)) {
                if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
                    return true;
            }
            return false;
        }

        internal static bool IsStrictLoopbackHost(Uri uri)
        {
            if (uri == null) return false;
            string host = uri.DnsSafeHost;
            if (string.IsNullOrWhiteSpace(host)) return false;
            if (IsWildcardHost(host)) return false;
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;
            string unbracketed = (host.StartsWith("[", StringComparison.Ordinal) && host.EndsWith("]", StringComparison.Ordinal))
                ? host.Substring(1, host.Length - 2)
                : host;
            IPAddress ip;
            if (IPAddress.TryParse(unbracketed, out ip))
                return IPAddress.IsLoopback(ip);
            return false;
        }

        // Fail-closed URI validator: rejects wildcard hosts, control chars, creds, fragments,
        // non-loopback ws:// / http://, and non-loopback wss:// / https:// unless allowRemoteWss=true.
        internal static Uri ValidateRealtimeEndpointUri(
            string endpointOrBaseUrl,
            bool allowRemoteWss = false,
            string model = null,
            string wireProtocol = null,
            string videoPolicy = null)
        {
            if (string.IsNullOrWhiteSpace(endpointOrBaseUrl))
                throw new ArgumentException("Realtime endpoint URL is required.", nameof(endpointOrBaseUrl));
            string trimmed = endpointOrBaseUrl.Trim();
            if (trimmed.Any(char.IsControl))
                throw new ArgumentException("Realtime endpoint URL must not contain control characters.", nameof(endpointOrBaseUrl));

            Uri parsed;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out parsed))
                throw new ArgumentException("Invalid realtime endpoint URL.", nameof(endpointOrBaseUrl));
            if (IsWildcardHost(parsed.Host) || IsWildcardHost(parsed.DnsSafeHost))
                throw new ArgumentException("Wildcard hosts are rejected for /v1/realtime connections.", nameof(endpointOrBaseUrl));

            string scheme = parsed.Scheme.ToLowerInvariant();
            bool isSecure = scheme == "wss" || scheme == "https";
            bool isCleartext = scheme == "ws" || scheme == "http";
            if (!isSecure && !isCleartext)
                throw new ArgumentException("Unsupported realtime URL scheme: " + parsed.Scheme, nameof(endpointOrBaseUrl));

            bool isLoopback = IsStrictLoopbackHost(parsed);
            if (isCleartext && !isLoopback) {
                throw new ArgumentException(
                    "Non-loopback cleartext ws:// / http:// rejected; use loopback (127.0.0.1, localhost, [::1]) or opted-in wss://.",
                    nameof(endpointOrBaseUrl));
            }
            if (isSecure && !isLoopback && !allowRemoteWss) {
                throw new ArgumentException(
                    "Remote wss:// endpoint requires explicit AllowRemoteWss=true opt-in.",
                    nameof(endpointOrBaseUrl));
            }

            return OmniRealtimeClient.NormalizeRealtimeUri(trimmed, model, wireProtocol, videoPolicy);
        }

        internal OmniSessionConfig BuildSessionConfig(MiniCpmOmniPreset preset)
        {
            if (preset == null) throw new ArgumentNullException(nameof(preset));
            preset.Validate();
            return new OmniSessionConfig {
                Model = string.IsNullOrWhiteSpace(options.Model) ? MiniCpmOmniSessionOptions.DefaultModelName : options.Model.Trim(),
                Modalities = options.Modalities == null ? new[] { "text", "audio" } : (string[])options.Modalities.Clone(),
                Voice = options.Voice,
                Instructions = options.Instructions,
                InputAudioFormat = options.InputAudioFormat,
                OutputAudioFormat = options.OutputAudioFormat,
                TurnDetection = options.TurnDetection == null ? null : new OmniTurnDetectionConfig {
                    Type = options.TurnDetection.Type,
                    Threshold = options.TurnDetection.Threshold,
                    PrefixPaddingMs = options.TurnDetection.PrefixPaddingMs,
                    SilenceDurationMs = options.TurnDetection.SilenceDurationMs,
                    CreateResponse = options.TurnDetection.CreateResponse,
                    InterruptResponse = options.TurnDetection.InterruptResponse
                },
                PreserveThinking = options.PreserveThinking,
                ZeroArchive = options.ZeroArchive,
                Video = new RealtimeVideoSessionOptions {
                    Policy = preset.VideoPolicy,
                    KeyframeIntervalMs = preset.FrameIntervalMs,
                    MaxPendingFrames = options.MaxQueuedVideoFrames
                },
                ExtraVideoFields = new Dictionary<string, object>(preset.ToVideoMetadata(options.MaxQueuedVideoFrames), StringComparer.Ordinal) {
                    ["width"] = options.TargetWidth,
                    ["height"] = options.TargetHeight
                }
            };
        }

        public async Task ConnectAsync(
            string endpointOrBaseUrl,
            MiniCpmOmniPreset preset = null,
            string apiKey = null,
            string wireProtocol = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            MiniCpmOmniPreset effPreset = (preset ?? MiniCpmOmniPreset.Balanced()).Clone();
            effPreset.Validate();
            ValidateRealtimeEndpointUri(
                endpointOrBaseUrl,
                options.AllowRemoteWss,
                model: null,
                wireProtocol: wireProtocol,
                videoPolicy: null);

            OmniSessionConfig sessionCfg = BuildSessionConfig(effPreset);
            var rt = new OmniRealtimeClient(transportFactory, options.ClientOptions);
            WireClientEvents(rt);

            CancellationTokenSource pumpCts = null;
            try {
                lock (stateLock) {
                    ThrowIfDisposed();
                    if (client != null)
                        throw new InvalidOperationException("MiniCpmOmniSessionService already has an active session.");
                    client = rt;
                    currentPreset = effPreset;
                    turnEpoch = 0;
                    minAcceptedEpoch = 0;
                    activeTurnEpoch = null;
                    acceptingDeltas = false;
                    bargeInActive = false;
                    promptEpochs.Clear();
                    promptEpochOrder.Clear();
                    responseEpochs.Clear();
                    responseEpochOrder.Clear();
                    nextFrameSeq = 0;
                }

                await rt.ConnectAsync(
                    endpointOrBaseUrl,
                    apiKey,
                    sessionCfg,
                    model: options.Model,
                    wireProtocol: wireProtocol,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                pumpCts = new CancellationTokenSource();
                lock (stateLock) {
                    videoPumpCts = pumpCts;
                    videoPumpTask = Task.Run(() => VideoPumpLoopAsync(rt, pumpCts.Token));
                }
            } catch {
                lock (stateLock) {
                    if (ReferenceEquals(client, rt)) {
                        client = null;
                        videoPumpCts = null;
                        videoPumpTask = null;
                    }
                }
                if (pumpCts != null) {
                    try { pumpCts.Cancel(); } catch { }
                    try { pumpCts.Dispose(); } catch { }
                }
                UnwireClientEvents(rt);
                try { rt.Dispose(); } catch { }
                throw;
            }
        }

        public async Task UpdatePresetAsync(MiniCpmOmniPreset preset, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (preset == null) throw new ArgumentNullException(nameof(preset));
            MiniCpmOmniPreset cloned = preset.Clone();
            cloned.Validate();

            OmniRealtimeClient rt = RequireConnectedClient();
            OmniSessionConfig cfg = BuildSessionConfig(cloned);
            await rt.UpdateSessionAsync(cfg, cancellationToken).ConfigureAwait(false);
            lock (stateLock) {
                currentPreset = cloned;
            }
        }

        public bool EnqueueVideoFrame(MiniCpmOmniVideoFrame frame)
        {
            ThrowIfDisposed();
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            frame.Validate(options.MaxImageFrameBytes);

            OmniRealtimeClient rt;
            lock (stateLock) { rt = client; }
            if (rt == null || !rt.IsConnected) return false;

            MiniCpmOmniVideoFrame toQueue = new MiniCpmOmniVideoFrame {
                ImageBytes = frame.ImageBytes,
                MimeType = frame.MimeType,
                TimestampMs = frame.TimestampMs,
                FrameSeq = frame.FrameSeq > 0 ? frame.FrameSeq : Interlocked.Increment(ref nextFrameSeq),
                Width = frame.Width ?? options.TargetWidth,
                Height = frame.Height ?? options.TargetHeight,
                RequestHd = frame.RequestHd,
                HdReason = frame.HdReason
            };

            var dropped = new List<MiniCpmOmniVideoFrame>();
            lock (queueLock) {
                while (videoQueue.Count >= options.MaxQueuedVideoFrames) {
                    // Drop oldest queued (stale intermediate) frames so latency stays strictly bounded.
                    var oldest = videoQueue.First.Value;
                    videoQueue.RemoveFirst();
                    dropped.Add(oldest);
                    Interlocked.Increment(ref droppedVideoFrames);
                }
                videoQueue.AddLast(toQueue);
                Interlocked.Increment(ref enqueuedVideoFrames);
                videoSignal.Release();
            }

            foreach (var d in dropped)
                SafeInvoke(() => VideoFrameDropped?.Invoke(d));
            return true;
        }

        public Task AppendVideoFrameAsync(MiniCpmOmniVideoFrame frame, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            MiniCpmOmniVideoFrame copy = new MiniCpmOmniVideoFrame {
                ImageBytes = frame.ImageBytes,
                MimeType = frame.MimeType,
                TimestampMs = frame.TimestampMs,
                FrameSeq = frame.FrameSeq > 0 ? frame.FrameSeq : Interlocked.Increment(ref nextFrameSeq),
                Width = frame.Width ?? options.TargetWidth,
                Height = frame.Height ?? options.TargetHeight,
                RequestHd = frame.RequestHd,
                HdReason = frame.HdReason
            };
            string payload = copy.SerializeInputImageBufferAppend(options.MaxImageFrameBytes);
            OmniRealtimeClient rt = RequireConnectedClient();
            return SendAndCountVideoFrameAsync(rt, payload, cancellationToken);
        }

        async Task SendAndCountVideoFrameAsync(OmniRealtimeClient rt, string payload, CancellationToken ct)
        {
            await rt.SendRawJsonAsync(payload, ct).ConfigureAwait(false);
            Interlocked.Increment(ref sentVideoFrames);
        }

        public Task ClearVideoQueueAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dropped = DrainQueue();
            foreach (var d in dropped)
                SafeInvoke(() => VideoFrameDropped?.Invoke(d));
            return Task.CompletedTask;
        }

        public async Task FlushVideoQueueAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            Task waitTask;
            lock (queueLock) {
                if (videoQueue.Count == 0 && !pumpInFlight)
                    return;
                if (queueIdleTcs == null || queueIdleTcs.Task.IsCompleted)
                    queueIdleTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                waitTask = queueIdleTcs.Task;
            }
            if (!cancellationToken.CanBeCanceled) {
                await waitTask.ConfigureAwait(false);
                return;
            }
            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancellationToken.Register(() => cancelTcs.TrySetCanceled(cancellationToken))) {
                var finished = await Task.WhenAny(waitTask, cancelTcs.Task).ConfigureAwait(false);
                await finished.ConfigureAwait(false);
            }
        }

        public Task AppendAudioAsync(byte[] pcm16Bytes, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return RequireConnectedClient().AppendAudioAsync(pcm16Bytes, cancellationToken);
        }

        public Task CommitAudioAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return RequireConnectedClient().CommitAudioAsync(cancellationToken);
        }

        public Task ClearAudioAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return RequireConnectedClient().ClearAudioAsync(cancellationToken);
        }

        public Task SendUserTextAsync(string text, CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return RequireConnectedClient().SendUserTextAsync(text, cancellationToken);
        }

        public async Task<string> CreateResponseAsync(
            OmniResponseOptions responseOptions = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            OmniRealtimeClient rt = RequireConnectedClient();
            string promptId = string.IsNullOrWhiteSpace(responseOptions?.PromptId)
                ? "prompt_" + Guid.NewGuid().ToString("N").Substring(0, 16)
                : responseOptions.PromptId.Trim();

            long epoch;
            lock (stateLock) {
                epoch = Interlocked.Increment(ref turnEpoch);
                activeTurnEpoch = epoch;
                minAcceptedEpoch = epoch;
                acceptingDeltas = true;
                bargeInActive = false;
                RecordEpochLocked(promptEpochs, promptEpochOrder, promptId, epoch);
            }

            var mergedMeta = new Dictionary<string, object>(StringComparer.Ordinal);
            if (responseOptions?.Metadata != null) {
                foreach (var kv in responseOptions.Metadata) mergedMeta[kv.Key] = kv.Value;
            }
            mergedMeta["turn_epoch"] = epoch;

            var effOpts = new OmniResponseOptions {
                PromptId = promptId,
                Instructions = responseOptions?.Instructions,
                Modalities = responseOptions?.Modalities,
                Voice = responseOptions?.Voice,
                OutputAudioFormat = responseOptions?.OutputAudioFormat,
                MaxOutputTokens = responseOptions?.MaxOutputTokens,
                Metadata = mergedMeta
            };

            return await rt.CreateResponseAsync(effOpts, cancellationToken).ConfigureAwait(false);
        }

        public async Task CancelResponseAsync(
            bool clearPendingVideoQueue = false,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            OmniRealtimeClient rt = RequireConnectedClient();

            long cancelledEpoch;
            long cancelBarrierEpoch;
            lock (stateLock) {
                cancelledEpoch = activeTurnEpoch ?? Interlocked.Read(ref turnEpoch);
                cancelBarrierEpoch = Interlocked.Increment(ref turnEpoch);
                minAcceptedEpoch = cancelBarrierEpoch;
                activeTurnEpoch = null;
                acceptingDeltas = false;
                bargeInActive = true;
            }

            if (clearPendingVideoQueue)
                await ClearVideoQueueAsync(cancellationToken).ConfigureAwait(false);

            var extra = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["cancelled_turn_epoch"] = cancelledEpoch,
                ["turn_epoch"] = cancelBarrierEpoch
            };
            await rt.CancelResponseAsync(extra, cancellationToken).ConfigureAwait(false);
        }

        public async Task CloseAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            OmniRealtimeClient rt;
            CancellationTokenSource pumpCts;
            Task pumpTask;
            lock (stateLock) {
                rt = client;
                pumpCts = videoPumpCts;
                pumpTask = videoPumpTask;
                client = null;
                videoPumpCts = null;
                videoPumpTask = null;
            }

            DrainQueue();
            if (pumpCts != null) {
                try { pumpCts.Cancel(); } catch { }
            }
            if (pumpTask != null) {
                try { await Task.WhenAny(pumpTask, Task.Delay(1500)).ConfigureAwait(false); } catch { }
            }
            if (pumpCts != null) {
                try { pumpCts.Dispose(); } catch { }
            }
            if (rt != null) {
                try { await rt.CloseAsync(cancellationToken).ConfigureAwait(false); }
                finally {
                    UnwireClientEvents(rt);
                    try { rt.Dispose(); } catch { }
                }
            }
        }

        async Task VideoPumpLoopAsync(OmniRealtimeClient rt, CancellationToken cancel)
        {
            try {
                while (!cancel.IsCancellationRequested) {
                    await videoSignal.WaitAsync(cancel).ConfigureAwait(false);
                    MiniCpmOmniVideoFrame next = null;
                    lock (queueLock) {
                        if (videoQueue.Count > 0) {
                            next = videoQueue.First.Value;
                            videoQueue.RemoveFirst();
                            pumpInFlight = true;
                        }
                    }
                    if (next == null) continue;

                    try {
                        if (rt.IsConnected) {
                            string payload = next.SerializeInputImageBufferAppend(options.MaxImageFrameBytes);
                            await SendAndCountVideoFrameAsync(rt, payload, cancel).ConfigureAwait(false);
                        }
                    } catch (OperationCanceledException) when (cancel.IsCancellationRequested) {
                        break;
                    } catch (Exception ex) {
                        SafeInvoke(() => ErrorReceived?.Invoke("video_send_error", ex.Message));
                    } finally {
                        lock (queueLock) {
                            pumpInFlight = false;
                            if (videoQueue.Count == 0)
                                queueIdleTcs?.TrySetResult(true);
                        }
                    }
                }
            } catch (OperationCanceledException) {
                // Normal shutdown.
            } catch (ObjectDisposedException) {
                // Disposed during shutdown.
            } finally {
                lock (queueLock) {
                    pumpInFlight = false;
                    queueIdleTcs?.TrySetResult(true);
                }
            }
        }

        List<MiniCpmOmniVideoFrame> DrainQueue()
        {
            var dropped = new List<MiniCpmOmniVideoFrame>();
            lock (queueLock) {
                while (videoQueue.Count > 0) {
                    dropped.Add(videoQueue.First.Value);
                    videoQueue.RemoveFirst();
                }
                if (!pumpInFlight)
                    queueIdleTcs?.TrySetResult(true);
            }
            return dropped;
        }

        void WireClientEvents(OmniRealtimeClient rt)
        {
            rt.EventReceived += OnClientEventReceived;
            rt.SessionUpdated += OnClientSessionUpdated;
            rt.SpeechStarted += OnClientSpeechStarted;
            rt.SpeechStopped += OnClientSpeechStopped;
            rt.ErrorReceived += OnClientErrorReceived;
            rt.Disconnected += OnClientDisconnected;
        }

        void UnwireClientEvents(OmniRealtimeClient rt)
        {
            rt.EventReceived -= OnClientEventReceived;
            rt.SessionUpdated -= OnClientSessionUpdated;
            rt.SpeechStarted -= OnClientSpeechStarted;
            rt.SpeechStopped -= OnClientSpeechStopped;
            rt.ErrorReceived -= OnClientErrorReceived;
            rt.Disconnected -= OnClientDisconnected;
        }

        void OnClientSessionUpdated(OmniSessionSnapshot snapshot) =>
            SafeInvoke(() => SessionUpdated?.Invoke(snapshot));

        void OnClientSpeechStarted(int? startMs, string itemId) =>
            SafeInvoke(() => SpeechStarted?.Invoke(startMs, itemId));

        void OnClientSpeechStopped(int? endMs, string itemId) =>
            SafeInvoke(() => SpeechStopped?.Invoke(endMs, itemId));

        void OnClientErrorReceived(string code, string message) =>
            SafeInvoke(() => ErrorReceived?.Invoke(code, message));

        void OnClientDisconnected(Exception ex) =>
            SafeInvoke(() => Disconnected?.Invoke(ex));

        static bool IsAssistantDeltaOrDone(string eventType)
        {
            return eventType == "response.audio.delta" ||
                   eventType == "response.output_audio.delta" ||
                   eventType == "response.audio_transcript.delta" ||
                   eventType == "response.output_audio_transcript.delta" ||
                   eventType == "response.text.delta" ||
                   eventType == "response.output_text.delta" ||
                   eventType == "response.done";
        }

        static long? TryExtractTurnEpoch(OmniRealtimeServerEvent ev)
        {
            if (ev == null || string.IsNullOrEmpty(ev.RawJson)) return null;
            object root;
            try { root = Json.Read(ev.RawJson); }
            catch { return null; }

            long? parsed = ParseEpochValue(Json.Get(root, "turn_epoch"))
                ?? ParseEpochValue(Json.Get(Json.Get(root, "metadata"), "turn_epoch"))
                ?? ParseEpochValue(Json.Get(Json.Get(root, "response"), "turn_epoch"))
                ?? ParseEpochValue(Json.Get(Json.Get(Json.Get(root, "response"), "metadata"), "turn_epoch"));
            return parsed;
        }

        static long? ParseEpochValue(object raw)
        {
            if (raw is int i && i >= 0) return i;
            if (raw is long l && l >= 0) return l;
            string s = raw as string;
            if (s != null && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) && v >= 0)
                return v;
            return null;
        }

        void OnClientEventReceived(OmniRealtimeServerEvent ev)
        {
            if (ev == null) return;
            if (!IsAssistantDeltaOrDone(ev.Type)) {
                SafeInvoke(() => EventReceived?.Invoke(ev));
                return;
            }

            long? explicitEpoch = TryExtractTurnEpoch(ev);
            bool staleByEpoch = false;
            long eventEpoch = 0;

            lock (stateLock) {
                if (ev.IsStale) {
                    SafeInvoke(() => EventReceived?.Invoke(ev));
                    return;
                }

                long barrier = minAcceptedEpoch;
                long? knownPromptEpoch = null;
                if (!string.IsNullOrEmpty(ev.PromptId) && promptEpochs.TryGetValue(ev.PromptId, out long pe))
                    knownPromptEpoch = pe;
                long? knownRespEpoch = null;
                if (!string.IsNullOrEmpty(ev.ResponseId) && responseEpochs.TryGetValue(ev.ResponseId, out long re))
                    knownRespEpoch = re;

                if (explicitEpoch.HasValue && explicitEpoch.Value < barrier) {
                    staleByEpoch = true;
                } else if (knownPromptEpoch.HasValue && knownPromptEpoch.Value < barrier) {
                    staleByEpoch = true;
                } else if (knownRespEpoch.HasValue && knownRespEpoch.Value < barrier) {
                    staleByEpoch = true;
                } else if (bargeInActive && !acceptingDeltas) {
                    // Right after barge-in, reject every delta until a fresh CreateResponseAsync() opens a new turn.
                    staleByEpoch = true;
                } else if (explicitEpoch.HasValue && activeTurnEpoch.HasValue && explicitEpoch.Value != activeTurnEpoch.Value && explicitEpoch.Value < activeTurnEpoch.Value) {
                    staleByEpoch = true;
                } else {
                    eventEpoch = explicitEpoch ?? knownPromptEpoch ?? knownRespEpoch ?? activeTurnEpoch ?? Interlocked.Read(ref turnEpoch);
                    if (!string.IsNullOrEmpty(ev.PromptId) && !knownPromptEpoch.HasValue)
                        RecordEpochLocked(promptEpochs, promptEpochOrder, ev.PromptId, eventEpoch);
                    if (!string.IsNullOrEmpty(ev.ResponseId) && !knownRespEpoch.HasValue)
                        RecordEpochLocked(responseEpochs, responseEpochOrder, ev.ResponseId, eventEpoch);
                    if (ev.Type == "response.done" && (!activeTurnEpoch.HasValue || eventEpoch == activeTurnEpoch.Value)) {
                        activeTurnEpoch = null;
                        acceptingDeltas = false;
                    }
                }

                if (staleByEpoch) {
                    ev.IsStale = true;
                    if (!string.IsNullOrEmpty(ev.ResponseId))
                        RecordEpochLocked(responseEpochs, responseEpochOrder, ev.ResponseId, Math.Max(0, barrier - 1));
                    Interlocked.Increment(ref droppedEpochStaleEvents);
                }
            }

            SafeInvoke(() => EventReceived?.Invoke(ev));
            if (staleByEpoch) return;

            if (ev.Type == "response.audio.delta" || ev.Type == "response.output_audio.delta") {
                if (ev.AudioPcmBytes != null && ev.AudioPcmBytes.Length > 0)
                    SafeInvoke(() => AudioDelta?.Invoke(ev.PromptId, eventEpoch, ev.AudioPcmBytes));
            } else if (ev.Type == "response.audio_transcript.delta" || ev.Type == "response.output_audio_transcript.delta") {
                if (!string.IsNullOrEmpty(ev.TranscriptDelta))
                    SafeInvoke(() => AudioTranscriptDelta?.Invoke(ev.PromptId, eventEpoch, ev.TranscriptDelta));
            } else if (ev.Type == "response.text.delta" || ev.Type == "response.output_text.delta") {
                if (!string.IsNullOrEmpty(ev.TextDelta))
                    SafeInvoke(() => TextDelta?.Invoke(ev.PromptId, eventEpoch, ev.TextDelta));
            } else if (ev.Type == "response.done") {
                SafeInvoke(() => ResponseDone?.Invoke(ev.ResponseId, ev.PromptId, eventEpoch, ev.ResponseStatus));
            }
        }

        static void RecordEpochLocked(Dictionary<string, long> map, Queue<string> order, string id, long epoch)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!map.ContainsKey(id)) {
                order.Enqueue(id);
                while (order.Count > MaxEpochHistory) {
                    string old = order.Dequeue();
                    map.Remove(old);
                }
            }
            map[id] = epoch;
        }

        OmniRealtimeClient RequireConnectedClient()
        {
            OmniRealtimeClient rt;
            lock (stateLock) { rt = client; }
            if (rt == null || !rt.IsConnected)
                throw new InvalidOperationException("MiniCpmOmniSessionService is not connected.");
            return rt;
        }

        void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(MiniCpmOmniSessionService));
        }

        static void SafeInvoke(Action action)
        {
            try { action(); } catch { }
        }

        public void Dispose()
        {
            OmniRealtimeClient rt;
            CancellationTokenSource pumpCts;
            lock (stateLock) {
                if (disposed) return;
                disposed = true;
                rt = client;
                pumpCts = videoPumpCts;
                client = null;
                videoPumpCts = null;
                videoPumpTask = null;
            }
            DrainQueue();
            try { pumpCts?.Cancel(); } catch { }
            if (rt != null) {
                UnwireClientEvents(rt);
                try { rt.Dispose(); } catch { }
            }
            try { pumpCts?.Dispose(); } catch { }
            try { videoSignal.Dispose(); } catch { }
        }
    }
}
