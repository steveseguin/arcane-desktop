// Pure C# 7.3 / .NET Framework 4.x port of vmm_pool_coda.{h,c} (MIT-0 reference oracle)
// Backlog K2b (BigRabbit, arXiv:2612.22935v2) & K12b (Coda, arXiv:2612.22688):
//   1. BigRabbit zero-copy VMM KV <-> Expert pool resizing (offset == 0 Trap #2 invariant,
//      disjoint VA arenas, ABA guards, pinned-eviction refusal, fail-closed atomicity, leak check)
//   2. 2-parameter MoE right-sized batching policy + closed-form 2x2 online forgetting RLS learner
//   3. Coda hybrid 3:1 GDN + SWA segment validator, FNV-1a64 + ABA integrity checks,
//      bit-exact (0-ULP) full-verify attention equivalence, and bandwidth-aware simulator
//
// Zero external dependencies, zero unsafe code. All synthetic geometry/model constants are
// explicitly tagged [MODEL_ASSUMPTION] and NEVER mixed with measured native Xe2 silicon receipts
// (bmg_g21 B580/B50/B60 silicon receipts remain N/A until real hardware runs land).

using System;
using System.Collections.Generic;

namespace ArcaneDesktop
{
    internal enum BrStatus
    {
        Ok = 0,
        ErrInvalidArg,
        ErrUninitialized,
        ErrOverflow,
        ErrBudgetExceeded,
        ErrQuotaExceeded,
        ErrOom,
        ErrPinnedEviction,
        ErrEvictionDisallowed,
        ErrVaOverlap,
        ErrRangeTableFull,
        ErrRangeNotFound,
        ErrAbaMismatch,
        ErrDoubleFree,
        ErrLeakDetected,
        ErrInvariantBroken,
        ErrBadState
    }

    internal enum BrArena : byte
    {
        Kv = 1,
        Expert = 2
    }

    internal enum BrPageState : byte
    {
        Free = 0,
        Kv = 1,
        Expert = 2
    }

    internal enum BrGpuSku
    {
        B580_12GiB = 0,
        B50_16GiB = 1,
        B60_24GiB = 2,
        B70_32GiB = 3
    }

    internal struct BrGpuProfile
    {
        internal BrGpuSku Sku { get; set; }
        internal string Name { get; set; }
        internal uint TotalVramMib { get; set; }
        internal uint K2RedHeadroomMib { get; set; }
        internal uint PageBytes { get; set; }
        internal uint RawPages { get; set; }
        internal uint UsablePages { get; set; }
        internal double PcieH2dGbps { get; set; }
        internal string ProvenanceTag { get; set; }
    }

    internal struct BrPhysPage
    {
        internal uint PhysId { get; set; }
        internal uint MapOffsetBytes { get; set; } // INVARIANT: ALWAYS 0 (Trap #2)
        internal uint VaPageIdx { get; set; }
        internal uint OwnerId { get; set; }
        internal uint RangeId { get; set; }
        internal ulong Generation { get; set; }
        internal ulong LastTouchTick { get; set; }
        internal ulong HostBackupTag { get; set; }
        internal BrPageState State { get; set; }
        internal byte Flags { get; set; }
    }

    internal struct BrVaRange
    {
        internal uint RangeId { get; set; }
        internal uint OwnerId { get; set; }
        internal uint VaStart { get; set; }
        internal uint PageCount { get; set; }
        internal ulong Generation { get; set; }
        internal BrArena Arena { get; set; }
        internal bool Pinned { get; set; }
        internal bool Active { get; set; }
    }

    internal struct BrRangeHandle
    {
        internal uint RangeId { get; set; }
        internal uint VaStart { get; set; }
        internal uint PageCount { get; set; }
        internal BrArena Arena { get; set; }
        internal ulong Generation { get; set; }
    }

    internal struct BrPoolConfig
    {
        internal uint TotalPages { get; set; }
        internal uint PageBytes { get; set; }
        internal uint KvVaCap { get; set; }
        internal uint ExpertVaCap { get; set; }
        internal uint RangeCap { get; set; }
        internal uint InitialKvQuota { get; set; }
        internal uint InitialExpertQuota { get; set; }
        internal ulong KvVaBaseBytes { get; set; }
        internal ulong ExpertVaBaseBytes { get; set; }
    }

    internal struct BrRepartitionStats
    {
        internal uint OldKvQuota { get; set; }
        internal uint OldExpertQuota { get; set; }
        internal uint NewKvQuota { get; set; }
        internal uint NewExpertQuota { get; set; }
        internal uint EvictedKvPages { get; set; }
        internal uint EvictedExpertPages { get; set; }
        internal uint PausedKvPages { get; set; }
        internal ulong VramBytesCopied { get; set; } // Always 0
    }

    internal struct BrTransferStats
    {
        internal uint TransferredPages { get; set; }
        internal uint OldKvQuota { get; set; }
        internal uint OldExpertQuota { get; set; }
        internal uint NewKvQuota { get; set; }
        internal uint NewExpertQuota { get; set; }
        internal ulong VramBytesCopied { get; set; } // Always 0
    }

    internal struct BrInvariantReport
    {
        internal uint TotalPages { get; set; }
        internal uint KvQuota { get; set; }
        internal uint ExpertQuota { get; set; }
        internal uint KvPages { get; set; }
        internal uint ExpertPages { get; set; }
        internal uint FreePages { get; set; }
        internal uint KvPinnedPages { get; set; }
        internal uint ExpertPinnedPages { get; set; }
        internal uint ActiveRanges { get; set; }
        internal uint NonzeroMapOffsets { get; set; }
        internal uint DuplicateMappings { get; set; }
        internal uint OverlappingRanges { get; set; }
        internal ulong VramBytesCopied { get; set; }
    }

    internal struct BrTeardownReport
    {
        internal uint TotalPages { get; set; }
        internal uint FreePagesConserved { get; set; }
        internal uint LeakedKvPages { get; set; }
        internal uint LeakedExpertPages { get; set; }
        internal uint LeakedPinnedPages { get; set; }
        internal uint LeakedActiveRanges { get; set; }
        internal ulong TotalZeroCopyRemaps { get; set; }
        internal ulong TotalVramBytesCopied { get; set; }
    }

    internal struct BrMoeModelConfig
    {
        internal uint TotalPages { get; set; }
        internal uint MinExpertPages { get; set; }
        internal uint TotalExpertPages { get; set; }
        internal uint NumExperts { get; set; }
        internal uint ActiveExperts { get; set; }
        internal uint MaxBatch { get; set; }
        internal double KvPagesPerToken { get; set; }
    }

    internal struct BrBatchRec
    {
        internal uint BestBatch { get; set; }
        internal uint MaxFeasibleBatch { get; set; }
        internal uint BestKvQuota { get; set; }
        internal uint BestExpertQuota { get; set; }
        internal double BestStepMs { get; set; }
        internal double BestTps { get; set; }
        internal double SerialTps { get; set; }
        internal double MaxBatchTps { get; set; }
        internal double BestColdFrac { get; set; }
        internal double BestExpectedMisses { get; set; }
    }

    internal enum CodaStatus
    {
        Ok = 0,
        ErrInvalidArg,
        ErrUninitialized,
        ErrOverflow,
        ErrInvalidHybridLayout,
        ErrGdnEvictForbidden,
        ErrUnalignedGdnSegment,
        ErrSwaRingPinned,
        ErrSlabFull,
        ErrSlotTableFull,
        ErrPageNotFound,
        ErrPageNotOffloaded,
        ErrTruncatedPage,
        ErrIntegrityMismatch,
        ErrAbaMismatch,
        ErrScratchTooSmall,
        ErrNonFinite,
        ErrGdnStateCorrupted
    }

    internal enum CodaDtype : byte
    {
        Fp32 = 1,
        Fp64 = 2
    }

    internal enum CodaLayerKind : byte
    {
        Gdn = 1,
        Swa = 2,
        FullAttn = 3
    }

    internal enum CodaPageLoc : byte
    {
        Vram = 1,
        Host = 2,
        Both = 3
    }

    internal enum CodaSchedAction
    {
        DraftBatch = 1,
        VerifyBatch = 2,
        MixedPrefetch = 3
    }

    internal struct CodaModelConfig
    {
        internal uint NumLayers { get; set; }
        internal uint GdnPerBlock { get; set; }
        internal uint FaPerBlock { get; set; }
        internal uint SwaWindowPages { get; set; }
        internal uint TokensPerPage { get; set; }
        internal uint PagesPerDmaSeg { get; set; }
        internal uint NumKvHeads { get; set; }
        internal uint HeadDim { get; set; }
        internal CodaDtype Dtype { get; set; }
        internal bool UseSwaForFa { get; set; }
    }

    internal sealed class CodaGdnStateEntry
    {
        internal uint SeqId { get; set; }
        internal uint LayerIdx { get; set; }
        internal uint SegmentIdx { get; set; }
        internal bool Active { get; set; }
        internal byte[] StateBytesRef { get; set; }
        internal int StateLength { get; set; }
        internal ulong StateFnv1a { get; set; }
    }

    internal sealed class CodaHostSlot
    {
        internal ulong Magic { get; set; }
        internal uint SeqId { get; set; }
        internal uint LayerIdx { get; set; }
        internal uint SegmentIdx { get; set; }
        internal uint PageIdx { get; set; }
        internal uint TokenCount { get; set; }
        internal uint NumKvHeads { get; set; }
        internal uint HeadDim { get; set; }
        internal uint PayloadBytes { get; set; }
        internal uint ExpectedPayloadBytes { get; set; }
        internal ulong Generation { get; set; }
        internal ulong PayloadOffset { get; set; }
        internal ulong Fnv1aDigest { get; set; }
        internal CodaDtype Dtype { get; set; }
        internal bool Active { get; set; }
    }

    internal sealed class CodaPageEntry
    {
        internal uint SeqId { get; set; }
        internal uint LayerIdx { get; set; }
        internal uint SegmentIdx { get; set; }
        internal uint DmaSegIdx { get; set; }
        internal uint PageIdx { get; set; }
        internal uint TokenCount { get; set; }
        internal ulong Generation { get; set; }
        internal ulong HostSlotIdx { get; set; }
        internal byte[] VramK { get; set; }
        internal byte[] VramV { get; set; }
        internal CodaPageLoc Location { get; set; }
        internal bool PinnedInVram { get; set; }
        internal CodaLayerKind LayerKind { get; set; }
        internal bool Active { get; set; }
    }

    internal struct CodaOffloadStats
    {
        internal uint SegmentIdx { get; set; }
        internal uint DmaSegStart { get; set; }
        internal uint PagesOffloaded { get; set; }
        internal uint PagesEvictedFromVram { get; set; }
        internal ulong BytesWrittenToHost { get; set; }
    }

    internal struct CodaDraftStats
    {
        internal uint TotalPages { get; set; }
        internal uint DraftKPages { get; set; }
        internal uint VramHitPages { get; set; }
        internal uint HostFetchPages { get; set; }
        internal ulong H2dBytesSaved { get; set; }
        internal ulong H2dBytesRead { get; set; }
    }

    internal struct CodaVerifyStats
    {
        internal uint TotalPages { get; set; }
        internal uint VramReusedPages { get; set; }
        internal uint HostFetchedPages { get; set; }
        internal uint HostVerifiedPages { get; set; }
        internal ulong H2dBytesTransferred { get; set; }
        internal bool GdnStatesIntact { get; set; }
        internal bool RolledBack { get; set; }
        internal CodaStatus FailReason { get; set; }
    }

    internal sealed class CodaVerifyScratch
    {
        internal byte[] MergedKBuf { get; set; }
        internal byte[] MergedVBuf { get; set; }
        internal int MaxPageHalfBytes { get; set; }
        internal float[] ScoreBufF32 { get; set; }
        internal double[] ScoreBufF64 { get; set; }
        internal byte[] AttnStageBuf { get; set; }
    }

    internal struct CodaSimConfig
    {
        internal double KvTotalBytes { get; set; }
        internal double SparseVramFrac { get; set; }
        internal double DraftAcceptTokens { get; set; }
        internal double PcieH2dGbps { get; set; }
        internal double DraftComputeMs { get; set; }
        internal double VerifyComputeMs { get; set; }
        internal double PipelineOverlapFrac { get; set; }
        internal double H2dQueueUtil { get; set; }
        internal uint PendingDraftReqs { get; set; }
        internal uint PendingVerifyReqs { get; set; }
    }

    internal struct CodaSimResult
    {
        internal double NaiveH2dBytesPerTok { get; set; }
        internal double CodaH2dBytesPerTok { get; set; }
        internal double H2dTrafficReductionX { get; set; }
        internal double NaiveMsPerTok { get; set; }
        internal double CodaMsPerTok { get; set; }
        internal double SimSpeedupX { get; set; }
        internal CodaSchedAction Action { get; set; }
    }

    internal sealed class BigRabbitMoEPlanResult
    {
        internal bool Succeeded { get; set; }
        internal BrStatus Status { get; set; }
        internal string StatusText { get; set; } = "";
        internal BrGpuProfile GpuProfile { get; set; }
        internal BrMoeModelConfig ModelConfig { get; set; }
        internal BrBatchRec Recommendation { get; set; }
        internal uint CtxTokens { get; set; }
        internal string ProvenanceTag { get; set; } = "[MODEL_ASSUMPTION]";
        internal string Note { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["status"] = StatusText,
                ["sku"] = GpuProfile.Sku.ToString(),
                ["sku_name"] = GpuProfile.Name,
                ["total_vram_mib"] = GpuProfile.TotalVramMib,
                ["k2_red_headroom_mib"] = GpuProfile.K2RedHeadroomMib,
                ["usable_pages_4mib"] = GpuProfile.UsablePages,
                ["ctx_tokens"] = CtxTokens,
                ["best_batch"] = Recommendation.BestBatch,
                ["max_feasible_batch"] = Recommendation.MaxFeasibleBatch,
                ["best_kv_quota"] = Recommendation.BestKvQuota,
                ["best_expert_quota"] = Recommendation.BestExpertQuota,
                ["best_step_ms"] = Recommendation.BestStepMs,
                ["best_tps"] = Recommendation.BestTps,
                ["serial_tps"] = Recommendation.SerialTps,
                ["max_batch_tps"] = Recommendation.MaxBatchTps,
                ["best_cold_frac"] = Recommendation.BestColdFrac,
                ["best_expected_misses"] = Recommendation.BestExpectedMisses,
                ["provenance_tag"] = ProvenanceTag,
                ["note"] = Note
            };
        }
    }

    internal sealed class CodaOffloadSimReport
    {
        internal bool Succeeded { get; set; }
        internal CodaStatus Status { get; set; }
        internal string StatusText { get; set; } = "";
        internal CodaSimResult Result { get; set; }
        internal string ProvenanceTag { get; set; } = "[MODEL_ASSUMPTION]";
        internal string Note { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["status"] = StatusText,
                ["naive_h2d_bytes_per_tok"] = Result.NaiveH2dBytesPerTok,
                ["coda_h2d_bytes_per_tok"] = Result.CodaH2dBytesPerTok,
                ["h2d_traffic_reduction_x"] = Result.H2dTrafficReductionX,
                ["naive_ms_per_tok"] = Result.NaiveMsPerTok,
                ["coda_ms_per_tok"] = Result.CodaMsPerTok,
                ["sim_speedup_x"] = Result.SimSpeedupX,
                ["action"] = Result.Action.ToString(),
                ["provenance_tag"] = ProvenanceTag,
                ["note"] = Note
            };
        }
    }

    internal sealed class BigRabbitVmmPool
    {
        ulong magic;
        bool initialized;
        BrPoolConfig cfg;
        BrPhysPage[] physPages;
        uint[] freeStack;
        uint[] kvVaToPhys;
        uint[] expertVaToPhys;
        BrVaRange[] ranges;

        internal bool Initialized => initialized && magic == BigRabbitCodaPlannerService.PoolMagic;
        internal BrPoolConfig Config => cfg;
        internal uint KvQuota { get; private set; }
        internal uint ExpertQuota { get; private set; }
        internal uint KvPages { get; private set; }
        internal uint ExpertPages { get; private set; }
        internal uint KvPinnedPages { get; private set; }
        internal uint ExpertPinnedPages { get; private set; }
        internal uint FreeCount { get; private set; }
        internal uint ActiveRanges { get; private set; }
        internal uint NextRangeId { get; private set; }
        internal ulong Tick { get; private set; }
        internal ulong NextGeneration { get; private set; }
        internal ulong NextBackupTag { get; private set; }
        internal ulong TotalZeroCopyRemaps { get; private set; }
        internal ulong TotalVramBytesCopied { get; private set; } // INVARIANT: ALWAYS 0
        internal ulong TotalPausedKvPages { get; private set; }
        internal ulong TotalEvictedExpertPages { get; private set; }
        internal ulong TotalResizeOps { get; private set; }
        internal ulong TotalRejectedOps { get; private set; }

        internal BrPhysPage GetPhysPageCopy(uint physId)
        {
            return physPages[physId];
        }

        internal uint GetVaMapping(BrArena arena, uint vaIdx)
        {
            return arena == BrArena.Kv ? kvVaToPhys[vaIdx] : expertVaToPhys[vaIdx];
        }

        static bool IsValidArena(BrArena arena)
        {
            return arena == BrArena.Kv || arena == BrArena.Expert;
        }

        uint[] ArenaVaMap(BrArena arena)
        {
            return arena == BrArena.Kv ? kvVaToPhys : expertVaToPhys;
        }

        uint ArenaVaCap(BrArena arena)
        {
            return arena == BrArena.Kv ? cfg.KvVaCap : cfg.ExpertVaCap;
        }

        uint ArenaPages(BrArena arena)
        {
            return arena == BrArena.Kv ? KvPages : ExpertPages;
        }

        void SetArenaPages(BrArena arena, uint value)
        {
            if (arena == BrArena.Kv) KvPages = value;
            else ExpertPages = value;
        }

        uint ArenaQuota(BrArena arena)
        {
            return arena == BrArena.Kv ? KvQuota : ExpertQuota;
        }

        void SetArenaQuota(BrArena arena, uint value)
        {
            if (arena == BrArena.Kv) KvQuota = value;
            else ExpertQuota = value;
        }

        uint ArenaPinned(BrArena arena)
        {
            return arena == BrArena.Kv ? KvPinnedPages : ExpertPinnedPages;
        }

        void SetArenaPinned(BrArena arena, uint value)
        {
            if (arena == BrArena.Kv) KvPinnedPages = value;
            else ExpertPinnedPages = value;
        }

        static BrPageState ArenaState(BrArena arena)
        {
            return arena == BrArena.Kv ? BrPageState.Kv : BrPageState.Expert;
        }

        BrStatus Fail(BrStatus st)
        {
            if (Initialized) TotalRejectedOps += 1UL;
            return st;
        }

        static bool CheckVaDisjoint(in BrPoolConfig c)
        {
            if (c.PageBytes == 0u) return false;
            ulong kvSpan, exSpan, kvEnd, exEnd;
            if (!BigRabbitCodaPlannerService.MulU64Checked(c.KvVaCap, c.PageBytes, out kvSpan)) return false;
            if (!BigRabbitCodaPlannerService.MulU64Checked(c.ExpertVaCap, c.PageBytes, out exSpan)) return false;
            if (!BigRabbitCodaPlannerService.AddU64Checked(c.KvVaBaseBytes, kvSpan, out kvEnd)) return false;
            if (!BigRabbitCodaPlannerService.AddU64Checked(c.ExpertVaBaseBytes, exSpan, out exEnd)) return false;
            if ((c.KvVaBaseBytes % c.PageBytes) != 0UL) return false;
            if ((c.ExpertVaBaseBytes % c.PageBytes) != 0UL) return false;
            return kvEnd <= c.ExpertVaBaseBytes || exEnd <= c.KvVaBaseBytes;
        }

        int FindRangeIndex(uint rangeId)
        {
            if (rangeId == 0u) return -1;
            for (int i = 0; i < (int)cfg.RangeCap; i++) {
                if (ranges[i].Active && ranges[i].RangeId == rangeId) return i;
            }
            return -1;
        }

        int FindFreeRangeSlot()
        {
            for (int i = 0; i < (int)cfg.RangeCap; i++) {
                if (!ranges[i].Active) return i;
            }
            return -1;
        }

        static bool FindContiguousVaRun(uint[] vaMap, uint vaCap, uint count, out uint startOut)
        {
            startOut = 0u;
            if (count == 0u || count > vaCap) return false;
            uint run = 0u;
            uint start = 0u;
            for (uint i = 0u; i < vaCap; i++) {
                if (vaMap[i] == BigRabbitCodaPlannerService.InvalidIdx) {
                    if (run == 0u) start = i;
                    run += 1u;
                    if (run == count) {
                        startOut = start;
                        return true;
                    }
                } else {
                    run = 0u;
                }
            }
            return false;
        }

        uint CountEvictableInArena(BrArena arena)
        {
            uint count = 0u;
            BrPageState st = ArenaState(arena);
            for (uint i = 0u; i < cfg.TotalPages; i++) {
                BrPhysPage p = physPages[i];
                if (p.State == st && (p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) == 0) {
                    if (p.RangeId == 0u) {
                        count += 1u;
                    } else {
                        int ridx = FindRangeIndex(p.RangeId);
                        if (ridx >= 0 && !ranges[ridx].Pinned) count += 1u;
                    }
                }
            }
            return count;
        }

        bool PickVictimPage(BrArena arena, out uint physIdOut)
        {
            physIdOut = 0u;
            bool found = false;
            ulong bestTick = 0UL;
            uint bestPhys = 0u;
            BrPageState st = ArenaState(arena);
            uint[] vaMap = ArenaVaMap(arena);

            for (uint i = 0u; i < cfg.TotalPages; i++) {
                BrPhysPage p = physPages[i];
                if (p.State == st && p.RangeId == 0u &&
                    (p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) == 0) {
                    if (!found || p.LastTouchTick < bestTick ||
                        (p.LastTouchTick == bestTick && p.PhysId < bestPhys)) {
                        found = true;
                        bestTick = p.LastTouchTick;
                        bestPhys = p.PhysId;
                    }
                }
            }

            for (uint i = 0u; i < cfg.RangeCap; i++) {
                BrVaRange r = ranges[i];
                if (r.Active && r.Arena == arena && !r.Pinned && r.PageCount > 0u) {
                    uint tailVa = r.VaStart + (r.PageCount - 1u);
                    uint pid = vaMap[tailVa];
                    BrPhysPage p = physPages[pid];
                    if ((p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) == 0) {
                        if (!found || p.LastTouchTick < bestTick ||
                            (p.LastTouchTick == bestTick && p.PhysId < bestPhys)) {
                            found = true;
                            bestTick = p.LastTouchTick;
                            bestPhys = p.PhysId;
                        }
                    }
                }
            }

            if (found) physIdOut = bestPhys;
            return found;
        }

        void DetachVictimToFree(BrArena arena, uint physId, bool recordKvBackup)
        {
            uint[] vaMap = ArenaVaMap(arena);
            uint va = physPages[physId].VaPageIdx;
            uint rid = physPages[physId].RangeId;

            if (rid != 0u) {
                int ridx = FindRangeIndex(rid);
                if (ridx >= 0) {
                    ranges[ridx].PageCount -= 1u;
                    if (ranges[ridx].PageCount == 0u) {
                        ranges[ridx].Active = false;
                        ranges[ridx].Generation = NextGeneration++;
                        ActiveRanges -= 1u;
                    }
                }
            }

            vaMap[va] = BigRabbitCodaPlannerService.InvalidIdx;
            physPages[physId].State = BrPageState.Free;
            physPages[physId].VaPageIdx = BigRabbitCodaPlannerService.InvalidIdx;
            physPages[physId].OwnerId = 0u;
            physPages[physId].RangeId = 0u;
            physPages[physId].Flags = 0;
            physPages[physId].MapOffsetBytes = 0u; // Trap #2: always 0
            physPages[physId].Generation = NextGeneration++;
            if (recordKvBackup && arena == BrArena.Kv) {
                physPages[physId].HostBackupTag = NextBackupTag++;
                TotalPausedKvPages += 1UL;
            } else if (arena == BrArena.Expert) {
                TotalEvictedExpertPages += 1UL;
            }
            SetArenaPages(arena, ArenaPages(arena) - 1u);
            freeStack[FreeCount++] = physId;
        }

        internal BrStatus Init(in BrPoolConfig poolCfg)
        {
            if (poolCfg.TotalPages == 0u || poolCfg.RangeCap == 0u)
                return BrStatus.ErrInvalidArg;
            if (!BigRabbitCodaPlannerService.IsPow2(poolCfg.PageBytes) || poolCfg.PageBytes < 4096u)
                return BrStatus.ErrInvalidArg;
            if (poolCfg.KvVaCap < poolCfg.TotalPages || poolCfg.ExpertVaCap < poolCfg.TotalPages)
                return BrStatus.ErrInvalidArg;
            uint quotaSum;
            if (!BigRabbitCodaPlannerService.AddU32Checked(poolCfg.InitialKvQuota, poolCfg.InitialExpertQuota, out quotaSum))
                return BrStatus.ErrOverflow;
            if (quotaSum > poolCfg.TotalPages)
                return BrStatus.ErrBudgetExceeded;
            if (!CheckVaDisjoint(in poolCfg))
                return BrStatus.ErrVaOverlap;

            magic = BigRabbitCodaPlannerService.PoolMagic;
            initialized = true;
            cfg = poolCfg;
            physPages = new BrPhysPage[poolCfg.TotalPages];
            freeStack = new uint[poolCfg.TotalPages];
            kvVaToPhys = new uint[poolCfg.KvVaCap];
            expertVaToPhys = new uint[poolCfg.ExpertVaCap];
            ranges = new BrVaRange[poolCfg.RangeCap];

            KvQuota = poolCfg.InitialKvQuota;
            ExpertQuota = poolCfg.InitialExpertQuota;
            KvPages = 0u;
            ExpertPages = 0u;
            KvPinnedPages = 0u;
            ExpertPinnedPages = 0u;
            FreeCount = poolCfg.TotalPages;
            ActiveRanges = 0u;
            NextRangeId = 1u;
            Tick = 1UL;
            NextGeneration = 1UL;
            NextBackupTag = 1UL;
            TotalZeroCopyRemaps = 0UL;
            TotalVramBytesCopied = 0UL;
            TotalPausedKvPages = 0UL;
            TotalEvictedExpertPages = 0UL;
            TotalResizeOps = 0UL;
            TotalRejectedOps = 0UL;

            for (uint i = 0u; i < poolCfg.TotalPages; i++) {
                physPages[i] = new BrPhysPage {
                    PhysId = i,
                    MapOffsetBytes = 0u, // Trap #2: always 0
                    VaPageIdx = BigRabbitCodaPlannerService.InvalidIdx,
                    State = BrPageState.Free
                };
                freeStack[i] = (poolCfg.TotalPages - 1u) - i;
            }
            for (uint i = 0u; i < poolCfg.KvVaCap; i++) kvVaToPhys[i] = BigRabbitCodaPlannerService.InvalidIdx;
            for (uint i = 0u; i < poolCfg.ExpertVaCap; i++) expertVaToPhys[i] = BigRabbitCodaPlannerService.InvalidIdx;
            return BrStatus.Ok;
        }

        internal BrStatus AllocPages(
            BrArena arena,
            uint pageCount,
            uint ownerId,
            bool pinned,
            uint[] outVaIndices,
            ulong[] outGenerations = null)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!IsValidArena(arena) || pageCount == 0u || outVaIndices == null ||
                (ulong)outVaIndices.Length < pageCount ||
                (outGenerations != null && (ulong)outGenerations.Length < pageCount)) {
                return Fail(BrStatus.ErrInvalidArg);
            }

            uint curPages = ArenaPages(arena);
            uint curQuota = ArenaQuota(arena);
            uint newUsed;
            if (!BigRabbitCodaPlannerService.AddU32Checked(curPages, pageCount, out newUsed))
                return Fail(BrStatus.ErrOverflow);
            if (newUsed > curQuota) return Fail(BrStatus.ErrQuotaExceeded);
            if (pageCount > FreeCount) return Fail(BrStatus.ErrOom);

            uint[] vaMap = ArenaVaMap(arena);
            uint vaCap = ArenaVaCap(arena);
            uint freeVaFound = 0u;
            for (uint i = 0u; i < vaCap && freeVaFound < pageCount; i++) {
                if (vaMap[i] == BigRabbitCodaPlannerService.InvalidIdx) freeVaFound += 1u;
            }
            if (freeVaFound < pageCount) return Fail(BrStatus.ErrOom);

            uint allocIdx = 0u;
            for (uint i = 0u; i < vaCap && allocIdx < pageCount; i++) {
                if (vaMap[i] == BigRabbitCodaPlannerService.InvalidIdx) {
                    uint pid = freeStack[--FreeCount];
                    vaMap[i] = pid;
                    ulong gen = NextGeneration++;
                    physPages[pid].State = ArenaState(arena);
                    physPages[pid].MapOffsetBytes = 0u; // Trap #2
                    physPages[pid].VaPageIdx = i;
                    physPages[pid].OwnerId = ownerId;
                    physPages[pid].RangeId = 0u;
                    physPages[pid].Flags = pinned ? BigRabbitCodaPlannerService.PageFlagPinned : (byte)0;
                    physPages[pid].Generation = gen;
                    physPages[pid].LastTouchTick = Tick++;
                    physPages[pid].HostBackupTag = 0UL;
                    outVaIndices[allocIdx] = i;
                    if (outGenerations != null) outGenerations[allocIdx] = gen;
                    allocIdx += 1u;
                }
            }
            SetArenaPages(arena, curPages + pageCount);
            if (pinned) SetArenaPinned(arena, ArenaPinned(arena) + pageCount);
            return BrStatus.Ok;
        }

        internal BrStatus FreePage(BrArena arena, uint vaPageIdx, ulong expectedGen)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!IsValidArena(arena)) return Fail(BrStatus.ErrInvalidArg);
            uint[] vaMap = ArenaVaMap(arena);
            uint vaCap = ArenaVaCap(arena);
            if (vaPageIdx >= vaCap) return Fail(BrStatus.ErrInvalidArg);

            uint pid = vaMap[vaPageIdx];
            if (pid == BigRabbitCodaPlannerService.InvalidIdx) return Fail(BrStatus.ErrDoubleFree);
            if (pid >= cfg.TotalPages) return Fail(BrStatus.ErrInvariantBroken);

            BrPhysPage p = physPages[pid];
            if (p.State != ArenaState(arena) || p.VaPageIdx != vaPageIdx)
                return Fail(BrStatus.ErrInvariantBroken);
            if (p.Generation != expectedGen) return Fail(BrStatus.ErrAbaMismatch);
            if (p.RangeId != 0u) return Fail(BrStatus.ErrBadState);
            if ((p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0)
                return Fail(BrStatus.ErrPinnedEviction);

            vaMap[vaPageIdx] = BigRabbitCodaPlannerService.InvalidIdx;
            physPages[pid].State = BrPageState.Free;
            physPages[pid].VaPageIdx = BigRabbitCodaPlannerService.InvalidIdx;
            physPages[pid].OwnerId = 0u;
            physPages[pid].Flags = 0;
            physPages[pid].MapOffsetBytes = 0u;
            physPages[pid].Generation = NextGeneration++;
            physPages[pid].HostBackupTag = 0UL;
            SetArenaPages(arena, ArenaPages(arena) - 1u);
            freeStack[FreeCount++] = pid;
            return BrStatus.Ok;
        }

        internal BrStatus SetPagePinned(BrArena arena, uint vaPageIdx, ulong expectedGen, bool pinned)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!IsValidArena(arena) || vaPageIdx >= ArenaVaCap(arena)) return Fail(BrStatus.ErrInvalidArg);
            uint[] vaMap = ArenaVaMap(arena);
            uint pid = vaMap[vaPageIdx];
            if (pid == BigRabbitCodaPlannerService.InvalidIdx || pid >= cfg.TotalPages)
                return Fail(BrStatus.ErrRangeNotFound);
            if (physPages[pid].Generation != expectedGen) return Fail(BrStatus.ErrAbaMismatch);
            if (physPages[pid].RangeId != 0u) return Fail(BrStatus.ErrBadState);

            bool curPinned = (physPages[pid].Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0;
            if (pinned && !curPinned) {
                physPages[pid].Flags |= BigRabbitCodaPlannerService.PageFlagPinned;
                SetArenaPinned(arena, ArenaPinned(arena) + 1u);
            } else if (!pinned && curPinned) {
                physPages[pid].Flags &= (byte)((~BigRabbitCodaPlannerService.PageFlagPinned) & 0xFF);
                SetArenaPinned(arena, ArenaPinned(arena) - 1u);
            }
            return BrStatus.Ok;
        }

        internal BrStatus TouchPage(BrArena arena, uint vaPageIdx, ulong expectedGen)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!IsValidArena(arena) || vaPageIdx >= ArenaVaCap(arena)) return Fail(BrStatus.ErrInvalidArg);
            uint pid = ArenaVaMap(arena)[vaPageIdx];
            if (pid == BigRabbitCodaPlannerService.InvalidIdx || pid >= cfg.TotalPages)
                return Fail(BrStatus.ErrRangeNotFound);
            if (physPages[pid].Generation != expectedGen) return Fail(BrStatus.ErrAbaMismatch);
            physPages[pid].LastTouchTick = Tick++;
            return BrStatus.Ok;
        }

        BrStatus MapRangeInternal(
            BrArena arena,
            bool explicitVa,
            uint requestedVaStart,
            uint pageCount,
            uint ownerId,
            bool pinned,
            out BrRangeHandle outHandle)
        {
            outHandle = default(BrRangeHandle);
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!IsValidArena(arena) || pageCount == 0u) return Fail(BrStatus.ErrInvalidArg);

            uint curPages = ArenaPages(arena);
            uint curQuota = ArenaQuota(arena);
            uint newUsed;
            if (!BigRabbitCodaPlannerService.AddU32Checked(curPages, pageCount, out newUsed))
                return Fail(BrStatus.ErrOverflow);
            if (newUsed > curQuota) return Fail(BrStatus.ErrQuotaExceeded);
            if (pageCount > FreeCount) return Fail(BrStatus.ErrOom);

            int ridx = FindFreeRangeSlot();
            if (ridx < 0) return Fail(BrStatus.ErrRangeTableFull);

            uint[] vaMap = ArenaVaMap(arena);
            uint vaCap = ArenaVaCap(arena);
            uint vaStart, vaEnd;
            if (explicitVa) {
                if (!BigRabbitCodaPlannerService.AddU32Checked(requestedVaStart, pageCount, out vaEnd))
                    return Fail(BrStatus.ErrOverflow);
                if (vaEnd > vaCap) return Fail(BrStatus.ErrInvalidArg);
                for (uint i = requestedVaStart; i < vaEnd; i++) {
                    if (vaMap[i] != BigRabbitCodaPlannerService.InvalidIdx)
                        return Fail(BrStatus.ErrVaOverlap);
                }
                vaStart = requestedVaStart;
            } else {
                if (!FindContiguousVaRun(vaMap, vaCap, pageCount, out vaStart))
                    return Fail(BrStatus.ErrOom);
                vaEnd = vaStart + pageCount;
            }

            uint rid = NextRangeId++;
            if (rid == 0u) rid = NextRangeId++;
            ulong rgen = NextGeneration++;

            for (uint i = vaStart; i < vaEnd; i++) {
                uint pid = freeStack[--FreeCount];
                vaMap[i] = pid;
                physPages[pid].State = ArenaState(arena);
                physPages[pid].MapOffsetBytes = 0u; // Trap #2
                physPages[pid].VaPageIdx = i;
                physPages[pid].OwnerId = ownerId;
                physPages[pid].RangeId = rid;
                physPages[pid].Flags = pinned ? BigRabbitCodaPlannerService.PageFlagPinned : (byte)0;
                physPages[pid].Generation = NextGeneration++;
                physPages[pid].LastTouchTick = Tick++;
                physPages[pid].HostBackupTag = 0UL;
            }

            ranges[ridx] = new BrVaRange {
                RangeId = rid,
                OwnerId = ownerId,
                VaStart = vaStart,
                PageCount = pageCount,
                Generation = rgen,
                Arena = arena,
                Pinned = pinned,
                Active = true
            };
            ActiveRanges += 1u;
            SetArenaPages(arena, curPages + pageCount);
            if (pinned) SetArenaPinned(arena, ArenaPinned(arena) + pageCount);

            outHandle = new BrRangeHandle {
                RangeId = rid,
                VaStart = vaStart,
                PageCount = pageCount,
                Arena = arena,
                Generation = rgen
            };
            return BrStatus.Ok;
        }

        internal BrStatus AllocRange(BrArena arena, uint pageCount, uint ownerId, bool pinned, out BrRangeHandle outHandle)
        {
            return MapRangeInternal(arena, false, 0u, pageCount, ownerId, pinned, out outHandle);
        }

        internal BrStatus MapExplicitRange(
            BrArena arena,
            uint vaStart,
            uint pageCount,
            uint ownerId,
            bool pinned,
            out BrRangeHandle outHandle)
        {
            return MapRangeInternal(arena, true, vaStart, pageCount, ownerId, pinned, out outHandle);
        }

        internal BrStatus SetRangePinned(in BrRangeHandle handle, bool pinned)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (handle.RangeId == 0u) return Fail(BrStatus.ErrInvalidArg);
            int ridx = FindRangeIndex(handle.RangeId);
            if (ridx < 0) return Fail(BrStatus.ErrRangeNotFound);
            if (ranges[ridx].Generation != handle.Generation || ranges[ridx].Arena != handle.Arena)
                return Fail(BrStatus.ErrAbaMismatch);

            BrArena arena = ranges[ridx].Arena;
            uint[] vaMap = ArenaVaMap(arena);
            if (pinned && !ranges[ridx].Pinned) {
                ranges[ridx].Pinned = true;
                for (uint i = 0u; i < ranges[ridx].PageCount; i++) {
                    uint pid = vaMap[ranges[ridx].VaStart + i];
                    if ((physPages[pid].Flags & BigRabbitCodaPlannerService.PageFlagPinned) == 0) {
                        physPages[pid].Flags |= BigRabbitCodaPlannerService.PageFlagPinned;
                        SetArenaPinned(arena, ArenaPinned(arena) + 1u);
                    }
                }
            } else if (!pinned && ranges[ridx].Pinned) {
                ranges[ridx].Pinned = false;
                for (uint i = 0u; i < ranges[ridx].PageCount; i++) {
                    uint pid = vaMap[ranges[ridx].VaStart + i];
                    if ((physPages[pid].Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0) {
                        physPages[pid].Flags &= (byte)((~BigRabbitCodaPlannerService.PageFlagPinned) & 0xFF);
                        SetArenaPinned(arena, ArenaPinned(arena) - 1u);
                    }
                }
            }
            return BrStatus.Ok;
        }

        internal BrStatus FreeRange(in BrRangeHandle handle)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (handle.RangeId == 0u) return Fail(BrStatus.ErrInvalidArg);
            int ridx = FindRangeIndex(handle.RangeId);
            if (ridx < 0) return Fail(BrStatus.ErrRangeNotFound);
            if (ranges[ridx].Generation != handle.Generation || ranges[ridx].Arena != handle.Arena)
                return Fail(BrStatus.ErrAbaMismatch);
            if (ranges[ridx].Pinned) return Fail(BrStatus.ErrPinnedEviction);

            BrArena arena = ranges[ridx].Arena;
            uint[] vaMap = ArenaVaMap(arena);
            uint vaStart = ranges[ridx].VaStart;
            uint count = ranges[ridx].PageCount;
            for (uint i = 0u; i < count; i++) {
                uint pid = vaMap[vaStart + i];
                if ((physPages[pid].Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0)
                    return Fail(BrStatus.ErrPinnedEviction);
            }

            for (uint i = 0u; i < count; i++) {
                uint va = vaStart + i;
                uint pid = vaMap[va];
                vaMap[va] = BigRabbitCodaPlannerService.InvalidIdx;
                physPages[pid].State = BrPageState.Free;
                physPages[pid].VaPageIdx = BigRabbitCodaPlannerService.InvalidIdx;
                physPages[pid].OwnerId = 0u;
                physPages[pid].RangeId = 0u;
                physPages[pid].Flags = 0;
                physPages[pid].MapOffsetBytes = 0u;
                physPages[pid].Generation = NextGeneration++;
                physPages[pid].HostBackupTag = 0UL;
                freeStack[FreeCount++] = pid;
            }
            SetArenaPages(arena, ArenaPages(arena) - count);
            ranges[ridx].Active = false;
            ranges[ridx].PageCount = 0u;
            ranges[ridx].Generation = NextGeneration++;
            ActiveRanges -= 1u;
            return BrStatus.Ok;
        }

        internal BrStatus Repartition(
            uint newKvQuota,
            uint newExpertQuota,
            bool allowEvict,
            out BrRepartitionStats outStats)
        {
            outStats = default(BrRepartitionStats);
            if (!Initialized) return BrStatus.ErrUninitialized;

            uint quotaSum;
            if (!BigRabbitCodaPlannerService.AddU32Checked(newKvQuota, newExpertQuota, out quotaSum))
                return Fail(BrStatus.ErrOverflow);
            if (quotaSum > cfg.TotalPages) return Fail(BrStatus.ErrBudgetExceeded);
            if (newKvQuota < KvPinnedPages || newExpertQuota < ExpertPinnedPages)
                return Fail(BrStatus.ErrPinnedEviction);

            uint needKvEvict = 0u;
            uint needExEvict = 0u;
            if (KvPages > newKvQuota) {
                needKvEvict = KvPages - newKvQuota;
                if (!allowEvict) return Fail(BrStatus.ErrEvictionDisallowed);
                if (CountEvictableInArena(BrArena.Kv) < needKvEvict) return Fail(BrStatus.ErrPinnedEviction);
            }
            if (ExpertPages > newExpertQuota) {
                needExEvict = ExpertPages - newExpertQuota;
                if (!allowEvict) return Fail(BrStatus.ErrEvictionDisallowed);
                if (CountEvictableInArena(BrArena.Expert) < needExEvict) return Fail(BrStatus.ErrPinnedEviction);
            }

            uint oldKvQ = KvQuota;
            uint oldExQ = ExpertQuota;
            for (uint i = 0u; i < needKvEvict; i++) {
                uint pid;
                if (!PickVictimPage(BrArena.Kv, out pid)) return Fail(BrStatus.ErrInvariantBroken);
                DetachVictimToFree(BrArena.Kv, pid, true);
                TotalZeroCopyRemaps += 1UL;
            }
            for (uint i = 0u; i < needExEvict; i++) {
                uint pid;
                if (!PickVictimPage(BrArena.Expert, out pid)) return Fail(BrStatus.ErrInvariantBroken);
                DetachVictimToFree(BrArena.Expert, pid, false);
                TotalZeroCopyRemaps += 1UL;
            }

            KvQuota = newKvQuota;
            ExpertQuota = newExpertQuota;
            TotalResizeOps += 1UL;
            outStats = new BrRepartitionStats {
                OldKvQuota = oldKvQ,
                OldExpertQuota = oldExQ,
                NewKvQuota = newKvQuota,
                NewExpertQuota = newExpertQuota,
                EvictedKvPages = needKvEvict,
                EvictedExpertPages = needExEvict,
                PausedKvPages = needKvEvict,
                VramBytesCopied = 0UL
            };
            return BrStatus.Ok;
        }

        internal BrStatus TransferZeroCopy(
            BrArena srcArena,
            BrArena dstArena,
            uint count,
            uint dstOwnerId,
            uint[] outPhysIds,
            uint[] outDstVaIndices,
            ulong[] outDstGenerations,
            out BrTransferStats outStats)
        {
            outStats = default(BrTransferStats);
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!IsValidArena(srcArena) || !IsValidArena(dstArena) || srcArena == dstArena || count == 0u)
                return Fail(BrStatus.ErrInvalidArg);

            uint srcPages = ArenaPages(srcArena);
            uint srcQuota = ArenaQuota(srcArena);
            uint[] dstVaMap = ArenaVaMap(dstArena);
            uint dstVaCap = ArenaVaCap(dstArena);

            if (count > srcPages || count > srcQuota) return Fail(BrStatus.ErrQuotaExceeded);
            if (CountEvictableInArena(srcArena) < count) return Fail(BrStatus.ErrPinnedEviction);

            uint dstFreeVa = 0u;
            for (uint i = 0u; i < dstVaCap && dstFreeVa < count; i++) {
                if (dstVaMap[i] == BigRabbitCodaPlannerService.InvalidIdx) dstFreeVa += 1u;
            }
            if (dstFreeVa < count) return Fail(BrStatus.ErrOom);

            uint oldKvQ = KvQuota;
            uint oldExQ = ExpertQuota;
            SetArenaQuota(srcArena, srcQuota - count);
            SetArenaQuota(dstArena, ArenaQuota(dstArena) + count);

            for (uint i = 0u; i < count; i++) {
                uint pid;
                if (!PickVictimPage(srcArena, out pid)) return Fail(BrStatus.ErrInvariantBroken);
                DetachVictimToFree(srcArena, pid, true);
                FreeCount -= 1u; // Pop exact same phys_id just pushed onto freeStack.

                uint dstVa = BigRabbitCodaPlannerService.InvalidIdx;
                for (uint s = 0u; s < dstVaCap; s++) {
                    if (dstVaMap[s] == BigRabbitCodaPlannerService.InvalidIdx) {
                        dstVa = s;
                        break;
                    }
                }
                dstVaMap[dstVa] = pid;
                ulong gen = NextGeneration++;
                physPages[pid].State = ArenaState(dstArena);
                physPages[pid].MapOffsetBytes = 0u; // Trap #2
                physPages[pid].VaPageIdx = dstVa;
                physPages[pid].OwnerId = dstOwnerId;
                physPages[pid].RangeId = 0u;
                physPages[pid].Flags = 0;
                physPages[pid].Generation = gen;
                physPages[pid].LastTouchTick = Tick++;
                SetArenaPages(dstArena, ArenaPages(dstArena) + 1u);
                TotalZeroCopyRemaps += 1UL;

                if (outPhysIds != null && (ulong)outPhysIds.Length > i) outPhysIds[i] = pid;
                if (outDstVaIndices != null && (ulong)outDstVaIndices.Length > i) outDstVaIndices[i] = dstVa;
                if (outDstGenerations != null && (ulong)outDstGenerations.Length > i) outDstGenerations[i] = gen;
            }
            TotalResizeOps += 1UL;

            outStats = new BrTransferStats {
                TransferredPages = count,
                OldKvQuota = oldKvQ,
                OldExpertQuota = oldExQ,
                NewKvQuota = KvQuota,
                NewExpertQuota = ExpertQuota,
                VramBytesCopied = 0UL
            };
            return BrStatus.Ok;
        }

        internal BrStatus Audit(out BrInvariantReport outReport)
        {
            return VerifyInvariants(out outReport);
        }

        internal BrStatus VerifyInvariants(out BrInvariantReport outReport)
        {
            outReport = default(BrInvariantReport);
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!CheckVaDisjoint(in cfg)) return BrStatus.ErrVaOverlap;

            uint quotaSum;
            if (!BigRabbitCodaPlannerService.AddU32Checked(KvQuota, ExpertQuota, out quotaSum) ||
                quotaSum > cfg.TotalPages) {
                return BrStatus.ErrBudgetExceeded;
            }

            var seen = new byte[cfg.TotalPages];
            uint kvCnt = 0u, exCnt = 0u, frCnt = 0u;
            uint kvPin = 0u, exPin = 0u;
            uint activeR = 0u;
            uint nonzeroOff = 0u, dupMap = 0u, overlapR = 0u;

            for (uint i = 0u; i < cfg.TotalPages; i++) {
                BrPhysPage p = physPages[i];
                if (p.PhysId != i) return BrStatus.ErrInvariantBroken;
                if (p.MapOffsetBytes != 0u) nonzeroOff += 1u;

                if (p.State == BrPageState.Free) {
                    frCnt += 1u;
                    if (p.VaPageIdx != BigRabbitCodaPlannerService.InvalidIdx || p.RangeId != 0u ||
                        (p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0) {
                        return BrStatus.ErrInvariantBroken;
                    }
                } else if (p.State == BrPageState.Kv) {
                    kvCnt += 1u;
                    if ((p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0) kvPin += 1u;
                    if (p.VaPageIdx >= cfg.KvVaCap || kvVaToPhys[p.VaPageIdx] != i)
                        return BrStatus.ErrInvariantBroken;
                } else if (p.State == BrPageState.Expert) {
                    exCnt += 1u;
                    if ((p.Flags & BigRabbitCodaPlannerService.PageFlagPinned) != 0) exPin += 1u;
                    if (p.VaPageIdx >= cfg.ExpertVaCap || expertVaToPhys[p.VaPageIdx] != i)
                        return BrStatus.ErrInvariantBroken;
                } else {
                    return BrStatus.ErrInvariantBroken;
                }
            }

            if (FreeCount != frCnt) return BrStatus.ErrInvariantBroken;
            for (uint i = 0u; i < FreeCount; i++) {
                uint pid = freeStack[i];
                if (pid >= cfg.TotalPages || physPages[pid].State != BrPageState.Free)
                    return BrStatus.ErrInvariantBroken;
                if (seen[pid] != 0) dupMap += 1u;
                seen[pid] = 1;
            }
            for (uint i = 0u; i < cfg.KvVaCap; i++) {
                uint pid = kvVaToPhys[i];
                if (pid != BigRabbitCodaPlannerService.InvalidIdx) {
                    if (pid >= cfg.TotalPages || physPages[pid].State != BrPageState.Kv ||
                        physPages[pid].VaPageIdx != i) {
                        return BrStatus.ErrInvariantBroken;
                    }
                    if (seen[pid] != 0) dupMap += 1u;
                    seen[pid] = 2;
                }
            }
            for (uint i = 0u; i < cfg.ExpertVaCap; i++) {
                uint pid = expertVaToPhys[i];
                if (pid != BigRabbitCodaPlannerService.InvalidIdx) {
                    if (pid >= cfg.TotalPages || physPages[pid].State != BrPageState.Expert ||
                        physPages[pid].VaPageIdx != i) {
                        return BrStatus.ErrInvariantBroken;
                    }
                    if (seen[pid] != 0) dupMap += 1u;
                    seen[pid] = 3;
                }
            }
            for (uint i = 0u; i < cfg.TotalPages; i++) {
                if (seen[i] == 0) return BrStatus.ErrLeakDetected;
            }

            for (uint i = 0u; i < cfg.RangeCap; i++) {
                BrVaRange r = ranges[i];
                if (!r.Active) continue;
                activeR += 1u;
                if (!IsValidArena(r.Arena) || r.PageCount == 0u || r.RangeId == 0u)
                    return BrStatus.ErrInvariantBroken;
                uint vaCap = ArenaVaCap(r.Arena);
                uint[] vaMap = ArenaVaMap(r.Arena);
                uint rEnd;
                if (!BigRabbitCodaPlannerService.AddU32Checked(r.VaStart, r.PageCount, out rEnd) || rEnd > vaCap)
                    return BrStatus.ErrInvariantBroken;
                for (uint j = r.VaStart; j < rEnd; j++) {
                    uint pid = vaMap[j];
                    if (pid == BigRabbitCodaPlannerService.InvalidIdx || pid >= cfg.TotalPages)
                        return BrStatus.ErrInvariantBroken;
                    if (physPages[pid].RangeId != r.RangeId || physPages[pid].OwnerId != r.OwnerId)
                        return BrStatus.ErrInvariantBroken;
                }
                for (uint j = i + 1u; j < cfg.RangeCap; j++) {
                    BrVaRange o = ranges[j];
                    if (!o.Active || o.Arena != r.Arena) continue;
                    uint oEnd;
                    if (!BigRabbitCodaPlannerService.AddU32Checked(o.VaStart, o.PageCount, out oEnd))
                        return BrStatus.ErrOverflow;
                    if (r.VaStart < oEnd && o.VaStart < rEnd) overlapR += 1u;
                }
            }

            for (uint i = 0u; i < cfg.TotalPages; i++) {
                BrPhysPage p = physPages[i];
                if (p.RangeId != 0u) {
                    int ridx = FindRangeIndex(p.RangeId);
                    if (ridx < 0) return BrStatus.ErrInvariantBroken;
                    BrVaRange r = ranges[ridx];
                    if (p.State != ArenaState(r.Arena) ||
                        p.VaPageIdx < r.VaStart ||
                        p.VaPageIdx >= r.VaStart + r.PageCount) {
                        return BrStatus.ErrInvariantBroken;
                    }
                }
            }

            outReport = new BrInvariantReport {
                TotalPages = cfg.TotalPages,
                KvQuota = KvQuota,
                ExpertQuota = ExpertQuota,
                KvPages = kvCnt,
                ExpertPages = exCnt,
                FreePages = frCnt,
                KvPinnedPages = kvPin,
                ExpertPinnedPages = exPin,
                ActiveRanges = activeR,
                NonzeroMapOffsets = nonzeroOff,
                DuplicateMappings = dupMap,
                OverlappingRanges = overlapR,
                VramBytesCopied = TotalVramBytesCopied
            };

            if (nonzeroOff != 0u || dupMap != 0u || overlapR != 0u ||
                TotalVramBytesCopied != 0UL ||
                kvCnt != KvPages || exCnt != ExpertPages ||
                kvPin != KvPinnedPages || exPin != ExpertPinnedPages ||
                activeR != ActiveRanges ||
                kvCnt > KvQuota || exCnt > ExpertQuota ||
                kvCnt + exCnt + frCnt != cfg.TotalPages) {
                return BrStatus.ErrInvariantBroken;
            }
            return BrStatus.Ok;
        }

        internal ulong StateDigest()
        {
            if (!Initialized) return 0UL;
            ulong h = 0xCBF29CE484222325UL;
            h = BigRabbitCodaPlannerService.HashU64Le(h, magic);
            h = BigRabbitCodaPlannerService.HashU32Le(h, KvQuota);
            h = BigRabbitCodaPlannerService.HashU32Le(h, ExpertQuota);
            h = BigRabbitCodaPlannerService.HashU32Le(h, KvPages);
            h = BigRabbitCodaPlannerService.HashU32Le(h, ExpertPages);
            h = BigRabbitCodaPlannerService.HashU32Le(h, KvPinnedPages);
            h = BigRabbitCodaPlannerService.HashU32Le(h, ExpertPinnedPages);
            h = BigRabbitCodaPlannerService.HashU32Le(h, FreeCount);
            h = BigRabbitCodaPlannerService.HashU32Le(h, ActiveRanges);
            h = BigRabbitCodaPlannerService.HashU32Le(h, NextRangeId);
            h = BigRabbitCodaPlannerService.HashU64Le(h, Tick);
            h = BigRabbitCodaPlannerService.HashU64Le(h, NextGeneration);
            h = BigRabbitCodaPlannerService.HashU64Le(h, NextBackupTag);
            h = BigRabbitCodaPlannerService.HashU64Le(h, TotalZeroCopyRemaps);
            h = BigRabbitCodaPlannerService.HashU64Le(h, TotalVramBytesCopied);
            h = BigRabbitCodaPlannerService.HashU64Le(h, TotalPausedKvPages);
            h = BigRabbitCodaPlannerService.HashU64Le(h, TotalEvictedExpertPages);
            h = BigRabbitCodaPlannerService.HashU64Le(h, TotalResizeOps);

            for (uint i = 0u; i < cfg.TotalPages; i++) {
                BrPhysPage p = physPages[i];
                h = BigRabbitCodaPlannerService.HashU32Le(h, p.PhysId);
                h = BigRabbitCodaPlannerService.HashU32Le(h, p.MapOffsetBytes);
                h = BigRabbitCodaPlannerService.HashU32Le(h, p.VaPageIdx);
                h = BigRabbitCodaPlannerService.HashU32Le(h, p.OwnerId);
                h = BigRabbitCodaPlannerService.HashU32Le(h, p.RangeId);
                h = BigRabbitCodaPlannerService.HashU64Le(h, p.Generation);
                h = BigRabbitCodaPlannerService.HashU64Le(h, p.LastTouchTick);
                h = BigRabbitCodaPlannerService.HashU64Le(h, p.HostBackupTag);
                h = BigRabbitCodaPlannerService.HashU8(h, (byte)p.State);
                h = BigRabbitCodaPlannerService.HashU8(h, p.Flags);
                h = BigRabbitCodaPlannerService.HashU32Le(h, freeStack[i]);
            }
            for (uint i = 0u; i < cfg.KvVaCap; i++) h = BigRabbitCodaPlannerService.HashU32Le(h, kvVaToPhys[i]);
            for (uint i = 0u; i < cfg.ExpertVaCap; i++) h = BigRabbitCodaPlannerService.HashU32Le(h, expertVaToPhys[i]);
            for (uint i = 0u; i < cfg.RangeCap; i++) {
                BrVaRange r = ranges[i];
                h = BigRabbitCodaPlannerService.HashU32Le(h, r.RangeId);
                h = BigRabbitCodaPlannerService.HashU32Le(h, r.OwnerId);
                h = BigRabbitCodaPlannerService.HashU32Le(h, r.VaStart);
                h = BigRabbitCodaPlannerService.HashU32Le(h, r.PageCount);
                h = BigRabbitCodaPlannerService.HashU64Le(h, r.Generation);
                h = BigRabbitCodaPlannerService.HashU8(h, (byte)r.Arena);
                h = BigRabbitCodaPlannerService.HashU8(h, r.Pinned ? (byte)1 : (byte)0);
                h = BigRabbitCodaPlannerService.HashU8(h, r.Active ? (byte)1 : (byte)0);
            }
            return h;
        }

        internal BrStatus Teardown(out BrTeardownReport outReport)
        {
            outReport = default(BrTeardownReport);
            if (!Initialized) return BrStatus.ErrUninitialized;

            BrInvariantReport inv;
            BrStatus st = VerifyInvariants(out inv);
            if (st != BrStatus.Ok) return st;

            outReport = new BrTeardownReport {
                TotalPages = inv.TotalPages,
                FreePagesConserved = inv.FreePages,
                LeakedKvPages = inv.KvPages,
                LeakedExpertPages = inv.ExpertPages,
                LeakedPinnedPages = inv.KvPinnedPages + inv.ExpertPinnedPages,
                LeakedActiveRanges = inv.ActiveRanges,
                TotalZeroCopyRemaps = TotalZeroCopyRemaps,
                TotalVramBytesCopied = TotalVramBytesCopied
            };

            if (inv.KvPages != 0u || inv.ExpertPages != 0u ||
                inv.ActiveRanges != 0u || inv.FreePages != inv.TotalPages) {
                return Fail(BrStatus.ErrLeakDetected);
            }

            initialized = false;
            magic = 0UL;
            return BrStatus.Ok;
        }
    }

    // [MODEL_ASSUMPTION]: 2-parameter right-sized MoE batching policy + 2x2 forgetting RLS learner.
    internal sealed class BigRabbitMoePolicy
    {
        internal bool Initialized { get; private set; }
        internal BrMoeModelConfig Config { get; private set; }
        internal double AlphaMiss { get; private set; }
        internal double BetaStep { get; private set; }
        internal double LambdaForget { get; private set; }
        internal double P00 { get; private set; }
        internal double P01 { get; private set; }
        internal double P11 { get; private set; }
        internal ulong Updates { get; private set; }

        internal BrStatus Init(
            in BrMoeModelConfig cfg,
            double initAlphaMiss,
            double initBetaStep,
            double lambdaForget,
            double initCovDiag)
        {
            if (cfg.TotalPages == 0u || cfg.TotalExpertPages == 0u ||
                cfg.MinExpertPages >= cfg.TotalPages ||
                cfg.NumExperts == 0u || cfg.ActiveExperts == 0u ||
                cfg.ActiveExperts > cfg.NumExperts || cfg.MaxBatch == 0u) {
                return BrStatus.ErrInvalidArg;
            }
            if (!BigRabbitCodaPlannerService.IsFinite(cfg.KvPagesPerToken) || cfg.KvPagesPerToken <= 0.0)
                return BrStatus.ErrInvalidArg;
            if (!BigRabbitCodaPlannerService.IsFinite(initAlphaMiss) || initAlphaMiss <= 0.0 ||
                !BigRabbitCodaPlannerService.IsFinite(initBetaStep) || initBetaStep <= 0.0 ||
                !BigRabbitCodaPlannerService.IsFinite(lambdaForget) || lambdaForget <= 0.0 || lambdaForget > 1.0 ||
                !BigRabbitCodaPlannerService.IsFinite(initCovDiag) || initCovDiag <= 0.0) {
                return BrStatus.ErrInvalidArg;
            }

            Initialized = true;
            Config = cfg;
            AlphaMiss = initAlphaMiss;
            BetaStep = initBetaStep;
            LambdaForget = lambdaForget;
            P00 = initCovDiag;
            P01 = 0.0;
            P11 = initCovDiag;
            Updates = 0UL;
            return BrStatus.Ok;
        }

        internal static double ExpectedUniqueExperts(uint numExperts, uint activeExperts, uint batchSize)
        {
            if (numExperts == 0u || activeExperts == 0u || batchSize == 0u) return 0.0;
            double e = numExperts;
            if (activeExperts >= numExperts) return e;
            double k = activeExperts;
            double pNotPicked = 1.0 - (k / e);
            return e * (1.0 - Math.Pow(pNotPicked, batchSize));
        }

        bool KvNeedPages(uint batchSize, uint ctxTokens, out uint outPages)
        {
            outPages = 0u;
            double raw = (double)batchSize * (double)ctxTokens * Config.KvPagesPerToken;
            if (!BigRabbitCodaPlannerService.IsFinite(raw) || raw < 0.0) return false;
            double ceiled = Math.Ceiling(raw);
            if (ceiled > (double)Config.TotalPages) return false;
            outPages = (uint)ceiled;
            return true;
        }

        internal BrStatus PredictStepMs(
            uint batchSize,
            uint ctxTokens,
            out uint outKvPages,
            out uint outExpertPages,
            out double outColdFrac,
            out double outExpectedMisses,
            out double outStepMs)
        {
            outKvPages = 0u;
            outExpertPages = 0u;
            outColdFrac = 0.0;
            outExpectedMisses = 0.0;
            outStepMs = 0.0;

            if (!Initialized) return BrStatus.ErrUninitialized;
            if (batchSize == 0u || ctxTokens == 0u) return BrStatus.ErrInvalidArg;

            uint kvNeed;
            if (!KvNeedPages(batchSize, ctxTokens, out kvNeed)) return BrStatus.ErrOom;
            if (kvNeed > Config.TotalPages - Config.MinExpertPages) return BrStatus.ErrOom;

            uint expertRes = Config.TotalPages - kvNeed;
            double hitFrac = (double)expertRes / (double)Config.TotalExpertPages;
            if (hitFrac > 1.0) hitFrac = 1.0;
            if (hitFrac < 0.0) hitFrac = 0.0;
            double coldFrac = 1.0 - hitFrac;
            double uB = ExpectedUniqueExperts(Config.NumExperts, Config.ActiveExperts, batchSize);
            double misses = coldFrac * uB;
            double stepMs = BetaStep + AlphaMiss * misses;
            if (!BigRabbitCodaPlannerService.IsFinite(stepMs) || stepMs <= 0.0)
                return BrStatus.ErrBadState;

            outKvPages = kvNeed;
            outExpertPages = expertRes;
            outColdFrac = coldFrac;
            outExpectedMisses = misses;
            outStepMs = stepMs;
            return BrStatus.Ok;
        }

        internal BrStatus PredictStaticSplit(
            uint staticKvQuota,
            uint staticExpertQuota,
            uint ctxTokens,
            uint maxDemandBatch,
            out BrBatchRec outRec)
        {
            outRec = default(BrBatchRec);
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (ctxTokens == 0u || maxDemandBatch == 0u)
                return BrStatus.ErrInvalidArg;
            uint qSum;
            if (!BigRabbitCodaPlannerService.AddU32Checked(staticKvQuota, staticExpertQuota, out qSum) ||
                qSum > Config.TotalPages) {
                return BrStatus.ErrBudgetExceeded;
            }
            if (staticExpertQuota < Config.MinExpertPages) return BrStatus.ErrInvalidArg;

            uint cap = maxDemandBatch < Config.MaxBatch ? maxDemandBatch : Config.MaxBatch;
            bool found = false;
            for (uint b = 1u; b <= cap; b++) {
                uint kvNeed;
                if (!KvNeedPages(b, ctxTokens, out kvNeed) || kvNeed > staticKvQuota) break;
                double hitFrac = (double)staticExpertQuota / (double)Config.TotalExpertPages;
                if (hitFrac > 1.0) hitFrac = 1.0;
                double coldFrac = 1.0 - hitFrac;
                double uB = ExpectedUniqueExperts(Config.NumExperts, Config.ActiveExperts, b);
                double misses = coldFrac * uB;
                double stepMs = BetaStep + AlphaMiss * misses;
                double tps = (1000.0 * b) / stepMs;

                if (b == 1u) outRec.SerialTps = tps;
                outRec.MaxFeasibleBatch = b;
                outRec.MaxBatchTps = tps;
                if (!found || tps > outRec.BestTps) {
                    found = true;
                    outRec.BestBatch = b;
                    outRec.BestKvQuota = staticKvQuota;
                    outRec.BestExpertQuota = staticExpertQuota;
                    outRec.BestStepMs = stepMs;
                    outRec.BestTps = tps;
                    outRec.BestColdFrac = coldFrac;
                    outRec.BestExpectedMisses = misses;
                }
            }
            return found ? BrStatus.Ok : BrStatus.ErrOom;
        }

        internal BrStatus OptimizeBatchSize(uint ctxTokens, uint maxDemandBatch, out BrBatchRec outRec)
        {
            return ChooseOptimalBatch(ctxTokens, maxDemandBatch, out outRec);
        }

        internal BrStatus ChooseOptimalBatch(uint ctxTokens, uint maxDemandBatch, out BrBatchRec outRec)
        {
            outRec = default(BrBatchRec);
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (ctxTokens == 0u || maxDemandBatch == 0u)
                return BrStatus.ErrInvalidArg;

            uint cap = maxDemandBatch < Config.MaxBatch ? maxDemandBatch : Config.MaxBatch;
            bool found = false;
            for (uint b = 1u; b <= cap; b++) {
                uint kvP, exP;
                double cold, misses, stepMs;
                BrStatus st = PredictStepMs(b, ctxTokens, out kvP, out exP, out cold, out misses, out stepMs);
                if (st != BrStatus.Ok) break;
                double tps = (1000.0 * b) / stepMs;
                if (b == 1u) outRec.SerialTps = tps;
                outRec.MaxFeasibleBatch = b;
                outRec.MaxBatchTps = tps;
                if (!found || tps > outRec.BestTps) {
                    found = true;
                    outRec.BestBatch = b;
                    outRec.BestKvQuota = kvP;
                    outRec.BestExpertQuota = exP;
                    outRec.BestStepMs = stepMs;
                    outRec.BestTps = tps;
                    outRec.BestColdFrac = cold;
                    outRec.BestExpectedMisses = misses;
                }
            }
            return found ? BrStatus.Ok : BrStatus.ErrOom;
        }

        internal BrStatus UpdateRls(uint batchSize, uint ctxTokens, double observedStepMs)
        {
            if (!Initialized) return BrStatus.ErrUninitialized;
            if (!BigRabbitCodaPlannerService.IsFinite(observedStepMs) || observedStepMs <= 0.0)
                return BrStatus.ErrInvalidArg;

            uint kvP, exP;
            double cold, misses, predMs;
            BrStatus st = PredictStepMs(batchSize, ctxTokens, out kvP, out exP, out cold, out misses, out predMs);
            if (st != BrStatus.Ok) return st;

            double x0 = misses;
            double x1 = 1.0;
            double invLam = 1.0 / LambdaForget;

            double px0 = P00 * x0 + P01 * x1;
            double px1 = P01 * x0 + P11 * x1;
            double denom = LambdaForget + (x0 * px0 + x1 * px1);
            if (!BigRabbitCodaPlannerService.IsFinite(denom) || denom <= 1e-12)
                return BrStatus.ErrBadState;

            double k0 = px0 / denom;
            double k1 = px1 / denom;
            double err = observedStepMs - predMs;

            double newAlpha = AlphaMiss + k0 * err;
            double newBeta = BetaStep + k1 * err;
            if (!BigRabbitCodaPlannerService.IsFinite(newAlpha) || !BigRabbitCodaPlannerService.IsFinite(newBeta))
                return BrStatus.ErrBadState;
            if (newAlpha < 1e-6) newAlpha = 1e-6;
            if (newBeta < 1e-6) newBeta = 1e-6;

            double np00 = invLam * (P00 - k0 * px0);
            double np01 = invLam * (P01 - k0 * px1);
            double np11 = invLam * (P11 - k1 * px1);
            if (!BigRabbitCodaPlannerService.IsFinite(np00) ||
                !BigRabbitCodaPlannerService.IsFinite(np01) ||
                !BigRabbitCodaPlannerService.IsFinite(np11) ||
                np00 <= 0.0 || np11 <= 0.0) {
                return BrStatus.ErrBadState;
            }
            if (np00 > 1e6) np00 = 1e6;
            if (np11 > 1e6) np11 = 1e6;

            AlphaMiss = newAlpha;
            BetaStep = newBeta;
            P00 = np00;
            P01 = np01;
            P11 = np11;
            Updates += 1UL;
            return BrStatus.Ok;
        }
    }

    internal sealed class CodaKvOffloadStore
    {
        ulong magic;
        bool initialized;
        CodaModelConfig cfg;
        byte[] hostSlab;
        CodaHostSlot[] slots;
        CodaPageEntry[] pages;
        CodaGdnStateEntry[] gdnStates;

        internal bool Initialized => initialized && magic == BigRabbitCodaPlannerService.CodaStoreMagic;
        internal CodaModelConfig Config => cfg;
        internal int HostSlabUsed { get; private set; }
        internal int SlotCount { get; private set; }
        internal int PageCount { get; private set; }
        internal int GdnStateCount { get; private set; }
        internal ulong NextGeneration { get; private set; }
        internal ulong TotalOffloadedPages { get; private set; }
        internal ulong TotalOffloadedSegments { get; private set; }
        internal ulong TotalH2dFetchedPages { get; private set; }
        internal ulong TotalH2dFetchedBytes { get; private set; }
        internal ulong TotalIntegrityFailures { get; private set; }
        internal ulong TotalAbaFailures { get; private set; }
        internal ulong TotalRollbacks { get; private set; }

        // Controlled test/inspection accessors mirroring raw slab/slot manipulation in C99 tests.
        internal byte[] HostSlabBuffer => hostSlab;
        internal CodaHostSlot GetHostSlot(int index) { return slots[index]; }
        internal CodaPageEntry GetPageEntry(int index) { return pages[index]; }

        internal CodaStatus Init(
            in CodaModelConfig modelCfg,
            int hostSlabBytes,
            int slotCap,
            int pageCap,
            int gdnStateCap)
        {
            if (BigRabbitCodaPlannerService.CodaElemSize(modelCfg.Dtype) == 0)
                return CodaStatus.ErrInvalidArg;
            if (modelCfg.NumLayers == 0u || modelCfg.GdnPerBlock == 0u || modelCfg.FaPerBlock == 0u)
                return CodaStatus.ErrInvalidHybridLayout;
            uint block;
            if (!BigRabbitCodaPlannerService.AddU32Checked(modelCfg.GdnPerBlock, modelCfg.FaPerBlock, out block))
                return CodaStatus.ErrOverflow;
            if ((modelCfg.NumLayers % block) != 0u)
                return CodaStatus.ErrInvalidHybridLayout;
            if (modelCfg.TokensPerPage == 0u || modelCfg.PagesPerDmaSeg == 0u ||
                modelCfg.NumKvHeads == 0u || modelCfg.HeadDim == 0u) {
                return CodaStatus.ErrInvalidArg;
            }
            if (hostSlabBytes < 0 || slotCap < 0 || pageCap <= 0 || gdnStateCap < 0)
                return CodaStatus.ErrInvalidArg;

            magic = BigRabbitCodaPlannerService.CodaStoreMagic;
            initialized = true;
            cfg = modelCfg;
            hostSlab = hostSlabBytes > 0 ? new byte[hostSlabBytes] : Array.Empty<byte>();
            slots = slotCap > 0 ? new CodaHostSlot[slotCap] : Array.Empty<CodaHostSlot>();
            pages = new CodaPageEntry[pageCap];
            gdnStates = gdnStateCap > 0 ? new CodaGdnStateEntry[gdnStateCap] : Array.Empty<CodaGdnStateEntry>();
            HostSlabUsed = 0;
            SlotCount = 0;
            PageCount = 0;
            GdnStateCount = 0;
            NextGeneration = 1UL;
            TotalOffloadedPages = 0UL;
            TotalOffloadedSegments = 0UL;
            TotalH2dFetchedPages = 0UL;
            TotalH2dFetchedBytes = 0UL;
            TotalIntegrityFailures = 0UL;
            TotalAbaFailures = 0UL;
            TotalRollbacks = 0UL;
            return CodaStatus.Ok;
        }

        CodaLayerKind LayerKindCfg(uint layerIdx)
        {
            uint block = cfg.GdnPerBlock + cfg.FaPerBlock;
            uint off = layerIdx % block;
            if (off < cfg.GdnPerBlock) return CodaLayerKind.Gdn;
            return cfg.UseSwaForFa ? CodaLayerKind.Swa : CodaLayerKind.FullAttn;
        }

        uint LayerSegmentIdx(uint layerIdx)
        {
            uint block = cfg.GdnPerBlock + cfg.FaPerBlock;
            return layerIdx / block;
        }

        int FindPageEntry(uint seqId, uint layerIdx, uint pageIdx)
        {
            for (int i = 0; i < PageCount; i++) {
                CodaPageEntry e = pages[i];
                if (e != null && e.Active && e.SeqId == seqId &&
                    e.LayerIdx == layerIdx && e.PageIdx == pageIdx) {
                    return i;
                }
            }
            return -1;
        }

        uint MaxPageIdx(uint seqId, uint layerIdx, out bool found)
        {
            uint mx = 0u;
            found = false;
            for (int i = 0; i < PageCount; i++) {
                CodaPageEntry e = pages[i];
                if (e != null && e.Active && e.SeqId == seqId && e.LayerIdx == layerIdx) {
                    if (!found || e.PageIdx > mx) {
                        found = true;
                        mx = e.PageIdx;
                    }
                }
            }
            return mx;
        }

        internal CodaStatus RegisterGdnState(
            uint seqId,
            uint layerIdx,
            byte[] stateBytesRef,
            int stateLength,
            out ulong outDigest)
        {
            outDigest = 0UL;
            if (!Initialized) return CodaStatus.ErrUninitialized;
            if (layerIdx >= cfg.NumLayers || stateBytesRef == null || stateLength <= 0 || stateLength > stateBytesRef.Length)
                return CodaStatus.ErrInvalidArg;
            if (LayerKindCfg(layerIdx) != CodaLayerKind.Gdn)
                return CodaStatus.ErrInvalidHybridLayout;
            if (GdnStateCount >= gdnStates.Length)
                return CodaStatus.ErrSlotTableFull;

            ulong digest = BigRabbitCodaPlannerService.Fnv1a64(stateBytesRef, 0, stateLength);
            gdnStates[GdnStateCount++] = new CodaGdnStateEntry {
                SeqId = seqId,
                LayerIdx = layerIdx,
                SegmentIdx = LayerSegmentIdx(layerIdx),
                Active = true,
                StateBytesRef = stateBytesRef,
                StateLength = stateLength,
                StateFnv1a = digest
            };
            outDigest = digest;
            return CodaStatus.Ok;
        }

        internal CodaStatus VerifyGdnStatesIntact()
        {
            if (!Initialized) return CodaStatus.ErrUninitialized;
            for (int i = 0; i < GdnStateCount; i++) {
                CodaGdnStateEntry g = gdnStates[i];
                if (g == null || !g.Active) continue;
                if (g.StateBytesRef == null || g.StateLength <= 0 || g.StateLength > g.StateBytesRef.Length)
                    return CodaStatus.ErrGdnStateCorrupted;
                if (BigRabbitCodaPlannerService.Fnv1a64(g.StateBytesRef, 0, g.StateLength) != g.StateFnv1a)
                    return CodaStatus.ErrGdnStateCorrupted;
            }
            return CodaStatus.Ok;
        }

        internal CodaStatus RegisterVramPage(
            uint seqId,
            uint layerIdx,
            uint pageIdx,
            uint tokenCount,
            byte[] vramK,
            byte[] vramV,
            bool pinnedInVram)
        {
            if (!Initialized) return CodaStatus.ErrUninitialized;
            if (layerIdx >= cfg.NumLayers || tokenCount == 0u || tokenCount > cfg.TokensPerPage ||
                vramK == null || vramV == null) {
                return CodaStatus.ErrInvalidArg;
            }
            CodaLayerKind kind = LayerKindCfg(layerIdx);
            if (kind == CodaLayerKind.Gdn) return CodaStatus.ErrGdnEvictForbidden;
            if (FindPageEntry(seqId, layerIdx, pageIdx) >= 0) return CodaStatus.ErrInvalidArg;
            if (PageCount >= pages.Length) return CodaStatus.ErrSlotTableFull;

            ulong half;
            CodaStatus st = BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, tokenCount, out half);
            if (st != CodaStatus.Ok) return st;
            if ((ulong)vramK.Length < half || (ulong)vramV.Length < half) return CodaStatus.ErrInvalidArg;

            uint elems = tokenCount * cfg.NumKvHeads * cfg.HeadDim;
            if (!BigRabbitCodaPlannerService.ValuesFinite(vramK, 0, elems, cfg.Dtype) ||
                !BigRabbitCodaPlannerService.ValuesFinite(vramV, 0, elems, cfg.Dtype)) {
                return CodaStatus.ErrNonFinite;
            }

            pages[PageCount++] = new CodaPageEntry {
                SeqId = seqId,
                LayerIdx = layerIdx,
                SegmentIdx = LayerSegmentIdx(layerIdx),
                DmaSegIdx = pageIdx / cfg.PagesPerDmaSeg,
                PageIdx = pageIdx,
                TokenCount = tokenCount,
                Generation = NextGeneration++,
                HostSlotIdx = BigRabbitCodaPlannerService.CodaInvalidSlot,
                VramK = vramK,
                VramV = vramV,
                Location = CodaPageLoc.Vram,
                PinnedInVram = pinnedInVram,
                LayerKind = kind,
                Active = true
            };
            return CodaStatus.Ok;
        }

        internal CodaStatus RegisterVramPageF32(
            uint seqId,
            uint layerIdx,
            uint pageIdx,
            uint tokenCount,
            float[] k,
            float[] v,
            bool pinnedInVram)
        {
            if (cfg.Dtype != CodaDtype.Fp32 || k == null || v == null) return CodaStatus.ErrInvalidArg;
            return RegisterVramPage(
                seqId, layerIdx, pageIdx, tokenCount,
                BigRabbitCodaPlannerService.FloatsToBytes(k),
                BigRabbitCodaPlannerService.FloatsToBytes(v),
                pinnedInVram);
        }

        internal CodaStatus RegisterVramPageF64(
            uint seqId,
            uint layerIdx,
            uint pageIdx,
            uint tokenCount,
            double[] k,
            double[] v,
            bool pinnedInVram)
        {
            if (cfg.Dtype != CodaDtype.Fp64 || k == null || v == null) return CodaStatus.ErrInvalidArg;
            return RegisterVramPage(
                seqId, layerIdx, pageIdx, tokenCount,
                BigRabbitCodaPlannerService.DoublesToBytes(k),
                BigRabbitCodaPlannerService.DoublesToBytes(v),
                pinnedInVram);
        }

        internal CodaStatus OffloadDmaSegment(
            uint seqId,
            uint layerIdx,
            uint pageStart,
            uint pageCount,
            bool evictFromVram,
            out CodaOffloadStats outStats)
        {
            outStats = default(CodaOffloadStats);
            if (!Initialized) return CodaStatus.ErrUninitialized;
            if (layerIdx >= cfg.NumLayers) return CodaStatus.ErrInvalidArg;

            CodaLayerKind kind = LayerKindCfg(layerIdx);
            if (kind == CodaLayerKind.Gdn) return CodaStatus.ErrGdnEvictForbidden;
            if (pageCount == 0u) return CodaStatus.ErrUnalignedGdnSegment;

            uint pageEnd;
            if (!BigRabbitCodaPlannerService.AddU32Checked(pageStart, pageCount, out pageEnd))
                return CodaStatus.ErrOverflow;
            if ((pageStart % cfg.PagesPerDmaSeg) != 0u || (pageCount % cfg.PagesPerDmaSeg) != 0u)
                return CodaStatus.ErrUnalignedGdnSegment;

            bool hasPages;
            uint maxPg = MaxPageIdx(seqId, layerIdx, out hasPages);
            if (!hasPages) return CodaStatus.ErrPageNotFound;

            // Phase 1: Validate every page before mutating slab/slot state.
            ulong neededBytes = 0UL;
            for (uint p = pageStart; p < pageEnd; p++) {
                int pidx = FindPageEntry(seqId, layerIdx, p);
                if (pidx < 0) return CodaStatus.ErrPageNotFound;
                CodaPageEntry e = pages[pidx];
                if (e.Location == CodaPageLoc.Host || e.VramK == null || e.VramV == null)
                    return CodaStatus.ErrPageNotFound;
                if (kind == CodaLayerKind.Swa && cfg.SwaWindowPages > 0u) {
                    uint distFromTail = maxPg - p;
                    if (distFromTail < cfg.SwaWindowPages) return CodaStatus.ErrSwaRingPinned;
                }
                if (evictFromVram && e.PinnedInVram) return CodaStatus.ErrSwaRingPinned;

                ulong pbytes;
                CodaStatus st = BigRabbitCodaPlannerService.PagePayloadBytes(in cfg, e.TokenCount, out pbytes);
                if (st != CodaStatus.Ok) return st;
                if (pbytes > uint.MaxValue) return CodaStatus.ErrOverflow;
                if (!BigRabbitCodaPlannerService.AddU64Checked(neededBytes, pbytes, out neededBytes))
                    return CodaStatus.ErrOverflow;
            }

            if (SlotCount > slots.Length || (ulong)pageCount > (ulong)(slots.Length - SlotCount))
                return CodaStatus.ErrSlotTableFull;
            if (HostSlabUsed > hostSlab.Length || neededBytes > (ulong)(hostSlab.Length - HostSlabUsed))
                return CodaStatus.ErrSlabFull;

            // Phase 2: Commit offloaded segment atomically.
            int writeOff = HostSlabUsed;
            uint evictedCnt = 0u;
            for (uint p = pageStart; p < pageEnd; p++) {
                int pidx = FindPageEntry(seqId, layerIdx, p);
                CodaPageEntry e = pages[pidx];
                int sidx = SlotCount++;

                ulong halfU;
                BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, e.TokenCount, out halfU);
                int half = (int)halfU;
                int full = half * 2;

                Buffer.BlockCopy(e.VramK, 0, hostSlab, writeOff, half);
                Buffer.BlockCopy(e.VramV, 0, hostSlab, writeOff + half, half);

                ulong gen = NextGeneration++;
                var s = new CodaHostSlot {
                    Magic = BigRabbitCodaPlannerService.CodaKvSlotMagic,
                    SeqId = seqId,
                    LayerIdx = layerIdx,
                    SegmentIdx = e.SegmentIdx,
                    PageIdx = p,
                    TokenCount = e.TokenCount,
                    NumKvHeads = cfg.NumKvHeads,
                    HeadDim = cfg.HeadDim,
                    PayloadBytes = (uint)full,
                    ExpectedPayloadBytes = (uint)full,
                    Generation = gen,
                    PayloadOffset = (ulong)writeOff,
                    Dtype = cfg.Dtype,
                    Active = true
                };
                s.Fnv1aDigest = BigRabbitCodaPlannerService.ComputeSlotDigest(s, hostSlab, writeOff, full);
                slots[sidx] = s;

                e.Generation = gen;
                e.HostSlotIdx = (ulong)sidx;
                if (evictFromVram) {
                    e.Location = CodaPageLoc.Host;
                    e.VramK = null;
                    e.VramV = null;
                    evictedCnt += 1u;
                } else {
                    e.Location = CodaPageLoc.Both;
                }
                writeOff += full;
                TotalOffloadedPages += 1UL;
            }

            HostSlabUsed = writeOff;
            TotalOffloadedSegments += 1UL;
            outStats = new CodaOffloadStats {
                SegmentIdx = LayerSegmentIdx(layerIdx),
                DmaSegStart = pageStart / cfg.PagesPerDmaSeg,
                PagesOffloaded = pageCount,
                PagesEvictedFromVram = evictedCnt,
                BytesWrittenToHost = neededBytes
            };
            return CodaStatus.Ok;
        }

        CodaStatus ValidateAndReadSlotRo(
            CodaPageEntry e,
            ulong wireBytesReceived,
            byte[] dstK,
            int dstKOff,
            byte[] dstV,
            int dstVOff,
            int dstHalfBytes,
            out ulong outBytesRead)
        {
            outBytesRead = 0UL;
            if (e.HostSlotIdx == BigRabbitCodaPlannerService.CodaInvalidSlot ||
                e.HostSlotIdx >= (ulong)SlotCount) {
                return CodaStatus.ErrPageNotOffloaded;
            }

            CodaHostSlot s = slots[(int)e.HostSlotIdx];
            ulong halfU;
            CodaStatus st = BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, e.TokenCount, out halfU);
            if (st != CodaStatus.Ok) return st;
            ulong expectedFull;
            if (!BigRabbitCodaPlannerService.MulU64Checked(halfU, 2UL, out expectedFull))
                return CodaStatus.ErrOverflow;
            if ((ulong)dstHalfBytes < halfU || dstK == null || dstV == null ||
                dstKOff < 0 || dstVOff < 0 ||
                dstKOff > dstK.Length - dstHalfBytes || dstVOff > dstV.Length - dstHalfBytes) {
                return CodaStatus.ErrScratchTooSmall;
            }
            if (s == null || !s.Active || s.Magic != BigRabbitCodaPlannerService.CodaKvSlotMagic)
                return CodaStatus.ErrIntegrityMismatch;

            if (s.SeqId != e.SeqId ||
                s.LayerIdx != e.LayerIdx ||
                s.SegmentIdx != e.SegmentIdx ||
                s.PageIdx != e.PageIdx ||
                s.Generation != e.Generation ||
                s.Dtype != cfg.Dtype ||
                s.NumKvHeads != cfg.NumKvHeads ||
                s.HeadDim != cfg.HeadDim ||
                s.TokenCount != e.TokenCount) {
                return CodaStatus.ErrAbaMismatch;
            }

            if ((ulong)s.ExpectedPayloadBytes != expectedFull ||
                (ulong)s.PayloadBytes != expectedFull ||
                wireBytesReceived < expectedFull) {
                return CodaStatus.ErrTruncatedPage;
            }

            ulong endOff;
            if (!BigRabbitCodaPlannerService.AddU64Checked(s.PayloadOffset, s.PayloadBytes, out endOff) ||
                endOff > (ulong)hostSlab.Length) {
                return CodaStatus.ErrTruncatedPage;
            }

            int payloadOff = (int)s.PayloadOffset;
            int fullLen = (int)expectedFull;
            int half = (int)halfU;
            ulong digest = BigRabbitCodaPlannerService.ComputeSlotDigest(s, hostSlab, payloadOff, fullLen);
            if (digest != s.Fnv1aDigest) return CodaStatus.ErrIntegrityMismatch;

            uint elems = e.TokenCount * cfg.NumKvHeads * cfg.HeadDim;
            if (!BigRabbitCodaPlannerService.ValuesFinite(hostSlab, payloadOff, elems, cfg.Dtype) ||
                !BigRabbitCodaPlannerService.ValuesFinite(hostSlab, payloadOff + half, elems, cfg.Dtype)) {
                return CodaStatus.ErrNonFinite;
            }

            Buffer.BlockCopy(hostSlab, payloadOff, dstK, dstKOff, half);
            Buffer.BlockCopy(hostSlab, payloadOff + half, dstV, dstVOff, half);
            outBytesRead = expectedFull;
            return CodaStatus.Ok;
        }

        CodaStatus ValidateAndReadSlot(
            CodaPageEntry e,
            ulong wireBytesReceived,
            byte[] dstK,
            int dstKOff,
            byte[] dstV,
            int dstVOff,
            int dstHalfBytes,
            out ulong outBytesRead)
        {
            CodaStatus st = ValidateAndReadSlotRo(e, wireBytesReceived, dstK, dstKOff, dstV, dstVOff, dstHalfBytes, out outBytesRead);
            if (st == CodaStatus.ErrAbaMismatch) {
                TotalAbaFailures += 1UL;
            } else if (st == CodaStatus.ErrIntegrityMismatch ||
                       st == CodaStatus.ErrTruncatedPage ||
                       st == CodaStatus.ErrNonFinite) {
                TotalIntegrityFailures += 1UL;
            }
            return st;
        }

        internal CodaStatus FetchPageVerified(
            uint seqId,
            uint layerIdx,
            uint pageIdx,
            ulong wireBytesReceived,
            byte[] dstK,
            byte[] dstV,
            out ulong outBytesRead)
        {
            outBytesRead = 0UL;
            if (!Initialized) return CodaStatus.ErrUninitialized;
            if (dstK == null || dstV == null) return CodaStatus.ErrInvalidArg;
            int pidx = FindPageEntry(seqId, layerIdx, pageIdx);
            if (pidx < 0) return CodaStatus.ErrPageNotFound;

            int dstHalf = Math.Min(dstK.Length, dstV.Length);
            CodaStatus st = ValidateAndReadSlot(pages[pidx], wireBytesReceived, dstK, 0, dstV, 0, dstHalf, out outBytesRead);
            if (st == CodaStatus.Ok) {
                TotalH2dFetchedPages += 1UL;
                TotalH2dFetchedBytes += outBytesRead;
            }
            return st;
        }

        internal CodaStatus SparseDraftSelectAndAttn(
            uint seqId,
            uint layerIdx,
            uint numPages,
            uint draftK,
            bool keepSinkPage0,
            bool keepRecentPage,
            byte[] queryBytes,
            uint[] outSelectedPages,
            byte[] outDraftAttnBytes,
            float[] scratchScoresF32,
            double[] scratchScoresF64,
            byte[] scratchKPage,
            byte[] scratchVPage,
            out CodaDraftStats outStats)
        {
            outStats = default(CodaDraftStats);
            if (!Initialized) return CodaStatus.ErrUninitialized;
            if (numPages == 0u || draftK == 0u || draftK > numPages ||
                queryBytes == null || outSelectedPages == null || outSelectedPages.Length < (int)draftK ||
                outDraftAttnBytes == null || scratchKPage == null || scratchVPage == null) {
                return CodaStatus.ErrInvalidArg;
            }

            ulong maxHalf;
            CodaStatus st = BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, cfg.TokensPerPage, out maxHalf);
            if (st != CodaStatus.Ok) return st;
            int scratchHalf = Math.Min(scratchKPage.Length, scratchVPage.Length);
            if ((ulong)scratchHalf < maxHalf) return CodaStatus.ErrScratchTooSmall;

            uint chosen = 0u;
            if (keepSinkPage0 && chosen < draftK) outSelectedPages[chosen++] = 0u;
            if (keepRecentPage && chosen < draftK && (numPages - 1u) != 0u) outSelectedPages[chosen++] = numPages - 1u;

            while (chosen < draftK) {
                bool found = false;
                double bestSc = -double.MaxValue;
                uint bestP = 0u;

                for (uint p = 0u; p < numPages; p++) {
                    bool already = false;
                    for (uint i = 0u; i < chosen; i++) {
                        if (outSelectedPages[i] == p) { already = true; break; }
                    }
                    if (already) continue;

                    int eidx = FindPageEntry(seqId, layerIdx, p);
                    if (eidx < 0) return CodaStatus.ErrPageNotFound;
                    CodaPageEntry e = pages[eidx];
                    byte[] kp;
                    if (e.Location == CodaPageLoc.Vram || e.Location == CodaPageLoc.Both) {
                        kp = e.VramK;
                    } else {
                        ulong rb;
                        st = ValidateAndReadSlotRo(e, ulong.MaxValue, scratchKPage, 0, scratchVPage, 0, scratchHalf, out rb);
                        if (st != CodaStatus.Ok) return st;
                        kp = scratchKPage;
                    }
                    double sc;
                    st = BigRabbitCodaPlannerService.ScorePageImportance(in cfg, kp, e.TokenCount, queryBytes, out sc);
                    if (st != CodaStatus.Ok) return st;
                    if (!found || sc > bestSc) {
                        found = true;
                        bestSc = sc;
                        bestP = p;
                    }
                }
                if (!found) return CodaStatus.ErrPageNotFound;
                outSelectedPages[chosen++] = bestP;
            }

            // Sort selected pages into canonical ascending page order.
            for (uint i = 0u; i < chosen; i++) {
                for (uint j = i + 1u; j < chosen; j++) {
                    if (outSelectedPages[j] < outSelectedPages[i]) {
                        uint tmp = outSelectedPages[i];
                        outSelectedPages[i] = outSelectedPages[j];
                        outSelectedPages[j] = tmp;
                    }
                }
            }

            uint vramHits = 0u, hostFetches = 0u;
            ulong bytesSaved = 0UL, bytesRead = 0UL;
            for (uint p = 0u; p < numPages; p++) {
                int eidx = FindPageEntry(seqId, layerIdx, p);
                if (eidx < 0) return CodaStatus.ErrPageNotFound;
                CodaPageEntry e = pages[eidx];
                ulong full;
                st = BigRabbitCodaPlannerService.PagePayloadBytes(in cfg, e.TokenCount, out full);
                if (st != CodaStatus.Ok) return st;

                bool isSel = false;
                for (uint i = 0u; i < chosen; i++) {
                    if (outSelectedPages[i] == p) { isSel = true; break; }
                }
                if (isSel) {
                    if (e.Location == CodaPageLoc.Vram || e.Location == CodaPageLoc.Both) vramHits += 1u;
                    else {
                        hostFetches += 1u;
                        bytesRead += full;
                    }
                } else {
                    bytesSaved += full;
                }
            }

            // Build contiguous selected K/V page arrays and run canonical attention on subset.
            var kPages = new byte[chosen][];
            var vPages = new byte[chosen][];
            var tokCounts = new uint[chosen];
            for (uint i = 0u; i < chosen; i++) {
                int eidx = FindPageEntry(seqId, layerIdx, outSelectedPages[i]);
                if (eidx < 0) return CodaStatus.ErrPageNotFound;
                CodaPageEntry e = pages[eidx];
                tokCounts[i] = e.TokenCount;
                if (e.Location == CodaPageLoc.Vram || e.Location == CodaPageLoc.Both) {
                    kPages[i] = e.VramK;
                    vPages[i] = e.VramV;
                } else {
                    ulong halfU;
                    BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, e.TokenCount, out halfU);
                    var kc = new byte[(int)halfU];
                    var vc = new byte[(int)halfU];
                    ulong rb;
                    st = ValidateAndReadSlotRo(e, ulong.MaxValue, kc, 0, vc, 0, (int)halfU, out rb);
                    if (st != CodaStatus.Ok) return st;
                    kPages[i] = kc;
                    vPages[i] = vc;
                }
            }

            st = BigRabbitCodaPlannerService.AttentionReference(
                in cfg, chosen, tokCounts, kPages, vPages, queryBytes, outDraftAttnBytes, scratchScoresF32, scratchScoresF64);
            if (st != CodaStatus.Ok) return st;

            outStats = new CodaDraftStats {
                TotalPages = numPages,
                DraftKPages = chosen,
                VramHitPages = vramHits,
                HostFetchPages = hostFetches,
                H2dBytesSaved = bytesSaved,
                H2dBytesRead = bytesRead
            };
            return CodaStatus.Ok;
        }

        internal CodaStatus FullVerifyAttention(
            uint seqId,
            uint layerIdx,
            uint numPages,
            byte[] queryBytes,
            CodaVerifyScratch scratch,
            byte[] outAttnBytes,
            out CodaVerifyStats outStats)
        {
            outStats = new CodaVerifyStats { TotalPages = numPages };
            if (!Initialized) return CodaStatus.ErrUninitialized;
            if (numPages == 0u || layerIdx >= cfg.NumLayers ||
                queryBytes == null || scratch == null || outAttnBytes == null) {
                return CodaStatus.ErrInvalidArg;
            }
            if (LayerKindCfg(layerIdx) == CodaLayerKind.Gdn) {
                TotalRollbacks += 1UL;
                outStats.RolledBack = true;
                outStats.FailReason = CodaStatus.ErrGdnEvictForbidden;
                return CodaStatus.ErrGdnEvictForbidden;
            }

            int es = BigRabbitCodaPlannerService.CodaElemSize(cfg.Dtype);
            ulong maxHalfU;
            CodaStatus st = BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, cfg.TokensPerPage, out maxHalfU);
            if (st != CodaStatus.Ok) return st;
            ulong tmpSz, outBytesU;
            if (!BigRabbitCodaPlannerService.MulU64Checked(cfg.NumKvHeads, cfg.HeadDim, out tmpSz) ||
                !BigRabbitCodaPlannerService.MulU64Checked(tmpSz, (ulong)es, out outBytesU)) {
                return CodaStatus.ErrOverflow;
            }
            ulong neededMergedBytes;
            if (!BigRabbitCodaPlannerService.MulU64Checked(numPages, (ulong)scratch.MaxPageHalfBytes, out neededMergedBytes))
                return CodaStatus.ErrOverflow;
            if (scratch.MergedKBuf == null || scratch.MergedVBuf == null || scratch.AttnStageBuf == null ||
                (ulong)scratch.MaxPageHalfBytes < maxHalfU ||
                (ulong)scratch.MergedKBuf.Length < neededMergedBytes ||
                (ulong)scratch.MergedVBuf.Length < neededMergedBytes ||
                (ulong)scratch.AttnStageBuf.Length < outBytesU ||
                (ulong)outAttnBytes.Length < outBytesU) {
                return CodaStatus.ErrScratchTooSmall;
            }

            // Step 1: Verify GDN recurrent states remain untouched on-device.
            st = VerifyGdnStatesIntact();
            if (st != CodaStatus.Ok) {
                TotalRollbacks += 1UL;
                outStats.GdnStatesIntact = false;
                outStats.RolledBack = true;
                outStats.FailReason = st;
                return st;
            }
            outStats.GdnStatesIntact = true;

            uint vramReused = 0u, hostFetched = 0u;
            ulong h2dBytes = 0UL;
            var tokCounts = new uint[numPages];

            // Step 2: Merge VRAM-resident pages + verified host-RAM offloaded pages in canonical order 0..numPages-1.
            for (uint p = 0u; p < numPages; p++) {
                int eidx = FindPageEntry(seqId, layerIdx, p);
                if (eidx < 0) {
                    st = CodaStatus.ErrPageNotFound;
                    return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, st);
                }
                CodaPageEntry e = pages[eidx];
                tokCounts[p] = e.TokenCount;
                int dstOff = (int)p * scratch.MaxPageHalfBytes;
                ulong halfU;
                st = BigRabbitCodaPlannerService.HalfPayloadBytes(in cfg, e.TokenCount, out halfU);
                if (st != CodaStatus.Ok)
                    return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, st);

                if (e.Location == CodaPageLoc.Vram || e.Location == CodaPageLoc.Both) {
                    uint elems = e.TokenCount * cfg.NumKvHeads * cfg.HeadDim;
                    if (e.VramK == null || e.VramV == null)
                        return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, CodaStatus.ErrPageNotFound);
                    if (!BigRabbitCodaPlannerService.ValuesFinite(e.VramK, 0, elems, cfg.Dtype) ||
                        !BigRabbitCodaPlannerService.ValuesFinite(e.VramV, 0, elems, cfg.Dtype)) {
                        return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, CodaStatus.ErrNonFinite);
                    }
                    Buffer.BlockCopy(e.VramK, 0, scratch.MergedKBuf, dstOff, (int)halfU);
                    Buffer.BlockCopy(e.VramV, 0, scratch.MergedVBuf, dstOff, (int)halfU);
                    vramReused += 1u;
                } else if (e.Location == CodaPageLoc.Host) {
                    ulong rb;
                    st = ValidateAndReadSlot(
                        e, ulong.MaxValue,
                        scratch.MergedKBuf, dstOff,
                        scratch.MergedVBuf, dstOff,
                        scratch.MaxPageHalfBytes,
                        out rb);
                    if (st != CodaStatus.Ok)
                        return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, st);
                    hostFetched += 1u;
                    h2dBytes += rb;
                } else {
                    return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, CodaStatus.ErrPageNotFound);
                }
            }

            // Step 3: Execute exact canonical page-ordered attention into staging buffer.
            st = BigRabbitCodaPlannerService.ComputeCanonicalAttnStrided(
                in cfg, numPages, tokCounts,
                scratch.MergedKBuf, scratch.MergedVBuf, scratch.MaxPageHalfBytes,
                queryBytes, scratch.AttnStageBuf, scratch.ScoreBufF32, scratch.ScoreBufF64);
            if (st != CodaStatus.Ok)
                return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, true, st);

            // Step 4: Re-verify GDN states before committing output.
            st = VerifyGdnStatesIntact();
            if (st != CodaStatus.Ok)
                return Rollback(ref outStats, vramReused, hostFetched, h2dBytes, false, st);

            // Step 5: Atomic commit to caller output buffer.
            Buffer.BlockCopy(scratch.AttnStageBuf, 0, outAttnBytes, 0, (int)outBytesU);
            TotalH2dFetchedPages += hostFetched;
            TotalH2dFetchedBytes += h2dBytes;
            outStats.VramReusedPages = vramReused;
            outStats.HostFetchedPages = hostFetched;
            outStats.HostVerifiedPages = hostFetched;
            outStats.H2dBytesTransferred = h2dBytes;
            outStats.GdnStatesIntact = true;
            outStats.RolledBack = false;
            outStats.FailReason = CodaStatus.Ok;
            return CodaStatus.Ok;
        }

        CodaStatus Rollback(
            ref CodaVerifyStats outStats,
            uint vramReused,
            uint hostFetched,
            ulong h2dBytes,
            bool gdnIntact,
            CodaStatus reason)
        {
            TotalRollbacks += 1UL;
            outStats.VramReusedPages = vramReused;
            outStats.HostFetchedPages = hostFetched;
            outStats.HostVerifiedPages = hostFetched;
            outStats.H2dBytesTransferred = h2dBytes;
            outStats.GdnStatesIntact = gdnIntact;
            outStats.RolledBack = true;
            outStats.FailReason = reason;
            return reason;
        }
    }

    internal static class BigRabbitCodaPlannerService
    {
        internal const uint InvalidIdx = uint.MaxValue;
        internal const ulong PoolMagic = 0x42525F564D4D3031UL;      // "BR_VMM01"
        internal const ulong CodaStoreMagic = 0x434F44415F535431UL; // "CODA_ST1"
        internal const ulong CodaKvSlotMagic = 0x434F44415F4B5631UL;// "CODA_KV1"
        internal const ulong CodaInvalidSlot = ulong.MaxValue;
        internal const byte PageFlagPinned = 0x01;
        internal const ulong DefaultKvVaBase = 0x0000100000000000UL;
        internal const ulong DefaultExpertVaBase = 0x0000200000000000UL;

        internal static bool IsFinite(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        internal static bool IsFinite(float x)
        {
            return !float.IsNaN(x) && !float.IsInfinity(x);
        }

        internal static bool IsPow2(uint x)
        {
            return x != 0u && (x & (x - 1u)) == 0u;
        }

        internal static bool AddU32Checked(uint a, uint b, out uint res)
        {
            res = 0u;
            if (a > uint.MaxValue - b) return false;
            res = a + b;
            return true;
        }

        internal static bool AddU64Checked(ulong a, ulong b, out ulong res)
        {
            res = 0UL;
            if (a > ulong.MaxValue - b) return false;
            res = a + b;
            return true;
        }

        internal static bool MulU64Checked(ulong a, ulong b, out ulong res)
        {
            res = 0UL;
            if (a != 0UL && b > ulong.MaxValue / a) return false;
            res = a * b;
            return true;
        }

        internal static ulong Fnv1a64Update(ulong h, byte[] data, int offset, int length)
        {
            if (data == null || length <= 0 || offset < 0 || offset > data.Length - length)
                return h;
            unchecked {
                int end = offset + length;
                for (int i = offset; i < end; i++) {
                    h ^= data[i];
                    h *= 0x100000001B3UL;
                }
            }
            return h;
        }

        internal static ulong Fnv1a64(byte[] data, int offset, int length)
        {
            return Fnv1a64Update(0xCBF29CE484222325UL, data, offset, length);
        }

        internal static ulong Fnv1a64(byte[] data)
        {
            if (data == null) return 0xCBF29CE484222325UL;
            return Fnv1a64(data, 0, data.Length);
        }

        internal static ulong HashU32Le(ulong h, uint v)
        {
            var b = new byte[4];
            b[0] = (byte)(v & 0xFFu);
            b[1] = (byte)((v >> 8) & 0xFFu);
            b[2] = (byte)((v >> 16) & 0xFFu);
            b[3] = (byte)((v >> 24) & 0xFFu);
            return Fnv1a64Update(h, b, 0, 4);
        }

        internal static ulong HashU64Le(ulong h, ulong v)
        {
            var b = new byte[8];
            b[0] = (byte)(v & 0xFFUL);
            b[1] = (byte)((v >> 8) & 0xFFUL);
            b[2] = (byte)((v >> 16) & 0xFFUL);
            b[3] = (byte)((v >> 24) & 0xFFUL);
            b[4] = (byte)((v >> 32) & 0xFFUL);
            b[5] = (byte)((v >> 40) & 0xFFUL);
            b[6] = (byte)((v >> 48) & 0xFFUL);
            b[7] = (byte)((v >> 56) & 0xFFUL);
            return Fnv1a64Update(h, b, 0, 8);
        }

        internal static ulong HashU8(ulong h, byte v)
        {
            unchecked {
                h ^= v;
                h *= 0x100000001B3UL;
            }
            return h;
        }

        internal static string StatusStr(BrStatus st)
        {
            switch (st) {
                case BrStatus.Ok: return "BR_OK";
                case BrStatus.ErrInvalidArg: return "BR_ERR_INVALID_ARG";
                case BrStatus.ErrUninitialized: return "BR_ERR_UNINITIALIZED";
                case BrStatus.ErrOverflow: return "BR_ERR_OVERFLOW";
                case BrStatus.ErrBudgetExceeded: return "BR_ERR_BUDGET_EXCEEDED";
                case BrStatus.ErrQuotaExceeded: return "BR_ERR_QUOTA_EXCEEDED";
                case BrStatus.ErrOom: return "BR_ERR_OOM";
                case BrStatus.ErrPinnedEviction: return "BR_ERR_PINNED_EVICTION";
                case BrStatus.ErrEvictionDisallowed: return "BR_ERR_EVICTION_DISALLOWED";
                case BrStatus.ErrVaOverlap: return "BR_ERR_VA_OVERLAP";
                case BrStatus.ErrRangeTableFull: return "BR_ERR_RANGE_TABLE_FULL";
                case BrStatus.ErrRangeNotFound: return "BR_ERR_RANGE_NOT_FOUND";
                case BrStatus.ErrAbaMismatch: return "BR_ERR_ABA_MISMATCH";
                case BrStatus.ErrDoubleFree: return "BR_ERR_DOUBLE_FREE";
                case BrStatus.ErrLeakDetected: return "BR_ERR_LEAK_DETECTED";
                case BrStatus.ErrInvariantBroken: return "BR_ERR_INVARIANT_BROKEN";
                case BrStatus.ErrBadState: return "BR_ERR_BAD_STATE";
                default: return "BR_ERR_UNKNOWN";
            }
        }

        internal static string StatusStr(CodaStatus st)
        {
            switch (st) {
                case CodaStatus.Ok: return "CODA_OK";
                case CodaStatus.ErrInvalidArg: return "CODA_ERR_INVALID_ARG";
                case CodaStatus.ErrUninitialized: return "CODA_ERR_UNINITIALIZED";
                case CodaStatus.ErrOverflow: return "CODA_ERR_OVERFLOW";
                case CodaStatus.ErrInvalidHybridLayout: return "CODA_ERR_INVALID_HYBRID_LAYOUT";
                case CodaStatus.ErrGdnEvictForbidden: return "CODA_ERR_GDN_EVICT_FORBIDDEN";
                case CodaStatus.ErrUnalignedGdnSegment: return "CODA_ERR_UNALIGNED_GDN_SEGMENT";
                case CodaStatus.ErrSwaRingPinned: return "CODA_ERR_SWA_RING_PINNED";
                case CodaStatus.ErrSlabFull: return "CODA_ERR_SLAB_FULL";
                case CodaStatus.ErrSlotTableFull: return "CODA_ERR_SLOT_TABLE_FULL";
                case CodaStatus.ErrPageNotFound: return "CODA_ERR_PAGE_NOT_FOUND";
                case CodaStatus.ErrPageNotOffloaded: return "CODA_ERR_PAGE_NOT_OFFLOADED";
                case CodaStatus.ErrTruncatedPage: return "CODA_ERR_TRUNCATED_PAGE";
                case CodaStatus.ErrIntegrityMismatch: return "CODA_ERR_INTEGRITY_MISMATCH";
                case CodaStatus.ErrAbaMismatch: return "CODA_ERR_ABA_MISMATCH";
                case CodaStatus.ErrScratchTooSmall: return "CODA_ERR_SCRATCH_TOO_SMALL";
                case CodaStatus.ErrNonFinite: return "CODA_ERR_NON_FINITE";
                case CodaStatus.ErrGdnStateCorrupted: return "CODA_ERR_GDN_STATE_CORRUPTED";
                default: return "CODA_ERR_UNKNOWN";
            }
        }

        // [MODEL_ASSUMPTION]: 4 MiB slab geometry & effective PCIe H2D bandwidth.
        // K2 RED headroom mapping: 640 MiB (<=16 GiB), 1536 MiB (>16 GiB).
        // bmg_g21 (B580/B50/B60) native silicon receipts remain N/A.
        internal static BrStatus GetGpuProfile(BrGpuSku sku, out BrGpuProfile outProfile)
        {
            const uint slabBytes = 4u * 1024u * 1024u;
            uint totalMib;
            uint headroomMib;
            double pcieGbps;
            string name;

            switch (sku) {
                case BrGpuSku.B580_12GiB:
                    name = "Arc B580 12 GiB [MODEL_ASSUMPTION geometry]";
                    totalMib = 12u * 1024u;
                    headroomMib = 640u;
                    pcieGbps = 24.0;
                    break;
                case BrGpuSku.B50_16GiB:
                    name = "Arc Pro B50 16 GiB [MODEL_ASSUMPTION geometry]";
                    totalMib = 16u * 1024u;
                    headroomMib = 640u;
                    pcieGbps = 24.0;
                    break;
                case BrGpuSku.B60_24GiB:
                    name = "Arc Pro B60 24 GiB [MODEL_ASSUMPTION geometry]";
                    totalMib = 24u * 1024u;
                    headroomMib = 1536u;
                    pcieGbps = 24.0;
                    break;
                case BrGpuSku.B70_32GiB:
                    name = "Arc B70 32 GiB (1x) [MODEL_ASSUMPTION geometry]";
                    totalMib = 32u * 1024u;
                    headroomMib = 1536u;
                    pcieGbps = 28.0;
                    break;
                default:
                    outProfile = default(BrGpuProfile);
                    return BrStatus.ErrInvalidArg;
            }

            outProfile = new BrGpuProfile {
                Sku = sku,
                Name = name,
                TotalVramMib = totalMib,
                K2RedHeadroomMib = headroomMib,
                PageBytes = slabBytes,
                RawPages = totalMib / 4u,
                UsablePages = (totalMib - headroomMib) / 4u,
                PcieH2dGbps = pcieGbps,
                ProvenanceTag = "[MODEL_ASSUMPTION]"
            };
            return BrStatus.Ok;
        }

        internal static BigRabbitMoEPlanResult PlanMoEBatch(
            BrGpuSku sku,
            uint ctxTokens,
            uint maxDemandBatch,
            BrMoeModelConfig? modelOverride = null,
            double initAlphaMiss = 1.4,
            double initBetaStep = 5.6,
            double lambdaForget = 0.95,
            double initCovDiag = 10.0)
        {
            BrGpuProfile profile;
            BrStatus pst = GetGpuProfile(sku, out profile);
            if (pst != BrStatus.Ok) {
                return new BigRabbitMoEPlanResult {
                    Succeeded = false,
                    Status = pst,
                    StatusText = StatusStr(pst),
                    CtxTokens = ctxTokens
                };
            }

            BrMoeModelConfig cfg = modelOverride.HasValue
                ? modelOverride.Value
                : new BrMoeModelConfig {
                    TotalPages = profile.UsablePages,
                    MinExpertPages = Math.Min(256u, profile.UsablePages / 4u),
                    TotalExpertPages = 4096u,
                    NumExperts = 128u,
                    ActiveExperts = 8u,
                    MaxBatch = 64u,
                    KvPagesPerToken = 0.015625
                };

            var policy = new BigRabbitMoePolicy();
            BrStatus ist = policy.Init(in cfg, initAlphaMiss, initBetaStep, lambdaForget, initCovDiag);
            if (ist != BrStatus.Ok) {
                return new BigRabbitMoEPlanResult {
                    Succeeded = false,
                    Status = ist,
                    StatusText = StatusStr(ist),
                    GpuProfile = profile,
                    ModelConfig = cfg,
                    CtxTokens = ctxTokens
                };
            }

            BrBatchRec rec;
            BrStatus rst = policy.OptimizeBatchSize(ctxTokens, maxDemandBatch, out rec);
            return new BigRabbitMoEPlanResult {
                Succeeded = rst == BrStatus.Ok,
                Status = rst,
                StatusText = StatusStr(rst),
                GpuProfile = profile,
                ModelConfig = cfg,
                Recommendation = rec,
                CtxTokens = ctxTokens,
                ProvenanceTag = "[MODEL_ASSUMPTION]",
                Note = "[MODEL_ASSUMPTION] Synthetic 2-parameter MoE batching simulator; bmg_g21 silicon receipts are N/A."
            };
        }

        // Canonical hybrid 3:1 layer classifier: [GDN, GDN, GDN, FA].
        internal static CodaLayerKind ClassifyLayer3To1(uint layerIdx)
        {
            return ((layerIdx % 4u) < 3u) ? CodaLayerKind.Gdn : CodaLayerKind.FullAttn;
        }

        internal static int CodaElemSize(CodaDtype dtype)
        {
            if (dtype == CodaDtype.Fp32) return 4;
            if (dtype == CodaDtype.Fp64) return 8;
            return 0;
        }

        internal static CodaStatus HalfPayloadBytes(in CodaModelConfig cfg, uint tokenCount, out ulong outHalf)
        {
            outHalf = 0UL;
            int es = CodaElemSize(cfg.Dtype);
            if (es == 0 || tokenCount == 0u) return CodaStatus.ErrInvalidArg;
            ulong a, b;
            if (!MulU64Checked(tokenCount, cfg.NumKvHeads, out a) ||
                !MulU64Checked(a, cfg.HeadDim, out b) ||
                !MulU64Checked(b, (ulong)es, out outHalf)) {
                return CodaStatus.ErrOverflow;
            }
            return CodaStatus.Ok;
        }

        internal static CodaStatus PagePayloadBytes(in CodaModelConfig cfg, uint tokenCount, out ulong outBytes)
        {
            outBytes = 0UL;
            ulong half;
            CodaStatus st = HalfPayloadBytes(in cfg, tokenCount, out half);
            if (st != CodaStatus.Ok) return st;
            if (!MulU64Checked(half, 2UL, out outBytes)) return CodaStatus.ErrOverflow;
            return CodaStatus.Ok;
        }

        internal static ulong ComputeSlotDigest(CodaHostSlot slot, byte[] payload, int payloadOffset, int payloadLen)
        {
            if (slot == null) return 0UL;
            ulong h = 0xCBF29CE484222325UL;
            h = HashU64Le(h, slot.Magic);
            h = HashU32Le(h, slot.SeqId);
            h = HashU32Le(h, slot.LayerIdx);
            h = HashU32Le(h, slot.SegmentIdx);
            h = HashU32Le(h, slot.PageIdx);
            h = HashU32Le(h, slot.TokenCount);
            h = HashU32Le(h, slot.NumKvHeads);
            h = HashU32Le(h, slot.HeadDim);
            h = HashU32Le(h, slot.PayloadBytes);
            h = HashU32Le(h, slot.ExpectedPayloadBytes);
            h = HashU64Le(h, slot.Generation);
            h = HashU64Le(h, slot.PayloadOffset);
            h = HashU8(h, (byte)slot.Dtype);
            h = HashU8(h, slot.Active ? (byte)1 : (byte)0);
            h = Fnv1a64Update(h, payload, payloadOffset, payloadLen);
            return h;
        }

        internal static byte[] FloatsToBytes(float[] src)
        {
            if (src == null) return null;
            var dst = new byte[src.Length * 4];
            Buffer.BlockCopy(src, 0, dst, 0, dst.Length);
            return dst;
        }

        internal static byte[] DoublesToBytes(double[] src)
        {
            if (src == null) return null;
            var dst = new byte[src.Length * 8];
            Buffer.BlockCopy(src, 0, dst, 0, dst.Length);
            return dst;
        }

        internal static float[] BytesToFloats(byte[] src)
        {
            if (src == null) return null;
            var dst = new float[src.Length / 4];
            Buffer.BlockCopy(src, 0, dst, 0, dst.Length * 4);
            return dst;
        }

        internal static double[] BytesToDoubles(byte[] src)
        {
            if (src == null) return null;
            var dst = new double[src.Length / 8];
            Buffer.BlockCopy(src, 0, dst, 0, dst.Length * 8);
            return dst;
        }

        internal static bool ValuesFinite(byte[] buf, int offset, uint elems, CodaDtype dtype)
        {
            if (buf == null || offset < 0) return false;
            if (dtype == CodaDtype.Fp32) {
                ulong need = (ulong)elems * 4UL;
                if (need > (ulong)(buf.Length - offset)) return false;
                for (uint i = 0u; i < elems; i++) {
                    float f = BitConverter.ToSingle(buf, offset + (int)(i * 4u));
                    if (!IsFinite(f)) return false;
                }
                return true;
            }
            if (dtype == CodaDtype.Fp64) {
                ulong need = (ulong)elems * 8UL;
                if (need > (ulong)(buf.Length - offset)) return false;
                for (uint i = 0u; i < elems; i++) {
                    double d = BitConverter.ToDouble(buf, offset + (int)(i * 8u));
                    if (!IsFinite(d)) return false;
                }
                return true;
            }
            return false;
        }

        internal static CodaStatus ScorePageImportance(
            in CodaModelConfig cfg,
            byte[] kPageBytes,
            uint tokenCount,
            byte[] queryBytes,
            out double outScore)
        {
            outScore = 0.0;
            uint H = cfg.NumKvHeads;
            uint D = cfg.HeadDim;
            double best = -double.MaxValue;
            double inv = 1.0 / Math.Sqrt(D);

            if (cfg.Dtype == CodaDtype.Fp32) {
                for (uint h = 0u; h < H; h++) {
                    for (uint t = 0u; t < tokenCount; t++) {
                        int kBase = (int)(((t * H) + h) * D) * 4;
                        int qBase = (int)(h * D) * 4;
                        double dot = 0.0;
                        for (uint d = 0u; d < D; d++) {
                            double qv = BitConverter.ToSingle(queryBytes, qBase + (int)(d * 4u));
                            double kv = BitConverter.ToSingle(kPageBytes, kBase + (int)(d * 4u));
                            dot += qv * kv;
                        }
                        dot *= inv;
                        if (!IsFinite(dot)) return CodaStatus.ErrNonFinite;
                        if (dot > best) best = dot;
                    }
                }
            } else if (cfg.Dtype == CodaDtype.Fp64) {
                for (uint h = 0u; h < H; h++) {
                    for (uint t = 0u; t < tokenCount; t++) {
                        int kBase = (int)(((t * H) + h) * D) * 8;
                        int qBase = (int)(h * D) * 8;
                        double dot = 0.0;
                        for (uint d = 0u; d < D; d++) {
                            double qv = BitConverter.ToDouble(queryBytes, qBase + (int)(d * 8u));
                            double kv = BitConverter.ToDouble(kPageBytes, kBase + (int)(d * 8u));
                            dot += qv * kv;
                        }
                        dot *= inv;
                        if (!IsFinite(dot)) return CodaStatus.ErrNonFinite;
                        if (dot > best) best = dot;
                    }
                }
            } else {
                return CodaStatus.ErrInvalidArg;
            }

            outScore = best;
            return CodaStatus.Ok;
        }

        internal static CodaStatus AttentionReference(
            in CodaModelConfig cfg,
            uint numPages,
            uint[] tokenCounts,
            byte[][] kPages,
            byte[][] vPages,
            byte[] queryBytes,
            byte[] outAttnBytes,
            float[] scratchScoresF32,
            double[] scratchScoresF64)
        {
            if (numPages == 0u || tokenCounts == null || kPages == null || vPages == null ||
                queryBytes == null || outAttnBytes == null ||
                tokenCounts.Length < (int)numPages || kPages.Length < (int)numPages || vPages.Length < (int)numPages) {
                return CodaStatus.ErrInvalidArg;
            }
            return ComputeCanonicalAttnImpl(
                in cfg, false, numPages, tokenCounts, kPages, vPages, null, null, 0,
                queryBytes, outAttnBytes, scratchScoresF32, scratchScoresF64);
        }

        internal static CodaStatus ComputeCanonicalAttnStrided(
            in CodaModelConfig cfg,
            uint numPages,
            uint[] tokenCounts,
            byte[] kBase,
            byte[] vBase,
            int pageStrideBytes,
            byte[] queryBytes,
            byte[] outAttnBytes,
            float[] scratchScoresF32,
            double[] scratchScoresF64)
        {
            return ComputeCanonicalAttnImpl(
                in cfg, true, numPages, tokenCounts, null, null, kBase, vBase, pageStrideBytes,
                queryBytes, outAttnBytes, scratchScoresF32, scratchScoresF64);
        }

        static CodaStatus ComputeCanonicalAttnImpl(
            in CodaModelConfig cfg,
            bool isStrided,
            uint numPages,
            uint[] tokenCounts,
            byte[][] kPages,
            byte[][] vPages,
            byte[] kBase,
            byte[] vBase,
            int pageStrideBytes,
            byte[] queryBytes,
            byte[] outAttnBytes,
            float[] scratchScoresF32,
            double[] scratchScoresF64)
        {
            uint H = cfg.NumKvHeads;
            uint D = cfg.HeadDim;
            ulong totalToksU = 0UL;
            for (uint p = 0u; p < numPages; p++) {
                uint tc = tokenCounts[p];
                if (tc == 0u) return CodaStatus.ErrPageNotFound;
                if (!AddU64Checked(totalToksU, tc, out totalToksU)) return CodaStatus.ErrOverflow;
            }
            if (totalToksU == 0UL) return CodaStatus.ErrInvalidArg;
            int totalToks = (int)totalToksU;

            if (cfg.Dtype == CodaDtype.Fp32) {
                if (scratchScoresF32 == null || scratchScoresF32.Length < totalToks)
                    return CodaStatus.ErrScratchTooSmall;
                if (!ValuesFinite(queryBytes, 0, H * D, cfg.Dtype))
                    return CodaStatus.ErrNonFinite;

                float invSqrtD = 1.0f / (float)Math.Sqrt((double)D);
                for (uint h = 0u; h < H; h++) {
                    int pos = 0;
                    float maxS = -float.MaxValue;
                    float denom = 0.0f;

                    for (uint p = 0u; p < numPages; p++) {
                        uint tc = tokenCounts[p];
                        byte[] kArr = isStrided ? kBase : kPages[p];
                        int kPageOff = isStrided ? (int)p * pageStrideBytes : 0;
                        for (uint t = 0u; t < tc; t++) {
                            int kOff = kPageOff + (int)(((t * H) + h) * D) * 4;
                            int qOff = (int)(h * D) * 4;
                            float dot = 0.0f;
                            for (uint d = 0u; d < D; d++) {
                                float qv = BitConverter.ToSingle(queryBytes, qOff + (int)(d * 4u));
                                float kv = BitConverter.ToSingle(kArr, kOff + (int)(d * 4u));
                                dot += qv * kv;
                            }
                            dot *= invSqrtD;
                            if (!IsFinite(dot)) return CodaStatus.ErrNonFinite;
                            scratchScoresF32[pos] = dot;
                            if (pos == 0 || dot > maxS) maxS = dot;
                            pos += 1;
                        }
                    }

                    for (pos = 0; pos < totalToks; pos++) {
                        float w = (float)Math.Exp((double)(scratchScoresF32[pos] - maxS));
                        if (!IsFinite(w)) return CodaStatus.ErrNonFinite;
                        scratchScoresF32[pos] = w;
                        denom += w;
                    }
                    if (!IsFinite(denom) || denom <= 0.0f) return CodaStatus.ErrNonFinite;

                    for (uint d = 0u; d < D; d++) {
                        float acc = 0.0f;
                        pos = 0;
                        for (uint p = 0u; p < numPages; p++) {
                            uint tc = tokenCounts[p];
                            byte[] vArr = isStrided ? vBase : vPages[p];
                            int vPageOff = isStrided ? (int)p * pageStrideBytes : 0;
                            for (uint t = 0u; t < tc; t++) {
                                int vOff = vPageOff + (int)((((t * H) + h) * D) + d) * 4;
                                float vv = BitConverter.ToSingle(vArr, vOff);
                                acc += (scratchScoresF32[pos] / denom) * vv;
                                pos += 1;
                            }
                        }
                        if (!IsFinite(acc)) return CodaStatus.ErrNonFinite;
                        Buffer.BlockCopy(BitConverter.GetBytes(acc), 0, outAttnBytes, (int)(((h * D) + d) * 4u), 4);
                    }
                }
                return CodaStatus.Ok;
            }

            if (cfg.Dtype == CodaDtype.Fp64) {
                if (scratchScoresF64 == null || scratchScoresF64.Length < totalToks)
                    return CodaStatus.ErrScratchTooSmall;
                if (!ValuesFinite(queryBytes, 0, H * D, cfg.Dtype))
                    return CodaStatus.ErrNonFinite;

                double invSqrtD = 1.0 / Math.Sqrt((double)D);
                for (uint h = 0u; h < H; h++) {
                    int pos = 0;
                    double maxS = -double.MaxValue;
                    double denom = 0.0;

                    for (uint p = 0u; p < numPages; p++) {
                        uint tc = tokenCounts[p];
                        byte[] kArr = isStrided ? kBase : kPages[p];
                        int kPageOff = isStrided ? (int)p * pageStrideBytes : 0;
                        for (uint t = 0u; t < tc; t++) {
                            int kOff = kPageOff + (int)(((t * H) + h) * D) * 8;
                            int qOff = (int)(h * D) * 8;
                            double dot = 0.0;
                            for (uint d = 0u; d < D; d++) {
                                double qv = BitConverter.ToDouble(queryBytes, qOff + (int)(d * 8u));
                                double kv = BitConverter.ToDouble(kArr, kOff + (int)(d * 8u));
                                dot += qv * kv;
                            }
                            dot *= invSqrtD;
                            if (!IsFinite(dot)) return CodaStatus.ErrNonFinite;
                            scratchScoresF64[pos] = dot;
                            if (pos == 0 || dot > maxS) maxS = dot;
                            pos += 1;
                        }
                    }

                    for (pos = 0; pos < totalToks; pos++) {
                        double w = Math.Exp(scratchScoresF64[pos] - maxS);
                        if (!IsFinite(w)) return CodaStatus.ErrNonFinite;
                        scratchScoresF64[pos] = w;
                        denom += w;
                    }
                    if (!IsFinite(denom) || denom <= 0.0) return CodaStatus.ErrNonFinite;

                    for (uint d = 0u; d < D; d++) {
                        double acc = 0.0;
                        pos = 0;
                        for (uint p = 0u; p < numPages; p++) {
                            uint tc = tokenCounts[p];
                            byte[] vArr = isStrided ? vBase : vPages[p];
                            int vPageOff = isStrided ? (int)p * pageStrideBytes : 0;
                            for (uint t = 0u; t < tc; t++) {
                                int vOff = vPageOff + (int)((((t * H) + h) * D) + d) * 8;
                                double vv = BitConverter.ToDouble(vArr, vOff);
                                acc += (scratchScoresF64[pos] / denom) * vv;
                                pos += 1;
                            }
                        }
                        if (!IsFinite(acc)) return CodaStatus.ErrNonFinite;
                        Buffer.BlockCopy(BitConverter.GetBytes(acc), 0, outAttnBytes, (int)(((h * D) + d) * 8u), 8);
                    }
                }
                return CodaStatus.Ok;
            }

            return CodaStatus.ErrInvalidArg;
        }

        // [MODEL_ASSUMPTION]: Pillars 2 & 3 analytical bandwidth/batch scheduler simulator.
        internal static CodaStatus SimulateCodaOffload(in CodaSimConfig cfg, out CodaSimResult outResult)
        {
            outResult = default(CodaSimResult);
            if (!IsFinite(cfg.KvTotalBytes) || cfg.KvTotalBytes <= 0.0 ||
                !IsFinite(cfg.SparseVramFrac) || cfg.SparseVramFrac < 0.0 || cfg.SparseVramFrac >= 1.0 ||
                !IsFinite(cfg.DraftAcceptTokens) || cfg.DraftAcceptTokens < 1.0 ||
                !IsFinite(cfg.PcieH2dGbps) || cfg.PcieH2dGbps <= 0.0 ||
                !IsFinite(cfg.DraftComputeMs) || cfg.DraftComputeMs < 0.0 ||
                !IsFinite(cfg.VerifyComputeMs) || cfg.VerifyComputeMs <= 0.0 ||
                !IsFinite(cfg.PipelineOverlapFrac) || cfg.PipelineOverlapFrac < 0.0 || cfg.PipelineOverlapFrac > 1.0 ||
                !IsFinite(cfg.H2dQueueUtil) || cfg.H2dQueueUtil < 0.0 || cfg.H2dQueueUtil > 1.0) {
                return CodaStatus.ErrInvalidArg;
            }

            double bwBytesPerMs = cfg.PcieH2dGbps * 1e6;
            double naiveH2dMs = cfg.KvTotalBytes / bwBytesPerMs;
            double missingFrac = 1.0 - cfg.SparseVramFrac;
            double codaH2dPerPass = cfg.KvTotalBytes * missingFrac;
            double codaH2dMsTotal = codaH2dPerPass / bwBytesPerMs;
            double exposedH2dMs = codaH2dMsTotal * (1.0 - cfg.PipelineOverlapFrac);
            double totalDraftMs = cfg.DraftComputeMs * cfg.DraftAcceptTokens;
            double codaPassMs = totalDraftMs + cfg.VerifyComputeMs + exposedH2dMs;

            double naiveBytesPerTok = cfg.KvTotalBytes;
            double codaBytesPerTok = codaH2dPerPass / cfg.DraftAcceptTokens;
            double naiveMsPerTok = cfg.VerifyComputeMs + naiveH2dMs;
            double codaMsPerTok = codaPassMs / cfg.DraftAcceptTokens;

            CodaSchedAction action;
            if (cfg.PendingVerifyReqs > 0u && cfg.PendingDraftReqs > 0u) {
                if (cfg.H2dQueueUtil >= 0.80) action = CodaSchedAction.DraftBatch;
                else if (cfg.PipelineOverlapFrac >= 0.25) action = CodaSchedAction.MixedPrefetch;
                else action = CodaSchedAction.VerifyBatch;
            } else if (cfg.PendingVerifyReqs > 0u) {
                action = CodaSchedAction.VerifyBatch;
            } else {
                action = CodaSchedAction.DraftBatch;
            }

            outResult = new CodaSimResult {
                NaiveH2dBytesPerTok = naiveBytesPerTok,
                CodaH2dBytesPerTok = codaBytesPerTok,
                H2dTrafficReductionX = naiveBytesPerTok / codaBytesPerTok,
                NaiveMsPerTok = naiveMsPerTok,
                CodaMsPerTok = codaMsPerTok,
                SimSpeedupX = naiveMsPerTok / codaMsPerTok,
                Action = action
            };
            return CodaStatus.Ok;
        }

        internal static CodaOffloadSimReport SimulateCodaOffloadReport(in CodaSimConfig cfg)
        {
            CodaSimResult result;
            CodaStatus st = SimulateCodaOffload(in cfg, out result);
            return new CodaOffloadSimReport {
                Succeeded = st == CodaStatus.Ok,
                Status = st,
                StatusText = StatusStr(st),
                Result = result,
                ProvenanceTag = "[MODEL_ASSUMPTION]",
                Note = "[MODEL_ASSUMPTION] Synthetic Coda PCIe H2D roofline simulator; NOT H100/GH200 paper figures or native Xe2 silicon receipts."
            };
        }
    }
}
