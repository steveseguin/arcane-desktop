// Pure C# 7.3 / .NET Framework 4.x port of loomkv_tilestream.{h,c} (MIT-0 reference oracle)
// Backlog K11: LoomKV TileStream & FragPack
//   1. Lossless BF16 byte-split + 2-level 3-bit SG16 register-swizzle codebook (NO SLM LUT)
//   2. Fail-closed 80-byte little-endian wire header (CRC-32C + FNV-1a64 + ABA) & atomic rollback
//   3. Deferred batched store length table + 4-buffer (ord=1 COPY / ord=0 CCS) load-ring machine
//   4. FragPack 128x128 tile coordinate/stride mapper for Intel Xe2 dpas.8x8
//
// Zero external dependencies, zero unsafe code, exact wire & bit-level parity with
// loomkv_tilestream.c. Note: compression ratios on synthetic distributions are
// [MODEL_ASSUMPTION]; native Xe2 silicon receipts remain separate.

using System;
using System.Collections.Generic;

namespace ArcaneDesktop
{
    internal enum LkvStatus
    {
        Ok = 0,
        ErrInvalidArg = -1,
        ErrOverflow = -2,
        ErrBufTooSmall = -3,
        ErrBadMagic = -4,
        ErrBadVersion = -5,
        ErrBadFlags = -6,
        ErrBadHeaderCrc = -7,
        ErrBadDigest = -8,
        ErrTruncated = -9,
        ErrTrailingBytes = -10,
        ErrShapeMismatch = -11,
        ErrTileIdMismatch = -12,
        ErrAbaMismatch = -13,
        ErrCodebookInvalid = -14,
        ErrCodebookMismatch = -15,
        ErrCorruptPad = -16,
        ErrCorruptStream = -17,
        ErrBounds = -18,
        ErrTableFull = -19,
        ErrNotFound = -20,
        ErrStallHazard = -21,
        ErrRingFull = -22,
        ErrRingEmpty = -23,
        ErrRingState = -24,
        ErrFenceOrder = -25
    }

    internal enum LkvLenState : byte
    {
        Empty = 0,
        Pending = 1,
        Committed = 2,
        Consumed = 3
    }

    internal enum LkvEngineOrd
    {
        Ccs = 0,
        Copy = 1
    }

    internal enum LkvRingSlotState : byte
    {
        Free = 0,
        CopyInFlight = 1,
        CopyReady = 2,
        CcsInFlight = 3,
        CcsReady = 4
    }

    internal enum LkvFragPackMode : uint
    {
        Row8x8 = 0,
        Vnni8x8 = 1,
        Row8x8Swz = 2
    }

    internal sealed class LkvCodebook
    {
        internal uint Version { get; set; }
        internal byte[] Sg16Lut { get; set; } = new byte[LoomKvTileStreamService.Sg16Lanes];
        internal ulong Digest64 { get; set; }

        internal LkvCodebook Clone()
        {
            var copy = new byte[LoomKvTileStreamService.Sg16Lanes];
            if (Sg16Lut != null) {
                int len = Math.Min(Sg16Lut.Length, copy.Length);
                Buffer.BlockCopy(Sg16Lut, 0, copy, 0, len);
            }
            return new LkvCodebook {
                Version = Version,
                Sg16Lut = copy,
                Digest64 = Digest64
            };
        }
    }

    internal struct LkvTsHeader
    {
        internal uint Magic { get; set; }
        internal ushort Version { get; set; }
        internal byte Flags { get; set; }
        internal byte CodecMode { get; set; }
        internal uint Rows { get; set; }
        internal uint Cols { get; set; }
        internal uint TileId { get; set; }
        internal uint Reserved0 { get; set; }
        internal ulong Generation { get; set; }
        internal uint RawBytes { get; set; }
        internal uint PackedBytes { get; set; }
        internal uint SecSymCount { get; set; }
        internal uint RawHiCount { get; set; }
        internal byte[] CbSg16 { get; set; }
        internal ulong PayloadDigest64 { get; set; }
        internal uint Reserved1 { get; set; }
        internal uint HeaderCrc32c { get; set; }
    }

    internal struct LkvTsTileDesc
    {
        internal uint Rows { get; set; }
        internal uint Cols { get; set; }
        internal uint TileId { get; set; }
        internal ulong Generation { get; set; }
    }

    internal sealed class LkvTsExpected
    {
        internal bool CheckShape { get; set; }
        internal bool CheckTileId { get; set; }
        internal bool CheckGeneration { get; set; }
        internal bool CheckCodebook { get; set; }
        internal uint Rows { get; set; }
        internal uint Cols { get; set; }
        internal uint TileId { get; set; }
        internal ulong Generation { get; set; }
        internal LkvCodebook Codebook { get; set; }
    }

    internal struct LkvTsEncodeStats
    {
        internal uint RawBytes { get; set; }
        internal uint PackedBytes { get; set; }
        internal uint PayloadBytes { get; set; }
        internal uint PriHits { get; set; }
        internal uint SecHits { get; set; }
        internal uint RawHiEscapes { get; set; }
        internal bool UsedRawFallback { get; set; }
    }

    internal struct LkvLenEntry
    {
        internal uint TileId { get; set; }
        internal ulong Generation { get; set; }
        internal uint RawBytes { get; set; }
        internal uint PackedBytes { get; set; }
        internal uint SecSymCount { get; set; }
        internal uint RawHiCount { get; set; }
        internal ulong StoreBatchId { get; set; }
        internal bool RawFallback { get; set; }
        internal LkvLenState State { get; set; }
    }

    internal sealed class LkvStoreLengthTable
    {
        internal LkvLenEntry[] Entries { get; set; } = new LkvLenEntry[LoomKvTileStreamService.LenTableCap];
        internal uint Count { get; set; }
        internal uint PendingCount { get; set; }
        internal uint CommittedCount { get; set; }
        internal ulong CurrentBatchId { get; set; }
        internal ulong BatchesFlushed { get; set; }
        internal ulong ReadbackFences { get; set; }
        internal ulong StallHazardsBlocked { get; set; }
        internal ulong TotalRawBytes { get; set; }
        internal ulong TotalPackedBytes { get; set; }

        internal LkvStoreLengthTable()
        {
            Init();
        }

        internal void Init()
        {
            if (Entries == null || Entries.Length != LoomKvTileStreamService.LenTableCap)
                Entries = new LkvLenEntry[LoomKvTileStreamService.LenTableCap];
            else
                Array.Clear(Entries, 0, Entries.Length);
            Count = 0u;
            PendingCount = 0u;
            CommittedCount = 0u;
            CurrentBatchId = 1UL;
            BatchesFlushed = 0UL;
            ReadbackFences = 0UL;
            StallHazardsBlocked = 0UL;
            TotalRawBytes = 0UL;
            TotalPackedBytes = 0UL;
        }

        internal LkvStatus RecordPending(
            uint tileId,
            ulong generation,
            uint rawBytes,
            uint packedBytes,
            uint secSymCount,
            uint rawHiCount,
            bool rawFallback,
            out uint slotOut)
        {
            slotOut = 0u;
            if (rawBytes == 0u || packedBytes < LoomKvTileStreamService.HeaderBytes ||
                (ulong)packedBytes > (ulong)rawBytes + (ulong)LoomKvTileStreamService.HeaderBytes) {
                return LkvStatus.ErrInvalidArg;
            }

            int freeSlot = LoomKvTileStreamService.LenTableCap;
            for (int i = 0; i < LoomKvTileStreamService.LenTableCap; i++) {
                LkvLenEntry e = Entries[i];
                if ((e.State == LkvLenState.Pending || e.State == LkvLenState.Committed) &&
                    e.TileId == tileId) {
                    return LkvStatus.ErrInvalidArg;
                }
                if (e.State == LkvLenState.Empty && freeSlot == LoomKvTileStreamService.LenTableCap) {
                    freeSlot = i;
                }
            }
            if (freeSlot == LoomKvTileStreamService.LenTableCap) {
                return LkvStatus.ErrTableFull;
            }

            Entries[freeSlot] = new LkvLenEntry {
                TileId = tileId,
                Generation = generation,
                RawBytes = rawBytes,
                PackedBytes = packedBytes,
                SecSymCount = secSymCount,
                RawHiCount = rawHiCount,
                StoreBatchId = CurrentBatchId,
                RawFallback = rawFallback,
                State = LkvLenState.Pending
            };

            Count += 1u;
            PendingCount += 1u;
            slotOut = (uint)freeSlot;
            return LkvStatus.Ok;
        }

        internal LkvStatus FlushBatch(out uint flushedCountOut)
        {
            uint flushed = 0u;
            for (int i = 0; i < LoomKvTileStreamService.LenTableCap; i++) {
                if (Entries[i].State == LkvLenState.Pending) {
                    Entries[i].State = LkvLenState.Committed;
                    PendingCount -= 1u;
                    CommittedCount += 1u;
                    TotalRawBytes += Entries[i].RawBytes;
                    TotalPackedBytes += Entries[i].PackedBytes;
                    flushed += 1u;
                }
            }
            if (flushed > 0u) {
                ReadbackFences += 1UL;
                BatchesFlushed += 1UL;
                CurrentBatchId += 1UL;
            }
            flushedCountOut = flushed;
            return LkvStatus.Ok;
        }

        int FindLive(uint tileId)
        {
            for (int i = 0; i < LoomKvTileStreamService.LenTableCap; i++) {
                LkvLenState st = Entries[i].State;
                if ((st == LkvLenState.Pending || st == LkvLenState.Committed) &&
                    Entries[i].TileId == tileId) {
                    return i;
                }
            }
            return -1;
        }

        internal LkvStatus QueryCommitted(uint tileId, ulong expectedGeneration, out LkvLenEntry entryOut)
        {
            entryOut = default(LkvLenEntry);
            int idx = FindLive(tileId);
            if (idx < 0) return LkvStatus.ErrNotFound;

            LkvLenEntry e = Entries[idx];
            if (e.Generation != expectedGeneration) return LkvStatus.ErrAbaMismatch;
            if (e.State == LkvLenState.Pending) {
                StallHazardsBlocked += 1UL;
                return LkvStatus.ErrStallHazard;
            }
            entryOut = e;
            return LkvStatus.Ok;
        }

        internal LkvStatus MarkConsumed(uint tileId, ulong expectedGeneration)
        {
            int idx = FindLive(tileId);
            if (idx < 0) return LkvStatus.ErrNotFound;

            if (Entries[idx].Generation != expectedGeneration) return LkvStatus.ErrAbaMismatch;
            if (Entries[idx].State == LkvLenState.Pending) {
                StallHazardsBlocked += 1UL;
                return LkvStatus.ErrStallHazard;
            }
            Entries[idx].State = LkvLenState.Consumed;
            CommittedCount -= 1u;
            return LkvStatus.Ok;
        }

        internal uint ReclaimConsumed()
        {
            uint reclaimed = 0u;
            for (int i = 0; i < LoomKvTileStreamService.LenTableCap; i++) {
                if (Entries[i].State == LkvLenState.Consumed) {
                    Entries[i] = default(LkvLenEntry);
                    Count -= 1u;
                    reclaimed += 1u;
                }
            }
            return reclaimed;
        }
    }

    internal struct LkvRingSlot
    {
        internal LkvRingSlotState State { get; set; }
        internal bool RawFallback { get; set; }
        internal ushort SlotId { get; set; }
        internal uint TileId { get; set; }
        internal ulong Generation { get; set; }
        internal uint RawBytes { get; set; }
        internal uint PackedBytes { get; set; }
        internal ulong CopyFence { get; set; }
        internal ulong CcsFence { get; set; }
    }

    internal sealed class LkvLoadRing
    {
        internal LkvRingSlot[] Slots { get; set; } = new LkvRingSlot[LoomKvTileStreamService.RingSlots];
        internal uint HeadCopy { get; set; }
        internal uint TailCopyFin { get; set; }
        internal uint HeadCcs { get; set; }
        internal uint TailCcsFin { get; set; }
        internal uint TailRetire { get; set; }
        internal uint ActiveCount { get; set; }
        internal ulong NextCopyFence { get; set; }
        internal ulong DoneCopyFence { get; set; }
        internal ulong NextCcsFence { get; set; }
        internal ulong DoneCcsFence { get; set; }
        internal ulong CopyEnqueues { get; set; }
        internal ulong CcsEnqueues { get; set; }
        internal ulong TilesRetired { get; set; }
        internal ulong OverlapTicks { get; set; }
        internal ulong StallHazardsBlocked { get; set; }
        internal ulong BlockingStalls { get; set; }

        internal LkvLoadRing()
        {
            Init();
        }

        internal void Init()
        {
            if (Slots == null || Slots.Length != LoomKvTileStreamService.RingSlots)
                Slots = new LkvRingSlot[LoomKvTileStreamService.RingSlots];
            else
                Array.Clear(Slots, 0, Slots.Length);
            for (int i = 0; i < LoomKvTileStreamService.RingSlots; i++) {
                Slots[i].SlotId = (ushort)i;
                Slots[i].State = LkvRingSlotState.Free;
            }
            HeadCopy = 0u;
            TailCopyFin = 0u;
            HeadCcs = 0u;
            TailCcsFin = 0u;
            TailRetire = 0u;
            ActiveCount = 0u;
            NextCopyFence = 1UL;
            DoneCopyFence = 0UL;
            NextCcsFence = 1UL;
            DoneCcsFence = 0UL;
            CopyEnqueues = 0UL;
            CcsEnqueues = 0UL;
            TilesRetired = 0UL;
            OverlapTicks = 0UL;
            StallHazardsBlocked = 0UL;
            BlockingStalls = 0UL;
        }

        internal LkvStatus EnqueueCopy(
            LkvStoreLengthTable tbl,
            uint tileId,
            ulong expectedGeneration,
            out uint slotOut,
            out ulong copyFenceOut)
        {
            slotOut = 0u;
            copyFenceOut = 0UL;
            if (tbl == null) return LkvStatus.ErrInvalidArg;
            if (ActiveCount >= LoomKvTileStreamService.RingSlots) return LkvStatus.ErrRingFull;

            uint idx = HeadCopy;
            if (idx >= LoomKvTileStreamService.RingSlots) return LkvStatus.ErrRingState;
            if (Slots[idx].State != LkvRingSlotState.Free) return LkvStatus.ErrRingFull;

            LkvLenEntry entry;
            LkvStatus rc = tbl.QueryCommitted(tileId, expectedGeneration, out entry);
            if (rc != LkvStatus.Ok) {
                if (rc == LkvStatus.ErrStallHazard) StallHazardsBlocked += 1UL;
                return rc;
            }
            rc = tbl.MarkConsumed(tileId, expectedGeneration);
            if (rc != LkvStatus.Ok) return rc;

            ulong fence = NextCopyFence;
            NextCopyFence += 1UL;

            Slots[idx] = new LkvRingSlot {
                State = LkvRingSlotState.CopyInFlight,
                RawFallback = entry.RawFallback,
                SlotId = (ushort)idx,
                TileId = entry.TileId,
                Generation = entry.Generation,
                RawBytes = entry.RawBytes,
                PackedBytes = entry.PackedBytes,
                CopyFence = fence,
                CcsFence = 0UL
            };

            HeadCopy = (idx + 1u) % LoomKvTileStreamService.RingSlots;
            ActiveCount += 1u;
            CopyEnqueues += 1UL;
            slotOut = idx;
            copyFenceOut = fence;
            return LkvStatus.Ok;
        }

        internal LkvStatus CompleteCopy(ulong copyFence)
        {
            if (copyFence == 0UL) return LkvStatus.ErrInvalidArg;
            if (TailCopyFin >= LoomKvTileStreamService.RingSlots) return LkvStatus.ErrRingState;
            if (Slots[TailCopyFin].State != LkvRingSlotState.CopyInFlight) return LkvStatus.ErrRingState;
            if (Slots[TailCopyFin].CopyFence != copyFence || copyFence != DoneCopyFence + 1UL)
                return LkvStatus.ErrFenceOrder;

            Slots[TailCopyFin].State = LkvRingSlotState.CopyReady;
            DoneCopyFence = copyFence;
            TailCopyFin = (TailCopyFin + 1u) % LoomKvTileStreamService.RingSlots;
            return LkvStatus.Ok;
        }

        internal LkvStatus EnqueueCcs(out uint slotOut, out ulong ccsFenceOut)
        {
            slotOut = 0u;
            ccsFenceOut = 0UL;
            uint idx = HeadCcs;
            if (idx >= LoomKvTileStreamService.RingSlots) return LkvStatus.ErrRingState;
            if (Slots[idx].State != LkvRingSlotState.CopyReady) return LkvStatus.ErrRingState;

            ulong fence = NextCcsFence;
            NextCcsFence += 1UL;

            Slots[idx].State = LkvRingSlotState.CcsInFlight;
            Slots[idx].CcsFence = fence;

            HeadCcs = (idx + 1u) % LoomKvTileStreamService.RingSlots;
            CcsEnqueues += 1UL;
            slotOut = idx;
            ccsFenceOut = fence;
            return LkvStatus.Ok;
        }

        internal LkvStatus CompleteCcs(ulong ccsFence)
        {
            if (ccsFence == 0UL) return LkvStatus.ErrInvalidArg;
            if (TailCcsFin >= LoomKvTileStreamService.RingSlots) return LkvStatus.ErrRingState;
            if (Slots[TailCcsFin].State != LkvRingSlotState.CcsInFlight) return LkvStatus.ErrRingState;
            if (Slots[TailCcsFin].CcsFence != ccsFence || ccsFence != DoneCcsFence + 1UL)
                return LkvStatus.ErrFenceOrder;

            Slots[TailCcsFin].State = LkvRingSlotState.CcsReady;
            DoneCcsFence = ccsFence;
            TailCcsFin = (TailCcsFin + 1u) % LoomKvTileStreamService.RingSlots;
            return LkvStatus.Ok;
        }

        internal LkvStatus Retire(out uint tileIdOut, out ulong generationOut)
        {
            tileIdOut = 0u;
            generationOut = 0UL;
            if (ActiveCount == 0u) return LkvStatus.ErrRingEmpty;
            if (TailRetire >= LoomKvTileStreamService.RingSlots) return LkvStatus.ErrRingState;
            if (Slots[TailRetire].State != LkvRingSlotState.CcsReady) return LkvStatus.ErrRingState;

            tileIdOut = Slots[TailRetire].TileId;
            generationOut = Slots[TailRetire].Generation;
            ushort savedId = Slots[TailRetire].SlotId;
            Slots[TailRetire] = new LkvRingSlot {
                SlotId = savedId,
                State = LkvRingSlotState.Free
            };

            TailRetire = (TailRetire + 1u) % LoomKvTileStreamService.RingSlots;
            ActiveCount -= 1u;
            TilesRetired += 1UL;
            return LkvStatus.Ok;
        }

        internal void SampleOverlap()
        {
            bool hasCopy = false;
            bool hasCcs = false;
            for (int i = 0; i < LoomKvTileStreamService.RingSlots; i++) {
                if (Slots[i].State == LkvRingSlotState.CopyInFlight) hasCopy = true;
                else if (Slots[i].State == LkvRingSlotState.CcsInFlight) hasCcs = true;
            }
            if (hasCopy && hasCcs) OverlapTicks += 1UL;
        }

        internal bool IsDrained()
        {
            if (ActiveCount != 0u) return false;
            if (DoneCopyFence + 1UL != NextCopyFence || DoneCcsFence + 1UL != NextCcsFence) return false;
            for (int i = 0; i < LoomKvTileStreamService.RingSlots; i++) {
                if (Slots[i].State != LkvRingSlotState.Free) return false;
            }
            return true;
        }

        internal LkvStatus Audit()
        {
            const uint ringSlots = LoomKvTileStreamService.RingSlots;
            if (Slots == null || Slots.Length != (int)ringSlots) return LkvStatus.ErrRingState;
            if (ActiveCount > ringSlots ||
                HeadCopy >= ringSlots ||
                TailCopyFin >= ringSlots ||
                HeadCcs >= ringSlots ||
                TailCcsFin >= ringSlots ||
                TailRetire >= ringSlots) {
                return LkvStatus.ErrRingState;
            }
            if (DoneCopyFence >= NextCopyFence || DoneCcsFence >= NextCcsFence)
                return LkvStatus.ErrFenceOrder;

            uint nCcsReady = 0u, nCcsFlight = 0u, nCopyReady = 0u, nCopyFlight = 0u, nFree = 0u;
            for (uint k = 0u; k < ringSlots; k++) {
                if (Slots[k].SlotId != (ushort)k) return LkvStatus.ErrRingState;
                switch (Slots[k].State) {
                    case LkvRingSlotState.Free: nFree += 1u; break;
                    case LkvRingSlotState.CopyInFlight: nCopyFlight += 1u; break;
                    case LkvRingSlotState.CopyReady: nCopyReady += 1u; break;
                    case LkvRingSlotState.CcsInFlight: nCcsFlight += 1u; break;
                    case LkvRingSlotState.CcsReady: nCcsReady += 1u; break;
                    default: return LkvStatus.ErrRingState;
                }
            }
            if (nFree + ActiveCount != ringSlots) return LkvStatus.ErrRingState;

            for (uint k = 0u; k < ringSlots; k++) {
                uint idx = (TailRetire + k) % ringSlots;
                LkvRingSlotState expected;
                if (k < nCcsReady) expected = LkvRingSlotState.CcsReady;
                else if (k < nCcsReady + nCcsFlight) expected = LkvRingSlotState.CcsInFlight;
                else if (k < nCcsReady + nCcsFlight + nCopyReady) expected = LkvRingSlotState.CopyReady;
                else if (k < ActiveCount) expected = LkvRingSlotState.CopyInFlight;
                else expected = LkvRingSlotState.Free;
                if (Slots[idx].State != expected) return LkvStatus.ErrRingState;
            }

            if (TailCcsFin != (TailRetire + nCcsReady) % ringSlots) return LkvStatus.ErrRingState;
            if (HeadCcs != (TailCcsFin + nCcsFlight) % ringSlots) return LkvStatus.ErrRingState;
            if (TailCopyFin != (HeadCcs + nCopyReady) % ringSlots) return LkvStatus.ErrRingState;
            if (HeadCopy != (TailCopyFin + nCopyFlight) % ringSlots) return LkvStatus.ErrRingState;
            return LkvStatus.Ok;
        }
    }

    internal struct LkvFragPackMeta
    {
        internal uint Rows { get; set; }
        internal uint Cols { get; set; }
        internal uint BlockRows { get; set; }
        internal uint BlockCols { get; set; }
        internal uint BlocksPerRow { get; set; }
        internal uint BlocksPerCol { get; set; }
        internal uint BlockElems { get; set; }
        internal uint TotalElems { get; set; }
        internal uint BlockStrideElems { get; set; }
        internal uint RowBlkStrideElems { get; set; }
        internal uint ElemBytes { get; set; }
        internal uint TileBytes { get; set; }
        internal LkvFragPackMode Mode { get; set; }
    }

    internal struct LkvFragPackCoord
    {
        internal uint LinearIdx { get; set; }
        internal uint ByteOffset { get; set; }
        internal uint BlockRow { get; set; }
        internal uint BlockCol { get; set; }
        internal uint PhysBlockCol { get; set; }
        internal uint BlockId { get; set; }
        internal uint LocalRow { get; set; }
        internal uint LocalCol { get; set; }
        internal uint VnniPairIdx { get; set; }
        internal uint VnniHalf { get; set; }
    }

    internal sealed class LoomKvEncodeResult
    {
        internal bool Succeeded { get; set; }
        internal LkvStatus Status { get; set; }
        internal string StatusText { get; set; } = "";
        internal byte[] WireBytes { get; set; } = Array.Empty<byte>();
        internal LkvTsEncodeStats Stats { get; set; }
        internal LkvCodebook Codebook { get; set; }

        internal object ToPublicJsonObject()
        {
            double wireRatio = Stats.RawBytes > 0u ? (double)Stats.PackedBytes / Stats.RawBytes : 0.0;
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["status"] = StatusText,
                ["raw_bytes"] = Stats.RawBytes,
                ["packed_bytes"] = Stats.PackedBytes,
                ["payload_bytes"] = Stats.PayloadBytes,
                ["wire_ratio"] = wireRatio,
                ["pri_hits"] = Stats.PriHits,
                ["sec_hits"] = Stats.SecHits,
                ["raw_hi_escapes"] = Stats.RawHiEscapes,
                ["used_raw_fallback"] = Stats.UsedRawFallback
            };
        }
    }

    internal sealed class LoomKvDecodeResult
    {
        internal bool Succeeded { get; set; }
        internal LkvStatus Status { get; set; }
        internal string StatusText { get; set; } = "";
        internal ushort[] Bf16Data { get; set; } = Array.Empty<ushort>();
        internal LkvTsHeader Header { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["status"] = StatusText,
                ["rows"] = Header.Rows,
                ["cols"] = Header.Cols,
                ["tile_id"] = Header.TileId,
                ["generation"] = Header.Generation,
                ["codec_mode"] = Header.CodecMode,
                ["raw_bytes"] = Header.RawBytes,
                ["packed_bytes"] = Header.PackedBytes,
                ["elem_count"] = Bf16Data != null ? Bf16Data.Length : 0
            };
        }
    }

    internal sealed class LoomKvCompressionEstimate
    {
        internal bool Succeeded { get; set; }
        internal LkvStatus Status { get; set; }
        internal string StatusText { get; set; } = "";
        internal uint Rows { get; set; }
        internal uint Cols { get; set; }
        internal uint RawBytes { get; set; }
        internal uint PackedBytes { get; set; }
        internal uint PayloadBytes { get; set; }
        internal double WireRatio { get; set; }
        internal double PayloadRatio { get; set; }
        internal double TheoreticalPayloadFloor { get; set; }
        internal uint PriHits { get; set; }
        internal uint SecHits { get; set; }
        internal uint RawHiEscapes { get; set; }
        internal bool UsedRawFallback { get; set; }
        internal string ProvenanceTag { get; set; } = "[MODEL_ASSUMPTION]";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["status"] = StatusText,
                ["rows"] = Rows,
                ["cols"] = Cols,
                ["raw_bytes"] = RawBytes,
                ["packed_bytes"] = PackedBytes,
                ["payload_bytes"] = PayloadBytes,
                ["wire_ratio"] = WireRatio,
                ["payload_ratio"] = PayloadRatio,
                ["theoretical_payload_floor"] = TheoreticalPayloadFloor,
                ["pri_hits"] = PriHits,
                ["sec_hits"] = SecHits,
                ["raw_hi_escapes"] = RawHiEscapes,
                ["used_raw_fallback"] = UsedRawFallback,
                ["provenance_tag"] = ProvenanceTag
            };
        }
    }

    internal static class LoomKvTileStreamService
    {
        internal const uint Magic = 0x53544B4Cu; // "LKTS" little-endian
        internal const ushort Version = 1;
        internal const uint CodebookVersion = 1u;

        internal const int HeaderBytes = 80;
        internal const int Sg16Lanes = 16;
        internal const int PriSymbols = 7;
        internal const int SecSymbols = 7;
        internal const uint EscCode = 7u;
        internal const uint CodeBits = 3u;

        internal const byte FlagRawFallback = 0x01;
        internal const byte FlagKnownMask = 0x01;

        internal const byte ModeRawBf16 = 0;
        internal const byte ModeByteSplit3Bit = 1;

        internal const uint MaxTileElems = 1048576u;

        internal const uint FragPackDim = 128u;
        internal const uint FragPackElems = FragPackDim * FragPackDim; // 16384
        internal const uint FragPackRawBytes = FragPackElems * 2u;     // 32768
        internal const uint FragPackBlkDim = 8u;
        internal const uint FragPackBlkElems = FragPackBlkDim * FragPackBlkDim; // 64
        internal const uint FragPackBlocksAxis = FragPackDim / FragPackBlkDim;  // 16
        internal const uint FragPackTotalBlocks = FragPackBlocksAxis * FragPackBlocksAxis; // 256

        internal const int LenTableCap = 64;
        internal const int RingSlots = 4;

        internal const double TheoreticalPayloadFloor = 11.0 / 16.0;

        static readonly uint[] Crc32cNibbleTable = {
            0x00000000u, 0x105EC76Fu, 0x20BD8EDEu, 0x30E349B1u,
            0x417B1DBCu, 0x5125DAD3u, 0x61C69362u, 0x7198540Du,
            0x82F63B78u, 0x92A8FC17u, 0xA24BB5A6u, 0xB21572C9u,
            0xC38D26C4u, 0xD3D3E1ABu, 0xE330A81Au, 0xF36E6F75u
        };

        internal static string StatusStr(LkvStatus status)
        {
            switch (status) {
                case LkvStatus.Ok: return "LKV_OK";
                case LkvStatus.ErrInvalidArg: return "LKV_ERR_INVALID_ARG";
                case LkvStatus.ErrOverflow: return "LKV_ERR_OVERFLOW";
                case LkvStatus.ErrBufTooSmall: return "LKV_ERR_BUF_TOO_SMALL";
                case LkvStatus.ErrBadMagic: return "LKV_ERR_BAD_MAGIC";
                case LkvStatus.ErrBadVersion: return "LKV_ERR_BAD_VERSION";
                case LkvStatus.ErrBadFlags: return "LKV_ERR_BAD_FLAGS";
                case LkvStatus.ErrBadHeaderCrc: return "LKV_ERR_BAD_HEADER_CRC";
                case LkvStatus.ErrBadDigest: return "LKV_ERR_BAD_DIGEST";
                case LkvStatus.ErrTruncated: return "LKV_ERR_TRUNCATED";
                case LkvStatus.ErrTrailingBytes: return "LKV_ERR_TRAILING_BYTES";
                case LkvStatus.ErrShapeMismatch: return "LKV_ERR_SHAPE_MISMATCH";
                case LkvStatus.ErrTileIdMismatch: return "LKV_ERR_TILE_ID_MISMATCH";
                case LkvStatus.ErrAbaMismatch: return "LKV_ERR_ABA_MISMATCH";
                case LkvStatus.ErrCodebookInvalid: return "LKV_ERR_CODEBOOK_INVALID";
                case LkvStatus.ErrCodebookMismatch: return "LKV_ERR_CODEBOOK_MISMATCH";
                case LkvStatus.ErrCorruptPad: return "LKV_ERR_CORRUPT_PAD";
                case LkvStatus.ErrCorruptStream: return "LKV_ERR_CORRUPT_STREAM";
                case LkvStatus.ErrBounds: return "LKV_ERR_BOUNDS";
                case LkvStatus.ErrTableFull: return "LKV_ERR_TABLE_FULL";
                case LkvStatus.ErrNotFound: return "LKV_ERR_NOT_FOUND";
                case LkvStatus.ErrStallHazard: return "LKV_ERR_STALL_HAZARD";
                case LkvStatus.ErrRingFull: return "LKV_ERR_RING_FULL";
                case LkvStatus.ErrRingEmpty: return "LKV_ERR_RING_EMPTY";
                case LkvStatus.ErrRingState: return "LKV_ERR_RING_STATE";
                case LkvStatus.ErrFenceOrder: return "LKV_ERR_FENCE_ORDER";
                default: return "LKV_ERR_UNKNOWN";
            }
        }

        // Explicit little-endian helpers (zero unaligned casts).
        static ushort RdU16Le(byte[] p, int off)
        {
            return (ushort)(p[off] | (p[off + 1] << 8));
        }

        static uint RdU32Le(byte[] p, int off)
        {
            return (uint)p[off] |
                   ((uint)p[off + 1] << 8) |
                   ((uint)p[off + 2] << 16) |
                   ((uint)p[off + 3] << 24);
        }

        static ulong RdU64Le(byte[] p, int off)
        {
            return (ulong)RdU32Le(p, off) | ((ulong)RdU32Le(p, off + 4) << 32);
        }

        static void WrU16Le(byte[] p, int off, ushort v)
        {
            p[off] = (byte)(v & 0xFFu);
            p[off + 1] = (byte)((v >> 8) & 0xFFu);
        }

        static void WrU32Le(byte[] p, int off, uint v)
        {
            p[off] = (byte)(v & 0xFFu);
            p[off + 1] = (byte)((v >> 8) & 0xFFu);
            p[off + 2] = (byte)((v >> 16) & 0xFFu);
            p[off + 3] = (byte)((v >> 24) & 0xFFu);
        }

        static void WrU64Le(byte[] p, int off, ulong v)
        {
            WrU32Le(p, off, (uint)(v & 0xFFFFFFFFUL));
            WrU32Le(p, off + 4, (uint)(v >> 32));
        }

        static ulong Align4U64(ulong n)
        {
            return (n + 3UL) & ~3UL;
        }

        static ulong Bits3BytesU64(uint symCount)
        {
            return (((ulong)symCount * 3UL) + 7UL) >> 3;
        }

        static LkvStatus ShapeToElems(uint rows, uint cols, out uint elemsOut)
        {
            elemsOut = 0u;
            if (rows == 0u || cols == 0u) return LkvStatus.ErrInvalidArg;
            if (rows > (MaxTileElems / cols)) return LkvStatus.ErrOverflow;
            elemsOut = rows * cols;
            return LkvStatus.Ok;
        }

        static LkvStatus CompressedPayloadLen(
            uint elems,
            uint secSymCount,
            uint rawHiCount,
            out ulong loOff,
            out ulong priOff,
            out ulong secOff,
            out ulong rawOff,
            out ulong totalLen)
        {
            loOff = 0UL;
            priOff = 0UL;
            secOff = 0UL;
            rawOff = 0UL;
            totalLen = 0UL;

            if (secSymCount > elems || rawHiCount > secSymCount)
                return LkvStatus.ErrCorruptStream;

            ulong loBytes = Align4U64(elems);
            ulong priBytes = Align4U64(Bits3BytesU64(elems));
            ulong secBytes = Align4U64(Bits3BytesU64(secSymCount));
            ulong rawHiBytes = Align4U64(rawHiCount);

            ulong off = 0UL;
            loOff = off;
            off += loBytes;
            priOff = off;
            off += priBytes;
            secOff = off;
            off += secBytes;
            rawOff = off;
            off += rawHiBytes;

            if (off > (ulong)(uint.MaxValue - (uint)HeaderBytes))
                return LkvStatus.ErrOverflow;

            totalLen = off;
            return LkvStatus.Ok;
        }

        static void PackU3(byte[] dst, int baseOff, uint symIdx, uint sym)
        {
            ulong totalBits = (ulong)symIdx * 3UL;
            int byteOff = baseOff + (int)(totalBits >> 3);
            int bitOff = (int)(totalBits & 7UL);
            uint v = sym & 0x7u;

            dst[byteOff] = (byte)(dst[byteOff] | (byte)((v << bitOff) & 0xFFu));
            if (bitOff > 5) {
                dst[byteOff + 1] = (byte)(dst[byteOff + 1] | (byte)(v >> (8 - bitOff)));
            }
        }

        static uint UnpackU3(byte[] src, int baseOff, uint symIdx)
        {
            ulong totalBits = (ulong)symIdx * 3UL;
            int byteOff = baseOff + (int)(totalBits >> 3);
            int bitOff = (int)(totalBits & 7UL);
            uint lo = (uint)src[byteOff] >> bitOff;
            uint hi = (bitOff > 5) ? ((uint)src[byteOff + 1] << (8 - bitOff)) : 0u;
            return (lo | hi) & 0x7u;
        }

        static LkvStatus CheckZeroPad(byte[] buf, int baseOff, ulong usedLen, ulong alignedLen)
        {
            for (ulong i = usedLen; i < alignedLen; i++) {
                if (buf[baseOff + (int)i] != 0) return LkvStatus.ErrCorruptPad;
            }
            return LkvStatus.Ok;
        }

        static LkvStatus CheckU3TailZero(byte[] buf, int baseOff, uint symCount)
        {
            ulong usedBytes = Bits3BytesU64(symCount);
            int usedBits = (int)(((ulong)symCount * 3UL) & 7UL);
            if (usedBytes > 0UL && usedBits != 0) {
                byte mask = (byte)((0xFFu << usedBits) & 0xFFu);
                if ((buf[baseOff + (int)(usedBytes - 1UL)] & mask) != 0)
                    return LkvStatus.ErrCorruptPad;
            }
            return LkvStatus.Ok;
        }

        internal static ulong Fnv1a64(byte[] data)
        {
            if (data == null) return 0UL;
            return Fnv1a64(data, 0, data.Length);
        }

        internal static ulong Fnv1a64(byte[] data, int offset, int length)
        {
            if (length < 0 || offset < 0) return 0UL;
            if (data == null) return length == 0 ? 0xCBF29CE484222325UL : 0UL;
            if (offset > data.Length - length) return 0UL;

            ulong h = 0xCBF29CE484222325UL;
            unchecked {
                int end = offset + length;
                for (int i = offset; i < end; i++) {
                    h ^= data[i];
                    h *= 0x100000001B3UL;
                }
            }
            return h;
        }

        internal static uint Crc32c(byte[] data)
        {
            if (data == null) return 0u;
            return Crc32c(data, 0, data.Length);
        }

        internal static uint Crc32c(byte[] data, int offset, int length)
        {
            if (length < 0 || offset < 0) return 0u;
            if (data == null) return length == 0 ? 0u : 0u;
            if (offset > data.Length - length) return 0u;

            uint crc = 0xFFFFFFFFu;
            int end = offset + length;
            for (int i = offset; i < end; i++) {
                crc ^= data[i];
                crc = Crc32cNibbleTable[crc & 0x0Fu] ^ (crc >> 4);
                crc = Crc32cNibbleTable[crc & 0x0Fu] ^ (crc >> 4);
            }
            return crc ^ 0xFFFFFFFFu;
        }

        internal static ushort Fp32ToBf16Rne(float f)
        {
            uint u = unchecked((uint)BitConverter.ToInt32(BitConverter.GetBytes(f), 0));
            if ((u & 0x7F800000u) == 0x7F800000u && (u & 0x007FFFFFu) != 0u) {
                return (ushort)((u >> 16) | 0x0040u);
            }
            uint bias = 0x7FFFu + ((u >> 16) & 1u);
            return (ushort)(unchecked(u + bias) >> 16);
        }

        internal static float Bf16ToFp32(ushort b)
        {
            uint u = ((uint)b) << 16;
            return BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)u)), 0);
        }

        // Branchless 16-lane register scan/select mirroring Xe2 sub_group_shuffle.
        internal static byte Sg16ShuffleU8(byte[] reg, uint lane)
        {
            if (reg == null || reg.Length < Sg16Lanes) return 0;
            uint acc = 0u;
            uint idx = lane & 0xFu;
            for (uint k = 0u; k < (uint)Sg16Lanes; k++) {
                uint eq = (k == idx) ? 1u : 0u;
                uint mask = unchecked(0u - eq);
                acc |= ((uint)reg[k]) & mask;
            }
            return (byte)acc;
        }

        static void Sg16EncodeHi(
            byte[] reg,
            byte hi,
            out uint priCode,
            out uint secCode,
            out uint isSec,
            out uint isRaw)
        {
            uint pHit = 0u;
            uint pIdx = EscCode;
            uint sHit = 0u;
            uint sIdx = EscCode;

            for (uint k = 0u; k < (uint)PriSymbols; k++) {
                uint eq = (reg[k] == hi) ? 1u : 0u;
                uint m = unchecked(0u - eq);
                pIdx = (pIdx & ~m) | (k & m);
                pHit |= eq;
            }
            for (uint k = 0u; k < (uint)SecSymbols; k++) {
                uint eq = (reg[8 + (int)k] == hi) ? 1u : 0u;
                uint m = unchecked(0u - eq);
                sIdx = (sIdx & ~m) | (k & m);
                sHit |= eq;
            }

            priCode = pIdx;
            secCode = sIdx;
            isSec = pHit ^ 1u;
            isRaw = isSec & (sHit ^ 1u);
        }

        static LkvStatus ValidateSg16Lut(byte[] lut)
        {
            if (lut == null || lut.Length != Sg16Lanes) return LkvStatus.ErrCodebookInvalid;
            if (lut[7] != 0 || lut[15] != 0) return LkvStatus.ErrCodebookInvalid;

            var seen = new bool[256];
            for (int k = 0; k < PriSymbols; k++) {
                byte v = lut[k];
                if (seen[v]) return LkvStatus.ErrCodebookInvalid;
                seen[v] = true;
            }
            for (int k = 0; k < SecSymbols; k++) {
                byte v = lut[8 + k];
                if (seen[v]) return LkvStatus.ErrCodebookInvalid;
                seen[v] = true;
            }
            return LkvStatus.Ok;
        }

        internal static LkvStatus BuildCodebook(ushort[] bf16Samples, out LkvCodebook cbOut)
        {
            int count = bf16Samples != null ? bf16Samples.Length : 0;
            return BuildCodebook(bf16Samples, count, out cbOut);
        }

        internal static LkvStatus BuildCodebook(ushort[] bf16Samples, int count, out LkvCodebook cbOut)
        {
            cbOut = null;
            if (count < 0 || (bf16Samples == null && count > 0) ||
                (bf16Samples != null && count > bf16Samples.Length)) {
                return LkvStatus.ErrInvalidArg;
            }

            var hist = new uint[256];
            var used = new bool[256];
            var top14 = new byte[14];

            for (int i = 0; i < count; i++) {
                byte hi = (byte)(bf16Samples[i] >> 8);
                if (hist[hi] < uint.MaxValue) hist[hi] += 1u;
            }

            // Deterministic selection: descending frequency, ties broken ascending.
            for (int r = 0; r < 14; r++) {
                uint bestB = 0u;
                uint bestC = 0u;
                bool found = false;
                for (uint b = 0u; b < 256u; b++) {
                    if (used[b]) continue;
                    if (!found || hist[b] > bestC) {
                        bestB = b;
                        bestC = hist[b];
                        found = true;
                    }
                }
                top14[r] = (byte)bestB;
                used[bestB] = true;
            }

            var lut = new byte[Sg16Lanes];
            for (int r = 0; r < PriSymbols; r++) lut[r] = top14[r];
            lut[7] = 0;
            for (int r = 0; r < SecSymbols; r++) lut[8 + r] = top14[PriSymbols + r];
            lut[15] = 0;

            cbOut = new LkvCodebook {
                Version = CodebookVersion,
                Sg16Lut = lut,
                Digest64 = Fnv1a64(lut, 0, Sg16Lanes)
            };
            return LkvStatus.Ok;
        }

        internal static LkvStatus ValidateCodebook(LkvCodebook cb)
        {
            if (cb == null || cb.Sg16Lut == null) return LkvStatus.ErrInvalidArg;
            if (cb.Version != CodebookVersion) return LkvStatus.ErrCodebookInvalid;
            LkvStatus rc = ValidateSg16Lut(cb.Sg16Lut);
            if (rc != LkvStatus.Ok) return rc;
            ulong expected = Fnv1a64(cb.Sg16Lut, 0, Sg16Lanes);
            if (cb.Digest64 != expected) return LkvStatus.ErrCodebookInvalid;
            return LkvStatus.Ok;
        }

        static void SerializeHeader(byte[] outBuf, in LkvTsHeader h)
        {
            Array.Clear(outBuf, 0, HeaderBytes);
            WrU32Le(outBuf, 0, h.Magic);
            WrU16Le(outBuf, 4, h.Version);
            outBuf[6] = h.Flags;
            outBuf[7] = h.CodecMode;
            WrU32Le(outBuf, 8, h.Rows);
            WrU32Le(outBuf, 12, h.Cols);
            WrU32Le(outBuf, 16, h.TileId);
            WrU32Le(outBuf, 20, h.Reserved0);
            WrU64Le(outBuf, 24, h.Generation);
            WrU32Le(outBuf, 32, h.RawBytes);
            WrU32Le(outBuf, 36, h.PackedBytes);
            WrU32Le(outBuf, 40, h.SecSymCount);
            WrU32Le(outBuf, 44, h.RawHiCount);
            Buffer.BlockCopy(h.CbSg16, 0, outBuf, 48, Sg16Lanes);
            WrU64Le(outBuf, 64, h.PayloadDigest64);
            WrU32Le(outBuf, 72, h.Reserved1);
            uint crc = Crc32c(outBuf, 0, 76);
            WrU32Le(outBuf, 76, crc);
        }

        internal static ulong MaxEncodedBytes(uint rows, uint cols)
        {
            uint elems;
            if (ShapeToElems(rows, cols, out elems) != LkvStatus.Ok) return 0UL;
            return (ulong)HeaderBytes + ((ulong)elems * 2UL);
        }

        internal static LkvStatus Encode(
            ushort[] bf16In,
            in LkvTsTileDesc desc,
            LkvCodebook cbOpt,
            bool forceRaw,
            byte[] outBuf,
            int outCap,
            out int outLen,
            out LkvTsEncodeStats stats)
        {
            outLen = 0;
            stats = default(LkvTsEncodeStats);
            if (bf16In == null || outBuf == null || outCap < 0 || outCap > outBuf.Length)
                return LkvStatus.ErrInvalidArg;

            uint elems;
            LkvStatus rc = ShapeToElems(desc.Rows, desc.Cols, out elems);
            if (rc != LkvStatus.Ok) return rc;
            if ((ulong)bf16In.Length < (ulong)elems) return LkvStatus.ErrInvalidArg;

            uint rawBytes = elems * 2u;
            LkvCodebook cb = cbOpt;
            if (cb != null) {
                rc = ValidateCodebook(cb);
                if (rc != LkvStatus.Ok) return rc;
            } else {
                rc = BuildCodebook(bf16In, (int)elems, out cb);
                if (rc != LkvStatus.Ok) return rc;
            }

            uint priHits = 0u;
            uint secSymCount = 0u;
            uint rawHiCount = 0u;
            ulong loOff = 0UL, priOff = 0UL, secOff = 0UL, rawOff = 0UL, compPayload = 0UL;
            bool useRaw;

            if (!forceRaw) {
                for (uint i = 0u; i < elems; i++) {
                    byte hi = (byte)(bf16In[i] >> 8);
                    uint pCode, sCode, isSec, isRaw;
                    Sg16EncodeHi(cb.Sg16Lut, hi, out pCode, out sCode, out isSec, out isRaw);
                    priHits += (isSec ^ 1u);
                    secSymCount += isSec;
                    rawHiCount += isRaw;
                }
                rc = CompressedPayloadLen(
                    elems, secSymCount, rawHiCount,
                    out loOff, out priOff, out secOff, out rawOff, out compPayload);
                if (rc != LkvStatus.Ok) return rc;
                useRaw = compPayload >= (ulong)rawBytes;
            } else {
                useRaw = true;
            }

            ulong chosenPayload = useRaw ? (ulong)rawBytes : compPayload;
            ulong totalWire = (ulong)HeaderBytes + chosenPayload;
            if (totalWire > (ulong)int.MaxValue || totalWire > (ulong)uint.MaxValue)
                return LkvStatus.ErrOverflow;
            if ((ulong)outCap < totalWire)
                return LkvStatus.ErrBufTooSmall;

            int payloadBase = HeaderBytes;
            if (useRaw) {
                secSymCount = 0u;
                rawHiCount = 0u;
                priHits = 0u;
                for (uint i = 0u; i < elems; i++) {
                    WrU16Le(outBuf, payloadBase + (int)(i * 2u), bf16In[i]);
                }
            } else {
                int loBase = payloadBase + (int)loOff;
                int priBase = payloadBase + (int)priOff;
                int secBase = payloadBase + (int)secOff;
                int rawBase = payloadBase + (int)rawOff;
                uint secPos = 0u;
                uint rawPos = 0u;

                Array.Clear(outBuf, payloadBase, (int)chosenPayload);
                for (uint i = 0u; i < elems; i++) {
                    ushort w = bf16In[i];
                    byte lo = (byte)(w & 0xFFu);
                    byte hi = (byte)(w >> 8);
                    uint pCode, sCode, isSec, isRaw;
                    Sg16EncodeHi(cb.Sg16Lut, hi, out pCode, out sCode, out isSec, out isRaw);
                    outBuf[loBase + (int)i] = lo;
                    PackU3(outBuf, priBase, i, pCode);
                    if (isSec != 0u) {
                        PackU3(outBuf, secBase, secPos, sCode);
                        secPos += 1u;
                    }
                    if (isRaw != 0u) {
                        outBuf[rawBase + (int)rawPos] = hi;
                        rawPos += 1u;
                    }
                }
                if (secPos != secSymCount || rawPos != rawHiCount)
                    return LkvStatus.ErrCorruptStream;
            }

            var hdrLut = new byte[Sg16Lanes];
            Buffer.BlockCopy(cb.Sg16Lut, 0, hdrLut, 0, Sg16Lanes);
            var hdr = new LkvTsHeader {
                Magic = Magic,
                Version = Version,
                Flags = useRaw ? FlagRawFallback : (byte)0,
                CodecMode = useRaw ? ModeRawBf16 : ModeByteSplit3Bit,
                Rows = desc.Rows,
                Cols = desc.Cols,
                TileId = desc.TileId,
                Reserved0 = 0u,
                Generation = desc.Generation,
                RawBytes = rawBytes,
                PackedBytes = (uint)totalWire,
                SecSymCount = secSymCount,
                RawHiCount = rawHiCount,
                CbSg16 = hdrLut,
                PayloadDigest64 = Fnv1a64(outBuf, payloadBase, (int)chosenPayload),
                Reserved1 = 0u
            };
            SerializeHeader(outBuf, in hdr);

            outLen = (int)totalWire;
            stats = new LkvTsEncodeStats {
                RawBytes = rawBytes,
                PackedBytes = (uint)totalWire,
                PayloadBytes = (uint)chosenPayload,
                PriHits = priHits,
                SecHits = useRaw ? 0u : (secSymCount - rawHiCount),
                RawHiEscapes = rawHiCount,
                UsedRawFallback = useRaw
            };
            return LkvStatus.Ok;
        }

        static bool BytesEqual(byte[] a, int aOff, byte[] b, int bOff, int len)
        {
            for (int i = 0; i < len; i++) {
                if (a[aOff + i] != b[bOff + i]) return false;
            }
            return true;
        }

        internal static LkvStatus InspectHeader(
            byte[] inBuf,
            int inLen,
            LkvTsExpected expectedOpt,
            out LkvTsHeader hdrOut)
        {
            hdrOut = default(LkvTsHeader);
            if (inBuf == null || inLen < 0 || inLen > inBuf.Length)
                return LkvStatus.ErrInvalidArg;
            if (inLen < HeaderBytes)
                return LkvStatus.ErrTruncated;

            var cbBytes = new byte[Sg16Lanes];
            Buffer.BlockCopy(inBuf, 48, cbBytes, 0, Sg16Lanes);

            var h = new LkvTsHeader {
                Magic = RdU32Le(inBuf, 0),
                Version = RdU16Le(inBuf, 4),
                Flags = inBuf[6],
                CodecMode = inBuf[7],
                Rows = RdU32Le(inBuf, 8),
                Cols = RdU32Le(inBuf, 12),
                TileId = RdU32Le(inBuf, 16),
                Reserved0 = RdU32Le(inBuf, 20),
                Generation = RdU64Le(inBuf, 24),
                RawBytes = RdU32Le(inBuf, 32),
                PackedBytes = RdU32Le(inBuf, 36),
                SecSymCount = RdU32Le(inBuf, 40),
                RawHiCount = RdU32Le(inBuf, 44),
                CbSg16 = cbBytes,
                PayloadDigest64 = RdU64Le(inBuf, 64),
                Reserved1 = RdU32Le(inBuf, 72),
                HeaderCrc32c = RdU32Le(inBuf, 76)
            };

            if (h.Magic != Magic) return LkvStatus.ErrBadMagic;
            if (h.Version != Version) return LkvStatus.ErrBadVersion;

            uint computedCrc = Crc32c(inBuf, 0, 76);
            if (h.HeaderCrc32c != computedCrc) return LkvStatus.ErrBadHeaderCrc;

            if (h.Reserved0 != 0u || h.Reserved1 != 0u ||
                (h.Flags & (byte)((~FlagKnownMask) & 0xFF)) != 0) {
                return LkvStatus.ErrBadFlags;
            }

            uint elems;
            LkvStatus rc = ShapeToElems(h.Rows, h.Cols, out elems);
            if (rc != LkvStatus.Ok) return rc;
            if (h.RawBytes != elems * 2u || h.PackedBytes < (uint)HeaderBytes)
                return LkvStatus.ErrCorruptStream;

            rc = ValidateSg16Lut(h.CbSg16);
            if (rc != LkvStatus.Ok) return rc;

            ulong expectedPayload;
            if (h.CodecMode == ModeRawBf16) {
                if ((h.Flags & FlagRawFallback) == 0 || h.SecSymCount != 0u || h.RawHiCount != 0u)
                    return LkvStatus.ErrBadFlags;
                expectedPayload = h.RawBytes;
            } else if (h.CodecMode == ModeByteSplit3Bit) {
                if ((h.Flags & FlagRawFallback) != 0) return LkvStatus.ErrBadFlags;
                ulong loOff, priOff, secOff, rawOff;
                rc = CompressedPayloadLen(
                    elems, h.SecSymCount, h.RawHiCount,
                    out loOff, out priOff, out secOff, out rawOff, out expectedPayload);
                if (rc != LkvStatus.Ok) return rc;
                if (expectedPayload >= (ulong)h.RawBytes)
                    return LkvStatus.ErrCorruptStream;
            } else {
                return LkvStatus.ErrBadFlags;
            }

            if ((ulong)h.PackedBytes != (ulong)HeaderBytes + expectedPayload)
                return LkvStatus.ErrCorruptStream;

            if (expectedOpt != null) {
                if (expectedOpt.CheckShape &&
                    (h.Rows != expectedOpt.Rows || h.Cols != expectedOpt.Cols)) {
                    return LkvStatus.ErrShapeMismatch;
                }
                if (expectedOpt.CheckTileId && h.TileId != expectedOpt.TileId)
                    return LkvStatus.ErrTileIdMismatch;
                if (expectedOpt.CheckGeneration && h.Generation != expectedOpt.Generation)
                    return LkvStatus.ErrAbaMismatch;
                if (expectedOpt.CheckCodebook) {
                    if (expectedOpt.Codebook == null) return LkvStatus.ErrInvalidArg;
                    rc = ValidateCodebook(expectedOpt.Codebook);
                    if (rc != LkvStatus.Ok) return rc;
                    if (!BytesEqual(h.CbSg16, 0, expectedOpt.Codebook.Sg16Lut, 0, Sg16Lanes) ||
                        Fnv1a64(h.CbSg16, 0, Sg16Lanes) != expectedOpt.Codebook.Digest64) {
                        return LkvStatus.ErrCodebookMismatch;
                    }
                }
            }

            hdrOut = h;
            return LkvStatus.Ok;
        }

        // Fail-closed atomic decode: validates header, expectations, FNV-1a64 payload
        // digest, alignment/bit padding, and exact escape counts BEFORE modifying bf16Out.
        internal static LkvStatus Decode(
            byte[] inBuf,
            int inLen,
            LkvTsExpected expectedOpt,
            ushort[] bf16Out,
            int outCapElems,
            out LkvTsHeader hdrOut)
        {
            hdrOut = default(LkvTsHeader);
            if (inBuf == null || bf16Out == null || inLen < 0 || inLen > inBuf.Length ||
                outCapElems < 0 || outCapElems > bf16Out.Length) {
                return LkvStatus.ErrInvalidArg;
            }

            LkvTsHeader hdr;
            LkvStatus rc = InspectHeader(inBuf, inLen, expectedOpt, out hdr);
            if (rc != LkvStatus.Ok) return rc;

            if ((ulong)inLen < (ulong)hdr.PackedBytes) return LkvStatus.ErrTruncated;
            if ((ulong)inLen > (ulong)hdr.PackedBytes) return LkvStatus.ErrTrailingBytes;

            uint elems = hdr.RawBytes / 2u;
            if ((ulong)outCapElems < (ulong)elems) return LkvStatus.ErrBufTooSmall;

            int payloadBase = HeaderBytes;
            int payloadLen = (int)(hdr.PackedBytes - (uint)HeaderBytes);
            ulong digest = Fnv1a64(inBuf, payloadBase, payloadLen);
            if (digest != hdr.PayloadDigest64) return LkvStatus.ErrBadDigest;

            if (hdr.CodecMode == ModeRawBf16) {
                for (uint i = 0u; i < elems; i++) {
                    bf16Out[i] = RdU16Le(inBuf, payloadBase + (int)(i * 2u));
                }
            } else {
                ulong loOff, priOff, secOff, rawOff, compLen;
                rc = CompressedPayloadLen(
                    elems, hdr.SecSymCount, hdr.RawHiCount,
                    out loOff, out priOff, out secOff, out rawOff, out compLen);
                if (rc != LkvStatus.Ok || compLen != (ulong)payloadLen)
                    return LkvStatus.ErrCorruptStream;

                ulong loUsed = elems;
                ulong priUsed = Bits3BytesU64(elems);
                ulong secUsed = Bits3BytesU64(hdr.SecSymCount);
                ulong rawUsed = hdr.RawHiCount;

                int loBase = payloadBase + (int)loOff;
                int priBase = payloadBase + (int)priOff;
                int secBase = payloadBase + (int)secOff;
                int rawBase = payloadBase + (int)rawOff;

                // Verify all 4-byte alignment pads and 3-bit tail bits are zero.
                if (CheckZeroPad(inBuf, loBase, loUsed, Align4U64(loUsed)) != LkvStatus.Ok ||
                    CheckZeroPad(inBuf, priBase, priUsed, Align4U64(priUsed)) != LkvStatus.Ok ||
                    CheckZeroPad(inBuf, secBase, secUsed, Align4U64(secUsed)) != LkvStatus.Ok ||
                    CheckZeroPad(inBuf, rawBase, rawUsed, Align4U64(rawUsed)) != LkvStatus.Ok ||
                    CheckU3TailZero(inBuf, priBase, elems) != LkvStatus.Ok ||
                    CheckU3TailZero(inBuf, secBase, hdr.SecSymCount) != LkvStatus.Ok) {
                    return LkvStatus.ErrCorruptPad;
                }

                // Read-only pre-pass verifying exact escape counts (atomic rollback).
                uint priEsc = 0u;
                for (uint i = 0u; i < elems; i++) {
                    if (UnpackU3(inBuf, priBase, i) == EscCode) priEsc += 1u;
                }
                if (priEsc != hdr.SecSymCount) return LkvStatus.ErrCorruptStream;

                uint secEsc = 0u;
                for (uint i = 0u; i < hdr.SecSymCount; i++) {
                    if (UnpackU3(inBuf, secBase, i) == EscCode) secEsc += 1u;
                }
                if (secEsc != hdr.RawHiCount) return LkvStatus.ErrCorruptStream;

                // Commit decoded BF16 tile via branchless SG16 register shuffle (NO SLM).
                uint secCur = 0u;
                uint rawCur = 0u;
                for (uint i = 0u; i < elems; i++) {
                    uint p = UnpackU3(inBuf, priBase, i);
                    uint isSec = (p == EscCode) ? 1u : 0u;
                    uint sCand = (secCur < hdr.SecSymCount) ? UnpackU3(inBuf, secBase, secCur) : 0u;
                    uint isRaw = isSec & ((sCand == EscCode) ? 1u : 0u);
                    uint rCand = (rawCur < hdr.RawHiCount) ? (uint)inBuf[rawBase + (int)rawCur] : 0u;

                    uint priV = Sg16ShuffleU8(hdr.CbSg16, p);
                    uint secV = Sg16ShuffleU8(hdr.CbSg16, 8u + sCand);
                    uint mSec = unchecked(0u - isSec);
                    uint mRaw = unchecked(0u - isRaw);
                    uint hiV = priV;
                    hiV = (hiV & ~mSec) | (secV & mSec);
                    hiV = (hiV & ~mRaw) | (rCand & mRaw);

                    secCur += isSec;
                    rawCur += isRaw;
                    bf16Out[i] = (ushort)(((hiV & 0xFFu) << 8) | inBuf[loBase + (int)i]);
                }
            }

            hdrOut = hdr;
            return LkvStatus.Ok;
        }

        // Convenience allocating helpers for facade/service consumers.
        internal static LoomKvEncodeResult EncodeTile(
            ushort[] bf16In,
            in LkvTsTileDesc desc,
            LkvCodebook cbOpt = null,
            bool forceRaw = false)
        {
            if (bf16In == null) {
                return new LoomKvEncodeResult {
                    Succeeded = false,
                    Status = LkvStatus.ErrInvalidArg,
                    StatusText = StatusStr(LkvStatus.ErrInvalidArg)
                };
            }
            ulong maxBytes = MaxEncodedBytes(desc.Rows, desc.Cols);
            if (maxBytes == 0UL || maxBytes > (ulong)int.MaxValue) {
                LkvStatus shapeErr = ShapeToElems(desc.Rows, desc.Cols, out _);
                if (shapeErr == LkvStatus.Ok) shapeErr = LkvStatus.ErrOverflow;
                return new LoomKvEncodeResult {
                    Succeeded = false,
                    Status = shapeErr,
                    StatusText = StatusStr(shapeErr)
                };
            }

            var buf = new byte[(int)maxBytes];
            int outLen;
            LkvTsEncodeStats stats;
            LkvStatus st = Encode(bf16In, in desc, cbOpt, forceRaw, buf, buf.Length, out outLen, out stats);
            if (st != LkvStatus.Ok) {
                return new LoomKvEncodeResult {
                    Succeeded = false,
                    Status = st,
                    StatusText = StatusStr(st)
                };
            }

            var trimmed = new byte[outLen];
            Buffer.BlockCopy(buf, 0, trimmed, 0, outLen);
            var hdrLut = new byte[Sg16Lanes];
            Buffer.BlockCopy(trimmed, 48, hdrLut, 0, Sg16Lanes);
            var cb = new LkvCodebook {
                Version = CodebookVersion,
                Sg16Lut = hdrLut,
                Digest64 = Fnv1a64(hdrLut, 0, Sg16Lanes)
            };
            return new LoomKvEncodeResult {
                Succeeded = true,
                Status = LkvStatus.Ok,
                StatusText = StatusStr(LkvStatus.Ok),
                WireBytes = trimmed,
                Stats = stats,
                Codebook = cb
            };
        }

        internal static LoomKvDecodeResult DecodeTile(
            byte[] wireBytes,
            LkvTsExpected expectedOpt = null,
            int? wireLengthOverride = null)
        {
            if (wireBytes == null) {
                return new LoomKvDecodeResult {
                    Succeeded = false,
                    Status = LkvStatus.ErrInvalidArg,
                    StatusText = StatusStr(LkvStatus.ErrInvalidArg)
                };
            }
            int inLen = wireLengthOverride.HasValue ? wireLengthOverride.Value : wireBytes.Length;
            if (inLen < 0 || inLen > wireBytes.Length) {
                return new LoomKvDecodeResult {
                    Succeeded = false,
                    Status = LkvStatus.ErrInvalidArg,
                    StatusText = StatusStr(LkvStatus.ErrInvalidArg)
                };
            }

            LkvTsHeader hdr;
            LkvStatus hdrSt = InspectHeader(wireBytes, inLen, expectedOpt, out hdr);
            if (hdrSt != LkvStatus.Ok) {
                return new LoomKvDecodeResult {
                    Succeeded = false,
                    Status = hdrSt,
                    StatusText = StatusStr(hdrSt)
                };
            }

            var outBf16 = new ushort[hdr.RawBytes / 2u];
            LkvTsHeader decHdr;
            LkvStatus decSt = Decode(wireBytes, inLen, expectedOpt, outBf16, outBf16.Length, out decHdr);
            if (decSt != LkvStatus.Ok) {
                return new LoomKvDecodeResult {
                    Succeeded = false,
                    Status = decSt,
                    StatusText = StatusStr(decSt)
                };
            }
            return new LoomKvDecodeResult {
                Succeeded = true,
                Status = LkvStatus.Ok,
                StatusText = StatusStr(LkvStatus.Ok),
                Bf16Data = outBf16,
                Header = decHdr
            };
        }

        internal static LoomKvCompressionEstimate EstimateCompression(ushort[] bf16Sample, uint rows, uint cols)
        {
            var desc = new LkvTsTileDesc {
                Rows = rows,
                Cols = cols,
                TileId = 0u,
                Generation = 1UL
            };
            LoomKvEncodeResult enc = EncodeTile(bf16Sample, in desc, null, false);
            if (!enc.Succeeded) {
                return new LoomKvCompressionEstimate {
                    Succeeded = false,
                    Status = enc.Status,
                    StatusText = enc.StatusText,
                    Rows = rows,
                    Cols = cols,
                    TheoreticalPayloadFloor = TheoreticalPayloadFloor
                };
            }
            double raw = enc.Stats.RawBytes;
            return new LoomKvCompressionEstimate {
                Succeeded = true,
                Status = LkvStatus.Ok,
                StatusText = StatusStr(LkvStatus.Ok),
                Rows = rows,
                Cols = cols,
                RawBytes = enc.Stats.RawBytes,
                PackedBytes = enc.Stats.PackedBytes,
                PayloadBytes = enc.Stats.PayloadBytes,
                WireRatio = raw > 0.0 ? enc.Stats.PackedBytes / raw : 0.0,
                PayloadRatio = raw > 0.0 ? enc.Stats.PayloadBytes / raw : 0.0,
                TheoreticalPayloadFloor = TheoreticalPayloadFloor,
                PriHits = enc.Stats.PriHits,
                SecHits = enc.Stats.SecHits,
                RawHiEscapes = enc.Stats.RawHiEscapes,
                UsedRawFallback = enc.Stats.UsedRawFallback,
                ProvenanceTag = "[MODEL_ASSUMPTION]"
            };
        }

        // FragPack 128x128 tile coordinate/stride mapper (Xe2 dpas.8x8).
        static bool FragPackModeValid(LkvFragPackMode mode)
        {
            return mode == LkvFragPackMode.Row8x8 ||
                   mode == LkvFragPackMode.Vnni8x8 ||
                   mode == LkvFragPackMode.Row8x8Swz;
        }

        internal static LkvStatus FragPackInitMeta(LkvFragPackMode mode, out LkvFragPackMeta metaOut)
        {
            metaOut = default(LkvFragPackMeta);
            if (!FragPackModeValid(mode)) return LkvStatus.ErrInvalidArg;
            metaOut = new LkvFragPackMeta {
                Rows = FragPackDim,
                Cols = FragPackDim,
                BlockRows = FragPackBlkDim,
                BlockCols = FragPackBlkDim,
                BlocksPerRow = FragPackBlocksAxis,
                BlocksPerCol = FragPackBlocksAxis,
                BlockElems = FragPackBlkElems,
                TotalElems = FragPackElems,
                BlockStrideElems = FragPackBlkElems,
                RowBlkStrideElems = FragPackBlocksAxis * FragPackBlkElems,
                ElemBytes = 2u,
                TileBytes = FragPackRawBytes,
                Mode = mode
            };
            return LkvStatus.Ok;
        }

        internal static LkvStatus FragPackMapFwd(
            LkvFragPackMode mode,
            uint row,
            uint col,
            out LkvFragPackCoord coordOut)
        {
            coordOut = default(LkvFragPackCoord);
            if (!FragPackModeValid(mode)) return LkvStatus.ErrInvalidArg;
            if (row >= FragPackDim || col >= FragPackDim) return LkvStatus.ErrBounds;

            uint br = row >> 3;
            uint bc = col >> 3;
            uint lr = row & 7u;
            uint lc = col & 7u;
            uint vnniPair = lr >> 1;
            uint vnniHalf = lr & 1u;

            uint pbc = (mode == LkvFragPackMode.Row8x8Swz) ? (bc ^ br) : bc;
            uint blkId = (br * FragPackBlocksAxis) + pbc;
            uint inBlk = (mode == LkvFragPackMode.Vnni8x8)
                ? ((vnniPair * 16u) + (lc * 2u) + vnniHalf)
                : ((lr * FragPackBlkDim) + lc);
            uint linear = (blkId * FragPackBlkElems) + inBlk;

            coordOut = new LkvFragPackCoord {
                LinearIdx = linear,
                ByteOffset = linear * 2u,
                BlockRow = br,
                BlockCol = bc,
                PhysBlockCol = pbc,
                BlockId = blkId,
                LocalRow = lr,
                LocalCol = lc,
                VnniPairIdx = vnniPair,
                VnniHalf = vnniHalf
            };
            return LkvStatus.Ok;
        }

        internal static LkvStatus FragPackMapInv(
            LkvFragPackMode mode,
            uint linearIdx,
            out uint rowOut,
            out uint colOut)
        {
            rowOut = 0u;
            colOut = 0u;
            if (!FragPackModeValid(mode)) return LkvStatus.ErrInvalidArg;
            if (linearIdx >= FragPackElems) return LkvStatus.ErrBounds;

            uint blkId = linearIdx >> 6;
            uint inBlk = linearIdx & 63u;
            uint br = blkId >> 4;
            uint pbc = blkId & 15u;
            uint bc = (mode == LkvFragPackMode.Row8x8Swz) ? (pbc ^ br) : pbc;

            uint lr, lc;
            if (mode == LkvFragPackMode.Vnni8x8) {
                uint vnniPair = inBlk >> 4;
                uint rem = inBlk & 15u;
                uint vnniHalf = rem & 1u;
                lc = rem >> 1;
                lr = (vnniPair << 1) | vnniHalf;
            } else {
                lr = inBlk >> 3;
                lc = inBlk & 7u;
            }

            rowOut = (br << 3) | lr;
            colOut = (bc << 3) | lc;
            return LkvStatus.Ok;
        }

        internal static LkvStatus FragPackPackTile(
            LkvFragPackMode mode,
            ushort[] rowMajorIn,
            int inElems,
            ushort[] fragOut,
            int outElems)
        {
            if (rowMajorIn == null || fragOut == null || !FragPackModeValid(mode) ||
                ReferenceEquals(rowMajorIn, fragOut) ||
                inElems < 0 || outElems < 0 || inElems > rowMajorIn.Length || outElems > fragOut.Length) {
                return LkvStatus.ErrInvalidArg;
            }
            if ((uint)inElems < FragPackElems || (uint)outElems < FragPackElems)
                return LkvStatus.ErrBufTooSmall;

            for (uint r = 0u; r < FragPackDim; r++) {
                for (uint c = 0u; c < FragPackDim; c++) {
                    LkvFragPackCoord coord;
                    LkvStatus rc = FragPackMapFwd(mode, r, c, out coord);
                    if (rc != LkvStatus.Ok) return rc;
                    fragOut[coord.LinearIdx] = rowMajorIn[(r * FragPackDim) + c];
                }
            }
            return LkvStatus.Ok;
        }

        internal static LkvStatus FragPackUnpackTile(
            LkvFragPackMode mode,
            ushort[] fragIn,
            int inElems,
            ushort[] rowMajorOut,
            int outElems)
        {
            if (fragIn == null || rowMajorOut == null || !FragPackModeValid(mode) ||
                ReferenceEquals(fragIn, rowMajorOut) ||
                inElems < 0 || outElems < 0 || inElems > fragIn.Length || outElems > rowMajorOut.Length) {
                return LkvStatus.ErrInvalidArg;
            }
            if ((uint)inElems < FragPackElems || (uint)outElems < FragPackElems)
                return LkvStatus.ErrBufTooSmall;

            for (uint idx = 0u; idx < FragPackElems; idx++) {
                uint r, c;
                LkvStatus rc = FragPackMapInv(mode, idx, out r, out c);
                if (rc != LkvStatus.Ok) return rc;
                rowMajorOut[(r * FragPackDim) + c] = fragIn[idx];
            }
            return LkvStatus.Ok;
        }
    }
}
