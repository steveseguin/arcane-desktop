// Pure C# 7.3 / .NET Framework 4.x port of plateautree_gdn.{h,c} (MIT-0 reference oracle)
// Backlog K8: PlateauTree MoE Expert-Fanout Pruner + B<=3..4 Wide-MTP Gate +
//             CONF_GATE=0.85 Hysteresis + 257-Float GDN Checkpoint / Rollback / Replay Ring
//
// Zero external dependencies, pure managed C# 7.3 (.NET Framework 4.x).
// Exact bit-level IEEE-754 binary32 preservation (-0.0f, +0.0f, subnormals, FLT_MIN/MAX) and
// strict fail-closed atomicity (destination buffers & ring state untouched on ANY error).
// Synthetic oracle/policy constants are [MODEL_ASSUMPTION] — never cited as native silicon data.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcaneDesktop
{
    internal enum PtgStatus
    {
        Ok = 0,
        ErrInvalidArg = -1,
        ErrRange = -2,
        ErrOverflow = -3,
        ErrNonFinite = -4,
        ErrTreeTopology = -5,
        ErrTreeCycle = -6,
        ErrTreeDepth = -7,
        ErrTreeExpertId = -8,
        ErrTreeBudget = -9,
        ErrTreeScore = -10,
        ErrTruncated = -11,
        ErrBadMagic = -12,
        ErrBadVersion = -13,
        ErrBadHeader = -14,
        ErrBadHdrCrc = -15,
        ErrBadCrc32c = -16,
        ErrBadFnv64 = -17,
        ErrAbaMismatch = -18,
        ErrGenExhausted = -19
    }

    internal enum PtgTreePolicy
    {
        Auto = 0,
        TreeCap = 1,
        LinearOnly = 2
    }

    internal enum PtgTreeMode
    {
        Ar = 0,
        Linear = 1,
        Tree = 2
    }

    internal enum PtgSpecMode
    {
        StandardAr = 0,
        NarrowMtp = 1,
        WideMtp = 2
    }

    internal enum PtgConfMode
    {
        Tree = 0,
        LinearChain = 1,
        FailSafeAr = 2
    }

    internal sealed class PtgTreeNode
    {
        internal int ParentIdx { get; set; }
        internal uint TokenId { get; set; }
        internal ushort Depth { get; set; }
        internal ushort NExperts { get; set; }
        internal ushort[] Experts { get; set; } = new ushort[K8PlateauTreeGdnService.MaxTopKExperts];
        internal float MarginalProb { get; set; }
        internal float Score { get; set; }

        internal PtgTreeNode Clone()
        {
            var exp = new ushort[K8PlateauTreeGdnService.MaxTopKExperts];
            if (Experts != null) {
                int len = Math.Min(Experts.Length, exp.Length);
                Array.Copy(Experts, 0, exp, 0, len);
            }
            return new PtgTreeNode {
                ParentIdx = ParentIdx,
                TokenId = TokenId,
                Depth = Depth,
                NExperts = NExperts,
                Experts = exp,
                MarginalProb = MarginalProb,
                Score = Score
            };
        }
    }

    internal struct PtgMoeCostParams
    {
        internal double CBase { get; set; }
        internal double CExpert { get; set; }
        internal double CToken { get; set; }
        internal double CTile { get; set; }
        internal uint TileAlign { get; set; }
    }

    internal sealed class PtgTreeCfg
    {
        internal uint NumExperts { get; set; }
        internal uint MaxExpertsPerToken { get; set; }
        internal uint MaxDepth { get; set; }
        internal uint UniqueExpertCap { get; set; }
        internal uint MaxKeptNodes { get; set; }
        internal PtgTreePolicy Policy { get; set; }
        internal bool UseCallerScore { get; set; }
        internal bool EnforceSpeedupGuard { get; set; }
        internal bool RequireMonotoneScores { get; set; }
        internal double MinSpeedupRatio { get; set; }
        internal PtgMoeCostParams Cost { get; set; }
    }

    internal struct PtgPruneResult
    {
        internal ulong KeptMask { get; set; }
        internal uint[] KeptIndices { get; set; }
        internal int[] RemappedParent { get; set; }
        internal uint KeptCount { get; set; }
        internal uint PrunedCount { get; set; }
        internal uint RawUniqueExperts { get; set; }
        internal uint UniqueExpertsTotal { get; set; }
        internal uint UniqueExpertsAdded { get; set; }
        internal uint RootUniqueExperts { get; set; }
        internal uint BudgetCappedStops { get; set; }
        internal uint SpeedupGuardTrips { get; set; }
        internal double RawExpectedTokens { get; set; }
        internal double PrunedExpectedTokens { get; set; }
        internal double RawStepCost { get; set; }
        internal double PrunedStepCost { get; set; }
        internal double RawEstimatedSpeedup { get; set; }
        internal double PrunedEstimatedSpeedup { get; set; }
        internal double LinearBestSpeedup { get; set; }
        internal double FanoutRatio { get; set; }
        internal PtgTreeMode ModeSelected { get; set; }
    }

    internal struct PtgWideMtpCfg
    {
        internal uint MaxWideBatch { get; set; }
        internal uint ReenableBatch { get; set; }
        internal uint ReenableDwell { get; set; }
        internal uint NarrowMtpMaxBatch { get; set; }
        internal uint WideWidth { get; set; }
        internal double MinSpeedupRatio { get; set; }
        internal bool Enabled { get; set; }
    }

    internal sealed class PtgWideMtpGate
    {
        internal PtgWideMtpCfg Cfg { get; set; }
        internal bool WideActive { get; set; }
        internal uint EligibleStreak { get; set; }
        internal uint LastBatchSize { get; set; }
        internal uint Transitions { get; set; }
        internal uint FastCuts { get; set; }
        internal uint PerfFaults { get; set; }
    }

    internal struct PtgWideMtpDecision
    {
        internal bool AllowWideMtp { get; set; }
        internal uint DraftWidth { get; set; }
        internal PtgSpecMode RecommendedMode { get; set; }
        internal uint ReasonFlags { get; set; }
    }

    internal struct PtgConfCfg
    {
        internal float EnterLinearThresh { get; set; }
        internal float ExitLinearThresh { get; set; }
        internal float EmaAlpha { get; set; }
        internal uint EnterConsecutive { get; set; }
        internal uint ExitConsecutive { get; set; }
        internal uint MinDwellSteps { get; set; }
        internal uint RecoverConsecutive { get; set; }
        internal bool StartLinear { get; set; }
    }

    internal sealed class PtgConfSm
    {
        internal PtgConfCfg Cfg { get; set; }
        internal PtgConfMode Mode { get; set; }
        internal PtgConfMode ResumeMode { get; set; }
        internal bool EmaInitialized { get; set; }
        internal float EmaConf { get; set; }
        internal float LastConf { get; set; }
        internal uint ConsecutiveHigh { get; set; }
        internal uint ConsecutiveLow { get; set; }
        internal uint ConsecutiveValidRecover { get; set; }
        internal uint DwellRemaining { get; set; }
        internal uint Transitions { get; set; }
        internal uint EnterLinearCount { get; set; }
        internal uint ExitLinearCount { get; set; }
        internal uint FaultCount { get; set; }
    }

    internal struct PtgGdnHdr
    {
        internal uint Magic { get; set; }
        internal uint Version { get; set; }
        internal ulong Generation { get; set; }
        internal uint SeqPos { get; set; }
        internal uint LayerId { get; set; }
        internal uint SlotIndex { get; set; }
        internal uint PayloadFloats { get; set; }
        internal uint PayloadBytes { get; set; }
        internal uint Flags { get; set; }
        internal uint Reserved { get; set; }
        internal uint PayloadCrc32c { get; set; }
        internal ulong PayloadFnv1a64 { get; set; }
        internal uint TotalBytes { get; set; }
        internal uint HdrCrc32c { get; set; }
    }

    internal struct PtgGdnHandle
    {
        internal ulong Generation { get; set; }
        internal uint SlotIndex { get; set; }
        internal uint SeqPos { get; set; }
        internal uint LayerId { get; set; }
    }

    internal sealed class PtgGdnSlot
    {
        internal byte[] Frame { get; set; } = new byte[K8PlateauTreeGdnService.GdnFrameBytes];
    }

    internal sealed class PtgGdnRing
    {
        internal PtgGdnSlot[] Slots { get; set; }
        internal uint Capacity { get; set; }
        internal uint WriteCursor { get; set; }
        internal uint ValidCount { get; set; }
        internal ulong NextGeneration { get; set; }
    }

    internal struct PtgGdnReplayStep
    {
        internal uint TokenId { get; set; }
        internal float Decay { get; set; }
        internal float WriteBeta { get; set; }
        internal float KeyScale { get; set; }
        internal float ValueScale { get; set; }
    }

    internal sealed class K8PlateauTreeGdnRequest
    {
        internal PtgTreeNode[] TreeNodes { get; set; }
        internal PtgTreeCfg TreeConfig { get; set; }

        internal bool EvaluateWideMtp { get; set; }
        internal uint BatchSize { get; set; }
        internal double MeasuredSpeedupRatio { get; set; }
        internal bool HasMeasuredSpeedupRatio { get; set; }
        internal PtgWideMtpCfg? WideMtpConfig { get; set; }
        internal PtgWideMtpGate WideMtpGate { get; set; }

        internal bool EvaluateConfidence { get; set; }
        internal float DraftConfidence { get; set; }
        internal PtgConfSm ConfidenceStateMachine { get; set; }

        internal PtgGdnRing GdnRing { get; set; }
        internal PtgGdnHandle? GdnRootHandle { get; set; }
        internal PtgGdnReplayStep[] GdnReplaySteps { get; set; }
        internal bool GdnPersistReplayCheckpoint { get; set; }
    }

    internal sealed class K8PlateauTreeGdnEvaluation
    {
        internal bool Succeeded { get; set; }
        internal PtgStatus OverallStatus { get; set; }
        internal string OverallStatusText { get; set; } = "OK";

        internal bool TreeEvaluated { get; set; }
        internal PtgStatus TreeStatus { get; set; }
        internal PtgPruneResult TreeResult { get; set; }

        internal bool WideMtpEvaluated { get; set; }
        internal PtgStatus WideMtpStatus { get; set; }
        internal PtgWideMtpDecision WideMtpDecision { get; set; }

        internal bool ConfEvaluated { get; set; }
        internal PtgStatus ConfStatus { get; set; }
        internal PtgConfMode ConfMode { get; set; }

        internal bool GdnEvaluated { get; set; }
        internal PtgStatus GdnStatus { get; set; }
        internal float[] GdnState257 { get; set; }
        internal PtgGdnHdr GdnHeader { get; set; }
        internal PtgGdnHandle? GdnNewHandle { get; set; }

        internal string Diagnostic { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["overall_status"] = OverallStatusText,
                ["tree_evaluated"] = TreeEvaluated,
                ["tree_status"] = TreeEvaluated ? K8PlateauTreeGdnService.StatusStr(TreeStatus) : null,
                ["tree_mode"] = TreeEvaluated && TreeStatus == PtgStatus.Ok ? TreeResult.ModeSelected.ToString() : null,
                ["tree_kept_count"] = TreeEvaluated && TreeStatus == PtgStatus.Ok ? (object)TreeResult.KeptCount : null,
                ["tree_unique_experts"] = TreeEvaluated && TreeStatus == PtgStatus.Ok ? (object)TreeResult.UniqueExpertsTotal : null,
                ["wide_mtp_evaluated"] = WideMtpEvaluated,
                ["wide_mtp_status"] = WideMtpEvaluated ? K8PlateauTreeGdnService.StatusStr(WideMtpStatus) : null,
                ["allow_wide_mtp"] = WideMtpEvaluated ? (object)WideMtpDecision.AllowWideMtp : null,
                ["conf_evaluated"] = ConfEvaluated,
                ["conf_status"] = ConfEvaluated ? K8PlateauTreeGdnService.StatusStr(ConfStatus) : null,
                ["conf_mode"] = ConfEvaluated ? ConfMode.ToString() : null,
                ["gdn_evaluated"] = GdnEvaluated,
                ["gdn_status"] = GdnEvaluated ? K8PlateauTreeGdnService.StatusStr(GdnStatus) : null,
                ["diagnostic"] = Diagnostic ?? ""
            };
        }
    }

    internal static class K8PlateauTreeGdnService
    {
        internal const uint MaxNodes = 64u;
        internal const uint MaxDepth = 16u;
        internal const uint MaxTopKExperts = 16u;
        internal const uint MaxExperts = 512u;
        internal const int ExpertBitsetWords = 8; // 512 / 64

        internal const uint WideMtpDefaultMaxBatch = 3u;
        internal const uint WideMtpAltMaxBatch = 4u;
        internal const uint WideMtpMaxCfgBatch = 4u;
        internal const uint WideMtpDefaultWidth = 4u;

        internal const float ConfGateDefault = 0.85f;
        internal const float ConfExitDefault = 0.78f;
        internal const uint ConfEnterConsecDefault = 2u;
        internal const uint ConfExitConsecDefault = 3u;
        internal const uint ConfDwellDefault = 4u;
        internal const uint ConfRecoverConsecDefault = 3u;

        internal const int GdnRecordFloats = 257;
        internal const int GdnPayloadBytes = GdnRecordFloats * 4; // 1028 B
        internal const int GdnHeaderBytes = 64;
        internal const int GdnFrameBytes = GdnHeaderBytes + GdnPayloadBytes; // 1092 B
        internal const uint GdnMagic = 0x50544731u; // "PTG1"
        internal const uint GdnVersion = 1u;
        internal const uint GdnMinRingSlots = 1u;
        internal const uint GdnMaxRingSlots = 64u;
        internal const uint GdnMaxReplaySteps = 64u;

        internal const uint GdnFlagCommitted = 1u << 0;
        internal const uint GdnFlagCheckpoint = 1u << 1;
        internal const uint GdnFlagReplayDerived = 1u << 2;

        internal const uint WmtpReasonOk = 0u;
        internal const uint WmtpReasonBatchOverGate = 1u << 0;
        internal const uint WmtpReasonDisabled = 1u << 1;
        internal const uint WmtpReasonPerfRegress = 1u << 2;
        internal const uint WmtpReasonNonFinite = 1u << 3;
        internal const uint WmtpReasonNarrowFallback = 1u << 4;
        internal const uint WmtpReasonHysteresisHold = 1u << 5;

        // =========================================================================
        // Bit-Exact IEEE 754 Helpers & Endianness & Checksums (Pure Managed)
        // =========================================================================

        internal static uint F32ToU32(float x)
        {
            byte[] b = BitConverter.GetBytes(x);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            return ((uint)b[0])
                 | ((uint)b[1] << 8)
                 | ((uint)b[2] << 16)
                 | ((uint)b[3] << 24);
        }

        internal static float U32ToF32(uint u)
        {
            byte[] b = new byte[4];
            b[0] = (byte)(u & 0xFFu);
            b[1] = (byte)((u >> 8) & 0xFFu);
            b[2] = (byte)((u >> 16) & 0xFFu);
            b[3] = (byte)((u >> 24) & 0xFFu);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            return BitConverter.ToSingle(b, 0);
        }

        internal static ulong F64ToU64(double x)
        {
            return unchecked((ulong)BitConverter.DoubleToInt64Bits(x));
        }

        internal static bool F32IsFinite(float x)
        {
            uint u = F32ToU32(x);
            return ((u >> 23) & 0xFFu) != 0xFFu;
        }

        internal static bool F64IsFinite(double x)
        {
            ulong u = F64ToU64(x);
            return ((u >> 52) & 0x7FFUL) != 0x7FFUL;
        }

        static void PutLe32(byte[] dst, int off, uint v)
        {
            dst[off] = (byte)(v & 0xFFu);
            dst[off + 1] = (byte)((v >> 8) & 0xFFu);
            dst[off + 2] = (byte)((v >> 16) & 0xFFu);
            dst[off + 3] = (byte)((v >> 24) & 0xFFu);
        }

        static uint GetLe32(byte[] src, int off)
        {
            return ((uint)src[off])
                 | ((uint)src[off + 1] << 8)
                 | ((uint)src[off + 2] << 16)
                 | ((uint)src[off + 3] << 24);
        }

        static void PutLe64(byte[] dst, int off, ulong v)
        {
            dst[off] = (byte)(v & 0xFFUL);
            dst[off + 1] = (byte)((v >> 8) & 0xFFUL);
            dst[off + 2] = (byte)((v >> 16) & 0xFFUL);
            dst[off + 3] = (byte)((v >> 24) & 0xFFUL);
            dst[off + 4] = (byte)((v >> 32) & 0xFFUL);
            dst[off + 5] = (byte)((v >> 40) & 0xFFUL);
            dst[off + 6] = (byte)((v >> 48) & 0xFFUL);
            dst[off + 7] = (byte)((v >> 56) & 0xFFUL);
        }

        static ulong GetLe64(byte[] src, int off)
        {
            return ((ulong)src[off])
                 | ((ulong)src[off + 1] << 8)
                 | ((ulong)src[off + 2] << 16)
                 | ((ulong)src[off + 3] << 24)
                 | ((ulong)src[off + 4] << 32)
                 | ((ulong)src[off + 5] << 40)
                 | ((ulong)src[off + 6] << 48)
                 | ((ulong)src[off + 7] << 56);
        }

        internal static string StatusStr(PtgStatus st)
        {
            switch (st) {
                case PtgStatus.Ok: return "OK";
                case PtgStatus.ErrInvalidArg: return "ERR_INVALID_ARG";
                case PtgStatus.ErrRange: return "ERR_RANGE";
                case PtgStatus.ErrOverflow: return "ERR_OVERFLOW";
                case PtgStatus.ErrNonFinite: return "ERR_NON_FINITE";
                case PtgStatus.ErrTreeTopology: return "ERR_TREE_TOPOLOGY";
                case PtgStatus.ErrTreeCycle: return "ERR_TREE_CYCLE";
                case PtgStatus.ErrTreeDepth: return "ERR_TREE_DEPTH";
                case PtgStatus.ErrTreeExpertId: return "ERR_TREE_EXPERT_ID";
                case PtgStatus.ErrTreeBudget: return "ERR_TREE_BUDGET";
                case PtgStatus.ErrTreeScore: return "ERR_TREE_SCORE";
                case PtgStatus.ErrTruncated: return "ERR_TRUNCATED";
                case PtgStatus.ErrBadMagic: return "ERR_BAD_MAGIC";
                case PtgStatus.ErrBadVersion: return "ERR_BAD_VERSION";
                case PtgStatus.ErrBadHeader: return "ERR_BAD_HEADER";
                case PtgStatus.ErrBadHdrCrc: return "ERR_BAD_HDR_CRC";
                case PtgStatus.ErrBadCrc32c: return "ERR_BAD_CRC32C";
                case PtgStatus.ErrBadFnv64: return "ERR_BAD_FNV64";
                case PtgStatus.ErrAbaMismatch: return "ERR_ABA_MISMATCH";
                case PtgStatus.ErrGenExhausted: return "ERR_GEN_EXHAUSTED";
                default: return "ERR_UNKNOWN";
            }
        }

        internal static uint Crc32c(byte[] data, int offset, int len)
        {
            if (data == null) return 0u;
            uint crc = 0xFFFFFFFFu;
            unchecked {
                for (int i = 0; i < len; i++) {
                    crc ^= (uint)data[offset + i];
                    for (int b = 0; b < 8; b++) {
                        uint mask = (uint)(-(int)(crc & 1u));
                        crc = (crc >> 1) ^ (0x82F63B78u & mask);
                    }
                }
                return crc ^ 0xFFFFFFFFu;
            }
        }

        internal static ulong Fnv1a64(byte[] data, int offset, int len)
        {
            ulong h = 0xCBF29CE484222325UL;
            if (data == null) return h;
            unchecked {
                for (int i = 0; i < len; i++) {
                    h ^= (ulong)data[offset + i];
                    h *= 0x100000001B3UL;
                }
            }
            return h;
        }

        // =========================================================================
        // 1. PlateauTree MoE Expert-Fanout Tree Pruner
        // =========================================================================

        sealed class ExpertSet
        {
            internal readonly ulong[] Words = new ulong[ExpertBitsetWords];
            internal uint Count;

            internal void Clear()
            {
                Array.Clear(Words, 0, Words.Length);
                Count = 0u;
            }

            internal bool Has(uint eid)
            {
                return (Words[eid >> 6] & (1UL << (int)(eid & 63u))) != 0UL;
            }

            internal void Add(uint eid)
            {
                uint w = eid >> 6;
                ulong bit = 1UL << (int)(eid & 63u);
                if ((Words[w] & bit) == 0UL) {
                    Words[w] |= bit;
                    Count += 1u;
                }
            }

            internal uint Delta(PtgTreeNode node)
            {
                var seenLocal = new ExpertSet();
                uint delta = 0u;
                uint nExp = node.NExperts;
                for (uint e = 0u; e < nExp; e++) {
                    uint eid = node.Experts[e];
                    if (!Has(eid) && !seenLocal.Has(eid)) {
                        seenLocal.Add(eid);
                        delta += 1u;
                    }
                }
                return delta;
            }

            internal void AddNode(PtgTreeNode node)
            {
                uint nExp = node.NExperts;
                for (uint e = 0u; e < nExp; e++) {
                    Add(node.Experts[e]);
                }
            }
        }

        sealed class SeqEval
        {
            internal readonly uint[] Order = new uint[MaxNodes];
            internal uint Len;
            internal uint BestLen;
            internal double BestSpeedup;
            internal double BestExpected;
            internal uint BestUnique;
            internal uint BudgetSkips;
            internal bool GuardTripped;
        }

        static double EvalStepCost(in PtgMoeCostParams c, uint rows, uint uniqueExperts)
        {
            uint tiles = 0u;
            if (c.TileAlign > 0u) {
                uint rem = rows % c.TileAlign;
                tiles = (rows / c.TileAlign) + (rem != 0u ? 1u : 0u);
            }
            return c.CBase
                 + c.CExpert * (double)uniqueExperts
                 + c.CToken * (double)rows
                 + c.CTile * (double)tiles;
        }

        internal static PtgTreeCfg DefaultQwen4TreeCfg(uint uniqueExpertCap)
        {
            return new PtgTreeCfg {
                NumExperts = 256u,
                MaxExpertsPerToken = 8u,
                MaxDepth = 8u,
                UniqueExpertCap = uniqueExpertCap,
                MaxKeptNodes = MaxNodes,
                Policy = PtgTreePolicy.Auto,
                UseCallerScore = false,
                EnforceSpeedupGuard = true,
                RequireMonotoneScores = false,
                MinSpeedupRatio = 1.0,
                Cost = new PtgMoeCostParams {
                    CBase = 1.00,
                    CExpert = 0.25,
                    CToken = 0.04,
                    CTile = 0.08,
                    TileAlign = 64u
                }
            };
        }

        static PtgStatus ValidateTreeCfg(PtgTreeCfg cfg)
        {
            if (cfg == null) return PtgStatus.ErrInvalidArg;
            if (cfg.NumExperts == 0u || cfg.NumExperts > MaxExperts) return PtgStatus.ErrRange;
            if (cfg.MaxExpertsPerToken == 0u || cfg.MaxExpertsPerToken > MaxTopKExperts) return PtgStatus.ErrRange;
            if (cfg.MaxDepth > MaxDepth) return PtgStatus.ErrRange;
            if (cfg.UniqueExpertCap == 0u || cfg.UniqueExpertCap > cfg.NumExperts) return PtgStatus.ErrRange;
            if (cfg.MaxKeptNodes == 0u || cfg.MaxKeptNodes > MaxNodes) return PtgStatus.ErrRange;
            if (cfg.Policy != PtgTreePolicy.Auto &&
                cfg.Policy != PtgTreePolicy.TreeCap &&
                cfg.Policy != PtgTreePolicy.LinearOnly) {
                return PtgStatus.ErrInvalidArg;
            }
            if (!F64IsFinite(cfg.MinSpeedupRatio) || cfg.MinSpeedupRatio < 0.0) return PtgStatus.ErrNonFinite;
            if (cfg.EnforceSpeedupGuard && cfg.MinSpeedupRatio < 1.0) return PtgStatus.ErrRange;
            if (!F64IsFinite(cfg.Cost.CBase) ||
                !F64IsFinite(cfg.Cost.CExpert) ||
                !F64IsFinite(cfg.Cost.CToken) ||
                !F64IsFinite(cfg.Cost.CTile)) {
                return PtgStatus.ErrNonFinite;
            }
            if (cfg.Cost.CBase < 0.0 || cfg.Cost.CExpert < 0.0 ||
                cfg.Cost.CToken < 0.0 || cfg.Cost.CTile < 0.0) {
                return PtgStatus.ErrRange;
            }
            if (cfg.Cost.TileAlign > 1024u) return PtgStatus.ErrRange;
            return PtgStatus.Ok;
        }

        internal static PtgStatus TreeValidate(PtgTreeNode[] nodes, uint nNodes, PtgTreeCfg cfg)
        {
            PtgStatus st = ValidateTreeCfg(cfg);
            if (st != PtgStatus.Ok) return st;
            if (nodes == null || nNodes == 0u) return PtgStatus.ErrInvalidArg;
            if (nNodes > MaxNodes) return PtgStatus.ErrOverflow;
            if ((uint)nodes.Length < nNodes) return PtgStatus.ErrInvalidArg;

            for (uint i = 0u; i < nNodes; i++) {
                PtgTreeNode nd = nodes[i];
                if (nd == null || nd.Experts == null) return PtgStatus.ErrInvalidArg;
                int p = nd.ParentIdx;

                if (!F32IsFinite(nd.MarginalProb) || !F32IsFinite(nd.Score))
                    return PtgStatus.ErrNonFinite;
                if (nd.MarginalProb < 0.0f || nd.MarginalProb > 1.0f || nd.Score < 0.0f)
                    return PtgStatus.ErrTreeScore;

                if (i == 0u) {
                    if (p != -1) return PtgStatus.ErrTreeTopology;
                    if (nd.Depth != 0u) return PtgStatus.ErrTreeDepth;
                } else {
                    if (p == (int)i) return PtgStatus.ErrTreeCycle;
                    if (p < 0) return PtgStatus.ErrTreeTopology;
                    if ((uint)p >= nNodes) return PtgStatus.ErrTreeTopology;
                    if (p > (int)i) {
                        int cur = p;
                        for (uint hops = 0u; hops <= nNodes; hops++) {
                            if (cur == (int)i) return PtgStatus.ErrTreeCycle;
                            if (cur < 0 || (uint)cur >= nNodes) break;
                            if (nodes[cur] == null) return PtgStatus.ErrTreeTopology;
                            cur = nodes[cur].ParentIdx;
                        }
                        return PtgStatus.ErrTreeTopology;
                    }

                    if (nd.Depth != (ushort)(nodes[p].Depth + 1u) || nd.Depth > cfg.MaxDepth)
                        return PtgStatus.ErrTreeDepth;
                    if (cfg.RequireMonotoneScores && nd.Score > nodes[p].Score)
                        return PtgStatus.ErrTreeScore;
                }

                if (nd.NExperts > cfg.MaxExpertsPerToken || nd.NExperts > MaxTopKExperts)
                    return PtgStatus.ErrTreeExpertId;
                if ((uint)nd.Experts.Length < nd.NExperts)
                    return PtgStatus.ErrInvalidArg;
                for (uint e = 0u; e < nd.NExperts; e++) {
                    if (nd.Experts[e] >= cfg.NumExperts)
                        return PtgStatus.ErrTreeExpertId;
                }
            }

            return PtgStatus.Ok;
        }

        static bool CandBetter(
            double gainA, uint deltaA, ushort depthA, uint idxA,
            double gainB, uint deltaB, ushort depthB, uint idxB)
        {
            bool aFree = (deltaA == 0u && gainA > 0.0);
            bool bFree = (deltaB == 0u && gainB > 0.0);
            if (aFree != bFree) return aFree;
            if (!aFree) {
                double ratioA = deltaA == 0u ? 0.0 : (gainA / (double)deltaA);
                double ratioB = deltaB == 0u ? 0.0 : (gainB / (double)deltaB);
                if (ratioA != ratioB) return ratioA > ratioB;
            }
            if (gainA != gainB) return gainA > gainB;
            if (deltaA != deltaB) return deltaA < deltaB;
            if (depthA != depthB) return depthA < depthB;
            return idxA < idxB;
        }

        static SeqEval BuildGreedySeq(
            PtgTreeNode[] nodes,
            uint nNodes,
            PtgTreeCfg cfg,
            double[] pathProb,
            double arCost,
            bool linearOnly)
        {
            var seq = new SeqEval();
            var used = new ExpertSet();
            used.AddNode(nodes[0]);

            ulong keptMask = 1UL;
            double expTok = 1.0;
            uint tailNode = 0u;

            seq.Order[0] = 0u;
            seq.Len = 1u;
            seq.BestLen = 1u;
            seq.BestSpeedup = 1.0;
            seq.BestExpected = 1.0;
            seq.BestUnique = used.Count;

            for (uint step = 1u; step < nNodes && seq.Len < cfg.MaxKeptNodes; step++) {
                bool found = false;
                uint bestIdx = 0u;
                uint bestDelta = 0u;
                double bestGain = 0.0;
                ushort bestDepth = 0;

                for (uint i = 1u; i < nNodes; i++) {
                    ulong bit = 1UL << (int)i;
                    if ((keptMask & bit) != 0UL) continue;
                    uint p = (uint)nodes[i].ParentIdx;
                    if (linearOnly) {
                        if (p != tailNode) continue;
                    } else {
                        if ((keptMask & (1UL << (int)p)) == 0UL) continue;
                    }

                    uint delta = used.Delta(nodes[i]);
                    if (used.Count + delta > cfg.UniqueExpertCap) {
                        seq.BudgetSkips += 1u;
                        continue;
                    }

                    double gain = cfg.UseCallerScore ? (double)nodes[i].Score : pathProb[i];
                    if (!found || CandBetter(gain, delta, nodes[i].Depth, i, bestGain, bestDelta, bestDepth, bestIdx)) {
                        found = true;
                        bestIdx = i;
                        bestDelta = delta;
                        bestGain = gain;
                        bestDepth = nodes[i].Depth;
                    }
                }

                if (!found) break;

                keptMask |= (1UL << (int)bestIdx);
                used.AddNode(nodes[bestIdx]);
                seq.Order[seq.Len] = bestIdx;
                seq.Len += 1u;
                tailNode = bestIdx;
                expTok += pathProb[bestIdx];

                PtgMoeCostParams cost = cfg.Cost;
                double stepCost = EvalStepCost(in cost, seq.Len, used.Count);
                double speedup = stepCost > 0.0 ? ((expTok * arCost) / stepCost) : 0.0;

                if (!cfg.EnforceSpeedupGuard) {
                    seq.BestLen = seq.Len;
                    seq.BestSpeedup = speedup;
                    seq.BestExpected = expTok;
                    seq.BestUnique = used.Count;
                } else if (speedup >= cfg.MinSpeedupRatio &&
                           (speedup > seq.BestSpeedup ||
                            (speedup == seq.BestSpeedup && expTok > seq.BestExpected))) {
                    seq.BestLen = seq.Len;
                    seq.BestSpeedup = speedup;
                    seq.BestExpected = expTok;
                    seq.BestUnique = used.Count;
                }
            }

            if (cfg.EnforceSpeedupGuard && seq.BestLen < seq.Len)
                seq.GuardTripped = true;
            if (cfg.EnforceSpeedupGuard && seq.BestSpeedup < cfg.MinSpeedupRatio) {
                seq.BestLen = 1u;
                seq.BestSpeedup = 1.0;
                seq.BestExpected = 1.0;
                var empty = new ExpertSet();
                seq.BestUnique = empty.Delta(nodes[0]);
                seq.GuardTripped = true;
            }
            return seq;
        }

        static bool SelectionHasBranch(PtgTreeNode[] nodes, uint[] keptIndices, uint keptCount)
        {
            var childCnt = new uint[MaxNodes];
            for (uint j = 1u; j < keptCount; j++) {
                int p = nodes[keptIndices[j]].ParentIdx;
                if (p >= 0 && (uint)p < MaxNodes) {
                    childCnt[p] += 1u;
                    if (childCnt[p] > 1u) return true;
                }
            }
            return false;
        }

        internal static PtgStatus TreePrune(
            PtgTreeNode[] nodes,
            uint nNodes,
            PtgTreeCfg cfg,
            ref PtgPruneResult outRes)
        {
            PtgStatus st = TreeValidate(nodes, nNodes, cfg);
            if (st != PtgStatus.Ok) return st;

            var rootSet = new ExpertSet();
            rootSet.AddNode(nodes[0]);
            if (rootSet.Count > cfg.UniqueExpertCap) return PtgStatus.ErrTreeBudget;

            PtgMoeCostParams cost = cfg.Cost;
            double arCost = EvalStepCost(in cost, 1u, rootSet.Count);
            if (!F64IsFinite(arCost) || arCost <= 0.0) return PtgStatus.ErrRange;

            var rawSet = new ExpertSet();
            var pathProb = new double[MaxNodes];
            double rawExpected = 1.0;
            pathProb[0] = 1.0;
            rawSet.AddNode(nodes[0]);
            for (uint i = 1u; i < nNodes; i++) {
                uint p = (uint)nodes[i].ParentIdx;
                pathProb[i] = pathProb[p] * (double)nodes[i].MarginalProb;
                rawExpected += pathProb[i];
                rawSet.AddNode(nodes[i]);
            }
            double rawCost = EvalStepCost(in cost, nNodes, rawSet.Count);
            if (!F64IsFinite(rawCost) || rawCost <= 0.0) return PtgStatus.ErrRange;

            SeqEval treeSeq = BuildGreedySeq(nodes, nNodes, cfg, pathProb, arCost, false);
            SeqEval linSeq = BuildGreedySeq(nodes, nNodes, cfg, pathProb, arCost, true);

            SeqEval chosen;
            if (cfg.Policy == PtgTreePolicy.LinearOnly) {
                chosen = linSeq;
            } else if (cfg.Policy == PtgTreePolicy.TreeCap) {
                chosen = treeSeq;
            } else {
                chosen = linSeq.BestSpeedup >= treeSeq.BestSpeedup ? linSeq : treeSeq;
            }

            var keptIndices = new uint[MaxNodes];
            var remappedParent = new int[MaxNodes];
            var origToNew = new int[MaxNodes];
            for (int i = 0; i < (int)MaxNodes; i++) {
                origToNew[i] = -1;
                remappedParent[i] = -1;
            }

            ulong keptMask = 0UL;
            for (uint j = 0u; j < chosen.BestLen; j++) {
                keptMask |= (1UL << (int)chosen.Order[j]);
            }

            var keptSet = new ExpertSet();
            uint keptCount = 0u;
            double prunedExpected = 1.0;
            for (uint i = 0u; i < nNodes; i++) {
                if ((keptMask & (1UL << (int)i)) == 0UL) continue;
                origToNew[i] = (int)keptCount;
                keptIndices[keptCount] = i;
                if (i == 0u) {
                    remappedParent[keptCount] = -1;
                } else {
                    remappedParent[keptCount] = origToNew[nodes[i].ParentIdx];
                    prunedExpected += pathProb[i];
                }
                keptSet.AddNode(nodes[i]);
                keptCount += 1u;
            }

            double keptCost = EvalStepCost(in cost, keptCount, keptSet.Count);
            PtgTreeMode mode;
            if (keptCount <= 1u) {
                mode = PtgTreeMode.Ar;
            } else if (SelectionHasBranch(nodes, keptIndices, keptCount)) {
                mode = PtgTreeMode.Tree;
            } else {
                mode = PtgTreeMode.Linear;
            }

            outRes = new PtgPruneResult {
                KeptMask = keptMask,
                KeptIndices = keptIndices,
                RemappedParent = remappedParent,
                KeptCount = keptCount,
                PrunedCount = nNodes - keptCount,
                RawUniqueExperts = rawSet.Count,
                UniqueExpertsTotal = keptSet.Count,
                RootUniqueExperts = rootSet.Count,
                UniqueExpertsAdded = keptSet.Count - rootSet.Count,
                BudgetCappedStops = chosen.BudgetSkips,
                SpeedupGuardTrips = chosen.GuardTripped ? 1u : 0u,
                RawExpectedTokens = rawExpected,
                PrunedExpectedTokens = prunedExpected,
                RawStepCost = rawCost,
                PrunedStepCost = keptCost,
                RawEstimatedSpeedup = (rawExpected * arCost) / rawCost,
                PrunedEstimatedSpeedup = (prunedExpected * arCost) / keptCost,
                LinearBestSpeedup = linSeq.BestSpeedup,
                FanoutRatio = rootSet.Count > 0u ? ((double)keptSet.Count / (double)rootSet.Count) : 0.0,
                ModeSelected = mode
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus MoeCouponCollector(
            uint numExperts,
            uint topK,
            uint rows,
            out double expectedUnique)
        {
            expectedUnique = 0.0;
            if (numExperts == 0u || topK > numExperts) return PtgStatus.ErrRange;
            double pMiss = 1.0 - ((double)topK / (double)numExperts);
            double prod = 1.0;
            for (uint r = 0u; r < rows; r++) prod *= pMiss;
            expectedUnique = (double)numExperts * (1.0 - prod);
            return PtgStatus.Ok;
        }

        // =========================================================================
        // 2. B<=3..4 Wide-MTP Batch Gate
        // =========================================================================

        internal static PtgWideMtpCfg DefaultWideMtpCfg()
        {
            return new PtgWideMtpCfg {
                MaxWideBatch = WideMtpDefaultMaxBatch, // 3 (R7 B=4 regresses!)
                ReenableBatch = WideMtpDefaultMaxBatch,
                ReenableDwell = 2u,
                NarrowMtpMaxBatch = 0u,
                WideWidth = WideMtpDefaultWidth,
                MinSpeedupRatio = 1.02,
                Enabled = true
            };
        }

        static PtgStatus ValidateWideCfg(in PtgWideMtpCfg cfg)
        {
            if (cfg.MaxWideBatch > WideMtpMaxCfgBatch) return PtgStatus.ErrRange;
            if (cfg.ReenableBatch > cfg.MaxWideBatch) return PtgStatus.ErrRange;
            if (cfg.WideWidth == 0u || cfg.WideWidth > 16u) return PtgStatus.ErrRange;
            if (!F64IsFinite(cfg.MinSpeedupRatio) || cfg.MinSpeedupRatio < 1.0) return PtgStatus.ErrRange;
            return PtgStatus.Ok;
        }

        static void FillFallback(uint batchSize, in PtgWideMtpCfg cfg, uint reasonFlags, out PtgWideMtpDecision dec)
        {
            bool allowNarrow = cfg.NarrowMtpMaxBatch > 0u &&
                               batchSize <= cfg.NarrowMtpMaxBatch &&
                               (reasonFlags & WmtpReasonNonFinite) == 0u &&
                               (reasonFlags & WmtpReasonPerfRegress) == 0u &&
                               (reasonFlags & WmtpReasonDisabled) == 0u;
            if (allowNarrow) {
                dec = new PtgWideMtpDecision {
                    AllowWideMtp = false,
                    DraftWidth = 1u,
                    RecommendedMode = PtgSpecMode.NarrowMtp,
                    ReasonFlags = reasonFlags | WmtpReasonNarrowFallback
                };
            } else {
                dec = new PtgWideMtpDecision {
                    AllowWideMtp = false,
                    DraftWidth = 0u,
                    RecommendedMode = PtgSpecMode.StandardAr,
                    ReasonFlags = reasonFlags
                };
            }
        }

        internal static PtgStatus WideMtpGateInit(out PtgWideMtpGate gate, in PtgWideMtpCfg cfg)
        {
            gate = null;
            PtgStatus st = ValidateWideCfg(in cfg);
            if (st != PtgStatus.Ok) return st;
            gate = new PtgWideMtpGate {
                Cfg = cfg,
                WideActive = cfg.Enabled && cfg.MaxWideBatch >= 1u,
                EligibleStreak = 0u,
                LastBatchSize = 0u,
                Transitions = 0u,
                FastCuts = 0u,
                PerfFaults = 0u
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus WideMtpGateCheck(
            uint batchSize,
            double measuredRatio,
            bool hasMeasuredRatio,
            in PtgWideMtpCfg cfg,
            ref PtgWideMtpDecision outDec)
        {
            if (batchSize == 0u) return PtgStatus.ErrInvalidArg;
            PtgStatus st = ValidateWideCfg(in cfg);
            if (st != PtgStatus.Ok) return st;

            if (!cfg.Enabled || cfg.MaxWideBatch == 0u) {
                FillFallback(batchSize, in cfg, WmtpReasonDisabled, out outDec);
                return PtgStatus.Ok;
            }
            if (hasMeasuredRatio && (!F64IsFinite(measuredRatio) || measuredRatio <= 0.0)) {
                FillFallback(batchSize, in cfg, WmtpReasonNonFinite, out outDec);
                return PtgStatus.ErrNonFinite;
            }
            if (batchSize > cfg.MaxWideBatch) {
                FillFallback(batchSize, in cfg, WmtpReasonBatchOverGate, out outDec);
                return PtgStatus.Ok;
            }
            if (hasMeasuredRatio && measuredRatio < cfg.MinSpeedupRatio) {
                FillFallback(batchSize, in cfg, WmtpReasonPerfRegress, out outDec);
                return PtgStatus.Ok;
            }

            outDec = new PtgWideMtpDecision {
                AllowWideMtp = true,
                DraftWidth = cfg.WideWidth,
                RecommendedMode = PtgSpecMode.WideMtp,
                ReasonFlags = WmtpReasonOk
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus WideMtpGateStep(
            PtgWideMtpGate gate,
            uint batchSize,
            double measuredRatio,
            bool hasMeasuredRatio,
            ref PtgWideMtpDecision outDec)
        {
            if (gate == null || batchSize == 0u) return PtgStatus.ErrInvalidArg;
            PtgWideMtpCfg cfg = gate.Cfg;
            var raw = default(PtgWideMtpDecision);
            PtgStatus st = WideMtpGateCheck(batchSize, measuredRatio, hasMeasuredRatio, in cfg, ref raw);
            bool prevActive = gate.WideActive;
            gate.LastBatchSize = batchSize;

            if (st != PtgStatus.Ok) {
                gate.WideActive = false;
                gate.EligibleStreak = 0u;
                gate.PerfFaults += 1u;
                if (prevActive) {
                    gate.Transitions += 1u;
                    gate.FastCuts += 1u;
                }
                outDec = raw;
                return st;
            }

            if (!raw.AllowWideMtp) {
                gate.WideActive = false;
                gate.EligibleStreak = 0u;
                if (prevActive) {
                    gate.Transitions += 1u;
                    gate.FastCuts += 1u;
                }
                outDec = raw;
                return PtgStatus.Ok;
            }

            if (gate.WideActive) {
                gate.EligibleStreak += 1u;
                outDec = raw;
                return PtgStatus.Ok;
            }

            if (batchSize <= gate.Cfg.ReenableBatch) {
                gate.EligibleStreak += 1u;
                if (gate.EligibleStreak >= gate.Cfg.ReenableDwell) {
                    gate.WideActive = true;
                    gate.Transitions += 1u;
                    outDec = raw;
                    return PtgStatus.Ok;
                }
            } else {
                gate.EligibleStreak = 0u;
            }

            FillFallback(batchSize, in cfg, WmtpReasonHysteresisHold, out outDec);
            return PtgStatus.Ok;
        }

        // =========================================================================
        // 3. CONF_GATE=0.85 Confidence Hysteresis State Machine
        // =========================================================================

        internal static PtgConfCfg DefaultConfCfg()
        {
            return new PtgConfCfg {
                EnterLinearThresh = ConfGateDefault,
                ExitLinearThresh = ConfExitDefault,
                EmaAlpha = 0.0f,
                EnterConsecutive = ConfEnterConsecDefault,
                ExitConsecutive = ConfExitConsecDefault,
                MinDwellSteps = ConfDwellDefault,
                RecoverConsecutive = ConfRecoverConsecDefault,
                StartLinear = false
            };
        }

        internal static PtgStatus ConfInit(out PtgConfSm sm, in PtgConfCfg cfg)
        {
            sm = null;
            if (!F32IsFinite(cfg.EnterLinearThresh) ||
                !F32IsFinite(cfg.ExitLinearThresh) ||
                !F32IsFinite(cfg.EmaAlpha)) {
                return PtgStatus.ErrNonFinite;
            }
            if (cfg.ExitLinearThresh < 0.0f ||
                cfg.EnterLinearThresh > 1.0f ||
                cfg.ExitLinearThresh >= cfg.EnterLinearThresh) {
                return PtgStatus.ErrRange;
            }
            if (cfg.EmaAlpha < 0.0f || cfg.EmaAlpha > 1.0f) return PtgStatus.ErrRange;
            if (cfg.EnterConsecutive == 0u || cfg.ExitConsecutive == 0u || cfg.RecoverConsecutive == 0u)
                return PtgStatus.ErrRange;

            sm = new PtgConfSm {
                Cfg = cfg,
                Mode = cfg.StartLinear ? PtgConfMode.LinearChain : PtgConfMode.Tree,
                ResumeMode = PtgConfMode.Tree
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus ConfUpdate(PtgConfSm sm, float confidence, out PtgConfMode outMode)
        {
            outMode = PtgConfMode.FailSafeAr;
            if (sm == null) return PtgStatus.ErrInvalidArg;

            sm.LastConf = confidence;
            if (!F32IsFinite(confidence)) {
                if (sm.Mode != PtgConfMode.FailSafeAr) sm.Transitions += 1u;
                sm.Mode = PtgConfMode.FailSafeAr;
                sm.FaultCount += 1u;
                sm.EmaInitialized = false;
                sm.ConsecutiveHigh = 0u;
                sm.ConsecutiveLow = 0u;
                sm.ConsecutiveValidRecover = 0u;
                sm.DwellRemaining = sm.Cfg.MinDwellSteps;
                outMode = sm.Mode;
                return PtgStatus.ErrNonFinite;
            }
            if (confidence < 0.0f || confidence > 1.0f) {
                if (sm.Mode != PtgConfMode.FailSafeAr) sm.Transitions += 1u;
                sm.Mode = PtgConfMode.FailSafeAr;
                sm.FaultCount += 1u;
                sm.EmaInitialized = false;
                sm.ConsecutiveHigh = 0u;
                sm.ConsecutiveLow = 0u;
                sm.ConsecutiveValidRecover = 0u;
                sm.DwellRemaining = sm.Cfg.MinDwellSteps;
                outMode = sm.Mode;
                return PtgStatus.ErrRange;
            }

            float eff;
            if (sm.Cfg.EmaAlpha > 0.0f) {
                if (!sm.EmaInitialized) {
                    sm.EmaConf = confidence;
                    sm.EmaInitialized = true;
                } else {
                    sm.EmaConf = sm.Cfg.EmaAlpha * confidence
                               + (1.0f - sm.Cfg.EmaAlpha) * sm.EmaConf;
                }
                eff = sm.EmaConf;
            } else {
                eff = confidence;
            }

            if (sm.Mode == PtgConfMode.FailSafeAr) {
                sm.ConsecutiveValidRecover += 1u;
                if (sm.DwellRemaining > 0u) sm.DwellRemaining -= 1u;
                if (sm.ConsecutiveValidRecover >= sm.Cfg.RecoverConsecutive && sm.DwellRemaining == 0u) {
                    sm.Mode = sm.ResumeMode;
                    sm.Transitions += 1u;
                    sm.ConsecutiveValidRecover = 0u;
                    sm.ConsecutiveHigh = 0u;
                    sm.ConsecutiveLow = 0u;
                    sm.DwellRemaining = sm.Cfg.MinDwellSteps;
                }
                outMode = sm.Mode;
                return PtgStatus.Ok;
            }

            if (sm.DwellRemaining > 0u) sm.DwellRemaining -= 1u;

            if (eff >= sm.Cfg.EnterLinearThresh) {
                sm.ConsecutiveHigh += 1u;
                sm.ConsecutiveLow = 0u;
            } else if (eff <= sm.Cfg.ExitLinearThresh) {
                sm.ConsecutiveLow += 1u;
                sm.ConsecutiveHigh = 0u;
            } else {
                sm.ConsecutiveHigh = 0u;
                sm.ConsecutiveLow = 0u;
            }

            if (sm.DwellRemaining == 0u) {
                if (sm.Mode == PtgConfMode.Tree && sm.ConsecutiveHigh >= sm.Cfg.EnterConsecutive) {
                    sm.Mode = PtgConfMode.LinearChain;
                    sm.Transitions += 1u;
                    sm.EnterLinearCount += 1u;
                    sm.ConsecutiveHigh = 0u;
                    sm.ConsecutiveLow = 0u;
                    sm.DwellRemaining = sm.Cfg.MinDwellSteps;
                } else if (sm.Mode == PtgConfMode.LinearChain && sm.ConsecutiveLow >= sm.Cfg.ExitConsecutive) {
                    sm.Mode = PtgConfMode.Tree;
                    sm.Transitions += 1u;
                    sm.ExitLinearCount += 1u;
                    sm.ConsecutiveHigh = 0u;
                    sm.ConsecutiveLow = 0u;
                    sm.DwellRemaining = sm.Cfg.MinDwellSteps;
                }
            }

            outMode = sm.Mode;
            return PtgStatus.Ok;
        }

        // =========================================================================
        // 4. 257-Float GDN Recurrent State Checkpoint / Rollback / Replay Ring
        // =========================================================================

        internal static PtgStatus GdnHdrEncode(in PtgGdnHdr hdr, byte[] out64, int offset = 0)
        {
            if (out64 == null || offset < 0 || out64.Length - offset < GdnHeaderBytes)
                return PtgStatus.ErrInvalidArg;
            PutLe32(out64, offset + 0, hdr.Magic);
            PutLe32(out64, offset + 4, hdr.Version);
            PutLe64(out64, offset + 8, hdr.Generation);
            PutLe32(out64, offset + 16, hdr.SeqPos);
            PutLe32(out64, offset + 20, hdr.LayerId);
            PutLe32(out64, offset + 24, hdr.SlotIndex);
            PutLe32(out64, offset + 28, hdr.PayloadFloats);
            PutLe32(out64, offset + 32, hdr.PayloadBytes);
            PutLe32(out64, offset + 36, hdr.Flags);
            PutLe32(out64, offset + 40, hdr.Reserved);
            PutLe32(out64, offset + 44, hdr.PayloadCrc32c);
            PutLe64(out64, offset + 48, hdr.PayloadFnv1a64);
            PutLe32(out64, offset + 56, hdr.TotalBytes);
            uint hcrc = Crc32c(out64, offset, 60);
            PutLe32(out64, offset + 60, hcrc);
            return PtgStatus.Ok;
        }

        internal static PtgStatus GdnHdrDecode(byte[] in64, int offset, out PtgGdnHdr outHdr)
        {
            outHdr = default(PtgGdnHdr);
            if (in64 == null || offset < 0 || in64.Length - offset < GdnHeaderBytes)
                return PtgStatus.ErrInvalidArg;
            outHdr = new PtgGdnHdr {
                Magic = GetLe32(in64, offset + 0),
                Version = GetLe32(in64, offset + 4),
                Generation = GetLe64(in64, offset + 8),
                SeqPos = GetLe32(in64, offset + 16),
                LayerId = GetLe32(in64, offset + 20),
                SlotIndex = GetLe32(in64, offset + 24),
                PayloadFloats = GetLe32(in64, offset + 28),
                PayloadBytes = GetLe32(in64, offset + 32),
                Flags = GetLe32(in64, offset + 36),
                Reserved = GetLe32(in64, offset + 40),
                PayloadCrc32c = GetLe32(in64, offset + 44),
                PayloadFnv1a64 = GetLe64(in64, offset + 48),
                TotalBytes = GetLe32(in64, offset + 56),
                HdrCrc32c = GetLe32(in64, offset + 60)
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus GdnRingInit(out PtgGdnRing ring, uint capacity)
        {
            ring = null;
            if (capacity < GdnMinRingSlots || capacity > GdnMaxRingSlots) return PtgStatus.ErrRange;
            var slots = new PtgGdnSlot[capacity];
            for (uint i = 0u; i < capacity; i++) {
                slots[i] = new PtgGdnSlot();
            }
            ring = new PtgGdnRing {
                Slots = slots,
                Capacity = capacity,
                WriteCursor = 0u,
                ValidCount = 0u,
                NextGeneration = 1UL
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus GdnRingSave(
            PtgGdnRing ring,
            uint seqPos,
            uint layerId,
            uint extraFlags,
            float[] state257,
            out PtgGdnHandle outHandle)
        {
            outHandle = default(PtgGdnHandle);
            if (ring == null || ring.Slots == null || state257 == null || state257.Length < GdnRecordFloats)
                return PtgStatus.ErrInvalidArg;
            if (ring.Capacity < GdnMinRingSlots || ring.Capacity > GdnMaxRingSlots ||
                ring.WriteCursor >= ring.Capacity || (uint)ring.Slots.Length < ring.Capacity) {
                return PtgStatus.ErrRange;
            }
            uint allowedExtra = GdnFlagReplayDerived;
            if ((extraFlags & ~allowedExtra) != 0u) return PtgStatus.ErrInvalidArg;
            if (ring.NextGeneration == 0UL || ring.NextGeneration == ulong.MaxValue)
                return PtgStatus.ErrGenExhausted;

            var tmpFrame = new byte[GdnFrameBytes];
            for (int i = 0; i < GdnRecordFloats; i++) {
                uint bits = F32ToU32(state257[i]);
                if (((bits >> 23) & 0xFFu) == 0xFFu)
                    return PtgStatus.ErrNonFinite;
                PutLe32(tmpFrame, GdnHeaderBytes + i * 4, bits);
            }

            uint slot = ring.WriteCursor;
            if (ring.Slots[slot] == null || ring.Slots[slot].Frame == null || ring.Slots[slot].Frame.Length != GdnFrameBytes)
                return PtgStatus.ErrInvalidArg;

            var hdr = new PtgGdnHdr {
                Magic = GdnMagic,
                Version = GdnVersion,
                Generation = ring.NextGeneration,
                SeqPos = seqPos,
                LayerId = layerId,
                SlotIndex = slot,
                PayloadFloats = (uint)GdnRecordFloats,
                PayloadBytes = (uint)GdnPayloadBytes,
                Flags = GdnFlagCommitted | GdnFlagCheckpoint | extraFlags,
                Reserved = 0u,
                PayloadCrc32c = Crc32c(tmpFrame, GdnHeaderBytes, GdnPayloadBytes),
                PayloadFnv1a64 = Fnv1a64(tmpFrame, GdnHeaderBytes, GdnPayloadBytes),
                TotalBytes = (uint)GdnFrameBytes
            };
            GdnHdrEncode(in hdr, tmpFrame, 0);

            Buffer.BlockCopy(tmpFrame, 0, ring.Slots[slot].Frame, 0, GdnFrameBytes);
            ring.WriteCursor = (slot + 1u) % ring.Capacity;
            if (ring.ValidCount < ring.Capacity) ring.ValidCount += 1u;
            ring.NextGeneration += 1UL;

            outHandle = new PtgGdnHandle {
                Generation = hdr.Generation,
                SlotIndex = slot,
                SeqPos = seqPos,
                LayerId = layerId
            };
            return PtgStatus.Ok;
        }

        internal static PtgStatus GdnFrameVerifyAndLoad(
            byte[] frame,
            int frameLen,
            PtgGdnHandle? expectedHandle,
            bool checkSlotIndex,
            uint expectedSlotIndex,
            float[] outState257,
            ref PtgGdnHdr outHdr)
        {
            if (frame == null || outState257 == null || outState257.Length < GdnRecordFloats || frameLen < 0)
                return PtgStatus.ErrInvalidArg;
            if (frameLen > frame.Length) return PtgStatus.ErrInvalidArg;
            if (frameLen < GdnFrameBytes) return PtgStatus.ErrTruncated;
            if (frameLen > GdnFrameBytes) return PtgStatus.ErrBadHeader;

            PtgGdnHdr hdr;
            GdnHdrDecode(frame, 0, out hdr);
            if (hdr.Magic != GdnMagic) return PtgStatus.ErrBadMagic;
            if (hdr.Version != GdnVersion) return PtgStatus.ErrBadVersion;

            uint calcHcrc = Crc32c(frame, 0, 60);
            if (hdr.HdrCrc32c != calcHcrc) return PtgStatus.ErrBadHdrCrc;

            uint knownFlags = GdnFlagCommitted | GdnFlagCheckpoint | GdnFlagReplayDerived;
            if (hdr.PayloadFloats != (uint)GdnRecordFloats ||
                hdr.PayloadBytes != (uint)GdnPayloadBytes ||
                hdr.TotalBytes != (uint)GdnFrameBytes ||
                hdr.Reserved != 0u ||
                (hdr.Flags & GdnFlagCommitted) == 0u ||
                (hdr.Flags & ~knownFlags) != 0u ||
                hdr.Generation == 0UL) {
                return PtgStatus.ErrBadHeader;
            }

            if (checkSlotIndex && hdr.SlotIndex != expectedSlotIndex)
                return PtgStatus.ErrAbaMismatch;
            if (expectedHandle.HasValue) {
                PtgGdnHandle exp = expectedHandle.Value;
                if (exp.Generation == 0UL ||
                    hdr.Generation != exp.Generation ||
                    hdr.SlotIndex != exp.SlotIndex ||
                    hdr.SeqPos != exp.SeqPos ||
                    hdr.LayerId != exp.LayerId) {
                    return PtgStatus.ErrAbaMismatch;
                }
            }

            uint calcPcrc = Crc32c(frame, GdnHeaderBytes, GdnPayloadBytes);
            if (hdr.PayloadCrc32c != calcPcrc) return PtgStatus.ErrBadCrc32c;
            ulong calcPfnv = Fnv1a64(frame, GdnHeaderBytes, GdnPayloadBytes);
            if (hdr.PayloadFnv1a64 != calcPfnv) return PtgStatus.ErrBadFnv64;

            var tmpState = new float[GdnRecordFloats];
            for (int i = 0; i < GdnRecordFloats; i++) {
                uint bits = GetLe32(frame, GdnHeaderBytes + i * 4);
                if (((bits >> 23) & 0xFFu) == 0xFFu)
                    return PtgStatus.ErrNonFinite;
                tmpState[i] = U32ToF32(bits);
            }

            Array.Copy(tmpState, 0, outState257, 0, GdnRecordFloats);
            outHdr = hdr;
            return PtgStatus.Ok;
        }

        internal static PtgStatus GdnRingRollback(
            PtgGdnRing ring,
            in PtgGdnHandle handle,
            float[] outState257,
            ref PtgGdnHdr outHdr)
        {
            if (ring == null || ring.Slots == null || outState257 == null || outState257.Length < GdnRecordFloats)
                return PtgStatus.ErrInvalidArg;
            if (ring.Capacity < GdnMinRingSlots || ring.Capacity > GdnMaxRingSlots || (uint)ring.Slots.Length < ring.Capacity)
                return PtgStatus.ErrRange;
            if (handle.SlotIndex >= ring.Capacity) return PtgStatus.ErrAbaMismatch;
            PtgGdnSlot slot = ring.Slots[handle.SlotIndex];
            if (slot == null || slot.Frame == null) return PtgStatus.ErrInvalidArg;

            return GdnFrameVerifyAndLoad(
                slot.Frame,
                slot.Frame.Length,
                handle,
                true,
                handle.SlotIndex,
                outState257,
                ref outHdr);
        }

        static uint Mix32(uint x)
        {
            unchecked {
                x ^= x >> 16;
                x *= 0x7FEB352Du;
                x ^= x >> 15;
                x *= 0x846CA68Bu;
                x ^= x >> 16;
                return x;
            }
        }

        static float SignedUnitF32(uint h)
        {
            uint mant = h >> 9;
            float u = (float)mant * (1.0f / 4194304.0f);
            return u - 1.0f;
        }

        internal static PtgStatus GdnStepApply(float[] state257, in PtgGdnReplayStep step)
        {
            if (state257 == null || state257.Length < GdnRecordFloats) return PtgStatus.ErrInvalidArg;
            if (!F32IsFinite(step.Decay) ||
                !F32IsFinite(step.WriteBeta) ||
                !F32IsFinite(step.KeyScale) ||
                !F32IsFinite(step.ValueScale)) {
                return PtgStatus.ErrNonFinite;
            }
            if (step.Decay < 0.0f || step.Decay > 1.0f ||
                step.WriteBeta < 0.0f || step.WriteBeta > 2.0f) {
                return PtgStatus.ErrRange;
            }

            var tmp = new float[GdnRecordFloats];
            unchecked {
                for (uint i = 0u; i < 256u; i++) {
                    float sVal = state257[i];
                    if (!F32IsFinite(sVal)) return PtgStatus.ErrNonFinite;
                    float kI = SignedUnitF32(Mix32(step.TokenId ^ (i * 0x9E3779B9u))) * step.KeyScale;
                    float vI = SignedUnitF32(Mix32((step.TokenId + 0x517CC1B7u) ^ (i * 0x85EBCA6Bu))) * step.ValueScale;
                    float sDecayed = sVal * step.Decay;
                    float err = vI - (kI * sDecayed);
                    float sNew = sDecayed + (step.WriteBeta * err);
                    if (!F32IsFinite(sNew)) return PtgStatus.ErrNonFinite;
                    tmp[i] = sNew;
                }
            }

            if (!F32IsFinite(state257[256])) return PtgStatus.ErrNonFinite;
            float tokTerm = (float)((step.TokenId & 0xFFu) + 1u) * (1.0f / 256.0f);
            tmp[256] = (state257[256] * step.Decay) + (step.WriteBeta * tokTerm);
            if (!F32IsFinite(tmp[256])) return PtgStatus.ErrNonFinite;

            Array.Copy(tmp, 0, state257, 0, GdnRecordFloats);
            return PtgStatus.Ok;
        }

        internal static PtgStatus GdnRingReplay(
            PtgGdnRing ring,
            in PtgGdnHandle rootHandle,
            PtgGdnReplayStep[] steps,
            uint nSteps,
            float[] outState257,
            bool saveNewCheckpoint,
            out PtgGdnHandle outNewHandle)
        {
            outNewHandle = default(PtgGdnHandle);
            if (ring == null || outState257 == null || outState257.Length < GdnRecordFloats)
                return PtgStatus.ErrInvalidArg;
            if (nSteps > GdnMaxReplaySteps) return PtgStatus.ErrOverflow;
            if (nSteps > 0u && (steps == null || (uint)steps.Length < nSteps)) return PtgStatus.ErrInvalidArg;
            if (rootHandle.SeqPos > uint.MaxValue - nSteps) return PtgStatus.ErrOverflow;

            var work = new float[GdnRecordFloats];
            var rootHdr = default(PtgGdnHdr);
            PtgStatus st = GdnRingRollback(ring, in rootHandle, work, ref rootHdr);
            if (st != PtgStatus.Ok) return st;

            for (uint t = 0u; t < nSteps; t++) {
                PtgGdnReplayStep step = steps[t];
                st = GdnStepApply(work, in step);
                if (st != PtgStatus.Ok) return st;
            }

            if (saveNewCheckpoint) {
                PtgGdnHandle newH;
                st = GdnRingSave(
                    ring,
                    rootHdr.SeqPos + nSteps,
                    rootHdr.LayerId,
                    GdnFlagReplayDerived,
                    work,
                    out newH);
                if (st != PtgStatus.Ok) return st;
                outNewHandle = newH;
            }

            Array.Copy(work, 0, outState257, 0, GdnRecordFloats);
            return PtgStatus.Ok;
        }

        // =========================================================================
        // High-Level Fail-Closed Coordinator Evaluation (for ArcaneWorkbenchServices)
        // =========================================================================

        internal static K8PlateauTreeGdnEvaluation Evaluate(K8PlateauTreeGdnRequest request)
        {
            if (request == null) {
                return new K8PlateauTreeGdnEvaluation {
                    Succeeded = false,
                    OverallStatus = PtgStatus.ErrInvalidArg,
                    OverallStatusText = StatusStr(PtgStatus.ErrInvalidArg),
                    Diagnostic = "plateautree_gdn=failed status=ERR_INVALID_ARG"
                };
            }

            var eval = new K8PlateauTreeGdnEvaluation {
                Succeeded = true,
                OverallStatus = PtgStatus.Ok,
                OverallStatusText = StatusStr(PtgStatus.Ok)
            };

            if (request.TreeNodes != null || request.TreeConfig != null) {
                eval.TreeEvaluated = true;
                uint nNodes = request.TreeNodes != null ? (uint)request.TreeNodes.Length : 0u;
                var res = default(PtgPruneResult);
                PtgStatus st = TreePrune(request.TreeNodes, nNodes, request.TreeConfig, ref res);
                eval.TreeStatus = st;
                if (st == PtgStatus.Ok) {
                    eval.TreeResult = res;
                } else {
                    eval.Succeeded = false;
                    eval.OverallStatus = st;
                    eval.OverallStatusText = StatusStr(st);
                    eval.Diagnostic = "plateautree_gdn=failed stage=tree status=" + eval.OverallStatusText;
                    return eval;
                }
            }

            if (request.EvaluateWideMtp) {
                eval.WideMtpEvaluated = true;
                var dec = default(PtgWideMtpDecision);
                PtgStatus st;
                if (request.WideMtpGate != null) {
                    st = WideMtpGateStep(
                        request.WideMtpGate,
                        request.BatchSize,
                        request.MeasuredSpeedupRatio,
                        request.HasMeasuredSpeedupRatio,
                        ref dec);
                } else {
                    PtgWideMtpCfg wCfg = request.WideMtpConfig.HasValue ? request.WideMtpConfig.Value : DefaultWideMtpCfg();
                    st = WideMtpGateCheck(
                        request.BatchSize,
                        request.MeasuredSpeedupRatio,
                        request.HasMeasuredSpeedupRatio,
                        in wCfg,
                        ref dec);
                }
                eval.WideMtpStatus = st;
                eval.WideMtpDecision = dec;
                if (st != PtgStatus.Ok) {
                    eval.Succeeded = false;
                    eval.OverallStatus = st;
                    eval.OverallStatusText = StatusStr(st);
                    eval.Diagnostic = "plateautree_gdn=failed stage=wide_mtp status=" + eval.OverallStatusText;
                    return eval;
                }
            }

            if (request.EvaluateConfidence) {
                eval.ConfEvaluated = true;
                PtgConfSm sm = request.ConfidenceStateMachine;
                PtgConfMode mode;
                if (sm == null) {
                    PtgConfCfg cCfg = DefaultConfCfg();
                    PtgStatus initSt = ConfInit(out sm, in cCfg);
                    if (initSt != PtgStatus.Ok) {
                        eval.Succeeded = false;
                        eval.ConfStatus = initSt;
                        eval.ConfMode = PtgConfMode.FailSafeAr;
                        eval.OverallStatus = initSt;
                        eval.OverallStatusText = StatusStr(initSt);
                        eval.Diagnostic = "plateautree_gdn=failed stage=conf_init status=" + eval.OverallStatusText;
                        return eval;
                    }
                }
                PtgStatus st = ConfUpdate(sm, request.DraftConfidence, out mode);
                eval.ConfStatus = st;
                eval.ConfMode = mode;
                if (st != PtgStatus.Ok) {
                    eval.Succeeded = false;
                    eval.OverallStatus = st;
                    eval.OverallStatusText = StatusStr(st);
                    eval.Diagnostic = "plateautree_gdn=failed stage=conf status=" + eval.OverallStatusText;
                    return eval;
                }
            }

            if (request.GdnRing != null || request.GdnRootHandle.HasValue) {
                eval.GdnEvaluated = true;
                if (request.GdnRing == null || !request.GdnRootHandle.HasValue) {
                    eval.Succeeded = false;
                    eval.GdnStatus = PtgStatus.ErrInvalidArg;
                    eval.OverallStatus = PtgStatus.ErrInvalidArg;
                    eval.OverallStatusText = StatusStr(PtgStatus.ErrInvalidArg);
                    eval.Diagnostic = "plateautree_gdn=failed stage=gdn status=ERR_INVALID_ARG";
                    return eval;
                }

                PtgGdnHandle rootH = request.GdnRootHandle.Value;
                var stateOut = new float[GdnRecordFloats];
                var hdrOut = default(PtgGdnHdr);
                PtgGdnHandle newH;
                PtgStatus st;
                if (request.GdnReplaySteps != null && request.GdnReplaySteps.Length > 0) {
                    st = GdnRingReplay(
                        request.GdnRing,
                        in rootH,
                        request.GdnReplaySteps,
                        (uint)request.GdnReplaySteps.Length,
                        stateOut,
                        request.GdnPersistReplayCheckpoint,
                        out newH);
                    if (st == PtgStatus.Ok) {
                        eval.GdnState257 = stateOut;
                        if (request.GdnPersistReplayCheckpoint) {
                            eval.GdnNewHandle = newH;
                            var chkState = new float[GdnRecordFloats];
                            GdnRingRollback(request.GdnRing, in newH, chkState, ref hdrOut);
                            eval.GdnHeader = hdrOut;
                        } else {
                            GdnRingRollback(request.GdnRing, in rootH, new float[GdnRecordFloats], ref hdrOut);
                            eval.GdnHeader = hdrOut;
                        }
                    }
                } else {
                    st = GdnRingRollback(request.GdnRing, in rootH, stateOut, ref hdrOut);
                    if (st == PtgStatus.Ok) {
                        eval.GdnState257 = stateOut;
                        eval.GdnHeader = hdrOut;
                    }
                }
                eval.GdnStatus = st;
                if (st != PtgStatus.Ok) {
                    eval.Succeeded = false;
                    eval.OverallStatus = st;
                    eval.OverallStatusText = StatusStr(st);
                    eval.Diagnostic = "plateautree_gdn=failed stage=gdn status=" + eval.OverallStatusText;
                    return eval;
                }
            }

            eval.Diagnostic = string.Format(
                CultureInfo.InvariantCulture,
                "plateautree_gdn=ok tree={0} wide_mtp={1} conf={2} gdn={3}",
                eval.TreeEvaluated ? eval.TreeResult.ModeSelected.ToString() : "skip",
                eval.WideMtpEvaluated ? (eval.WideMtpDecision.AllowWideMtp ? "allow" : "block") : "skip",
                eval.ConfEvaluated ? eval.ConfMode.ToString() : "skip",
                eval.GdnEvaluated ? "ok" : "skip");
            return eval;
        }
    }
}
