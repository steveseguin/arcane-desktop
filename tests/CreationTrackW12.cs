using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    const string W12FpA = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    const string W12ModelSha = "3333333333333333333333333333333333333333333333333333333333333333";
    const string W12TokSha = "4444444444444444444444444444444444444444444444444444444444444444";
    const string W12Prefix1 = "11111111111111111111111111111111";
    const string W12Prefix2 = "22222222222222222222222222222222";

    static void CheckTrackW12Backend()
    {
        CheckW12H7ConstantsMatchH8AndChannelLayout();
        CheckW12H7Crc32CAndWireVectors();
        CheckW12H7FrameBoundsAndLegacyReject();
        CheckW12H7ChunkReassemblyAndZeroize();
        CheckW12H7SubHeaders();
        CheckW12H7BackpressureAndCreditWrap32();
        CheckW12H7HeartbeatStallAndQuarantine();
        CheckW12H7FirstTokenHardAbortAndUsageOnly();
        CheckW12H7TransientDropRebuildLoopback();
        CheckW12H7BomUtf32RejectAndPathWithin();
        CheckW12H7CapabilityValidationFT01();
        CheckW12H7RouterAndStickyHrwFT05ToFT08();
        CheckW12H7LanPipelinePlannerAndHamilton();
        CheckW12U9DualEnvPrecedenceAndSuppression();
        CheckW12U9RegistryValidationAndBom();
        CheckW12U9StaticEnvLinterPythonCppShell();
        CheckW12WorkbenchFacadeAndDispose();
    }

    static TEx W12Catch<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return null;
        } catch (TEx ex) {
            return ex;
        }
    }

    static string W12Hex(byte[] data)
    {
        var sb = new StringBuilder(data.Length * 2);
        for (int i = 0; i < data.Length; i++)
            sb.Append(data[i].ToString("x2"));
        return sb.ToString();
    }

    static byte[] W12Concat(byte[] a, byte[] b)
    {
        var res = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, res, 0, a.Length);
        Buffer.BlockCopy(b, 0, res, a.Length, b.Length);
        return res;
    }

    static byte[] W12WithBom(byte[] bom, Encoding enc, string text)
    {
        byte[] body = enc.GetBytes(text);
        return W12Concat(bom, body);
    }

    static Dictionary<string, object> W12MakeCapDict(
        string peerId = "peer_a",
        string privacyMode = "tier0_pinned_lan",
        string certFp = W12FpA,
        bool includeZeroArchive = true,
        object zeroArchive = null,
        string latencyClass = "lan_sub1ms",
        bool allowRelayTurn = false,
        string pausedReason = null,
        string weightDtypeTag = "int4_sym",
        string qualityMode = "lossless",
        string modelId = "qwen4-35b-a3b",
        double decodeTps = 200.0,
        int queueDepth = 0,
        int inFlightTokens = 0,
        int kvFreeSlots = 2,
        int ctxMax = 131072,
        string[] warmPrefixes = null,
        double paramBillions = 35.0,
        bool uSplitLocal = false,
        int uSplitMinK = 4,
        int activeReqs = 0,
        int maxConcurrent = 4,
        string modelSha = W12ModelSha,
        string[] lanCidrs = null)
    {
        var trust = new Dictionary<string, object> {
            ["lanCidrs"] = lanCidrs ?? new[] { "192.168.10.0/24" },
            ["signalingEncrypted"] = true,
            ["allowRelayTurn"] = allowRelayTurn
        };
        if (certFp != null)
            trust["certFingerprint"] = certFp;

        var cap = new Dictionary<string, object> {
            ["schema"] = "arcane-cap-v1",
            ["wireVersion"] = 2,
            ["peerId"] = peerId,
            ["instanceId"] = "inst_" + peerId,
            ["seq"] = 1,
            ["timestampMs"] = 1000,
            ["ttlMs"] = 45000,
            ["runtime"] = "arcane-v2.12",
            ["privacyMode"] = privacyMode,
            ["latencyClass"] = latencyClass,
            ["trust"] = trust,
            ["quota"] = new Dictionary<string, object> {
                ["maxConcurrentReqs"] = maxConcurrent,
                ["activeReqs"] = activeReqs,
                ["maxTokensPerMin"] = 60000,
                ["tokensUsedLastMin"] = 0,
                ["maxPromptTokens"] = 131072,
                ["dailyTokenBudgetRemaining"] = 1000000,
                ["pausedReason"] = pausedReason,
                ["retryAfterSec"] = 0
            },
            ["hostRamFreeMb"] = 32768,
            ["activeModels"] = new object[] {
                new Dictionary<string, object> {
                    ["id"] = modelId,
                    ["aliases"] = new[] { "qwen4" },
                    ["modelSha256"] = modelSha,
                    ["tokenizerSha256"] = W12TokSha,
                    ["adapterSha256"] = null,
                    ["quant"] = "XeBit4",
                    ["weightDtypeTag"] = weightDtypeTag,
                    ["kvDtype"] = "fp16",
                    ["qualityMode"] = qualityMode,
                    ["hiddenDim"] = 2048,
                    ["layersTotal"] = 40,
                    ["layersHosted"] = new[] { 0, 39 },
                    ["ctxMax"] = ctxMax,
                    ["kvFreeSlots"] = kvFreeSlots,
                    ["kvFreeTokens"] = 131072,
                    ["measuredDecodeTokS"] = decodeTps,
                    ["measuredPrefillTokS"] = 10000.0,
                    ["queueDepth"] = queueDepth,
                    ["inFlightTokens"] = inFlightTokens,
                    ["warmPrefixHashes"] = warmPrefixes ?? Array.Empty<string>(),
                    ["paramBillions"] = paramBillions
                }
            },
            ["supports"] = new Dictionary<string, object> {
                ["binaryLane"] = true,
                ["binHeaderVersion"] = 2,
                ["maxMessageSize"] = 262144,
                ["safeChunkCapBytes"] = 61440,
                ["pipelineWorker"] = true,
                ["uSplitLocal"] = uSplitLocal,
                ["uSplitMinK"] = uSplitMinK,
                ["int8Activations"] = true,
                ["audioStream"] = true,
                ["endpoints"] = new[] { "chat", "messages", "responses" }
            }
        };
        if (includeZeroArchive)
            cap["zeroArchive"] = zeroArchive ?? true;
        return cap;
    }

    static H7PpPeer W12MakePpPeer(
        string peerId,
        double vramGb,
        double bwGbps,
        double tflops = 100.0,
        string iceType = "host",
        double srttMs = 0.4,
        H7PrivacyMode privacyMode = H7PrivacyMode.Tier0PinnedLan,
        bool hasPinnedFp = true,
        string quant = "Q4_K_M",
        string weightDtypeTag = "q4_k",
        int wireVersion = 2,
        bool pipelineWorker = true,
        string modelSha = W12ModelSha,
        string tokSha = W12TokSha,
        double? measuredMsPerLayer = null)
    {
        return new H7PpPeer {
            PeerId = peerId,
            PrivacyMode = privacyMode,
            IceType = iceType,
            SrttMs = srttMs,
            VramEffectiveGb = vramGb,
            DecodeBwGbps = bwGbps,
            PrefillTflops = tflops,
            ModelSha256 = modelSha,
            TokenizerSha256 = tokSha,
            Quant = quant,
            WeightDtypeTag = weightDtypeTag,
            WireVersion = wireVersion,
            PipelineWorker = pipelineWorker,
            HasPinnedFp = hasPinnedFp,
            MeasuredMsPerLayer = measuredMsPerLayer
        };
    }

    static H7ModelPpProfile W12Make70bModel()
    {
        return new H7ModelPpProfile {
            TotalLayers = 80,
            PerLayerWeightGb = 0.50,
            PerLayerKvGbPerTok = 0.025 / 4096.0,
            EmbedGb = 0.45,
            LmHeadGb = 0.50,
            TargetCtxTokens = 4096,
            ModelSha256 = W12ModelSha,
            TokenizerSha256 = W12TokSha,
            Quant = "Q4_K_M",
            WeightDtypeTag = "q4_k",
            HiddenDim = 5120
        };
    }

    static H7InferenceRequest W12MakeReq(
        H7PrivacyMode requiredTier = H7PrivacyMode.Tier0PinnedLan,
        bool zeroArchive = true,
        string[] prefixHashes = null,
        string requestClass = "main",
        string weightDtypeTag = null)
    {
        return new H7InferenceRequest {
            ReqId = "req_1",
            ModelId = "qwen4-35b-a3b",
            SessionKey = "sess_abc",
            PromptTokens = 4096,
            EstTotalTokens = 4500,
            CtxNeeded = 8192,
            PrefixHashes = prefixHashes ?? Enumerable.Repeat(W12Prefix1, 8).ToArray(),
            RequiredPrivacyTier = requiredTier,
            ZeroArchive = zeroArchive,
            RequestClass = requestClass,
            WeightDtypeTag = weightDtypeTag
        };
    }

    // -------------------------------------------------------------------------
    // Test 1: H7 constants match H8 & strict 2-channel layout
    // -------------------------------------------------------------------------

    static void CheckW12H7ConstantsMatchH8AndChannelLayout()
    {
        Check(H7TwoLaneConstants.ArcaneBinHdrLen == H8LanPpWaterfillService.ArcaneBinHdrLen, "W12 H7: hdr len matches H8 (32 B)");
        Check(H7TwoLaneConstants.ArcaneBinMaxWireMsg == H8LanPpWaterfillService.ArcaneBinMaxWireMsg, "W12 H7: max wire matches H8 (61440 B)");
        Check(H7TwoLaneConstants.ArcaneBinMaxPayload == H8LanPpWaterfillService.ArcaneBinMaxPayload, "W12 H7: max payload matches H8 (61408 B)");
        Check(H7TwoLaneConstants.ArcaneBinMaxChunks == H8LanPpWaterfillService.ArcaneBinMaxChunks, "W12 H7: max chunks matches H8 (1024)");
        Check(H7Constants.ArcanePpActSubHdrLen == H8LanPpWaterfillService.ArcanePpActSubhdrLen, "W12 H7: act subhdr len matches H8 (24 B)");
        Check(H7Constants.PpMaxSrttMs == H8LanPpWaterfillService.LanPpMaxRttMs, "W12 H7: PP max SRTT matches H8 (5.0 ms)");
        Check(H7Constants.UsplitMinK == H8LanPpWaterfillService.Tier2USplitMinK, "W12 H7: U-split min k matches H8 (4)");

        var valid = H7TwoLaneP2pService.ValidateChannelLayout(H7TwoLaneP2pService.CanonicalTwoLaneChannels);
        Check(valid.Length == 2, "W12 H7: canonical layout has strictly 2 channels");
        Check(valid[0].Label == "arcane-ctrl", "W12 H7: lane 0 is arcane-ctrl");
        Check(valid[1].Label == "arcane-bin", "W12 H7: lane 1 is arcane-bin");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl")
        }))?.Code == "dc_bad_channel_count", "W12 H7: rejects 1 channel");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl"),
            new H7DataChannelSpec("arcane-bin"),
            new H7DataChannelSpec("extra-lane")
        }))?.Code == "dc_bad_channel_count", "W12 H7: rejects 3 channels");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl"),
            new H7DataChannelSpec("arcane-ctrl")
        }))?.Code == "dc_duplicate_label", "W12 H7: rejects duplicate arcane-ctrl");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl"),
            new H7DataChannelSpec("arcane-data")
        }))?.Code == "dc_unexpected_label", "W12 H7: rejects arcane-data (kit requires arcane-bin)");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl", ordered: false),
            new H7DataChannelSpec("arcane-bin")
        }))?.Code == "dc_must_be_ordered", "W12 H7: rejects unordered channel");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl"),
            new H7DataChannelSpec("arcane-bin", maxRetransmits: 0)
        }))?.Code == "dc_must_be_reliable", "W12 H7: rejects partial reliability");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateChannelLayout(new[] {
            new H7DataChannelSpec("arcane-ctrl"),
            new H7DataChannelSpec("arcane-bin", transient: false)
        }))?.Code == "dc_must_be_transient", "W12 H7: rejects non-transient replay outbox");
    }

    // -------------------------------------------------------------------------
    // Test 2: CRC-32C RFC 3720 & 3 exact Python-verified hex wire vectors
    // -------------------------------------------------------------------------

    static void CheckW12H7Crc32CAndWireVectors()
    {
        uint vec = H7Crc32C.Compute(Encoding.ASCII.GetBytes("123456789"));
        Check(vec == 0xE3069283u, "W12 H7: CRC-32C RFC 3720 check vector == 0xE3069283");
        Check(H7Crc32C.ReflectedPolynomial == 0x82F63B78u, "W12 H7: Castagnoli reflected poly == 0x82F63B78");

        // Chained CRC matches single-buffer CRC.
        byte[] partA = Encoding.ASCII.GetBytes("12345");
        byte[] partB = Encoding.ASCII.GetBytes("6789");
        uint chained = H7Crc32C.Compute(partB, 0, partB.Length, H7Crc32C.Compute(partA));
        Check(chained == 0xE3069283u, "W12 H7: CRC-32C chaining matches single buffer");

        // Vector 1: v2 TOKEN_DELTA (38 B)
        byte[] tokPayload = W12Concat(
            H7TwoLaneP2pService.EncodeTokenSubHdr(new H7TokenDeltaSubHdr(H7TokenChannel.Text, 0, 0)),
            Encoding.ASCII.GetBytes("hi"));
        byte[] v2Tok = H7TwoLaneP2pService.EncodeBinFrame(
            H7BinMsgType.TokenDelta,
            tokPayload,
            streamId: 0x01020304u,
            seqNum: 7u,
            creditAck: 0x0A0B0C0Du,
            flags: H7BinFlags.FirstToken | H7BinFlags.EndOfMsg | H7BinFlags.CrcEnabled,
            chunkIdx: 0,
            chunkTotal: 1);
        Check(v2Tok.Length == 38, "W12 H7: v2 TOKEN_DELTA vector length == 38 B");
        Check(W12Hex(v2Tok) == "415202011500200004030201070000000d0c0b0a0000010006000000c820b1f4000000006869",
            "W12 H7: v2 TOKEN_DELTA matches exact Python hex vector");
        H7BinFrame decTok = H7TwoLaneP2pService.DecodeBinFrame(v2Tok, expectedSeq: 7u);
        Check(decTok.StreamId == 0x01020304u, "W12 H7: decoded streamId exact");
        Check(decTok.CreditAck == 0x0A0B0C0Du, "W12 H7: decoded creditAck exact");
        Check(decTok.Crc32c == 0xF4B120C8u, "W12 H7: decoded crc32c exact");
        Check(decTok.Version == 2 && decTok.HdrLen == 32, "W12 H7: decoded version=2 hdrLen=32");
        Check((decTok.Flags & H7BinFlags.FirstToken) != 0, "W12 H7: decoded FirstToken flag set");

        // Vector 2: legacy v1 16-byte draft header + "hi" (18 B)
        byte[] v1Raw = H7TwoLaneP2pService.EncodeBinV1FrameLegacy(0x01, 0x01, 42u, 3u, Encoding.ASCII.GetBytes("hi"));
        Check(v1Raw.Length == 18, "W12 H7: v1 legacy vector length == 18 B");
        Check(W12Hex(v1Raw) == "415201012a00000003000000020000006869",
            "W12 H7: v1 legacy draft matches exact Python hex vector");

        // Vector 3: v2 HEARTBEAT_PROBE (32 B)
        byte[] hbRaw = H7TwoLaneP2pService.EncodeBinFrame(
            H7BinMsgType.HeartbeatProbe,
            Array.Empty<byte>(),
            streamId: 0u,
            seqNum: 1u,
            creditAck: 0u,
            flags: H7BinFlags.CrcEnabled);
        Check(hbRaw.Length == 32, "W12 H7: v2 HEARTBEAT_PROBE vector length == 32 B");
        Check(W12Hex(hbRaw) == "41520207100020000000000001000000000000000000010000000000f1301b77",
            "W12 H7: v2 HEARTBEAT_PROBE matches exact Python hex vector");
    }

    // -------------------------------------------------------------------------
    // Test 3: Frame bounds, CRC flip, seq gap & strict v1/v2 separation
    // -------------------------------------------------------------------------

    static void CheckW12H7FrameBoundsAndLegacyReject()
    {
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EncodeBinFrame(
            H7BinMsgType.ActivationTensor, new byte[H7Constants.ArcaneBinMaxPayload + 1], 1u, 0u))?.Code == "bin_frame_too_large",
            "W12 H7: rejects payload > 61408 B (wire 61441 B)");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(new byte[65537]))?.Code == "bin_frame_too_large",
            "W12 H7: rejects 65537 B frame");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(new byte[31]))?.Code == "bin_truncated_hdr",
            "W12 H7: rejects < 32 B frame");

        byte[] raw = H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.HeartbeatProbe, Encoding.ASCII.GetBytes("ping"), 1u, 5u);
        byte[] savedCopy = (byte[])raw.Clone();

        byte[] badCrc = (byte[])raw.Clone();
        badCrc[badCrc.Length - 1] ^= 0x01;
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(badCrc))?.Code == "bin_crc_mismatch",
            "W12 H7: detects 1-bit payload flip via CRC-32C");
        Check(raw.SequenceEqual(savedCopy), "W12 H7: DecodeBinFrame never mutates caller buffer");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(raw, expectedSeq: 4u))?.Code == "bin_seq_gap",
            "W12 H7: rejects seq_num gap");

        byte[] badVer = (byte[])raw.Clone();
        badVer[2] = 99;
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(badVer))?.Code == "bin_bad_version",
            "W12 H7: rejects bad version");

        byte[] badMagic = (byte[])raw.Clone();
        badMagic[0] ^= 0xFF;
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(badMagic))?.Code == "bin_bad_magic",
            "W12 H7: rejects bad magic");

        byte[] badHdrLen = (byte[])raw.Clone();
        badHdrLen[6] = 16;
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(badHdrLen))?.Code == "bin_bad_hdr_len",
            "W12 H7: rejects bad hdr_len");

        byte[] badMsgType = (byte[])raw.Clone();
        badMsgType[3] = 0x7F;
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(badMsgType))?.Code == "bin_bad_msg_type",
            "W12 H7: rejects unknown msg_type");

        byte[] noCrc = H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.HeartbeatProbe, Encoding.ASCII.GetBytes("x"), 1u, 0u, flags: H7BinFlags.None);
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(noCrc, requireCrc: true))?.Code == "bin_crc_required",
            "W12 H7: rejects missing CRC_ENABLED when requireCrc=true");
        Check(H7TwoLaneP2pService.DecodeBinFrame(noCrc, requireCrc: false).MsgType == H7BinMsgType.HeartbeatProbe,
            "W12 H7: accepts missing CRC_ENABLED when requireCrc=false");

        // Legacy v1 16-byte header strict separation.
        byte[] v1 = H7TwoLaneP2pService.EncodeBinV1FrameLegacy(1, 0x05, 77u, 12u, new byte[] { 1, 2, 3, 4 });
        Check(v1.Length == 20, "W12 H7: v1 legacy frame is 16 + payload");
        H7BinFrameV1Legacy decV1 = H7TwoLaneP2pService.DecodeBinV1FrameLegacy(v1);
        Check(decV1.MsgType == 1 && decV1.Flags == 5 && decV1.ReqId == 77u && decV1.StepSeq == 12u && decV1.Payload.Length == 4,
            "W12 H7: legacy v1 decoder roundtrips draft header");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeBinFrame(v1)) != null,
            "W12 H7: v2 decoder rejects legacy 16-byte v1 frame fail-closed");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EncodeBinV1FrameLegacy(1, 0, 1u, 0u, new byte[H7Constants.ArcaneBinMaxWireMsg - 15]))?.Code == "bin_frame_too_large",
            "W12 H7: legacy v1 encoder enforces 60 KiB cap");

        // Bad remote max msg caps and chunk targets.
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EffectiveMaxWireMsg(0))?.Code == "bin_bad_remote_max_msg",
            "W12 H7: rejects remote cap 0");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EffectiveMaxWireMsg(500))?.Code == "bin_bad_remote_max_msg",
            "W12 H7: rejects remote cap 500");
        Check(H7TwoLaneP2pService.EffectiveMaxWireMsg(65536) == 61440, "W12 H7: effective max wire capped at 61440 B");
        Check(H7TwoLaneP2pService.EffectiveMaxWireMsg(32768) == 32704, "W12 H7: effective max wire honors smaller remote cap minus 64 B");

        foreach (int badTarget in new[] { 61441, 65536, 32, -1 }) {
            Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ChunkMessage(
                H7BinMsgType.ActivationTensor, new byte[] { 1, 2, 3 }, 1u, 0u, targetWireBytes: badTarget))?.Code == "bin_bad_chunk_target",
                "W12 H7: rejects bad chunk target " + badTarget);
        }
    }

    // -------------------------------------------------------------------------
    // Test 4: 5 MiB / 1 MiB chunk reassembly, FIRST_TOKEN strip & zero-archive abort
    // -------------------------------------------------------------------------

    static void CheckW12H7ChunkReassemblyAndZeroize()
    {
        // 5 MiB BF16 prefill (512 * 5120 * 2 = 5,242,880 B) -> 86 frames <= 60 KiB.
        var big = new byte[512 * 5120 * 2];
        for (int i = 0; i < big.Length; i++) big[i] = (byte)(i % 251);
        var frames60 = H7TwoLaneP2pService.ChunkMessage(
            H7BinMsgType.ActivationTensor,
            big,
            streamId: 9u,
            startSeq: 100u,
            flags: H7BinFlags.CrcEnabled | H7BinFlags.ZeroArchive | H7BinFlags.PrefillChunk | H7BinFlags.FirstToken);
        Check(frames60.Count == 86, "W12 H7: 5 MiB @ 60 KiB produces 86 frames");
        Check(frames60.All(f => f.Length <= 61440), "W12 H7: all 86 frames <= 61440 B");

        var f0 = H7TwoLaneP2pService.DecodeBinFrame(frames60[0]);
        var f1 = H7TwoLaneP2pService.DecodeBinFrame(frames60[1]);
        var fLast = H7TwoLaneP2pService.DecodeBinFrame(frames60[frames60.Count - 1]);
        Check((f0.Flags & H7BinFlags.FirstToken) != 0, "W12 H7: chunk 0 retains FIRST_TOKEN");
        Check((f1.Flags & H7BinFlags.FirstToken) == 0, "W12 H7: chunk 1 strips FIRST_TOKEN");
        Check((f1.Flags & H7BinFlags.Chunked) != 0, "W12 H7: multi-chunk sets CHUNKED");
        Check((fLast.Flags & H7BinFlags.EndOfMsg) != 0, "W12 H7: final chunk sets END_OF_MSG");

        var reasm = new H7ChunkReassembler();
        byte[] outBytes = null;
        for (int i = 0; i < frames60.Count; i++) {
            var fr = H7TwoLaneP2pService.DecodeBinFrame(frames60[i], expectedSeq: 100u + (uint)i);
            outBytes = reasm.Push(fr);
        }
        using (var sha = SHA256.Create()) {
            Check(outBytes != null && W12Hex(sha.ComputeHash(outBytes)) == W12Hex(sha.ComputeHash(big)),
                "W12 H7: 5 MiB 60 KiB reassembly SHA-256 exact match");
        }

        // 1 MiB @ 48 KiB -> 22 frames <= 49,152 B.
        var med = new byte[1024 * 1024];
        for (int i = 0; i < med.Length; i++) med[i] = (byte)(i % 199);
        var frames48 = H7TwoLaneP2pService.ChunkMessage(
            H7BinMsgType.ActivationTensor, med, streamId: 10u, startSeq: 0u, targetWireBytes: 48 * 1024);
        Check(frames48.Count == 22, "W12 H7: 1 MiB @ 48 KiB produces 22 frames");
        Check(frames48.All(f => f.Length <= 49152), "W12 H7: all 22 frames <= 49152 B");
        var reasmMed = new H7ChunkReassembler();
        byte[] medOut = null;
        for (int i = 0; i < frames48.Count; i++)
            medOut = reasmMed.Push(H7TwoLaneP2pService.DecodeBinFrame(frames48[i], expectedSeq: (uint)i));
        using (var sha = SHA256.Create()) {
            Check(medOut != null && W12Hex(sha.ComputeHash(medOut)) == W12Hex(sha.ComputeHash(med)),
                "W12 H7: 1 MiB 48 KiB reassembly SHA-256 exact match");
        }

        // Out-of-order chunk aborts and zeroizes internal buffer in place.
        var reasm2 = new H7ChunkReassembler();
        reasm2.Push(f0);
        byte[] savedBuf = reasm2.ActiveBufferSnapshotRef;
        Check(savedBuf != null && savedBuf.Any(b => b != 0), "W12 H7: partial buffer holds non-zero bytes before abort");
        Check(W12Catch<H7ProtocolException>(() => reasm2.Push(H7TwoLaneP2pService.DecodeBinFrame(frames60[2])))?.Code == "bin_chunk_out_of_order",
            "W12 H7: out-of-order chunk rejected");
        Check(savedBuf.All(b => b == 0), "W12 H7: out-of-order abort zeroizes ZERO_ARCHIVE buffer");
        Check(!reasm2.HasActiveBuffer, "W12 H7: reassembler cleared after abort");

        // Interleaved single frame mid-reassembly also aborts and zeroizes.
        var reasm3 = new H7ChunkReassembler();
        reasm3.Push(f0);
        byte[] savedBuf3 = reasm3.ActiveBufferSnapshotRef;
        var single = H7TwoLaneP2pService.DecodeBinFrame(
            H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.HeartbeatProbe, new byte[] { 1 }, 9u, 0u));
        Check(W12Catch<H7ProtocolException>(() => reasm3.Push(single))?.Code == "bin_interleaved_chunk",
            "W12 H7: interleaved unchunked frame rejected mid-reassembly");
        Check(savedBuf3.All(b => b == 0), "W12 H7: interleaved abort zeroizes ZERO_ARCHIVE buffer");

        // Cap enforcement.
        var tinyReasm = new H7ChunkReassembler(maxReassembledBytes: 100);
        Check(W12Catch<H7ProtocolException>(() => tinyReasm.Push(f0))?.Code == "bin_reassembled_too_large",
            "W12 H7: reassembler rejects payload exceeding maxReassembledBytes");
    }

    // -------------------------------------------------------------------------
    // Test 5: Sub-headers (Token 4 B, Activation 24 B, Audio 16 B)
    // -------------------------------------------------------------------------

    static void CheckW12H7SubHeaders()
    {
        byte[] encTok = H7TwoLaneP2pService.EncodeTokenSubHdr(new H7TokenDeltaSubHdr(H7TokenChannel.ToolCallDelta, 12, 3));
        Check(encTok.Length == 4, "W12 H7: token subhdr is 4 B");
        H7TokenDeltaSubHdr decTok;
        byte[] tokBody;
        H7TwoLaneP2pService.DecodeTokenSubHdr(W12Concat(encTok, Encoding.ASCII.GetBytes("abc")), out decTok, out tokBody);
        Check(decTok.Channel == H7TokenChannel.ToolCallDelta && decTok.MetaLen == 12 && decTok.Reserved == 3 &&
              Encoding.ASCII.GetString(tokBody) == "abc", "W12 H7: token subhdr roundtrips");
        Check(W12Catch<H7ProtocolException>(() => {
            H7TokenDeltaSubHdr s; byte[] b; H7TwoLaneP2pService.DecodeTokenSubHdr(new byte[] { 99, 0, 0, 0 }, out s, out b);
        })?.Code == "bin_bad_token_channel", "W12 H7: rejects unknown token channel");

        int tBytes = H7TwoLaneP2pService.ComputeActivationTensorBytes(4, 2048, H7ActDtype.Int8AbsmaxPerTok);
        Check(tBytes == 4 * (4 + 2048), "W12 H7: INT8 absmax tensor bytes exact (8208 B)");
        Check(H7TwoLaneP2pService.ComputeActivationTensorBytes(2, 1024, H7ActDtype.Bf16) == 4096, "W12 H7: BF16 tensor bytes exact");
        Check(H7TwoLaneP2pService.ComputeActivationTensorBytes(2, 1024, H7ActDtype.Fp32) == 8192, "W12 H7: FP32 tensor bytes exact");

        var actHdr = new H7ActivationSubHdr {
            LayerFrom = 17, LayerTo = 18, BatchM = 4, HiddenDim = 2048,
            SeqPos = 128, ActDtype = H7ActDtype.Int8AbsmaxPerTok, SpecK = 4,
            Flags = 0, TensorBytes = (uint)tBytes, StepId = 9
        };
        byte[] encAct = H7TwoLaneP2pService.EncodeActivationSubHdr(actHdr);
        Check(encAct.Length == 24, "W12 H7: activation subhdr is 24 B");
        var tensor = new byte[tBytes];
        for (int i = 0; i < tensor.Length; i++) tensor[i] = 0x42;
        H7ActivationSubHdr decAct;
        byte[] decTensor;
        H7TwoLaneP2pService.DecodeActivationSubHdr(W12Concat(encAct, tensor), out decAct, out decTensor);
        Check(decAct.LayerFrom == 17 && decAct.LayerTo == 18 && decAct.BatchM == 4 && decAct.HiddenDim == 2048 &&
              decAct.SeqPos == 128 && decAct.ActDtype == H7ActDtype.Int8AbsmaxPerTok && decAct.SpecK == 4 &&
              decAct.TensorBytes == (uint)tBytes && decAct.StepId == 9 && decTensor.Length == tBytes,
            "W12 H7: activation subhdr roundtrips");
        Check(W12Catch<H7ProtocolException>(() => {
            H7ActivationSubHdr s; byte[] b; H7TwoLaneP2pService.DecodeActivationSubHdr(W12Concat(encAct, new byte[tBytes - 1]), out s, out b);
        })?.Code == "act_payload_len_mismatch", "W12 H7: rejects truncated activation tensor payload");
        byte[] badSpecK = (byte[])encAct.Clone();
        badSpecK[13] = 17;
        Check(W12Catch<H7ProtocolException>(() => {
            H7ActivationSubHdr s; byte[] b; H7TwoLaneP2pService.DecodeActivationSubHdr(W12Concat(badSpecK, tensor), out s, out b);
        })?.Code == "act_bad_spec_k", "W12 H7: rejects spec_k > 16");

        var audHdr = new H7AudioSubHdr {
            SampleRate = 24000, Codec = H7AudioCodec.PcmF32Le, Channels = 1, FrameMs = 20, PtsUs = 1234567UL
        };
        byte[] encAud = H7TwoLaneP2pService.EncodeAudioSubHdr(audHdr);
        Check(encAud.Length == 16, "W12 H7: audio subhdr is 16 B");
        H7AudioSubHdr decAud;
        byte[] pcm;
        H7TwoLaneP2pService.DecodeAudioSubHdr(W12Concat(encAud, new byte[32]), out decAud, out pcm);
        Check(decAud.SampleRate == 24000 && decAud.Codec == H7AudioCodec.PcmF32Le &&
              decAud.Channels == 1 && decAud.FrameMs == 20 && decAud.PtsUs == 1234567UL && pcm.Length == 32,
            "W12 H7: audio subhdr roundtrips");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EncodeAudioSubHdr(new H7AudioSubHdr {
            SampleRate = 44100, Codec = H7AudioCodec.Opus, Channels = 1, FrameMs = 20
        }))?.Code == "audio_bad_sample_rate", "W12 H7: rejects 44100 Hz sample rate");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EncodeAudioSubHdr(new H7AudioSubHdr {
            SampleRate = 16000, Codec = H7AudioCodec.PcmS16Le, Channels = 3, FrameMs = 20
        }))?.Code == "audio_bad_channels", "W12 H7: rejects 3 audio channels");
    }

    // -------------------------------------------------------------------------
    // Test 6: bufferedAmount hysteresis & 32-bit modular credit wraparound
    // -------------------------------------------------------------------------

    static void CheckW12H7BackpressureAndCreditWrap32()
    {
        var gate = new H7BufferedAmountGate();
        Check(gate.LowThreshold == 262144 && gate.HighWater == 1048576, "W12 H7: default thresholds 256 KiB / 1 MiB");
        Check(gate.CanSend(1048576), "W12 H7: 1 MiB stays unpaused");
        Check(!gate.CanSend(1048577), "W12 H7: 1 MiB + 1 pauses");
        Check(gate.PauseEvents == 1, "W12 H7: pause event counted");
        Check(!gate.CanSend(524288), "W12 H7: stays paused at 512 KiB");
        Check(!gate.CanSend(262145), "W12 H7: stays paused at 256 KiB + 1");
        Check(gate.CanSend(262144), "W12 H7: resumes at 256 KiB");
        Check(gate.ResumeEvents == 1, "W12 H7: resume event counted");
        Check(W12Catch<H7ProtocolException>(() => gate.Update(-1))?.Code == "bin_bad_buffered_amount",
            "W12 H7: rejects negative bufferedAmount");
        Check(W12Catch<H7ProtocolException>(() => new H7BufferedAmountGate(500, 500))?.Code == "bin_bad_backpressure_cfg",
            "W12 H7: rejects high <= low thresholds");

        var fc = new H7CreditFlowController(100000u);
        fc.BytesSent = 0xFFFFFFF0u;
        fc.PeerCreditAck = 0xFFFFFFF0u;
        Check(fc.CanSend(60000, bufferedAmount: 0), "W12 H7: credit allows send at wrap edge");
        Check(!fc.CanSend(60000, bufferedAmount: 1048577), "W12 H7: credit blocks above bufferedAmount high-water");
        fc.OnSend(60000);
        Check(fc.InFlight() == 60000u, "W12 H7: modular 32-bit in_flight == 60000 after wrap");
        Check(!fc.CanSend(50000), "W12 H7: credit blocks send exceeding remaining window");
        Check(W12Catch<H7ProtocolException>(() => fc.OnSend(50000))?.Code == "bin_credit_exceeded",
            "W12 H7: OnSend throws bin_credit_exceeded");

        fc.OnConsume(24999u);
        Check(!fc.ShouldGrantCredit(), "W12 H7: below 25% threshold does not grant");
        fc.OnConsume(1u);
        Check(fc.ShouldGrantCredit(), "W12 H7: 25% consumed triggers credit grant");
        Check(fc.MarkCreditGranted() == 25000u && !fc.ShouldGrantCredit(), "W12 H7: MarkCreditGranted resets delta");

        fc.OnPeerCreditAck(unchecked(0xFFFFFFF0u + 60000u));
        Check(fc.InFlight() == 0u, "W12 H7: wraparound credit ack clears in_flight");
        Check(W12Catch<H7ProtocolException>(() => fc.OnPeerCreditAck(unchecked(fc.BytesSent + 1u)))?.Code == "bin_bad_credit_ack",
            "W12 H7: rejects bogus credit ack past bytes_sent");
    }

    // -------------------------------------------------------------------------
    // Test 7: Heartbeat stall monitor, SDK grace hold & quarantine
    // -------------------------------------------------------------------------

    static void CheckW12H7HeartbeatStallAndQuarantine()
    {
        var mon = new H7StallMonitor();
        Check(mon.Tick(500.0, missedPing: true) == H7LinkState.StallSuspect, "W12 H7: miss 1 @ 500ms -> StallSuspect");
        Check(mon.Tick(1000.0, missedPing: true) == H7LinkState.StallSuspect, "W12 H7: miss 2 @ 1000ms -> StallSuspect");
        Check(mon.Tick(1500.0, missedPing: true) == H7LinkState.Rebuilding, "W12 H7: miss 3 @ 1500ms -> Rebuilding");

        var mon2 = new H7StallMonitor();
        Check(mon2.Tick(500.0, missedPing: true) == H7LinkState.StallSuspect, "W12 H7: miss 1 -> StallSuspect");
        mon2.OnSdkReconnecting();
        Check(mon2.Tick(2000.0, missedPing: true) == H7LinkState.SdkReconnecting, "W12 H7: SDK reconnect blocks rebuild");
        Check(mon2.Tick(5000.0, missedPing: true) == H7LinkState.SdkReconnecting, "W12 H7: SDK reconnect continues holding");
        mon2.OnSdkReconnectComplete(5000.0);
        Check(mon2.Tick(6499.0) == H7LinkState.GraceHold, "W12 H7: GraceHold active before +1500ms");
        Check(mon2.Tick(6500.0) == H7LinkState.Rebuilding, "W12 H7: GraceHold expires at +1500ms -> Rebuilding");

        // Rebuild #2 via LAN PP silent x-bin stall > max(250 ms, 4*SRTT)
        mon2.State = H7LinkState.Ready;
        Check(mon2.Tick(7000.0, streamActive: true, xbinIdleMs: 260.0, srttMs: 1.0, isLanPp: true) == H7LinkState.Rebuilding,
            "W12 H7: LAN PP silent x-bin stall triggers rebuild");
        // Rebuild #3 within 60s -> Quarantined (10s backoff)
        mon2.State = H7LinkState.Ready;
        mon2.MissedPings = 2;
        Check(mon2.Tick(8000.0, missedPing: true) == H7LinkState.Quarantined, "W12 H7: 3rd rebuild within 60s -> Quarantined");
        Check(mon2.Tick(17999.0) == H7LinkState.Quarantined, "W12 H7: stays quarantined before 10s backoff");
        Check(mon2.Tick(18000.0) == H7LinkState.Ready, "W12 H7: clears quarantine after 10s backoff");
    }

    // -------------------------------------------------------------------------
    // Test 8: USAGE_ONLY & zero-retry-after-first-token hard abort
    // -------------------------------------------------------------------------

    static void CheckW12H7FirstTokenHardAbortAndUsageOnly()
    {
        byte[] usagePayload = W12Concat(
            H7TwoLaneP2pService.EncodeTokenSubHdr(new H7TokenDeltaSubHdr(H7TokenChannel.UsageOnly)),
            Encoding.ASCII.GetBytes("{}"));
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.EncodeBinFrame(
            H7BinMsgType.TokenDelta, usagePayload, 1u, 0u, flags: H7BinFlags.CrcEnabled | H7BinFlags.FirstToken))?.Code == "bin_usage_cannot_commit",
            "W12 H7: usage_only cannot set FIRST_TOKEN flag");

        var p1 = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict("peer_a", warmPrefixes: new[] { W12Prefix1 }), "host", 0.4);
        var p2 = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict("peer_b"), "host", 0.6);
        var fsm = new H7RequestStreamFsm(W12MakeReq(), maxAttempts: 3);
        var d0 = fsm.Dispatch(new[] { p1, p2 }, 1000);
        Check(d0.PeerId == "peer_a", "W12 H7: FT05 initial dispatch selects warm peer_a");
        fsm.OnAccept();
        fsm.OnProgress();
        var usageFrame = H7TwoLaneP2pService.DecodeBinFrame(
            H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.TokenDelta, usagePayload, 1u, 0u));
        Check(fsm.OnBinFrame(usageFrame).Action == "noop" && !fsm.FirstTokenCommitted,
            "W12 H7: progress and usage_only do not commit first token");

        // Pre-commit failover succeeds.
        var dRetry = fsm.OnPeerFailure(new[] { p1, p2 }, 1100, "stall");
        Check(dRetry.Action == "retry" && dRetry.PeerId == "peer_b" && dRetry.CancelPeerId == "peer_a",
            "W12 H7: FT05 pre-first-token drop retries on peer_b");
        fsm.OnAccept();
        byte[] textPayload = W12Concat(
            H7TwoLaneP2pService.EncodeTokenSubHdr(new H7TokenDeltaSubHdr(H7TokenChannel.Text)),
            Encoding.ASCII.GetBytes("ok"));
        var tokFrame = H7TwoLaneP2pService.DecodeBinFrame(
            H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.TokenDelta, textPayload, 3u, 0u, flags: H7BinFlags.CrcEnabled | H7BinFlags.FirstToken));
        Check(fsm.OnBinFrame(tokFrame).Action == "forward" && fsm.FirstTokenCommitted,
            "W12 H7: Text delta commits first token");
        var endFrame = H7TwoLaneP2pService.DecodeBinFrame(
            H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.StreamEnd, Encoding.ASCII.GetBytes("{}"), 3u, 1u));
        Check(fsm.OnBinFrame(endFrame).Action == "complete" && fsm.State == H7StreamState.Completed,
            "W12 H7: STREAM_END completes stream");

        // Post-first-token hard abort on Reasoning + ToolCallDelta.
        foreach (var ch in new[] { H7TokenChannel.Reasoning, H7TokenChannel.ToolCallDelta }) {
            var fsm2 = new H7RequestStreamFsm(W12MakeReq(), maxAttempts: 3);
            fsm2.Dispatch(new[] { p1, p2 }, 1000);
            fsm2.OnAccept();
            byte[] pLoad = W12Concat(
                H7TwoLaneP2pService.EncodeTokenSubHdr(new H7TokenDeltaSubHdr(ch)),
                Encoding.ASCII.GetBytes("tok"));
            var fr = H7TwoLaneP2pService.DecodeBinFrame(
                H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.TokenDelta, pLoad, 1u, 0u));
            fsm2.OnBinFrame(fr);
            Check(fsm2.FirstTokenCommitted, "W12 H7: FT06 " + ch + " commits first token");

            var abortDec = fsm2.OnPeerFailure(new[] { p1, p2 }, 1200, "peer_disconnect");
            Check(abortDec.Action == "hard_abort" && abortDec.State == H7StreamState.HardAbort && !abortDec.SpliceAllowed,
                "W12 H7: FT06 post-first-token failure triggers irreversible hard_abort (" + ch + ")");
            Check(W12Catch<H7ProtocolException>(() => fsm2.Dispatch(new[] { p2 }, 1201))?.Code == "retry_after_first_token_forbidden",
                "W12 H7: FT06 re-dispatch forbidden after first token (" + ch + ")");
        }

        // STREAM_ABORT after commit also hard-aborts.
        var fsm3 = new H7RequestStreamFsm(W12MakeReq(), maxAttempts: 3);
        fsm3.Dispatch(new[] { p1, p2 }, 1000);
        fsm3.OnAccept();
        fsm3.OnBinFrame(tokFrame);
        var streamAbort = H7TwoLaneP2pService.DecodeBinFrame(
            H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.StreamAbort, Array.Empty<byte>(), 1u, 1u));
        Check(fsm3.OnBinFrame(streamAbort).Action == "hard_abort", "W12 H7: STREAM_ABORT after commit hard-aborts");
    }

    // -------------------------------------------------------------------------
    // Test 9: Localhost 127.0.0.1:0 loopback transient drop + rebuild <= 500 ms
    // -------------------------------------------------------------------------

    static void W12LoopbackSend(NetworkStream ns, byte[] data)
    {
        // TEST-ONLY 4-byte LE length prefix for TCP stream framing (NOT part of arcane-bin v2 header).
        byte[] len = BitConverter.GetBytes(data.Length);
        ns.Write(len, 0, 4);
        ns.Write(data, 0, data.Length);
        ns.Flush();
    }

    static byte[] W12LoopbackRecv(NetworkStream ns)
    {
        var lenBuf = new byte[4];
        int got = 0;
        while (got < 4) {
            int n = ns.Read(lenBuf, got, 4 - got);
            if (n <= 0) throw new EndOfStreamException();
            got += n;
        }
        int total = BitConverter.ToInt32(lenBuf, 0);
        var body = new byte[total];
        got = 0;
        while (got < total) {
            int n = ns.Read(body, got, total - got);
            if (n <= 0) throw new EndOfStreamException();
            got += n;
        }
        return body;
    }

    static void CheckW12H7TransientDropRebuildLoopback()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var session = new H7TransientDropSession(initialGenerationId: 1);

            TcpClient cliCtrl = null, cliBin = null, srvCtrl = null, srvBin = null;
            Action openPair = () => {
                var a1 = Task.Run(() => listener.AcceptTcpClient());
                cliCtrl = new TcpClient();
                cliCtrl.NoDelay = true;
                cliCtrl.Connect(IPAddress.Loopback, port);
                srvCtrl = a1.Result;

                var a2 = Task.Run(() => listener.AcceptTcpClient());
                cliBin = new TcpClient();
                cliBin.NoDelay = true;
                cliBin.Connect(IPAddress.Loopback, port);
                srvBin = a2.Result;
            };
            Action closePair = () => {
                if (cliCtrl != null) { cliCtrl.Close(); cliCtrl = null; }
                if (cliBin != null) { cliBin.Close(); cliBin = null; }
                if (srvCtrl != null) { srvCtrl.Close(); srvCtrl = null; }
                if (srvBin != null) { srvBin.Close(); srvBin = null; }
            };

            try {
                openPair();
                // Send partial ZERO_ARCHIVE chunk over arcane-bin loopback lane.
                var payload = new byte[120000];
                for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i % 251);
                var chunks = H7TwoLaneP2pService.ChunkMessage(
                    H7BinMsgType.ActivationTensor, payload, 1u, 0u,
                    flags: H7BinFlags.CrcEnabled | H7BinFlags.ZeroArchive);
                W12LoopbackSend(cliBin.GetStream(), chunks[0]);
                byte[] rx0 = W12LoopbackRecv(srvBin.GetStream());
                session.Reassembler.Push(H7TwoLaneP2pService.DecodeBinFrame(rx0, expectedSeq: 0u));
                Check(session.Reassembler.HasActiveBuffer, "W12 H7 loopback: partial chunk buffered before drop");

                var rep = session.OnTransientDropAndRebuild(closePair, openPair);
                Check(rep.DroppedSeen && rep.BufferZeroized, "W12 H7 loopback: drop zeroized partial ZERO_ARCHIVE buffer");
                Check(rep.PartialFramesBeforeDrop == 1 && rep.ReplayedFramesAfterRebuild == 0,
                    "W12 H7 loopback: zero replayed frames after rebuild");
                Check(rep.PreviousGenerationId == 1 && rep.NewGenerationId == 2,
                    "W12 H7 loopback: generation id incremented on rebuild");
                Check(rep.Under500MsTarget && rep.RebuildMs <= 500.0,
                    "W12 H7 loopback: transient drop + rebuild <= 500 ms");

                // Fresh two-lane exchange succeeds cleanly.
                byte[] hb = H7TwoLaneP2pService.EncodeBinFrame(
                    H7BinMsgType.HeartbeatProbe, Encoding.ASCII.GetBytes("ok"), 2u, 0u);
                W12LoopbackSend(cliCtrl.GetStream(), hb);
                byte[] rxHb = W12LoopbackRecv(srvCtrl.GetStream());
                var decHb = H7TwoLaneP2pService.DecodeBinFrame(rxHb, expectedSeq: 0u);
                Check(decHb.MsgType == H7BinMsgType.HeartbeatProbe && Encoding.ASCII.GetString(decHb.Payload) == "ok",
                    "W12 H7 loopback: fresh 2-lane frame exchange succeeds post-rebuild");
            } finally {
                closePair();
            }
        } finally {
            listener.Stop();
        }
    }

    // -------------------------------------------------------------------------
    // Test 10: BOM reader (UTF-32 rejected before UTF-16LE) & cross-drive path
    // -------------------------------------------------------------------------

    static void CheckW12H7BomUtf32RejectAndPathWithin()
    {
        const string sample = "{\"hello\":\"caf\u00e9-\u65e5\u672c\u8a9e\"}";
        Check(H7TwoLaneP2pService.DecodeTextBomAware(Encoding.UTF8.GetBytes(sample)) == sample, "W12 H7: decodes UTF-8");
        Check(H7TwoLaneP2pService.DecodeTextBomAware(W12WithBom(new byte[] { 0xEF, 0xBB, 0xBF }, Encoding.UTF8, sample)) == sample,
            "W12 H7: decodes UTF-8-SIG");
        Check(H7TwoLaneP2pService.DecodeTextBomAware(W12WithBom(new byte[] { 0xFF, 0xFE }, Encoding.Unicode, sample)) == sample,
            "W12 H7: decodes UTF-16LE");
        Check(H7TwoLaneP2pService.DecodeTextBomAware(W12WithBom(new byte[] { 0xFE, 0xFF }, Encoding.BigEndianUnicode, sample)) == sample,
            "W12 H7: decodes UTF-16BE");

        // UTF-32LE begins with FF FE (same 2-byte prefix as UTF-16LE) -> MUST reject first.
        byte[] u32le = W12WithBom(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }, new UTF32Encoding(false, false), sample);
        byte[] u32be = W12WithBom(new byte[] { 0x00, 0x00, 0xFE, 0xFF }, new UTF32Encoding(true, false), sample);
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeTextBomAware(u32le))?.Code == "io_unsupported_utf32",
            "W12 H7: rejects UTF-32LE before UTF-16LE");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeTextBomAware(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }))?.Code == "io_unsupported_utf32",
            "W12 H7: rejects empty UTF-32LE");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeTextBomAware(u32be))?.Code == "io_unsupported_utf32",
            "W12 H7: rejects UTF-32BE");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeTextBomAware(new byte[] { 0xFF, 0xFE, 0x61, 0x62, 0x63 }))?.Code == "io_invalid_encoding",
            "W12 H7: rejects odd-byte UTF-16LE");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.DecodeTextBomAware(new byte[64], maxBytes: 32))?.Code == "io_file_too_large",
            "W12 H7: rejects oversized BOM input");

        // Cross-drive and traversal path containment.
        Check(H7TwoLaneP2pService.IsPathWithin(@"C:\root", @"C:\root\sub\file.json"), "W12 H7: IsPathWithin allows child");
        Check(!H7TwoLaneP2pService.IsPathWithin(@"C:\root", @"C:\root\..\outside.json"), "W12 H7: IsPathWithin blocks traversal");
        Check(!H7TwoLaneP2pService.IsPathWithin(@"C:\root", @"D:\root\x"), "W12 H7: IsPathWithin returns false across drives without throwing");

        // Pure-ASCII JSON escaping & NaN rejection.
        string asc = H7TwoLaneP2pService.DumpsJsonAscii(new Dictionary<string, object> { ["msg"] = "caf\u00e9 \u4e2d\u6587 \u2014 ok" });
        Check(asc.All(c => c < 128) && asc.Contains("\\u00e9") && asc.Contains("\\u4e2d\\u6587"),
            "W12 H7: DumpsJsonAscii escapes non-ASCII strictly");
        Check(W12Catch<ArgumentException>(() => H7TwoLaneP2pService.DumpsJsonAscii(new Dictionary<string, object> { ["bad"] = double.NaN })) != null,
            "W12 H7: DumpsJsonAscii rejects NaN");
    }

    // -------------------------------------------------------------------------
    // Test 11: H7 FT-01 capability validation
    // -------------------------------------------------------------------------

    static void CheckW12H7CapabilityValidationFT01()
    {
        var cap = H7TwoLaneP2pService.ValidateCapability(
            H7TwoLaneP2pService.DumpsJsonAscii(W12MakeCapDict(warmPrefixes: new[] { W12Prefix1, W12Prefix2 })),
            "host", 0.35, 1000);
        Check(cap.Schema == "arcane-cap-v1" && cap.PrivacyMode == H7PrivacyMode.Tier0PinnedLan && cap.ZeroArchive &&
              cap.LatencyClass == H7LatencyClass.LanSub1ms && cap.Warnings.Length == 0,
            "W12 H7: FT01 valid capability roundtrips cleanly");
        Check(!cap.IsExpired(10000) && cap.IsExpired(46000), "W12 H7: FT01 TTL expiration check exact");

        var bigCap = W12MakeCapDict();
        bigCap["padding"] = new string('x', 17000);
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateCapability(bigCap))?.Code == "cap_oversized",
            "W12 H7: FT01 rejects > 16 KiB capability");

        var spoofCap = H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict(latencyClass: "lan_sub1ms"), localIceType: "relay", localSrttMs: 0.2);
        Check(spoofCap.LatencyClass == H7LatencyClass.RelayTurn &&
              spoofCap.Warnings.Any(w => w.Contains("latency_class_spoof_overridden")),
            "W12 H7: FT01 overrides spoofed latency over TURN");

        foreach (object badZa in new object[] { 1, "true", new object[0] }) {
            var zaCap = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict(zeroArchive: badZa));
            Check(!zaCap.ZeroArchive, "W12 H7: FT01 non-bool zeroArchive fails closed to false");
        }
        var missingZaCap = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict(includeZeroArchive: false));
        Check(!missingZaCap.ZeroArchive, "W12 H7: FT01 missing zeroArchive fails closed to false");

        var unknownPriv = H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict(privacyMode: "super_secret_magic", pausedReason: "maintenance_xyz"));
        Check(unknownPriv.PrivacyMode == H7PrivacyMode.Tier2USplitSwarm && unknownPriv.Quota.PausedReason == "unknown_paused",
            "W12 H7: FT01 unknown privacyMode and pausedReason fail closed");

        var t0NoFp = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict(privacyMode: "tier0_pinned_lan", certFp: null));
        Check(t0NoFp.PrivacyMode == H7PrivacyMode.Tier1TrustedRoom,
            "W12 H7: FT01 tier0 without cert_fp downgrades to tier1");

        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict(weightDtypeTag: "fp4_vendor_x")))?.Code == "cap_unsupported_dtype",
            "W12 H7: FT01 rejects unsupported dtype");

        var dModels = W12MakeCapDict();
        dModels["activeModels"] = Enumerable.Range(0, 20)
            .Select(i => (object)new Dictionary<string, object> {
                ["id"] = "m" + i, ["weightDtypeTag"] = "int4_sym", ["modelSha256"] = W12ModelSha
            }).ToArray();
        var capM = H7TwoLaneP2pService.ValidateCapability(dModels);
        Check(capM.ActiveModels.Length == 16 && capM.Warnings.Any(w => w.Contains("active_models_truncated")),
            "W12 H7: FT01 truncates activeModels to 16");

        var dPref = W12MakeCapDict(warmPrefixes: Enumerable.Range(0, 80).Select(i => i.ToString("x32")).ToArray());
        var capP = H7TwoLaneP2pService.ValidateCapability(dPref);
        Check(capP.ActiveModels[0].WarmPrefixHashes.Length == 64 && capP.Warnings.Any(w => w.Contains("prefix_hashes_truncated")),
            "W12 H7: FT01 truncates warmPrefixHashes to 64");

        var badCidrCap = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict(lanCidrs: new[] { "192.168.1.0/24", "not-a-cidr" }));
        Check(badCidrCap.Trust.LanCidrs.Length == 1 && badCidrCap.Warnings.Any(w => w.Contains("invalid_cidr_dropped")),
            "W12 H7: FT01 drops invalid CIDR with warning");

        var noShaCap = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict(modelSha: null));
        Check(!noShaCap.ActiveModels[0].PpEligible, "W12 H7: FT01 missing modelSha256 disables PP eligibility");

        Check(H7TwoLaneP2pService.CheckDtypePairCompatible("fp8_e4m3fn", "fp8_e4m3fn"), "W12 H7: same fp8 dtype compatible");
        Check(!H7TwoLaneP2pService.CheckDtypePairCompatible("fp8_e4m3fn", "fp8_e4m3fnuz"), "W12 H7: fp8 E4M3FN vs FNUZ blocked");
        Check(!H7TwoLaneP2pService.CheckDtypePairCompatible("mxfp4", "nvfp4"), "W12 H7: MXFP4 vs NVFP4 blocked");
        Check(!H7TwoLaneP2pService.CheckDtypePairCompatible("unknown_fp4", "unknown_fp4"), "W12 H7: unknown dtype blocked");
    }

    // -------------------------------------------------------------------------
    // Test 12: Prefix-sticky HRW router, zero-archive routing & U-split k>=4
    // -------------------------------------------------------------------------

    static void CheckW12H7RouterAndStickyHrwFT05ToFT08()
    {
        string h1 = H7TwoLaneP2pService.SaltedPrefixDigest(Encoding.ASCII.GetBytes("salt_a"), Encoding.ASCII.GetBytes("system prompt"));
        string h2 = H7TwoLaneP2pService.SaltedPrefixDigest(Encoding.ASCII.GetBytes("salt_b"), Encoding.ASCII.GetBytes("system prompt"));
        Check(h1.Length == 32 && h1 != h2, "W12 H7: salted HMAC-SHA256 prefix digest is 32-hex and salt-dependent");

        // BLAKE2b RFC 7693 sanity: empty string 64-byte digest prefix matches standard IV-derived constant.
        byte[] b2Empty = H7TwoLaneP2pService.ComputeBlake2b(Array.Empty<byte>(), 64);
        Check(W12Hex(b2Empty).StartsWith("786a02f742015903c6c6fd852552d272"),
            "W12 H7: BLAKE2b empty vector matches RFC 7693");
        Check(H7TwoLaneP2pService.HrwHash("sess_1", "peer_a") == H7TwoLaneP2pService.HrwHash("sess_1", "peer_a"),
            "W12 H7: HRW hash deterministic");
        Check(H7TwoLaneP2pService.HrwHash("sess_1", "peer_a") != H7TwoLaneP2pService.HrwHash("sess_1", "peer_b"),
            "W12 H7: HRW hash separates peers");

        var warmPeer = H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict("peer_warm", decodeTps: 150.0, warmPrefixes: new[] { W12Prefix1 }), "host", 0.5);
        var coldFast = H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict("peer_fast", decodeTps: 220.0, warmPrefixes: Array.Empty<string>()), "host", 0.5);
        var picked = H7TwoLaneP2pService.SelectPeer(new[] { coldFast, warmPeer }, W12MakeReq(), 1000, prevStickyPeer: "peer_warm");
        Check(picked != null && picked.PeerId == "peer_warm", "W12 H7: sticky override retains warm peer_warm");

        // FT-07 zero-archive routing + buffer zeroization.
        byte[] secretBuf = Encoding.ASCII.GetBytes("secret prompt bytes");
        H7TwoLaneP2pService.ZeroizeBuffer(secretBuf);
        Check(secretBuf.All(b => b == 0), "W12 H7: FT07 ZeroizeBuffer clears buffer");

        var nonZa = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict("peer_disk", zeroArchive: false), "host", 0.4);
        var zaPeer = H7TwoLaneP2pService.ValidateCapability(W12MakeCapDict("peer_shm", zeroArchive: true), "host", 0.4);
        Check(H7TwoLaneP2pService.SelectPeer(new[] { nonZa }, W12MakeReq(zeroArchive: true), 1000) == null,
            "W12 H7: FT07 blocks non-zero-archive peer");
        Check(H7TwoLaneP2pService.SelectPeer(new[] { nonZa, zaPeer }, W12MakeReq(zeroArchive: true), 1000)?.PeerId == "peer_shm",
            "W12 H7: FT07 routes to zero-archive peer");

        // FT-08 U-split k=2 rejected & tier2 blocked for tier0.
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateUsplitK(2))?.Code == "usplit_k_too_small",
            "W12 H7: FT08 rejects U-split k=2");
        Check(H7TwoLaneP2pService.ValidateUsplitK(4) == 4, "W12 H7: FT08 accepts U-split k=4");
        Check(W12Catch<H7ProtocolException>(() => H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict("peer_u", uSplitLocal: true, uSplitMinK: 2)))?.Code == "usplit_k_too_small",
            "W12 H7: FT08 capability with uSplitLocal=true k=2 rejected");

        var tier2Peer = H7TwoLaneP2pService.ValidateCapability(
            W12MakeCapDict("peer_t2", privacyMode: "tier2_usplit_swarm", certFp: null), "host", 0.5);
        var fsm = new H7RequestStreamFsm(W12MakeReq(requiredTier: H7PrivacyMode.Tier0PinnedLan));
        Check(fsm.Dispatch(new[] { tier2Peer }, 1000).Action == "reject_429",
            "W12 H7: FT08 tier2 peer blocked for tier0 request");
    }

    // -------------------------------------------------------------------------
    // Test 13: LAN PP Hamilton-rounding planner (54/26, measured speed, gates)
    // -------------------------------------------------------------------------

    static void CheckW12H7LanPipelinePlannerAndHamilton()
    {
        var b70 = W12MakePpPeer("b70", 29.5, 608.0);
        var rx = W12MakePpPeer("rx9060xt", 14.5, 320.0);
        var model = W12Make70bModel();
        var plan = H7TwoLaneP2pService.PlanLanPipeline(new[] { rx, b70 }, model, alpha: 0.0, useMeasuredSpeed: false);
        var counts = plan.CountsByPeer();
        Check(counts["b70"] == 54 && counts["rx9060xt"] == 26, "W12 H7 PP: exact 54/26 split for B70 32G + RX 9060 XT 16G");
        Check(plan.Stages[0].LayerStart == 0 && plan.Stages[0].LayerEnd == 53 && plan.Stages[0].HasEmbed,
            "W12 H7 PP: stage 0 holds embed layers 0..53");
        Check(plan.Stages[1].LayerStart == 54 && plan.Stages[1].LayerEnd == 79 && plan.Stages[1].HasLmHead,
            "W12 H7 PP: stage 1 holds lm_head layers 54..79");
        Check(plan.ActWireBytesBf16 == 10240 && plan.ActWireBytesInt8 == 5124,
            "W12 H7 PP: activation wire sizes BF16=10240 INT8=5124");
        Check(!plan.UsedMeasuredSpeed, "W12 H7 PP: nameplate mode flags UsedMeasuredSpeed=false");

        // measured_ms_per_layer overrides nameplate BW (0.172 vs 2.26 => 22/2 on 24L model).
        var b70Meas = W12MakePpPeer("b70", 31.0, 608.0, measuredMsPerLayer: 0.172);
        var rxMeas = W12MakePpPeer("rx9060xt", 15.0, 320.0, measuredMsPerLayer: 2.26);
        var small = new H7ModelPpProfile {
            TotalLayers = 24, PerLayerWeightGb = 0.03, PerLayerKvGbPerTok = 0.0,
            EmbedGb = 0.1, LmHeadGb = 0.1, TargetCtxTokens = 2048,
            ModelSha256 = W12ModelSha, TokenizerSha256 = W12TokSha,
            Quant = "Q4_K_M", WeightDtypeTag = "q4_k", HiddenDim = 896
        };
        var measPlan = H7TwoLaneP2pService.PlanLanPipeline(new[] { b70Meas, rxMeas }, small, useMeasuredSpeed: true);
        var mCounts = measPlan.CountsByPeer();
        Check(measPlan.UsedMeasuredSpeed && mCounts["b70"] == 22 && mCounts["rx9060xt"] == 2,
            "W12 H7 PP: measured_ms_per_layer overrides nameplate BW (22/2)");

        // Hard admission blocks.
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_turn", 14.5, 320.0, iceType: "relay", srttMs: 0.8) }, model))?.Code == "turn_relay_forbidden",
            "W12 H7 PP: TURN relay hard-blocked");
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_slow", 14.5, 320.0, srttMs: 12.0) }, model))?.Code == "rtt_exceeds_5ms",
            "W12 H7 PP: RTT >= 5 ms hard-blocked");
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_t1", 14.5, 320.0, privacyMode: H7PrivacyMode.Tier1TrustedRoom) }, model))?.Code == "pp_requires_tier0",
            "W12 H7 PP: tier1 peer blocked for LAN PP");
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_q", 14.5, 320.0, quant: "Q8_0") }, model))?.Code == "pp_quant_mismatch",
            "W12 H7 PP: quant mismatch blocked");
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_v1", 14.5, 320.0, wireVersion: 1) }, model))?.Code == "pp_wire_incompatible",
            "W12 H7 PP: wireVersion!=2 blocked");
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_msha", 14.5, 320.0, modelSha: "9999") }, model))?.Code == "pp_model_hash_mismatch",
            "W12 H7 PP: modelSha256 mismatch blocked");
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { b70, W12MakePpPeer("rx_tsha", 14.5, 320.0, tokSha: "9999") }, model))?.Code == "pp_tokenizer_mismatch",
            "W12 H7 PP: tokenizerSha256 mismatch blocked");

        var fp8Model = new H7ModelPpProfile {
            TotalLayers = 40, PerLayerWeightGb = 0.5, PerLayerKvGbPerTok = 0.0,
            EmbedGb = 0.4, LmHeadGb = 0.4, TargetCtxTokens = 1024,
            ModelSha256 = W12ModelSha, TokenizerSha256 = W12TokSha,
            Quant = "FP8", WeightDtypeTag = "fp8_e4m3fn"
        };
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] {
                W12MakePpPeer("p_fn", 16.0, 600.0, quant: "FP8", weightDtypeTag: "fp8_e4m3fn"),
                W12MakePpPeer("p_fnuz", 16.0, 600.0, quant: "FP8", weightDtypeTag: "fp8_e4m3fnuz")
            }, fp8Model))?.Code == "pp_dtype_incompatible",
            "W12 H7 PP: fp8_e4m3fn vs fp8_e4m3fnuz blocked");

        // Hamilton rounding 10 layers across 3 equal peers -> 4/3/3 summing to 10.
        var wf = H7TwoLaneP2pService.WaterfillPpLayers(
            new[] { "a", "b", "c" },
            10,
            new Dictionary<string, int> { ["a"] = 10, ["b"] = 10, ["c"] = 10 },
            new Dictionary<string, double> { ["a"] = 1.0, ["b"] = 1.0, ["c"] = 1.0 });
        var wfCounts = wf.Values.Select(iv => iv.End - iv.Start + 1).OrderBy(x => x).ToArray();
        Check(wfCounts.SequenceEqual(new[] { 3, 3, 4 }), "W12 H7 PP: Hamilton rounding produces 3/3/4");

        // Minimal hop count picks top 2 peers when 3 supplied.
        var tiny = W12MakePpPeer("tiny", 8.0, 200.0);
        var minHop = H7TwoLaneP2pService.PlanLanPipeline(new[] { tiny, rx, b70 }, model, useMeasuredSpeed: false);
        Check(minHop.Stages.Length == 2 && minHop.CountsByPeer()["b70"] == 54,
            "W12 H7 PP: minimal hop selection picks s=2 from 3 peers");

        // Insufficient pooled VRAM rejected.
        Check(W12Catch<H7PpAdmissionException>(() => H7TwoLaneP2pService.PlanLanPipeline(
            new[] { tiny, W12MakePpPeer("tiny2", 8.0, 200.0) }, model))?.Code == "insufficient_pooled_vram",
            "W12 H7 PP: insufficient pooled VRAM rejected");
    }

    // -------------------------------------------------------------------------
    // Test 14: U9 dual-env precedence, warn-once, threads, --json, empty-string
    // -------------------------------------------------------------------------

    static Func<string, string> W12DictGetter(IDictionary<string, string> map)
    {
        return k => {
            string v;
            return map.TryGetValue(k, out v) ? v : null;
        };
    }

    static void CheckW12U9DualEnvPrecedenceAndSuppression()
    {
        ArcaneEnvironmentCompat.ResetDeprecationWarnings();
        try {
            // Canonical beats legacy silently.
            var sw = new StringWriter();
            var both = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ARCANE_PROF"] = "0", ["B70_PROF"] = "1"
            };
            var rBoth = ArcaneEnvironmentCompat.LookupStrictSuffix("PROF", "default", getter: W12DictGetter(both), stderrWriter: sw);
            Check(rBoth.Value == "0" && rBoth.MatchedVariable == "ARCANE_PROF" && !rBoth.UsedLegacyFallback && sw.ToString() == "",
                "W12 U9: canonical ARCANE_PROF=0 beats B70_PROF=1 silently");

            // Empty string canonical beats legacy in dictionary raw:true mode.
            // (Win32 process-env note: SetEnvironmentVariable(k, "") deletes the var on Windows, so test via dictionary getter.)
            var emptyEnv = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ARCANE_LOG_LEVEL"] = "", ["B70_LOG_LEVEL"] = "debug"
            };
            var rEmpty = ArcaneEnvironmentCompat.LookupStrictSuffix("LOG_LEVEL", "info", getter: W12DictGetter(emptyEnv), stderrWriter: sw);
            Check(rEmpty.Value == "" && rEmpty.MatchedVariable == "ARCANE_LOG_LEVEL" && sw.ToString() == "",
                "W12 U9: empty-string ARCANE_LOG_LEVEL=\"\" beats B70_LOG_LEVEL=\"debug\" (raw:true)");

            // Legacy fallback warns ONCE per key.
            var leg = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["B70_HOST_CACHE_MB"] = "2048", ["B70_OFFLINE"] = "1"
            };
            var swLeg = new StringWriter();
            var l1 = ArcaneEnvironmentCompat.LookupStrictSuffix("HOST_CACHE_MB", getter: W12DictGetter(leg), stderrWriter: swLeg);
            var l2 = ArcaneEnvironmentCompat.LookupStrictSuffix("HOST_CACHE_MB", getter: W12DictGetter(leg), stderrWriter: swLeg);
            var l3 = ArcaneEnvironmentCompat.LookupStrictSuffix("OFFLINE", getter: W12DictGetter(leg), stderrWriter: swLeg);
            var l4 = ArcaneEnvironmentCompat.LookupStrictSuffix("OFFLINE", getter: W12DictGetter(leg), stderrWriter: swLeg);
            var lines = swLeg.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            Check(l1.Value == "2048" && l2.Value == "2048" && l3.Value == "1" && l4.Value == "1" && lines.Length == 2,
                "W12 U9: legacy fallback emits exactly one notice per key");
            Check(lines[0] == "[DEPRECATED] B70_HOST_CACHE_MB is deprecated; use ARCANE_HOST_CACHE_MB instead.",
                "W12 U9: exact deprecation message format for B70_HOST_CACHE_MB");
            Check(lines[1] == "[DEPRECATED] B70_OFFLINE is deprecated; use ARCANE_OFFLINE instead.",
                "W12 U9: exact deprecation message format for B70_OFFLINE");

            // Unset returns default silently.
            var swUnset = new StringWriter();
            var rUnset = ArcaneEnvironmentCompat.LookupStrictSuffix("NO_SUCH_KEY", "fallback", getter: W12DictGetter(new Dictionary<string, string>()), stderrWriter: swUnset);
            Check(rUnset.Value == "fallback" && rUnset.MatchedVariable == null && swUnset.ToString() == "",
                "W12 U9: unset key returns default silently");

            // Suppression: quiet:true, ARCANE_QUIET_DEPRECATIONS=1, --json, --json=true (without consuming slot!).
            var df2 = new Dictionary<string, string>(StringComparer.Ordinal) { ["B70_DF2_ATTN_FAST"] = "1" };
            var swSup = new StringWriter();
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", quiet: true, getter: W12DictGetter(df2), stderrWriter: swSup);
            var df2Quiet = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["B70_DF2_ATTN_FAST"] = "1", ["ARCANE_QUIET_DEPRECATIONS"] = "1"
            };
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", getter: W12DictGetter(df2Quiet), stderrWriter: swSup);
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", argv: new[] { "doctor", "--json" }, getter: W12DictGetter(df2), stderrWriter: swSup);
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", argv: new[] { "doctor", "--json=true" }, getter: W12DictGetter(df2), stderrWriter: swSup);
            Check(swSup.ToString() == "", "W12 U9: quiet/env/--json/--json=true suppress without emitting");

            // --json=false, --json=0, -- --json, ARCANE_QUIET_DEPRECATIONS=0 do NOT suppress.
            var swEmit = new StringWriter();
            var df2Zero = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["B70_DF2_ATTN_FAST"] = "1", ["ARCANE_QUIET_DEPRECATIONS"] = "0"
            };
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", argv: new[] { "run", "--", "--json" }, getter: W12DictGetter(df2Zero), stderrWriter: swEmit);
            Check(swEmit.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Length == 1,
                "W12 U9: -- --json and QUIET=0 do not suppress and emit once");

            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
            var swFalse = new StringWriter();
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", argv: new[] { "doctor", "--json=false" }, getter: W12DictGetter(df2), stderrWriter: swFalse);
            Check(swFalse.ToString().Length > 0, "W12 U9: --json=false does not suppress");

            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
            var swZero = new StringWriter();
            ArcaneEnvironmentCompat.LookupStrictSuffix("DF2_ATTN_FAST", argv: new[] { "doctor", "--json=0" }, getter: W12DictGetter(df2), stderrWriter: swZero);
            Check(swZero.ToString().Length > 0, "W12 U9: --json=0 does not suppress");

            // 4-thread concurrent warn-once check.
            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
            var concEnv = new Dictionary<string, string>(StringComparer.Ordinal) { ["B70_TP_P2P_HC_FUSED"] = "1" };
            var concWriter = TextWriter.Synchronized(new StringWriter());
            int badCount = 0;
            var threads = new Thread[4];
            for (int t = 0; t < threads.Length; t++) {
                threads[t] = new Thread(() => {
                    for (int i = 0; i < 100; i++) {
                        var res = ArcaneEnvironmentCompat.LookupStrictSuffix("TP_P2P_HC_FUSED", getter: W12DictGetter(concEnv), stderrWriter: concWriter);
                        if (res.Value != "1") Interlocked.Increment(ref badCount);
                    }
                });
                threads[t].Start();
            }
            for (int t = 0; t < threads.Length; t++) threads[t].Join();
            Check(badCount == 0 && concWriter.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Length == 1,
                "W12 U9: 4-thread concurrent reads emit exactly 1 deprecation warning");

            // Invalid suffix validation.
            Check(W12Catch<ArgumentException>(() => ArcaneEnvironmentCompat.LookupStrictSuffix("")) != null, "W12 U9: rejects empty suffix");
            Check(W12Catch<ArgumentException>(() => ArcaneEnvironmentCompat.LookupStrictSuffix("ARCANE_PROF")) != null, "W12 U9: rejects ARCANE_ prefix");
            Check(W12Catch<ArgumentException>(() => ArcaneEnvironmentCompat.LookupStrictSuffix("B70_PROF")) != null, "W12 U9: rejects B70_ prefix");

            // WarnLegacyCliInvocation once & cp1252/non-ASCII safe.
            var swCli = new StringWriter();
            Check(!ArcaneEnvironmentCompat.WarnLegacyCliInvocation(argv: new[] { "--json" }, stderrWriter: swCli),
                "W12 U9: WarnLegacyCliInvocation suppressed under --json");
            Check(ArcaneEnvironmentCompat.WarnLegacyCliInvocation(argv: Array.Empty<string>(), stderrWriter: swCli),
                "W12 U9: WarnLegacyCliInvocation emits once");
            Check(!ArcaneEnvironmentCompat.WarnLegacyCliInvocation(argv: Array.Empty<string>(), stderrWriter: swCli),
                "W12 U9: WarnLegacyCliInvocation suppresses second call");
            Check(swCli.ToString().Contains("'b70' is now 'arcane'"), "W12 U9: CLI notice message exact");

            using (var ms = new MemoryStream())
            using (var strictCp = new StreamWriter(ms, Encoding.GetEncoding(1252, new EncoderExceptionFallback(), new DecoderReplacementFallback("?")))) {
                strictCp.AutoFlush = true;
                Check(ArcaneEnvironmentCompat.WarnLegacyCliInvocation(
                    legacyName: "b70_\u2192_\u4e2d",
                    canonicalName: "arcane_\u03b1",
                    argv: Array.Empty<string>(),
                    stderrWriter: strictCp), "W12 U9: non-ASCII CLI notice survives strict cp1252 writer");
                string decoded = Encoding.GetEncoding(1252).GetString(ms.ToArray());
                Check(decoded.Contains("[DEPRECATED]") && decoded.Contains("?"), "W12 U9: cp1252 fallback replaces unencodable chars with '?'");
            }

            // Typed helpers on U9ArcaneEnvRenameService (delegating to ArcaneEnvironmentCompat).
            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
            var svc = new U9ArcaneEnvRenameService();
            var typedEnv = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ARCANE_BOOL_T"] = "True", ["ARCANE_BOOL_F"] = "0", ["ARCANE_BOOL_BAD"] = "maybe",
                ["B70_INT_OK"] = "1024", ["ARCANE_INT_BAD"] = "abc"
            };
            var swTyped = new StringWriter();
            Check(svc.GetBool("BOOL_T", W12DictGetter(typedEnv), false, warnStream: swTyped), "W12 U9: GetBool parses True");
            Check(!svc.GetBool("BOOL_F", W12DictGetter(typedEnv), true, warnStream: swTyped), "W12 U9: GetBool parses 0");
            Check(!svc.GetBool("BOOL_MISS", W12DictGetter(typedEnv), false, warnStream: swTyped), "W12 U9: GetBool default");
            Check(W12Catch<FormatException>(() => svc.GetBool("BOOL_BAD", W12DictGetter(typedEnv), false, warnStream: swTyped))?.Message.Contains("ARCANE_BOOL_BAD") == true,
                "W12 U9: GetBool rejects bad value with key name");
            Check(svc.GetInt("INT_OK", W12DictGetter(typedEnv), 0, minValue: 512, maxValue: 2048, warnStream: swTyped) == 1024,
                "W12 U9: GetInt parses legacy B70_INT_OK within bounds");
            Check(W12Catch<ArgumentOutOfRangeException>(() => svc.GetInt("INT_OK", W12DictGetter(typedEnv), 0, minValue: 4096, warnStream: swTyped))?.Message.Contains("B70_INT_OK") == true,
                "W12 U9: GetInt enforces minValue with key name");
            Check(W12Catch<FormatException>(() => svc.GetInt("INT_BAD", W12DictGetter(typedEnv), 0, warnStream: swTyped))?.Message.Contains("ARCANE_INT_BAD") == true,
                "W12 U9: GetInt rejects non-integer with key name");
            Check(swTyped.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Length == 1,
                "W12 U9: typed helpers share warn-once slot (1 warning total for B70_INT_OK)");
        } finally {
            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
        }
    }

    // -------------------------------------------------------------------------
    // Test 15: U9 registry bidirectional consistency & BOM decoder
    // -------------------------------------------------------------------------

    static void CheckW12U9RegistryValidationAndBom()
    {
        U9EnvRegistry reg = U9ArcaneEnvRenameService.BuildDefaultRegistry();
        reg.ValidateBidirectional();
        Check(reg.Entries.Count == 18, "W12 U9: default registry has 18 entries");
        Check(reg.CanonicalVars.Count == 10, "W12 U9: default registry has 10 active ARCANE_* vars");
        Check(reg.LegacyAliases.Count == 8, "W12 U9: default registry has 8 B70_* deprecated aliases");
        Check(reg.LegacyAliases["B70_PROF"] == "ARCANE_PROF" && reg.LegacyAliases["B70_OFFLINE"] == "ARCANE_OFFLINE",
            "W12 U9: registry maps B70_PROF and B70_OFFLINE to canonical counterparts");
        Check(reg.CanonicalSuffixes.Contains("QUIET_DEPRECATIONS") && reg.CanonicalSuffixes.Contains("LOG_LEVEL"),
            "W12 U9: registry contains QUIET_DEPRECATIONS and LOG_LEVEL");

        // Reject broken alias target.
        string badJson = "{\"schema_version\":\"1.0\",\"variables\":{\"B70_GHOST\":{\"suffix\":\"GHOST\",\"status\":\"deprecated_alias\",\"deprecated_alias_of\":\"ARCANE_MISSING\"}}}";
        Check(W12Catch<FormatException>(() => U9ArcaneEnvRenameService.LoadRegistryFromJson(badJson))?.Message.Contains("ARCANE_MISSING") == true,
            "W12 U9: rejects broken alias pointing to ARCANE_MISSING");

        // Reject experimental non-zero default.
        string badExp = "{\"schema_version\":\"1.0\",\"variables\":{\"ARCANE_EXP\":{\"suffix\":\"EXP\",\"status\":\"active\",\"safety_class\":\"experimental\",\"default\":\"1\"}}}";
        Check(W12Catch<FormatException>(() => U9ArcaneEnvRenameService.LoadRegistryFromJson(badExp))?.Message.Contains("default to '0'") == true,
            "W12 U9: rejects experimental flag with non-zero default");

        // BOM-aware registry loading + UTF-32 rejection.
        string validJson = "{\"schema_version\":\"1.0\",\"variables\":{\"ARCANE_PROF\":{\"suffix\":\"PROF\",\"status\":\"active\",\"legacy_aliases\":[\"B70_PROF\"]},\"B70_PROF\":{\"suffix\":\"PROF\",\"status\":\"deprecated_alias\",\"deprecated_alias_of\":\"ARCANE_PROF\"}}}";
        Check(U9ArcaneEnvRenameService.LoadRegistryFromJson(
            U9ArcaneEnvRenameService.DecodeTextBytes(W12WithBom(new byte[] { 0xFF, 0xFE }, Encoding.Unicode, validJson))).LegacyAliases["B70_PROF"] == "ARCANE_PROF",
            "W12 U9: DecodeTextBytes decodes UTF-16LE registry");
        Check(W12Catch<FormatException>(() => U9ArcaneEnvRenameService.DecodeTextBytes(
            W12WithBom(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }, new UTF32Encoding(false, false), validJson)))?.Message.Contains("UTF-32LE") == true,
            "W12 U9: DecodeTextBytes rejects UTF-32LE");
        Check(W12Catch<FormatException>(() => U9ArcaneEnvRenameService.DecodeTextBytes(
            W12WithBom(new byte[] { 0x00, 0x00, 0xFE, 0xFF }, new UTF32Encoding(true, false), validJson)))?.Message.Contains("UTF-32BE") == true,
            "W12 U9: DecodeTextBytes rejects UTF-32BE");
    }

    // -------------------------------------------------------------------------
    // Test 16: U9 static linter (Python, C++, Shell, frozen dirs, BOM, NUL)
    // -------------------------------------------------------------------------

    static void CheckW12U9StaticEnvLinterPythonCppShell()
    {
        U9EnvRegistry reg = U9ArcaneEnvRenameService.BuildDefaultRegistry();

        string pyCode =
            "\"\"\"Docstring mentioning os.environ[\"B70_PROF\"] must not trigger.\"\"\"\n" +
            "import os as _os\n" +
            "from os import environ as env, getenv as ge\n" +
            "from arcane_env import get_arcane_env\n" +
            "# comment: os.getenv(\"B70_OFFLINE\")\n" +
            "a = _os.environ[\"B70_PROF\"]\n" +
            "b = env.get(\"B70_OFFLINE\")\n" +
            "c = ge(\"B70_HOST_CACHE_MB\")\n" +
            "d = _os.getenvb(b\"B70_PROF\")\n" +
            "e = env.pop(\"B70_PROF\", None)\n" +
            "f = env.setdefault(\"B70_OFFLINE\", \"0\")\n" +
            "g = \"B70_PROF\" in _os.environ\n" +
            "h = \"B70_OFFLINE\" not in env\n" +
            "i = get_arcane_env(\"B70_PROF\")\n" +
            "j = get_arcane_env(\"ARCANE_PROF\")\n" +
            "k = get_arcane_env(\"UNREGISTERED_KNOB\")\n" +
            "ok_1 = get_arcane_env(\"PROF\")\n" +
            "ok_2 = _os.environ.get(\"ARCANE_PROF\")\n" +
            "ok_3 = \"os.environ['B70_PROF']\"\n";
        var pyFindings = U9ArcaneEnvRenameService.AuditText("python", pyCode, "bad.py", reg);
        string[] pyPairs = pyFindings.Select(f => f.RuleId + ":" + f.EnvVar).ToArray();
        Check(pyPairs.SequenceEqual(new[] {
            "B70-PY001:B70_PROF",
            "B70-PY001:B70_OFFLINE",
            "B70-PY001:B70_HOST_CACHE_MB",
            "B70-PY001:B70_PROF",
            "B70-PY001:B70_PROF",
            "B70-PY001:B70_OFFLINE",
            "B70-PY003:B70_PROF",
            "B70-PY003:B70_OFFLINE",
            "B70-PY002:B70_PROF",
            "B70-PY002:ARCANE_PROF",
            "B70-REG001:ARCANE_UNREGISTERED_KNOB"
        }), "W12 U9 linter: Python rules match audit_b70_env.py exactly");

        var pySyntax = U9ArcaneEnvRenameService.AuditText("python", "def nope(:\n", "broken.py", reg);
        Check(pySyntax.Length == 1 && pySyntax[0].RuleId == "B70-PY000", "W12 U9 linter: Python syntax error emits B70-PY000");

        string cppCode =
            "#include \"arcane_env.hpp\"\n" +
            "#include <cstdlib>\n" +
            "// std::getenv(\"B70_PROF\");\n" +
            "/* getenv(\"B70_OFFLINE\");\n" +
            "   multi-line comment */\n" +
            "void f(const char* url) {\n" +
            "    const char* ok_url = \"https://example.com/*not_comment*/\";\n" +
            "    const char* ok_new = std::getenv(\"ARCANE_PROF\");\n" +
            "    const char* ok_helper = get_arcane_env(\"PROF\");\n" +
            "    const char* ok_custom = my_getenv(\"B70_PROF\");\n" +
            "    const char* p1 = std::getenv(\"B70_PROF\");\n" +
            "    const char* p2 = getenv(\n" +
            "        \"B70_OFFLINE\");\n" +
            "    const char* p3 = ::getenv(\"B70_HOST_CACHE_MB\");\n" +
            "    const char* p4 = secure_getenv(\"B70_DF2_ATTN_FAST\");\n" +
            "    const char* p5 = std::getenv(R\"(B70_INK_WIDE_KV_Q4)\");\n" +
            "    _dupenv_s(&buf, &len, \"B70_PROF\");\n" +
            "    const char* h1 = arcane::env::get_arcane_env(\"B70_PROF\");\n" +
            "    const char* h2 = get_arcane_env(\"ARCANE_OFFLINE\");\n" +
            "    const char* h3 = get_arcane_env(\"UNKNOWN_CPP_FLAG\");\n" +
            "}\n";
        var cppFindings = U9ArcaneEnvRenameService.AuditText("cpp", cppCode, "engine.cpp", reg);
        string[] cppPairs = cppFindings.Select(f => f.RuleId + ":" + f.EnvVar).ToArray();
        Check(cppPairs.SequenceEqual(new[] {
            "B70-CPP001:B70_PROF",
            "B70-CPP001:B70_OFFLINE",
            "B70-CPP001:B70_HOST_CACHE_MB",
            "B70-CPP001:B70_DF2_ATTN_FAST",
            "B70-CPP001:B70_INK_WIDE_KV_Q4",
            "B70-CPP001:B70_PROF",
            "B70-CPP002:B70_PROF",
            "B70-CPP002:ARCANE_OFFLINE",
            "B70-REG001:ARCANE_UNKNOWN_CPP_FLAG"
        }), "W12 U9 linter: C++ rules match audit_b70_env.py exactly");
        Check(cppFindings[1].Line == 12, "W12 U9 linter: multiline C++ getenv reports call line (12)");

        string[] shLines = {
            "#!/usr/bin/env bash",
            "# $B70_PROF in comment is ignored",
            "echo '$B70_OFFLINE'",
            "len=${#SOME_VAR} # $B70_PROF trailing comment ignored",
            "prof=\"${ARCANE_PROF:-${B70_PROF:-0}}\"",
            "offline=\"${ARCANE_OFFLINE-${B70_OFFLINE-0}}\"",
            "bad_unknown=\"${ARCANE_NOPE:-${B70_NOPE:-0}}\"",
            "bad_1=\"$B70_PROF\"",
            "bad_2=\"${B70_OFFLINE:-0}\"",
            "bad_3=\"${!B70_HOST_CACHE_MB}\"",
            "bad_4=\"$(printenv B70_DF2_ATTN_FAST)\"",
            "bad_mismatch=\"${ARCANE_PROF:-${B70_OFFLINE:-0}}\""
        };
        var shFindings = U9ArcaneEnvRenameService.AuditLines("shell", shLines, "launch", reg);
        string[] shPairs = shFindings.Select(f => f.RuleId + ":" + f.EnvVar).ToArray();
        Check(shPairs.SequenceEqual(new[] {
            "B70-REG001:ARCANE_NOPE",
            "B70-SH001:B70_PROF",
            "B70-SH001:B70_OFFLINE",
            "B70-SH001:B70_HOST_CACHE_MB",
            "B70-SH001:B70_DF2_ATTN_FAST",
            "B70-SH001:B70_OFFLINE"
        }), "W12 U9 linter: Shell rules match audit_b70_env.py exactly");

        // Directory audit: frozen dir defaults + includeFrozen + BOM + UTF-32 + NUL byte + excludeGlobs.
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w12-u9-" + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(Path.Combine(tmp, "results"));
            Directory.CreateDirectory(Path.Combine(tmp, "experiments"));
            Directory.CreateDirectory(Path.Combine(tmp, "drafts"));
            Directory.CreateDirectory(Path.Combine(tmp, "src"));
            File.WriteAllText(Path.Combine(tmp, "results", "frozen.py"), "import os\nx = os.environ['B70_PROF']\n");
            File.WriteAllText(Path.Combine(tmp, "experiments", "old.sh"), "echo $B70_OFFLINE\n");
            File.WriteAllText(Path.Combine(tmp, "drafts", "note.cpp"), "void g() { getenv(\"B70_PROF\"); }\n");
            File.WriteAllText(Path.Combine(tmp, "src", "clean.py"), "from arcane_env import get_arcane_env\nx = get_arcane_env('PROF', '0')\n");
            File.WriteAllText(Path.Combine(tmp, "src", "ignored.py"), "import os\ny = os.environ['B70_PROF']\n");
            File.WriteAllBytes(Path.Combine(tmp, "src", "ps_utf16.py"), W12WithBom(new byte[] { 0xFF, 0xFE }, Encoding.Unicode, "import os\nx = os.environ['B70_PROF']\n"));
            File.WriteAllBytes(Path.Combine(tmp, "src", "bom_script"), W12Concat(new byte[] { 0xEF, 0xBB, 0xBF }, Encoding.UTF8.GetBytes("#!/usr/bin/env bash\necho $B70_OFFLINE\n")));
            File.WriteAllBytes(Path.Combine(tmp, "src", "bad_utf32.py"), W12WithBom(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }, new UTF32Encoding(false, false), "import os\n"));
            File.WriteAllBytes(Path.Combine(tmp, "src", "nul_byte.py"), Encoding.ASCII.GetBytes("x = 1\0\n"));

            var svc = new U9ArcaneEnvRenameService(reg);
            var cleanRep = svc.AuditDirectory(tmp, reg, excludeGlobs: new[] { "src/ignored.py", "src/ps_utf16.py", "src/bom_script", "src/bad_utf32.py", "src/nul_byte.py" }, includeFrozen: false);
            Check(cleanRep.FilesScanned == 1 && cleanRep.Findings.Length == 0,
                "W12 U9 linter: excludes frozen dirs and excludeGlobs cleanly");

            var fullRep = svc.AuditDirectory(tmp, reg, includeFrozen: true);
            Check(fullRep.FilesScanned == 9, "W12 U9 linter: includeFrozen scans all 9 files");
            Check(fullRep.Findings.Any(f => f.File.EndsWith("ps_utf16.py") && f.RuleId == "B70-PY001"),
                "W12 U9 linter: flags PowerShell UTF-16LE BOM Python file");
            Check(fullRep.Findings.Any(f => f.File.EndsWith("bom_script") && f.RuleId == "B70-SH001"),
                "W12 U9 linter: flags UTF-8 BOM extensionless bash shebang");
            Check(fullRep.Findings.Any(f => f.File.EndsWith("bad_utf32.py") && f.RuleId == "B70-ENC001"),
                "W12 U9 linter: emits B70-ENC001 warning on UTF-32LE Python file");
            Check(fullRep.Findings.Any(f => f.File.EndsWith("nul_byte.py") && f.RuleId == "B70-PY000"),
                "W12 U9 linter: emits B70-PY000 warning on embedded NUL byte");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // -------------------------------------------------------------------------
    // Test 17: ArcaneWorkbenchServices facade wiring, Dispose() & C4 #19 guard
    // -------------------------------------------------------------------------

    static void CheckW12WorkbenchFacadeAndDispose()
    {
        string ws = Path.Combine(Path.GetTempPath(), "arcane-w12-ws-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ws);
        try {
            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
            byte[] validFrame = H7TwoLaneP2pService.EncodeBinFrame(H7BinMsgType.HeartbeatProbe, Encoding.ASCII.GetBytes("hi"), 1u, 0u);
            var svc = new ArcaneWorkbenchServices(ws);
            Check(svc.ValidateH7Frame(validFrame, expectedSeq: 0u).MsgType == H7BinMsgType.HeartbeatProbe,
                "W12 facade: ValidateH7Frame works while alive");
            var dropSess = new H7TransientDropSession(1);
            var dropRep = svc.RunH7DropRebuildCheck(dropSess, () => { }, () => { }, () => 10.0);
            Check(dropRep.DroppedSeen && dropRep.NewGenerationId == 2 && dropRep.Under500MsTarget,
                "W12 facade: RunH7DropRebuildCheck works while alive");
            Check(svc.ValidateH7ChannelLayout(H7TwoLaneP2pService.CanonicalTwoLaneChannels).Length == 2,
                "W12 facade: ValidateH7ChannelLayout works while alive");
            var cap = svc.ValidateH7Capability(H7TwoLaneP2pService.DumpsJsonAscii(W12MakeCapDict()), "host", 0.4);
            Check(cap.PeerId == "peer_a", "W12 facade: ValidateH7Capability works while alive");
            var pp = svc.PlanH7LanPipeline(new[] { W12MakePpPeer("b70", 29.5, 608.0), W12MakePpPeer("rx", 14.5, 320.0) }, W12Make70bModel(), useMeasuredSpeed: false);
            Check(pp.CountsByPeer()["b70"] == 54, "W12 facade: PlanH7LanPipeline works while alive");
            Check(svc.SelectH7Peer(new[] { cap }, W12MakeReq(), 1000)?.PeerId == "peer_a",
                "W12 facade: SelectH7Peer works while alive");

            var envMap = new Dictionary<string, string>(StringComparer.Ordinal) { ["ARCANE_PROF"] = "1", ["B70_PROF"] = "0" };
            Check(svc.LookupStrictArcaneEnv("PROF", getter: W12DictGetter(envMap), stderrWriter: new StringWriter()).Value == "1",
                "W12 facade: LookupStrictArcaneEnv works while alive");
            Check(svc.ResolveU9Env("PROF", W12DictGetter(envMap), warnStream: new StringWriter()).SourceKey == "ARCANE_PROF",
                "W12 facade: ResolveU9Env works while alive");
            Check(svc.AuditU9EnvText("python", "import os\nx = os.environ['B70_PROF']\n").Length == 1,
                "W12 facade: AuditU9EnvText works while alive");
            Check(ArcaneWorkbenchServices.AllRegistryEnvKeys.Length == 10,
                "W12 facade: AllRegistryEnvKeys exposes all 10 canonical registry keys");

            svc.Dispose();
            Check(W12Catch<ObjectDisposedException>(() => svc.ValidateH7Frame(validFrame)) != null, "W12 facade: ValidateH7Frame throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.RunH7DropRebuildCheck(dropSess, () => { }, () => { })) != null, "W12 facade: RunH7DropRebuildCheck throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.ValidateH7ChannelLayout(H7TwoLaneP2pService.CanonicalTwoLaneChannels)) != null, "W12 facade: ValidateH7ChannelLayout throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.ValidateH7Capability("{}")) != null, "W12 facade: ValidateH7Capability throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.PlanH7LanPipeline(Array.Empty<H7PpPeer>(), W12Make70bModel())) != null, "W12 facade: PlanH7LanPipeline throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.SelectH7Peer(Array.Empty<H7PeerCapability>(), W12MakeReq(), 0)) != null, "W12 facade: SelectH7Peer throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.LookupStrictArcaneEnv("PROF")) != null, "W12 facade: LookupStrictArcaneEnv throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.ResolveU9Env("PROF")) != null, "W12 facade: ResolveU9Env throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.AuditU9EnvText("python", "")) != null, "W12 facade: AuditU9EnvText throws after Dispose");
            Check(W12Catch<ObjectDisposedException>(() => svc.AuditU9EnvDirectory(ws)) != null, "W12 facade: AuditU9EnvDirectory throws after Dispose");

            // C4 #19 regression check: nemochonk RecommendedServerEnv() still omits B70_HOST_CACHE_MB.
            var nemo = Catalog.FindById("mistral-5-nano-nemochonk-95b");
            var nemoEnv = nemo.RecommendedServerEnv();
            Check(nemo != null && !nemoEnv.ContainsKey("B70_HOST_CACHE_MB") && !nemoEnv.ContainsKey("ARCANE_HOST_CACHE_MB"),
                "W12 C4 #19: nemochonk RecommendedServerEnv() omits B70_HOST_CACHE_MB / ARCANE_HOST_CACHE_MB");
            var muse = Catalog.FindById("muse-glimmer-1.5-30b");
            var museEnv = muse.RecommendedServerEnv();
            Check(museEnv["ARCANE_HOST_CACHE_MB"] == "2048" && museEnv["B70_HOST_CACHE_MB"] == "2048",
                "W12 U9 dual-compat: muse SetWithLegacyAlias still emits both ARCANE_ and B70_HOST_CACHE_MB");
        } finally {
            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
            try { Directory.Delete(ws, true); } catch { }
        }
    }
}
