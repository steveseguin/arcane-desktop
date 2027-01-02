// Pure C# 7.3 / .NET Framework 4.x port of h8_lan_pp_waterfill_ref/lan_pp_scheduler.py (MIT-0)
// Backlog H8: LAN Multi-Machine Pipeline-Parallel (PP) Water-Filling Scheduler & Trust Tiers 0/1/2
//   1. Iterative water-filling + Hamilton largest-remainder rounding and exact two-pass
//      contiguous minimax DP over heterogeneous LAN nodes (layer conservation, VRAM reserve +
//      scratch, embed/lm_head placement, deterministic tie-breaking).
//   2. Strict LAN RTT < 5.0 ms admission gate (fail-closed unless allow_wan_override=true,
//      which emits WAN_PP_OVERRIDE_HIGH_LATENCY).
//   3. GPipe microbatch prefill schedule + INT8 absmax activation frame budget estimator
//      ([MODEL_ASSUMPTION]) enforcing the <= 61,440 B WebRTC SCTP frame cap and <= 1,024 chunks.
//   4. Circuit-breaker stall/disconnect failover with zero-retry-after-first-token awareness.
//   5. Honest Trust Tiers 0/1/2 (Tier 0 pinned DTLS + strict RFC1918 + no TURN; Tier 1 >=128-bit
//      room entropy, no raw passwords; Tier 2 U-split k >= 4, no raw tokens on wire, explicit
//      inversion warning — zero cryptographic/zero-knowledge/FHE/MPC privacy claims!).
//   6. Recursive secret/PII/fingerprint/raw-token scrubbing for all telemetry and diagnostics.
//
// Zero external dependencies, pure managed C# 7.3 (.NET Framework 4.x).
// All latency, bandwidth, tok/s, transfer, and GPipe metrics are [MODEL_ASSUMPTION] estimates.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal enum H8TrustTier
    {
        Tier0PinnedLan = 0,
        Tier1TrustedRoom = 1,
        Tier2USplitSwarm = 2
    }

    internal class H8SchedulerException : Exception
    {
        internal string Code { get; }

        internal H8SchedulerException(string code, string message)
            : base(code + ": " + message)
        {
            Code = code ?? "scheduler_error";
        }
    }

    internal sealed class H8ValidationException : H8SchedulerException
    {
        internal H8ValidationException(string code, string message) : base(code, message) { }
    }

    internal sealed class H8InsufficientVramException : H8SchedulerException
    {
        internal H8InsufficientVramException(string code, string message) : base(code, message) { }
    }

    internal sealed class H8LatencyGateException : H8SchedulerException
    {
        internal H8LatencyGateException(string code, string message) : base(code, message) { }
    }

    internal sealed class H8TrustPolicyException : H8SchedulerException
    {
        internal H8TrustPolicyException(string code, string message) : base(code, message) { }
    }

    internal sealed class H8PeerSpec
    {
        internal string PeerId { get; set; } = "";
        internal double VramFreeGib { get; set; }
        internal double DecodeBwGbps { get; set; }
        internal double PrefillTflops { get; set; }
        internal string IpAddress { get; set; } = "";
        internal double RttMs { get; set; }
        internal double VramReserveGib { get; set; } = H8LanPpWaterfillService.DefaultVramReserveGib;
        internal double ScratchGib { get; set; }
        internal bool IsRelayTurn { get; set; }
        internal bool PipelineWorker { get; set; } = true;
        internal int WireVersion { get; set; } = 2;
        internal string ModelSha256 { get; set; } = "";
        internal string WeightDtypeTag { get; set; } = "";
        internal double? RoomEntropyBits { get; set; }
        internal string DtlsFingerprintPresented { get; set; }
        internal string DtlsFingerprintPinned { get; set; }

        internal double EffectiveVramGib => VramFreeGib - VramReserveGib - ScratchGib;

        internal void Validate()
        {
            H8LanPpWaterfillService.ValidatePeerSpec(this);
        }

        // Raw DTLS fingerprints are intentionally excluded from ToString().
        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "H8PeerSpec(peer_id={0}, vram_free_gib={1:0.####}, vram_reserve_gib={2:0.####}, scratch_gib={3:0.####}, decode_bw_gbps={4:0.####}, prefill_tflops={5:0.####}, ip={6}, rtt_ms={7:0.####}, relay={8}, pipeline_worker={9}, wire_version={10})",
                PeerId ?? "",
                VramFreeGib,
                VramReserveGib,
                ScratchGib,
                DecodeBwGbps,
                PrefillTflops,
                IpAddress ?? "",
                RttMs,
                IsRelayTurn ? "true" : "false",
                PipelineWorker ? "true" : "false",
                WireVersion);
        }
    }

    internal sealed class H8ModelSpec
    {
        internal string ModelId { get; set; } = "";
        internal int NumLayers { get; set; }
        internal int HiddenDim { get; set; }
        internal double PerLayerWeightGib { get; set; }
        internal double EmbedGib { get; set; }
        internal double LmHeadGib { get; set; }
        internal double KvPerTokenPerLayerBytes { get; set; }
        internal double RecurrentStatePerSlotPerLayerBytes { get; set; }
        internal int TargetCtxTokens { get; set; } = 4096;
        internal int MaxConcurrentSlots { get; set; } = 1;
        internal string ModelSha256 { get; set; } = "";
        internal string WeightDtypeTag { get; set; } = "";
        internal double? ParamsPerLayerB { get; set; }

        internal double PerLayerKvAndStateGib
        {
            get
            {
                double kvBytes = (double)TargetCtxTokens * KvPerTokenPerLayerBytes;
                double stateBytes = (double)MaxConcurrentSlots * RecurrentStatePerSlotPerLayerBytes;
                return (kvBytes + stateBytes) / H8LanPpWaterfillService.GibBytes;
            }
        }

        internal double PerLayerTotalGib => PerLayerWeightGib + PerLayerKvAndStateGib;

        internal double ApproxParamsPerLayer
        {
            get
            {
                if (ParamsPerLayerB.HasValue) return ParamsPerLayerB.Value * 1e9;
                return (PerLayerWeightGib / 0.55) * 1e9;
            }
        }

        internal void Validate()
        {
            H8LanPpWaterfillService.ValidateModelSpec(this);
        }
    }

    internal sealed class H8TrustPolicy
    {
        internal H8TrustTier TrustTier { get; set; } = H8TrustTier.Tier0PinnedLan;
        internal bool AllowWanOverride { get; set; }
        internal bool AllowNonRfc1918Downgrade { get; set; }
        internal bool AllowRelayTurn { get; set; }
        internal double Tier1MinEntropyBits { get; set; } = H8LanPpWaterfillService.Tier1MinPasswordEntropyBits;
        internal int? USplitK { get; set; }
        internal bool RawTokensOnWire { get; set; }
        internal double LocalClientVramGib { get; set; }

        internal void Validate()
        {
            H8LanPpWaterfillService.ValidateTrustPolicy(this);
        }
    }

    internal sealed class H8StageAssignment
    {
        internal int StageIdx { get; set; }
        internal string PeerId { get; set; } = "";
        internal int LayerStart { get; set; } // inclusive
        internal int LayerEnd { get; set; }   // exclusive
        internal bool HostsEmbed { get; set; }
        internal bool HostsLmHead { get; set; }
        internal double WeightGib { get; set; }
        internal double KvAndStateGib { get; set; }
        internal double OverheadGib { get; set; }
        internal double UsedVramGib { get; set; }
        internal double EffectiveVramGib { get; set; }
        internal int VramCapLayers { get; set; }
        internal double EstDecodeMs { get; set; }
        internal double RttMs { get; set; }
        internal bool IsRfc1918 { get; set; }
        internal bool FpPinned { get; set; }
        internal string FpPinId { get; set; }
        internal H8TrustTier EffectiveTrustTier { get; set; }

        internal int LayerCount => LayerEnd - LayerStart;
        internal double HeadroomGib => EffectiveVramGib - UsedVramGib;
    }

    internal sealed class H8LocalUSplitPlan
    {
        internal int K { get; set; }
        internal int InputLayerStart { get; set; }
        internal int InputLayerEnd { get; set; }
        internal int OutputLayerStart { get; set; }
        internal int OutputLayerEnd { get; set; }
        internal int MiddleLayerStart { get; set; }
        internal int MiddleLayerEnd { get; set; }
        internal bool HostsEmbed { get; set; }
        internal bool HostsLmHead { get; set; }
        internal bool RawTokensOnWire { get; set; }
        internal double LocalVramRequiredGib { get; set; }
        internal string ApproxInversionRecovery { get; set; } = "";
        internal string Warning { get; set; } = "";
    }

    internal sealed class H8ActivationFrameBudget
    {
        internal string ActDtype { get; set; } = "int8_absmax";
        internal int BatchM { get; set; }
        internal int HiddenDim { get; set; }
        internal long TensorBytes { get; set; }
        internal int SubhdrBytes { get; set; }
        internal long TotalMessageBytes { get; set; }
        internal int MaxWireMsgBytes { get; set; }
        internal int MaxPayloadPerChunkBytes { get; set; }
        internal int ChunkCount { get; set; }
        internal bool FitsSingleFrame { get; set; }
        internal int MaxWireChunkBytes { get; set; }
        internal double EstTransferMsWebrtc { get; set; }
        internal double EstTransferMs1Gbe { get; set; }
        internal double EstTransferMs10Gbe { get; set; }
        internal string AssumptionTag { get; set; } = H8LanPpWaterfillService.ModelAssumptionTag;
    }

    internal sealed class H8GPipeScheduleEstimate
    {
        internal int NumStages { get; set; }
        internal int TotalTokens { get; set; }
        internal int MicrobatchTokens { get; set; }
        internal int NumMicrobatches { get; set; }
        internal double BubbleFraction { get; set; }
        internal double EstTotalPrefillMs { get; set; }
        internal double EstSerialPrefillMs { get; set; }
        internal double PipelineSpeedupVsSerial { get; set; }
        internal double BottleneckStageMs { get; set; }
        internal H8ActivationFrameBudget ActivationBudget { get; set; }
        internal double[] StageComputeMs { get; set; } = Array.Empty<double>();
        internal string AssumptionTag { get; set; } = H8LanPpWaterfillService.ModelAssumptionTag;
    }

    internal sealed class H8PartitionPlan
    {
        internal string ModelId { get; set; } = "";
        internal int TotalLayers { get; set; }
        internal int RemoteLayerStart { get; set; }
        internal int RemoteLayerEnd { get; set; }
        internal H8TrustTier TrustTier { get; set; }
        internal string SolverUsed { get; set; } = "dp_hamilton";
        internal double AlphaPrefillBlend { get; set; }
        internal H8StageAssignment[] Stages { get; set; } = Array.Empty<H8StageAssignment>();
        internal H8LocalUSplitPlan LocalUSplit { get; set; }
        internal int[] WaterfillHamiltonCounts { get; set; } = Array.Empty<int>();
        internal int[] DpOptimalCounts { get; set; } = Array.Empty<int>();
        internal double WaterfillMaxStageMs { get; set; }
        internal double DpOptimalMaxStageMs { get; set; }
        internal double MaxRttMs { get; set; }
        internal double EstDecodeStepMs { get; set; }
        internal double EstDecodeTokS { get; set; }
        internal H8ActivationFrameBudget DecodeM1Int8Budget { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string PrivacyDisclosure { get; set; } = "";
        internal Dictionary<string, object> Telemetry { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
        internal string AssumptionTag { get; set; } = H8LanPpWaterfillService.ModelAssumptionTag;

        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "H8PartitionPlan(model_id={0}, trust_tier={1}, solver={2}, remote_layers=[{3},{4}), stages={5}, max_rtt_ms={6:0.####}, est_decode_step_ms={7:0.####})",
                ModelId ?? "",
                H8LanPpWaterfillService.TrustTierLabel(TrustTier),
                SolverUsed ?? "",
                RemoteLayerStart,
                RemoteLayerEnd,
                Stages != null ? Stages.Length : 0,
                MaxRttMs,
                EstDecodeStepMs);
        }
    }

    internal sealed class H8FailoverResult
    {
        internal bool Ok { get; set; }
        internal string Status { get; set; } = ""; // "repartitioned" | "aborted_fail_closed"
        internal string FailedPeerId { get; set; } = "";
        internal string LiveStreamAction { get; set; } = ""; // "pre_commit_replan" | "abort_stream_do_not_splice"
        internal H8PartitionPlan NewPlan { get; set; }
        internal string ReasonCode { get; set; }
        internal string Message { get; set; } = "";
        internal string[] Warnings { get; set; } = Array.Empty<string>();
    }

    internal sealed class H8TrustEvaluationResult
    {
        internal bool Accepted { get; set; }
        internal H8TrustTier RequestedTier { get; set; }
        internal H8TrustTier[] EffectivePeerTiers { get; set; } = Array.Empty<H8TrustTier>();
        internal H8LocalUSplitPlan LocalUSplit { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string PrivacyDisclosure { get; set; } = "";
        internal string RedactedDiagnostic { get; set; } = "";
        internal Dictionary<string, object> Telemetry { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    internal sealed class H8LanWaterfillPlanResult
    {
        internal bool Succeeded { get; set; }
        internal H8PartitionPlan Plan { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string RedactedDiagnostic { get; set; } = "";
    }

    internal sealed class H8CircuitBreaker
    {
        readonly Dictionary<string, string> tripped = new Dictionary<string, string>(StringComparer.Ordinal);

        internal int MissedHeartbeatLimit { get; }

        internal H8CircuitBreaker(int missedHeartbeatLimit = 3)
        {
            H8LanPpWaterfillService.CheckInt(missedHeartbeatLimit, "missed_heartbeat_limit", 1, 100);
            MissedHeartbeatLimit = missedHeartbeatLimit;
        }

        internal void RecordDisconnect(string peerId, string reason = "peer_disconnected")
        {
            H8LanPpWaterfillService.CheckSafeId(peerId, "peer_id");
            H8LanPpWaterfillService.CheckNoControlChars(reason, "reason", 64);
            tripped[peerId] = reason;
        }

        internal bool CheckStall(H8PeerSpec peer, int missedHeartbeats = 0, double xbinIdleMs = 0.0)
        {
            if (peer == null)
                throw new H8ValidationException("invalid_peer", "peer must not be null");
            peer.Validate();
            H8LanPpWaterfillService.CheckInt(missedHeartbeats, "missed_heartbeats", 0, null);
            double idle = H8LanPpWaterfillService.CheckFiniteNumber(xbinIdleMs, "xbin_idle_ms", true);
            double stallThreshold = Math.Max(250.0, 4.0 * peer.RttMs);
            if (missedHeartbeats >= MissedHeartbeatLimit) {
                tripped[peer.PeerId] = "missed_heartbeats";
                return true;
            }
            if (idle > stallThreshold) {
                tripped[peer.PeerId] = "xbin_stall";
                return true;
            }
            return false;
        }

        internal bool IsTripped(string peerId)
        {
            return peerId != null && tripped.ContainsKey(peerId);
        }

        internal HashSet<string> TrippedPeers()
        {
            return new HashSet<string>(tripped.Keys, StringComparer.Ordinal);
        }
    }

    internal static class H8LanPpWaterfillService
    {
        internal const int ArcaneBinHdrLen = 32;
        internal const int ArcanePpActSubhdrLen = 24;
        internal const int ArcaneBinMaxWireMsg = 61440;
        internal const int ArcaneBinMaxPayload = ArcaneBinMaxWireMsg - ArcaneBinHdrLen; // 61408 B
        internal const int ArcaneBinMaxChunks = 1024;

        internal const double LanPpMaxRttMs = 5.0;
        internal const double DefaultVramReserveGib = 0.5;
        internal const double Tier1MinPasswordEntropyBits = 128.0;
        internal const int Tier2USplitMinK = 4;

        internal const string ModelAssumptionTag = "[MODEL_ASSUMPTION]";
        internal const string WanOverrideWarning = "WAN_PP_OVERRIDE_HIGH_LATENCY";
        internal const string Tier0NonRfc1918Warning = "TIER0_NON_RFC1918_DOWNGRADE";
        internal const string SinglePeerWarning = "SINGLE_PEER_SUFFICIENT";
        internal const string FailoverRepartitionWarning = "FAILOVER_REPARTITIONED_PRE_COMMIT";
        internal const string FailoverLiveStreamWarning = "FAILOVER_ABORT_LIVE_STREAM_DO_NOT_SPLICE";

        internal const string Tier2InversionWarning =
            "TIER2_ACTIVATION_INVERSION_WARNING: Raw text stays local, but intermediate " +
            "hidden states are sent to remote peers (k >= 4 obfuscation only; roughly " +
            "35-44% input token recovery is possible by a motivated attacker via " +
            "inversion per USENIX Security '25 / arXiv:2602.16760v1). This is NOT " +
            "cryptographically private or encrypted inference against a malicious peer. " +
            "Use Tier 0 pinned LAN for secrets.";

        internal const double GibBytes = 1073741824.0; // 1024^3

        internal static readonly HashSet<string> AllowedWeightDtypeTags = new HashSet<string>(StringComparer.Ordinal) {
            "fp16",
            "bf16",
            "fp32",
            "int8",
            "int4_sym",
            "q4_k",
            "q6_k",
            "q8_0",
            "mxfp4",
            "nvfp4",
            "fp8_e4m3fn",
            "fp8_e4m3fnuz"
        };

        static readonly Regex SafeIdRegex = new Regex("^[A-Za-z0-9_.:-]{1,64}$", RegexOptions.CultureInvariant);
        static readonly Regex Sha256HexRegex = new Regex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant);
        static readonly Regex ColonFpRegex = new Regex("^(?:[0-9a-fA-F]{2}:){31}[0-9a-fA-F]{2}$", RegexOptions.CultureInvariant);

        static readonly string[] SensitiveKeyTokens = {
            "password",
            "passwd",
            "secret",
            "raw_fp",
            "fingerprint",
            "cert_fp",
            "dtls_fp",
            "raw_token",
            "token_id",
            "api_key",
            "private_key"
        };

        static readonly string[] RawSecretArgTokens = {
            "password",
            "passwd",
            "secret",
            "passphrase",
            "raw_pwd"
        };

        sealed class AdmittedPeerInfo
        {
            internal H8PeerSpec Peer { get; set; }
            internal bool IsRfc1918 { get; set; }
            internal bool FpPinned { get; set; }
            internal string FpPinId { get; set; }
            internal H8TrustTier EffectiveTier { get; set; }
            internal string[] Warnings { get; set; } = Array.Empty<string>();
        }

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal static string TrustTierLabel(H8TrustTier tier)
        {
            switch (tier) {
                case H8TrustTier.Tier0PinnedLan: return "tier0_pinned_lan";
                case H8TrustTier.Tier1TrustedRoom: return "tier1_trusted_room";
                case H8TrustTier.Tier2USplitSwarm: return "tier2_usplit_swarm";
                default: throw new H8ValidationException("invalid_trust_tier", "trust_tier must be valid H8TrustTier");
            }
        }

        internal static double CheckFiniteNumber(double value, string name, bool allowZero = false)
        {
            if (!IsFinite(value))
                throw new H8ValidationException("non_finite_number", name + " must be finite");
            if (value < 0.0 || (!allowZero && value == 0.0)) {
                string op = allowZero ? ">=" : ">";
                throw new H8ValidationException(
                    "out_of_range",
                    string.Format(CultureInfo.InvariantCulture, "{0} must be {1} 0 (got {2})", name, op, value));
            }
            return value;
        }

        internal static int CheckInt(int value, string name, int minValue = 0, int? maxValue = null)
        {
            if (value < minValue)
                throw new H8ValidationException(
                    "out_of_range",
                    string.Format(CultureInfo.InvariantCulture, "{0} must be >= {1} (got {2})", name, minValue, value));
            if (maxValue.HasValue && value > maxValue.Value)
                throw new H8ValidationException(
                    "out_of_range",
                    string.Format(CultureInfo.InvariantCulture, "{0} must be <= {1} (got {2})", name, maxValue.Value, value));
            return value;
        }

        internal static string CheckNoControlChars(string value, string name, int maxLen = 128)
        {
            if (value == null)
                throw new H8ValidationException("invalid_string", name + " must not be null");
            if (value.Length == 0 || value.Length > maxLen)
                throw new H8ValidationException(
                    "invalid_string_length",
                    string.Format(CultureInfo.InvariantCulture, "{0} length must be 1..{1}", name, maxLen));
            for (int i = 0; i < value.Length; i++) {
                char ch = value[i];
                if (ch < 32 || ch == 127)
                    throw new H8ValidationException("control_char_rejected", name + " contains control characters");
            }
            return value;
        }

        internal static string CheckSafeId(string value, string name)
        {
            string s = CheckNoControlChars(value, name, 64);
            if (!SafeIdRegex.IsMatch(s))
                throw new H8ValidationException(
                    "invalid_identifier",
                    name + " must match ASCII [A-Za-z0-9_.:-]{1,64}");
            return s;
        }

        static bool ConstantTimeEqualsAscii(string a, string b)
        {
            if (a == null || b == null) return false;
            byte[] ba = Encoding.ASCII.GetBytes(a);
            byte[] bb = Encoding.ASCII.GetBytes(b);
            int diff = ba.Length ^ bb.Length;
            int minLen = Math.Min(ba.Length, bb.Length);
            for (int i = 0; i < minLen; i++) {
                diff |= ba[i] ^ bb[i];
            }
            return diff == 0;
        }

        internal static string NormalizeDtlsFingerprint(string rawFp)
        {
            if (string.IsNullOrEmpty(rawFp))
                throw new H8TrustPolicyException("dtls_fp_missing", "DTLS fingerprint is required");
            for (int i = 0; i < rawFp.Length; i++) {
                char ch = rawFp[i];
                if (ch < 32 || ch == 127)
                    throw new H8ValidationException("control_char_rejected", "DTLS fingerprint contains control chars");
            }
            string candidate = rawFp.Trim();
            if (candidate.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) {
                string digest = candidate.Substring(7).Trim();
                if (Sha256HexRegex.IsMatch(digest))
                    return digest.ToLowerInvariant();
                if (ColonFpRegex.IsMatch(digest))
                    return digest.Replace(":", "").ToLowerInvariant();
            } else if (ColonFpRegex.IsMatch(candidate)) {
                return candidate.Replace(":", "").ToLowerInvariant();
            } else if (Sha256HexRegex.IsMatch(candidate)) {
                return candidate.ToLowerInvariant();
            }
            throw new H8TrustPolicyException("dtls_fp_invalid", "DTLS fingerprint must be a valid SHA-256 digest");
        }

        internal static string OpaquePinId(string normalizedHex)
        {
            using (SHA256 sha = SHA256.Create()) {
                byte[] input = Encoding.ASCII.GetBytes("arcane-dtls-pin-tag-v1:" + normalizedHex);
                byte[] hash = sha.ComputeHash(input);
                var sb = new StringBuilder(14);
                sb.Append("pin_");
                for (int i = 0; i < 5; i++) {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        static bool TryParseStrictIpv4Octets(string text, out byte[] octets)
        {
            octets = null;
            string[] parts = text.Split('.');
            if (parts.Length != 4) return false;
            var bytes = new byte[4];
            for (int i = 0; i < 4; i++) {
                string part = parts[i];
                if (part.Length == 0 || part.Length > 3) return false;
                if (part.Length > 1 && part[0] == '0') return false;
                int val = 0;
                for (int j = 0; j < part.Length; j++) {
                    char c = part[j];
                    if (c < '0' || c > '9') return false;
                    val = val * 10 + (c - '0');
                }
                if (val > 255) return false;
                bytes[i] = (byte)val;
            }
            octets = bytes;
            return true;
        }

        internal static bool IsStrictRfc1918Ipv4(string ipText)
        {
            CheckNoControlChars(ipText, "ip_address", 64);
            if (ipText.IndexOf('%') >= 0)
                throw new H8ValidationException("invalid_ip", "IP zone identifiers are not permitted");
            if (ipText.IndexOf(' ') >= 0 || ipText.IndexOf('\t') >= 0)
                throw new H8ValidationException("invalid_ip", "invalid IP address whitespace");

            if (ipText.IndexOf(':') >= 0) {
                IPAddress v6;
                if (!IPAddress.TryParse(ipText, out v6) || v6.AddressFamily != AddressFamily.InterNetworkV6)
                    throw new H8ValidationException("invalid_ip", "invalid IP address: " + ipText);
                return false;
            }

            byte[] b;
            if (!TryParseStrictIpv4Octets(ipText, out b))
                throw new H8ValidationException("invalid_ip", "invalid IP address: " + ipText);

            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            return false;
        }

        internal static object ScrubTelemetry(object payload)
        {
            if (payload == null) return null;

            var dict = payload as IDictionary;
            if (dict != null) {
                var clean = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (DictionaryEntry entry in dict) {
                    string keyStr = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "";
                    string keyLow = keyStr.ToLowerInvariant();
                    if (keyLow == "fp_pinned" || keyLow == "fp_pin_id" ||
                        keyLow == "raw_tokens_on_wire" || keyLow == "entropy_sufficient") {
                        clean[keyStr] = ScrubTelemetry(entry.Value);
                    } else if (ContainsAnyToken(keyLow, SensitiveKeyTokens)) {
                        clean[keyStr] = "[REDACTED]";
                    } else {
                        clean[keyStr] = ScrubTelemetry(entry.Value);
                    }
                }
                return clean;
            }

            var str = payload as string;
            if (str != null) {
                if (str.IndexOf("sha256:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    ColonFpRegex.IsMatch(str.Trim())) {
                    return "[REDACTED_FP]";
                }
                if (Sha256HexRegex.IsMatch(str.Trim())) {
                    return "[REDACTED_HEX]";
                }
                return str;
            }

            var list = payload as IEnumerable;
            if (list != null) {
                var arr = new List<object>();
                foreach (object item in list) {
                    arr.Add(ScrubTelemetry(item));
                }
                return arr.ToArray();
            }

            if (payload is int || payload is long || payload is uint || payload is ulong ||
                payload is double || payload is float || payload is bool) {
                return payload;
            }

            return Convert.ToString(payload, CultureInfo.InvariantCulture);
        }

        static bool ContainsAnyToken(string lowerText, string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++) {
                if (lowerText.IndexOf(tokens[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static void RejectRawSecretKeys(IEnumerable<string> extraKeys)
        {
            if (extraKeys == null) return;
            foreach (string key in extraKeys) {
                string low = (key ?? "").ToLowerInvariant();
                if (ContainsAnyToken(low, RawSecretArgTokens)) {
                    throw new H8TrustPolicyException(
                        "raw_password_forbidden",
                        "raw secret parameter '" + key + "' is never accepted; pass entropy bits only");
                }
            }
        }

        internal static double ValidateTier1RoomEntropy(
            double? entropyBits,
            double minBits = Tier1MinPasswordEntropyBits,
            IDictionary<string, object> extraParams = null)
        {
            if (extraParams != null && extraParams.Count > 0) {
                RejectRawSecretKeys(extraParams.Keys);
                var unexpected = extraParams.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
                throw new H8ValidationException(
                    "unexpected_argument",
                    "unexpected arguments: " + string.Join(", ", unexpected));
            }

            double threshold = CheckFiniteNumber(minBits, "min_bits", false);
            if (threshold < Tier1MinPasswordEntropyBits) {
                throw new H8TrustPolicyException(
                    "tier1_policy_too_weak",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Tier 1 min entropy floor cannot be below {0:0} bits",
                        Tier1MinPasswordEntropyBits));
            }
            if (!entropyBits.HasValue) {
                throw new H8TrustPolicyException(
                    "tier1_entropy_missing",
                    "Tier 1 requires caller-supplied room password entropy (>= 128 bits)");
            }
            double bits = CheckFiniteNumber(entropyBits.Value, "room_entropy_bits", true);
            if (bits < threshold) {
                throw new H8TrustPolicyException(
                    "tier1_entropy_insufficient",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Tier 1 room entropy {0:0.0} bits is below required {1:0.0} bits",
                        bits,
                        threshold));
            }
            return bits;
        }

        internal static void ValidatePeerSpec(H8PeerSpec peer)
        {
            if (peer == null)
                throw new H8ValidationException("invalid_peer", "peer must not be null");
            CheckSafeId(peer.PeerId, "peer_id");
            double vFree = CheckFiniteNumber(peer.VramFreeGib, "vram_free_gib", false);
            CheckFiniteNumber(peer.DecodeBwGbps, "decode_bw_gbps", false);
            CheckFiniteNumber(peer.PrefillTflops, "prefill_tflops", false);
            CheckFiniteNumber(peer.RttMs, "rtt_ms", true);
            double vRes = CheckFiniteNumber(peer.VramReserveGib, "vram_reserve_gib", true);
            double vScr = CheckFiniteNumber(peer.ScratchGib, "scratch_gib", true);
            CheckInt(peer.WireVersion, "wire_version", 1, 10);
            IsStrictRfc1918Ipv4(peer.IpAddress);

            if (!string.IsNullOrEmpty(peer.ModelSha256)) {
                CheckNoControlChars(peer.ModelSha256, "model_sha256", 64);
                if (!Sha256HexRegex.IsMatch(peer.ModelSha256))
                    throw new H8ValidationException("invalid_sha256", "model_sha256 must be 64 hex chars");
            }
            if (!string.IsNullOrEmpty(peer.WeightDtypeTag)) {
                CheckNoControlChars(peer.WeightDtypeTag, "weight_dtype_tag", 32);
                if (!AllowedWeightDtypeTags.Contains(peer.WeightDtypeTag))
                    throw new H8ValidationException("invalid_dtype_tag", "unknown weight_dtype_tag: " + peer.WeightDtypeTag);
            }
            if (peer.RoomEntropyBits.HasValue) {
                CheckFiniteNumber(peer.RoomEntropyBits.Value, "room_entropy_bits", true);
            }
            if (vFree - vRes - vScr <= 0.0) {
                throw new H8InsufficientVramException(
                    "peer_no_usable_vram",
                    "peer " + peer.PeerId + " has no usable VRAM after reserve/scratch");
            }
        }

        internal static void ValidateModelSpec(H8ModelSpec model)
        {
            if (model == null)
                throw new H8ValidationException("invalid_model", "model must not be null");
            CheckNoControlChars(model.ModelId, "model_id", 128);
            CheckInt(model.NumLayers, "num_layers", 1, 4096);
            CheckInt(model.HiddenDim, "hidden_dim", 1, 131072);
            CheckFiniteNumber(model.PerLayerWeightGib, "per_layer_weight_gib", false);
            CheckFiniteNumber(model.EmbedGib, "embed_gib", true);
            CheckFiniteNumber(model.LmHeadGib, "lm_head_gib", true);
            CheckFiniteNumber(model.KvPerTokenPerLayerBytes, "kv_per_token_per_layer_bytes", true);
            CheckFiniteNumber(model.RecurrentStatePerSlotPerLayerBytes, "recurrent_state_per_slot_per_layer_bytes", true);
            CheckInt(model.TargetCtxTokens, "target_ctx_tokens", 0, null);
            CheckInt(model.MaxConcurrentSlots, "max_concurrent_slots", 1, null);

            if (!string.IsNullOrEmpty(model.ModelSha256)) {
                CheckNoControlChars(model.ModelSha256, "model_sha256", 64);
                if (!Sha256HexRegex.IsMatch(model.ModelSha256))
                    throw new H8ValidationException("invalid_sha256", "model_sha256 must be 64 hex chars");
            }
            if (!string.IsNullOrEmpty(model.WeightDtypeTag)) {
                CheckNoControlChars(model.WeightDtypeTag, "weight_dtype_tag", 32);
                if (!AllowedWeightDtypeTags.Contains(model.WeightDtypeTag))
                    throw new H8ValidationException("invalid_dtype_tag", "unknown weight_dtype_tag: " + model.WeightDtypeTag);
            }
            if (model.ParamsPerLayerB.HasValue) {
                CheckFiniteNumber(model.ParamsPerLayerB.Value, "params_per_layer_b", false);
            }
        }

        internal static void ValidateTrustPolicy(H8TrustPolicy policy)
        {
            if (policy == null)
                throw new H8ValidationException("invalid_policy", "policy must not be null");
            TrustTierLabel(policy.TrustTier);
            CheckFiniteNumber(policy.Tier1MinEntropyBits, "tier1_min_entropy_bits", false);
            if (policy.Tier1MinEntropyBits < Tier1MinPasswordEntropyBits) {
                throw new H8TrustPolicyException(
                    "tier1_policy_too_weak",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "tier1_min_entropy_bits must be >= {0:0}",
                        Tier1MinPasswordEntropyBits));
            }
            if (policy.USplitK.HasValue) {
                CheckInt(policy.USplitK.Value, "u_split_k", 0, 2048);
            }
            CheckFiniteNumber(policy.LocalClientVramGib, "local_client_vram_gib", true);
        }

        static List<AdmittedPeerInfo> ValidateAndAdmitPeers(
            IList<H8PeerSpec> peers,
            H8ModelSpec model,
            H8TrustPolicy policy,
            out List<string> warnings)
        {
            if (peers == null || peers.Count == 0)
                throw new H8ValidationException("no_peers", "at least one peer is required");

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var admitted = new List<AdmittedPeerInfo>(peers.Count);
            warnings = new List<string>();

            string refSha = string.IsNullOrEmpty(model.ModelSha256) ? "" : model.ModelSha256.ToLowerInvariant();
            string refDtype = model.WeightDtypeTag ?? "";

            for (int i = 0; i < peers.Count; i++) {
                H8PeerSpec peer = peers[i];
                ValidatePeerSpec(peer);

                if (!seenIds.Add(peer.PeerId))
                    throw new H8ValidationException("duplicate_peer_id", "duplicate peer_id: " + peer.PeerId);

                if (!peer.PipelineWorker)
                    throw new H8ValidationException("not_pipeline_worker", "peer " + peer.PeerId + " disabled pipelineWorker");
                if (peer.WireVersion < 2)
                    throw new H8ValidationException("wire_version_unsupported", "peer " + peer.PeerId + " requires wireVersion >= 2");

                if (!string.IsNullOrEmpty(peer.ModelSha256)) {
                    string pSha = peer.ModelSha256.ToLowerInvariant();
                    if (refSha.Length == 0) refSha = pSha;
                    else if (!string.Equals(pSha, refSha, StringComparison.Ordinal))
                        throw new H8ValidationException("model_sha_mismatch", "peer " + peer.PeerId + " model_sha256 mismatch");
                }
                if (!string.IsNullOrEmpty(peer.WeightDtypeTag)) {
                    if (refDtype.Length == 0) refDtype = peer.WeightDtypeTag;
                    else if (!string.Equals(peer.WeightDtypeTag, refDtype, StringComparison.Ordinal))
                        throw new H8ValidationException(
                            "weight_dtype_mismatch",
                            "peer " + peer.PeerId + " weight dtype " + peer.WeightDtypeTag + " != " + refDtype);
                }

                if (peer.IsRelayTurn) {
                    if (policy.TrustTier == H8TrustTier.Tier0PinnedLan || !policy.AllowRelayTurn) {
                        throw new H8TrustPolicyException(
                            "relay_turn_forbidden",
                            "peer " + peer.PeerId + " uses TURN relay; blocked for LAN PP");
                    }
                }

                if (peer.RttMs >= LanPpMaxRttMs) {
                    if (!policy.AllowWanOverride) {
                        throw new H8LatencyGateException(
                            "wan_rtt_rejected",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "peer {0} rtt_ms={1:0.00} >= {2:0.0} ms LAN PP limit",
                                peer.PeerId,
                                peer.RttMs,
                                LanPpMaxRttMs));
                    }
                    if (!warnings.Contains(WanOverrideWarning))
                        warnings.Add(WanOverrideWarning);
                }

                var pWarnings = new List<string>();
                bool isRfc1918 = IsStrictRfc1918Ipv4(peer.IpAddress);
                bool fpPinned = false;
                string fpPinId = null;
                H8TrustTier effTier = policy.TrustTier;

                if (peer.DtlsFingerprintPresented != null || peer.DtlsFingerprintPinned != null) {
                    string normPres = NormalizeDtlsFingerprint(peer.DtlsFingerprintPresented);
                    string normPin = NormalizeDtlsFingerprint(peer.DtlsFingerprintPinned);
                    if (!ConstantTimeEqualsAscii(normPres, normPin)) {
                        throw new H8TrustPolicyException(
                            "dtls_fp_mismatch",
                            "peer " + peer.PeerId + " DTLS certificate fingerprint mismatch");
                    }
                    fpPinned = true;
                    fpPinId = OpaquePinId(normPin);
                }

                if (policy.TrustTier == H8TrustTier.Tier0PinnedLan) {
                    if (!fpPinned) {
                        throw new H8TrustPolicyException(
                            "tier0_dtls_pin_required",
                            "peer " + peer.PeerId + " requires pinned DTLS fingerprint in Tier 0");
                    }
                    if (!isRfc1918) {
                        if (!policy.AllowNonRfc1918Downgrade) {
                            throw new H8TrustPolicyException(
                                "tier0_non_rfc1918_rejected",
                                "peer " + peer.PeerId + " IP is non-RFC1918; rejected in strict Tier 0");
                        }
                        pWarnings.Add(Tier0NonRfc1918Warning);
                        if (!warnings.Contains(Tier0NonRfc1918Warning))
                            warnings.Add(Tier0NonRfc1918Warning);
                        effTier = H8TrustTier.Tier1TrustedRoom;
                    }
                } else if (policy.TrustTier == H8TrustTier.Tier1TrustedRoom) {
                    ValidateTier1RoomEntropy(peer.RoomEntropyBits, policy.Tier1MinEntropyBits);
                } else if (policy.TrustTier == H8TrustTier.Tier2USplitSwarm) {
                    if (peer.RoomEntropyBits.HasValue) {
                        ValidateTier1RoomEntropy(peer.RoomEntropyBits, policy.Tier1MinEntropyBits);
                    }
                }

                admitted.Add(new AdmittedPeerInfo {
                    Peer = peer,
                    IsRfc1918 = isRfc1918,
                    FpPinned = fpPinned,
                    FpPinId = fpPinId,
                    EffectiveTier = effTier,
                    Warnings = pWarnings.ToArray()
                });
            }

            return admitted;
        }

        static H8LocalUSplitPlan ValidateTier2USplit(H8ModelSpec model, H8TrustPolicy policy)
        {
            if (policy.TrustTier != H8TrustTier.Tier2USplitSwarm) {
                if (policy.USplitK.HasValue && policy.USplitK.Value < Tier2USplitMinK) {
                    throw new H8TrustPolicyException(
                        "usplit_k_too_small",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "u_split_k={0} < mandatory floor {1}",
                            policy.USplitK.Value,
                            Tier2USplitMinK));
                }
                return null;
            }

            if (policy.RawTokensOnWire) {
                throw new H8TrustPolicyException(
                    "raw_tokens_forbidden",
                    "Tier 2 U-split strictly forbids raw token IDs on wire (raw_tokens_on_wire must be false)");
            }
            if (!policy.USplitK.HasValue || policy.USplitK.Value < Tier2USplitMinK) {
                throw new H8TrustPolicyException(
                    "usplit_k_too_small",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Tier 2 U-split requires k >= {0} (got {1})",
                        Tier2USplitMinK,
                        policy.USplitK.HasValue ? policy.USplitK.Value.ToString(CultureInfo.InvariantCulture) : "null"));
            }

            int k = policy.USplitK.Value;
            if (2 * k >= model.NumLayers) {
                throw new H8TrustPolicyException(
                    "usplit_no_middle_layers",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "2*k ({0}) must be < total layers ({1}) for remote middle split",
                        2 * k,
                        model.NumLayers));
            }

            double localReqGib = model.EmbedGib + model.LmHeadGib + (double)(2 * k) * model.PerLayerTotalGib;
            if (policy.LocalClientVramGib > 0.0 && policy.LocalClientVramGib < localReqGib) {
                throw new H8InsufficientVramException(
                    "local_usplit_vram_insufficient",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "local client VRAM {0:0.00} GiB < required {1:0.00} GiB",
                        policy.LocalClientVramGib,
                        localReqGib));
            }

            string recovery = k < 8
                ? "~44% input token recovery possible (model ref: k=4, USENIX Security '25 / arXiv:2602.16760v1)"
                : "~35% input token recovery possible (model ref: k>=8, USENIX Security '25 / arXiv:2602.16760v1)";

            return new H8LocalUSplitPlan {
                K = k,
                InputLayerStart = 0,
                InputLayerEnd = k,
                OutputLayerStart = model.NumLayers - k,
                OutputLayerEnd = model.NumLayers,
                MiddleLayerStart = k,
                MiddleLayerEnd = model.NumLayers - k,
                HostsEmbed = true,
                HostsLmHead = true,
                RawTokensOnWire = false,
                LocalVramRequiredGib = localReqGib,
                ApproxInversionRecovery = recovery,
                Warning = Tier2InversionWarning
            };
        }

        static string BuildPrivacyDisclosure(H8TrustTier trustTier, H8LocalUSplitPlan usplit)
        {
            if (trustTier == H8TrustTier.Tier0PinnedLan) {
                return "Tier 0 pinned LAN: DTLS-encrypted P2P with pinned certificate fingerprint " +
                       "over strict RFC1918 LAN. Serving peers see full plaintext prompts and outputs.";
            }
            if (trustTier == H8TrustTier.Tier1TrustedRoom) {
                return "Tier 1 trusted room (>=128-bit room entropy): signaling and DTLS transport " +
                       "are encrypted. Serving peers see full plaintext prompts and outputs; peerId is " +
                       "spoofable without DTLS fingerprint pinning.";
            }
            return usplit != null ? usplit.Warning : Tier2InversionWarning;
        }

        internal static H8TrustEvaluationResult EvaluateTrustTier(
            IList<H8PeerSpec> peers,
            H8ModelSpec model,
            H8TrustPolicy policy = null)
        {
            H8TrustPolicy effPolicy = policy ?? new H8TrustPolicy();
            try {
                ValidateTrustPolicy(effPolicy);
                ValidateModelSpec(model);
                H8LocalUSplitPlan usplit = ValidateTier2USplit(model, effPolicy);
                List<string> warnings;
                List<AdmittedPeerInfo> admitted = ValidateAndAdmitPeers(peers, model, effPolicy, out warnings);
                if (usplit != null)
                    warnings.Add(Tier2InversionWarning);

                string disclosure = BuildPrivacyDisclosure(effPolicy.TrustTier, usplit);
                var rawTel = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["schema"] = "arcane-h8-trust-eval-v1",
                    ["requested_tier"] = TrustTierLabel(effPolicy.TrustTier),
                    ["accepted"] = true,
                    ["peer_count"] = admitted.Count,
                    ["raw_tokens_on_wire"] = false,
                    ["privacy_warning"] = disclosure,
                    ["warnings"] = warnings.ToArray()
                };
                if (effPolicy.TrustTier == H8TrustTier.Tier1TrustedRoom)
                    rawTel["entropy_sufficient"] = true;
                if (usplit != null) {
                    rawTel["u_split_k"] = usplit.K;
                    rawTel["local_input_layers"] = new[] { usplit.InputLayerStart, usplit.InputLayerEnd };
                    rawTel["local_output_layers"] = new[] { usplit.OutputLayerStart, usplit.OutputLayerEnd };
                }

                var scrubbed = (Dictionary<string, object>)ScrubTelemetry(rawTel);
                return new H8TrustEvaluationResult {
                    Accepted = true,
                    RequestedTier = effPolicy.TrustTier,
                    EffectivePeerTiers = admitted.Select(a => a.EffectiveTier).ToArray(),
                    LocalUSplit = usplit,
                    Warnings = warnings.ToArray(),
                    PrivacyDisclosure = disclosure,
                    Telemetry = scrubbed,
                    RedactedDiagnostic = "trust_eval=ok tier=" + TrustTierLabel(effPolicy.TrustTier) +
                                         " peers=" + admitted.Count.ToString(CultureInfo.InvariantCulture)
                };
            } catch (H8SchedulerException ex) {
                var rawTel = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["schema"] = "arcane-h8-trust-eval-v1",
                    ["requested_tier"] = TrustTierLabel(effPolicy.TrustTier),
                    ["accepted"] = false,
                    ["error_code"] = ex.Code
                };
                var scrubbed = (Dictionary<string, object>)ScrubTelemetry(rawTel);
                string msg = ex.Message;
                return new H8TrustEvaluationResult {
                    Accepted = false,
                    RequestedTier = effPolicy.TrustTier,
                    ErrorCode = ex.Code,
                    ErrorMessage = msg,
                    Telemetry = scrubbed,
                    RedactedDiagnostic = "trust_eval=rejected error_code=" + ex.Code + " error=" + msg
                };
            }
        }

        internal static H8ActivationFrameBudget EstimateActivationFrameBudget(
            int batchM,
            int hiddenDim,
            string actDtype = "int8_absmax",
            int maxWireMsgBytes = ArcaneBinMaxWireMsg)
        {
            CheckInt(batchM, "batch_m", 1, 131072);
            CheckInt(hiddenDim, "hidden_dim", 1, 131072);
            CheckInt(maxWireMsgBytes, "max_wire_msg_bytes", ArcaneBinHdrLen + 64, ArcaneBinMaxWireMsg);
            if (string.IsNullOrEmpty(actDtype))
                throw new H8ValidationException("invalid_act_dtype", "act_dtype must not be empty");

            string dtypeKey = actDtype.ToLowerInvariant();
            long tensorBytes;
            if (dtypeKey == "int8_absmax") {
                tensorBytes = (long)batchM * (4L + (long)hiddenDim);
            } else if (dtypeKey == "bf16" || dtypeKey == "fp16") {
                tensorBytes = (long)batchM * (long)hiddenDim * 2L;
            } else if (dtypeKey == "fp32") {
                tensorBytes = (long)batchM * (long)hiddenDim * 4L;
            } else {
                throw new H8ValidationException("invalid_act_dtype", "unsupported act_dtype: " + actDtype);
            }

            long totalMsg = (long)ArcanePpActSubhdrLen + tensorBytes;
            int maxPayload = maxWireMsgBytes - ArcaneBinHdrLen;
            long chunkCountLong = (totalMsg + (long)maxPayload - 1L) / (long)maxPayload;
            if (chunkCountLong > ArcaneBinMaxChunks) {
                throw new H8ValidationException(
                    "activation_exceeds_max_chunks",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "chunk_count={0} exceeds protocol limit {1}",
                        chunkCountLong,
                        ArcaneBinMaxChunks));
            }
            int chunkCount = (int)chunkCountLong;
            int maxWireChunk = ArcaneBinHdrLen + (int)Math.Min(totalMsg, (long)maxPayload);

            return new H8ActivationFrameBudget {
                ActDtype = dtypeKey,
                BatchM = batchM,
                HiddenDim = hiddenDim,
                TensorBytes = tensorBytes,
                SubhdrBytes = ArcanePpActSubhdrLen,
                TotalMessageBytes = totalMsg,
                MaxWireMsgBytes = maxWireMsgBytes,
                MaxPayloadPerChunkBytes = maxPayload,
                ChunkCount = chunkCount,
                FitsSingleFrame = (chunkCount == 1),
                MaxWireChunkBytes = maxWireChunk,
                EstTransferMsWebrtc = ((double)totalMsg / 35000000.0) * 1000.0,
                EstTransferMs1Gbe = ((double)totalMsg / 100000000.0) * 1000.0,
                EstTransferMs10Gbe = ((double)totalMsg / 1000000000.0) * 1000.0,
                AssumptionTag = ModelAssumptionTag
            };
        }

        internal static H8GPipeScheduleEstimate EstimateGPipeSchedule(
            H8PartitionPlan plan,
            IDictionary<string, H8PeerSpec> peersById,
            H8ModelSpec model,
            int totalTokens,
            int microbatchTokens = 256,
            string actDtype = "int8_absmax",
            double linkBwMbps = 35.0)
        {
            if (plan == null)
                throw new H8ValidationException("invalid_plan", "plan must not be null");
            if (peersById == null)
                throw new H8ValidationException("invalid_peers", "peersById must not be null");
            ValidateModelSpec(model);
            CheckInt(totalTokens, "total_tokens", 1, 10000000);
            CheckInt(microbatchTokens, "microbatch_tokens", 1, 131072);
            double bwMbS = CheckFiniteNumber(linkBwMbps, "link_bw_mbps", false);

            int effMb = Math.Min(totalTokens, microbatchTokens);
            int numMb = (totalTokens + effMb - 1) / effMb;
            int p = plan.Stages != null ? plan.Stages.Length : 0;
            double bubbleFraction = p <= 1 ? 0.0 : (double)(p - 1) / (double)(numMb + p - 1);

            H8ActivationFrameBudget actBudget = EstimateActivationFrameBudget(effMb, model.HiddenDim, actDtype);
            double paramsPerLayer = model.ApproxParamsPerLayer;

            Func<H8StageAssignment, int, double> stageMs = (stage, tokCount) => {
                H8PeerSpec peer;
                if (!peersById.TryGetValue(stage.PeerId, out peer) || peer == null)
                    throw new H8ValidationException("missing_peer", "missing peer in peersById: " + stage.PeerId);
                ValidatePeerSpec(peer);
                double bwFloorMs = (stage.WeightGib + stage.OverheadGib) / peer.DecodeBwGbps * 1000.0;
                double flops = 2.0 * paramsPerLayer * (double)stage.LayerCount * (double)tokCount;
                double computeMs = (flops / (peer.PrefillTflops * 1e12)) * 1000.0;
                return Math.Max(bwFloorMs, computeMs);
            };

            var fullStageMs = new double[p];
            double bottleneck = 0.0;
            for (int i = 0; i < p; i++) {
                double ms = stageMs(plan.Stages[i], effMb);
                fullStageMs[i] = ms;
                if (ms > bottleneck) bottleneck = ms;
            }

            var stageFree = new double[p];
            double serialTime = 0.0;
            for (int mIdx = 0; mIdx < numMb; mIdx++) {
                int tokM = (mIdx < numMb - 1 || totalTokens % effMb == 0) ? effMb : (totalTokens % effMb);
                H8ActivationFrameBudget mbBudget = tokM == effMb
                    ? actBudget
                    : EstimateActivationFrameBudget(tokM, model.HiddenDim, actDtype);
                double hopXferMs = ((double)mbBudget.TotalMessageBytes / (bwMbS * 1000000.0)) * 1000.0;

                double arrival = 0.0;
                for (int sIdx = 0; sIdx < p; sIdx++) {
                    H8StageAssignment st = plan.Stages[sIdx];
                    double dur = tokM == effMb ? fullStageMs[sIdx] : stageMs(st, tokM);
                    double start = Math.Max(stageFree[sIdx], arrival);
                    double finish = start + dur;
                    stageFree[sIdx] = finish;
                    serialTime += dur;
                    if (sIdx < p - 1) {
                        double nextRtt = Math.Max(st.RttMs, plan.Stages[sIdx + 1].RttMs);
                        double hopMs = hopXferMs + nextRtt;
                        arrival = finish + hopMs;
                        serialTime += hopMs;
                    } else {
                        arrival = finish;
                    }
                }
            }

            double totalPrefillMs = p > 0 ? stageFree[p - 1] : 0.0;
            double speedup = totalPrefillMs > 0.0 ? serialTime / totalPrefillMs : 1.0;

            return new H8GPipeScheduleEstimate {
                NumStages = p,
                TotalTokens = totalTokens,
                MicrobatchTokens = effMb,
                NumMicrobatches = numMb,
                BubbleFraction = bubbleFraction,
                EstTotalPrefillMs = totalPrefillMs,
                EstSerialPrefillMs = serialTime,
                PipelineSpeedupVsSerial = speedup,
                BottleneckStageMs = bottleneck,
                ActivationBudget = actBudget,
                StageComputeMs = fullStageMs,
                AssumptionTag = ModelAssumptionTag
            };
        }

        internal static int[] WaterfillHamiltonAllocate(
            IList<string> peerIds,
            int totalLayers,
            IDictionary<string, int> caps,
            IDictionary<string, double> weights)
        {
            CheckInt(totalLayers, "total_layers", 1, null);
            if (peerIds == null || peerIds.Count == 0)
                throw new H8ValidationException("no_peers", "peer_ids cannot be empty");
            if (caps == null || weights == null)
                throw new H8ValidationException("invalid_arg", "caps and weights must not be null");

            long pooled = 0;
            for (int i = 0; i < peerIds.Count; i++) {
                string p = peerIds[i];
                int c = caps[p];
                CheckInt(c, "caps[" + p + "]", 0, null);
                CheckFiniteNumber(weights[p], "weights[" + p + "]", false);
                pooled += c;
            }
            if (pooled < totalLayers) {
                throw new H8InsufficientVramException(
                    "insufficient_pooled_vram",
                    string.Format(CultureInfo.InvariantCulture, "pooled layer capacity {0} < required {1}", pooled, totalLayers));
            }

            var allocFloat = new Dictionary<string, double>(StringComparer.Ordinal);
            var unfilled = new List<string>(peerIds.Count);
            for (int i = 0; i < peerIds.Count; i++) {
                string p = peerIds[i];
                allocFloat[p] = 0.0;
                unfilled.Add(p);
            }

            double remaining = (double)totalLayers;
            while (remaining > 1e-12 && unfilled.Count > 0) {
                double wSum = 0.0;
                for (int i = 0; i < unfilled.Count; i++) wSum += weights[unfilled[i]];
                bool cappedAny = false;
                var nextUnfilled = new List<string>(unfilled.Count);
                for (int i = 0; i < unfilled.Count; i++) {
                    string p = unfilled[i];
                    double share = remaining * (weights[p] / wSum);
                    double headroom = (double)caps[p] - allocFloat[p];
                    if (share >= headroom - 1e-12) {
                        allocFloat[p] = (double)caps[p];
                        remaining -= headroom;
                        cappedAny = true;
                    } else {
                        nextUnfilled.Add(p);
                    }
                }
                if (!cappedAny) {
                    for (int i = 0; i < unfilled.Count; i++) {
                        string p = unfilled[i];
                        allocFloat[p] += remaining * (weights[p] / wSum);
                    }
                    remaining = 0.0;
                    break;
                }
                unfilled = nextUnfilled;
            }

            var baseAlloc = new Dictionary<string, int>(StringComparer.Ordinal);
            int sumBase = 0;
            for (int i = 0; i < peerIds.Count; i++) {
                string p = peerIds[i];
                int b = Math.Min(caps[p], (int)Math.Floor(allocFloat[p] + 1e-12));
                baseAlloc[p] = b;
                sumBase += b;
            }

            int deficit = totalLayers - sumBase;
            if (deficit > 0) {
                var eligible = peerIds.Where(p => baseAlloc[p] < caps[p]).ToList();
                eligible.Sort((a, b) => {
                    double ra = allocFloat[a] - baseAlloc[a];
                    double rb = allocFloat[b] - baseAlloc[b];
                    int cmp = rb.CompareTo(ra);
                    if (cmp != 0) return cmp;
                    cmp = weights[b].CompareTo(weights[a]);
                    if (cmp != 0) return cmp;
                    return string.CompareOrdinal(b, a);
                });
                for (int i = 0; i < deficit && i < eligible.Count; i++) {
                    baseAlloc[eligible[i]] += 1;
                }
            } else if (deficit < 0) {
                var eligible = peerIds.Where(p => baseAlloc[p] > 0).ToList();
                eligible.Sort((a, b) => {
                    double ra = allocFloat[a] - baseAlloc[a];
                    double rb = allocFloat[b] - baseAlloc[b];
                    int cmp = ra.CompareTo(rb);
                    if (cmp != 0) return cmp;
                    cmp = (-weights[a]).CompareTo(-weights[b]);
                    if (cmp != 0) return cmp;
                    return string.CompareOrdinal(a, b);
                });
                int excess = -deficit;
                for (int i = 0; i < excess && i < eligible.Count; i++) {
                    baseAlloc[eligible[i]] -= 1;
                }
            }

            var result = new int[peerIds.Count];
            int totalCheck = 0;
            for (int i = 0; i < peerIds.Count; i++) {
                string p = peerIds[i];
                int v = baseAlloc[p];
                if (v < 0 || v > caps[p])
                    throw new H8InsufficientVramException("waterfill_invariant_failed", "capacity violated for " + p);
                result[i] = v;
                totalCheck += v;
            }
            if (totalCheck != totalLayers)
                throw new H8InsufficientVramException("waterfill_conservation_failed", "layer sum mismatch");
            return result;
        }

        internal static int[] ParallaxDpAllocate(
            IList<string> peerIds,
            int totalLayers,
            IList<int> caps,
            IList<double> weights,
            IList<double> overheadLayerEquiv)
        {
            int nStages = peerIds != null ? peerIds.Count : 0;
            if (nStages == 0)
                throw new H8ValidationException("no_peers", "peer_ids cannot be empty");
            CheckInt(totalLayers, "total_layers", 1, null);
            if (caps == null || weights == null || overheadLayerEquiv == null ||
                caps.Count != nStages || weights.Count != nStages || overheadLayerEquiv.Count != nStages)
                throw new H8ValidationException("invalid_arg", "DP input arrays must match peer_ids length");

            long capSum = 0;
            for (int i = 0; i < nStages; i++) {
                CheckInt(caps[i], "caps[" + i + "]", 0, null);
                CheckFiniteNumber(weights[i], "weights[" + i + "]", false);
                CheckFiniteNumber(overheadLayerEquiv[i], "overhead_layer_equiv[" + i + "]", true);
                capSum += caps[i];
            }
            if (capSum < totalLayers) {
                throw new H8InsufficientVramException(
                    "insufficient_pooled_vram",
                    string.Format(CultureInfo.InvariantCulture, "pooled layer capacity {0} < required {1}", capSum, totalLayers));
            }

            Func<int, int, double> load = (stageI, count) =>
                count == 0 ? 0.0 : (overheadLayerEquiv[stageI] + (double)count) / weights[stageI];

            const double Inf = double.PositiveInfinity;

            // Pass 1: exact minimum bottleneck normalized load
            var dpMin = new double[nStages, totalLayers + 1];
            for (int i = 0; i < nStages; i++) {
                for (int l = 0; l <= totalLayers; l++) dpMin[i, l] = Inf;
            }
            int limit0 = Math.Min(caps[0], totalLayers);
            for (int count = 0; count <= limit0; count++) {
                dpMin[0, count] = load(0, count);
            }
            for (int i = 1; i < nStages; i++) {
                int maxC = caps[i];
                for (int lTot = 0; lTot <= totalLayers; lTot++) {
                    double best = Inf;
                    int lo = Math.Max(0, lTot - maxC);
                    for (int prev = lo; prev <= lTot; prev++) {
                        double prevVal = dpMin[i - 1, prev];
                        if (double.IsPositiveInfinity(prevVal)) continue;
                        double val = Math.Max(prevVal, load(i, lTot - prev));
                        if (val < best) best = val;
                    }
                    dpMin[i, lTot] = best;
                }
            }

            double optMax = dpMin[nStages - 1, totalLayers];
            if (!IsFinite(optMax))
                throw new H8InsufficientVramException("insufficient_pooled_vram", "no feasible DP partition found");
            double capBound = optMax + 1e-12;

            // Pass 2: exact minimum sum-of-squares load within optMax
            var dpSq = new double[nStages, totalLayers + 1];
            var parent = new int[nStages, totalLayers + 1];
            for (int i = 0; i < nStages; i++) {
                for (int l = 0; l <= totalLayers; l++) {
                    dpSq[i, l] = Inf;
                    parent[i, l] = -1;
                }
            }
            for (int count = 0; count <= limit0; count++) {
                double ld = load(0, count);
                if (ld <= capBound) {
                    dpSq[0, count] = ld * ld;
                    parent[0, count] = 0;
                }
            }
            for (int i = 1; i < nStages; i++) {
                int maxC = caps[i];
                for (int lTot = 0; lTot <= totalLayers; lTot++) {
                    double bestSq = Inf;
                    int bestPrev = -1;
                    int lo = Math.Max(0, lTot - maxC);
                    for (int prev = lo; prev <= lTot; prev++) {
                        double prevSq = dpSq[i - 1, prev];
                        if (double.IsPositiveInfinity(prevSq)) continue;
                        double ld = load(i, lTot - prev);
                        if (ld > capBound) continue;
                        double candSq = prevSq + ld * ld;
                        if (candSq < bestSq - 1e-15) {
                            bestSq = candSq;
                            bestPrev = prev;
                        }
                    }
                    dpSq[i, lTot] = bestSq;
                    parent[i, lTot] = bestPrev;
                }
            }

            var counts = new int[nStages];
            int cur = totalLayers;
            for (int i = nStages - 1; i >= 0; i--) {
                int prev = parent[i, cur];
                if (prev < 0)
                    throw new H8InsufficientVramException("dp_backtrack_failed", "failed to reconstruct DP partition");
                counts[i] = cur - prev;
                cur = prev;
            }

            int checkSum = 0;
            for (int i = 0; i < nStages; i++) {
                if (counts[i] < 0 || counts[i] > caps[i])
                    throw new H8InsufficientVramException("dp_invariant_failed", "DP stage capacity exceeded");
                checkSum += counts[i];
            }
            if (checkSum != totalLayers)
                throw new H8InsufficientVramException("dp_conservation_failed", "DP layer sum mismatch");
            return counts;
        }

        static void StageOverheadGib(
            int idx,
            int nStages,
            double embedGib,
            double lmHeadGib,
            out bool hostsEmbed,
            out bool hostsLmHead,
            out double ovh)
        {
            hostsEmbed = idx == 0 && embedGib >= 0.0;
            hostsLmHead = idx == nStages - 1 && lmHeadGib >= 0.0;
            ovh = (hostsEmbed ? embedGib : 0.0) + (hostsLmHead ? lmHeadGib : 0.0);
        }

        static double EvalMaxDecodeMs(
            IList<AdmittedPeerInfo> ordered,
            int[] counts,
            H8ModelSpec model,
            double embedGib,
            double lmHeadGib)
        {
            var active = new List<KeyValuePair<AdmittedPeerInfo, int>>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++) {
                if (counts[i] > 0) active.Add(new KeyValuePair<AdmittedPeerInfo, int>(ordered[i], counts[i]));
            }
            if (active.Count == 0) return double.PositiveInfinity;

            double worst = 0.0;
            for (int idx = 0; idx < active.Count; idx++) {
                bool he;
                bool hl;
                double ovh;
                StageOverheadGib(idx, active.Count, embedGib, lmHeadGib, out he, out hl, out ovh);
                double ms = ((ovh + (double)active[idx].Value * model.PerLayerWeightGib) / active[idx].Key.Peer.DecodeBwGbps) * 1000.0;
                if (ms > worst) worst = ms;
            }
            return worst;
        }

        internal static H8PartitionPlan PlanLanPp(
            IList<H8PeerSpec> peers,
            H8ModelSpec model,
            H8TrustPolicy policy = null,
            double alphaPrefillBlend = 0.0,
            string solver = "dp_hamilton")
        {
            H8TrustPolicy effPolicy = policy ?? new H8TrustPolicy();
            ValidateTrustPolicy(effPolicy);
            ValidateModelSpec(model);

            double alpha = CheckFiniteNumber(alphaPrefillBlend, "alpha_prefill_blend", true);
            if (alpha > 1.0)
                throw new H8ValidationException("out_of_range", "alpha_prefill_blend must be in [0.0, 1.0]");
            if (solver != "dp_hamilton" && solver != "hamilton" && solver != "dp")
                throw new H8ValidationException("invalid_solver", "unsupported solver: " + (solver ?? "null"));

            H8LocalUSplitPlan usplit = ValidateTier2USplit(model, effPolicy);
            List<string> warnings;
            List<AdmittedPeerInfo> admitted = ValidateAndAdmitPeers(peers, model, effPolicy, out warnings);
            if (usplit != null)
                warnings.Add(Tier2InversionWarning);

            int remoteStart;
            int remoteEnd;
            double remoteEmbed;
            double remoteLmHead;
            if (usplit != null) {
                remoteStart = usplit.MiddleLayerStart;
                remoteEnd = usplit.MiddleLayerEnd;
                remoteEmbed = 0.0;
                remoteLmHead = 0.0;
            } else {
                remoteStart = 0;
                remoteEnd = model.NumLayers;
                remoteEmbed = model.EmbedGib;
                remoteLmHead = model.LmHeadGib;
            }
            int remoteLayers = remoteEnd - remoteStart;

            var ordered = admitted.ToList();
            ordered.Sort((a, b) => {
                int cmp = b.Peer.EffectiveVramGib.CompareTo(a.Peer.EffectiveVramGib);
                if (cmp != 0) return cmp;
                cmp = b.Peer.DecodeBwGbps.CompareTo(a.Peer.DecodeBwGbps);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.Peer.PeerId, b.Peer.PeerId);
            });

            double perLGib = model.PerLayerTotalGib;
            var capsMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var capsList = new int[ordered.Count];
            var ovhs = new double[ordered.Count];
            long capSum = 0;
            for (int i = 0; i < ordered.Count; i++) {
                bool he;
                bool hl;
                double ovh;
                StageOverheadGib(i, ordered.Count, remoteEmbed, remoteLmHead, out he, out hl, out ovh);
                double avail = ordered[i].Peer.EffectiveVramGib - ovh;
                int cap = avail >= 0.0 ? (int)Math.Floor((avail + 1e-12) / perLGib) : 0;
                if (cap < 0) cap = 0;
                capsMap[ordered[i].Peer.PeerId] = cap;
                capsList[i] = cap;
                ovhs[i] = ovh;
                capSum += cap;
            }

            if (capSum < remoteLayers) {
                throw new H8InsufficientVramException(
                    "insufficient_pooled_vram",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "pooled layer capacity {0} < required {1} (per_layer={2:0.0000} GiB, embed={3:0.00}, lm_head={4:0.00})",
                        capSum,
                        remoteLayers,
                        perLGib,
                        remoteEmbed,
                        remoteLmHead));
            }

            double bwSum = 0.0;
            double flSum = 0.0;
            for (int i = 0; i < ordered.Count; i++) {
                bwSum += ordered[i].Peer.DecodeBwGbps;
                flSum += ordered[i].Peer.PrefillTflops;
            }

            var orderedIds = new string[ordered.Count];
            var weightsMap = new Dictionary<string, double>(StringComparer.Ordinal);
            var weightsList = new double[ordered.Count];
            var ovhLayerEquiv = new double[ordered.Count];
            for (int i = 0; i < ordered.Count; i++) {
                AdmittedPeerInfo info = ordered[i];
                orderedIds[i] = info.Peer.PeerId;
                double w = alpha * (info.Peer.PrefillTflops / flSum) + (1.0 - alpha) * (info.Peer.DecodeBwGbps / bwSum);
                weightsMap[info.Peer.PeerId] = w;
                weightsList[i] = w;
                ovhLayerEquiv[i] = ovhs[i] / model.PerLayerWeightGib;
            }

            int[] wfCounts = WaterfillHamiltonAllocate(orderedIds, remoteLayers, capsMap, weightsMap);
            int[] dpCounts = ParallaxDpAllocate(orderedIds, remoteLayers, capsList, weightsList, ovhLayerEquiv);

            double wfMaxMs = EvalMaxDecodeMs(ordered, wfCounts, model, remoteEmbed, remoteLmHead);
            double dpMaxMs = EvalMaxDecodeMs(ordered, dpCounts, model, remoteEmbed, remoteLmHead);

            int[] chosenCounts = solver == "hamilton" ? wfCounts : dpCounts;

            var activePairs = new List<KeyValuePair<AdmittedPeerInfo, int>>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++) {
                if (chosenCounts[i] > 0) activePairs.Add(new KeyValuePair<AdmittedPeerInfo, int>(ordered[i], chosenCounts[i]));
            }
            int nAct = activePairs.Count;
            if (nAct == 1) {
                warnings.Add(SinglePeerWarning);
                AdmittedPeerInfo onlyInfo = activePairs[0].Key;
                int onlyC = activePairs[0].Value;
                double fullOvh = remoteEmbed + remoteLmHead;
                if (onlyInfo.Peer.EffectiveVramGib + 1e-12 < fullOvh + (double)onlyC * perLGib) {
                    throw new H8InsufficientVramException(
                        "single_stage_overhead_exceeded",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "single stage {0} cannot hold both embed and lm_head + {1} layers",
                            onlyInfo.Peer.PeerId,
                            onlyC));
                }
            }

            var stages = new H8StageAssignment[nAct];
            int cursor = remoteStart;
            double maxRtt = 0.0;
            double maxStageDecodeMs = 0.0;
            for (int idx = 0; idx < nAct; idx++) {
                AdmittedPeerInfo info = activePairs[idx].Key;
                int c = activePairs[idx].Value;
                bool hostsEmb;
                bool hostsHead;
                double ovh;
                StageOverheadGib(idx, nAct, remoteEmbed, remoteLmHead, out hostsEmb, out hostsHead, out ovh);
                if (nAct == 1) {
                    hostsEmb = usplit == null && remoteEmbed >= 0.0;
                    hostsHead = usplit == null && remoteLmHead >= 0.0;
                } else if (usplit != null) {
                    hostsEmb = false;
                    hostsHead = false;
                }

                double wGib = (double)c * model.PerLayerWeightGib;
                double kvGib = (double)c * model.PerLayerKvAndStateGib;
                double usedGib = ovh + wGib + kvGib;
                if (usedGib > info.Peer.EffectiveVramGib + 1e-9) {
                    throw new H8InsufficientVramException(
                        "stage_reserve_violated",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "stage {0} used {1:0.0000} GiB > usable {2:0.0000} GiB",
                            info.Peer.PeerId,
                            usedGib,
                            info.Peer.EffectiveVramGib));
                }
                int stageCap = (int)Math.Floor(((info.Peer.EffectiveVramGib - ovh) + 1e-12) / perLGib);
                double decodeMs = ((ovh + wGib) / info.Peer.DecodeBwGbps) * 1000.0;

                stages[idx] = new H8StageAssignment {
                    StageIdx = idx,
                    PeerId = info.Peer.PeerId,
                    LayerStart = cursor,
                    LayerEnd = cursor + c,
                    HostsEmbed = hostsEmb,
                    HostsLmHead = hostsHead,
                    WeightGib = wGib,
                    KvAndStateGib = kvGib,
                    OverheadGib = ovh,
                    UsedVramGib = usedGib,
                    EffectiveVramGib = info.Peer.EffectiveVramGib,
                    VramCapLayers = stageCap,
                    EstDecodeMs = decodeMs,
                    RttMs = info.Peer.RttMs,
                    IsRfc1918 = info.IsRfc1918,
                    FpPinned = info.FpPinned,
                    FpPinId = info.FpPinId,
                    EffectiveTrustTier = info.EffectiveTier
                };
                if (info.Peer.RttMs > maxRtt) maxRtt = info.Peer.RttMs;
                if (decodeMs > maxStageDecodeMs) maxStageDecodeMs = decodeMs;
                cursor += c;
            }

            if (stages.Length == 0 || stages[0].LayerStart != remoteStart || stages[stages.Length - 1].LayerEnd != remoteEnd)
                throw new H8InsufficientVramException("conservation_invariant_failed", "stage layer range invariant failed");

            H8ActivationFrameBudget decodeM1Budget = EstimateActivationFrameBudget(1, model.HiddenDim, "int8_absmax");
            int numHops = Math.Max(0, stages.Length - 1) + (usplit != null ? 2 : 0);
            double hopOverheadMs = (double)numHops * (maxRtt + decodeM1Budget.EstTransferMsWebrtc);
            double estDecodeStepMs = maxStageDecodeMs + hopOverheadMs;
            double estDecodeTokS = estDecodeStepMs > 0.0 ? 1000.0 / estDecodeStepMs : 0.0;
            string disclosure = BuildPrivacyDisclosure(effPolicy.TrustTier, usplit);

            var stageTelemetry = new object[stages.Length];
            for (int i = 0; i < stages.Length; i++) {
                H8StageAssignment st = stages[i];
                stageTelemetry[i] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["stage_idx"] = st.StageIdx,
                    ["peer_id"] = st.PeerId,
                    ["layer_range"] = new[] { st.LayerStart, st.LayerEnd },
                    ["layers"] = st.LayerCount,
                    ["used_vram_gib"] = Math.Round(st.UsedVramGib, 4),
                    ["headroom_gib"] = Math.Round(st.HeadroomGib, 4),
                    ["est_decode_ms"] = Math.Round(st.EstDecodeMs, 4),
                    ["is_rfc1918"] = st.IsRfc1918,
                    ["fp_pinned"] = st.FpPinned,
                    ["fp_pin_id"] = st.FpPinId
                };
            }

            var rawTelemetry = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema"] = "arcane-h8-pp-telemetry-v1",
                ["model_id"] = model.ModelId,
                ["trust_tier"] = TrustTierLabel(effPolicy.TrustTier),
                ["solver"] = solver,
                ["total_layers"] = model.NumLayers,
                ["remote_layer_range"] = new[] { remoteStart, remoteEnd },
                ["stage_count"] = stages.Length,
                ["max_rtt_ms"] = Math.Round(maxRtt, 4),
                ["est_decode_step_ms"] = Math.Round(estDecodeStepMs, 4),
                ["est_decode_tok_s"] = Math.Round(estDecodeTokS, 3),
                ["raw_tokens_on_wire"] = false,
                ["privacy_warning"] = disclosure,
                ["warnings"] = warnings.ToArray(),
                ["stages"] = stageTelemetry
            };
            if (effPolicy.TrustTier == H8TrustTier.Tier1TrustedRoom)
                rawTelemetry["entropy_sufficient"] = true;
            if (usplit != null) {
                rawTelemetry["u_split_k"] = usplit.K;
                rawTelemetry["local_input_layers"] = new[] { usplit.InputLayerStart, usplit.InputLayerEnd };
                rawTelemetry["local_output_layers"] = new[] { usplit.OutputLayerStart, usplit.OutputLayerEnd };
            }

            var scrubbedTelemetry = (Dictionary<string, object>)ScrubTelemetry(rawTelemetry);

            return new H8PartitionPlan {
                ModelId = model.ModelId,
                TotalLayers = model.NumLayers,
                RemoteLayerStart = remoteStart,
                RemoteLayerEnd = remoteEnd,
                TrustTier = effPolicy.TrustTier,
                SolverUsed = solver,
                AlphaPrefillBlend = alpha,
                Stages = stages,
                LocalUSplit = usplit,
                WaterfillHamiltonCounts = wfCounts,
                DpOptimalCounts = dpCounts,
                WaterfillMaxStageMs = wfMaxMs,
                DpOptimalMaxStageMs = dpMaxMs,
                MaxRttMs = maxRtt,
                EstDecodeStepMs = estDecodeStepMs,
                EstDecodeTokS = estDecodeTokS,
                DecodeM1Int8Budget = decodeM1Budget,
                Warnings = warnings.ToArray(),
                PrivacyDisclosure = disclosure,
                Telemetry = scrubbedTelemetry,
                AssumptionTag = ModelAssumptionTag
            };
        }

        internal static H8LanWaterfillPlanResult TryPlanLanPp(
            IList<H8PeerSpec> peers,
            H8ModelSpec model,
            H8TrustPolicy policy = null,
            double alphaPrefillBlend = 0.0,
            string solver = "dp_hamilton")
        {
            try {
                H8PartitionPlan plan = PlanLanPp(peers, model, policy, alphaPrefillBlend, solver);
                string diag = string.Format(
                    CultureInfo.InvariantCulture,
                    "lan_pp=ok model={0} tier={1} stages={2} solver={3} max_rtt_ms={4:0.####} est_decode_step_ms={5:0.####}",
                    plan.ModelId,
                    TrustTierLabel(plan.TrustTier),
                    plan.Stages.Length,
                    plan.SolverUsed,
                    plan.MaxRttMs,
                    plan.EstDecodeStepMs);
                return new H8LanWaterfillPlanResult {
                    Succeeded = true,
                    Plan = plan,
                    RedactedDiagnostic = diag
                };
            } catch (H8SchedulerException ex) {
                return new H8LanWaterfillPlanResult {
                    Succeeded = false,
                    ErrorCode = ex.Code,
                    ErrorMessage = ex.Message,
                    RedactedDiagnostic = "lan_pp=failed error_code=" + ex.Code + " error=" + ex.Message
                };
            }
        }

        internal static H8FailoverResult ReplanOnPeerDisconnect(
            IList<H8PeerSpec> allPeers,
            string failedPeerId,
            H8ModelSpec model,
            H8TrustPolicy policy = null,
            H8CircuitBreaker breaker = null,
            bool firstTokenCommitted = false,
            double alphaPrefillBlend = 0.0,
            string solver = "dp_hamilton",
            bool raiseOnAbort = false)
        {
            CheckSafeId(failedPeerId, "failed_peer_id");
            H8CircuitBreaker cb = breaker ?? new H8CircuitBreaker();
            cb.RecordDisconnect(failedPeerId, "peer_disconnected");

            var survivors = new List<H8PeerSpec>();
            if (allPeers != null) {
                for (int i = 0; i < allPeers.Count; i++) {
                    if (allPeers[i] != null && !cb.IsTripped(allPeers[i].PeerId))
                        survivors.Add(allPeers[i]);
                }
            }

            string streamAction = firstTokenCommitted ? "abort_stream_do_not_splice" : "pre_commit_replan";
            var baseWarnings = new List<string>();
            if (firstTokenCommitted)
                baseWarnings.Add(FailoverLiveStreamWarning);

            if (survivors.Count == 0) {
                var err = new H8InsufficientVramException(
                    "no_surviving_peers",
                    "no peers remain after " + failedPeerId + " disconnect");
                if (raiseOnAbort) throw err;
                return new H8FailoverResult {
                    Ok = false,
                    Status = "aborted_fail_closed",
                    FailedPeerId = failedPeerId,
                    LiveStreamAction = streamAction,
                    NewPlan = null,
                    ReasonCode = err.Code,
                    Message = err.Message,
                    Warnings = baseWarnings.ToArray()
                };
            }

            H8PartitionPlan newPlan;
            try {
                newPlan = PlanLanPp(survivors, model, policy, alphaPrefillBlend, solver);
            } catch (H8SchedulerException ex) {
                if (raiseOnAbort) throw;
                return new H8FailoverResult {
                    Ok = false,
                    Status = "aborted_fail_closed",
                    FailedPeerId = failedPeerId,
                    LiveStreamAction = streamAction,
                    NewPlan = null,
                    ReasonCode = ex.Code,
                    Message = ex.Message,
                    Warnings = baseWarnings.ToArray()
                };
            }

            var outWarnings = new List<string>(baseWarnings);
            outWarnings.Add(FailoverRepartitionWarning);
            if (newPlan.Warnings != null) outWarnings.AddRange(newPlan.Warnings);

            return new H8FailoverResult {
                Ok = true,
                Status = "repartitioned",
                FailedPeerId = failedPeerId,
                LiveStreamAction = streamAction,
                NewPlan = newPlan,
                ReasonCode = null,
                Message = string.Format(
                    CultureInfo.InvariantCulture,
                    "re-partitioned cleanly across {0} surviving peer(s)",
                    newPlan.Stages.Length),
                Warnings = outWarnings.ToArray()
            };
        }

        internal static Dictionary<string, object> SimulateReferenceScenarios()
        {
            string fpA = "sha256:" + string.Concat(Enumerable.Repeat("a1", 32));
            string fpB = "sha256:" + string.Concat(Enumerable.Repeat("b2", 32));
            string fpC = "sha256:" + string.Concat(Enumerable.Repeat("c3", 32));

            var p32 = new H8PeerSpec {
                PeerId = "lan_b70_32g",
                VramFreeGib = 30.0,
                VramReserveGib = 0.5,
                DecodeBwGbps = 608.0,
                PrefillTflops = 183.5,
                IpAddress = "192.168.10.10",
                RttMs = 0.45,
                DtlsFingerprintPresented = fpA,
                DtlsFingerprintPinned = fpA
            };
            var p16 = new H8PeerSpec {
                PeerId = "lan_rx9060_16g",
                VramFreeGib = 15.0,
                VramReserveGib = 0.5,
                DecodeBwGbps = 320.0,
                PrefillTflops = 96.0,
                IpAddress = "192.168.10.11",
                RttMs = 0.55,
                DtlsFingerprintPresented = fpB,
                DtlsFingerprintPinned = fpB
            };
            var m70 = new H8ModelSpec {
                ModelId = "llama3-70b-q4-sim",
                NumLayers = 80,
                HiddenDim = 8192,
                PerLayerWeightGib = 0.50,
                EmbedGib = 0.45,
                LmHeadGib = 0.50,
                KvPerTokenPerLayerBytes = 4096.0,
                TargetCtxTokens = 4096
            };
            var t0Policy = new H8TrustPolicy { TrustTier = H8TrustTier.Tier0PinnedLan };
            H8PartitionPlan plan70 = PlanLanPp(new[] { p32, p16 }, m70, t0Policy);
            H8GPipeScheduleEstimate gpipe70 = EstimateGPipeSchedule(
                plan70,
                new Dictionary<string, H8PeerSpec>(StringComparer.Ordinal) {
                    [p32.PeerId] = p32,
                    [p16.PeerId] = p16
                },
                m70,
                2048,
                256,
                "int8_absmax");
            H8FailoverResult fail70 = ReplanOnPeerDisconnect(
                new[] { p32, p16 },
                p16.PeerId,
                m70,
                t0Policy,
                null,
                true);

            var p48 = new H8PeerSpec {
                PeerId = "lan_node_48g",
                VramFreeGib = 46.0,
                VramReserveGib = 0.5,
                DecodeBwGbps = 1008.0,
                PrefillTflops = 330.0,
                IpAddress = "10.0.1.10",
                RttMs = 0.40,
                DtlsFingerprintPresented = fpA,
                DtlsFingerprintPinned = fpA
            };
            var p32b = new H8PeerSpec {
                PeerId = "lan_node_32g",
                VramFreeGib = 30.0,
                VramReserveGib = 0.5,
                DecodeBwGbps = 608.0,
                PrefillTflops = 183.5,
                IpAddress = "10.0.1.11",
                RttMs = 0.50,
                DtlsFingerprintPresented = fpB,
                DtlsFingerprintPinned = fpB
            };
            var p24 = new H8PeerSpec {
                PeerId = "lan_node_24g",
                VramFreeGib = 22.5,
                VramReserveGib = 0.5,
                DecodeBwGbps = 672.0,
                PrefillTflops = 130.0,
                IpAddress = "10.0.1.12",
                RttMs = 0.60,
                DtlsFingerprintPresented = fpC,
                DtlsFingerprintPinned = fpC
            };
            var m125 = new H8ModelSpec {
                ModelId = "dense-125b-q4-sim",
                NumLayers = 96,
                HiddenDim = 12288,
                PerLayerWeightGib = 0.72,
                EmbedGib = 0.60,
                LmHeadGib = 0.60,
                KvPerTokenPerLayerBytes = 4096.0,
                TargetCtxTokens = 4096
            };
            H8PartitionPlan plan125 = PlanLanPp(new[] { p48, p32b, p24 }, m125, t0Policy);
            H8GPipeScheduleEstimate gpipe125 = EstimateGPipeSchedule(
                plan125,
                new Dictionary<string, H8PeerSpec>(StringComparer.Ordinal) {
                    [p48.PeerId] = p48,
                    [p32b.PeerId] = p32b,
                    [p24.PeerId] = p24
                },
                m125,
                2048,
                256,
                "int8_absmax");
            H8FailoverResult fail125Ok = ReplanOnPeerDisconnect(
                new[] { p48, p32b, p24 },
                p24.PeerId,
                m125,
                t0Policy);

            var t2Policy = new H8TrustPolicy {
                TrustTier = H8TrustTier.Tier2USplitSwarm,
                USplitK = 4,
                RawTokensOnWire = false,
                LocalClientVramGib = 8.0
            };
            H8PartitionPlan planT2 = PlanLanPp(new[] { p32, p16 }, m70, t2Policy);

            var raw = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["assumption_tag"] = ModelAssumptionTag,
                ["scenario_1_70b_16g_32g"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["plan"] = plan70.Telemetry,
                    ["waterfill_hamilton_counts"] = plan70.WaterfillHamiltonCounts,
                    ["dp_optimal_counts"] = plan70.DpOptimalCounts,
                    ["waterfill_max_stage_ms"] = Math.Round(plan70.WaterfillMaxStageMs, 4),
                    ["dp_optimal_max_stage_ms"] = Math.Round(plan70.DpOptimalMaxStageMs, 4),
                    ["gpipe_2048_mb256_int8"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["num_microbatches"] = gpipe70.NumMicrobatches,
                        ["bubble_fraction"] = Math.Round(gpipe70.BubbleFraction, 4),
                        ["est_total_prefill_ms"] = Math.Round(gpipe70.EstTotalPrefillMs, 3),
                        ["pipeline_speedup_vs_serial"] = Math.Round(gpipe70.PipelineSpeedupVsSerial, 3),
                        ["act_msg_bytes"] = gpipe70.ActivationBudget.TotalMessageBytes,
                        ["sctp_chunk_count"] = gpipe70.ActivationBudget.ChunkCount,
                        ["max_wire_chunk_bytes"] = gpipe70.ActivationBudget.MaxWireChunkBytes
                    },
                    ["disconnect_16g"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["status"] = fail70.Status,
                        ["reason_code"] = fail70.ReasonCode,
                        ["live_stream_action"] = fail70.LiveStreamAction
                    }
                },
                ["scenario_2_125b_3peer"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["plan"] = plan125.Telemetry,
                    ["waterfill_hamilton_counts"] = plan125.WaterfillHamiltonCounts,
                    ["dp_optimal_counts"] = plan125.DpOptimalCounts,
                    ["gpipe_2048_mb256_int8"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["num_microbatches"] = gpipe125.NumMicrobatches,
                        ["bubble_fraction"] = Math.Round(gpipe125.BubbleFraction, 4),
                        ["est_total_prefill_ms"] = Math.Round(gpipe125.EstTotalPrefillMs, 3),
                        ["pipeline_speedup_vs_serial"] = Math.Round(gpipe125.PipelineSpeedupVsSerial, 3),
                        ["act_msg_bytes"] = gpipe125.ActivationBudget.TotalMessageBytes,
                        ["sctp_chunk_count"] = gpipe125.ActivationBudget.ChunkCount,
                        ["max_wire_chunk_bytes"] = gpipe125.ActivationBudget.MaxWireChunkBytes
                    },
                    ["disconnect_24g"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["status"] = fail125Ok.Status,
                        ["live_stream_action"] = fail125Ok.LiveStreamAction,
                        ["new_stage_count"] = fail125Ok.NewPlan != null ? fail125Ok.NewPlan.Stages.Length : 0,
                        ["new_ranges"] = fail125Ok.NewPlan != null
                            ? fail125Ok.NewPlan.Stages.Select(s => new[] { s.LayerStart, s.LayerEnd }).ToArray()
                            : Array.Empty<int[]>()
                    }
                },
                ["scenario_3_tier2_usplit_k4"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["plan"] = planT2.Telemetry,
                    ["local_input_layers"] = planT2.LocalUSplit != null
                        ? new[] { planT2.LocalUSplit.InputLayerStart, planT2.LocalUSplit.InputLayerEnd }
                        : null,
                    ["local_output_layers"] = planT2.LocalUSplit != null
                        ? new[] { planT2.LocalUSplit.OutputLayerStart, planT2.LocalUSplit.OutputLayerEnd }
                        : null,
                    ["local_vram_required_gib"] = planT2.LocalUSplit != null
                        ? (object)Math.Round(planT2.LocalUSplit.LocalVramRequiredGib, 4)
                        : null
                }
            };

            return (Dictionary<string, object>)ScrubTelemetry(raw);
        }
    }
}
