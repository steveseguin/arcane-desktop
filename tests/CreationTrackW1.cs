using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW1Backend()
    {
        CheckTrackW1LoomKvPrimitivesAndCodebook();
        CheckTrackW1LoomKvRoundtripAndFallback();
        CheckTrackW1LoomKvFailClosedRollback();
        CheckTrackW1LoomKvStoreTableAndLoadRing();
        CheckTrackW1LoomKvFragPackBijection();
        CheckTrackW1BigRabbitGpuProfilesAndVmmPool();
        CheckTrackW1BigRabbitMoePolicyAndRls();
        CheckTrackW1CodaHybridValidationAndVerify();
        CheckTrackW1CodaRollbackAndSimulator();
        CheckTrackW1WorkbenchFacadeIntegration();
    }

    static ulong W1SplitMix64(ref ulong state)
    {
        unchecked {
            ulong z = (state += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    static double W1Uniform01(ref ulong state)
    {
        return ((W1SplitMix64(ref state) >> 11) + 0.5) * (1.0 / 9007199254740992.0);
    }

    static double W1Normal01(ref ulong state)
    {
        double u1 = W1Uniform01(ref state);
        double u2 = W1Uniform01(ref state);
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(6.28318530717958647692 * u2);
    }

    static void W1FillSentinel(ushort[] buf, ushort val = 0xA5A5)
    {
        for (int i = 0; i < buf.Length; i++) buf[i] = val;
    }

    static bool W1IsSentinel(ushort[] buf, ushort val = 0xA5A5)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i] != val) return false;
        }
        return true;
    }

    static void W1FillSentinel(byte[] buf, byte val = 0xA5)
    {
        for (int i = 0; i < buf.Length; i++) buf[i] = val;
    }

    static bool W1IsSentinel(byte[] buf, byte val = 0xA5)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i] != val) return false;
        }
        return true;
    }

    static bool W1ArraysEqual(ushort[] a, ushort[] b, int len)
    {
        for (int i = 0; i < len; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    static bool W1BytesEqual(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    static void W1WrU16Le(byte[] p, int off, ushort v)
    {
        p[off] = (byte)(v & 0xFFu);
        p[off + 1] = (byte)((v >> 8) & 0xFFu);
    }

    static void W1WrU32Le(byte[] p, int off, uint v)
    {
        p[off] = (byte)(v & 0xFFu);
        p[off + 1] = (byte)((v >> 8) & 0xFFu);
        p[off + 2] = (byte)((v >> 16) & 0xFFu);
        p[off + 3] = (byte)((v >> 24) & 0xFFu);
    }

    static void W1WrU64Le(byte[] p, int off, ulong v)
    {
        W1WrU32Le(p, off, (uint)(v & 0xFFFFFFFFUL));
        W1WrU32Le(p, off + 4, (uint)(v >> 32));
    }

    static void W1RecomputeHeaderCrcAndPayloadDigest(byte[] frame, int totalLen)
    {
        int payloadLen = totalLen - LoomKvTileStreamService.HeaderBytes;
        ulong digest = LoomKvTileStreamService.Fnv1a64(frame, LoomKvTileStreamService.HeaderBytes, payloadLen);
        W1WrU64Le(frame, 64, digest);
        uint crc = LoomKvTileStreamService.Crc32c(frame, 0, 76);
        W1WrU32Le(frame, 76, crc);
    }

    static uint W1BitsToU32(float f)
    {
        return unchecked((uint)BitConverter.ToInt32(BitConverter.GetBytes(f), 0));
    }

    static float W1U32ToF32(uint u)
    {
        return BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)u)), 0);
    }

    static void CheckTrackW1LoomKvPrimitivesAndCodebook()
    {
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.Ok) == "LKV_OK", "W1 LKV status Ok string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrInvalidArg) == "LKV_ERR_INVALID_ARG", "W1 LKV status InvalidArg string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrOverflow) == "LKV_ERR_OVERFLOW", "W1 LKV status Overflow string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBufTooSmall) == "LKV_ERR_BUF_TOO_SMALL", "W1 LKV status BufTooSmall string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBadMagic) == "LKV_ERR_BAD_MAGIC", "W1 LKV status BadMagic string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBadVersion) == "LKV_ERR_BAD_VERSION", "W1 LKV status BadVersion string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBadFlags) == "LKV_ERR_BAD_FLAGS", "W1 LKV status BadFlags string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBadHeaderCrc) == "LKV_ERR_BAD_HEADER_CRC", "W1 LKV status BadHeaderCrc string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBadDigest) == "LKV_ERR_BAD_DIGEST", "W1 LKV status BadDigest string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrTruncated) == "LKV_ERR_TRUNCATED", "W1 LKV status Truncated string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrTrailingBytes) == "LKV_ERR_TRAILING_BYTES", "W1 LKV status TrailingBytes string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrShapeMismatch) == "LKV_ERR_SHAPE_MISMATCH", "W1 LKV status ShapeMismatch string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrTileIdMismatch) == "LKV_ERR_TILE_ID_MISMATCH", "W1 LKV status TileIdMismatch string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrAbaMismatch) == "LKV_ERR_ABA_MISMATCH", "W1 LKV status AbaMismatch string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrCodebookInvalid) == "LKV_ERR_CODEBOOK_INVALID", "W1 LKV status CodebookInvalid string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrCodebookMismatch) == "LKV_ERR_CODEBOOK_MISMATCH", "W1 LKV status CodebookMismatch string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrCorruptPad) == "LKV_ERR_CORRUPT_PAD", "W1 LKV status CorruptPad string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrCorruptStream) == "LKV_ERR_CORRUPT_STREAM", "W1 LKV status CorruptStream string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrBounds) == "LKV_ERR_BOUNDS", "W1 LKV status Bounds string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrTableFull) == "LKV_ERR_TABLE_FULL", "W1 LKV status TableFull string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrNotFound) == "LKV_ERR_NOT_FOUND", "W1 LKV status NotFound string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrStallHazard) == "LKV_ERR_STALL_HAZARD", "W1 LKV status StallHazard string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrRingFull) == "LKV_ERR_RING_FULL", "W1 LKV status RingFull string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrRingEmpty) == "LKV_ERR_RING_EMPTY", "W1 LKV status RingEmpty string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrRingState) == "LKV_ERR_RING_STATE", "W1 LKV status RingState string");
        Check(LoomKvTileStreamService.StatusStr(LkvStatus.ErrFenceOrder) == "LKV_ERR_FENCE_ORDER", "W1 LKV status FenceOrder string");
        Check(LoomKvTileStreamService.HeaderBytes == 80, "W1 LKV header size is 80 bytes");
        Check(LoomKvTileStreamService.Magic == 0x53544B4Cu, "W1 LKV magic is LKTS little-endian");

        byte[] empty = Array.Empty<byte>();
        Check(LoomKvTileStreamService.Fnv1a64(empty) == 0xCBF29CE484222325UL, "W1 LKV FNV-1a64 empty vector");
        byte[] foobar = Encoding.ASCII.GetBytes("foobar");
        Check(LoomKvTileStreamService.Fnv1a64(foobar) == 0x85944171F73967E8UL, "W1 LKV FNV-1a64 foobar vector");
        byte[] digits = Encoding.ASCII.GetBytes("123456789");
        Check(LoomKvTileStreamService.Crc32c(digits) == 0xE3069283u, "W1 LKV CRC-32C Castagnoli 123456789 vector");
        Check(LoomKvTileStreamService.Crc32c(empty) == 0u, "W1 LKV CRC-32C empty vector");

        Check(LoomKvTileStreamService.Fp32ToBf16Rne(0.0f) == 0x0000, "W1 BF16 +0 encoding");
        Check(LoomKvTileStreamService.Fp32ToBf16Rne(-0.0f) == 0x8000, "W1 BF16 -0 encoding");
        Check(LoomKvTileStreamService.Fp32ToBf16Rne(float.PositiveInfinity) == 0x7F80, "W1 BF16 +Inf encoding");
        Check(LoomKvTileStreamService.Fp32ToBf16Rne(float.NegativeInfinity) == 0xFF80, "W1 BF16 -Inf encoding");
        ushort snanBf16 = LoomKvTileStreamService.Fp32ToBf16Rne(W1U32ToF32(0x7F800001u));
        Check((snanBf16 & 0x7F80u) == 0x7F80u && (snanBf16 & 0x0040u) != 0u, "W1 BF16 sNaN forced quiet NaN without Inf collapse");
        Check(W1BitsToU32(LoomKvTileStreamService.Bf16ToFp32(0x3F80)) == 0x3F800000u, "W1 BF16 1.0f exact lift");
        // RNE tie-to-even: 0x3F808000 -> even (0x3F80), 0x3F818000 -> even (0x3F82).
        Check(LoomKvTileStreamService.Fp32ToBf16Rne(W1U32ToF32(0x3F808000u)) == 0x3F80, "W1 BF16 RNE tie-to-even down");
        Check(LoomKvTileStreamService.Fp32ToBf16Rne(W1U32ToF32(0x3F818000u)) == 0x3F82, "W1 BF16 RNE tie-to-even up");

        // Degenerate all-zero tile still builds 14 strictly distinct symbols + sentinel zeros.
        var zeros = new ushort[128];
        LkvCodebook zeroCb;
        Check(LoomKvTileStreamService.BuildCodebook(zeros, out zeroCb) == LkvStatus.Ok, "W1 codebook build on all-zero tile");
        Check(zeroCb.Sg16Lut[7] == 0 && zeroCb.Sg16Lut[15] == 0, "W1 codebook sentinels [7] and [15] are zero");
        Check(LoomKvTileStreamService.ValidateCodebook(zeroCb) == LkvStatus.Ok, "W1 all-zero codebook validates strictly distinct");

        bool shuffleOk = true;
        for (uint lane = 0u; lane < 32u; lane++) {
            if (LoomKvTileStreamService.Sg16ShuffleU8(zeroCb.Sg16Lut, lane) != zeroCb.Sg16Lut[lane & 0xFu])
                shuffleOk = false;
        }
        Check(shuffleOk, "W1 Sg16ShuffleU8 matches all 16 lanes and wraps modulo 16");

        LkvCodebook badVer = zeroCb.Clone();
        badVer.Version = 99u;
        Check(LoomKvTileStreamService.ValidateCodebook(badVer) == LkvStatus.ErrCodebookInvalid, "W1 codebook rejects bad version");
        LkvCodebook badSent = zeroCb.Clone();
        badSent.Sg16Lut[7] = 1;
        badSent.Digest64 = LoomKvTileStreamService.Fnv1a64(badSent.Sg16Lut);
        Check(LoomKvTileStreamService.ValidateCodebook(badSent) == LkvStatus.ErrCodebookInvalid, "W1 codebook rejects non-zero sentinel lane 7");
        LkvCodebook badDup = zeroCb.Clone();
        badDup.Sg16Lut[8] = badDup.Sg16Lut[0];
        badDup.Digest64 = LoomKvTileStreamService.Fnv1a64(badDup.Sg16Lut);
        Check(LoomKvTileStreamService.ValidateCodebook(badDup) == LkvStatus.ErrCodebookInvalid, "W1 codebook rejects duplicate symbol");
        LkvCodebook badDig = zeroCb.Clone();
        badDig.Digest64 ^= 1UL;
        Check(LoomKvTileStreamService.ValidateCodebook(badDig) == LkvStatus.ErrCodebookInvalid, "W1 codebook rejects tampered digest");
        Check(LoomKvTileStreamService.BuildCodebook(null, 4, out _) == LkvStatus.ErrInvalidArg, "W1 codebook rejects null samples with nonzero count");
    }

    static void CheckTrackW1LoomKvRoundtripAndFallback()
    {
        // ALL 65,536 BF16 bit patterns (256x256): sNaN, qNaN, subnormals, +-Inf, +-0.
        var all65536 = new ushort[65536];
        for (int i = 0; i < 65536; i++) all65536[i] = (ushort)i;
        var descAll = new LkvTsTileDesc { Rows = 256u, Cols = 256u, TileId = 42u, Generation = 7UL };
        var wireAll = new byte[LoomKvTileStreamService.MaxEncodedBytes(256u, 256u)];
        int outLen;
        LkvTsEncodeStats stats;
        Check(LoomKvTileStreamService.Encode(all65536, in descAll, null, false, wireAll, wireAll.Length, out outLen, out stats) == LkvStatus.Ok,
            "W1 encode all 65,536 BF16 bit patterns");
        Check(stats.UsedRawFallback && outLen == 131072 + 80 && stats.PackedBytes <= stats.RawBytes + 80u,
            "W1 all 65,536 BF16 triggers raw fallback <= raw + 80 bytes");
        var decAll = new ushort[65536];
        LkvTsHeader hdrAll;
        Check(LoomKvTileStreamService.Decode(wireAll, outLen, null, decAll, decAll.Length, out hdrAll) == LkvStatus.Ok,
            "W1 decode all 65,536 BF16 bit patterns");
        Check(W1ArraysEqual(all65536, decAll, 65536), "W1 exact 0-ULP bit-identical roundtrip across ALL 65,536 BF16 patterns");

        // All-zero 128x128 hits exact 11/16 payload floor + 80B header = 22,608 B.
        var zeros = new ushort[16384];
        var desc128 = new LkvTsTileDesc { Rows = 128u, Cols = 128u, TileId = 1u, Generation = 11UL };
        var wire128 = new byte[LoomKvTileStreamService.MaxEncodedBytes(128u, 128u)];
        var dec128 = new ushort[16384];
        Check(LoomKvTileStreamService.Encode(zeros, in desc128, null, false, wire128, wire128.Length, out outLen, out stats) == LkvStatus.Ok,
            "W1 encode all-zero 128x128 tile");
        Check(!stats.UsedRawFallback && outLen == 22608 && stats.PayloadBytes == 22528u && stats.PriHits == 16384u && stats.SecHits == 0u && stats.RawHiEscapes == 0u,
            "W1 all-zero 128x128 hits exact 11/16 payload floor (22,608 B wire)");
        Check(LoomKvTileStreamService.Decode(wire128, outLen, null, dec128, dec128.Length, out hdrAll) == LkvStatus.Ok &&
            W1ArraysEqual(zeros, dec128, 16384), "W1 all-zero 128x128 0-ULP roundtrip");

        // All-0xFFFF qNaN 128x128.
        var allQnan = new ushort[16384];
        W1FillSentinel(allQnan, 0xFFFF);
        Check(LoomKvTileStreamService.Encode(allQnan, in desc128, null, false, wire128, wire128.Length, out outLen, out stats) == LkvStatus.Ok &&
            outLen == 22608, "W1 all-0xFFFF qNaN compresses to exact 22,608 B");
        Check(LoomKvTileStreamService.Decode(wire128, outLen, null, dec128, dec128.Length, out hdrAll) == LkvStatus.Ok &&
            W1ArraysEqual(allQnan, dec128, 16384), "W1 all-0xFFFF qNaN 0-ULP roundtrip");

        // Force raw fallback on all-zero tile.
        Check(LoomKvTileStreamService.Encode(zeros, in desc128, null, true, wire128, wire128.Length, out outLen, out stats) == LkvStatus.Ok &&
            stats.UsedRawFallback && outLen == 32768 + 80, "W1 forceRaw produces raw + 80 B wire frame");
        Check(LoomKvTileStreamService.Decode(wire128, outLen, null, dec128, dec128.Length, out hdrAll) == LkvStatus.Ok &&
            hdrAll.CodecMode == LoomKvTileStreamService.ModeRawBf16 && W1ArraysEqual(zeros, dec128, 16384),
            "W1 forceRaw roundtrips 0-ULP");

        // Synthetic skewed tile [MODEL_ASSUMPTION]: 6 dominant hi bytes, ~4% secondary, ~0.5% outliers.
        ulong rng = 0x123456789ABCDEF0UL;
        var skewed = new ushort[16384];
        byte[] domHi = { 0x3E, 0x3F, 0xBE, 0xBF, 0x3D, 0xBD };
        byte[] secHi = { 0x3C, 0xBC, 0x40, 0xC0, 0x3B, 0xBB, 0x41 };
        for (int i = 0; i < 16384; i++) {
            double u = W1Uniform01(ref rng);
            byte hi;
            if (u < 0.955) hi = domHi[W1SplitMix64(ref rng) % (ulong)domHi.Length];
            else if (u < 0.995) hi = secHi[W1SplitMix64(ref rng) % (ulong)secHi.Length];
            else hi = (byte)(0x42 + (W1SplitMix64(ref rng) % 40UL));
            byte lo = (byte)(W1SplitMix64(ref rng) & 0xFFUL);
            skewed[i] = (ushort)((hi << 8) | lo);
        }
        Check(LoomKvTileStreamService.Encode(skewed, in desc128, null, false, wire128, wire128.Length, out outLen, out stats) == LkvStatus.Ok &&
            !stats.UsedRawFallback && ((double)outLen / 32768.0) < 0.72,
            "W1 synthetic skewed BF16 compresses under 0.72x wire ratio");
        Check(LoomKvTileStreamService.Decode(wire128, outLen, null, dec128, dec128.Length, out hdrAll) == LkvStatus.Ok &&
            W1ArraysEqual(skewed, dec128, 16384), "W1 synthetic skewed BF16 0-ULP roundtrip");

        // Spread-20exp honest limit: 20 uniform hi bytes exceeds 14-symbol codebook.
        var spread20 = new ushort[16384];
        for (int i = 0; i < 16384; i++) {
            byte hi = (byte)(0x38 + (W1SplitMix64(ref rng) % 20UL));
            byte lo = (byte)(W1SplitMix64(ref rng) & 0xFFUL);
            spread20[i] = (ushort)((hi << 8) | lo);
        }
        Check(LoomKvTileStreamService.Encode(spread20, in desc128, null, false, wire128, wire128.Length, out outLen, out stats) == LkvStatus.Ok &&
            !stats.UsedRawFallback && ((double)outLen / 32768.0) > 0.85 && outLen < 32768 + 80,
            "W1 spread-20exp hits honest >0.85x ratio without exceeding raw+80");
        Check(LoomKvTileStreamService.Decode(wire128, outLen, null, dec128, dec128.Length, out hdrAll) == LkvStatus.Ok &&
            W1ArraysEqual(spread20, dec128, 16384), "W1 spread-20exp 0-ULP roundtrip");

        // Uniform random BF16 triggers raw fallback.
        var uniform = new ushort[16384];
        for (int i = 0; i < 16384; i++) uniform[i] = (ushort)(W1SplitMix64(ref rng) & 0xFFFFUL);
        Check(LoomKvTileStreamService.Encode(uniform, in desc128, null, false, wire128, wire128.Length, out outLen, out stats) == LkvStatus.Ok &&
            stats.UsedRawFallback && outLen == 32768 + 80, "W1 uniform-random BF16 falls back cleanly to raw+80");
        Check(LoomKvTileStreamService.Decode(wire128, outLen, null, dec128, dec128.Length, out hdrAll) == LkvStatus.Ok &&
            W1ArraysEqual(uniform, dec128, 16384), "W1 uniform-random BF16 0-ULP roundtrip");

        // Odd non-4-aligned tile shapes testing tail bits and alignment pads.
        uint[][] oddShapes = {
            new uint[] { 1u, 1u }, new uint[] { 1u, 3u }, new uint[] { 3u, 5u },
            new uint[] { 7u, 7u }, new uint[] { 1u, 17u }
        };
        bool oddOk = true;
        foreach (uint[] sh in oddShapes) {
            int n = (int)(sh[0] * sh[1]);
            var tile = new ushort[n];
            for (int i = 0; i < n; i++) tile[i] = (ushort)((0x3F00u) | (uint)(i & 0xFF));
            var dOdd = new LkvTsTileDesc { Rows = sh[0], Cols = sh[1], TileId = 9u, Generation = 3UL };
            var wOdd = new byte[LoomKvTileStreamService.MaxEncodedBytes(sh[0], sh[1])];
            var rOdd = new ushort[n];
            int lenOdd;
            LkvTsEncodeStats stOdd;
            LkvTsHeader hOdd;
            if (LoomKvTileStreamService.Encode(tile, in dOdd, null, false, wOdd, wOdd.Length, out lenOdd, out stOdd) != LkvStatus.Ok ||
                stOdd.PackedBytes > stOdd.RawBytes + 80u ||
                LoomKvTileStreamService.Decode(wOdd, lenOdd, null, rOdd, rOdd.Length, out hOdd) != LkvStatus.Ok ||
                !W1ArraysEqual(tile, rOdd, n)) {
                oddOk = false;
            }
        }
        Check(oddOk, "W1 odd non-4-aligned tile shapes roundtrip 0-ULP within raw+80");

        // Capacity and overflow checks.
        Check(LoomKvTileStreamService.MaxEncodedBytes(0u, 128u) == 0UL, "W1 MaxEncodedBytes rejects zero row");
        Check(LoomKvTileStreamService.MaxEncodedBytes(65536u, 65536u) == 0UL, "W1 MaxEncodedBytes rejects shape overflow");
        var sentWire = new byte[22608];
        W1FillSentinel(sentWire, 0xCC);
        Check(LoomKvTileStreamService.Encode(zeros, in desc128, null, false, sentWire, sentWire.Length - 1, out outLen, out stats) == LkvStatus.ErrBufTooSmall &&
            W1IsSentinel(sentWire, 0xCC), "W1 Encode undersized buffer fails closed leaving output untouched");
    }

    static void CheckTrackW1LoomKvFailClosedRollback()
    {
        // Build a compressed tile containing primary, secondary, and raw-hi escapes for rich corruption tests.
        const uint rows = 8u, cols = 8u;
        const int elems = 64;
        var tile = new ushort[elems];
        for (int i = 0; i < elems; i++) {
            byte hi;
            if (i < 48) hi = (byte)(0x30 + (i % 7));
            else if (i < 60) hi = (byte)(0x40 + (i % 7));
            else hi = (byte)(0x50 + (i - 60));
            tile[i] = (ushort)((hi << 8) | (byte)(i * 3));
        }
        LkvCodebook cb;
        Check(LoomKvTileStreamService.BuildCodebook(tile, out cb) == LkvStatus.Ok, "W1 corruption-test codebook built");
        var desc = new LkvTsTileDesc { Rows = rows, Cols = cols, TileId = 77u, Generation = 999UL };
        var goodWireFull = new byte[LoomKvTileStreamService.MaxEncodedBytes(rows, cols)];
        int goodLen;
        LkvTsEncodeStats st;
        Check(LoomKvTileStreamService.Encode(tile, in desc, cb, false, goodWireFull, goodWireFull.Length, out goodLen, out st) == LkvStatus.Ok &&
            !st.UsedRawFallback && st.SecHits > 0u && st.RawHiEscapes > 0u,
            "W1 corruption-test tile uses primary+secondary+raw escapes");
        var goodWire = new byte[goodLen];
        Buffer.BlockCopy(goodWireFull, 0, goodWire, 0, goodLen);

        Func<byte[], int, LkvTsExpected, LkvStatus> tryDecodeRollback = (buf, len, exp) => {
            var outBuf = new ushort[elems];
            W1FillSentinel(outBuf, 0xA5A5);
            LkvTsHeader hdr;
            LkvStatus rc = LoomKvTileStreamService.Decode(buf, len, exp, outBuf, outBuf.Length, out hdr);
            if (!W1IsSentinel(outBuf, 0xA5A5)) throw new Exception("W1 rollback violated: outBuf modified on error " + rc);
            return rc;
        };

        // Bad magic, version, header CRC.
        var mut = (byte[])goodWire.Clone(); mut[0] ^= 0xFF;
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadMagic, "W1 bad magic rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[4] = 2;
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadVersion, "W1 bad version rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[10] ^= 0x01;
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadHeaderCrc, "W1 bad header CRC-32C rejected atomically");

        // Re-CRC'd header field corruptions.
        mut = (byte[])goodWire.Clone(); W1WrU32Le(mut, 20, 1u); W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadFlags, "W1 nonzero reserved0 rejected atomically");
        mut = (byte[])goodWire.Clone(); W1WrU32Le(mut, 72, 1u); W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadFlags, "W1 nonzero reserved1 rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[6] |= 0x02; W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadFlags, "W1 unknown flag rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[7] = 9; W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadFlags, "W1 unknown codec mode rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[6] = 0x01; W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadFlags, "W1 raw flag + compressed mode mismatch rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[48 + 8] = mut[48]; W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrCodebookInvalid, "W1 duplicate codebook symbol in header rejected atomically");
        mut = (byte[])goodWire.Clone(); W1WrU32Le(mut, 32, 999u); W1WrU32Le(mut, 76, LoomKvTileStreamService.Crc32c(mut, 0, 76));
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrCorruptStream, "W1 rawBytes shape mismatch rejected atomically");

        // Expectations: shape, tile_id, ABA generation, codebook.
        Check(tryDecodeRollback(goodWire, goodWire.Length, new LkvTsExpected { CheckShape = true, Rows = 4u, Cols = 16u }) == LkvStatus.ErrShapeMismatch,
            "W1 shape expectation mismatch rejected atomically");
        Check(tryDecodeRollback(goodWire, goodWire.Length, new LkvTsExpected { CheckTileId = true, TileId = 78u }) == LkvStatus.ErrTileIdMismatch,
            "W1 tile_id expectation mismatch rejected atomically");
        Check(tryDecodeRollback(goodWire, goodWire.Length, new LkvTsExpected { CheckGeneration = true, Generation = 1000UL }) == LkvStatus.ErrAbaMismatch,
            "W1 ABA generation mismatch rejected atomically");
        LkvCodebook otherCb;
        var altTile = new ushort[16];
        for (int i = 0; i < 16; i++) altTile[i] = 0x7700;
        LoomKvTileStreamService.BuildCodebook(altTile, out otherCb);
        Check(tryDecodeRollback(goodWire, goodWire.Length, new LkvTsExpected { CheckCodebook = true, Codebook = otherCb }) == LkvStatus.ErrCodebookMismatch,
            "W1 codebook expectation mismatch rejected atomically");

        // Truncated header, truncated payload, trailing byte, small output buf, flipped payload byte.
        Check(tryDecodeRollback(goodWire, 40, null) == LkvStatus.ErrTruncated, "W1 truncated header rejected atomically");
        Check(tryDecodeRollback(goodWire, goodWire.Length - 1, null) == LkvStatus.ErrTruncated, "W1 truncated payload rejected atomically");
        var trailing = new byte[goodWire.Length + 1];
        Buffer.BlockCopy(goodWire, 0, trailing, 0, goodWire.Length);
        Check(tryDecodeRollback(trailing, trailing.Length, null) == LkvStatus.ErrTrailingBytes, "W1 trailing byte rejected atomically");
        var smallOut = new ushort[elems - 1];
        W1FillSentinel(smallOut, 0xA5A5);
        LkvTsHeader tmpH;
        Check(LoomKvTileStreamService.Decode(goodWire, goodWire.Length, null, smallOut, smallOut.Length, out tmpH) == LkvStatus.ErrBufTooSmall &&
            W1IsSentinel(smallOut, 0xA5A5), "W1 undersized output buffer rejected atomically");
        mut = (byte[])goodWire.Clone(); mut[80] ^= 0x01;
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrBadDigest, "W1 payload bit flip rejected via FNV-1a64 atomically");

        // Non-zero 4-byte alignment pad on sec stream (sec_sym_count=16 -> 6 bytes used, bytes 6..7 are pad).
        // For elems=64: lo=64B [0..63], pri=24B [64..87], sec=6B used aligned to 8B [88..95], raw=4B [96..99].
        // Wait: verify using header counts.
        LkvTsHeader validH;
        Check(LoomKvTileStreamService.InspectHeader(goodWire, goodWire.Length, null, out validH) == LkvStatus.Ok, "W1 inspect valid header ok");
        int secOff = 80 + 64 + 24;
        mut = (byte[])goodWire.Clone();
        mut[secOff + 7] = 0x01; // non-zero pad byte in sec sub-stream (since sec_sym_count=16 -> 6 used bytes)
        W1RecomputeHeaderCrcAndPayloadDigest(mut, mut.Length);
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrCorruptPad, "W1 non-zero 4B alignment pad rejected atomically");

        // Non-zero 3-bit tail bits on an odd-count tile (elems=13 -> raw=26B, lo=16B, pri=5B/8B -> 24B < 26B; top 1 bit of pri byte 4 unused).
        var tailTile = new ushort[13];
        for (int i = 0; i < 13; i++) tailTile[i] = (ushort)(0x3F00u | (uint)(i + 1));
        var tailDesc = new LkvTsTileDesc { Rows = 1u, Cols = 13u, TileId = 5u, Generation = 1UL };
        var tailWireFull = new byte[LoomKvTileStreamService.MaxEncodedBytes(1u, 13u)];
        int tailLen;
        LkvTsEncodeStats tailSt;
        Check(LoomKvTileStreamService.Encode(tailTile, in tailDesc, null, false, tailWireFull, tailWireFull.Length, out tailLen, out tailSt) == LkvStatus.Ok &&
            !tailSt.UsedRawFallback, "W1 tail-bit test tile compressed");
        var tailWire = new byte[tailLen];
        Buffer.BlockCopy(tailWireFull, 0, tailWire, 0, tailLen);
        tailWire[80 + 16 + 4] |= 0x80; // lo aligned to 16B, pri byte 4 bit 7 is unused tail bit
        W1RecomputeHeaderCrcAndPayloadDigest(tailWire, tailWire.Length);
        Check(tryDecodeRollback(tailWire, tailWire.Length, null) == LkvStatus.ErrCorruptPad, "W1 non-zero 3-bit tail bit rejected atomically");

        // Escape-count mismatch in primary stream (flip a non-escape pri code 0..6 -> 7 while re-CRC/re-FNV).
        mut = (byte[])goodWire.Clone();
        mut[80 + 64] |= 0x07; // element 0 pri code forced to 7 (escape)
        W1RecomputeHeaderCrcAndPayloadDigest(mut, mut.Length);
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrCorruptStream, "W1 primary escape-count mismatch rejected BEFORE writing outBuf");

        // Escape-count mismatch in secondary stream.
        mut = (byte[])goodWire.Clone();
        mut[secOff] |= 0x07; // first secondary sym forced to 7 (raw escape)
        W1RecomputeHeaderCrcAndPayloadDigest(mut, mut.Length);
        Check(tryDecodeRollback(mut, mut.Length, null) == LkvStatus.ErrCorruptStream, "W1 secondary escape-count mismatch rejected BEFORE writing outBuf");
    }

    static void CheckTrackW1LoomKvStoreTableAndLoadRing()
    {
        var tbl = new LkvStoreLengthTable();
        var ring = new LkvLoadRing();
        uint slot;
        ulong fence;

        Check(tbl.RecordPending(1u, 1UL, 0u, 80u, 0u, 0u, false, out slot) == LkvStatus.ErrInvalidArg, "W1 store table rejects rawBytes==0");
        Check(tbl.RecordPending(1u, 1UL, 100u, 79u, 0u, 0u, false, out slot) == LkvStatus.ErrInvalidArg, "W1 store table rejects packed<80");
        Check(tbl.RecordPending(1u, 1UL, 100u, 181u, 0u, 0u, false, out slot) == LkvStatus.ErrInvalidArg, "W1 store table rejects packed>raw+80");
        Check(tbl.RecordPending(10u, 5UL, 32768u, 22816u, 100u, 5u, false, out slot) == LkvStatus.Ok, "W1 store table records pending tile");
        Check(tbl.RecordPending(10u, 6UL, 32768u, 22816u, 100u, 5u, false, out slot) == LkvStatus.ErrInvalidArg, "W1 store table rejects duplicate live tile_id");

        LkvLenEntry entry;
        Check(tbl.QueryCommitted(10u, 5UL, out entry) == LkvStatus.ErrStallHazard && tbl.StallHazardsBlocked == 1UL,
            "W1 query on Pending tile blocks Store->Load stall hazard");
        Check(ring.EnqueueCopy(tbl, 10u, 5UL, out slot, out fence) == LkvStatus.ErrStallHazard &&
            ring.StallHazardsBlocked == 1UL && tbl.StallHazardsBlocked == 2UL,
            "W1 LoadRing refuses Pending tile with ErrStallHazard");
        Check(tbl.QueryCommitted(10u, 99UL, out entry) == LkvStatus.ErrAbaMismatch, "W1 store table rejects stale generation ABA mismatch");
        Check(tbl.QueryCommitted(999u, 1UL, out entry) == LkvStatus.ErrNotFound, "W1 store table returns NotFound for unknown tile");

        uint flushed;
        Check(tbl.FlushBatch(out flushed) == LkvStatus.Ok && flushed == 1u && tbl.ReadbackFences == 1UL && tbl.BatchesFlushed == 1UL,
            "W1 FlushBatch commits pending tile in 1 batched fence");
        Check(ring.EnqueueCopy(tbl, 10u, 5UL, out slot, out fence) == LkvStatus.Ok && slot == 0u && fence == 1UL,
            "W1 LoadRing enqueues committed tile on ord=1 COPY");
        Check(tbl.ReclaimConsumed() == 1u && tbl.Count == 0u, "W1 ReclaimConsumed frees consumed table slot");

        // Phase ordering & error guards.
        Check(ring.EnqueueCcs(out _, out _) == LkvStatus.ErrRingState, "W1 EnqueueCcs forbidden before COPY_READY");
        Check(ring.CompleteCopy(99UL) == LkvStatus.ErrFenceOrder, "W1 CompleteCopy rejects out-of-order fence");
        Check(ring.CompleteCopy(1UL) == LkvStatus.Ok, "W1 CompleteCopy transitions to COPY_READY");
        ulong ccsFence;
        Check(ring.EnqueueCcs(out slot, out ccsFence) == LkvStatus.Ok && slot == 0u && ccsFence == 1UL,
            "W1 EnqueueCcs transitions to CCS_IN_FLIGHT");
        Check(ring.CompleteCcs(99UL) == LkvStatus.ErrFenceOrder, "W1 CompleteCcs rejects out-of-order fence");
        uint retTile;
        ulong retGen;
        Check(ring.Retire(out retTile, out retGen) == LkvStatus.ErrRingState, "W1 Retire forbidden before CCS_READY");
        Check(ring.CompleteCcs(1UL) == LkvStatus.Ok, "W1 CompleteCcs transitions to CCS_READY");
        Check(ring.Retire(out retTile, out retGen) == LkvStatus.Ok && retTile == 10u && retGen == 5UL,
            "W1 Retire returns tile metadata and frees slot");
        Check(ring.Retire(out _, out _) == LkvStatus.ErrRingEmpty, "W1 Retire rejects empty ring");
        Check(ring.IsDrained() && ring.Audit() == LkvStatus.Ok, "W1 ring drained and audit Ok");

        // Table full check (64 entries).
        tbl.Init();
        bool fillTblOk = true;
        for (uint i = 0u; i < 64u; i++) {
            if (tbl.RecordPending(100u + i, 1UL, 1024u, 800u, 1u, 0u, false, out slot) != LkvStatus.Ok) fillTblOk = false;
        }
        Check(fillTblOk && tbl.Count == 64u && tbl.PendingCount == 64u, "W1 store table fills all 64 pending slots");
        Check(tbl.RecordPending(999u, 1UL, 1024u, 800u, 1u, 0u, false, out slot) == LkvStatus.ErrTableFull,
            "W1 store table rejects 65th entry with ErrTableFull");

        // Ring full check (4 active slots).
        tbl.Init();
        ring.Init();
        for (uint i = 0u; i < 5u; i++) tbl.RecordPending(200u + i, 1UL, 1024u, 800u, 0u, 0u, false, out _);
        tbl.FlushBatch(out flushed);
        bool fillRingOk = true;
        for (uint i = 0u; i < 4u; i++) {
            if (ring.EnqueueCopy(tbl, 200u + i, 1UL, out _, out _) != LkvStatus.Ok) fillRingOk = false;
        }
        Check(fillRingOk && ring.ActiveCount == 4u && ring.Audit() == LkvStatus.Ok, "W1 ring fills all 4 active COPY_IN_FLIGHT slots");
        Check(ring.EnqueueCopy(tbl, 204u, 1UL, out _, out _) == LkvStatus.ErrRingFull, "W1 ring rejects 5th active slot with ErrRingFull");
        Check(ring.CompleteCopy(0UL) == LkvStatus.ErrInvalidArg, "W1 CompleteCopy rejects fence==0");
        Check(ring.CompleteCcs(0UL) == LkvStatus.ErrInvalidArg, "W1 CompleteCcs rejects fence==0");
        Check(tbl.MarkConsumed(999u, 1UL) == LkvStatus.ErrNotFound, "W1 MarkConsumed returns NotFound for unknown tile");

        // 10,000-tile wraparound stress (2,500 wraps, batch size 32 -> 313 batched readback fences).
        tbl.Init();
        ring.Init();
        const uint totalTiles = 10000u;
        const uint batchSize = 32u;
        bool stressOk = true;
        uint nextToRecord = 0u;
        uint nextToEnqueue = 0u;
        uint committedReady = 0u;
        ulong pendingCopyFence = 0UL;
        bool hasPendingCopy = false;
        ulong pendingCcsFence = 0UL;
        bool hasPendingCcs = false;
        uint retired = 0u;

        while (retired < totalTiles) {
            if (committedReady == 0u && nextToRecord < totalTiles) {
                tbl.ReclaimConsumed();
                uint wave = Math.Min(batchSize, totalTiles - nextToRecord);
                for (uint w = 0u; w < wave; w++) {
                    uint tid = nextToRecord + w;
                    if (tbl.RecordPending(tid, tid + 1UL, 32768u, 22816u, 10u, 1u, false, out _) != LkvStatus.Ok) {
                        stressOk = false;
                        break;
                    }
                }
                uint fCount;
                if (tbl.FlushBatch(out fCount) != LkvStatus.Ok || fCount != wave) stressOk = false;
                nextToRecord += wave;
                committedReady += wave;
            }
            if (hasPendingCcs) {
                if (ring.CompleteCcs(pendingCcsFence) != LkvStatus.Ok) stressOk = false;
                hasPendingCcs = false;
                uint rTid;
                ulong rGen;
                if (ring.Retire(out rTid, out rGen) != LkvStatus.Ok || rTid != retired || rGen != retired + 1UL) stressOk = false;
                retired += 1u;
            }
            if (hasPendingCopy) {
                if (ring.CompleteCopy(pendingCopyFence) != LkvStatus.Ok) stressOk = false;
                hasPendingCopy = false;
                if (ring.EnqueueCcs(out _, out pendingCcsFence) != LkvStatus.Ok) stressOk = false;
                hasPendingCcs = true;
            }
            if (committedReady > 0u && ring.ActiveCount < 4u) {
                if (ring.EnqueueCopy(tbl, nextToEnqueue, nextToEnqueue + 1UL, out _, out pendingCopyFence) != LkvStatus.Ok) stressOk = false;
                hasPendingCopy = true;
                nextToEnqueue += 1u;
                committedReady -= 1u;
            }
            ring.SampleOverlap();
            if ((retired % 500u) == 0u && ring.Audit() != LkvStatus.Ok) stressOk = false;
        }
        Check(stressOk && ring.IsDrained() && ring.Audit() == LkvStatus.Ok &&
            ring.TilesRetired == 10000UL && tbl.ReadbackFences == 313UL &&
            ring.OverlapTicks > 9000UL && ring.BlockingStalls == 0UL,
            "W1 10,000-tile 4-buffer load-ring stress: 313 fences, >9000 overlap ticks, 0 stalls, drained");
    }

    static void CheckTrackW1LoomKvFragPackBijection()
    {
        LkvFragPackMode[] modes = { LkvFragPackMode.Row8x8, LkvFragPackMode.Vnni8x8, LkvFragPackMode.Row8x8Swz };
        var rowTile = new ushort[16384];
        for (int r = 0; r < 128; r++) {
            for (int c = 0; c < 128; c++) {
                rowTile[r * 128 + c] = (ushort)(((0x3E + ((r + c) % 5)) << 8) | ((r * 7 + c * 3) & 0xFF));
            }
        }
        var rowDesc = new LkvTsTileDesc { Rows = 128u, Cols = 128u, TileId = 1u, Generation = 1UL };
        var rowEnc = LoomKvTileStreamService.EncodeTile(rowTile, in rowDesc);
        Check(rowEnc.Succeeded && !rowEnc.Stats.UsedRawFallback, "W1 FragPack baseline row-major encode ok");

        foreach (LkvFragPackMode mode in modes) {
            LkvFragPackMeta meta;
            Check(LoomKvTileStreamService.FragPackInitMeta(mode, out meta) == LkvStatus.Ok &&
                meta.Rows == 128u && meta.Cols == 128u && meta.TotalElems == 16384u &&
                meta.TileBytes == 32768u && meta.BlockElems == 64u && meta.RowBlkStrideElems == 1024u,
                "W1 FragPack meta valid for " + mode);

            var seen = new bool[16384];
            bool bijOk = true;
            for (uint r = 0u; r < 128u; r++) {
                for (uint c = 0u; c < 128u; c++) {
                    LkvFragPackCoord coord;
                    uint invR, invC;
                    if (LoomKvTileStreamService.FragPackMapFwd(mode, r, c, out coord) != LkvStatus.Ok ||
                        coord.LinearIdx >= 16384u || seen[coord.LinearIdx] ||
                        LoomKvTileStreamService.FragPackMapInv(mode, coord.LinearIdx, out invR, out invC) != LkvStatus.Ok ||
                        invR != r || invC != c ||
                        coord.ByteOffset != coord.LinearIdx * 2u) {
                        bijOk = false;
                        break;
                    }
                    seen[coord.LinearIdx] = true;
                    if (mode == LkvFragPackMode.Row8x8Swz && coord.PhysBlockCol != (coord.BlockCol ^ coord.BlockRow))
                        bijOk = false;
                }
            }
            Check(bijOk, "W1 FragPack exhaustive 16,384-coord bijection for " + mode);

            var packed = new ushort[16384];
            var unpacked = new ushort[16384];
            Check(LoomKvTileStreamService.FragPackPackTile(mode, rowTile, 16384, packed, 16384) == LkvStatus.Ok &&
                LoomKvTileStreamService.FragPackUnpackTile(mode, packed, 16384, unpacked, 16384) == LkvStatus.Ok &&
                W1ArraysEqual(rowTile, unpacked, 16384),
                "W1 FragPack pack/unpack 0-ULP roundtrip for " + mode);

            var fragEnc = LoomKvTileStreamService.EncodeTile(packed, in rowDesc);
            Check(fragEnc.Succeeded && fragEnc.Stats.PackedBytes == rowEnc.Stats.PackedBytes,
                "W1 FragPack permutation preserves exact LoomKV packedBytes for " + mode);
        }

        // VNNI pair adjacency check & XOR swizzle coordinate checks.
        LkvFragPackCoord c0, c1, swz;
        LoomKvTileStreamService.FragPackMapFwd(LkvFragPackMode.Vnni8x8, 0u, 0u, out c0);
        LoomKvTileStreamService.FragPackMapFwd(LkvFragPackMode.Vnni8x8, 1u, 0u, out c1);
        Check(c0.LinearIdx == 0u && c1.LinearIdx == 1u && c0.VnniHalf == 0u && c1.VnniHalf == 1u,
            "W1 FragPack VNNI_8X8 packs even/odd rows into adjacent 16-bit halves");
        LoomKvTileStreamService.FragPackMapFwd(LkvFragPackMode.Row8x8Swz, 16u, 24u, out swz);
        Check(swz.BlockRow == 2u && swz.BlockCol == 3u && swz.PhysBlockCol == 1u && swz.BlockId == 33u,
            "W1 FragPack ROW_8X8_SWZ computes XOR column-block swizzle (2^3=1)");
        Check(LoomKvTileStreamService.FragPackMapFwd(LkvFragPackMode.Row8x8, 0u, 128u, out _) == LkvStatus.ErrBounds,
            "W1 FragPack forward bounds check rejects col=128");
        Check(LoomKvTileStreamService.FragPackMapFwd(LkvFragPackMode.Row8x8, 128u, 0u, out _) == LkvStatus.ErrBounds,
            "W1 FragPack forward bounds check rejects row=128");
        Check(LoomKvTileStreamService.FragPackMapInv(LkvFragPackMode.Row8x8, 16384u, out _, out _) == LkvStatus.ErrBounds,
            "W1 FragPack inverse bounds check rejects idx=16384");
        Check(LoomKvTileStreamService.FragPackInitMeta((LkvFragPackMode)99, out _) == LkvStatus.ErrInvalidArg,
            "W1 FragPack rejects invalid mode");
        var smallBuf = new ushort[100];
        Check(LoomKvTileStreamService.FragPackPackTile(LkvFragPackMode.Row8x8, rowTile, 100, smallBuf, 100) == LkvStatus.ErrBufTooSmall,
            "W1 FragPack PackTile rejects undersized buffer");
        Check(LoomKvTileStreamService.FragPackUnpackTile(LkvFragPackMode.Row8x8, rowTile, 100, smallBuf, 100) == LkvStatus.ErrBufTooSmall,
            "W1 FragPack UnpackTile rejects undersized buffer");
        Check(LoomKvTileStreamService.FragPackPackTile(LkvFragPackMode.Row8x8, rowTile, 16384, rowTile, 16384) == LkvStatus.ErrInvalidArg,
            "W1 FragPack PackTile rejects aliased in/out buffers");
        Check(LoomKvTileStreamService.FragPackUnpackTile(LkvFragPackMode.Row8x8, rowTile, 16384, rowTile, 16384) == LkvStatus.ErrInvalidArg,
            "W1 FragPack UnpackTile rejects aliased in/out buffers");
    }

    static void CheckTrackW1BigRabbitGpuProfilesAndVmmPool()
    {
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.Ok) == "BR_OK", "W1 BR status Ok");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrInvalidArg) == "BR_ERR_INVALID_ARG", "W1 BR status InvalidArg");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrUninitialized) == "BR_ERR_UNINITIALIZED", "W1 BR status Uninitialized");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrOverflow) == "BR_ERR_OVERFLOW", "W1 BR status Overflow");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrBudgetExceeded) == "BR_ERR_BUDGET_EXCEEDED", "W1 BR status BudgetExceeded");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrQuotaExceeded) == "BR_ERR_QUOTA_EXCEEDED", "W1 BR status QuotaExceeded");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrOom) == "BR_ERR_OOM", "W1 BR status Oom");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrPinnedEviction) == "BR_ERR_PINNED_EVICTION", "W1 BR status PinnedEviction");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrEvictionDisallowed) == "BR_ERR_EVICTION_DISALLOWED", "W1 BR status EvictionDisallowed");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrVaOverlap) == "BR_ERR_VA_OVERLAP", "W1 BR status VaOverlap");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrRangeTableFull) == "BR_ERR_RANGE_TABLE_FULL", "W1 BR status RangeTableFull");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrRangeNotFound) == "BR_ERR_RANGE_NOT_FOUND", "W1 BR status RangeNotFound");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrAbaMismatch) == "BR_ERR_ABA_MISMATCH", "W1 BR status AbaMismatch");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrDoubleFree) == "BR_ERR_DOUBLE_FREE", "W1 BR status DoubleFree");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrLeakDetected) == "BR_ERR_LEAK_DETECTED", "W1 BR status LeakDetected");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrInvariantBroken) == "BR_ERR_INVARIANT_BROKEN", "W1 BR status InvariantBroken");
        Check(BigRabbitCodaPlannerService.StatusStr(BrStatus.ErrBadState) == "BR_ERR_BAD_STATE", "W1 BR status BadState");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.Ok) == "CODA_OK", "W1 Coda status Ok");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrInvalidArg) == "CODA_ERR_INVALID_ARG", "W1 Coda status InvalidArg");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrUninitialized) == "CODA_ERR_UNINITIALIZED", "W1 Coda status Uninitialized");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrOverflow) == "CODA_ERR_OVERFLOW", "W1 Coda status Overflow");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrInvalidHybridLayout) == "CODA_ERR_INVALID_HYBRID_LAYOUT", "W1 Coda status InvalidHybridLayout");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrGdnEvictForbidden) == "CODA_ERR_GDN_EVICT_FORBIDDEN", "W1 Coda status GdnEvictForbidden");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrUnalignedGdnSegment) == "CODA_ERR_UNALIGNED_GDN_SEGMENT", "W1 Coda status UnalignedGdnSegment");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrSwaRingPinned) == "CODA_ERR_SWA_RING_PINNED", "W1 Coda status SwaRingPinned");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrSlabFull) == "CODA_ERR_SLAB_FULL", "W1 Coda status SlabFull");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrSlotTableFull) == "CODA_ERR_SLOT_TABLE_FULL", "W1 Coda status SlotTableFull");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrPageNotFound) == "CODA_ERR_PAGE_NOT_FOUND", "W1 Coda status PageNotFound");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrPageNotOffloaded) == "CODA_ERR_PAGE_NOT_OFFLOADED", "W1 Coda status PageNotOffloaded");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrTruncatedPage) == "CODA_ERR_TRUNCATED_PAGE", "W1 Coda status TruncatedPage");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrIntegrityMismatch) == "CODA_ERR_INTEGRITY_MISMATCH", "W1 Coda status IntegrityMismatch");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrAbaMismatch) == "CODA_ERR_ABA_MISMATCH", "W1 Coda status AbaMismatch");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrScratchTooSmall) == "CODA_ERR_SCRATCH_TOO_SMALL", "W1 Coda status ScratchTooSmall");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrNonFinite) == "CODA_ERR_NON_FINITE", "W1 Coda status NonFinite");
        Check(BigRabbitCodaPlannerService.StatusStr(CodaStatus.ErrGdnStateCorrupted) == "CODA_ERR_GDN_STATE_CORRUPTED", "W1 Coda status GdnStateCorrupted");

        BrGpuProfile b580, b50, b60, b70;
        Check(BigRabbitCodaPlannerService.GetGpuProfile(BrGpuSku.B580_12GiB, out b580) == BrStatus.Ok &&
            b580.TotalVramMib == 12288u && b580.K2RedHeadroomMib == 640u && b580.RawPages == 3072u && b580.UsablePages == 2912u &&
            b580.ProvenanceTag == "[MODEL_ASSUMPTION]", "W1 BigRabbit B580 12 GiB profile matches K2 RED 640 MiB headroom");
        Check(BigRabbitCodaPlannerService.GetGpuProfile(BrGpuSku.B50_16GiB, out b50) == BrStatus.Ok &&
            b50.TotalVramMib == 16384u && b50.K2RedHeadroomMib == 640u && b50.RawPages == 4096u && b50.UsablePages == 3936u,
            "W1 BigRabbit B50 16 GiB profile matches K2 RED 640 MiB headroom");
        Check(BigRabbitCodaPlannerService.GetGpuProfile(BrGpuSku.B60_24GiB, out b60) == BrStatus.Ok &&
            b60.TotalVramMib == 24576u && b60.K2RedHeadroomMib == 1536u && b60.RawPages == 6144u && b60.UsablePages == 5760u,
            "W1 BigRabbit B60 24 GiB profile matches K2 RED 1536 MiB headroom");
        Check(BigRabbitCodaPlannerService.GetGpuProfile(BrGpuSku.B70_32GiB, out b70) == BrStatus.Ok &&
            b70.TotalVramMib == 32768u && b70.K2RedHeadroomMib == 1536u && b70.RawPages == 8192u && b70.UsablePages == 7808u,
            "W1 BigRabbit B70 32 GiB profile matches K2 RED 1536 MiB headroom");
        Check(BigRabbitCodaPlannerService.GetGpuProfile((BrGpuSku)99, out _) == BrStatus.ErrInvalidArg,
            "W1 BigRabbit rejects invalid GPU SKU");

        // Init validation.
        var pool = new BigRabbitVmmPool();
        var badCfg = new BrPoolConfig {
            TotalPages = 16u, PageBytes = 4096u * 1024u, KvVaCap = 32u, ExpertVaCap = 32u, RangeCap = 8u,
            InitialKvQuota = 8u, InitialExpertQuota = 8u,
            KvVaBaseBytes = BigRabbitCodaPlannerService.DefaultKvVaBase,
            ExpertVaBaseBytes = BigRabbitCodaPlannerService.DefaultKvVaBase // overlapping!
        };
        Check(pool.Init(in badCfg) == BrStatus.ErrVaOverlap, "W1 VMM pool rejects overlapping VA arenas");
        badCfg.ExpertVaBaseBytes = BigRabbitCodaPlannerService.DefaultExpertVaBase;
        badCfg.InitialKvQuota = 10u;
        Check(pool.Init(in badCfg) == BrStatus.ErrBudgetExceeded, "W1 VMM pool rejects quota sum > totalPages");
        badCfg.InitialKvQuota = 8u;
        badCfg.PageBytes = 6144u; // non-pow2
        Check(pool.Init(in badCfg) == BrStatus.ErrInvalidArg, "W1 VMM pool rejects non-power-of-two slab size");

        // Valid pool lifecycle + atomicity digests + offset==0 + zero-copy transfer.
        var cfg = new BrPoolConfig {
            TotalPages = 32u, PageBytes = 4u * 1024u * 1024u, KvVaCap = 48u, ExpertVaCap = 48u, RangeCap = 16u,
            InitialKvQuota = 16u, InitialExpertQuota = 16u,
            KvVaBaseBytes = BigRabbitCodaPlannerService.DefaultKvVaBase,
            ExpertVaBaseBytes = BigRabbitCodaPlannerService.DefaultExpertVaBase
        };
        Check(pool.Init(in cfg) == BrStatus.Ok, "W1 VMM pool init ok");

        var kvVa = new uint[4];
        var kvGen = new ulong[4];
        Check(pool.AllocPages(BrArena.Kv, 4u, 100u, false, kvVa, kvGen) == BrStatus.Ok, "W1 alloc 4 KV pages");
        Check(pool.SetPagePinned(BrArena.Kv, kvVa[0], kvGen[0], true) == BrStatus.Ok, "W1 pin KV page 0");
        Check(pool.FreePage(BrArena.Kv, kvVa[0], kvGen[0]) == BrStatus.ErrPinnedEviction, "W1 refuse freeing pinned page");
        Check(pool.FreePage(BrArena.Kv, kvVa[1], kvGen[1] + 99UL) == BrStatus.ErrAbaMismatch, "W1 refuse freeing with stale generation");
        Check(pool.FreePage(BrArena.Kv, kvVa[1], kvGen[1]) == BrStatus.Ok, "W1 free unpinned KV page 1");
        Check(pool.FreePage(BrArena.Kv, kvVa[1], kvGen[1]) == BrStatus.ErrDoubleFree, "W1 refuse double free");

        // Contiguous range + explicit VA overlap refusal.
        BrRangeHandle rh1, rh2;
        Check(pool.AllocRange(BrArena.Expert, 4u, 200u, false, out rh1) == BrStatus.Ok, "W1 alloc contiguous Expert range");
        ulong dBefore = pool.StateDigest();
        Check(pool.MapExplicitRange(BrArena.Expert, rh1.VaStart + 1u, 2u, 201u, false, out rh2) == BrStatus.ErrVaOverlap &&
            pool.StateDigest() == dBefore, "W1 explicit overlapping range fails closed with identical StateDigest");
        Check(pool.MapExplicitRange(BrArena.Expert, 20u, 3u, 201u, true, out rh2) == BrStatus.Ok, "W1 map pinned explicit Expert range");
        Check(pool.FreeRange(in rh2) == BrStatus.ErrPinnedEviction, "W1 refuse freeing pinned range");

        // Repartition fail-closed atomicity checks.
        dBefore = pool.StateDigest();
        BrRepartitionStats repStats;
        Check(pool.Repartition(30u, 10u, true, out repStats) == BrStatus.ErrBudgetExceeded && pool.StateDigest() == dBefore,
            "W1 Repartition budget overflow fails atomically");
        Check(pool.Repartition(0u, 32u, true, out repStats) == BrStatus.ErrPinnedEviction && pool.StateDigest() == dBefore,
            "W1 Repartition below pinned KV floor fails atomically");
        Check(pool.Repartition(1u, 31u, false, out repStats) == BrStatus.ErrEvictionDisallowed && pool.StateDigest() == dBefore,
            "W1 Repartition disallow-evict fails atomically");
        Check(pool.Repartition(2u, 30u, true, out repStats) == BrStatus.Ok && repStats.EvictedKvPages == 1u &&
            repStats.PausedKvPages == 1u && repStats.VramBytesCopied == 0UL,
            "W1 Repartition pauses surplus KV page with 0 bytes copied");

        // Zero-copy physical slab transfer preserves exact phys_id and offset==0.
        uint srcPidBefore = pool.GetVaMapping(BrArena.Kv, kvVa[3]);
        var xferPids = new uint[1];
        var xferVas = new uint[1];
        var xferGens = new ulong[1];
        BrTransferStats xferStats;
        // Verify evicted page cannot be touched while live page can.
        Check(pool.TouchPage(BrArena.Kv, kvVa[2], kvGen[2]) == BrStatus.ErrRangeNotFound &&
            pool.TouchPage(BrArena.Kv, kvVa[3], kvGen[3]) == BrStatus.Ok,
            "W1 TouchPage rejects evicted KV page and accepts live KV page");
        Check(pool.TransferZeroCopy(BrArena.Kv, BrArena.Expert, 1u, 300u, xferPids, xferVas, xferGens, out xferStats) == BrStatus.Ok &&
            xferPids[0] == srcPidBefore && pool.GetPhysPageCopy(xferPids[0]).MapOffsetBytes == 0u &&
            xferStats.VramBytesCopied == 0UL && pool.TotalVramBytesCopied == 0UL,
            "W1 TransferZeroCopy moves exact same phys_id with offset==0 and 0 VRAM bytes copied");

        // Check pinned Expert transfer refusal & Expert->KV zero-copy transfer.
        ulong exPinBefore = pool.StateDigest();
        Check(pool.TransferZeroCopy(BrArena.Expert, BrArena.Kv, 6u, 301u, null, null, null, out xferStats) == BrStatus.ErrPinnedEviction &&
            pool.StateDigest() == exPinBefore, "W1 TransferZeroCopy refuses evicting pinned Expert range atomically");
        var exBackPids = new uint[1];
        var exBackVas = new uint[1];
        var exBackGens = new ulong[1];
        Check(pool.TransferZeroCopy(BrArena.Expert, BrArena.Kv, 1u, 302u, exBackPids, exBackVas, exBackGens, out xferStats) == BrStatus.Ok &&
            xferStats.VramBytesCopied == 0UL && pool.GetPhysPageCopy(exBackPids[0]).MapOffsetBytes == 0u,
            "W1 TransferZeroCopy Expert->KV succeeds with 0 copy and offset==0");
        pool.FreePage(BrArena.Kv, exBackVas[0], exBackGens[0]);

        // Leak-checked teardown catches leaks without destroying pool.
        BrTeardownReport td;
        Check(pool.Teardown(out td) == BrStatus.ErrLeakDetected && td.LeakedKvPages > 0u && td.LeakedExpertPages > 0u && pool.Initialized,
            "W1 Teardown catches leaked pages and leaves pool intact");

        // Clean up and verify full conservation.
        pool.SetPagePinned(BrArena.Kv, kvVa[0], kvGen[0], false);
        pool.FreePage(BrArena.Kv, kvVa[0], kvGen[0]);
        pool.FreePage(BrArena.Expert, xferVas[0], xferGens[0]);
        pool.FreeRange(in rh1);
        pool.SetRangePinned(in rh2, false);
        pool.FreeRange(in rh2);
        BrInvariantReport inv;
        Check(pool.Audit(out inv) == BrStatus.Ok && inv.NonzeroMapOffsets == 0u && inv.DuplicateMappings == 0u &&
            inv.OverlappingRanges == 0u && inv.VramBytesCopied == 0UL && inv.FreePages == inv.TotalPages,
            "W1 VMM pool Audit confirms exact conservation and zero Trap #2 violations");
        Check(pool.Teardown(out td) == BrStatus.Ok && td.FreePagesConserved == 32u &&
            td.LeakedKvPages == 0u && td.LeakedExpertPages == 0u && td.LeakedActiveRanges == 0u &&
            td.TotalVramBytesCopied == 0UL, "W1 VMM pool clean Teardown confirms zero leaks");

        // 4,800 randomized ops across all 4 SKU usable-page geometries (1,200 each).
        BrGpuSku[] skus = { BrGpuSku.B580_12GiB, BrGpuSku.B50_16GiB, BrGpuSku.B60_24GiB, BrGpuSku.B70_32GiB };
        ulong rng = 0xCAFEBABE12345678UL;
        bool randOk = true;
        foreach (BrGpuSku sku in skus) {
            BrGpuProfile prof;
            BigRabbitCodaPlannerService.GetGpuProfile(sku, out prof);
            var sp = new BigRabbitVmmPool();
            var scfg = new BrPoolConfig {
                TotalPages = prof.UsablePages,
                PageBytes = prof.PageBytes,
                KvVaCap = prof.UsablePages + 256u,
                ExpertVaCap = prof.UsablePages + 256u,
                RangeCap = 64u,
                InitialKvQuota = prof.UsablePages / 2u,
                InitialExpertQuota = prof.UsablePages - (prof.UsablePages / 2u),
                KvVaBaseBytes = BigRabbitCodaPlannerService.DefaultKvVaBase,
                ExpertVaBaseBytes = BigRabbitCodaPlannerService.DefaultExpertVaBase
            };
            if (sp.Init(in scfg) != BrStatus.Ok) randOk = false;

            var liveKvVa = new List<uint>();
            var liveKvGen = new List<ulong>();
            var liveExVa = new List<uint>();
            var liveExGen = new List<ulong>();
            for (int op = 0; op < 1200; op++) {
                ulong choice = W1SplitMix64(ref rng) % 5UL;
                if (choice == 0UL) {
                    uint cnt = (uint)(1UL + (W1SplitMix64(ref rng) % 8UL));
                    var va = new uint[cnt];
                    var gn = new ulong[cnt];
                    if (sp.AllocPages(BrArena.Kv, cnt, (uint)op, false, va, gn) == BrStatus.Ok) {
                        for (int k = 0; k < (int)cnt; k++) { liveKvVa.Add(va[k]); liveKvGen.Add(gn[k]); }
                    }
                } else if (choice == 1UL) {
                    uint cnt = (uint)(1UL + (W1SplitMix64(ref rng) % 8UL));
                    var va = new uint[cnt];
                    var gn = new ulong[cnt];
                    if (sp.AllocPages(BrArena.Expert, cnt, (uint)op, false, va, gn) == BrStatus.Ok) {
                        for (int k = 0; k < (int)cnt; k++) { liveExVa.Add(va[k]); liveExGen.Add(gn[k]); }
                    }
                } else if (choice == 2UL && liveKvVa.Count > 0) {
                    int idx = (int)(W1SplitMix64(ref rng) % (ulong)liveKvVa.Count);
                    sp.FreePage(BrArena.Kv, liveKvVa[idx], liveKvGen[idx]);
                    liveKvVa.RemoveAt(idx); liveKvGen.RemoveAt(idx);
                } else if (choice == 3UL && liveExVa.Count > 0) {
                    int idx = (int)(W1SplitMix64(ref rng) % (ulong)liveExVa.Count);
                    sp.FreePage(BrArena.Expert, liveExVa[idx], liveExGen[idx]);
                    liveExVa.RemoveAt(idx); liveExGen.RemoveAt(idx);
                } else {
                    uint newKv = (uint)(W1SplitMix64(ref rng) % (ulong)(prof.UsablePages + 1u));
                    sp.Repartition(newKv, prof.UsablePages - newKv, false, out _);
                }
                if ((op % 200) == 199) {
                    BrInvariantReport sInv;
                    if (sp.Audit(out sInv) != BrStatus.Ok || sInv.NonzeroMapOffsets != 0u ||
                        sInv.DuplicateMappings != 0u || sInv.OverlappingRanges != 0u || sInv.VramBytesCopied != 0UL) {
                        randOk = false;
                    }
                }
            }
            for (int k = 0; k < liveKvVa.Count; k++) sp.FreePage(BrArena.Kv, liveKvVa[k], liveKvGen[k]);
            for (int k = 0; k < liveExVa.Count; k++) sp.FreePage(BrArena.Expert, liveExVa[k], liveExGen[k]);
            BrTeardownReport sTd;
            if (sp.Teardown(out sTd) != BrStatus.Ok || sTd.TotalVramBytesCopied != 0UL || sTd.FreePagesConserved != prof.UsablePages)
                randOk = false;
        }
        Check(randOk, "W1 4,800 randomized VMM ops across B580/B50/B60/B70: 0 overlaps, 0 nonzero offsets, 0 bytes copied, 0 leaks");
    }

    static void CheckTrackW1BigRabbitMoePolicyAndRls()
    {
        Check(Math.Abs(BigRabbitMoePolicy.ExpectedUniqueExperts(128u, 8u, 0u)) < 1e-12, "W1 U(0) == 0");
        Check(Math.Abs(BigRabbitMoePolicy.ExpectedUniqueExperts(128u, 8u, 1u) - 8.0) < 1e-12, "W1 U(1) == k");
        Check(Math.Abs(BigRabbitMoePolicy.ExpectedUniqueExperts(16u, 16u, 5u) - 16.0) < 1e-12, "W1 U(B) == E when k == E");
        Check(BigRabbitMoePolicy.ExpectedUniqueExperts(128u, 8u, 8u) > BigRabbitMoePolicy.ExpectedUniqueExperts(128u, 8u, 4u),
            "W1 U(B) strictly increases with batch size B");

        // 16 GiB near-cliff synthetic [MODEL_ASSUMPTION].
        BrGpuProfile b50;
        BigRabbitCodaPlannerService.GetGpuProfile(BrGpuSku.B50_16GiB, out b50);
        var cfg16 = new BrMoeModelConfig {
            TotalPages = b50.UsablePages, MinExpertPages = 256u, TotalExpertPages = 4096u,
            NumExperts = 128u, ActiveExperts = 8u, MaxBatch = 64u, KvPagesPerToken = 0.015625
        };
        var pol = new BigRabbitMoePolicy();
        Check(pol.Init(in cfg16, 1.4, 5.6, 0.98, 10.0) == BrStatus.Ok, "W1 MoE policy init ok");
        BrBatchRec dyn, stat50;
        Check(pol.OptimizeBatchSize(8192u, 64u, out dyn) == BrStatus.Ok, "W1 MoE dynamic batch optimization ok");
        Check(pol.PredictStaticSplit(b50.UsablePages / 2u, b50.UsablePages / 2u, 8192u, 64u, out stat50) == BrStatus.Ok,
            "W1 MoE static 50/50 baseline ok");
        Check(dyn.BestBatch > 1u && dyn.BestBatch < dyn.MaxFeasibleBatch &&
            dyn.BestTps > dyn.SerialTps && dyn.BestTps > dyn.MaxBatchTps && dyn.BestTps > stat50.BestTps,
            "W1 BigRabbit 16 GiB interior B* beats serial, naive max batch, and static 50/50 split");

        // Deeply offloaded 64 GiB-expert regime: B* and TPS(B*) rise strictly across B580 < B50 < B60 < B70.
        BrGpuSku[] skus = { BrGpuSku.B580_12GiB, BrGpuSku.B50_16GiB, BrGpuSku.B60_24GiB, BrGpuSku.B70_32GiB };
        uint prevB = 0u;
        double prevTps = 0.0;
        bool monoOk = true;
        foreach (BrGpuSku sku in skus) {
            BrGpuProfile p;
            BigRabbitCodaPlannerService.GetGpuProfile(sku, out p);
            var deepCfg = new BrMoeModelConfig {
                TotalPages = p.UsablePages, MinExpertPages = 256u, TotalExpertPages = 16384u,
                NumExperts = 128u, ActiveExperts = 8u, MaxBatch = 128u, KvPagesPerToken = 0.015625
            };
            var dp = new BigRabbitMoePolicy();
            BrBatchRec rec;
            if (dp.Init(in deepCfg, 1.4, 5.6, 0.98, 10.0) != BrStatus.Ok ||
                dp.OptimizeBatchSize(8192u, 128u, out rec) != BrStatus.Ok ||
                rec.BestBatch <= prevB || rec.BestTps <= prevTps) {
                monoOk = false;
            } else {
                prevB = rec.BestBatch;
                prevTps = rec.BestTps;
            }
        }
        Check(monoOk, "W1 deeply offloaded regime: B* and TPS(B*) strictly increase across B580 < B50 < B60 < B70");

        // Closed-form 2x2 forgetting RLS learner convergence.
        var rls = new BigRabbitMoePolicy();
        Check(rls.Init(in cfg16, 0.5, 2.0, 0.96, 100.0) == BrStatus.Ok, "W1 RLS policy init ok");
        const double trueAlpha = 1.4;
        const double trueBeta = 5.6;
        ulong rng = 0x55AA55AA11223344UL;
        bool rlsStepsOk = true;
        for (int step = 0; step < 80; step++) {
            uint b = (uint)(1UL + (W1SplitMix64(ref rng) % 16UL));
            uint ctx = (uint)(2048UL + (W1SplitMix64(ref rng) % 6144UL));
            uint kvP, exP;
            double cold, misses, pred;
            if (rls.PredictStepMs(b, ctx, out kvP, out exP, out cold, out misses, out pred) == BrStatus.Ok) {
                double obs = trueBeta + trueAlpha * misses;
                if (rls.UpdateRls(b, ctx, obs) != BrStatus.Ok) rlsStepsOk = false;
            }
        }
        double alphaErr = Math.Abs(rls.AlphaMiss - trueAlpha) / trueAlpha;
        double betaErr = Math.Abs(rls.BetaStep - trueBeta) / trueBeta;
        Check(rlsStepsOk && alphaErr < 0.02 && betaErr < 0.02 && rls.Updates >= 70UL,
            "W1 2x2 forgetting RLS converges within <2% of true (alpha=1.4, beta=5.6)");

        // Error guards (no IsFinite).
        var uninit = new BigRabbitMoePolicy();
        Check(uninit.OptimizeBatchSize(4096u, 8u, out _) == BrStatus.ErrUninitialized, "W1 uninitialized MoE policy fails closed");
        Check(pol.Init(in cfg16, 1.4, 5.6, 0.0, 10.0) == BrStatus.ErrInvalidArg, "W1 MoE policy rejects lambda==0");
        Check(pol.Init(in cfg16, 1.4, 5.6, 1.5, 10.0) == BrStatus.ErrInvalidArg, "W1 MoE policy rejects lambda>1");
        Check(pol.UpdateRls(2u, 4096u, double.NaN) == BrStatus.ErrInvalidArg, "W1 RLS update rejects NaN");
        Check(pol.UpdateRls(2u, 4096u, double.PositiveInfinity) == BrStatus.ErrInvalidArg, "W1 RLS update rejects Inf");
    }

    static void CheckTrackW1CodaHybridValidationAndVerify()
    {
        // Hybrid 3:1 [GDN, GDN, GDN, FA] classifier.
        CodaLayerKind[] expected = {
            CodaLayerKind.Gdn, CodaLayerKind.Gdn, CodaLayerKind.Gdn, CodaLayerKind.FullAttn,
            CodaLayerKind.Gdn, CodaLayerKind.Gdn, CodaLayerKind.Gdn, CodaLayerKind.FullAttn
        };
        bool clsOk = true;
        for (uint l = 0u; l < 8u; l++) {
            if (BigRabbitCodaPlannerService.ClassifyLayer3To1(l) != expected[l]) clsOk = false;
        }
        Check(clsOk, "W1 Coda ClassifyLayer3To1 matches [GDN, GDN, GDN, FA]");

        var store = new CodaKvOffloadStore();
        var badLayout = new CodaModelConfig {
            NumLayers = 5u, GdnPerBlock = 3u, FaPerBlock = 1u, TokensPerPage = 4u, PagesPerDmaSeg = 2u,
            NumKvHeads = 2u, HeadDim = 4u, Dtype = CodaDtype.Fp32
        };
        Check(store.Init(in badLayout, 4096, 16, 16, 8) == CodaStatus.ErrInvalidHybridLayout,
            "W1 Coda rejects NumLayers not divisible by 3:1 block");

        // Test bit-exact (0-ULP) full-verify equivalence for BOTH FP32 and FP64.
        CodaDtype[] dtypes = { CodaDtype.Fp32, CodaDtype.Fp64 };
        foreach (CodaDtype dtype in dtypes) {
            int es = dtype == CodaDtype.Fp32 ? 4 : 8;
            const uint numPages = 8u;
            const uint toksPerPage = 4u;
            const uint heads = 2u;
            const uint headDim = 4u;
            int pageElems = (int)(toksPerPage * heads * headDim);
            int halfBytes = pageElems * es;
            int outBytes = (int)(heads * headDim) * es;

            var mcfg = new CodaModelConfig {
                NumLayers = 8u, GdnPerBlock = 3u, FaPerBlock = 1u, SwaWindowPages = 2u,
                TokensPerPage = toksPerPage, PagesPerDmaSeg = 2u,
                NumKvHeads = heads, HeadDim = headDim, Dtype = dtype, UseSwaForFa = true
            };
            var cs = new CodaKvOffloadStore();
            Check(cs.Init(in mcfg, halfBytes * 2 * 16, 16, 16, 8) == CodaStatus.Ok, "W1 Coda store init ok for " + dtype);

            var gdnState = new byte[64];
            for (int i = 0; i < 64; i++) gdnState[i] = (byte)(i * 5 + 3);
            ulong gdnDigest;
            Check(cs.RegisterGdnState(1u, 3u, gdnState, 64, out _) == CodaStatus.ErrInvalidHybridLayout,
                "W1 Coda refuses GDN state registration on FA/SWA layer (" + dtype + ")");
            Check(cs.RegisterGdnState(1u, 0u, gdnState, 64, out gdnDigest) == CodaStatus.Ok && gdnDigest != 0UL,
                "W1 Coda registers GDN state on layer 0 (" + dtype + ")");

            ulong rng = 0x9988776655443322UL ^ (ulong)dtype;
            var kPages = new byte[numPages][];
            var vPages = new byte[numPages][];
            var tokCounts = new uint[numPages];
            for (uint p = 0u; p < numPages; p++) {
                tokCounts[p] = toksPerPage;
                if (dtype == CodaDtype.Fp32) {
                    var kf = new float[pageElems];
                    var vf = new float[pageElems];
                    for (int i = 0; i < pageElems; i++) {
                        kf[i] = (float)W1Normal01(ref rng);
                        vf[i] = (float)W1Normal01(ref rng);
                    }
                    kPages[p] = BigRabbitCodaPlannerService.FloatsToBytes(kf);
                    vPages[p] = BigRabbitCodaPlannerService.FloatsToBytes(vf);
                } else {
                    var kd = new double[pageElems];
                    var vd = new double[pageElems];
                    for (int i = 0; i < pageElems; i++) {
                        kd[i] = W1Normal01(ref rng);
                        vd[i] = W1Normal01(ref rng);
                    }
                    kPages[p] = BigRabbitCodaPlannerService.DoublesToBytes(kd);
                    vPages[p] = BigRabbitCodaPlannerService.DoublesToBytes(vd);
                }
            }
            byte[] qBytes;
            if (dtype == CodaDtype.Fp32) {
                var qf = new float[heads * headDim];
                for (int i = 0; i < qf.Length; i++) qf[i] = (float)W1Normal01(ref rng);
                qBytes = BigRabbitCodaPlannerService.FloatsToBytes(qf);
            } else {
                var qd = new double[heads * headDim];
                for (int i = 0; i < qd.Length; i++) qd[i] = W1Normal01(ref rng);
                qBytes = BigRabbitCodaPlannerService.DoublesToBytes(qd);
            }

            // Refuse KV page on GDN layer.
            Check(cs.RegisterVramPage(1u, 1u, 0u, toksPerPage, kPages[0], vPages[0], false) == CodaStatus.ErrGdnEvictForbidden,
                "W1 Coda refuses KV page registration on GDN layer (" + dtype + ")");
            for (uint p = 0u; p < numPages; p++) {
                Check(cs.RegisterVramPage(1u, 3u, p, toksPerPage, kPages[p], vPages[p], false) == CodaStatus.Ok,
                    "W1 Coda register VRAM page " + p + " (" + dtype + ")");
            }

            // Unaligned/partial DMA segment and GDN/SWA protection checks.
            CodaOffloadStats offSt;
            Check(cs.OffloadDmaSegment(1u, 0u, 0u, 2u, true, out offSt) == CodaStatus.ErrGdnEvictForbidden,
                "W1 Coda forbids GDN layer offload (" + dtype + ")");
            Check(cs.OffloadDmaSegment(1u, 3u, 1u, 2u, true, out offSt) == CodaStatus.ErrUnalignedGdnSegment,
                "W1 Coda rejects unaligned pageStart (" + dtype + ")");
            Check(cs.OffloadDmaSegment(1u, 3u, 0u, 1u, true, out offSt) == CodaStatus.ErrUnalignedGdnSegment,
                "W1 Coda rejects partial DMA segment (" + dtype + ")");
            Check(cs.OffloadDmaSegment(1u, 3u, 0u, 0u, true, out offSt) == CodaStatus.ErrUnalignedGdnSegment,
                "W1 Coda rejects empty DMA segment (" + dtype + ")");
            Check(cs.OffloadDmaSegment(1u, 3u, 6u, 2u, true, out offSt) == CodaStatus.ErrSwaRingPinned &&
                cs.HostSlabUsed == 0 && cs.SlotCount == 0,
                "W1 Coda protects SWA active tail ring atomically (" + dtype + ")");

            // Offload segments [0..1] evicted to host, [2..3] mirrored (BOTH), [4..5] evicted to host; [6..7] stay VRAM.
            Check(cs.OffloadDmaSegment(1u, 3u, 0u, 2u, true, out offSt) == CodaStatus.Ok && offSt.PagesEvictedFromVram == 2u,
                "W1 Coda offload seg 0 evicted (" + dtype + ")");
            Check(cs.OffloadDmaSegment(1u, 3u, 2u, 2u, false, out offSt) == CodaStatus.Ok && offSt.PagesEvictedFromVram == 0u,
                "W1 Coda offload seg 1 mirrored BOTH (" + dtype + ")");
            Check(cs.OffloadDmaSegment(1u, 3u, 4u, 2u, true, out offSt) == CodaStatus.Ok && offSt.PagesEvictedFromVram == 2u,
                "W1 Coda offload seg 2 evicted (" + dtype + ")");

            var refOut = new byte[outBytes];
            var f32Scores = dtype == CodaDtype.Fp32 ? new float[numPages * toksPerPage] : null;
            var f64Scores = dtype == CodaDtype.Fp64 ? new double[numPages * toksPerPage] : null;
            Check(BigRabbitCodaPlannerService.AttentionReference(
                in mcfg, numPages, tokCounts, kPages, vPages, qBytes, refOut, f32Scores, f64Scores) == CodaStatus.Ok,
                "W1 Coda reference attention ok (" + dtype + ")");

            // Sparse draft differs from full attention for draft_k = 1, 4, and matches when draft_k == 8.
            var draftSel = new uint[8];
            var draftOut = new byte[outBytes];
            var sk = new byte[halfBytes];
            var sv = new byte[halfBytes];
            CodaDraftStats dSt;
            Check(cs.SparseDraftSelectAndAttn(1u, 3u, numPages, 1u, true, false, qBytes, draftSel, draftOut, f32Scores, f64Scores, sk, sv, out dSt) == CodaStatus.Ok &&
                !W1BytesEqual(refOut, draftOut),
                "W1 Coda sparse draft (k=1) differs from full attention (" + dtype + ")");
            Check(cs.SparseDraftSelectAndAttn(1u, 3u, numPages, 4u, true, true, qBytes, draftSel, draftOut, f32Scores, f64Scores, sk, sv, out dSt) == CodaStatus.Ok &&
                dSt.DraftKPages == 4u && dSt.H2dBytesSaved > 0UL && !W1BytesEqual(refOut, draftOut),
                "W1 Coda sparse draft (k=4, sink+recent) saves H2D and differs from full attention (" + dtype + ")");
            Check(cs.SparseDraftSelectAndAttn(1u, 3u, numPages, 8u, true, true, qBytes, draftSel, draftOut, f32Scores, f64Scores, sk, sv, out dSt) == CodaStatus.Ok &&
                W1BytesEqual(refOut, draftOut),
                "W1 Coda full draft (k=8) matches full attention bit-exact (" + dtype + ")");

            // Full-verify matches un-offloaded reference BIT-EXACT (0-ULP).
            var scratch = new CodaVerifyScratch {
                MergedKBuf = new byte[halfBytes * (int)numPages],
                MergedVBuf = new byte[halfBytes * (int)numPages],
                MaxPageHalfBytes = halfBytes,
                ScoreBufF32 = f32Scores,
                ScoreBufF64 = f64Scores,
                AttnStageBuf = new byte[outBytes]
            };
            var verOut = new byte[outBytes];
            CodaVerifyStats vSt;
            Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, verOut, out vSt) == CodaStatus.Ok &&
                !vSt.RolledBack && vSt.GdnStatesIntact && vSt.VramReusedPages == 4u && vSt.HostFetchedPages == 4u &&
                W1BytesEqual(refOut, verOut),
                "W1 Coda full-verify BIT-EXACT 0-ULP parity vs un-offloaded reference (" + dtype + ")");
        }
    }

    static void CheckTrackW1CodaRollbackAndSimulator()
    {
        const uint numPages = 4u;
        const uint toksPerPage = 4u;
        const uint heads = 2u;
        const uint headDim = 4u;
        int pageElems = (int)(toksPerPage * heads * headDim);
        int halfBytes = pageElems * 4;
        int outBytes = (int)(heads * headDim) * 4;

        var mcfg = new CodaModelConfig {
            NumLayers = 4u, GdnPerBlock = 3u, FaPerBlock = 1u, SwaWindowPages = 0u,
            TokensPerPage = toksPerPage, PagesPerDmaSeg = 2u,
            NumKvHeads = heads, HeadDim = headDim, Dtype = CodaDtype.Fp32, UseSwaForFa = false
        };
        var cs = new CodaKvOffloadStore();
        Check(cs.Init(in mcfg, halfBytes * 2 * 4, 4, 8, 2) == CodaStatus.Ok, "W1 Coda rollback store init ok");

        var gdnState = new byte[32];
        for (int i = 0; i < 32; i++) gdnState[i] = (byte)(0x10 + i);
        cs.RegisterGdnState(1u, 0u, gdnState, 32, out _);

        var kRaw = new byte[numPages][];
        var vRaw = new byte[numPages][];
        for (uint p = 0u; p < numPages; p++) {
            var kf = new float[pageElems];
            var vf = new float[pageElems];
            for (int i = 0; i < pageElems; i++) {
                kf[i] = 0.1f * (p + 1u) + 0.01f * i;
                vf[i] = -0.2f * (p + 1u) + 0.02f * i;
            }
            kRaw[p] = BigRabbitCodaPlannerService.FloatsToBytes(kf);
            vRaw[p] = BigRabbitCodaPlannerService.FloatsToBytes(vf);
            cs.RegisterVramPage(1u, 3u, p, toksPerPage, kRaw[p], vRaw[p], p == 3u);
        }
        var qBytes = BigRabbitCodaPlannerService.FloatsToBytes(new float[] { 1, 2, -1, 0.5f, 0.3f, -0.4f, 0.7f, 1.1f });

        // Pinned VRAM page refuses eviction.
        CodaOffloadStats offSt;
        Check(cs.OffloadDmaSegment(1u, 3u, 2u, 2u, true, out offSt) == CodaStatus.ErrSwaRingPinned &&
            cs.HostSlabUsed == 0 && cs.SlotCount == 0, "W1 Coda pinned VRAM page refuses eviction atomically");
        Check(cs.OffloadDmaSegment(1u, 3u, 0u, 2u, true, out offSt) == CodaStatus.Ok, "W1 Coda offload seg 0 ok");

        // Slab full / slot table full fails closed.
        var tinyCs = new CodaKvOffloadStore();
        tinyCs.Init(in mcfg, halfBytes * 2 - 1, 4, 8, 1);
        tinyCs.RegisterVramPage(1u, 3u, 0u, toksPerPage, kRaw[0], vRaw[0], false);
        tinyCs.RegisterVramPage(1u, 3u, 1u, toksPerPage, kRaw[1], vRaw[1], false);
        Check(tinyCs.OffloadDmaSegment(1u, 3u, 0u, 2u, true, out _) == CodaStatus.ErrSlabFull &&
            tinyCs.HostSlabUsed == 0 && tinyCs.SlotCount == 0, "W1 Coda ErrSlabFull fails closed atomically");
        var slotTinyCs = new CodaKvOffloadStore();
        slotTinyCs.Init(in mcfg, halfBytes * 16, 1, 8, 1);
        slotTinyCs.RegisterVramPage(1u, 3u, 0u, toksPerPage, kRaw[0], vRaw[0], false);
        slotTinyCs.RegisterVramPage(1u, 3u, 1u, toksPerPage, kRaw[1], vRaw[1], false);
        Check(slotTinyCs.OffloadDmaSegment(1u, 3u, 0u, 2u, true, out _) == CodaStatus.ErrSlotTableFull &&
            slotTinyCs.HostSlabUsed == 0 && slotTinyCs.SlotCount == 0, "W1 Coda ErrSlotTableFull fails closed atomically");
        Check(cs.FetchPageVerified(1u, 3u, 2u, ulong.MaxValue, new byte[halfBytes], new byte[halfBytes], out _) == CodaStatus.ErrPageNotOffloaded,
            "W1 Coda FetchPageVerified returns ErrPageNotOffloaded for VRAM-only page");
        Check(cs.FetchPageVerified(1u, 3u, 99u, ulong.MaxValue, new byte[halfBytes], new byte[halfBytes], out _) == CodaStatus.ErrPageNotFound,
            "W1 Coda FetchPageVerified returns ErrPageNotFound for unknown page");

        // Truncated DMA read leaves dstK/dstV sentinels untouched.
        var dk = new byte[halfBytes]; var dv = new byte[halfBytes];
        W1FillSentinel(dk); W1FillSentinel(dv);
        ulong readB;
        Check(cs.FetchPageVerified(1u, 3u, 0u, (ulong)(halfBytes * 2 - 1), dk, dv, out readB) == CodaStatus.ErrTruncatedPage &&
            W1IsSentinel(dk) && W1IsSentinel(dv), "W1 Coda truncated DMA fetch leaves dstK/dstV untouched");

        var scratch = new CodaVerifyScratch {
            MergedKBuf = new byte[halfBytes * (int)numPages],
            MergedVBuf = new byte[halfBytes * (int)numPages],
            MaxPageHalfBytes = halfBytes,
            ScoreBufF32 = new float[numPages * toksPerPage],
            AttnStageBuf = new byte[outBytes]
        };
        var outBuf = new byte[outBytes];
        CodaVerifyStats vSt;

        // GDN layer verify attempt.
        W1FillSentinel(outBuf);
        Check(cs.FullVerifyAttention(1u, 0u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.ErrGdnEvictForbidden &&
            vSt.RolledBack && W1IsSentinel(outBuf), "W1 Coda verify on GDN layer fails closed leaving outBuf untouched");

        // Single-bit flip in host slab.
        cs.HostSlabBuffer[0] ^= 0x01;
        W1FillSentinel(outBuf);
        Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.ErrIntegrityMismatch &&
            vSt.RolledBack && W1IsSentinel(outBuf), "W1 Coda single-bit host flip triggers integrity rollback");
        cs.HostSlabBuffer[0] ^= 0x01; // restore

        // ABA generation mismatch.
        CodaHostSlot s0 = cs.GetHostSlot(0);
        ulong origGen = s0.Generation;
        s0.Generation = origGen + 77UL;
        W1FillSentinel(outBuf);
        Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.ErrAbaMismatch &&
            vSt.RolledBack && W1IsSentinel(outBuf), "W1 Coda ABA generation mismatch rolls back atomically");
        s0.Generation = origGen; // restore

        // Re-digested NaN payload in host slab.
        var savedFirst4 = new byte[4];
        Buffer.BlockCopy(cs.HostSlabBuffer, 0, savedFirst4, 0, 4);
        ulong origDig = s0.Fnv1aDigest;
        Buffer.BlockCopy(BitConverter.GetBytes(0x7FC00000u), 0, cs.HostSlabBuffer, 0, 4);
        s0.Fnv1aDigest = BigRabbitCodaPlannerService.ComputeSlotDigest(s0, cs.HostSlabBuffer, 0, halfBytes * 2);
        W1FillSentinel(outBuf);
        Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.ErrNonFinite &&
            vSt.RolledBack && W1IsSentinel(outBuf), "W1 Coda re-digested NaN host payload rolls back atomically");
        Buffer.BlockCopy(savedFirst4, 0, cs.HostSlabBuffer, 0, 4);
        s0.Fnv1aDigest = origDig;

        // Live in-place GDN recurrent state tamper.
        gdnState[5] ^= 0x80;
        W1FillSentinel(outBuf);
        Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.ErrGdnStateCorrupted &&
            vSt.RolledBack && !vSt.GdnStatesIntact && W1IsSentinel(outBuf), "W1 Coda GDN state tamper rolls back atomically");
        gdnState[5] ^= 0x80;

        // Live in-place VRAM NaN tamper.
        var savedVram4 = new byte[4];
        Buffer.BlockCopy(kRaw[2], 0, savedVram4, 0, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(0x7FC00000u), 0, kRaw[2], 0, 4);
        W1FillSentinel(outBuf);
        Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.ErrNonFinite &&
            vSt.RolledBack && W1IsSentinel(outBuf), "W1 Coda live VRAM NaN tamper rolls back atomically");
        Buffer.BlockCopy(savedVram4, 0, kRaw[2], 0, 4);

        // After restoring everything, verify passes cleanly!
        Check(cs.FullVerifyAttention(1u, 3u, numPages, qBytes, scratch, outBuf, out vSt) == CodaStatus.Ok && !vSt.RolledBack,
            "W1 Coda verify succeeds after restoring tampered buffers");

        // Bandwidth-aware simulator [MODEL_ASSUMPTION].
        var simCfg = new CodaSimConfig {
            KvTotalBytes = 256.0 * 1024.0 * 1024.0,
            SparseVramFrac = 0.125,
            DraftAcceptTokens = 4.0,
            PcieH2dGbps = 24.0,
            DraftComputeMs = 2.0,
            VerifyComputeMs = 4.0,
            PipelineOverlapFrac = 0.0,
            H2dQueueUtil = 0.30,
            PendingDraftReqs = 2u,
            PendingVerifyReqs = 1u
        };
        CodaSimResult simRes;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out simRes) == CodaStatus.Ok &&
            Math.Abs(simRes.H2dTrafficReductionX - (4.0 / 0.875)) < 1e-6 &&
            simRes.SimSpeedupX > 2.7 && simRes.SimSpeedupX < 2.9 &&
            simRes.Action == CodaSchedAction.VerifyBatch,
            "W1 Coda simulator matches 4.57x H2D reduction and ~2.79x speedup [MODEL_ASSUMPTION]");

        simCfg.H2dQueueUtil = 0.90;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out simRes) == CodaStatus.Ok &&
            simRes.Action == CodaSchedAction.DraftBatch, "W1 Coda simulator selects DraftBatch when queue util >= 0.80");
        simCfg.H2dQueueUtil = 0.30;
        simCfg.PipelineOverlapFrac = 0.50;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out simRes) == CodaStatus.Ok &&
            simRes.Action == CodaSchedAction.MixedPrefetch, "W1 Coda simulator selects MixedPrefetch when overlap >= 0.25");
        simCfg.PendingDraftReqs = 0u;
        simCfg.PendingVerifyReqs = 2u;
        simCfg.PipelineOverlapFrac = 0.0;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out simRes) == CodaStatus.Ok &&
            simRes.Action == CodaSchedAction.VerifyBatch, "W1 Coda simulator selects VerifyBatch when only verify pending");
        simCfg.PendingDraftReqs = 1u;
        simCfg.PendingVerifyReqs = 0u;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out simRes) == CodaStatus.Ok &&
            simRes.Action == CodaSchedAction.DraftBatch, "W1 Coda simulator selects DraftBatch when only draft pending");

        // Invalid simulator args.
        simCfg.SparseVramFrac = 1.0;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out _) == CodaStatus.ErrInvalidArg,
            "W1 Coda simulator rejects sparseVramFrac == 1.0");
        simCfg.SparseVramFrac = 0.125;
        simCfg.DraftAcceptTokens = 0.5;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out _) == CodaStatus.ErrInvalidArg,
            "W1 Coda simulator rejects draftAcceptTokens < 1.0");
        simCfg.DraftAcceptTokens = double.NaN;
        Check(BigRabbitCodaPlannerService.SimulateCodaOffload(in simCfg, out _) == CodaStatus.ErrInvalidArg,
            "W1 Coda simulator rejects NaN");
    }

    static void CheckTrackW1WorkbenchFacadeIntegration()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "arcane-w1-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try {
            var svc = new ArcaneWorkbenchServices(tempRoot);
            var tile = new ushort[1024];
            for (int i = 0; i < 1024; i++) tile[i] = (ushort)((0x3E + (i % 4)) << 8 | (i & 0xFF));
            var desc = new LkvTsTileDesc { Rows = 32u, Cols = 32u, TileId = 55u, Generation = 123UL };

            LoomKvEncodeResult enc = svc.CompressLoomKvTile(tile, in desc);
            Check(enc.Succeeded && enc.Status == LkvStatus.Ok && !enc.Stats.UsedRawFallback && enc.WireBytes.Length > 80,
                "W1 facade CompressLoomKvTile succeeds");
            string encJson = Json.Write(enc.ToPublicJsonObject());
            Check(encJson.Contains("\"succeeded\":true") && encJson.Contains("\"wire_ratio\""),
                "W1 facade CompressLoomKvTile JSON summary valid");

            var exp = new LkvTsExpected { CheckShape = true, Rows = 32u, Cols = 32u, CheckTileId = true, TileId = 55u, CheckGeneration = true, Generation = 123UL };
            LoomKvDecodeResult dec = svc.DecompressLoomKvTile(enc.WireBytes, exp);
            Check(dec.Succeeded && dec.Bf16Data.Length == 1024 && W1ArraysEqual(tile, dec.Bf16Data, 1024),
                "W1 facade DecompressLoomKvTile 0-ULP roundtrip with expectations");

            LoomKvDecodeResult trunc = svc.DecompressLoomKvTile(enc.WireBytes, exp, enc.WireBytes.Length - 1);
            Check(!trunc.Succeeded && trunc.Status == LkvStatus.ErrTruncated,
                "W1 facade DecompressLoomKvTile fails closed on truncated length override");

            LoomKvDecodeResult badAba = svc.DecompressLoomKvTile(enc.WireBytes, new LkvTsExpected { CheckGeneration = true, Generation = 999UL });
            Check(!badAba.Succeeded && badAba.Status == LkvStatus.ErrAbaMismatch,
                "W1 facade DecompressLoomKvTile fails closed on ABA mismatch");

            LoomKvCompressionEstimate est = svc.EstimateLoomKvCompression(tile, 32u, 32u);
            Check(est.Succeeded && est.ProvenanceTag == "[MODEL_ASSUMPTION]" &&
                Math.Abs(est.TheoreticalPayloadFloor - (11.0 / 16.0)) < 1e-12 && est.WireRatio < 0.75,
                "W1 facade EstimateLoomKvCompression returns [MODEL_ASSUMPTION] tag and floor");
            Check(Json.Write(est.ToPublicJsonObject()).Contains("MODEL_ASSUMPTION"),
                "W1 facade EstimateLoomKvCompression JSON retains provenance tag");

            BigRabbitMoEPlanResult planB580 = svc.PlanBigRabbitMoEBatch(BrGpuSku.B580_12GiB, 8192u, 64u);
            BigRabbitMoEPlanResult planB70 = svc.PlanBigRabbitMoEBatch(BrGpuSku.B70_32GiB, 8192u, 64u);
            Check(planB580.Succeeded && planB70.Succeeded &&
                planB70.Recommendation.BestTps > planB580.Recommendation.BestTps &&
                planB580.ProvenanceTag == "[MODEL_ASSUMPTION]" && planB70.Note.Contains("N/A"),
                "W1 facade PlanBigRabbitMoEBatch compares B580 vs B70 with honest [MODEL_ASSUMPTION] tag");
            Check(Json.Write(planB70.ToPublicJsonObject()).Contains("usable_pages_4mib"),
                "W1 facade PlanBigRabbitMoEBatch JSON contains usable_pages_4mib");

            var simCfg = new CodaSimConfig {
                KvTotalBytes = 256.0 * 1024.0 * 1024.0,
                SparseVramFrac = 0.125,
                DraftAcceptTokens = 4.0,
                PcieH2dGbps = 24.0,
                DraftComputeMs = 2.0,
                VerifyComputeMs = 4.0,
                PipelineOverlapFrac = 0.25,
                H2dQueueUtil = 0.40,
                PendingDraftReqs = 1u,
                PendingVerifyReqs = 1u
            };
            CodaOffloadSimReport simRep = svc.SimulateCodaKvOffload(in simCfg);
            Check(simRep.Succeeded && simRep.ProvenanceTag == "[MODEL_ASSUMPTION]" &&
                simRep.Result.Action == CodaSchedAction.MixedPrefetch && simRep.Result.SimSpeedupX > 2.0,
                "W1 facade SimulateCodaKvOffload returns MixedPrefetch report with [MODEL_ASSUMPTION] tag");
            Check(Json.Write(simRep.ToPublicJsonObject()).Contains("h2d_traffic_reduction_x"),
                "W1 facade SimulateCodaKvOffload JSON valid");

            // Dispose() guards across all 5 new facade methods.
            svc.Dispose();
            bool disposedAll = true;
            try { svc.CompressLoomKvTile(tile, in desc); disposedAll = false; } catch (ObjectDisposedException) { }
            try { svc.DecompressLoomKvTile(enc.WireBytes); disposedAll = false; } catch (ObjectDisposedException) { }
            try { svc.EstimateLoomKvCompression(tile, 32u, 32u); disposedAll = false; } catch (ObjectDisposedException) { }
            try { svc.PlanBigRabbitMoEBatch(BrGpuSku.B70_32GiB, 8192u, 64u); disposedAll = false; } catch (ObjectDisposedException) { }
            try { svc.SimulateCodaKvOffload(in simCfg); disposedAll = false; } catch (ObjectDisposedException) { }
            Check(disposedAll, "W1 facade ThrowIfDisposed guards all 5 new W1 methods");
        } finally {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
