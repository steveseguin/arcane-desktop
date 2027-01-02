// Pure C# 7.3 / .NET Framework 4.8 port of h7_two_lane_p2p_win11_kit/arcane_p2p_proto.py (MIT-0).
// Track W12 / H7 v1.1: Two-Lane P2P Activation/Audio Wire Protocol & LAN PP Planner:
//   - Strict two-channel layout: arcane-ctrl + arcane-bin (ordered, reliable, transient; rejects arcane-data).
//   - arcane-bin v2 32-byte LE binary header (<HBBHHIIIHHII) with Castagnoli CRC-32C (0xE3069283 vector)
//     and strict separation from legacy 16-byte v1 draft header (<HBBIII).
//   - Sub-headers: Token Delta (4 B), Activation Tensor (24 B), Audio PCM/Opus (16 B).
//   - Chunking (48-60 KiB, strictly <= 61,440 B), 5 MiB reassembly, zero-archive buffer zeroization.
//   - BufferedAmount hysteresis gate (256 KiB low / 1 MiB high), 32-bit modular credit flow control,
//     silent path-stall monitor with SDK reconnect grace & quarantine backoff.
//   - Fail-closed arcane-cap-v1 capability validation (FT-01..FT-08).
//   - Salted HMAC-SHA256 prefix digest, BLAKE2b-8 HRW consistent hashing, sticky routing,
//     and irreversible zero-retry-after-first-token stream FSM.
//   - LAN Pipeline-Parallelism (PP) water-filling planner with Hamilton largest-remainder rounding
//     and measured_ms_per_layer speed override.
//   - Win11 helpers: pure-ASCII JSON serializer, BOM-aware reader rejecting UTF-32 before UTF-16LE,
//     cross-drive-safe path containment.
//
// Zero external dependencies, pure managed C# 7.3.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal static class H7Constants
    {
        internal const string CapSchema = "arcane-cap-v1";
        internal const int CapMaxBytes = 16384;
        internal const int CapMaxActiveModels = 16;
        internal const int CapMaxPrefixHashes = 64;
        internal const int CapMaxTtlMs = 300000;
        internal const int UsplitMinK = 4;

        internal const string CtrlChannelLabel = "arcane-ctrl";
        internal const string BinChannelLabel = "arcane-bin";
        internal const int ExpectedChannelCount = 2;

        internal const ushort ArcaneBinMagic = 0x5241; // ASCII 'A','R' on little-endian wire
        internal const byte ArcaneBinVersion = 2;
        internal const int ArcaneBinHdrLen = 32;
        internal const int ArcaneBinV1LegacyHdrLen = 16;

        internal const int ArcaneBinMinRecommendedWireMsg = 48 * 1024; // 49,152 B
        internal const int ArcaneBinMaxWireMsg = 61440; // 60 KiB hard cap (< 65,536 SCTP ceiling)
        internal const int ArcaneBinMaxPayload = ArcaneBinMaxWireMsg - ArcaneBinHdrLen; // 61,408 B
        internal const int ArcaneBinSctpSafeFloor = 65536;
        internal const int ArcaneBinSctpOverheadMargin = 64;
        internal const int ArcaneBinMinRemoteMaxMsg = 1024;
        internal const int ArcaneBinMaxChunks = 1024;
        internal const int ArcaneBinDefaultMaxReassembled = 16 * 1024 * 1024;

        internal const int ArcaneTokenSubHdrLen = 4;
        internal const int ArcanePpActSubHdrLen = 24;
        internal const int ArcaneAudioSubHdrLen = 16;

        internal const int BufferedAmountLowThreshold = 256 * 1024; // 262,144 B
        internal const int BufferedAmountHighWater = 1024 * 1024; // 1,048,576 B
        internal const int DefaultStreamWindowBytes = 256 * 1024;
        internal const int DefaultPpWindowBytes = 1024 * 1024;
        internal const double CreditGrantFraction = 0.25;

        internal const double HeartbeatIntervalMs = 500.0;
        internal const int HeartbeatMissLimit = 3;
        internal const double XbinStallFloorMs = 250.0;
        internal const double XbinStallRttMult = 4.0;
        internal const double SdkReconnectGraceMs = 1500.0;
        internal const int QuarantineFailThreshold = 3;
        internal const double QuarantineWindowMs = 60000.0;
        internal static readonly double[] QuarantineBackoffsMs = { 10000.0, 30000.0, 60000.0 };

        internal const double PpMaxSrttMs = 5.0;
        internal const double DropRebuildTargetMs = 500.0;

        internal static readonly HashSet<string> AllowedPausedReasons = new HashSet<string>(StringComparer.Ordinal) {
            "gaming", "local_priority", "thermal", "battery", "quota_exceeded"
        };

        internal static readonly HashSet<string> AllowedWeightDtypes = new HashSet<string>(StringComparer.Ordinal) {
            "fp16", "bf16", "fp32", "int8", "int4_sym",
            "q4_k", "q6_k", "q8_0", "mxfp4", "nvfp4",
            "fp8_e4m3fn", "fp8_e4m3fnuz"
        };

        internal static readonly HashSet<string>[] IncompatibleDtypeGroups = {
            new HashSet<string>(StringComparer.Ordinal) { "fp8_e4m3fn", "fp8_e4m3fnuz" },
            new HashSet<string>(StringComparer.Ordinal) { "mxfp4", "nvfp4" }
        };

        internal static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }

    // Spec-aligned alias matching W12 spec Sec. 3.1 / H8LanPpWaterfillService constants.
    internal static class H7TwoLaneConstants
    {
        internal const string CapSchema = H7Constants.CapSchema;
        internal const int CapMaxBytes = H7Constants.CapMaxBytes;
        internal const string CtrlChannelLabel = H7Constants.CtrlChannelLabel;
        internal const string BinChannelLabel = H7Constants.BinChannelLabel;
        internal const int ExpectedChannelCount = H7Constants.ExpectedChannelCount;
        internal const ushort ArcaneBinMagic = H7Constants.ArcaneBinMagic;
        internal const byte ArcaneBinVersion = H7Constants.ArcaneBinVersion;
        internal const int ArcaneBinHdrLen = H7Constants.ArcaneBinHdrLen;
        internal const int ArcaneBinV1LegacyHdrLen = H7Constants.ArcaneBinV1LegacyHdrLen;
        internal const int ArcaneBinMinRecommendedWireMsg = H7Constants.ArcaneBinMinRecommendedWireMsg;
        internal const int ArcaneBinMaxWireMsg = H7Constants.ArcaneBinMaxWireMsg;
        internal const int ArcaneBinMaxPayload = H7Constants.ArcaneBinMaxPayload;
        internal const int ArcaneBinSctpSafeFloor = H7Constants.ArcaneBinSctpSafeFloor;
        internal const int ArcaneBinSctpOverheadMargin = H7Constants.ArcaneBinSctpOverheadMargin;
        internal const int ArcaneBinMinRemoteMaxMsg = H7Constants.ArcaneBinMinRemoteMaxMsg;
        internal const int ArcaneBinMaxChunks = H7Constants.ArcaneBinMaxChunks;
        internal const int ArcaneBinDefaultMaxReassembled = H7Constants.ArcaneBinDefaultMaxReassembled;
        internal const int BufferedAmountLowThreshold = H7Constants.BufferedAmountLowThreshold;
        internal const int BufferedAmountHighWater = H7Constants.BufferedAmountHighWater;
        internal const int DefaultStreamWindowBytes = H7Constants.DefaultStreamWindowBytes;
        internal const double DropRebuildTargetMs = H7Constants.DropRebuildTargetMs;
    }

    internal static class H7Crc32C
    {
        internal const uint ReflectedPolynomial = 0x82F63B78u;

        internal static uint Compute(byte[] data, int offset, int count, uint init = 0u)
        {
            return H7TwoLaneP2pService.Crc32c(data, offset, count, init);
        }

        internal static uint Compute(byte[] data, uint init = 0u)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            return H7TwoLaneP2pService.Crc32c(data, 0, data.Length, init);
        }
    }

    internal sealed class H7DropRebuildReport
    {
        internal bool DroppedSeen { get; set; }
        internal bool BufferZeroized { get; set; }
        internal int PartialFramesBeforeDrop { get; set; }
        internal int ReplayedFramesAfterRebuild { get; set; }
        internal double RebuildMs { get; set; }
        internal bool Under500MsTarget { get; set; }
        internal long PreviousGenerationId { get; set; }
        internal long NewGenerationId { get; set; }
    }

    internal sealed class H7TransientDropSession
    {
        internal long GenerationId { get; private set; }
        internal H7ChunkReassembler Reassembler { get; }
        internal H7StallMonitor StallMonitor { get; }

        internal H7TransientDropSession(
            long initialGenerationId = 1,
            int maxReassembledBytes = H7Constants.ArcaneBinDefaultMaxReassembled)
        {
            GenerationId = initialGenerationId;
            Reassembler = new H7ChunkReassembler(maxReassembledBytes);
            StallMonitor = new H7StallMonitor();
        }

        internal H7DropRebuildReport OnTransientDropAndRebuild(
            Action closeOldLanes,
            Action openFreshTwoLanes,
            Func<double> clockMs = null)
        {
            double t0 = clockMs != null ? clockMs() : 0.0;
            System.Diagnostics.Stopwatch sw = clockMs == null ? System.Diagnostics.Stopwatch.StartNew() : null;

            long prevGen = GenerationId;
            int partialBefore = Reassembler.HasActiveBuffer ? 1 : 0;
            byte[] savedBuf = Reassembler.ActiveBufferSnapshotRef;
            bool hadZeroArchive = savedBuf != null && Reassembler.HasZeroArchiveFlag;
            Reassembler.Abort();
            bool zeroized = false;
            if (savedBuf == null) {
                zeroized = true;
            } else if (hadZeroArchive) {
                zeroized = true;
                for (int i = 0; i < savedBuf.Length; i++) {
                    if (savedBuf[i] != 0) {
                        zeroized = false;
                        break;
                    }
                }
            }

            if (closeOldLanes != null) closeOldLanes();
            if (openFreshTwoLanes != null) openFreshTwoLanes();
            GenerationId++;
            StallMonitor.OnHealthyRx();

            double elapsedMs = sw != null
                ? sw.Elapsed.TotalMilliseconds
                : Math.Max(0.0, clockMs() - t0);

            return new H7DropRebuildReport {
                DroppedSeen = true,
                BufferZeroized = zeroized,
                PartialFramesBeforeDrop = partialBefore,
                ReplayedFramesAfterRebuild = 0,
                RebuildMs = elapsedMs,
                Under500MsTarget = elapsedMs <= H7Constants.DropRebuildTargetMs,
                PreviousGenerationId = prevGen,
                NewGenerationId = GenerationId
            };
        }
    }

    internal class H7ProtocolException : Exception
    {
        internal string Code { get; }

        internal H7ProtocolException(string code, string message)
            : base(code + ": " + message)
        {
            Code = code ?? "protocol_error";
        }
    }

    internal sealed class H7PpAdmissionException : H7ProtocolException
    {
        internal H7PpAdmissionException(string code, string message)
            : base(code, message)
        {
        }
    }

    internal enum H7PrivacyMode
    {
        Tier0PinnedLan = 0,
        Tier1TrustedRoom = 1,
        Tier2USplitSwarm = 2
    }

    internal enum H7LatencyClass
    {
        LanSub1ms = 0,
        LanSub5ms = 1,
        WanLow = 2,
        WanHigh = 3,
        RelayTurn = 4
    }

    internal enum H7BinMsgType : byte
    {
        TokenDelta = 0x01,
        ActivationTensor = 0x02,
        AudioPcm = 0x03,
        CreditGrant = 0x04,
        StreamEnd = 0x05,
        StreamAbort = 0x06,
        HeartbeatProbe = 0x07,
        HeartbeatEcho = 0x08
    }

    [Flags]
    internal enum H7BinFlags : ushort
    {
        None = 0,
        FirstToken = 1 << 0,
        Chunked = 1 << 1,
        EndOfMsg = 1 << 2,
        ZeroArchive = 1 << 3,
        CrcEnabled = 1 << 4,
        Compressed = 1 << 5,
        Lookahead = 1 << 6,
        PrefillChunk = 1 << 7
    }

    internal enum H7TokenChannel : byte
    {
        Text = 0,
        Reasoning = 1,
        ToolCallDelta = 2,
        JsonEvent = 3,
        UsageOnly = 4
    }

    internal enum H7ActDtype : byte
    {
        Fp16 = 1,
        Bf16 = 2,
        Fp32 = 3,
        Int8AbsmaxPerTok = 4
    }

    internal enum H7AudioCodec : byte
    {
        PcmS16Le = 0,
        PcmF32Le = 1,
        Opus = 2
    }

    internal enum H7LinkState
    {
        Ready,
        StallSuspect,
        SdkReconnecting,
        GraceHold,
        Rebuilding,
        Quarantined
    }

    internal enum H7StreamState
    {
        Admitting,
        Dispatched,
        Prefilling,
        FirstTokenCommitted,
        Streaming,
        Completed,
        FailoverCheck,
        LocalFallback,
        ErrorPreCommit,
        Rejected429,
        HardAbort
    }

    internal sealed class H7DataChannelSpec
    {
        internal string Label { get; set; } = "";
        internal bool Ordered { get; set; } = true;
        internal int? MaxRetransmits { get; set; }
        internal bool Transient { get; set; } = true;

        internal H7DataChannelSpec()
        {
        }

        internal H7DataChannelSpec(string label, bool ordered = true, int? maxRetransmits = null, bool transient = true)
        {
            Label = label ?? "";
            Ordered = ordered;
            MaxRetransmits = maxRetransmits;
            Transient = transient;
        }
    }

    internal sealed class H7ModelCapability
    {
        internal string ModelId { get; set; } = "";
        internal string[] Aliases { get; set; } = Array.Empty<string>();
        internal string ModelSha256 { get; set; }
        internal string TokenizerSha256 { get; set; }
        internal string AdapterSha256 { get; set; }
        internal string Quant { get; set; } = "";
        internal string WeightDtypeTag { get; set; } = "";
        internal string KvDtype { get; set; } = "fp16";
        internal string QualityMode { get; set; } = "balanced";
        internal int HiddenDim { get; set; }
        internal int LayersTotal { get; set; }
        internal int LayersHostedStart { get; set; }
        internal int LayersHostedEnd { get; set; }
        internal int CtxMax { get; set; }
        internal int KvFreeSlots { get; set; }
        internal int KvFreeTokens { get; set; }
        internal double MeasuredDecodeTokS { get; set; }
        internal double MeasuredPrefillTokS { get; set; }
        internal int QueueDepth { get; set; }
        internal int InFlightTokens { get; set; }
        internal string[] WarmPrefixHashes { get; set; } = Array.Empty<string>();
        internal double ParamBillions { get; set; }
        internal bool PpEligible { get; set; } = true;
    }

    internal sealed class H7TrustInfo
    {
        internal string[] LanCidrs { get; set; } = Array.Empty<string>();
        internal string CertFingerprint { get; set; }
        internal bool SignalingEncrypted { get; set; }
        internal bool AllowRelayTurn { get; set; }
    }

    internal sealed class H7QuotaInfo
    {
        internal int MaxConcurrentReqs { get; set; } = 1;
        internal int ActiveReqs { get; set; }
        internal int MaxTokensPerMin { get; set; } = 60000;
        internal int TokensUsedLastMin { get; set; }
        internal int MaxPromptTokens { get; set; } = 32768;
        internal int DailyTokenBudgetRemaining { get; set; }
        internal string PausedReason { get; set; }
        internal int RetryAfterSec { get; set; }
    }

    internal sealed class H7SupportsInfo
    {
        internal bool BinaryLane { get; set; }
        internal int BinHeaderVersion { get; set; } = 2;
        internal int MaxMessageSize { get; set; } = H7Constants.ArcaneBinSctpSafeFloor;
        internal int SafeChunkCapBytes { get; set; } = H7Constants.ArcaneBinMaxWireMsg;
        internal bool PipelineWorker { get; set; }
        internal bool USplitLocal { get; set; }
        internal int USplitMinK { get; set; } = H7Constants.UsplitMinK;
        internal bool Int8Activations { get; set; }
        internal bool AudioStream { get; set; }
        internal string[] Endpoints { get; set; } = Array.Empty<string>();
    }

    internal sealed class H7PeerCapability
    {
        internal string Schema { get; set; } = H7Constants.CapSchema;
        internal int WireVersion { get; set; } = 2;
        internal string PeerId { get; set; } = "";
        internal string InstanceId { get; set; } = "";
        internal long Seq { get; set; }
        internal long TimestampMs { get; set; }
        internal long TtlMs { get; set; } = 45000;
        internal string Runtime { get; set; } = "";
        internal H7PrivacyMode PrivacyMode { get; set; } = H7PrivacyMode.Tier2USplitSwarm;
        internal bool ZeroArchive { get; set; }
        internal H7LatencyClass LatencyClass { get; set; } = H7LatencyClass.WanHigh;
        internal H7TrustInfo Trust { get; set; } = new H7TrustInfo();
        internal H7QuotaInfo Quota { get; set; } = new H7QuotaInfo();
        internal long HostRamFreeMb { get; set; }
        internal H7ModelCapability[] ActiveModels { get; set; } = Array.Empty<H7ModelCapability>();
        internal H7SupportsInfo Supports { get; set; } = new H7SupportsInfo();
        internal long RxMs { get; set; }
        internal double SrttMs { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();

        internal bool IsExpired(long nowMs)
        {
            return (nowMs - RxMs) >= TtlMs;
        }

        internal H7ModelCapability MatchesModel(
            string modelId,
            string modelSha256 = null,
            string adapterSha256 = null,
            string qualityMode = null,
            string weightDtypeTag = null)
        {
            if (ActiveModels == null || string.IsNullOrEmpty(modelId)) return null;
            for (int i = 0; i < ActiveModels.Length; i++) {
                H7ModelCapability m = ActiveModels[i];
                if (m == null) continue;
                bool idMatch = string.Equals(m.ModelId, modelId, StringComparison.Ordinal);
                if (!idMatch && m.Aliases != null) {
                    for (int j = 0; j < m.Aliases.Length; j++) {
                        if (string.Equals(m.Aliases[j], modelId, StringComparison.Ordinal)) {
                            idMatch = true;
                            break;
                        }
                    }
                }
                if (!idMatch) continue;
                if (modelSha256 != null && !string.Equals(m.ModelSha256, modelSha256.ToLowerInvariant(), StringComparison.Ordinal))
                    continue;
                if (adapterSha256 != null && !string.Equals(m.AdapterSha256, adapterSha256.ToLowerInvariant(), StringComparison.Ordinal))
                    continue;
                if (string.Equals(qualityMode, "lossless", StringComparison.Ordinal) &&
                    !string.Equals(m.QualityMode, "lossless", StringComparison.Ordinal))
                    continue;
                if (weightDtypeTag != null && !H7TwoLaneP2pService.CheckDtypePairCompatible(m.WeightDtypeTag, weightDtypeTag))
                    continue;
                return m;
            }
            return null;
        }
    }

    internal sealed class H7BinFrameV1Legacy
    {
        internal byte MsgType { get; set; }
        internal byte Flags { get; set; }
        internal uint ReqId { get; set; }
        internal uint StepSeq { get; set; }
        internal byte[] Payload { get; set; } = Array.Empty<byte>();
    }

    internal sealed class H7BinFrame
    {
        internal H7BinMsgType MsgType { get; set; }
        internal H7BinFlags Flags { get; set; }
        internal uint StreamId { get; set; }
        internal uint SeqNum { get; set; }
        internal uint CreditAck { get; set; }
        internal ushort ChunkIdx { get; set; }
        internal ushort ChunkTotal { get; set; }
        internal byte[] Payload { get; set; } = Array.Empty<byte>();
        internal uint Crc32c { get; set; }
        internal byte Version { get; set; } = H7Constants.ArcaneBinVersion;
        internal ushort HdrLen { get; set; } = H7Constants.ArcaneBinHdrLen;
    }

    internal sealed class H7TokenDeltaSubHdr
    {
        internal H7TokenChannel Channel { get; set; }
        internal ushort MetaLen { get; set; }
        internal byte Reserved { get; set; }

        internal H7TokenDeltaSubHdr()
        {
        }

        internal H7TokenDeltaSubHdr(H7TokenChannel channel, ushort metaLen = 0, byte reserved = 0)
        {
            Channel = channel;
            MetaLen = metaLen;
            Reserved = reserved;
        }
    }

    internal sealed class H7ActivationSubHdr
    {
        internal ushort LayerFrom { get; set; }
        internal ushort LayerTo { get; set; }
        internal ushort BatchM { get; set; }
        internal ushort HiddenDim { get; set; }
        internal uint SeqPos { get; set; }
        internal H7ActDtype ActDtype { get; set; }
        internal byte SpecK { get; set; }
        internal ushort Flags { get; set; }
        internal uint TensorBytes { get; set; }
        internal uint StepId { get; set; }
    }

    internal sealed class H7AudioSubHdr
    {
        internal uint SampleRate { get; set; }
        internal H7AudioCodec Codec { get; set; }
        internal byte Channels { get; set; }
        internal ushort FrameMs { get; set; }
        internal ulong PtsUs { get; set; }
    }

    internal sealed class H7ChunkReassembler
    {
        readonly int maxReassembledBytes;
        MemoryStream buf;
        byte[] backingBuf;
        uint streamId;
        H7BinMsgType msgType;
        int expectedIdx;
        int expectedTotal;
        bool zeroArchive;

        internal int MaxReassembledBytes => maxReassembledBytes;
        internal bool HasActiveBuffer => buf != null;
        internal bool HasZeroArchiveFlag => zeroArchive;
        internal byte[] ActiveBufferSnapshotRef => backingBuf;

        internal H7ChunkReassembler(int maxReassembledBytes = H7Constants.ArcaneBinDefaultMaxReassembled)
        {
            if (maxReassembledBytes <= 0)
                throw new H7ProtocolException("bin_bad_max_reassembled", "maxReassembledBytes must be positive.");
            this.maxReassembledBytes = maxReassembledBytes;
        }

        internal byte[] Push(H7BinFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            byte[] payload = frame.Payload ?? Array.Empty<byte>();

            if (frame.ChunkTotal == 1) {
                if (buf != null) {
                    Abort();
                    throw new H7ProtocolException("bin_interleaved_chunk", "unchunked frame arrived mid-reassembly");
                }
                if (payload.Length > maxReassembledBytes)
                    throw new H7ProtocolException("bin_reassembled_too_large", "single payload exceeds max_reassembled_bytes");
                var copy = new byte[payload.Length];
                if (payload.Length > 0) Buffer.BlockCopy(payload, 0, copy, 0, payload.Length);
                return copy;
            }

            if (buf == null) {
                if (frame.ChunkIdx != 0)
                    throw new H7ProtocolException("bin_chunk_out_of_order", "expected chunk 0, got " + frame.ChunkIdx);
                backingBuf = new byte[Math.Min(maxReassembledBytes, Math.Max(payload.Length, 4096))];
                buf = new MemoryStream(backingBuf, 0, backingBuf.Length, writable: true, publiclyVisible: true);
                buf.SetLength(0);
                streamId = frame.StreamId;
                msgType = frame.MsgType;
                expectedIdx = 0;
                expectedTotal = frame.ChunkTotal;
                zeroArchive = (frame.Flags & H7BinFlags.ZeroArchive) != 0;
            } else {
                if (frame.StreamId != streamId ||
                    frame.MsgType != msgType ||
                    frame.ChunkTotal != expectedTotal ||
                    frame.ChunkIdx != expectedIdx) {
                    Abort();
                    throw new H7ProtocolException("bin_chunk_out_of_order", "chunk metadata/order mismatch");
                }
            }

            long nextLen = buf.Length + payload.Length;
            if (nextLen > maxReassembledBytes) {
                Abort();
                throw new H7ProtocolException("bin_reassembled_too_large", "reassembled message exceeds limit");
            }

            if (nextLen > backingBuf.Length) {
                int newCap = backingBuf.Length;
                while (newCap < nextLen) {
                    long doubled = (long)newCap * 2L;
                    newCap = doubled >= maxReassembledBytes ? maxReassembledBytes : (int)doubled;
                }
                var grown = new byte[newCap];
                int curLen = (int)buf.Length;
                if (curLen > 0) Buffer.BlockCopy(backingBuf, 0, grown, 0, curLen);
                if (zeroArchive) H7TwoLaneP2pService.ZeroizeBuffer(backingBuf);
                backingBuf = grown;
                buf = new MemoryStream(backingBuf, 0, backingBuf.Length, writable: true, publiclyVisible: true);
                buf.SetLength(curLen);
                buf.Position = curLen;
            }

            if (payload.Length > 0)
                buf.Write(payload, 0, payload.Length);
            expectedIdx++;

            if (expectedIdx == expectedTotal) {
                var result = new byte[buf.Length];
                if (result.Length > 0) Buffer.BlockCopy(backingBuf, 0, result, 0, result.Length);
                Abort();
                return result;
            }
            return null;
        }

        internal void Abort()
        {
            if (backingBuf != null) {
                if (zeroArchive)
                    H7TwoLaneP2pService.ZeroizeBuffer(backingBuf);
                backingBuf = null;
            }
            if (buf != null) {
                buf.Dispose();
                buf = null;
            }
            streamId = 0;
            msgType = 0;
            expectedIdx = 0;
            expectedTotal = 0;
            zeroArchive = false;
        }
    }

    internal sealed class H7BufferedAmountGate
    {
        internal int LowThreshold { get; }
        internal int HighWater { get; }
        internal bool Paused { get; private set; }
        internal int PauseEvents { get; private set; }
        internal int ResumeEvents { get; private set; }

        internal H7BufferedAmountGate(
            int lowThreshold = H7Constants.BufferedAmountLowThreshold,
            int highWater = H7Constants.BufferedAmountHighWater)
        {
            if (lowThreshold < 0 || highWater <= lowThreshold) {
                throw new H7ProtocolException(
                    "bin_bad_backpressure_cfg",
                    string.Format(CultureInfo.InvariantCulture, "invalid thresholds low={0}, high={1}", lowThreshold, highWater));
            }
            LowThreshold = lowThreshold;
            HighWater = highWater;
        }

        internal bool Update(long bufferedAmount)
        {
            if (bufferedAmount < 0)
                throw new H7ProtocolException("bin_bad_buffered_amount", "buffered_amount must be non-negative, got " + bufferedAmount);
            if (!Paused && bufferedAmount > HighWater) {
                Paused = true;
                PauseEvents++;
            } else if (Paused && bufferedAmount <= LowThreshold) {
                Paused = false;
                ResumeEvents++;
            }
            return Paused;
        }

        internal bool CanSend(long bufferedAmount)
        {
            return !Update(bufferedAmount);
        }
    }

    internal sealed class H7CreditFlowController
    {
        internal uint WindowBytes { get; }
        internal uint BytesSent { get; set; }
        internal uint PeerCreditAck { get; set; }
        internal uint BytesConsumed { get; set; }
        internal uint LastGrantSent { get; set; }

        internal H7CreditFlowController(uint windowBytes = H7Constants.DefaultStreamWindowBytes)
        {
            if (windowBytes == 0)
                throw new ArgumentOutOfRangeException(nameof(windowBytes), "window_bytes must be positive.");
            WindowBytes = windowBytes;
        }

        internal uint InFlight()
        {
            return unchecked(BytesSent - PeerCreditAck);
        }

        internal uint WindowFree()
        {
            uint inFlight = InFlight();
            return inFlight >= WindowBytes ? 0u : (WindowBytes - inFlight);
        }

        internal bool CanSend(long payloadLen, long bufferedAmount = 0)
        {
            if (payloadLen < 0)
                throw new H7ProtocolException("bin_bad_payload_len", "payload_len must be non-negative.");
            if (bufferedAmount < 0)
                throw new H7ProtocolException("bin_bad_buffered_amount", "buffered_amount must be non-negative.");
            if (bufferedAmount > H7Constants.BufferedAmountHighWater)
                return false;
            return payloadLen <= WindowFree();
        }

        internal void OnSend(long payloadLen)
        {
            if (payloadLen < 0)
                throw new H7ProtocolException("bin_bad_payload_len", "payload_len must be non-negative.");
            uint free = WindowFree();
            if (payloadLen > free) {
                throw new H7ProtocolException(
                    "bin_credit_exceeded",
                    string.Format(CultureInfo.InvariantCulture, "attempt to send {0} B exceeds free credit window {1} B", payloadLen, free));
            }
            BytesSent = unchecked(BytesSent + (uint)payloadLen);
        }

        internal void OnPeerCreditAck(uint ackMod32)
        {
            uint delta = unchecked(ackMod32 - PeerCreditAck);
            if (delta > InFlight())
                throw new H7ProtocolException("bin_bad_credit_ack", "credit_ack exceeds bytes sent");
            PeerCreditAck = ackMod32;
        }

        internal void OnConsume(uint payloadLen)
        {
            BytesConsumed = unchecked(BytesConsumed + payloadLen);
        }

        internal bool ShouldGrantCredit()
        {
            uint ungranted = unchecked(BytesConsumed - LastGrantSent);
            return ungranted >= (uint)(WindowBytes * H7Constants.CreditGrantFraction);
        }

        internal uint MarkCreditGranted()
        {
            LastGrantSent = BytesConsumed;
            return LastGrantSent;
        }
    }

    internal sealed class H7StallMonitor
    {
        readonly List<double> rebuildTimestampsMs = new List<double>();

        internal H7LinkState State { get; set; } = H7LinkState.Ready;
        internal int MissedPings { get; set; }
        internal double? SdkReconnectDoneMs { get; private set; }
        internal double QuarantineUntilMs { get; private set; }

        internal void OnHealthyRx()
        {
            MissedPings = 0;
            SdkReconnectDoneMs = null;
            if (State == H7LinkState.StallSuspect || State == H7LinkState.GraceHold)
                State = H7LinkState.Ready;
        }

        internal void OnSdkReconnecting()
        {
            State = H7LinkState.SdkReconnecting;
        }

        internal void OnSdkReconnectComplete(double nowMs)
        {
            State = H7LinkState.GraceHold;
            SdkReconnectDoneMs = nowMs;
        }

        internal H7LinkState Tick(
            double nowMs,
            bool missedPing = false,
            bool streamActive = false,
            double xbinIdleMs = 0.0,
            double srttMs = 1.0,
            bool isLanPp = false)
        {
            if (State == H7LinkState.Quarantined) {
                if (nowMs >= QuarantineUntilMs) {
                    State = H7LinkState.Ready;
                    MissedPings = 0;
                }
                return State;
            }

            if (State == H7LinkState.SdkReconnecting)
                return State;

            if (State == H7LinkState.GraceHold) {
                if (SdkReconnectDoneMs.HasValue && (nowMs - SdkReconnectDoneMs.Value) >= H7Constants.SdkReconnectGraceMs)
                    TriggerRebuild(nowMs);
                return State;
            }

            if (missedPing) {
                MissedPings++;
                if (MissedPings >= H7Constants.HeartbeatMissLimit) {
                    TriggerRebuild(nowMs);
                    return State;
                }
                State = H7LinkState.StallSuspect;
            }

            double stallLimit = Math.Max(H7Constants.XbinStallFloorMs, H7Constants.XbinStallRttMult * Math.Max(0.0, srttMs));
            if (streamActive && xbinIdleMs > stallLimit) {
                if (isLanPp)
                    TriggerRebuild(nowMs);
                else
                    State = H7LinkState.StallSuspect;
            }
            return State;
        }

        void TriggerRebuild(double nowMs)
        {
            double cutoff = nowMs - H7Constants.QuarantineWindowMs;
            for (int i = rebuildTimestampsMs.Count - 1; i >= 0; i--) {
                if (rebuildTimestampsMs[i] < cutoff)
                    rebuildTimestampsMs.RemoveAt(i);
            }
            rebuildTimestampsMs.Add(nowMs);
            if (rebuildTimestampsMs.Count >= H7Constants.QuarantineFailThreshold) {
                int idx = Math.Min(
                    rebuildTimestampsMs.Count - H7Constants.QuarantineFailThreshold,
                    H7Constants.QuarantineBackoffsMs.Length - 1);
                QuarantineUntilMs = nowMs + H7Constants.QuarantineBackoffsMs[idx];
                State = H7LinkState.Quarantined;
            } else {
                State = H7LinkState.Rebuilding;
            }
        }
    }

    internal sealed class H7InferenceRequest
    {
        internal string ReqId { get; set; } = "";
        internal string ModelId { get; set; } = "";
        internal string SessionKey { get; set; } = "";
        internal int PromptTokens { get; set; }
        internal int EstTotalTokens { get; set; }
        internal int CtxNeeded { get; set; }
        internal string[] PrefixHashes { get; set; } = Array.Empty<string>();
        internal int BlockSizeTokens { get; set; } = 256;
        internal H7PrivacyMode RequiredPrivacyTier { get; set; } = H7PrivacyMode.Tier1TrustedRoom;
        internal bool ZeroArchive { get; set; }
        internal string RequestClass { get; set; } = "main";
        internal string ModelSha256 { get; set; }
        internal string AdapterSha256 { get; set; }
        internal string QualityMode { get; set; }
        internal string WeightDtypeTag { get; set; }
    }

    internal sealed class H7RouterDecision
    {
        internal string Action { get; set; } = "";
        internal H7StreamState State { get; set; }
        internal string PeerId { get; set; }
        internal string CancelPeerId { get; set; }
        internal bool SpliceAllowed { get; set; }
        internal string Reason { get; set; } = "";

        internal H7RouterDecision(
            string action,
            H7StreamState state,
            string peerId = null,
            string cancelPeerId = null,
            bool spliceAllowed = false,
            string reason = "")
        {
            Action = action ?? "";
            State = state;
            PeerId = peerId;
            CancelPeerId = cancelPeerId;
            SpliceAllowed = spliceAllowed;
            Reason = reason ?? "";
        }
    }

    internal sealed class H7RequestStreamFsm
    {
        readonly HashSet<string> failedPeers = new HashSet<string>(StringComparer.Ordinal);
        readonly List<byte[]> emittedChunks = new List<byte[]>();

        internal H7InferenceRequest Request { get; }
        internal int MaxAttempts { get; }
        internal bool LocalFallbackCapable { get; }
        internal H7StreamState State { get; private set; } = H7StreamState.Admitting;
        internal bool FirstTokenCommitted { get; private set; }
        internal int Attempts { get; private set; }
        internal string CurrentPeerId { get; private set; }
        internal IReadOnlyList<byte[]> EmittedChunks => emittedChunks;

        internal H7RequestStreamFsm(
            H7InferenceRequest request,
            int maxAttempts = 3,
            bool localFallbackCapable = false)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            Request = request;
            MaxAttempts = maxAttempts;
            LocalFallbackCapable = localFallbackCapable;
        }

        internal H7RouterDecision Dispatch(
            IList<H7PeerCapability> peers,
            long nowMs,
            string prevStickyPeer = null)
        {
            if (FirstTokenCommitted) {
                throw new H7ProtocolException(
                    "retry_after_first_token_forbidden",
                    "request " + Request.ReqId + " already committed first token; re-dispatch prohibited");
            }
            H7PeerCapability chosen = H7TwoLaneP2pService.SelectPeer(
                peers, Request, nowMs, failedPeers, prevStickyPeer);
            if (chosen == null) {
                if (Attempts == 0) {
                    State = H7StreamState.Rejected429;
                    return new H7RouterDecision("reject_429", State, reason: "no_eligible_peer");
                }
                if (LocalFallbackCapable) {
                    State = H7StreamState.LocalFallback;
                    return new H7RouterDecision("local_fallback", State, reason: "attempts_exhausted");
                }
                State = H7StreamState.ErrorPreCommit;
                return new H7RouterDecision("error_pre_commit", State, reason: "no_surviving_peer");
            }

            Attempts++;
            CurrentPeerId = chosen.PeerId;
            State = H7StreamState.Dispatched;
            return new H7RouterDecision("dispatch", State, peerId: chosen.PeerId);
        }

        internal H7RouterDecision OnAccept()
        {
            if (State != H7StreamState.Dispatched)
                throw new H7ProtocolException("fsm_bad_transition", "cannot accept from " + State);
            State = H7StreamState.Prefilling;
            return new H7RouterDecision("noop", State, peerId: CurrentPeerId);
        }

        internal H7RouterDecision OnProgress()
        {
            if (State != H7StreamState.Dispatched && State != H7StreamState.Prefilling)
                throw new H7ProtocolException("fsm_bad_transition", "unexpected progress in " + State);
            State = H7StreamState.Prefilling;
            return new H7RouterDecision("noop", State, peerId: CurrentPeerId, reason: "progress_uncommitted");
        }

        internal H7RouterDecision OnBinFrame(H7BinFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (frame.MsgType == H7BinMsgType.StreamEnd) {
                if (State != H7StreamState.Prefilling &&
                    State != H7StreamState.FirstTokenCommitted &&
                    State != H7StreamState.Streaming) {
                    throw new H7ProtocolException("fsm_bad_transition", "unexpected STREAM_END in " + State);
                }
                State = H7StreamState.Completed;
                return new H7RouterDecision("complete", State, peerId: CurrentPeerId);
            }

            if (frame.MsgType == H7BinMsgType.StreamAbort)
                return OnPeerFailure(Array.Empty<H7PeerCapability>(), 0, "remote_abort");

            if (frame.MsgType != H7BinMsgType.TokenDelta)
                return new H7RouterDecision("noop", State, peerId: CurrentPeerId);

            H7TokenDeltaSubHdr sub;
            byte[] body;
            H7TwoLaneP2pService.DecodeTokenSubHdr(frame.Payload, out sub, out body);
            if (sub.Channel == H7TokenChannel.UsageOnly)
                return new H7RouterDecision("noop", State, peerId: CurrentPeerId, reason: "usage_only");

            bool isCommitChannel =
                sub.Channel == H7TokenChannel.Text ||
                sub.Channel == H7TokenChannel.Reasoning ||
                sub.Channel == H7TokenChannel.ToolCallDelta;

            if (!FirstTokenCommitted && (isCommitChannel || (frame.Flags & H7BinFlags.FirstToken) != 0)) {
                FirstTokenCommitted = true;
                State = H7StreamState.FirstTokenCommitted;
            } else if (FirstTokenCommitted) {
                State = H7StreamState.Streaming;
            }

            emittedChunks.Add(body);
            return new H7RouterDecision("forward", State, peerId: CurrentPeerId);
        }

        internal H7RouterDecision OnPeerFailure(
            IList<H7PeerCapability> peers,
            long nowMs,
            string reason = "peer_drop",
            double remainingTtftBudgetMs = 10000.0)
        {
            string failedId = CurrentPeerId;
            if (FirstTokenCommitted) {
                State = H7StreamState.HardAbort;
                return new H7RouterDecision(
                    "hard_abort",
                    State,
                    cancelPeerId: failedId,
                    spliceAllowed: false,
                    reason: "post_first_token_abort:" + reason);
            }

            if (failedId != null)
                failedPeers.Add(failedId);
            CurrentPeerId = null;
            State = H7StreamState.FailoverCheck;

            if (Attempts < MaxAttempts && remainingTtftBudgetMs > 0.0) {
                H7PeerCapability nextPeer = H7TwoLaneP2pService.SelectPeer(peers, Request, nowMs, failedPeers);
                if (nextPeer != null) {
                    Attempts++;
                    CurrentPeerId = nextPeer.PeerId;
                    State = H7StreamState.Dispatched;
                    return new H7RouterDecision(
                        "retry",
                        State,
                        peerId: nextPeer.PeerId,
                        cancelPeerId: failedId,
                        spliceAllowed: false,
                        reason: "pre_first_token_failover:" + reason);
                }
            }

            if (LocalFallbackCapable) {
                State = H7StreamState.LocalFallback;
                return new H7RouterDecision("local_fallback", State, cancelPeerId: failedId, reason: reason);
            }
            State = H7StreamState.ErrorPreCommit;
            return new H7RouterDecision("error_pre_commit", State, cancelPeerId: failedId, reason: reason);
        }
    }

    internal sealed class H7PpPeer
    {
        internal string PeerId { get; set; } = "";
        internal H7PrivacyMode PrivacyMode { get; set; } = H7PrivacyMode.Tier0PinnedLan;
        internal string IceType { get; set; } = "host";
        internal double SrttMs { get; set; }
        internal double VramEffectiveGb { get; set; }
        internal double DecodeBwGbps { get; set; }
        internal double PrefillTflops { get; set; } = 100.0;
        internal string ModelSha256 { get; set; } = "";
        internal string TokenizerSha256 { get; set; } = "";
        internal string Quant { get; set; } = "";
        internal string WeightDtypeTag { get; set; } = "";
        internal int WireVersion { get; set; } = 2;
        internal bool PipelineWorker { get; set; } = true;
        internal bool HasPinnedFp { get; set; } = true;
        internal double? MeasuredMsPerLayer { get; set; }
    }

    internal sealed class H7ModelPpProfile
    {
        internal int TotalLayers { get; set; }
        internal double PerLayerWeightGb { get; set; }
        internal double PerLayerKvGbPerTok { get; set; }
        internal double EmbedGb { get; set; }
        internal double LmHeadGb { get; set; }
        internal int TargetCtxTokens { get; set; }
        internal string ModelSha256 { get; set; } = "";
        internal string TokenizerSha256 { get; set; } = "";
        internal string Quant { get; set; } = "";
        internal string WeightDtypeTag { get; set; } = "";
        internal int HiddenDim { get; set; } = 5120;
        internal double RecurrentStateGbPerSlot { get; set; }
        internal int MaxSlots { get; set; } = 1;

        internal double PerLayerTotalGb =>
            PerLayerWeightGb + (TargetCtxTokens * PerLayerKvGbPerTok) + (MaxSlots * RecurrentStateGbPerSlot);
    }

    internal sealed class H7PpStage
    {
        internal string PeerId { get; set; } = "";
        internal int LayerStart { get; set; }
        internal int LayerEnd { get; set; }
        internal int LayerCount { get; set; }
        internal bool HasEmbed { get; set; }
        internal bool HasLmHead { get; set; }
        internal double EstWeightReadGb { get; set; }
        internal double EstDecodeMs { get; set; }
    }

    internal sealed class H7PpPlan
    {
        internal H7PpStage[] Stages { get; set; } = Array.Empty<H7PpStage>();
        internal int TotalLayers { get; set; }
        internal int ActWireBytesBf16 { get; set; }
        internal int ActWireBytesInt8 { get; set; }
        internal int Prefill512Chunks60kBf16 { get; set; }
        internal int Prefill512Chunks60kInt8 { get; set; }
        internal bool UsedMeasuredSpeed { get; set; }

        internal Dictionary<string, int> CountsByPeer()
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            if (Stages != null) {
                for (int i = 0; i < Stages.Length; i++)
                    map[Stages[i].PeerId] = Stages[i].LayerCount;
            }
            return map;
        }
    }

    internal sealed class H7LayerInterval
    {
        internal int Start { get; }
        internal int End { get; }

        internal H7LayerInterval(int start, int end)
        {
            Start = start;
            End = end;
        }
    }

    internal sealed class H7TwoLaneP2pService
    {
        static readonly Regex IdRegex = new Regex(@"^[A-Za-z0-9_:-]{1,64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex Hex64Regex = new Regex(@"^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex Hex32Regex = new Regex(@"^[0-9a-fA-F]{32}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex FpRegex = new Regex(@"^sha256:[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly byte[] ZeroFourBytes = { 0, 0, 0, 0 };
        static readonly uint[] Crc32cTable = BuildCrc32cTable();

        static readonly ulong[] Blake2bIV = {
            0x6A09E667F3BCC908UL, 0xBB67AE8584CAA73BUL, 0x3C6EF372FE94F82BUL, 0xA54FF53A5F1D36F1UL,
            0x510E527FADE682D1UL, 0x9B05688C2B3E6C1FUL, 0x1F83D9ABFB41BD6BUL, 0x5BE0CD19137E2179UL
        };

        static readonly byte[] Blake2bSigma = {
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
            14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3,
            11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4,
            7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8,
            9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13,
            2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9,
            12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11,
            13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10,
            6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5,
            10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0,
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
            14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3
        };

        internal static readonly H7DataChannelSpec[] CanonicalTwoLaneChannels = {
            new H7DataChannelSpec(H7Constants.CtrlChannelLabel, ordered: true, maxRetransmits: null, transient: true),
            new H7DataChannelSpec(H7Constants.BinChannelLabel, ordered: true, maxRetransmits: null, transient: true)
        };

        // Instance entry points for facade wiring.
        internal H7PeerCapability ValidatePeerCapability(
            string json,
            string localIceType = null,
            double? localSrttMs = null,
            long rxMs = 0)
        {
            return ValidateCapability(json, localIceType, localSrttMs, rxMs);
        }

        internal H7DataChannelSpec[] CheckChannelLayout(IList<H7DataChannelSpec> channels)
        {
            return ValidateChannelLayout(channels);
        }

        internal H7PpPlan PlanPipeline(
            IList<H7PpPeer> peers,
            H7ModelPpProfile model,
            double alpha = 0.0,
            bool useMeasuredSpeed = true)
        {
            return PlanLanPipeline(peers, model, alpha, useMeasuredSpeed);
        }

        internal H7PeerCapability ChoosePeer(
            IList<H7PeerCapability> peers,
            H7InferenceRequest req,
            long nowMs,
            ISet<string> excludePeerIds = null,
            string prevStickyPeer = null)
        {
            return SelectPeer(peers, req, nowMs, excludePeerIds, prevStickyPeer);
        }

        // ---------------------------------------------------------------------
        // Castagnoli CRC-32C (RFC 3720: "123456789" -> 0xE3069283) & Zeroization
        // ---------------------------------------------------------------------

        static uint[] BuildCrc32cTable()
        {
            const uint poly = 0x82F63B78u;
            var table = new uint[256];
            for (uint i = 0; i < 256; i++) {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++) {
                    if ((crc & 1u) != 0)
                        crc = (crc >> 1) ^ poly;
                    else
                        crc >>= 1;
                }
                table[i] = crc;
            }
            return table;
        }

        internal static uint Crc32c(byte[] data, int offset = 0, int count = -1, uint init = 0u)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            int len = count < 0 ? data.Length - offset : count;
            if (offset < 0 || len < 0 || offset + len > data.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));

            uint crc = ~init;
            int end = offset + len;
            for (int i = offset; i < end; i++)
                crc = Crc32cTable[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            return ~crc;
        }

        internal static void ZeroizeBuffer(byte[] buffer)
        {
            if (buffer == null) return;
            Array.Clear(buffer, 0, buffer.Length);
            System.Threading.Thread.MemoryBarrier();
        }

        // ---------------------------------------------------------------------
        // Little-endian wire packing helpers
        // ---------------------------------------------------------------------

        static void PutU16Le(byte[] dst, int off, ushort v)
        {
            dst[off] = (byte)(v & 0xFF);
            dst[off + 1] = (byte)((v >> 8) & 0xFF);
        }

        static void PutU32Le(byte[] dst, int off, uint v)
        {
            dst[off] = (byte)(v & 0xFF);
            dst[off + 1] = (byte)((v >> 8) & 0xFF);
            dst[off + 2] = (byte)((v >> 16) & 0xFF);
            dst[off + 3] = (byte)((v >> 24) & 0xFF);
        }

        static void PutU64Le(byte[] dst, int off, ulong v)
        {
            PutU32Le(dst, off, (uint)(v & 0xFFFFFFFFUL));
            PutU32Le(dst, off + 4, (uint)(v >> 32));
        }

        static ushort GetU16Le(byte[] src, int off)
        {
            return (ushort)(src[off] | (src[off + 1] << 8));
        }

        static uint GetU32Le(byte[] src, int off)
        {
            return (uint)(src[off] | (src[off + 1] << 8) | (src[off + 2] << 16) | (src[off + 3] << 24));
        }

        static ulong GetU64Le(byte[] src, int off)
        {
            return (ulong)GetU32Le(src, off) | ((ulong)GetU32Le(src, off + 4) << 32);
        }

        static void PutU64Be(byte[] dst, int off, ulong v)
        {
            for (int i = 7; i >= 0; i--) {
                dst[off + i] = (byte)(v & 0xFFUL);
                v >>= 8;
            }
        }

        static ulong GetU64Be(byte[] src, int off)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++)
                v = (v << 8) | src[off + i];
            return v;
        }

        // ---------------------------------------------------------------------
        // Win11 JSON / BOM / Path Helpers
        // ---------------------------------------------------------------------

        internal static string DumpsJsonAscii(object obj)
        {
            ValidateFiniteNumbersRecursive(obj, 0);
            string raw = Json.Write(obj);
            var sb = new StringBuilder(raw.Length + 16);
            for (int i = 0; i < raw.Length; i++) {
                char c = raw[i];
                if (c < 0x80) {
                    sb.Append(c);
                } else {
                    sb.Append("\\u");
                    sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        }

        static void ValidateFiniteNumbersRecursive(object obj, int depth)
        {
            if (obj == null || depth > 48) return;
            if (obj is double d) {
                if (!H7Constants.IsFinite(d))
                    throw new ArgumentException("Out of range float values are not JSON compliant.");
                return;
            }
            if (obj is float f) {
                if (float.IsNaN(f) || float.IsInfinity(f))
                    throw new ArgumentException("Out of range float values are not JSON compliant.");
                return;
            }
            var dict = obj as System.Collections.IDictionary;
            if (dict != null) {
                foreach (System.Collections.DictionaryEntry de in dict)
                    ValidateFiniteNumbersRecursive(de.Value, depth + 1);
                return;
            }
            if (obj is string) return;
            var enumerable = obj as System.Collections.IEnumerable;
            if (enumerable != null) {
                foreach (object item in enumerable)
                    ValidateFiniteNumbersRecursive(item, depth + 1);
            }
        }

        internal static string DecodeTextBomAware(byte[] raw, int maxBytes = 1048576)
        {
            if (raw == null) throw new ArgumentNullException(nameof(raw));
            if (maxBytes <= 0)
                throw new H7ProtocolException("io_bad_max_bytes", "maxBytes must be positive.");
            if (raw.Length > maxBytes)
                throw new H7ProtocolException("io_file_too_large", "file exceeds max_bytes=" + maxBytes);

            // Reject UTF-32 BEFORE checking UTF-16LE (FF FE 00 00 shares leading FF FE with UTF-16LE).
            if (raw.Length >= 4 && raw[0] == 0xFF && raw[1] == 0xFE && raw[2] == 0x00 && raw[3] == 0x00)
                throw new H7ProtocolException("io_unsupported_utf32", "UTF-32 input files are rejected; save as UTF-8 or UTF-16");
            if (raw.Length >= 4 && raw[0] == 0x00 && raw[1] == 0x00 && raw[2] == 0xFE && raw[3] == 0xFF)
                throw new H7ProtocolException("io_unsupported_utf32", "UTF-32 input files are rejected; save as UTF-8 or UTF-16");

            try {
                if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                    return new UTF8Encoding(false, true).GetString(raw, 3, raw.Length - 3);
                if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE) {
                    int bodyLen = raw.Length - 2;
                    if ((bodyLen % 2) != 0)
                        throw new H7ProtocolException("io_invalid_encoding", "UTF-16LE payload has odd byte count");
                    return new UnicodeEncoding(false, false, true).GetString(raw, 2, bodyLen);
                }
                if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF) {
                    int bodyLen = raw.Length - 2;
                    if ((bodyLen % 2) != 0)
                        throw new H7ProtocolException("io_invalid_encoding", "UTF-16BE payload has odd byte count");
                    return new UnicodeEncoding(true, false, true).GetString(raw, 2, bodyLen);
                }
                return new UTF8Encoding(false, true).GetString(raw, 0, raw.Length);
            } catch (DecoderFallbackException ex) {
                throw new H7ProtocolException("io_invalid_encoding", ex.Message);
            }
        }

        internal static string ReadTextBomAware(string path, int maxBytes = 1048576)
        {
            if (string.IsNullOrEmpty(path))
                throw new H7ProtocolException("io_bad_path", "path must not be empty.");
            if (maxBytes <= 0)
                throw new H7ProtocolException("io_bad_max_bytes", "maxBytes must be positive.");
            byte[] raw;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var ms = new MemoryStream()) {
                long toRead = (long)maxBytes + 1L;
                var chunk = new byte[(int)Math.Min(toRead, 8192L)];
                long total = 0L;
                while (total < toRead) {
                    int want = (int)Math.Min((long)chunk.Length, toRead - total);
                    int n = fs.Read(chunk, 0, want);
                    if (n <= 0) break;
                    ms.Write(chunk, 0, n);
                    total += n;
                }
                raw = ms.ToArray();
            }
            return DecodeTextBomAware(raw, maxBytes);
        }

        internal static bool IsPathWithin(string root, string candidate)
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(candidate))
                return false;
            try {
                string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string candFull = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(rootFull, candFull, StringComparison.OrdinalIgnoreCase))
                    return true;
                string rootPrefix = rootFull + Path.DirectorySeparatorChar;
                return candFull.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
            } catch (Exception) {
                return false;
            }
        }

        // ---------------------------------------------------------------------
        // Channel Layout, Dtypes, U-split, Latency
        // ---------------------------------------------------------------------

        internal static H7DataChannelSpec[] ValidateChannelLayout(IList<H7DataChannelSpec> channels)
        {
            if (channels == null || channels.Count != H7Constants.ExpectedChannelCount) {
                int count = channels == null ? 0 : channels.Count;
                throw new H7ProtocolException(
                    "dc_bad_channel_count",
                    "expected strictly " + H7Constants.ExpectedChannelCount + " DataChannels, got " + count);
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var outArr = new H7DataChannelSpec[channels.Count];
            for (int i = 0; i < channels.Count; i++) {
                H7DataChannelSpec ch = channels[i];
                if (ch == null)
                    throw new H7ProtocolException("dc_unexpected_label", "DataChannel entry must not be null");
                if (!string.Equals(ch.Label, H7Constants.CtrlChannelLabel, StringComparison.Ordinal) &&
                    !string.Equals(ch.Label, H7Constants.BinChannelLabel, StringComparison.Ordinal)) {
                    throw new H7ProtocolException("dc_unexpected_label", "unexpected DataChannel label '" + ch.Label + "'");
                }
                if (!seen.Add(ch.Label))
                    throw new H7ProtocolException("dc_duplicate_label", "duplicate DataChannel label '" + ch.Label + "'");
                if (!ch.Ordered)
                    throw new H7ProtocolException("dc_must_be_ordered", "channel '" + ch.Label + "' must use ordered=True");
                if (ch.MaxRetransmits.HasValue)
                    throw new H7ProtocolException("dc_must_be_reliable", "channel '" + ch.Label + "' must keep max_retransmits=None");
                if (!ch.Transient)
                    throw new H7ProtocolException("dc_must_be_transient", "channel '" + ch.Label + "' must be transient (no replay outbox)");
                outArr[i] = ch;
            }
            return outArr;
        }

        internal static bool CheckDtypePairCompatible(string tagA, string tagB)
        {
            if (string.IsNullOrEmpty(tagA) || string.IsNullOrEmpty(tagB)) return false;
            if (!H7Constants.AllowedWeightDtypes.Contains(tagA) || !H7Constants.AllowedWeightDtypes.Contains(tagB))
                return false;
            for (int i = 0; i < H7Constants.IncompatibleDtypeGroups.Length; i++) {
                var grp = H7Constants.IncompatibleDtypeGroups[i];
                if (grp.Contains(tagA) && grp.Contains(tagB) && !string.Equals(tagA, tagB, StringComparison.Ordinal))
                    return false;
            }
            return string.Equals(tagA, tagB, StringComparison.Ordinal);
        }

        internal static int ValidateUsplitK(int k)
        {
            if (k < H7Constants.UsplitMinK) {
                throw new H7ProtocolException(
                    "usplit_k_too_small",
                    "Tier-2 U-split requires k >= " + H7Constants.UsplitMinK + "; got " + k + " (k=2 leaks ~59% of tokens)");
            }
            return k;
        }

        internal static string ToWire(H7PrivacyMode mode)
        {
            switch (mode) {
                case H7PrivacyMode.Tier0PinnedLan: return "tier0_pinned_lan";
                case H7PrivacyMode.Tier1TrustedRoom: return "tier1_trusted_room";
                default: return "tier2_usplit_swarm";
            }
        }

        internal static bool TryParsePrivacyMode(string raw, out H7PrivacyMode mode)
        {
            if (raw == "tier0_pinned_lan") { mode = H7PrivacyMode.Tier0PinnedLan; return true; }
            if (raw == "tier1_trusted_room") { mode = H7PrivacyMode.Tier1TrustedRoom; return true; }
            if (raw == "tier2_usplit_swarm") { mode = H7PrivacyMode.Tier2USplitSwarm; return true; }
            mode = H7PrivacyMode.Tier2USplitSwarm;
            return false;
        }

        internal static string ToWire(H7LatencyClass lc)
        {
            switch (lc) {
                case H7LatencyClass.LanSub1ms: return "lan_sub1ms";
                case H7LatencyClass.LanSub5ms: return "lan_sub5ms";
                case H7LatencyClass.WanLow: return "wan_low";
                case H7LatencyClass.WanHigh: return "wan_high";
                default: return "relay_turn";
            }
        }

        internal static bool TryParseLatencyClass(string raw, out H7LatencyClass lc)
        {
            if (raw == "lan_sub1ms") { lc = H7LatencyClass.LanSub1ms; return true; }
            if (raw == "lan_sub5ms") { lc = H7LatencyClass.LanSub5ms; return true; }
            if (raw == "wan_low") { lc = H7LatencyClass.WanLow; return true; }
            if (raw == "wan_high") { lc = H7LatencyClass.WanHigh; return true; }
            if (raw == "relay_turn") { lc = H7LatencyClass.RelayTurn; return true; }
            lc = H7LatencyClass.WanHigh;
            return false;
        }

        internal static H7LatencyClass DeriveLatencyClass(string iceType, double srttMs, string selfDeclared = null)
        {
            H7LatencyClass measured;
            if (!H7Constants.IsFinite(srttMs) || srttMs < 0.0)
                measured = H7LatencyClass.WanHigh;
            else if (string.Equals(iceType, "relay", StringComparison.Ordinal))
                measured = H7LatencyClass.RelayTurn;
            else if (string.Equals(iceType, "host", StringComparison.Ordinal) && srttMs < 1.0)
                measured = H7LatencyClass.LanSub1ms;
            else if ((string.Equals(iceType, "host", StringComparison.Ordinal) || string.Equals(iceType, "srflx", StringComparison.Ordinal)) && srttMs < 5.0)
                measured = H7LatencyClass.LanSub5ms;
            else if ((string.Equals(iceType, "host", StringComparison.Ordinal) || string.Equals(iceType, "srflx", StringComparison.Ordinal) || string.Equals(iceType, "prflx", StringComparison.Ordinal)) && srttMs < 40.0)
                measured = H7LatencyClass.WanLow;
            else
                measured = H7LatencyClass.WanHigh;

            if (selfDeclared != null) {
                H7LatencyClass declared;
                if (TryParseLatencyClass(selfDeclared, out declared) && (int)declared > (int)measured)
                    return declared;
            }
            return measured;
        }

        // ---------------------------------------------------------------------
        // arcane-cap-v1 Capability Validation (FT-01)
        // ---------------------------------------------------------------------

        static bool TryAsStrictInt(object val, out long result)
        {
            if (val is int i) { result = i; return true; }
            if (val is long l) { result = l; return true; }
            if (val is short s) { result = s; return true; }
            if (val is byte b) { result = b; return true; }
            if (val is sbyte sb) { result = sb; return true; }
            if (val is ushort us) { result = us; return true; }
            if (val is uint ui) { result = ui; return true; }
            if (val is ulong ul && ul <= long.MaxValue) { result = (long)ul; return true; }
            result = 0;
            return false;
        }

        static bool TryAsStrictNum(object val, out double result)
        {
            if (val is bool || val == null) { result = 0; return false; }
            long iv;
            if (TryAsStrictInt(val, out iv)) { result = iv; return true; }
            if (val is double d && H7Constants.IsFinite(d)) { result = d; return true; }
            if (val is float f && !float.IsNaN(f) && !float.IsInfinity(f)) { result = f; return true; }
            if (val is decimal dec) {
                double dd = (double)dec;
                if (H7Constants.IsFinite(dd)) { result = dd; return true; }
            }
            result = 0;
            return false;
        }

        static object DictGet(IDictionary<string, object> dict, string key)
        {
            object val;
            return dict != null && dict.TryGetValue(key, out val) ? val : null;
        }

        static int ReadNonNegInt(IDictionary<string, object> dict, string key, int defaultValue)
        {
            object raw = DictGet(dict, key);
            long v;
            if (TryAsStrictInt(raw, out v) && v >= 0 && v <= int.MaxValue)
                return (int)v;
            return defaultValue;
        }

        static long ReadNonNegLong(IDictionary<string, object> dict, string key, long defaultValue)
        {
            object raw = DictGet(dict, key);
            long v;
            if (TryAsStrictInt(raw, out v) && v >= 0)
                return v;
            return defaultValue;
        }

        static bool IsValidCidr(string cidr)
        {
            if (string.IsNullOrEmpty(cidr)) return false;
            int slash = cidr.IndexOf('/');
            string ipPart = slash >= 0 ? cidr.Substring(0, slash) : cidr;
            IPAddress ip;
            if (!IPAddress.TryParse(ipPart, out ip)) return false;
            if (ip.AddressFamily != AddressFamily.InterNetwork && ip.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            if (slash < 0) return true;
            string prefixStr = cidr.Substring(slash + 1);
            int prefix;
            if (!int.TryParse(prefixStr, NumberStyles.None, CultureInfo.InvariantCulture, out prefix))
                return false;
            int maxBits = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            return prefix >= 0 && prefix <= maxBits;
        }

        internal static H7PeerCapability LoadCapabilityFile(
            string path,
            string localIceType = null,
            double? localSrttMs = null,
            long rxMs = 0)
        {
            string text = ReadTextBomAware(path, (H7Constants.CapMaxBytes * 2) + 4);
            return ValidateCapability(text, localIceType, localSrttMs, rxMs);
        }

        internal static H7PeerCapability ValidateCapability(
            byte[] raw,
            string localIceType = null,
            double? localSrttMs = null,
            long rxMs = 0)
        {
            if (raw == null) throw new H7ProtocolException("cap_invalid_type", "capability bytes must not be null");
            if (raw.Length > H7Constants.CapMaxBytes)
                throw new H7ProtocolException("cap_oversized", "capability packet " + raw.Length + " > " + H7Constants.CapMaxBytes + " B");
            string text;
            try {
                text = new UTF8Encoding(false, true).GetString(raw);
            } catch (DecoderFallbackException ex) {
                throw new H7ProtocolException("cap_invalid_json", ex.Message);
            }
            return ParseAndValidateCapabilityText(text, localIceType, localSrttMs, rxMs, sizeAlreadyChecked: true);
        }

        internal static H7PeerCapability ValidateCapability(
            string json,
            string localIceType = null,
            double? localSrttMs = null,
            long rxMs = 0)
        {
            if (json == null) throw new H7ProtocolException("cap_invalid_type", "capability JSON must not be null");
            int byteCount = Encoding.UTF8.GetByteCount(json);
            if (byteCount > H7Constants.CapMaxBytes)
                throw new H7ProtocolException("cap_oversized", "capability packet " + byteCount + " > " + H7Constants.CapMaxBytes + " B");
            return ParseAndValidateCapabilityText(json, localIceType, localSrttMs, rxMs, sizeAlreadyChecked: true);
        }

        static H7PeerCapability ParseAndValidateCapabilityText(
            string json,
            string localIceType,
            double? localSrttMs,
            long rxMs,
            bool sizeAlreadyChecked)
        {
            if (!sizeAlreadyChecked && Encoding.UTF8.GetByteCount(json) > H7Constants.CapMaxBytes)
                throw new H7ProtocolException("cap_oversized", "capability packet exceeds " + H7Constants.CapMaxBytes + " B");
            if (ArcaneP2PBridgeClient.HasInvalidBareJsonToken(json))
                throw new H7ProtocolException("cap_invalid_json", "invalid bare JSON token (NaN/Infinity)");
            object parsed;
            try {
                parsed = Json.Read(json);
            } catch (Exception ex) {
                throw new H7ProtocolException("cap_invalid_json", ex.Message);
            }
            var dict = parsed as IDictionary<string, object>;
            if (dict == null)
                throw new H7ProtocolException("cap_not_object", "capability root must be a JSON object");
            return ValidateCapabilityObject(dict, localIceType, localSrttMs, rxMs, skipSizeCheck: true);
        }

        internal static H7PeerCapability ValidateCapability(
            IDictionary<string, object> obj,
            string localIceType = null,
            double? localSrttMs = null,
            long rxMs = 0)
        {
            return ValidateCapabilityObject(obj, localIceType, localSrttMs, rxMs, skipSizeCheck: false);
        }

        static H7PeerCapability ValidateCapabilityObject(
            IDictionary<string, object> obj,
            string localIceType,
            double? localSrttMs,
            long rxMs,
            bool skipSizeCheck)
        {
            if (obj == null)
                throw new H7ProtocolException("cap_not_object", "capability root must be a JSON object");

            if (!skipSizeCheck) {
                string encoded;
                try {
                    encoded = DumpsJsonAscii(obj);
                } catch (Exception ex) {
                    throw new H7ProtocolException("cap_invalid_json", ex.Message);
                }
                int len = Encoding.UTF8.GetByteCount(encoded);
                if (len > H7Constants.CapMaxBytes)
                    throw new H7ProtocolException("cap_oversized", "capability packet " + len + " > " + H7Constants.CapMaxBytes + " B");
            }

            var warnings = new List<string>();

            string schema = DictGet(obj, "schema") as string;
            if (!string.Equals(schema, H7Constants.CapSchema, StringComparison.Ordinal))
                throw new H7ProtocolException("cap_bad_schema", "expected '" + H7Constants.CapSchema + "', got '" + (schema ?? "<null>") + "'");

            long wireVersion;
            if (!TryAsStrictInt(DictGet(obj, "wireVersion"), out wireVersion) || (wireVersion != 1 && wireVersion != 2))
                throw new H7ProtocolException("cap_bad_wire_version", "wireVersion must be 1 or 2");

            string peerId = DictGet(obj, "peerId") as string;
            string instanceId = DictGet(obj, "instanceId") as string;
            if (peerId == null || !IdRegex.IsMatch(peerId))
                throw new H7ProtocolException("cap_bad_peer_id", "invalid peerId");
            if (instanceId == null || !IdRegex.IsMatch(instanceId))
                throw new H7ProtocolException("cap_bad_instance_id", "invalid instanceId");

            object seqObj = obj.ContainsKey("seq") ? obj["seq"] : 0;
            object tsObj = obj.ContainsKey("timestampMs") ? obj["timestampMs"] : 0;
            object ttlObj = obj.ContainsKey("ttlMs") ? obj["ttlMs"] : 45000;
            long seq, tsMs, ttlMs;
            if (!TryAsStrictInt(seqObj, out seq) || seq < 0)
                throw new H7ProtocolException("cap_bad_seq", "invalid seq");
            if (!TryAsStrictInt(tsObj, out tsMs) || tsMs < 0)
                throw new H7ProtocolException("cap_bad_timestamp", "invalid timestampMs");
            if (!TryAsStrictInt(ttlObj, out ttlMs) || ttlMs <= 0 || ttlMs > H7Constants.CapMaxTtlMs)
                throw new H7ProtocolException("cap_bad_ttl", "invalid ttlMs");

            object runtimeObj = obj.ContainsKey("runtime") ? obj["runtime"] : "";
            string runtime = runtimeObj as string;
            if (runtime == null || runtime.Length > 64)
                throw new H7ProtocolException("cap_bad_runtime", "runtime must be string <= 64 chars");

            // Unknown privacyMode degrades to lowest trust (tier2_usplit_swarm)
            string rawPrivacy = DictGet(obj, "privacyMode") as string;
            H7PrivacyMode privacyMode;
            if (!TryParsePrivacyMode(rawPrivacy, out privacyMode)) {
                privacyMode = H7PrivacyMode.Tier2USplitSwarm;
                warnings.Add("unknown_privacy_mode_downgraded:" + (rawPrivacy ?? "<null>"));
            }

            // Missing or non-bool zeroArchive fails closed to false
            object rawZa = DictGet(obj, "zeroArchive");
            bool zeroArchive;
            if (rawZa is bool bZa) {
                zeroArchive = bZa;
            } else {
                zeroArchive = false;
                warnings.Add("zero_archive_missing_or_nonbool_forced_false");
            }

            // Latency class: local measurement overrides self-declaration (downgrade-only)
            string rawLat = DictGet(obj, "latencyClass") as string;
            H7LatencyClass latencyClass;
            if (localIceType != null && localSrttMs.HasValue) {
                latencyClass = DeriveLatencyClass(localIceType, localSrttMs.Value, rawLat);
                if (rawLat != null) {
                    H7LatencyClass declared;
                    if (TryParseLatencyClass(rawLat, out declared)) {
                        if ((int)declared < (int)latencyClass)
                            warnings.Add("latency_class_spoof_overridden:" + rawLat + "->" + ToWire(latencyClass));
                    } else {
                        warnings.Add("latency_class_unknown:" + rawLat);
                    }
                }
            } else {
                if (!TryParseLatencyClass(rawLat, out latencyClass)) {
                    latencyClass = H7LatencyClass.WanHigh;
                    warnings.Add("latency_class_unknown_forced_wan_high:" + (rawLat ?? "<null>"));
                }
            }

            // Trust
            var trustRaw = DictGet(obj, "trust") as IDictionary<string, object>;
            var lanCidrs = new List<string>();
            if (trustRaw != null) {
                var cidrsObj = DictGet(trustRaw, "lanCidrs") as object[];
                if (cidrsObj != null) {
                    int lim = Math.Min(cidrsObj.Length, 16);
                    for (int i = 0; i < lim; i++) {
                        string c = cidrsObj[i] as string;
                        if (c == null) continue;
                        if (IsValidCidr(c))
                            lanCidrs.Add(c);
                        else
                            warnings.Add("invalid_cidr_dropped:" + c);
                    }
                }
            }
            string rawFp = trustRaw != null ? DictGet(trustRaw, "certFingerprint") as string : null;
            string certFp = (rawFp != null && FpRegex.IsMatch(rawFp)) ? rawFp : null;
            if (privacyMode == H7PrivacyMode.Tier0PinnedLan && certFp == null) {
                privacyMode = H7PrivacyMode.Tier1TrustedRoom;
                warnings.Add("tier0_missing_cert_fp_downgraded_to_tier1");
            }
            var trust = new H7TrustInfo {
                LanCidrs = lanCidrs.ToArray(),
                CertFingerprint = certFp,
                SignalingEncrypted = trustRaw != null && Equals(DictGet(trustRaw, "signalingEncrypted"), true),
                AllowRelayTurn = trustRaw != null && Equals(DictGet(trustRaw, "allowRelayTurn"), true)
            };

            // Quota
            var qRaw = DictGet(obj, "quota") as IDictionary<string, object>;
            object pausedObj = qRaw != null ? DictGet(qRaw, "pausedReason") : null;
            string pausedReason;
            if (pausedObj == null) {
                pausedReason = null;
            } else if (pausedObj is string ps && H7Constants.AllowedPausedReasons.Contains(ps)) {
                pausedReason = ps;
            } else {
                pausedReason = "unknown_paused";
                warnings.Add("unknown_paused_reason_fail_closed:" + pausedObj);
            }
            var quota = new H7QuotaInfo {
                MaxConcurrentReqs = ReadNonNegInt(qRaw, "maxConcurrentReqs", 1),
                ActiveReqs = ReadNonNegInt(qRaw, "activeReqs", 0),
                MaxTokensPerMin = ReadNonNegInt(qRaw, "maxTokensPerMin", 60000),
                TokensUsedLastMin = ReadNonNegInt(qRaw, "tokensUsedLastMin", 0),
                MaxPromptTokens = ReadNonNegInt(qRaw, "maxPromptTokens", 32768),
                DailyTokenBudgetRemaining = ReadNonNegInt(qRaw, "dailyTokenBudgetRemaining", 0),
                PausedReason = pausedReason,
                RetryAfterSec = ReadNonNegInt(qRaw, "retryAfterSec", 0)
            };

            // Active models (max 16)
            object modelsField = obj.ContainsKey("activeModels") ? obj["activeModels"] : Array.Empty<object>();
            var modelsArr = modelsField as object[];
            if (modelsArr == null) {
                var modelsList = modelsField as System.Collections.IList;
                if (modelsList == null)
                    throw new H7ProtocolException("cap_bad_models", "activeModels must be a list");
                modelsArr = new object[modelsList.Count];
                modelsList.CopyTo(modelsArr, 0);
            }
            int modelsLen = modelsArr.Length;
            if (modelsLen > H7Constants.CapMaxActiveModels) {
                warnings.Add("active_models_truncated:" + modelsLen + "->" + H7Constants.CapMaxActiveModels);
                modelsLen = H7Constants.CapMaxActiveModels;
            }
            var parsedModels = new List<H7ModelCapability>(modelsLen);
            for (int i = 0; i < modelsLen; i++) {
                var entry = modelsArr[i] as IDictionary<string, object>;
                if (entry == null)
                    throw new H7ProtocolException("cap_bad_model_entry", "each activeModels element must be an object");
                string mid = DictGet(entry, "id") as string;
                if (string.IsNullOrEmpty(mid) || mid.Length > 128)
                    throw new H7ProtocolException("cap_bad_model_id", "invalid model id");
                string dtypeTag = DictGet(entry, "weightDtypeTag") as string;
                if (dtypeTag == null || !H7Constants.AllowedWeightDtypes.Contains(dtypeTag))
                    throw new H7ProtocolException("cap_unsupported_dtype", "unknown or unsupported weightDtypeTag '" + (dtypeTag ?? "<null>") + "' for model '" + mid + "'");

                bool ppOk = true;
                string mSha = DictGet(entry, "modelSha256") as string;
                string mShaNorm = null;
                if (mSha != null && Hex64Regex.IsMatch(mSha)) {
                    mShaNorm = mSha.ToLowerInvariant();
                } else {
                    ppOk = false;
                    warnings.Add("model_missing_sha256_pp_disabled:" + mid);
                }

                string tokSha = DictGet(entry, "tokenizerSha256") as string;
                string tokShaNorm = (tokSha != null && Hex64Regex.IsMatch(tokSha)) ? tokSha.ToLowerInvariant() : null;
                string adpSha = DictGet(entry, "adapterSha256") as string;
                string adpShaNorm = (adpSha != null && Hex64Regex.IsMatch(adpSha)) ? adpSha.ToLowerInvariant() : null;

                var prefixList = new List<string>();
                var rawPrefixes = DictGet(entry, "warmPrefixHashes") as object[];
                if (rawPrefixes != null) {
                    if (rawPrefixes.Length > H7Constants.CapMaxPrefixHashes)
                        warnings.Add("prefix_hashes_truncated:" + rawPrefixes.Length + "->" + H7Constants.CapMaxPrefixHashes);
                    int pLim = Math.Min(rawPrefixes.Length, H7Constants.CapMaxPrefixHashes);
                    for (int j = 0; j < pLim; j++) {
                        string h = rawPrefixes[j] as string;
                        if (h != null && Hex32Regex.IsMatch(h))
                            prefixList.Add(h.ToLowerInvariant());
                    }
                }

                var aliasList = new List<string>();
                var rawAliases = DictGet(entry, "aliases") as object[];
                if (rawAliases != null) {
                    int aLim = Math.Min(rawAliases.Length, 16);
                    for (int j = 0; j < aLim; j++) {
                        string a = rawAliases[j] as string;
                        if (a != null && a.Length <= 128)
                            aliasList.Add(a);
                    }
                }

                int hostedStart = 0;
                int hostedEnd = 0;
                var hostedArr = DictGet(entry, "layersHosted") as object[];
                if (entry.ContainsKey("layersHosted")) {
                    long h0, h1;
                    if (hostedArr != null && hostedArr.Length == 2 &&
                        TryAsStrictInt(hostedArr[0], out h0) && TryAsStrictInt(hostedArr[1], out h1) &&
                        h0 >= 0 && h0 <= h1 && h1 <= int.MaxValue) {
                        hostedStart = (int)h0;
                        hostedEnd = (int)h1;
                    } else {
                        ppOk = false;
                    }
                }

                double decodeTps, prefillTps, paramB;
                bool hasDecode = TryAsStrictNum(DictGet(entry, "measuredDecodeTokS"), out decodeTps) && decodeTps >= 0.0;
                bool hasPrefill = TryAsStrictNum(DictGet(entry, "measuredPrefillTokS"), out prefillTps) && prefillTps >= 0.0;
                bool hasParamB = TryAsStrictNum(DictGet(entry, "paramBillions"), out paramB) && paramB >= 0.0;

                string quantStr = Convert.ToString(DictGet(entry, "quant") ?? "", CultureInfo.InvariantCulture);
                if (quantStr.Length > 32) quantStr = quantStr.Substring(0, 32);
                string kvDtypeStr = Convert.ToString(DictGet(entry, "kvDtype") ?? "fp16", CultureInfo.InvariantCulture);
                if (kvDtypeStr.Length > 16) kvDtypeStr = kvDtypeStr.Substring(0, 16);
                string qModeStr = Convert.ToString(DictGet(entry, "qualityMode") ?? "balanced", CultureInfo.InvariantCulture);
                if (qModeStr.Length > 16) qModeStr = qModeStr.Substring(0, 16);

                parsedModels.Add(new H7ModelCapability {
                    ModelId = mid,
                    Aliases = aliasList.ToArray(),
                    ModelSha256 = mShaNorm,
                    TokenizerSha256 = tokShaNorm,
                    AdapterSha256 = adpShaNorm,
                    Quant = quantStr,
                    WeightDtypeTag = dtypeTag,
                    KvDtype = kvDtypeStr,
                    QualityMode = qModeStr,
                    HiddenDim = ReadNonNegInt(entry, "hiddenDim", 0),
                    LayersTotal = ReadNonNegInt(entry, "layersTotal", 0),
                    LayersHostedStart = hostedStart,
                    LayersHostedEnd = hostedEnd,
                    CtxMax = ReadNonNegInt(entry, "ctxMax", 0),
                    KvFreeSlots = ReadNonNegInt(entry, "kvFreeSlots", 0),
                    KvFreeTokens = ReadNonNegInt(entry, "kvFreeTokens", 0),
                    MeasuredDecodeTokS = hasDecode ? decodeTps : 0.0,
                    MeasuredPrefillTokS = hasPrefill ? prefillTps : 0.0,
                    QueueDepth = ReadNonNegInt(entry, "queueDepth", 0),
                    InFlightTokens = ReadNonNegInt(entry, "inFlightTokens", 0),
                    WarmPrefixHashes = prefixList.ToArray(),
                    ParamBillions = hasParamB ? paramB : 0.0,
                    PpEligible = ppOk
                });
            }

            // Supports
            var sRaw = DictGet(obj, "supports") as IDictionary<string, object>;
            bool uSplitLocal = sRaw != null && Equals(DictGet(sRaw, "uSplitLocal"), true);
            object rawMinKObj = (sRaw != null && sRaw.ContainsKey("uSplitMinK")) ? sRaw["uSplitMinK"] : H7Constants.UsplitMinK;
            long rawMinKVal;
            bool minKIsInt = TryAsStrictInt(rawMinKObj, out rawMinKVal);
            int uSplitMinK;
            if (uSplitLocal) {
                if (!minKIsInt || rawMinKVal < int.MinValue || rawMinKVal > int.MaxValue)
                    throw new H7ProtocolException("usplit_k_too_small", "Tier-2 U-split requires integer k >= " + H7Constants.UsplitMinK);
                uSplitMinK = ValidateUsplitK((int)rawMinKVal);
            } else if (minKIsInt && rawMinKVal >= H7Constants.UsplitMinK && rawMinKVal <= int.MaxValue) {
                uSplitMinK = (int)rawMinKVal;
            } else {
                uSplitMinK = H7Constants.UsplitMinK;
                if (!minKIsInt || rawMinKVal != H7Constants.UsplitMinK)
                    warnings.Add("usplit_min_k_clamped_to_" + H7Constants.UsplitMinK);
            }

            int safeCap = ReadNonNegInt(sRaw, "safeChunkCapBytes", H7Constants.ArcaneBinMaxWireMsg);
            safeCap = Math.Min(Math.Max(safeCap, 1024), H7Constants.ArcaneBinMaxWireMsg);

            var endpoints = new List<string>();
            var epArr = sRaw != null ? DictGet(sRaw, "endpoints") as object[] : null;
            if (epArr != null) {
                int epLim = Math.Min(epArr.Length, 16);
                for (int i = 0; i < epLim; i++) {
                    string ep = epArr[i] as string;
                    if (ep != null && ep.Length <= 32)
                        endpoints.Add(ep);
                }
            }

            var supports = new H7SupportsInfo {
                BinaryLane = sRaw != null && Equals(DictGet(sRaw, "binaryLane"), true) && wireVersion >= 2,
                BinHeaderVersion = ReadNonNegInt(sRaw, "binHeaderVersion", (int)wireVersion),
                MaxMessageSize = ReadNonNegInt(sRaw, "maxMessageSize", H7Constants.ArcaneBinSctpSafeFloor),
                SafeChunkCapBytes = safeCap,
                PipelineWorker = sRaw != null && Equals(DictGet(sRaw, "pipelineWorker"), true) && wireVersion >= 2,
                USplitLocal = uSplitLocal,
                USplitMinK = uSplitMinK,
                Int8Activations = sRaw != null && Equals(DictGet(sRaw, "int8Activations"), true),
                AudioStream = sRaw != null && Equals(DictGet(sRaw, "audioStream"), true),
                Endpoints = endpoints.ToArray()
            };

            double srttOut = 0.0;
            if (localSrttMs.HasValue && H7Constants.IsFinite(localSrttMs.Value))
                srttOut = localSrttMs.Value;

            return new H7PeerCapability {
                Schema = H7Constants.CapSchema,
                WireVersion = (int)wireVersion,
                PeerId = peerId,
                InstanceId = instanceId,
                Seq = seq,
                TimestampMs = tsMs,
                TtlMs = ttlMs,
                Runtime = runtime,
                PrivacyMode = privacyMode,
                ZeroArchive = zeroArchive,
                LatencyClass = latencyClass,
                Trust = trust,
                Quota = quota,
                HostRamFreeMb = ReadNonNegLong(obj, "hostRamFreeMb", 0),
                ActiveModels = parsedModels.ToArray(),
                Supports = supports,
                RxMs = rxMs,
                SrttMs = srttOut,
                Warnings = warnings.ToArray()
            };
        }

        // ---------------------------------------------------------------------
        // arcane-bin v2 (32 B) & legacy v1 (16 B) Frame Codec (FT-02)
        // ---------------------------------------------------------------------

        internal static int EffectiveMaxWireMsg(int remoteMaxMsgSize = H7Constants.ArcaneBinSctpSafeFloor)
        {
            if (remoteMaxMsgSize < H7Constants.ArcaneBinMinRemoteMaxMsg) {
                throw new H7ProtocolException(
                    "bin_bad_remote_max_msg",
                    "remote_max_msg_size must be >= " + H7Constants.ArcaneBinMinRemoteMaxMsg + ", got " + remoteMaxMsgSize);
            }
            int sctpLimit = Math.Min(H7Constants.ArcaneBinSctpSafeFloor, remoteMaxMsgSize) - H7Constants.ArcaneBinSctpOverheadMargin;
            return Math.Min(H7Constants.ArcaneBinMaxWireMsg, sctpLimit);
        }

        internal static byte[] EncodeBinV1FrameLegacy(
            byte msgType,
            byte flags,
            uint reqId,
            uint stepSeq,
            byte[] payload,
            int remoteMaxMsgSize = H7Constants.ArcaneBinSctpSafeFloor)
        {
            if (payload == null) throw new H7ProtocolException("bin_bad_payload_type", "payload must not be null");
            int maxWire = EffectiveMaxWireMsg(remoteMaxMsgSize);
            int maxPayload = maxWire - H7Constants.ArcaneBinV1LegacyHdrLen;
            if (payload.Length > maxPayload) {
                throw new H7ProtocolException(
                    "bin_frame_too_large",
                    "legacy v1 payload " + payload.Length + " B exceeds safe cap " + maxPayload + " B");
            }
            var frame = new byte[H7Constants.ArcaneBinV1LegacyHdrLen + payload.Length];
            PutU16Le(frame, 0, H7Constants.ArcaneBinMagic);
            frame[2] = msgType;
            frame[3] = flags;
            PutU32Le(frame, 4, reqId);
            PutU32Le(frame, 8, stepSeq);
            PutU32Le(frame, 12, (uint)payload.Length);
            if (payload.Length > 0)
                Buffer.BlockCopy(payload, 0, frame, H7Constants.ArcaneBinV1LegacyHdrLen, payload.Length);
            return frame;
        }

        internal static H7BinFrameV1Legacy DecodeBinV1FrameLegacy(
            byte[] raw,
            int remoteMaxMsgSize = H7Constants.ArcaneBinSctpSafeFloor)
        {
            if (raw == null) throw new H7ProtocolException("bin_bad_payload_type", "raw frame must not be null");
            int maxWire = EffectiveMaxWireMsg(remoteMaxMsgSize);
            if (raw.Length < H7Constants.ArcaneBinV1LegacyHdrLen)
                throw new H7ProtocolException("bin_truncated_hdr", "legacy v1 len " + raw.Length + " < " + H7Constants.ArcaneBinV1LegacyHdrLen);
            if (raw.Length > maxWire)
                throw new H7ProtocolException("bin_frame_too_large", "legacy v1 len " + raw.Length + " > safe cap " + maxWire);

            ushort magic = GetU16Le(raw, 0);
            if (magic != H7Constants.ArcaneBinMagic)
                throw new H7ProtocolException("bin_bad_magic", "expected 0x5241, got 0x" + magic.ToString("X4", CultureInfo.InvariantCulture));
            byte msgType = raw[2];
            byte flags = raw[3];
            uint reqId = GetU32Le(raw, 4);
            uint stepSeq = GetU32Le(raw, 8);
            uint payloadLen = GetU32Le(raw, 12);
            if (H7Constants.ArcaneBinV1LegacyHdrLen + (long)payloadLen != raw.Length)
                throw new H7ProtocolException("bin_len_mismatch", "legacy v1 header length mismatch");

            var payload = new byte[payloadLen];
            if (payloadLen > 0)
                Buffer.BlockCopy(raw, H7Constants.ArcaneBinV1LegacyHdrLen, payload, 0, (int)payloadLen);
            return new H7BinFrameV1Legacy {
                MsgType = msgType,
                Flags = flags,
                ReqId = reqId,
                StepSeq = stepSeq,
                Payload = payload
            };
        }

        internal static byte[] EncodeBinFrame(
            H7BinMsgType msgType,
            byte[] payload,
            uint streamId,
            uint seqNum,
            uint creditAck = 0,
            H7BinFlags flags = H7BinFlags.CrcEnabled,
            int chunkIdx = 0,
            int chunkTotal = 1,
            int remoteMaxMsgSize = H7Constants.ArcaneBinSctpSafeFloor)
        {
            if (payload == null) throw new H7ProtocolException("bin_bad_payload_type", "payload must not be null");
            int maxWire = EffectiveMaxWireMsg(remoteMaxMsgSize);
            int maxPayload = maxWire - H7Constants.ArcaneBinHdrLen;
            if (payload.Length > maxPayload) {
                throw new H7ProtocolException(
                    "bin_frame_too_large",
                    "frame payload " + payload.Length + " B exceeds safe cap " + maxPayload + " B");
            }
            if (chunkTotal < 1 || chunkTotal > H7Constants.ArcaneBinMaxChunks)
                throw new H7ProtocolException("bin_bad_chunk_total", "chunk_total " + chunkTotal + " out of [1, " + H7Constants.ArcaneBinMaxChunks + "]");
            if (chunkIdx < 0 || chunkIdx >= chunkTotal)
                throw new H7ProtocolException("bin_bad_chunk_idx", "chunk_idx " + chunkIdx + " out of [0, " + chunkTotal + ")");
            if (msgType == H7BinMsgType.TokenDelta && (flags & H7BinFlags.FirstToken) != 0) {
                if (payload.Length >= H7Constants.ArcaneTokenSubHdrLen && payload[0] == (byte)H7TokenChannel.UsageOnly)
                    throw new H7ProtocolException("bin_usage_cannot_commit", "usage_only delta must not set FIRST_TOKEN flag");
            }

            var frame = new byte[H7Constants.ArcaneBinHdrLen + payload.Length];
            PutU16Le(frame, 0, H7Constants.ArcaneBinMagic);
            frame[2] = H7Constants.ArcaneBinVersion;
            frame[3] = (byte)msgType;
            PutU16Le(frame, 4, (ushort)flags);
            PutU16Le(frame, 6, H7Constants.ArcaneBinHdrLen);
            PutU32Le(frame, 8, streamId);
            PutU32Le(frame, 12, seqNum);
            PutU32Le(frame, 16, creditAck);
            PutU16Le(frame, 20, (ushort)chunkIdx);
            PutU16Le(frame, 22, (ushort)chunkTotal);
            PutU32Le(frame, 24, (uint)payload.Length);
            PutU32Le(frame, 28, 0u);
            if (payload.Length > 0)
                Buffer.BlockCopy(payload, 0, frame, H7Constants.ArcaneBinHdrLen, payload.Length);

            if ((flags & H7BinFlags.CrcEnabled) != 0) {
                uint hdrCrc = Crc32c(frame, 0, H7Constants.ArcaneBinHdrLen, 0u);
                uint digest = Crc32c(frame, H7Constants.ArcaneBinHdrLen, payload.Length, hdrCrc);
                PutU32Le(frame, 28, digest);
            }
            return frame;
        }

        internal static H7BinFrame DecodeBinFrame(
            byte[] raw,
            uint? expectedSeq = null,
            int remoteMaxMsgSize = H7Constants.ArcaneBinSctpSafeFloor,
            bool requireCrc = true)
        {
            if (raw == null) throw new H7ProtocolException("bin_bad_payload_type", "raw frame must not be null");
            int maxWire = EffectiveMaxWireMsg(remoteMaxMsgSize);
            if (raw.Length < H7Constants.ArcaneBinHdrLen)
                throw new H7ProtocolException("bin_truncated_hdr", "frame len " + raw.Length + " < " + H7Constants.ArcaneBinHdrLen);
            if (raw.Length > maxWire)
                throw new H7ProtocolException("bin_frame_too_large", "frame len " + raw.Length + " > safe cap " + maxWire);

            ushort magic = GetU16Le(raw, 0);
            byte version = raw[2];
            byte msgTypeRaw = raw[3];
            ushort flagsRaw = GetU16Le(raw, 4);
            ushort hdrLen = GetU16Le(raw, 6);
            uint streamId = GetU32Le(raw, 8);
            uint seqNum = GetU32Le(raw, 12);
            uint creditAck = GetU32Le(raw, 16);
            ushort chunkIdx = GetU16Le(raw, 20);
            ushort chunkTotal = GetU16Le(raw, 22);
            uint payloadLen = GetU32Le(raw, 24);
            uint rxCrc = GetU32Le(raw, 28);

            if (magic != H7Constants.ArcaneBinMagic)
                throw new H7ProtocolException("bin_bad_magic", "expected 0x5241, got 0x" + magic.ToString("X4", CultureInfo.InvariantCulture));
            if (version != H7Constants.ArcaneBinVersion)
                throw new H7ProtocolException("bin_bad_version", "expected v" + H7Constants.ArcaneBinVersion + ", got v" + version);
            if (!Enum.IsDefined(typeof(H7BinMsgType), msgTypeRaw))
                throw new H7ProtocolException("bin_bad_msg_type", "unknown msg_type 0x" + msgTypeRaw.ToString("X2", CultureInfo.InvariantCulture));
            if (hdrLen != H7Constants.ArcaneBinHdrLen)
                throw new H7ProtocolException("bin_bad_hdr_len", "expected " + H7Constants.ArcaneBinHdrLen + ", got " + hdrLen);
            if (hdrLen + (long)payloadLen != raw.Length)
                throw new H7ProtocolException("bin_len_mismatch", "hdr_len + payload_len != frame_len");
            if (chunkTotal < 1 || chunkTotal > H7Constants.ArcaneBinMaxChunks || chunkIdx >= chunkTotal)
                throw new H7ProtocolException("bin_bad_chunk_meta", "invalid chunk " + chunkIdx + "/" + chunkTotal);

            var flags = (H7BinFlags)flagsRaw;
            if (requireCrc && (flags & H7BinFlags.CrcEnabled) == 0)
                throw new H7ProtocolException("bin_crc_required", "CRC_ENABLED flag must be set");

            var payload = new byte[payloadLen];
            if (payloadLen > 0)
                Buffer.BlockCopy(raw, H7Constants.ArcaneBinHdrLen, payload, 0, (int)payloadLen);

            if ((flags & H7BinFlags.CrcEnabled) != 0) {
                uint hdrCrc = Crc32c(raw, 0, 28, 0u);
                hdrCrc = Crc32c(ZeroFourBytes, 0, 4, hdrCrc);
                uint calcCrc = Crc32c(payload, 0, payload.Length, hdrCrc);
                if (calcCrc != rxCrc) {
                    throw new H7ProtocolException(
                        "bin_crc_mismatch",
                        "expected CRC-32C 0x" + calcCrc.ToString("X8", CultureInfo.InvariantCulture) +
                        ", got 0x" + rxCrc.ToString("X8", CultureInfo.InvariantCulture));
                }
            }

            if (expectedSeq.HasValue && seqNum != expectedSeq.Value)
                throw new H7ProtocolException("bin_seq_gap", "expected seq_num " + expectedSeq.Value + ", got " + seqNum);

            return new H7BinFrame {
                MsgType = (H7BinMsgType)msgTypeRaw,
                Flags = flags,
                StreamId = streamId,
                SeqNum = seqNum,
                CreditAck = creditAck,
                ChunkIdx = chunkIdx,
                ChunkTotal = chunkTotal,
                Payload = payload,
                Crc32c = rxCrc,
                Version = version,
                HdrLen = hdrLen
            };
        }

        internal static List<byte[]> ChunkMessage(
            H7BinMsgType msgType,
            byte[] payload,
            uint streamId,
            uint startSeq,
            uint creditAck = 0,
            H7BinFlags flags = H7BinFlags.CrcEnabled,
            int remoteMaxMsgSize = H7Constants.ArcaneBinSctpSafeFloor,
            int? targetWireBytes = null)
        {
            if (payload == null) throw new H7ProtocolException("bin_bad_payload_type", "payload must not be null");
            int safeWire = EffectiveMaxWireMsg(remoteMaxMsgSize);
            int maxWire;
            if (!targetWireBytes.HasValue) {
                maxWire = safeWire;
            } else {
                if (targetWireBytes.Value <= H7Constants.ArcaneBinHdrLen || targetWireBytes.Value > safeWire) {
                    throw new H7ProtocolException(
                        "bin_bad_chunk_target",
                        "target_wire_bytes=" + targetWireBytes.Value + " must be in (" + H7Constants.ArcaneBinHdrLen + ", " + safeWire + "]");
                }
                maxWire = targetWireBytes.Value;
            }

            int maxPayload = maxWire - H7Constants.ArcaneBinHdrLen;
            if (payload.Length == 0) {
                return new List<byte[]> {
                    EncodeBinFrame(msgType, Array.Empty<byte>(), streamId, startSeq, creditAck, flags, 0, 1, remoteMaxMsgSize)
                };
            }

            int total = (payload.Length + maxPayload - 1) / maxPayload;
            if (total > H7Constants.ArcaneBinMaxChunks)
                throw new H7ProtocolException("bin_msg_too_many_chunks", "message requires " + total + " chunks > " + H7Constants.ArcaneBinMaxChunks);

            var frames = new List<byte[]>(total);
            for (int idx = 0; idx < total; idx++) {
                int start = idx * maxPayload;
                int len = Math.Min(maxPayload, payload.Length - start);
                var slice = new byte[len];
                Buffer.BlockCopy(payload, start, slice, 0, len);
                H7BinFlags f = flags;
                if (total > 1) f |= H7BinFlags.Chunked;
                if (idx == total - 1) f |= H7BinFlags.EndOfMsg;
                if (idx > 0) f &= ~H7BinFlags.FirstToken;
                frames.Add(EncodeBinFrame(
                    msgType,
                    slice,
                    streamId,
                    unchecked(startSeq + (uint)idx),
                    creditAck,
                    f,
                    idx,
                    total,
                    remoteMaxMsgSize));
            }
            return frames;
        }

        // ---------------------------------------------------------------------
        // Sub-headers: Token (4 B), Activation (24 B), Audio (16 B)
        // ---------------------------------------------------------------------

        internal static byte[] EncodeTokenSubHdr(H7TokenDeltaSubHdr sub)
        {
            if (sub == null) throw new ArgumentNullException(nameof(sub));
            var buf = new byte[H7Constants.ArcaneTokenSubHdrLen];
            buf[0] = (byte)sub.Channel;
            buf[1] = sub.Reserved;
            PutU16Le(buf, 2, sub.MetaLen);
            return buf;
        }

        internal static void DecodeTokenSubHdr(byte[] payload, out H7TokenDeltaSubHdr sub, out byte[] rest)
        {
            if (payload == null || payload.Length < H7Constants.ArcaneTokenSubHdrLen)
                throw new H7ProtocolException("bin_truncated_token_subhdr", "token subhdr truncated");
            byte chRaw = payload[0];
            if (!Enum.IsDefined(typeof(H7TokenChannel), chRaw))
                throw new H7ProtocolException("bin_bad_token_channel", "unknown channel " + chRaw);
            sub = new H7TokenDeltaSubHdr((H7TokenChannel)chRaw, GetU16Le(payload, 2), payload[1]);
            int restLen = payload.Length - H7Constants.ArcaneTokenSubHdrLen;
            rest = new byte[restLen];
            if (restLen > 0)
                Buffer.BlockCopy(payload, H7Constants.ArcaneTokenSubHdrLen, rest, 0, restLen);
        }

        internal static int ComputeActivationTensorBytes(int batchM, int hiddenDim, H7ActDtype actDtype)
        {
            long bytes;
            if (actDtype == H7ActDtype.Fp16 || actDtype == H7ActDtype.Bf16)
                bytes = (long)batchM * hiddenDim * 2L;
            else if (actDtype == H7ActDtype.Fp32)
                bytes = (long)batchM * hiddenDim * 4L;
            else if (actDtype == H7ActDtype.Int8AbsmaxPerTok)
                bytes = (long)batchM * (4L + hiddenDim);
            else
                throw new H7ProtocolException("act_bad_dtype", "unsupported ActDtype " + actDtype);

            if (bytes < 0 || bytes > int.MaxValue)
                throw new H7ProtocolException("act_tensor_bytes_overflow", "tensor_bytes out of int32 range");
            return (int)bytes;
        }

        internal static byte[] EncodeActivationSubHdr(H7ActivationSubHdr sub)
        {
            if (sub == null) throw new ArgumentNullException(nameof(sub));
            var buf = new byte[H7Constants.ArcanePpActSubHdrLen];
            PutU16Le(buf, 0, sub.LayerFrom);
            PutU16Le(buf, 2, sub.LayerTo);
            PutU16Le(buf, 4, sub.BatchM);
            PutU16Le(buf, 6, sub.HiddenDim);
            PutU32Le(buf, 8, sub.SeqPos);
            buf[12] = (byte)sub.ActDtype;
            buf[13] = sub.SpecK;
            PutU16Le(buf, 14, sub.Flags);
            PutU32Le(buf, 16, sub.TensorBytes);
            PutU32Le(buf, 20, sub.StepId);
            return buf;
        }

        internal static void DecodeActivationSubHdr(byte[] payload, out H7ActivationSubHdr sub, out byte[] tensor)
        {
            if (payload == null || payload.Length < H7Constants.ArcanePpActSubHdrLen)
                throw new H7ProtocolException("bin_truncated_act_subhdr", "activation subhdr truncated");
            ushort layerFrom = GetU16Le(payload, 0);
            ushort layerTo = GetU16Le(payload, 2);
            ushort batchM = GetU16Le(payload, 4);
            ushort hiddenDim = GetU16Le(payload, 6);
            uint seqPos = GetU32Le(payload, 8);
            byte dtypeRaw = payload[12];
            byte specK = payload[13];
            ushort flags = GetU16Le(payload, 14);
            uint tensorBytes = GetU32Le(payload, 16);
            uint stepId = GetU32Le(payload, 20);

            if (!Enum.IsDefined(typeof(H7ActDtype), dtypeRaw))
                throw new H7ProtocolException("act_bad_dtype", "unknown act_dtype " + dtypeRaw);
            if (specK > 16)
                throw new H7ProtocolException("act_bad_spec_k", "spec_k " + specK + " > 16");
            var actDtype = (H7ActDtype)dtypeRaw;
            int expectedBytes = ComputeActivationTensorBytes(batchM, hiddenDim, actDtype);
            if (tensorBytes != (uint)expectedBytes)
                throw new H7ProtocolException("act_tensor_bytes_mismatch", "subhdr tensor_bytes=" + tensorBytes + " != expected " + expectedBytes);

            int restLen = payload.Length - H7Constants.ArcanePpActSubHdrLen;
            if (restLen != expectedBytes)
                throw new H7ProtocolException("act_payload_len_mismatch", "remaining payload " + restLen + " != tensor_bytes " + expectedBytes);

            sub = new H7ActivationSubHdr {
                LayerFrom = layerFrom,
                LayerTo = layerTo,
                BatchM = batchM,
                HiddenDim = hiddenDim,
                SeqPos = seqPos,
                ActDtype = actDtype,
                SpecK = specK,
                Flags = flags,
                TensorBytes = tensorBytes,
                StepId = stepId
            };
            tensor = new byte[restLen];
            if (restLen > 0)
                Buffer.BlockCopy(payload, H7Constants.ArcanePpActSubHdrLen, tensor, 0, restLen);
        }

        internal static byte[] EncodeAudioSubHdr(H7AudioSubHdr sub)
        {
            if (sub == null) throw new ArgumentNullException(nameof(sub));
            if (sub.SampleRate != 16000u && sub.SampleRate != 24000u)
                throw new H7ProtocolException("audio_bad_sample_rate", "expected 16000 or 24000, got " + sub.SampleRate);
            if (sub.Channels != 1 && sub.Channels != 2)
                throw new H7ProtocolException("audio_bad_channels", "expected 1 or 2 channels, got " + sub.Channels);
            var buf = new byte[H7Constants.ArcaneAudioSubHdrLen];
            PutU32Le(buf, 0, sub.SampleRate);
            buf[4] = (byte)sub.Codec;
            buf[5] = sub.Channels;
            PutU16Le(buf, 6, sub.FrameMs);
            PutU64Le(buf, 8, sub.PtsUs);
            return buf;
        }

        internal static void DecodeAudioSubHdr(byte[] payload, out H7AudioSubHdr sub, out byte[] audioData)
        {
            if (payload == null || payload.Length < H7Constants.ArcaneAudioSubHdrLen)
                throw new H7ProtocolException("bin_truncated_audio_subhdr", "audio subhdr truncated");
            uint sr = GetU32Le(payload, 0);
            byte codecRaw = payload[4];
            byte ch = payload[5];
            ushort frameMs = GetU16Le(payload, 6);
            ulong ptsUs = GetU64Le(payload, 8);
            if (sr != 16000u && sr != 24000u)
                throw new H7ProtocolException("audio_bad_sample_rate", "unexpected sample_rate " + sr);
            if (!Enum.IsDefined(typeof(H7AudioCodec), codecRaw))
                throw new H7ProtocolException("audio_bad_codec", "unknown codec " + codecRaw);
            if (ch != 1 && ch != 2)
                throw new H7ProtocolException("audio_bad_channels", "unexpected channels " + ch);

            sub = new H7AudioSubHdr {
                SampleRate = sr,
                Codec = (H7AudioCodec)codecRaw,
                Channels = ch,
                FrameMs = frameMs,
                PtsUs = ptsUs
            };
            int restLen = payload.Length - H7Constants.ArcaneAudioSubHdrLen;
            audioData = new byte[restLen];
            if (restLen > 0)
                Buffer.BlockCopy(payload, H7Constants.ArcaneAudioSubHdrLen, audioData, 0, restLen);
        }

        // ---------------------------------------------------------------------
        // Salted Prefix Digest (HMAC-SHA256) & BLAKE2b-8 HRW Hashing
        // ---------------------------------------------------------------------

        internal static string SaltedPrefixDigest(byte[] roomPrefixSalt, byte[] blockBytes)
        {
            if (roomPrefixSalt == null) throw new ArgumentNullException(nameof(roomPrefixSalt));
            if (blockBytes == null) throw new ArgumentNullException(nameof(blockBytes));
            using (var hmac = new HMACSHA256(roomPrefixSalt)) {
                byte[] full = hmac.ComputeHash(blockBytes);
                var sb = new StringBuilder(32);
                for (int i = 0; i < 16; i++)
                    sb.Append(full[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static ulong RotR64(ulong x, int n)
        {
            return (x >> n) | (x << (64 - n));
        }

        static void Blake2bG(ulong[] v, int a, int b, int c, int d, ulong x, ulong y)
        {
            v[a] = unchecked(v[a] + v[b] + x);
            v[d] = RotR64(v[d] ^ v[a], 32);
            v[c] = unchecked(v[c] + v[d]);
            v[b] = RotR64(v[b] ^ v[c], 24);
            v[a] = unchecked(v[a] + v[b] + y);
            v[d] = RotR64(v[d] ^ v[a], 16);
            v[c] = unchecked(v[c] + v[d]);
            v[b] = RotR64(v[b] ^ v[c], 63);
        }

        internal static byte[] ComputeBlake2b(byte[] input, int digestSize)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (digestSize < 1 || digestSize > 64)
                throw new ArgumentOutOfRangeException(nameof(digestSize));

            var h = new ulong[8];
            Array.Copy(Blake2bIV, h, 8);
            h[0] ^= 0x01010000UL ^ (uint)digestSize;

            var block = new byte[128];
            var m = new ulong[16];
            var v = new ulong[16];
            ulong t0 = 0;
            ulong t1 = 0;

            int pos = 0;
            while (input.Length - pos > 128) {
                t0 = unchecked(t0 + 128UL);
                if (t0 < 128UL) t1 = unchecked(t1 + 1UL);
                Buffer.BlockCopy(input, pos, block, 0, 128);
                Blake2bCompress(h, block, m, v, t0, t1, last: false);
                pos += 128;
            }

            int rem = input.Length - pos;
            Array.Clear(block, 0, 128);
            if (rem > 0)
                Buffer.BlockCopy(input, pos, block, 0, rem);
            t0 = unchecked(t0 + (ulong)rem);
            if (t0 < (ulong)rem) t1 = unchecked(t1 + 1UL);
            Blake2bCompress(h, block, m, v, t0, t1, last: true);

            var full = new byte[64];
            for (int i = 0; i < 8; i++)
                PutU64Le(full, i * 8, h[i]);
            var digest = new byte[digestSize];
            Buffer.BlockCopy(full, 0, digest, 0, digestSize);
            return digest;
        }

        static void Blake2bCompress(ulong[] h, byte[] block, ulong[] m, ulong[] v, ulong t0, ulong t1, bool last)
        {
            for (int i = 0; i < 16; i++)
                m[i] = GetU64Le(block, i * 8);
            for (int i = 0; i < 8; i++) {
                v[i] = h[i];
                v[i + 8] = Blake2bIV[i];
            }
            v[12] ^= t0;
            v[13] ^= t1;
            if (last) v[14] = ~v[14];

            for (int r = 0; r < 12; r++) {
                int s = r * 16;
                Blake2bG(v, 0, 4, 8, 12, m[Blake2bSigma[s + 0]], m[Blake2bSigma[s + 1]]);
                Blake2bG(v, 1, 5, 9, 13, m[Blake2bSigma[s + 2]], m[Blake2bSigma[s + 3]]);
                Blake2bG(v, 2, 6, 10, 14, m[Blake2bSigma[s + 4]], m[Blake2bSigma[s + 5]]);
                Blake2bG(v, 3, 7, 11, 15, m[Blake2bSigma[s + 6]], m[Blake2bSigma[s + 7]]);
                Blake2bG(v, 0, 5, 10, 15, m[Blake2bSigma[s + 8]], m[Blake2bSigma[s + 9]]);
                Blake2bG(v, 1, 6, 11, 12, m[Blake2bSigma[s + 10]], m[Blake2bSigma[s + 11]]);
                Blake2bG(v, 2, 7, 8, 13, m[Blake2bSigma[s + 12]], m[Blake2bSigma[s + 13]]);
                Blake2bG(v, 3, 4, 9, 14, m[Blake2bSigma[s + 14]], m[Blake2bSigma[s + 15]]);
            }

            for (int i = 0; i < 8; i++)
                h[i] ^= v[i] ^ v[i + 8];
        }

        internal static ulong HrwHash(string key, string peerId)
        {
            byte[] kBytes = Encoding.UTF8.GetBytes(key ?? "");
            byte[] pBytes = Encoding.UTF8.GetBytes(peerId ?? "");
            var combined = new byte[kBytes.Length + 1 + pBytes.Length];
            Buffer.BlockCopy(kBytes, 0, combined, 0, kBytes.Length);
            combined[kBytes.Length] = 0;
            Buffer.BlockCopy(pBytes, 0, combined, kBytes.Length + 1, pBytes.Length);
            byte[] digest = ComputeBlake2b(combined, 8);
            return GetU64Be(digest, 0);
        }

        // ---------------------------------------------------------------------
        // Prefix-Sticky HRW Peer Selection (FT-05..FT-08)
        // ---------------------------------------------------------------------

        internal static int MatchedPrefixTokens(H7InferenceRequest req, H7ModelCapability model)
        {
            if (req == null || model == null ||
                req.PrefixHashes == null || req.PrefixHashes.Length == 0 ||
                model.WarmPrefixHashes == null || model.WarmPrefixHashes.Length == 0) {
                return 0;
            }
            var warm = new HashSet<string>(model.WarmPrefixHashes, StringComparer.Ordinal);
            int hits = 0;
            for (int i = 0; i < req.PrefixHashes.Length; i++) {
                string h = req.PrefixHashes[i];
                if (h != null && warm.Contains(h.ToLowerInvariant()))
                    hits++;
                else
                    break;
            }
            return Math.Min(req.PromptTokens, hits * req.BlockSizeTokens);
        }

        internal static List<KeyValuePair<H7PeerCapability, H7ModelCapability>> FilterEligiblePeers(
            IList<H7PeerCapability> peers,
            H7InferenceRequest req,
            long nowMs,
            ISet<string> excludePeerIds = null)
        {
            var eligible = new List<KeyValuePair<H7PeerCapability, H7ModelCapability>>();
            if (peers == null || req == null) return eligible;
            int reqRank = (int)req.RequiredPrivacyTier;

            for (int i = 0; i < peers.Count; i++) {
                H7PeerCapability p = peers[i];
                if (p == null) continue;
                if (excludePeerIds != null && excludePeerIds.Contains(p.PeerId)) continue;
                if (p.IsExpired(nowMs) || p.Quota.PausedReason != null) continue;
                if (p.Quota.ActiveReqs >= p.Quota.MaxConcurrentReqs) continue;
                if ((long)p.Quota.TokensUsedLastMin + req.EstTotalTokens > p.Quota.MaxTokensPerMin) continue;
                if (req.PromptTokens > p.Quota.MaxPromptTokens) continue;
                if ((int)p.PrivacyMode > reqRank) continue;
                if (req.RequiredPrivacyTier == H7PrivacyMode.Tier0PinnedLan &&
                    (p.LatencyClass == H7LatencyClass.RelayTurn || p.Trust.CertFingerprint == null)) {
                    continue;
                }
                if (p.LatencyClass == H7LatencyClass.RelayTurn && !p.Trust.AllowRelayTurn) continue;
                if (req.ZeroArchive && !p.ZeroArchive) continue;

                H7ModelCapability model = p.MatchesModel(
                    req.ModelId, req.ModelSha256, req.AdapterSha256, req.QualityMode, req.WeightDtypeTag);
                if (model == null) continue;
                if (req.CtxNeeded > model.CtxMax || model.KvFreeSlots < 1) continue;
                eligible.Add(new KeyValuePair<H7PeerCapability, H7ModelCapability>(p, model));
            }
            return eligible;
        }

        internal static double ScorePeer(
            H7PeerCapability peer,
            H7ModelCapability model,
            H7InferenceRequest req,
            bool isHrwWinner,
            double lambdaRtt = 0.8,
            double betaPrefix = 120.0,
            double betaHrw = 25.0)
        {
            double denom = 1.0 + model.QueueDepth + (model.InFlightTokens / 512.0);
            double prefixFrac = MatchedPrefixTokens(req, model) / (double)Math.Max(1, req.PromptTokens);
            double score = (model.MeasuredDecodeTokS / denom)
                - (lambdaRtt * peer.SrttMs)
                + (betaPrefix * prefixFrac)
                + (isHrwWinner ? betaHrw : 0.0);
            if ((string.Equals(req.RequestClass, "auxiliary", StringComparison.Ordinal) ||
                 string.Equals(req.RequestClass, "compaction", StringComparison.Ordinal)) &&
                model.ParamBillions > 0.0 && model.ParamBillions <= 9.0) {
                score += 40.0;
            }
            return score;
        }

        internal static H7PeerCapability SelectPeer(
            IList<H7PeerCapability> peers,
            H7InferenceRequest req,
            long nowMs,
            ISet<string> excludePeerIds = null,
            string prevStickyPeer = null,
            double lambdaRtt = 0.8,
            double betaPrefix = 120.0,
            double betaHrw = 25.0)
        {
            var eligible = FilterEligiblePeers(peers, req, nowMs, excludePeerIds);
            if (eligible.Count == 0) return null;

            string hrwWinnerId = eligible[0].Key.PeerId;
            ulong bestHrw = HrwHash(req.SessionKey, hrwWinnerId);
            for (int i = 1; i < eligible.Count; i++) {
                ulong h = HrwHash(req.SessionKey, eligible[i].Key.PeerId);
                if (h > bestHrw) {
                    bestHrw = h;
                    hrwWinnerId = eligible[i].Key.PeerId;
                }
            }

            var scored = new List<Tuple<double, H7PeerCapability, H7ModelCapability>>(eligible.Count);
            for (int i = 0; i < eligible.Count; i++) {
                H7PeerCapability p = eligible[i].Key;
                H7ModelCapability m = eligible[i].Value;
                double s = ScorePeer(p, m, req, string.Equals(p.PeerId, hrwWinnerId, StringComparison.Ordinal), lambdaRtt, betaPrefix, betaHrw);
                scored.Add(Tuple.Create(s, p, m));
            }
            scored.Sort((a, b) => {
                int cmp = b.Item1.CompareTo(a.Item1);
                return cmp != 0 ? cmp : string.CompareOrdinal(b.Item2.PeerId, a.Item2.PeerId);
            });

            double bestScore = scored[0].Item1;
            H7PeerCapability bestPeer = scored[0].Item2;

            if (prevStickyPeer != null && !string.Equals(prevStickyPeer, bestPeer.PeerId, StringComparison.Ordinal)) {
                for (int i = 0; i < scored.Count; i++) {
                    if (!string.Equals(scored[i].Item2.PeerId, prevStickyPeer, StringComparison.Ordinal))
                        continue;
                    double sScore = scored[i].Item1;
                    H7PeerCapability sPeer = scored[i].Item2;
                    H7ModelCapability sModel = scored[i].Item3;
                    if (MatchedPrefixTokens(req, sModel) >= 2048 &&
                        sModel.QueueDepth < sPeer.Quota.MaxConcurrentReqs &&
                        sPeer.SrttMs < 250.0 &&
                        bestScore <= 1.8 * Math.Max(sScore, 1e-6)) {
                        return sPeer;
                    }
                    break;
                }
            }
            return bestPeer;
        }

        // ---------------------------------------------------------------------
        // LAN Pipeline-Parallel (PP) Water-Filling Planner + Hamilton Rounding
        // ---------------------------------------------------------------------

        internal static void ValidatePpPeerAdmission(IList<H7PpPeer> peers, H7ModelPpProfile model)
        {
            if (peers == null || peers.Count < 2)
                throw new H7PpAdmissionException("pp_need_2_peers", "LAN PP requires >= 2 peers");
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            for (int i = 0; i < peers.Count; i++) {
                H7PpPeer p = peers[i];
                if (p == null)
                    throw new H7PpAdmissionException("pp_requires_tier0", "null peer entry rejected");
                if (p.PrivacyMode != H7PrivacyMode.Tier0PinnedLan || !p.HasPinnedFp)
                    throw new H7PpAdmissionException("pp_requires_tier0", "peer " + p.PeerId + " is not tier0_pinned_lan w/ pinned FP");
                if (string.Equals(p.IceType, "relay", StringComparison.Ordinal))
                    throw new H7PpAdmissionException("turn_relay_forbidden", "peer " + p.PeerId + " uses TURN relay; hard-blocked for PP");
                if (!string.Equals(p.IceType, "host", StringComparison.Ordinal) &&
                    !string.Equals(p.IceType, "srflx", StringComparison.Ordinal)) {
                    throw new H7PpAdmissionException("pp_bad_ice_type", "peer " + p.PeerId + " ice_type '" + p.IceType + "' disallowed for LAN PP");
                }
                if (!H7Constants.IsFinite(p.SrttMs) || p.SrttMs < 0.0 || p.SrttMs >= H7Constants.PpMaxSrttMs)
                    throw new H7PpAdmissionException("rtt_exceeds_5ms", "peer " + p.PeerId + " SRTT " + p.SrttMs + " ms >= " + H7Constants.PpMaxSrttMs + " ms");
                if (p.WireVersion != 2 || !p.PipelineWorker)
                    throw new H7PpAdmissionException("pp_wire_incompatible", "peer " + p.PeerId + " lacks wireVersion=2 pipelineWorker");
                if (!string.Equals((p.ModelSha256 ?? "").ToLowerInvariant(), (model.ModelSha256 ?? "").ToLowerInvariant(), StringComparison.Ordinal))
                    throw new H7PpAdmissionException("pp_model_hash_mismatch", "peer " + p.PeerId + " modelSha256 mismatch");
                if (!string.Equals((p.TokenizerSha256 ?? "").ToLowerInvariant(), (model.TokenizerSha256 ?? "").ToLowerInvariant(), StringComparison.Ordinal))
                    throw new H7PpAdmissionException("pp_tokenizer_mismatch", "peer " + p.PeerId + " tokenizerSha256 mismatch");
                if (!string.Equals(p.Quant, model.Quant, StringComparison.Ordinal))
                    throw new H7PpAdmissionException("pp_quant_mismatch", "peer " + p.PeerId + " quant '" + p.Quant + "' != '" + model.Quant + "'");
                if (!CheckDtypePairCompatible(p.WeightDtypeTag, model.WeightDtypeTag))
                    throw new H7PpAdmissionException("pp_dtype_incompatible", "peer " + p.PeerId + " dtype '" + p.WeightDtypeTag + "' incompatible w/ '" + model.WeightDtypeTag + "'");
            }
        }

        internal static Dictionary<string, H7LayerInterval> WaterfillPpLayers(
            IList<string> peers,
            int totalLayers,
            IDictionary<string, int> caps,
            IDictionary<string, double> weights)
        {
            if (totalLayers <= 0 || peers == null || peers.Count == 0)
                throw new ArgumentException("peers and total_layers must be non-empty/positive");
            if (caps == null || weights == null)
                throw new ArgumentNullException(caps == null ? nameof(caps) : nameof(weights));

            int capSum = 0;
            for (int i = 0; i < peers.Count; i++) {
                string id = peers[i];
                if (caps[id] < 0) throw new ArgumentException("caps must be non-negative");
                if (weights[id] <= 0.0 || !H7Constants.IsFinite(weights[id])) throw new ArgumentException("weights must be strictly positive");
                capSum += caps[id];
            }
            if (capSum < totalLayers)
                throw new H7PpAdmissionException("insufficient_pooled_vram", "sum(caps)=" + capSum + " < " + totalLayers);

            var allocFloat = new Dictionary<string, double>(StringComparer.Ordinal);
            var unfilled = new List<string>(peers.Count);
            for (int i = 0; i < peers.Count; i++) {
                allocFloat[peers[i]] = 0.0;
                unfilled.Add(peers[i]);
            }

            double remaining = totalLayers;
            while (remaining > 1e-9 && unfilled.Count > 0) {
                double wSum = 0.0;
                for (int i = 0; i < unfilled.Count; i++)
                    wSum += weights[unfilled[i]];
                bool cappedAny = false;
                var nextUnfilled = new List<string>(unfilled.Count);
                for (int i = 0; i < unfilled.Count; i++) {
                    string id = unfilled[i];
                    double share = remaining * (weights[id] / wSum);
                    double headroom = caps[id] - allocFloat[id];
                    if (share >= headroom - 1e-9) {
                        allocFloat[id] = caps[id];
                        remaining -= headroom;
                        cappedAny = true;
                    } else {
                        nextUnfilled.Add(id);
                    }
                }
                if (!cappedAny) {
                    for (int i = 0; i < unfilled.Count; i++) {
                        string id = unfilled[i];
                        allocFloat[id] += remaining * (weights[id] / wSum);
                    }
                    remaining = 0.0;
                }
                unfilled = nextUnfilled;
            }

            var baseAlloc = new Dictionary<string, int>(StringComparer.Ordinal);
            int assigned = 0;
            for (int i = 0; i < peers.Count; i++) {
                string id = peers[i];
                int fl = Math.Min(caps[id], (int)allocFloat[id]);
                baseAlloc[id] = fl;
                assigned += fl;
            }
            int deficit = totalLayers - assigned;
            var order = peers
                .Where(id => baseAlloc[id] < caps[id])
                .ToList();
            order.Sort((a, b) => {
                double fracA = allocFloat[a] - baseAlloc[a];
                double fracB = allocFloat[b] - baseAlloc[b];
                int c = fracB.CompareTo(fracA);
                if (c != 0) return c;
                c = weights[b].CompareTo(weights[a]);
                if (c != 0) return c;
                return string.CompareOrdinal(b, a);
            });
            for (int i = 0; i < deficit && i < order.Count; i++)
                baseAlloc[order[i]]++;

            int checkSum = 0;
            for (int i = 0; i < peers.Count; i++) {
                string id = peers[i];
                if (baseAlloc[id] > caps[id])
                    throw new InvalidOperationException("waterfill cap invariant violated");
                checkSum += baseAlloc[id];
            }
            if (checkSum != totalLayers)
                throw new InvalidOperationException("waterfill conservation invariant violated");

            int cursor = 0;
            var plan = new Dictionary<string, H7LayerInterval>(StringComparer.Ordinal);
            for (int i = 0; i < peers.Count; i++) {
                string id = peers[i];
                int cnt = baseAlloc[id];
                if (cnt == 0) {
                    plan[id] = new H7LayerInterval(cursor, cursor - 1);
                } else {
                    plan[id] = new H7LayerInterval(cursor, cursor + cnt - 1);
                    cursor += cnt;
                }
            }
            return plan;
        }

        internal static H7PpPlan PlanLanPipeline(
            IList<H7PpPeer> peers,
            H7ModelPpProfile model,
            double alpha = 0.0,
            bool useMeasuredSpeed = true)
        {
            ValidatePpPeerAdmission(peers, model);
            if (!H7Constants.IsFinite(alpha) || alpha < 0.0 || alpha > 1.0)
                throw new ArgumentOutOfRangeException(nameof(alpha), "alpha must be in [0.0, 1.0]");
            double layerGb = model.PerLayerTotalGb;
            if (!H7Constants.IsFinite(layerGb) || layerGb <= 0.0)
                throw new ArgumentException("per_layer_total_gb must be positive");

            // Stable sort descending usable VRAM so Stage 0 (embed) gets highest-headroom node.
            var ordered = peers
                .OrderByDescending(p => p.VramEffectiveGb)
                .ToList();

            List<H7PpPeer> chosen = null;
            Dictionary<string, int> caps = null;
            for (int s = 2; s <= ordered.Count; s++) {
                var cand = ordered.Take(s).ToList();
                var capsTry = new Dictionary<string, int>(StringComparer.Ordinal);
                int sumCaps = 0;
                for (int idx = 0; idx < s; idx++) {
                    H7PpPeer p = cand[idx];
                    double overhead = (idx == 0 ? model.EmbedGb : 0.0) + (idx == s - 1 ? model.LmHeadGb : 0.0);
                    int cap = Math.Max(0, (int)Math.Floor((p.VramEffectiveGb - overhead + 1e-12) / layerGb));
                    capsTry[p.PeerId] = cap;
                    sumCaps += cap;
                }
                if (sumCaps >= model.TotalLayers) {
                    chosen = cand;
                    caps = capsTry;
                    break;
                }
            }
            if (chosen == null)
                throw new H7PpAdmissionException("insufficient_pooled_vram", "pooled VRAM cannot fit model + target KV");

            bool allMeasured = useMeasuredSpeed && chosen.All(p => p.MeasuredMsPerLayer.HasValue && p.MeasuredMsPerLayer.Value > 0.0 && H7Constants.IsFinite(p.MeasuredMsPerLayer.Value));
            var weights = new Dictionary<string, double>(StringComparer.Ordinal);
            if (allMeasured) {
                double sSum = 0.0;
                for (int i = 0; i < chosen.Count; i++)
                    sSum += 1.0 / chosen[i].MeasuredMsPerLayer.Value;
                for (int i = 0; i < chosen.Count; i++)
                    weights[chosen[i].PeerId] = (1.0 / chosen[i].MeasuredMsPerLayer.Value) / sSum;
            } else {
                double bSum = 0.0;
                double fSum = 0.0;
                for (int i = 0; i < chosen.Count; i++) {
                    bSum += Math.Max(1e-6, chosen[i].DecodeBwGbps);
                    fSum += Math.Max(1e-6, chosen[i].PrefillTflops);
                }
                for (int i = 0; i < chosen.Count; i++) {
                    H7PpPeer p = chosen[i];
                    weights[p.PeerId] =
                        (alpha * (Math.Max(1e-6, p.PrefillTflops) / fSum)) +
                        ((1.0 - alpha) * (Math.Max(1e-6, p.DecodeBwGbps) / bSum));
                }
            }

            var peerIds = chosen.Select(p => p.PeerId).ToList();
            var intervals = WaterfillPpLayers(peerIds, model.TotalLayers, caps, weights);

            var stages = new H7PpStage[chosen.Count];
            for (int idx = 0; idx < chosen.Count; idx++) {
                H7PpPeer p = chosen[idx];
                H7LayerInterval iv = intervals[p.PeerId];
                int cnt = Math.Max(0, iv.End - iv.Start + 1);
                bool hasEmbed = idx == 0;
                bool hasHead = idx == chosen.Count - 1;
                double overhead = (hasEmbed ? model.EmbedGb : 0.0) + (hasHead ? model.LmHeadGb : 0.0);
                double readGb = (cnt * model.PerLayerWeightGb) + overhead;
                double estMs = allMeasured
                    ? cnt * p.MeasuredMsPerLayer.Value
                    : (readGb / Math.Max(1e-6, p.DecodeBwGbps)) * 1000.0;
                stages[idx] = new H7PpStage {
                    PeerId = p.PeerId,
                    LayerStart = iv.Start,
                    LayerEnd = iv.End,
                    LayerCount = cnt,
                    HasEmbed = hasEmbed,
                    HasLmHead = hasHead,
                    EstWeightReadGb = readGb,
                    EstDecodeMs = estMs
                };
            }

            int actBf16 = model.HiddenDim * 2;
            int actInt8 = 4 + model.HiddenDim;
            int prefillBf16 = 512 * actBf16;
            int prefillInt8 = 512 * actInt8;
            int maxChunkPayload = H7Constants.ArcaneBinMaxPayload - H7Constants.ArcanePpActSubHdrLen;

            return new H7PpPlan {
                Stages = stages,
                TotalLayers = model.TotalLayers,
                ActWireBytesBf16 = actBf16,
                ActWireBytesInt8 = actInt8,
                Prefill512Chunks60kBf16 = (prefillBf16 + maxChunkPayload - 1) / maxChunkPayload,
                Prefill512Chunks60kInt8 = (prefillInt8 + maxChunkPayload - 1) / maxChunkPayload,
                UsedMeasuredSpeed = allMeasured
            };
        }
    }
}
