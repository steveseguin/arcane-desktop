using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackU2Backend()
    {
        CheckTrackU2TypeTraitsAndIkcBridge();
        CheckTrackU2NDims4CollapseAndFailClosed();
        CheckTrackU2Bartowski673BatchAndGuMismatches();
        CheckTrackU2Fp16ScalesAndI8Dequant();
        CheckTrackU2Q2_0Dequant();
        CheckTrackU2Tq1_0AndPtq1_0Dequant();
        CheckTrackU2Bf16CliffDetector();
        CheckTrackU2AliasTableAndFingerprints();
        CheckTrackU2GgufFilePreflight();
    }

    static readonly ushort[] U2BadFp16Scales = {
        0x0000, // +0.0
        0x8000, // -0.0
        0x0001, // min +subnormal
        0x03FF, // max +subnormal
        0x8001, // min -subnormal
        0x83FF, // max -subnormal
        0x7C00, // +Inf
        0xFC00, // -Inf
        0x7E00, // +qNaN
        0x7C01, // +sNaN
        0xFFFF  // -qNaN
    };

    static double U2OracleFp16ToF64Normal(ushort h)
    {
        int sign = (h >> 15) & 1;
        int exp = (h >> 10) & 0x1F;
        int mant = h & 0x03FF;
        double val = (1024 + mant) * Math.Pow(2.0, (exp - 15) - 10);
        return sign != 0 ? -val : val;
    }

    static bool U2BitsEqF32(float a, float b)
    {
        return GgufM2CompatOracleService.F32ToU32(a) == GgufM2CompatOracleService.F32ToU32(b);
    }

    static bool U2BitsEqF64(double a, double b)
    {
        return GgufM2CompatOracleService.F64ToU64(a) == GgufM2CompatOracleService.F64ToU64(b);
    }

    static void U2WriteU16Le(byte[] buf, int offset, ushort v)
    {
        buf[offset] = (byte)(v & 0xFF);
        buf[offset + 1] = (byte)((v >> 8) & 0xFF);
    }

    static void U2FillSentinelA5(float[] buf)
    {
        float s = GgufM2CompatOracleService.U32ToF32(0xA5A5A5A5u);
        for (int i = 0; i < buf.Length; i++) buf[i] = s;
    }

    static bool U2AllSentinelA5(float[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (GgufM2CompatOracleService.F32ToU32(buf[i]) != 0xA5A5A5A5u) return false;
        }
        return true;
    }

    static void U2FillSentinelA5(ushort[] buf)
    {
        for (int i = 0; i < buf.Length; i++) buf[i] = 0xA5A5;
    }

    static bool U2AllSentinelA5(ushort[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i] != 0xA5A5) return false;
        }
        return true;
    }

    static uint U2OracleLcg(ref uint state)
    {
        state = unchecked(state * 1664525u + 1013904223u);
        return state;
    }

    static bool U2VerifyTernary(byte[] src, int qsOff, int qhOff, ushort dBits, float[] got)
    {
        double dRef = U2OracleFp16ToF64Normal(dBits);
        int idx = 0;
        for (int i = 0; i < 48; i++) {
            int v = src[qsOff + i];
            for (int k = 0; k < 5; k++) {
                int t = (v % 3) - 1;
                v /= 3;
                if (!U2BitsEqF32(got[idx++], (float)(t * dRef))) return false;
            }
        }
        for (int i = 0; i < 4; i++) {
            int v = src[qhOff + i];
            for (int k = 0; k < 4; k++) {
                int t = (v % 3) - 1;
                v /= 3;
                if (!U2BitsEqF32(got[idx++], (float)(t * dRef))) return false;
            }
        }
        return true;
    }

    // =========================================================================
    // Suite 1: Type Traits & IKC Bridge
    // =========================================================================

    static void CheckTrackU2TypeTraitsAndIkcBridge()
    {
        Gm2TypeTraits tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.I8);
        Check(tr != null && tr.BlockSize == 1u && tr.TypeSize == 1u && !tr.IsQuantized && !tr.IsAssumedLayout,
            "U2 traits: I8=24 is raw unquantized 1 B/elem (verified)");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.Q8_0);
        Check(tr != null && tr.BlockSize == 32u && tr.TypeSize == 34u && tr.IsQuantized && !tr.IsAssumedLayout,
            "U2 traits: Q8_0=8 is 34 B / 32 elems (verified)");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.Q5_1);
        Check(tr != null && tr.BlockSize == 32u && tr.TypeSize == 24u && tr.IsQuantized,
            "U2 traits: Q5_1=7 is 24 B / 32 elems");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.Q2_0);
        Check(tr != null && tr.BlockSize == 64u && tr.TypeSize == 18u && tr.IsQuantized && tr.IsAssumedLayout,
            "U2 traits: Q2_0=42 is 18 B / 64 elems marked assumed layout");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.TQ1_0);
        Check(tr != null && tr.BlockSize == 256u && tr.TypeSize == 54u && tr.IsAssumedLayout,
            "U2 traits: TQ1_0=34 is 54 B / 256 elems marked assumed layout");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.PTQ1_0);
        Check(tr != null && tr.BlockSize == 256u && tr.TypeSize == 54u && tr.IsAssumedLayout,
            "U2 traits: PTQ1_0=143 is 54 B / 256 elems marked assumed layout");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.TQ2_0);
        Check(tr != null && tr.BlockSize == 256u && tr.TypeSize == 66u && !tr.IsAssumedLayout,
            "U2 traits: TQ2_0=35 is 66 B / 256 elems");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.MXFP4);
        Check(tr != null && tr.BlockSize == 32u && tr.TypeSize == 17u,
            "U2 traits: MXFP4=39 is 17 B / 32 elems");

        tr = GgufM2CompatOracleService.LookupTypeTraits((uint)Gm2GgmlType.NVFP4);
        Check(tr != null && tr.BlockSize == 64u && tr.TypeSize == 36u,
            "U2 traits: NVFP4=40 is 36 B / 64 elems");

        Check(GgufM2CompatOracleService.LookupTypeTraits(4u) == null &&
              GgufM2CompatOracleService.LookupTypeTraits(5u) == null &&
              GgufM2CompatOracleService.LookupTypeTraits(999u) == null,
            "U2 traits: removed legacy IDs 4/5 and unknown 999 rejected");

        uint ikc;
        Check(GgufM2CompatOracleService.GgmlToIkcDtype((uint)Gm2GgmlType.Q5_1, out ikc) == Gm2Status.Ok &&
              ikc == GgufM2CompatOracleService.IkcDtypeQ5_1 && ikc == 22u,
            "U2 IKC bridge: GGML Q5_1 (7) maps to IKC_DTYPE_Q5_1 (22)");

        Check(GgufM2CompatOracleService.GgmlToIkcDtype((uint)Gm2GgmlType.I8, out ikc) == Gm2Status.Ok &&
              ikc == GgufM2CompatOracleService.IkcDtypeI8 && ikc == 4u,
            "U2 IKC bridge: GGML I8 (24) maps to IKC_DTYPE_I8 (4)");

        Check(GgufM2CompatOracleService.GgmlToIkcDtype(99u, out ikc) == Gm2Status.ErrUnknownType,
            "U2 IKC bridge: unmapped GGML dtype fails closed");

        Check(GgufM2CompatOracleService.StatusStr(Gm2Status.Ok) == "OK" &&
              GgufM2CompatOracleService.StatusStr(Gm2Status.ErrAssumedLayoutBlocked) == "ERR_ASSUMED_LAYOUT_BLOCKED" &&
              GgufM2CompatOracleService.StatusStr((Gm2Status)999) == "ERR_UNKNOWN",
            "U2 status strings match C99 oracle exactly");
    }

    // =========================================================================
    // Suite 2: n_dims=4 Collapse, Overflow Guards, Type-40 & Hadamard
    // =========================================================================

    static void CheckTrackU2NDims4CollapseAndFailClosed()
    {
        Gm2CanonShape sh;
        ulong bytes;
        long[] neTrail = { 32, 16, 1, 1 };
        long[] ne1d = { 256, 1, 1, 1 };
        long[] neInterior = { 4, 1, 8192, 1 };
        long[] neTrue4d = { 64, 8, 4, 2 };
        long[] neZero = { 32, 0, 1, 1 };
        long[] neNeg = { 32, -4, 1, 1 };
        long[] neUnused = { 32, 16, 2, 1 };
        long[] neOvf = { 1L << 32, 1L << 32, 1, 1 };
        long[] neMisalign = { 30, 4, 1, 1 };
        long[] neQ2Row = { 640, 4, 1, 1 };
        long[] neCapEdge = { 1L << 21, 1L << 21, 2, 1 };
        long[] neRemoved = { 32, 4, 1, 1 };

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neTrail, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.Ok &&
              sh.OrigDims == 4u && sh.EffDims == 2u &&
              sh.Ne0 == 32 && sh.Ne1 == 16 && sh.Ne2 == 1 && sh.Ne3 == 1 &&
              sh.NElems == 512UL && sh.ExpectedNBytes == 2048UL &&
              (sh.Warnings & Gm2Warnings.TrailingSingletonCollapsed) != 0 &&
              !sh.HasInteriorSingleton,
            "U2 shape: trailing singleton [32,16,1,1] collapses to eff_dims=2 with warning");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, ne1d, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.Ok &&
              sh.EffDims == 1u && !sh.HasInteriorSingleton,
            "U2 shape: 1D tensor emitted with n_dims=4 collapses to eff_dims=1");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neInterior, (uint)Gm2GgmlType.BF16, out sh) == Gm2Status.Ok &&
              sh.EffDims == 3u && sh.HasInteriorSingleton &&
              sh.Ne0 == 4 && sh.Ne1 == 1 && sh.Ne2 == 8192 &&
              sh.ExpectedNBytes == 4UL * 8192UL * 2UL,
            "U2 shape: interior singleton [4,1,8192,1] preserved at eff_dims=3");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neTrue4d, (uint)Gm2GgmlType.Q4_0, out sh) == Gm2Status.Ok &&
              sh.EffDims == 4u && sh.Warnings == Gm2Warnings.None && !sh.HasInteriorSingleton &&
              sh.NElems == 4096UL && sh.ExpectedNBytes == (4096UL / 32UL) * 18UL,
            "U2 shape: true 4D tensor stays eff_dims=4 with zero warnings");

        Check(GgufM2CompatOracleService.CanonicalizeShape(0u, neTrail, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrInvalidDims &&
              GgufM2CompatOracleService.CanonicalizeShape(5u, neTrail, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrInvalidDims,
            "U2 shape: n_dims 0 and 5 rejected fail-closed");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neZero, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrZeroOrNegDim &&
              GgufM2CompatOracleService.CanonicalizeShape(4u, neNeg, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrZeroOrNegDim,
            "U2 shape: zero and negative dimensions rejected fail-closed");

        Check(GgufM2CompatOracleService.CanonicalizeShape(2u, neUnused, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrUnusedDimNotOne,
            "U2 shape: unused dim != 1 rejected fail-closed");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neOvf, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrOverflow &&
              GgufM2CompatOracleService.CanonicalizeShape(4u, neCapEdge, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrOverflow &&
              GgufM2CompatOracleService.CheckedTensorNBytes(neOvf, (uint)Gm2GgmlType.F32, out bytes) == Gm2Status.ErrOverflow,
            "U2 shape: integer overflow and GM2_MAX_ELEMS_CAP edge rejected");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neMisalign, (uint)Gm2GgmlType.Q8_0, out sh) == Gm2Status.ErrDimAlign,
            "U2 shape: misaligned ne[0]=30 for Q8_0 rejected");

        Check(GgufM2CompatOracleService.CanonicalizeShape(4u, neRemoved, 4u, out sh) == Gm2Status.ErrUnknownType &&
              GgufM2CompatOracleService.CanonicalizeShape(4u, neRemoved, 5u, out sh) == Gm2Status.ErrUnknownType &&
              GgufM2CompatOracleService.CanonicalizeShape(4u, null, (uint)Gm2GgmlType.F32, out sh) == Gm2Status.ErrNullArg,
            "U2 shape: removed IDs 4/5 and null ne rejected");

        var dOk = Gm2TensorDesc.Create("blk.0.ffn_down.weight", 2u, 640, 4, 1, 1, (uint)Gm2GgmlType.Q2_0, true, 720UL);
        var dG128 = Gm2TensorDesc.Create("blk.0.ffn_down.weight", 2u, 640, 4, 1, 1, (uint)Gm2GgmlType.Q2_0, true, 360UL);
        Check(GgufM2CompatOracleService.CheckedTensorNBytes(neQ2Row, (uint)Gm2GgmlType.Q2_0, out bytes) == Gm2Status.Ok &&
              bytes == 720UL &&
              GgufM2CompatOracleService.ValidateTensorDesc(dOk, out sh) == Gm2Status.Ok &&
              GgufM2CompatOracleService.ValidateTensorDesc(dG128, out sh) == Gm2Status.ErrBlockSizeMismatch,
            "U2 Q2_0: valid 640x4=720 B accepted and legacy g128 spoof 360 B rejected");

        var dNv40Ok = Gm2TensorDesc.Create("blk.0.ffn_down.weight", 2u, 64, 4, 1, 1, (uint)Gm2GgmlType.NVFP4, true, 144UL);
        var dNv40Bad = Gm2TensorDesc.Create("blk.0.ffn_down.weight", 2u, 64, 4, 1, 1, (uint)Gm2GgmlType.NVFP4, true, 128UL);
        Check(GgufM2CompatOracleService.CheckType40Collision(dNv40Ok, "mainline") == Gm2Status.Ok &&
              GgufM2CompatOracleService.CheckType40Collision(dNv40Ok, "Fractal-64") == Gm2Status.ErrType40ForkCollision &&
              GgufM2CompatOracleService.CheckType40Collision(dNv40Ok, "llama-modchip") == Gm2Status.ErrType40ForkCollision &&
              GgufM2CompatOracleService.CheckType40Collision(dNv40Bad, "mainline") == Gm2Status.ErrType40ForkCollision,
            "U2 type=40: Fractal-64 / llama-modchip fork collision and byte mismatch blocked");

        Check(GgufM2CompatOracleService.CheckQ2_0HadamardFlag(true, false) == Gm2Status.ErrHadamardUnsupported &&
              GgufM2CompatOracleService.CheckQ2_0HadamardFlag(false, false) == Gm2Status.Ok &&
              GgufM2CompatOracleService.CheckQ2_0HadamardFlag(true, true) == Gm2Status.Ok,
            "U2 Q2_0 Hadamard gate blocks Bonsai-2 Hadamard unless opted in");

        var dI8 = Gm2TensorDesc.Create("aux.mask", 1u, 32, 1, 1, 1, (uint)Gm2GgmlType.I8, true, 32UL);
        var dI8Bad = Gm2TensorDesc.Create("aux.mask", 1u, 32, 1, 1, 1, (uint)Gm2GgmlType.I8, true, 34UL);
        Check(GgufM2CompatOracleService.ValidateTensorDesc(dI8, out sh) == Gm2Status.Ok && sh.ExpectedNBytes == 32UL &&
              GgufM2CompatOracleService.ValidateTensorDesc(dI8Bad, out sh) == Gm2Status.ErrBlockSizeMismatch,
            "U2 I8(24): 32-elem tensor is 32 B and never confused with 34 B Q8_0");
    }

    // =========================================================================
    // Suite 3: Bartowski 673-Tensor Batch & 6 MoE GU Mismatches
    // =========================================================================

    static void CheckTrackU2Bartowski673BatchAndGuMismatches()
    {
        var descs = new List<Gm2TensorDesc>(673);
        var mmSet = new HashSet<int> { 1, 2, 3, 4, 5, 7 };

        for (int blk = 0; blk < 40; blk++) {
            bool isMm = mmSet.Contains(blk);
            uint upType = isMm ? (uint)Gm2GgmlType.Q5_K : (uint)Gm2GgmlType.Q4_K;
            descs.Add(Gm2TensorDesc.Create("blk." + blk + ".ffn_gate_exps.weight", 4u, 256, 128, 1, 1,
                (uint)Gm2GgmlType.Q4_K, true, 128UL * 144UL));
            descs.Add(Gm2TensorDesc.Create("blk." + blk + ".ffn_up_exps.weight", 4u, 256, 128, 1, 1,
                upType, true, 128UL * (isMm ? 176UL : 144UL)));
        }

        // 1 interior singleton tensor emitted with n_dims=4
        descs.Add(Gm2TensorDesc.Create("blk.1.ple_conv1d.weight", 4u, 4, 1, 8192, 1,
            (uint)Gm2GgmlType.BF16, true, 4UL * 8192UL * 2UL));

        // 1 true 4D tensor
        descs.Add(Gm2TensorDesc.Create("blk.0.true4d.weight", 4u, 32, 4, 2, 2,
            (uint)Gm2GgmlType.F32, true, 512UL * 4UL));

        // Remaining 591 trailing-singleton n_dims=4 weights
        while (descs.Count < 673) {
            int idx = descs.Count;
            descs.Add(Gm2TensorDesc.Create("blk." + idx + ".misc_proj.weight", 4u, 64, 16, 1, 1,
                (uint)Gm2GgmlType.F16, true, 1024UL * 2UL));
        }

        var gu = new Gm2GuPairResult[64];
        Gm2BatchReport rep;
        Check(GgufM2CompatOracleService.AuditTensorBatch(descs, out rep, gu) == Gm2Status.Ok &&
              rep.TotalTensors == 673 &&
              rep.NDims4RawCount == 673 &&
              rep.NDims4CollapsedCount == 672 &&
              rep.NDims4True4dCount == 1 &&
              rep.InteriorSingletonPreservedCount == 1 &&
              rep.GuPairsChecked == 40 &&
              rep.GuPairsFusable == 34 &&
              rep.GuDtypeMismatches == 6 &&
              rep.GuPairsTruncated == 0 &&
              (rep.Warnings & Gm2Warnings.TrailingSingletonCollapsed) != 0 &&
              (rep.Warnings & Gm2Warnings.GuDtypeMismatchSeparate) != 0,
            "U2 batch: synthetic bartowski 673 n_dims=4 tensors + 6 MoE GU mismatches audited cleanly");

        int foundMm = 0, foundMatch = 0;
        bool allPairsExact = true;
        for (int i = 0; i < rep.GuPairsChecked; i++) {
            bool expectMm = mmSet.Contains((int)gu[i].LayerIndex);
            if (!gu[i].IsMoeExps) { allPairsExact = false; break; }
            if (expectMm) {
                if (gu[i].Status != Gm2GuStatus.DtypeMismatchSeparate || gu[i].FusedAllowed ||
                    gu[i].GateType != (uint)Gm2GgmlType.Q4_K || gu[i].UpType != (uint)Gm2GgmlType.Q5_K) {
                    allPairsExact = false;
                }
                foundMm++;
            } else {
                if (gu[i].Status != Gm2GuStatus.MatchFusable || !gu[i].FusedAllowed) {
                    allPairsExact = false;
                }
                foundMatch++;
            }
        }
        Check(allPairsExact && foundMm == 6 && foundMatch == 34,
            "U2 batch: exact blk.{1,2,3,4,5,7} Q4_K/Q5_K pairs disable fusion; 34 others stay fusable");

        Check(GgufM2CompatOracleService.AuditTensorBatch(descs, out rep, null) == Gm2Status.Ok &&
              rep.GuPairsChecked == 40 && rep.GuDtypeMismatches == 6 && rep.GuPairsTruncated == 0,
            "U2 batch: aggregate-only mode (null guOut) reports counts without truncation");

        var guSmall = new Gm2GuPairResult[4];
        Check(GgufM2CompatOracleService.AuditTensorBatch(descs, out rep, guSmall) == Gm2Status.Ok &&
              rep.GuPairsChecked == 40 && rep.GuPairsTruncated == 36,
            "U2 batch: undersized guOut tracks exact GuPairsTruncated=36");

        var mixDims = new[] {
            Gm2TensorDesc.Create("blk.0.ffn_gate.weight", 4u, 256, 128, 1, 1, (uint)Gm2GgmlType.Q4_K, true, 128UL * 144UL),
            Gm2TensorDesc.Create("blk.0.ffn_up.weight", 2u, 256, 128, 1, 1, (uint)Gm2GgmlType.Q4_K, true, 128UL * 144UL)
        };
        Check(GgufM2CompatOracleService.AuditTensorBatch(mixDims, out rep, guSmall) == Gm2Status.Ok &&
              rep.GuPairsChecked == 1 && rep.GuPairsFusable == 1 && guSmall[0].FusedAllowed,
            "U2 batch: mixed raw n_dims (4 vs 2) with identical canonical shape pairs fusable");

        descs[672].Name = descs[10].Name;
        Check(GgufM2CompatOracleService.AuditTensorBatch(descs, out rep, gu) == Gm2Status.ErrDuplicateTensor &&
              rep.FirstErrorIndex == 672,
            "U2 batch: duplicate tensor name rejected fail-closed at index 672");

        var badGu = new[] {
            Gm2TensorDesc.Create("blk.0.ffn_gate.weight", 4u, 256, 128, 1, 1, (uint)Gm2GgmlType.Q4_K, true, 128UL * 144UL),
            Gm2TensorDesc.Create("blk.0.ffn_up.weight", 4u, 256, 160, 1, 1, (uint)Gm2GgmlType.Q4_K, true, 160UL * 144UL)
        };
        Check(GgufM2CompatOracleService.AuditTensorBatch(badGu, out rep, guSmall) == Gm2Status.ErrGuShapeMismatch,
            "U2 batch: gate/up shape mismatch rejected fail-closed");

        var badNm = new[] {
            Gm2TensorDesc.Create("blk.0.bad\nname", 2u, 32, 4, 1, 1, (uint)Gm2GgmlType.F32, true, 512UL)
        };
        Check(GgufM2CompatOracleService.AuditTensorBatch(badNm, out rep, null) == Gm2Status.ErrInvalidName,
            "U2 batch: control char in tensor name rejected fail-closed");

        var overNm = new[] {
            Gm2TensorDesc.Create(new string('a', 129), 1u, 32, 1, 1, 1, (uint)Gm2GgmlType.F32, true, 128UL)
        };
        Check(GgufM2CompatOracleService.AuditTensorBatch(overNm, out rep, null) == Gm2Status.ErrInvalidName,
            "U2 batch: overlength >128 char tensor name rejected fail-closed");
    }

    // =========================================================================
    // Suite 4: All 65,536 FP16 Encodings, I8 Raw/Sym & F06
    // =========================================================================

    static void CheckTrackU2Fp16ScalesAndI8Dequant()
    {
        bool fp16AllExact = true;
        for (int hi = 0; hi <= 0xFFFF; hi++) {
            ushort h = (ushort)hi;
            double dGot;
            float fGot;
            Gm2Status st = GgufM2CompatOracleService.Fp16ToF64Checked(h, out dGot);
            int exp = (h >> 10) & 0x1F;
            int mant = h & 0x03FF;
            if (exp == 0) {
                if (st != (mant == 0 ? Gm2Status.ErrScaleZero : Gm2Status.ErrScaleSubnormal)) {
                    fp16AllExact = false; break;
                }
            } else if (exp == 31) {
                if (st != (mant == 0 ? Gm2Status.ErrScaleInf : Gm2Status.ErrScaleNan)) {
                    fp16AllExact = false; break;
                }
            } else {
                double dRef = U2OracleFp16ToF64Normal(h);
                if (st != Gm2Status.Ok || !U2BitsEqF64(dGot, dRef) ||
                    GgufM2CompatOracleService.Fp16ToF32Checked(h, out fGot) != Gm2Status.Ok ||
                    !U2BitsEqF32(fGot, (float)dRef)) {
                    fp16AllExact = false; break;
                }
            }
        }
        Check(fp16AllExact, "U2 FP16: all 65,536 IEEE-754 binary16 encodings match independent Pow(2) FP64/F32 oracle bit-exact");

        byte[] raw = new byte[256];
        for (int i = 0; i < 256; i++) raw[i] = (byte)i;
        float[] out256 = new float[256];
        U2FillSentinelA5(out256);
        Check(GgufM2CompatOracleService.DequantI8Raw(raw, 256, new float[255]) == Gm2Status.ErrBufferTooSmall &&
              GgufM2CompatOracleService.DequantI8Raw(new byte[255], 256, out256) == Gm2Status.ErrBufferTooSmall &&
              U2AllSentinelA5(out256),
            "U2 I8 raw: short src/dst rejected with 0xA5 sentinel preserved");

        bool i8RawExact = GgufM2CompatOracleService.DequantI8Raw(raw, 256, out256) == Gm2Status.Ok;
        for (int i = 0; i < 256 && i8RawExact; i++) {
            int q = i < 128 ? i : i - 256;
            if (!U2BitsEqF32(out256[i], q)) i8RawExact = false;
        }
        Check(i8RawExact && U2BitsEqF32(out256[128], -128.0f) &&
              U2BitsEqF32(out256[127], 127.0f) && U2BitsEqF32(out256[255], -1.0f),
            "U2 I8 raw: all 256 signed codepoints including -128/127/-1 exact");

        ushort[] scales = { 0x3C00, 0xBC00, 0x0400, 0x7BFF, 0x3555 };
        byte[] symBlk = new byte[34];
        float[] outSym = new float[64];
        bool symExact = true;
        for (int si = 0; si < scales.Length && symExact; si++) {
            double dRef = U2OracleFp16ToF64Normal(scales[si]);
            for (int blk = 0; blk < 8 && symExact; blk++) {
                U2WriteU16Le(symBlk, 0, scales[si]);
                for (int s = 0; s < 32; s++) symBlk[2 + s] = (byte)(blk * 32 + s);
                Gm2Warnings w = Gm2Warnings.None;
                if (GgufM2CompatOracleService.DequantI8SymBlock(symBlk, outSym, ref w) != Gm2Status.Ok ||
                    (w & Gm2Warnings.AssumedLayoutUsed) == 0) {
                    symExact = false; break;
                }
                for (int s = 0; s < 32; s++) {
                    int cp = blk * 32 + s;
                    int q = cp < 128 ? cp : cp - 256;
                    if (!U2BitsEqF32(outSym[s], (float)(q * dRef))) { symExact = false; break; }
                }
            }
        }
        Check(symExact, "U2 I8 sym: all 256 codepoints across 8 blocks x 5 scales exact with AssumedLayoutUsed warning");

        bool badScaleOk = true;
        Gm2Warnings dw = Gm2Warnings.None;
        for (int i = 0; i < U2BadFp16Scales.Length; i++) {
            U2WriteU16Le(symBlk, 0, U2BadFp16Scales[i]);
            for (int j = 2; j < 34; j++) symBlk[j] = 0x80;
            U2FillSentinelA5(outSym);
            if (GgufM2CompatOracleService.DequantI8SymBlock(symBlk, outSym, ref dw) == Gm2Status.Ok ||
                !U2AllSentinelA5(outSym)) {
                badScaleOk = false; break;
            }
        }
        Check(badScaleOk, "U2 I8 sym: all 11 invalid FP16 scales fail closed leaving 0xA5 sentinel untouched");

        U2WriteU16Le(symBlk, 0, 0x3C00);
        U2FillSentinelA5(outSym);
        Check(GgufM2CompatOracleService.DequantI8SymBlock(new byte[33], outSym, ref dw) == Gm2Status.ErrBufferTooSmall &&
              U2AllSentinelA5(outSym) &&
              GgufM2CompatOracleService.DequantI8SymBlock(symBlk, 0, new float[31], 0, ref dw) == Gm2Status.ErrBufferTooSmall,
            "U2 I8 sym: truncated block/dst rejected with 0xA5 sentinel untouched");

        byte[] symTwo = new byte[68];
        U2WriteU16Le(symTwo, 0, 0x3C00);
        for (int j = 2; j < 34; j++) symTwo[j] = 0x01;
        U2WriteU16Le(symTwo, 34, 0x7E00); // NaN in block 1
        for (int j = 36; j < 68; j++) symTwo[j] = 0x02;
        U2FillSentinelA5(outSym);
        Check(GgufM2CompatOracleService.DequantI8SymRows(symTwo, 2, outSym, ref dw) == Gm2Status.ErrScaleNan &&
              U2AllSentinelA5(outSym),
            "U2 I8 sym rows: NaN in block 1 rejects atomically leaving entire output 0xA5");

        bool susp;
        Array.Clear(symBlk, 0, symBlk.Length);
        Check(GgufM2CompatOracleService.Q8_0IsZeroScalePayload(symBlk, out susp) == Gm2Status.Ok && !susp,
            "U2 F06: Q8_0 +0.0 scale with all-zero payload is clean");
        symBlk[5] = 0x41;
        Check(GgufM2CompatOracleService.Q8_0IsZeroScalePayload(symBlk, out susp) == Gm2Status.Ok && susp,
            "U2 F06: Q8_0 +0.0 scale with non-zero payload flagged suspicious");
        U2WriteU16Le(symBlk, 0, 0x8000);
        Check(GgufM2CompatOracleService.Q8_0IsZeroScalePayload(symBlk, out susp) == Gm2Status.Ok && susp &&
              GgufM2CompatOracleService.Q8_0IsZeroScalePayload(new byte[33], out susp) == Gm2Status.ErrBufferTooSmall,
            "U2 F06: Q8_0 -0.0 scale with non-zero payload flagged and short buffer rejected");
    }

    // =========================================================================
    // Suite 5: Q2_0 Dequant vs Independent Oracle
    // =========================================================================

    static void CheckTrackU2Q2_0Dequant()
    {
        byte[] blk = new byte[18];
        float[] out640 = new float[640];
        ushort[] scales = { 0x3C00, 0xBC00, 0x4200, 0x0400, 0x7BFF };

        bool allBytesExact = true;
        for (int si = 0; si < scales.Length && allBytesExact; si++) {
            double dRef = U2OracleFp16ToF64Normal(scales[si]);
            for (int grp = 0; grp < 16 && allBytesExact; grp++) {
                U2WriteU16Le(blk, 0, scales[si]);
                for (int j = 0; j < 16; j++) blk[2 + j] = (byte)(grp * 16 + j);
                Gm2Warnings w = Gm2Warnings.None;
                if (GgufM2CompatOracleService.DequantQ2_0Block(blk, out640, ref w) != Gm2Status.Ok ||
                    (w & Gm2Warnings.AssumedLayoutUsed) == 0) {
                    allBytesExact = false; break;
                }
                for (int j = 0; j < 64; j++) {
                    byte bv = (byte)(grp * 16 + (j / 4));
                    int code = (bv >> (2 * (j % 4))) & 0x3;
                    if (!U2BitsEqF32(out640[j], (float)((code - 2) * dRef))) {
                        allBytesExact = false; break;
                    }
                }
            }
        }
        Check(allBytesExact, "U2 Q2_0: all 256 packed byte code tuples x 5 scales match oracle bit-exact");

        byte[] row640 = new byte[10 * 18];
        uint seed = 0x12345678u;
        for (int b = 0; b < 10; b++) {
            U2WriteU16Le(row640, b * 18, scales[b % 5]);
            for (int i = 0; i < 16; i++) row640[b * 18 + 2 + i] = (byte)(U2OracleLcg(ref seed) & 0xFF);
        }
        Gm2Warnings dw = Gm2Warnings.None;
        U2FillSentinelA5(out640);
        Check(GgufM2CompatOracleService.DequantQ2_0Rows(new byte[179], 10, out640, ref dw) == Gm2Status.ErrBufferTooSmall &&
              U2AllSentinelA5(out640) &&
              GgufM2CompatOracleService.DequantQ2_0Rows(row640, 10, new float[639], ref dw) == Gm2Status.ErrBufferTooSmall,
            "U2 Q2_0 rows: truncated 179 B src / 639 dst fail closed preserving sentinel");

        bool rowExact = GgufM2CompatOracleService.DequantQ2_0Rows(row640, 10, out640, ref dw) == Gm2Status.Ok;
        for (int b = 0; b < 10 && rowExact; b++) {
            double dRef = U2OracleFp16ToF64Normal(scales[b % 5]);
            for (int i = 0; i < 64; i++) {
                byte bv = row640[b * 18 + 2 + (i / 4)];
                int code = (bv >> (2 * (i % 4))) & 0x3;
                if (!U2BitsEqF32(out640[b * 64 + i], (float)((code - 2) * dRef))) {
                    rowExact = false; break;
                }
            }
        }
        Check(rowExact, "U2 Q2_0 rows: full 640-wide 180 B Agnes row matches oracle bit-exact");

        bool badOk = true;
        float[] out64 = new float[64];
        for (int i = 0; i < U2BadFp16Scales.Length; i++) {
            U2WriteU16Le(blk, 0, U2BadFp16Scales[i]);
            for (int j = 2; j < 18; j++) blk[j] = 0x55;
            U2FillSentinelA5(out64);
            if (GgufM2CompatOracleService.DequantQ2_0Block(blk, out64, ref dw) == Gm2Status.Ok || !U2AllSentinelA5(out64)) {
                badOk = false; break;
            }
        }
        Check(badOk, "U2 Q2_0: all 11 invalid FP16 scales fail closed leaving 0xA5 sentinel untouched");

        U2WriteU16Le(row640, 9 * 18, 0x0001); // subnormal in last block
        U2FillSentinelA5(out640);
        Check(GgufM2CompatOracleService.DequantQ2_0Rows(row640, 10, out640, ref dw) == Gm2Status.ErrScaleSubnormal &&
              U2AllSentinelA5(out640),
            "U2 Q2_0 rows: subnormal scale in block 9 rejects atomically preserving 0xA5 sentinel");
    }

    // =========================================================================
    // Suite 6: TQ1_0 & PTQ1_0 Ternary Dequant + Assumed-Layout Gate
    // =========================================================================

    static void CheckTrackU2Tq1_0AndPtq1_0Dequant()
    {
        byte[] tq = new byte[54];
        byte[] ptq = new byte[54];
        float[] out256 = new float[256];
        ushort sc = 0x3E00; // 1.5
        Gm2Warnings dw = Gm2Warnings.None;

        bool allValidOk = true;
        bool gateBlockedOk = true;
        for (int batch = 0; batch < 6 && allValidOk; batch++) {
            for (int i = 0; i < 48; i++) {
                byte v = (byte)((batch * 48 + i) % 243);
                tq[i] = v;
                ptq[2 + i] = v;
            }
            for (int i = 0; i < 4; i++) {
                byte v = (byte)((batch * 16 + i) % 81);
                tq[48 + i] = v;
                ptq[50 + i] = v;
            }
            U2WriteU16Le(tq, 52, sc);
            U2WriteU16Le(ptq, 0, sc);

            Gm2Warnings wt = Gm2Warnings.None;
            if (GgufM2CompatOracleService.DequantTq1_0Block(tq, out256, ref wt) != Gm2Status.Ok ||
                (wt & Gm2Warnings.AssumedLayoutUsed) == 0 ||
                !U2VerifyTernary(tq, 0, 48, sc, out256)) {
                allValidOk = false; break;
            }

            U2FillSentinelA5(out256);
            if (GgufM2CompatOracleService.DequantPtq1_0Block(ptq, out256, false, ref dw) != Gm2Status.ErrAssumedLayoutBlocked ||
                !U2AllSentinelA5(out256)) {
                gateBlockedOk = false; break;
            }

            Gm2Warnings wp = Gm2Warnings.None;
            if (GgufM2CompatOracleService.DequantPtq1_0Block(ptq, out256, true, ref wp) != Gm2Status.Ok ||
                (wp & Gm2Warnings.AssumedLayoutUsed) == 0 ||
                !U2VerifyTernary(ptq, 2, 50, sc, out256)) {
                allValidOk = false; break;
            }
        }
        Check(allValidOk, "U2 TQ1_0/PTQ1_0: all 243 qs and 81 qh base-3 codepoints match oracle bit-exact");
        Check(gateBlockedOk, "U2 PTQ1_0: fail-closed assumed-layout gate returns ErrAssumedLayoutBlocked and preserves 0xA5");

        tq[48] = 80;
        ptq[50] = 80;
        Check(GgufM2CompatOracleService.DequantTq1_0Block(tq, out256, ref dw) == Gm2Status.Ok &&
              U2VerifyTernary(tq, 0, 48, sc, out256) &&
              GgufM2CompatOracleService.DequantPtq1_0Block(ptq, out256, true, ref dw) == Gm2Status.Ok &&
              U2VerifyTernary(ptq, 2, 50, sc, out256),
            "U2 TQ1_0/PTQ1_0: terminal qh codepoint 80 verified exact");

        bool badQsOk = true;
        for (int bad = 243; bad <= 255; bad++) {
            tq[47] = (byte)bad;
            ptq[49] = (byte)bad;
            U2FillSentinelA5(out256);
            if (GgufM2CompatOracleService.DequantTq1_0Block(tq, out256, ref dw) != Gm2Status.ErrInvalidCodepoint ||
                !U2AllSentinelA5(out256) ||
                GgufM2CompatOracleService.DequantPtq1_0Block(ptq, out256, true, ref dw) != Gm2Status.ErrInvalidCodepoint ||
                !U2AllSentinelA5(out256)) {
                badQsOk = false; break;
            }
        }
        tq[47] = 0; ptq[49] = 0;
        Check(badQsOk, "U2 TQ1_0/PTQ1_0: invalid qs codepoints 243..255 rejected preserving 0xA5 sentinel");

        bool badQhOk = true;
        for (int bad = 81; bad <= 255; bad++) {
            tq[51] = (byte)bad;
            ptq[53] = (byte)bad;
            U2FillSentinelA5(out256);
            if (GgufM2CompatOracleService.DequantTq1_0Block(tq, out256, ref dw) != Gm2Status.ErrInvalidCodepoint ||
                !U2AllSentinelA5(out256) ||
                GgufM2CompatOracleService.DequantPtq1_0Block(ptq, out256, true, ref dw) != Gm2Status.ErrInvalidCodepoint ||
                !U2AllSentinelA5(out256)) {
                badQhOk = false; break;
            }
        }
        tq[51] = 0; ptq[53] = 0;
        Check(badQhOk, "U2 TQ1_0/PTQ1_0: invalid qh codepoints 81..255 rejected preserving 0xA5 sentinel");

        bool badScOk = true;
        for (int i = 0; i < U2BadFp16Scales.Length; i++) {
            U2WriteU16Le(tq, 52, U2BadFp16Scales[i]);
            U2WriteU16Le(ptq, 0, U2BadFp16Scales[i]);
            U2FillSentinelA5(out256);
            if (GgufM2CompatOracleService.DequantTq1_0Block(tq, out256, ref dw) == Gm2Status.Ok ||
                !U2AllSentinelA5(out256) ||
                GgufM2CompatOracleService.DequantPtq1_0Block(ptq, out256, true, ref dw) == Gm2Status.Ok ||
                !U2AllSentinelA5(out256)) {
                badScOk = false; break;
            }
        }
        Check(badScOk, "U2 TQ1_0/PTQ1_0: all 11 invalid FP16 scales rejected preserving 0xA5 sentinel");

        U2WriteU16Le(tq, 52, 0x3C00);
        U2WriteU16Le(ptq, 0, 0x3C00);
        U2FillSentinelA5(out256);
        Check(GgufM2CompatOracleService.DequantTq1_0Block(new byte[53], out256, ref dw) == Gm2Status.ErrBufferTooSmall &&
              GgufM2CompatOracleService.DequantTq1_0Block(tq, new float[255], ref dw) == Gm2Status.ErrBufferTooSmall &&
              GgufM2CompatOracleService.DequantPtq1_0Block(new byte[53], out256, true, ref dw) == Gm2Status.ErrBufferTooSmall &&
              GgufM2CompatOracleService.DequantPtq1_0Block(ptq, new float[255], true, ref dw) == Gm2Status.ErrBufferTooSmall &&
              U2AllSentinelA5(out256),
            "U2 TQ1_0/PTQ1_0: truncated 53 B src / 255 dst rejected preserving 0xA5 sentinel");
    }

    // =========================================================================
    // Suite 7: BF16 ple_conv1d MUL_MAT Cliff Detector
    // =========================================================================

    static void CheckTrackU2Bf16CliffDetector()
    {
        Gm2Bf16CliffReport rep;
        var pleBf16 = Gm2TensorDesc.Create("blk.1.ple_conv1d.weight", 3u, 4, 1, 8192, 1, (uint)Gm2GgmlType.BF16, true, 4UL * 8192UL * 2UL);
        var convBf16 = Gm2TensorDesc.Create("blk.0.conv1d.weight", 2u, 4, 2048, 1, 1, (uint)Gm2GgmlType.BF16, true, 4UL * 2048UL * 2UL);
        var betaBf16 = Gm2TensorDesc.Create("blk.2.ssm_beta_alpha.weight", 2u, 2048, 64, 1, 1, (uint)Gm2GgmlType.BF16, true, 2048UL * 64UL * 2UL);
        var ssmaBf16 = Gm2TensorDesc.Create("blk.2.ssm_a", 1u, 32, 1, 1, 1, (uint)Gm2GgmlType.BF16, true, 64UL);
        var oddOk = Gm2TensorDesc.Create("blk.2.small_proj.weight", 2u, 16, 4, 1, 1, (uint)Gm2GgmlType.BF16, true, 128UL);
        var batchOdd = Gm2TensorDesc.Create("blk.2.batch_proj.weight", 3u, 64, 4, 2, 1, (uint)Gm2GgmlType.BF16, true, 64UL * 4UL * 2UL * 2UL);
        var pleF16 = Gm2TensorDesc.Create("blk.1.ple_conv1d.weight", 3u, 4, 1, 8192, 1, (uint)Gm2GgmlType.F16, true, 4UL * 8192UL * 2UL);
        var pleF32 = Gm2TensorDesc.Create("blk.1.ple_conv1d.weight", 3u, 4, 1, 8192, 1, (uint)Gm2GgmlType.F32, true, 4UL * 8192UL * 4UL);
        var pleVal = Gm2TensorDesc.Create("blk.1.ple_value.weight", 2u, 2048, 2048, 1, 1, (uint)Gm2GgmlType.BF16, true, 2048UL * 2048UL * 2UL);
        var denseBf16 = Gm2TensorDesc.Create("blk.0.ffn_down.weight", 2u, 4096, 11008, 1, 1, (uint)Gm2GgmlType.BF16, true, 4096UL * 11008UL * 2UL);

        Check(GgufM2CompatOracleService.DetectBf16MulmatCliff(pleBf16, out rep) == Gm2Status.Ok &&
              rep.IsCliff && rep.Kind == Gm2CliffKind.PleConv1d && rep.Promote == Gm2PromoteDtype.F32,
            "U2 BF16 cliff: ple_conv1d.weight promotes unconditionally to F32");

        Check(GgufM2CompatOracleService.DetectBf16MulmatCliff(convBf16, out rep) == Gm2Status.Ok &&
              rep.IsCliff && rep.Kind == Gm2CliffKind.Conv1d && rep.Promote == Gm2PromoteDtype.F32 &&
              GgufM2CompatOracleService.DetectBf16MulmatCliff(betaBf16, out rep) == Gm2Status.Ok &&
              rep.IsCliff && rep.Kind == Gm2CliffKind.SsmBetaAlpha && rep.Promote == Gm2PromoteDtype.F32 &&
              GgufM2CompatOracleService.DetectBf16MulmatCliff(ssmaBf16, out rep) == Gm2Status.Ok &&
              rep.IsCliff && rep.Kind == Gm2CliffKind.RecurrenceOrNorm && rep.Promote == Gm2PromoteDtype.F32,
            "U2 BF16 cliff: conv1d, ssm_beta_alpha, and ssm_a promote unconditionally to F32");

        Check(GgufM2CompatOracleService.DetectBf16MulmatCliff(oddOk, out rep) == Gm2Status.Ok &&
              rep.IsCliff && rep.Kind == Gm2CliffKind.OddBatchedBf16 && rep.Promote == Gm2PromoteDtype.F16IfInRange &&
              GgufM2CompatOracleService.DetectBf16MulmatCliff(batchOdd, out rep) == Gm2Status.Ok &&
              rep.IsCliff && rep.Kind == Gm2CliffKind.OddBatchedBf16 && rep.Promote == Gm2PromoteDtype.F16IfInRange,
            "U2 BF16 cliff: odd/small and batched ne[2]>1 BF16 select F16IfInRange");

        ushort[] valsInRange = new ushort[64];
        ushort[] valsOverflow = new ushort[64];
        ushort[] valsSubn = new ushort[64];
        ushort[] valsNan = new ushort[64];
        ushort[] valsInf = new ushort[64];
        ushort[] f16Out = new ushort[64];
        float[] f32Out = new float[64];
        for (int i = 0; i < 64; i++) {
            valsInRange[i] = 0x3F80;
            valsOverflow[i] = 0x3F80;
            valsSubn[i] = 0x3F80;
        }
        valsInRange[0] = 0x0000;
        valsInRange[1] = 0x8000;
        valsInRange[2] = 0x3880; // 2^-14
        valsInRange[3] = 0x477F; // 65280.0
        valsOverflow[63] = 0x5015; // ~1e10
        valsSubn[63] = 0x387F; // < 2^-14
        Array.Copy(valsInRange, valsNan, 64); valsNan[10] = 0x7FC0;
        Array.Copy(valsInRange, valsInf, 64); valsInf[10] = 0xFF80;

        Check(GgufM2CompatOracleService.DetectBf16CliffWithData(oddOk, valsInRange, 64, out rep) == Gm2Status.Ok &&
              rep.Promote == Gm2PromoteDtype.F16 && (rep.Warnings & Gm2Warnings.Bf16PromoteF16) != 0 &&
              GgufM2CompatOracleService.Bf16ToF16ArrayChecked(valsInRange, 64, f16Out) == Gm2Status.Ok &&
              f16Out[0] == 0x0000 && f16Out[1] == 0x8000 && f16Out[2] == 0x0400 && f16Out[3] == 0x7BF8,
            "U2 BF16 cliff: in-range finite normals resolve to F16 with exact RNE encodings");

        U2FillSentinelA5(f16Out);
        Check(GgufM2CompatOracleService.DetectBf16CliffWithData(oddOk, valsOverflow, 64, out rep) == Gm2Status.Ok &&
              rep.Promote == Gm2PromoteDtype.F32 && (rep.Warnings & Gm2Warnings.Bf16PromoteF32) != 0 &&
              GgufM2CompatOracleService.Bf16ToF16ArrayChecked(valsOverflow, 64, f16Out) == Gm2Status.ErrBf16RangeOrNonFinite &&
              U2AllSentinelA5(f16Out),
            "U2 BF16 cliff: 1e10 overflow falls back to F32 and leaves FP16 dst sentinel untouched");

        U2FillSentinelA5(f16Out);
        Check(GgufM2CompatOracleService.DetectBf16CliffWithData(oddOk, valsSubn, 64, out rep) == Gm2Status.Ok &&
              rep.Promote == Gm2PromoteDtype.F32 &&
              GgufM2CompatOracleService.DetectBf16CliffWithData(oddOk, valsNan, 64, out rep) == Gm2Status.Ok &&
              rep.Promote == Gm2PromoteDtype.F32 &&
              GgufM2CompatOracleService.DetectBf16CliffWithData(oddOk, valsInf, 64, out rep) == Gm2Status.Ok &&
              rep.Promote == Gm2PromoteDtype.F32 &&
              GgufM2CompatOracleService.Bf16ToF16ArrayChecked(valsNan, 64, f16Out) == Gm2Status.ErrBf16RangeOrNonFinite &&
              GgufM2CompatOracleService.Bf16ToF16ArrayChecked(valsInf, 64, f16Out) == Gm2Status.ErrBf16RangeOrNonFinite &&
              U2AllSentinelA5(f16Out),
            "U2 BF16 cliff: subnormal, NaN, and Inf fall back to F32 preserving FP16 dst sentinel");

        Check(GgufM2CompatOracleService.Bf16ToF32Array(valsOverflow, 64, f32Out) == Gm2Status.Ok &&
              U2BitsEqF32(f32Out[63], GgufM2CompatOracleService.Bf16ToF32(0x5015)),
            "U2 BF16->F32 array preserves exact IEEE bits for 1e10");

        Check(GgufM2CompatOracleService.DetectBf16MulmatCliff(pleF16, out rep) == Gm2Status.Ok && !rep.IsCliff &&
              GgufM2CompatOracleService.DetectBf16MulmatCliff(pleF32, out rep) == Gm2Status.Ok && !rep.IsCliff &&
              GgufM2CompatOracleService.DetectBf16MulmatCliff(pleVal, out rep) == Gm2Status.Ok && !rep.IsCliff &&
              GgufM2CompatOracleService.DetectBf16MulmatCliff(denseBf16, out rep) == Gm2Status.Ok && !rep.IsCliff,
            "U2 BF16 cliff: F16/F32 ple_conv1d, ple_value, and large dense BF16 stay clean negatives");
    }

    // =========================================================================
    // Suite 8: Bidirectional Alias Table, Fingerprints & Injection Rejection
    // =========================================================================

    static void CheckTrackU2AliasTableAndFingerprints()
    {
        Gm2AliasPair pair;
        Gm2AliasResult res;

        Check(GgufM2CompatOracleService.AliasLookup("minicpmo5", out pair) == Gm2Status.Ok &&
              pair.Id == Gm2AliasId.Minicpmo5 && pair.CanonicalName == "minicpmo5_5" &&
              GgufM2CompatOracleService.AliasLookup("minicpmo5_5", out pair) == Gm2Status.Ok &&
              pair.LegacyName == "minicpmo5",
            "U2 alias: minicpmo5 <-> minicpmo5_5 bidirectional lookup");

        Check(GgufM2CompatOracleService.AliasLookup("glm5next", out pair) == Gm2Status.Ok &&
              pair.Id == Gm2AliasId.Glm5Next && pair.CanonicalName == "glm5-next" &&
              GgufM2CompatOracleService.AliasLookup("glm5-next", out pair) == Gm2Status.Ok &&
              pair.LegacyName == "glm5next",
            "U2 alias: glm5next <-> glm5-next bidirectional lookup");

        Check(GgufM2CompatOracleService.AliasLookup("gemma4_assistant", out pair) == Gm2Status.Ok &&
              pair.Id == Gm2AliasId.Gemma4Assistant && pair.CanonicalName == "gemma4-assistant" &&
              GgufM2CompatOracleService.AliasLookup("gemma4-assistant", out pair) == Gm2Status.Ok &&
              pair.LegacyName == "gemma4_assistant",
            "U2 alias: gemma4_assistant <-> gemma4-assistant bidirectional lookup");

        Check(GgufM2CompatOracleService.AliasLookup(null, out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("minic", out pair) == Gm2Status.ErrUnknownArchOrProj &&
              GgufM2CompatOracleService.AliasLookup("minicpmo5\n", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("minicpmo5;rm", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("minicpmo5\0x", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("minicpmo5\x1b[31m", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("minicpmo5 ", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup("../minicpmo5", out pair) == Gm2Status.ErrInvalidString &&
              GgufM2CompatOracleService.AliasLookup(new string('a', 65), out pair) == Gm2Status.ErrInvalidString,
            "U2 alias: null, empty, injection, NUL, ANSI, space, traversal, and overlength rejected");

        var mCtx = new Gm2Minicpmo5Ctx {
            ProjType = "minicpmo5",
            ClipArch = "clip",
            HasVBlk26 = true,
            VisionLayerCount = 27u,
            ScaleFactor = 16u,
            HasTextPair = true,
            TextArch = "qwen35moe",
            HasRopeSectionOrder = false,
            RopeDimSectionsLen = 4u
        };
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.Ok &&
              res.Canonical == "minicpmo5_5" &&
              (res.Warnings & Gm2Warnings.AliasNormalized) != 0 &&
              (res.Warnings & Gm2Warnings.RopeOrderMissingZyxt) != 0 &&
              res.RopeDefaultedZyxt && res.EffectiveRopeOrder == "zyxt",
            "U2 minicpmo5: legacy + missing rope.section_order warns and defaults to zyxt");

        mCtx.ProjType = "minicpmo5_5";
        mCtx.ScaleFactor = 4u;
        mCtx.HasRopeSectionOrder = true;
        mCtx.RopeSectionOrder = "zyxt";
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.Ok &&
              res.Warnings == Gm2Warnings.None && !res.RopeDefaultedZyxt,
            "U2 minicpmo5: canonical minicpmo5_5 + explicit zyxt passes with zero warnings");

        mCtx.RopeSectionOrder = "xyzt";
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.ErrRopeOrderConflict,
            "U2 minicpmo5: explicit xyzt conflicts with zyxt and fails closed");

        mCtx.RopeSectionOrder = "zyxt\n";
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.ErrInvalidString,
            "U2 minicpmo5: injection newline in rope.section_order rejected");

        mCtx.RopeSectionOrder = "zyxt";
        mCtx.RopeDimSectionsLen = 3u;
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.ErrRopeSectionsInvalid,
            "U2 minicpmo5: rope.dimension_sections len != 4 rejected");

        mCtx.RopeDimSectionsLen = 4u;
        mCtx.ProjType = "minicpmo5";
        mCtx.HasVBlk26 = false;
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.ErrAliasFingerprintFailed,
            "U2 minicpmo5: missing v.blk.26. fingerprint rejected");

        mCtx.HasVBlk26 = true;
        mCtx.ScaleFactor = 8u;
        Check(GgufM2CompatOracleService.NormalizeMinicpmo5Alias(mCtx, out res) == Gm2Status.ErrAliasFingerprintFailed,
            "U2 minicpmo5: invalid scale_factor=8 rejected");

        var gCtx = new Gm2Glm5NextCtx {
            Arch = "glm5next",
            HasBlockCount = true,
            BlockCount = 78UL,
            HasMixedPrefixes = false,
            ExpertCount = 256u,
            ExpertUsedCount = 8u,
            HasKdaOrMlaMeta = true,
            HasBlk0 = true
        };
        Check(GgufM2CompatOracleService.NormalizeGlm5NextAlias(gCtx, out res) == Gm2Status.Ok &&
              res.Canonical == "glm5-next" && res.RemapGlm5Prefix &&
              (res.Warnings & (Gm2Warnings.AliasNormalized | Gm2Warnings.PrefixRemapGlm5)) ==
              (Gm2Warnings.AliasNormalized | Gm2Warnings.PrefixRemapGlm5),
            "U2 glm5next: legacy alias normalizes to glm5-next with prefix remap warning");

        gCtx.Arch = "glm5-next";
        Check(GgufM2CompatOracleService.NormalizeGlm5NextAlias(gCtx, out res) == Gm2Status.Ok &&
              res.Warnings == Gm2Warnings.None && !res.RemapGlm5Prefix,
            "U2 glm5next: canonical glm5-next passes cleanly");

        gCtx.HasMixedPrefixes = true;
        Check(GgufM2CompatOracleService.NormalizeGlm5NextAlias(gCtx, out res) == Gm2Status.ErrPrefixCollision,
            "U2 glm5next: mixed glm5next.*/glm5-next.* prefix collision rejected");

        gCtx.HasMixedPrefixes = false;
        gCtx.HasKdaOrMlaMeta = false;
        Check(GgufM2CompatOracleService.NormalizeGlm5NextAlias(gCtx, out res) == Gm2Status.ErrAliasFingerprintFailed,
            "U2 glm5next: missing KDA/MLA metadata rejected");

        gCtx.HasKdaOrMlaMeta = true;
        gCtx.BlockCount = (1UL << 32) + 4UL;
        Check(GgufM2CompatOracleService.NormalizeGlm5NextAlias(gCtx, out res) == Gm2Status.ErrAliasFingerprintFailed,
            "U2 glm5next: u64 block_count > 128 rejected without u32 truncation wrap");

        var aCtx = new Gm2Gemma4AsstCtx {
            Arch = "gemma4_assistant",
            HasNextnNs = false,
            HasMtpNs = true,
            BlockCount = 4UL,
            IsAdapterOrLora = false,
            EmbeddingLength = 2560UL,
            VocabSize = 262144UL,
            HasTargetDims = true,
            TargetEmbeddingLength = 2560UL,
            TargetVocabSize = 262144UL
        };
        Check(GgufM2CompatOracleService.NormalizeGemma4AssistantAlias(aCtx, out res) == Gm2Status.Ok &&
              res.Canonical == "gemma4-assistant" && res.RemapMtpToNextn &&
              (res.Warnings & (Gm2Warnings.AliasNormalized | Gm2Warnings.MtpNamespaceRemap)) ==
              (Gm2Warnings.AliasNormalized | Gm2Warnings.MtpNamespaceRemap),
            "U2 gemma4_assistant: legacy + mtp.* remaps to gemma4-assistant + nextn.* with warnings");

        aCtx.Arch = "gemma4-assistant";
        aCtx.HasMtpNs = false;
        aCtx.HasNextnNs = true;
        Check(GgufM2CompatOracleService.NormalizeGemma4AssistantAlias(aCtx, out res) == Gm2Status.Ok &&
              res.Warnings == Gm2Warnings.None && !res.RemapMtpToNextn,
            "U2 gemma4_assistant: canonical nextn.* passes cleanly");

        aCtx.HasMtpNs = true;
        Check(GgufM2CompatOracleService.NormalizeGemma4AssistantAlias(aCtx, out res) == Gm2Status.ErrNamespaceConflict,
            "U2 gemma4_assistant: mixed mtp.* + nextn.* rejected");

        aCtx.HasMtpNs = false;
        aCtx.HasNextnNs = false;
        Check(GgufM2CompatOracleService.NormalizeGemma4AssistantAlias(aCtx, out res) == Gm2Status.ErrAliasFingerprintFailed,
            "U2 gemma4_assistant: empty namespace rejected");

        aCtx.HasNextnNs = true;
        aCtx.TargetVocabSize = 128000UL;
        Check(GgufM2CompatOracleService.NormalizeGemma4AssistantAlias(aCtx, out res) == Gm2Status.ErrTargetDimMismatch,
            "U2 gemma4_assistant: target vocab mismatch rejected");

        aCtx.TargetVocabSize = 262144UL;
        aCtx.IsAdapterOrLora = true;
        Check(GgufM2CompatOracleService.NormalizeGemma4AssistantAlias(aCtx, out res) == Gm2Status.ErrAliasFingerprintFailed,
            "U2 gemma4_assistant: adapter/LoRA tag rejected");
    }

    // =========================================================================
    // Suite 9: Synthetic GGUF v2/v3 Disk Header Preflight
    // =========================================================================

    sealed class U2Kv
    {
        internal string Key;
        internal uint ValueType;
        internal object Value;
        internal uint ArrayElemType;
    }

    sealed class U2TensorSpec
    {
        internal string Name;
        internal long[] Dims;
        internal uint GgmlType;
        internal ulong PayloadBytes;
    }

    static void U2WriteGgufString(BinaryWriter bw, string s)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(s);
        bw.Write((ulong)bytes.Length);
        bw.Write(bytes);
    }

    static string U2WriteSyntheticGguf(
        string dir,
        string fileName,
        uint version,
        U2Kv[] kvs,
        U2TensorSpec[] tensors,
        bool truncatePayload = false,
        uint alignment = 32u)
    {
        string path = Path.Combine(dir, fileName);
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var bw = new BinaryWriter(fs, Encoding.UTF8)) {
            bw.Write(GgufM2CompatOracleService.GgufMagic);
            bw.Write(version);
            bw.Write((ulong)tensors.Length);
            bw.Write((ulong)kvs.Length);

            for (int i = 0; i < kvs.Length; i++) {
                U2Kv kv = kvs[i];
                U2WriteGgufString(bw, kv.Key);
                bw.Write(kv.ValueType);
                switch (kv.ValueType) {
                    case 4u: bw.Write((uint)kv.Value); break;
                    case 7u: bw.Write((byte)((bool)kv.Value ? 1 : 0)); break;
                    case 8u: U2WriteGgufString(bw, (string)kv.Value); break;
                    case 9u:
                        uint[] arr = (uint[])kv.Value;
                        bw.Write(kv.ArrayElemType);
                        bw.Write((ulong)arr.Length);
                        for (int k = 0; k < arr.Length; k++) bw.Write(arr[k]);
                        break;
                    case 10u: bw.Write((ulong)kv.Value); break;
                    default: throw new NotSupportedException("Unsupported synthetic KV type " + kv.ValueType);
                }
            }

            ulong offset = 0UL;
            ulong totalData = 0UL;
            for (int i = 0; i < tensors.Length; i++) {
                U2TensorSpec t = tensors[i];
                U2WriteGgufString(bw, t.Name);
                bw.Write((uint)t.Dims.Length);
                for (int d = 0; d < t.Dims.Length; d++) bw.Write((ulong)t.Dims[d]);
                bw.Write(t.GgmlType);
                bw.Write(offset);

                ulong aligned = (t.PayloadBytes + alignment - 1UL) & ~(ulong)(alignment - 1UL);
                offset += aligned;
                totalData = offset;
            }

            long pos = fs.Position;
            long dataStart = (pos + alignment - 1L) & ~(long)(alignment - 1u);
            if (dataStart > pos) bw.Write(new byte[dataStart - pos]);

            long writeLen = truncatePayload ? Math.Max(0L, (long)totalData - 16L) : (long)totalData;
            if (writeLen > 0) bw.Write(new byte[writeLen]);
        }
        return path;
    }

    static void CheckTrackU2GgufFilePreflight()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "arcane-u2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try {
            // 1. Valid clean GGUF v3 M2 file -> Pass
            string validV3 = U2WriteSyntheticGguf(
                tmpDir, "valid_m2_v3.gguf", 3u,
                new[] {
                    new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "llama" }
                },
                new[] {
                    new U2TensorSpec { Name = "blk.0.ffn_gate.weight", Dims = new long[] { 32, 4 }, GgmlType = (uint)Gm2GgmlType.F16, PayloadBytes = 256UL },
                    new U2TensorSpec { Name = "blk.0.ffn_up.weight", Dims = new long[] { 32, 4 }, GgmlType = (uint)Gm2GgmlType.F16, PayloadBytes = 256UL }
                });
            Gm2PreflightReport r = GgufM2CompatOracleService.PreflightGgufFile(validV3);
            Check(r.Verdict == Gm2PreflightVerdict.Pass && r.Status == Gm2Status.Ok &&
                  r.GgufVersion == 3u && r.TensorCount == 2UL && r.Architecture == "llama" &&
                  r.BatchReport.GuPairsFusable == 1 && r.BytesReadFromHeader > 24 && !r.HasAssumedLayoutTensor,
                "U2 preflight: valid GGUF v3 M2 file passes cleanly with bounded header read");

            // 2. Valid GGUF v2 with n_dims=4 trailing singleton -> PassWithWarnings
            string validV2 = U2WriteSyntheticGguf(
                tmpDir, "valid_nd4_v2.gguf", 2u,
                new[] {
                    new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "llama" }
                },
                new[] {
                    new U2TensorSpec { Name = "blk.0.norm.weight", Dims = new long[] { 32, 4, 1, 1 }, GgmlType = (uint)Gm2GgmlType.F32, PayloadBytes = 512UL }
                });
            r = GgufM2CompatOracleService.PreflightGgufFile(validV2);
            Check(r.Verdict == Gm2PreflightVerdict.PassWithWarnings && r.Status == Gm2Status.Ok &&
                  r.GgufVersion == 2u && r.BatchReport.NDims4CollapsedCount == 1 &&
                  (r.Warnings & Gm2Warnings.TrailingSingletonCollapsed) != 0,
                "U2 preflight: GGUF v2 n_dims=4 trailing singleton collapses with warning");

            // 3. MiniCPM-o 5.5 legacy alias + qwen35moe missing zyxt -> PassWithWarnings
            string minicpm = U2WriteSyntheticGguf(
                tmpDir, "minicpmo5_alias.gguf", 3u,
                new[] {
                    new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "qwen35moe" },
                    new U2Kv { Key = "clip.projector_type", ValueType = 8u, Value = "minicpmo5" },
                    new U2Kv { Key = "clip.vision.block_count", ValueType = 4u, Value = 27u },
                    new U2Kv { Key = "clip.vision.scale_factor", ValueType = 4u, Value = 16u },
                    new U2Kv { Key = "qwen35moe.rope.dimension_sections", ValueType = 9u, ArrayElemType = 4u, Value = new uint[] { 16, 16, 16, 16 } }
                },
                new[] {
                    new U2TensorSpec { Name = "v.blk.26.attn.weight", Dims = new long[] { 32, 4 }, GgmlType = (uint)Gm2GgmlType.F16, PayloadBytes = 256UL },
                    new U2TensorSpec { Name = "blk.1.ple_conv1d.weight", Dims = new long[] { 4, 1, 8192 }, GgmlType = (uint)Gm2GgmlType.BF16, PayloadBytes = 65536UL }
                });
            r = GgufM2CompatOracleService.PreflightGgufFile(minicpm);
            Check(r.Verdict == Gm2PreflightVerdict.PassWithWarnings && r.Status == Gm2Status.Ok &&
                  r.HasProjectorAliasResult && r.ProjectorAliasResult.RopeDefaultedZyxt &&
                  r.ProjectorAliasResult.Canonical == "minicpmo5_5" &&
                  (r.Warnings & (Gm2Warnings.AliasNormalized | Gm2Warnings.RopeOrderMissingZyxt | Gm2Warnings.Bf16PromoteF32)) ==
                  (Gm2Warnings.AliasNormalized | Gm2Warnings.RopeOrderMissingZyxt | Gm2Warnings.Bf16PromoteF32) &&
                  r.Bf16Cliffs.Count == 1 && r.Bf16Cliffs[0].Kind == Gm2CliffKind.PleConv1d,
                "U2 preflight: MiniCPM-o 5.5 legacy alias + BF16 ple_conv1d cliff detected and defaulted to zyxt");

            // 4. Gated assumed layout (PTQ1_0 = 143): RefuseAssumedLayout vs PassWithWarnings with opt-in
            string ptqFile = U2WriteSyntheticGguf(
                tmpDir, "ptq1_0_gated.gguf", 3u,
                new[] {
                    new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "llama" }
                },
                new[] {
                    new U2TensorSpec { Name = "blk.0.ffn_down.weight", Dims = new long[] { 256, 1 }, GgmlType = (uint)Gm2GgmlType.PTQ1_0, PayloadBytes = 54UL }
                });
            r = GgufM2CompatOracleService.PreflightGgufFile(ptqFile);
            Check(r.Verdict == Gm2PreflightVerdict.RefuseAssumedLayout &&
                  r.Status == Gm2Status.ErrAssumedLayoutBlocked &&
                  r.HasAssumedLayoutTensor && r.AssumedLayoutTypes.Contains((uint)Gm2GgmlType.PTQ1_0),
                "U2 preflight: PTQ1_0 (143) refused fail-closed without AllowAssumedLayout opt-in");

            r = GgufM2CompatOracleService.PreflightGgufFile(ptqFile, new Gm2PreflightOptions { AllowAssumedLayout = true });
            Check(r.Verdict == Gm2PreflightVerdict.PassWithWarnings && r.Status == Gm2Status.Ok &&
                  (r.Warnings & Gm2Warnings.AssumedLayoutUsed) != 0,
                "U2 preflight: PTQ1_0 (143) passes with warning when AllowAssumedLayout=true");

            // 5. Hadamard-flagged Q2_0 (42) gated by HadamardEnabled
            string hadFile = U2WriteSyntheticGguf(
                tmpDir, "q2_0_hadamard.gguf", 3u,
                new[] {
                    new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "llama" },
                    new U2Kv { Key = "general.hadamard", ValueType = 7u, Value = true }
                },
                new[] {
                    new U2TensorSpec { Name = "blk.0.ffn_down.weight", Dims = new long[] { 640, 1 }, GgmlType = (uint)Gm2GgmlType.Q2_0, PayloadBytes = 180UL }
                });
            r = GgufM2CompatOracleService.PreflightGgufFile(hadFile, new Gm2PreflightOptions { AllowAssumedLayout = true, HadamardEnabled = false });
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrHadamardUnsupported && r.HasHadamardFlag,
                "U2 preflight: Hadamard-flagged Q2_0 rejected when HadamardEnabled=false");
            r = GgufM2CompatOracleService.PreflightGgufFile(hadFile, new Gm2PreflightOptions { AllowAssumedLayout = true, HadamardEnabled = true });
            Check(r.Verdict == Gm2PreflightVerdict.PassWithWarnings && r.Status == Gm2Status.Ok,
                "U2 preflight: Hadamard-flagged Q2_0 passes when both flags opted in");

            // 6. Bad magic
            string badMagic = Path.Combine(tmpDir, "bad_magic.gguf");
            File.WriteAllBytes(badMagic, Encoding.ASCII.GetBytes("BAD!000011112222333344445555"));
            r = GgufM2CompatOracleService.PreflightGgufFile(badMagic);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrInvalidName,
                "U2 preflight: bad GGUF magic rejected fail-closed");

            // 7. Unsupported version 99
            string badVer = Path.Combine(tmpDir, "bad_ver.gguf");
            using (var bw = new BinaryWriter(File.Create(badVer))) {
                bw.Write(GgufM2CompatOracleService.GgufMagic);
                bw.Write(99u);
                bw.Write(1UL);
                bw.Write(0UL);
            }
            r = GgufM2CompatOracleService.PreflightGgufFile(badVer);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrUnknownType,
                "U2 preflight: unsupported GGUF version 99 rejected fail-closed");

            // 8. Truncated header (< 24 bytes)
            string truncHdr = Path.Combine(tmpDir, "trunc_hdr.gguf");
            File.WriteAllBytes(truncHdr, new byte[12]);
            r = GgufM2CompatOracleService.PreflightGgufFile(truncHdr);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrBufferTooSmall,
                "U2 preflight: truncated <24 B header rejected fail-closed");

            // 9. Truncated tensor payload
            string truncPayload = U2WriteSyntheticGguf(
                tmpDir, "trunc_payload.gguf", 3u,
                new[] { new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "llama" } },
                new[] { new U2TensorSpec { Name = "blk.0.w.weight", Dims = new long[] { 32, 4 }, GgmlType = (uint)Gm2GgmlType.F16, PayloadBytes = 256UL } },
                truncatePayload: true);
            r = GgufM2CompatOracleService.PreflightGgufFile(truncPayload);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrBlockSizeMismatch,
                "U2 preflight: truncated tensor payload rejected fail-closed");

            // 10. Huge tensor count overflow
            string hugeTensors = Path.Combine(tmpDir, "huge_tensors.gguf");
            using (var bw = new BinaryWriter(File.Create(hugeTensors))) {
                bw.Write(GgufM2CompatOracleService.GgufMagic);
                bw.Write(3u);
                bw.Write(ulong.MaxValue);
                bw.Write(0UL);
            }
            r = GgufM2CompatOracleService.PreflightGgufFile(hugeTensors);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrTooManyTensors,
                "U2 preflight: huge tensor count (UInt64.MaxValue) rejected fail-closed");

            // 11. Huge metadata KV count overflow
            string hugeKv = Path.Combine(tmpDir, "huge_kv.gguf");
            using (var bw = new BinaryWriter(File.Create(hugeKv))) {
                bw.Write(GgufM2CompatOracleService.GgufMagic);
                bw.Write(3u);
                bw.Write(1UL);
                bw.Write(1000000UL);
            }
            r = GgufM2CompatOracleService.PreflightGgufFile(hugeKv);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrOverflow,
                "U2 preflight: huge metadata count rejected fail-closed");

            // 12. Oversized key/string length rejected cleanly
            string hugeStr = Path.Combine(tmpDir, "huge_str.gguf");
            using (var bw = new BinaryWriter(File.Create(hugeStr))) {
                bw.Write(GgufM2CompatOracleService.GgufMagic);
                bw.Write(3u);
                bw.Write(1UL);
                bw.Write(1UL);
                bw.Write(1UL << 30); // 1 GiB key string claim
            }
            r = GgufM2CompatOracleService.PreflightGgufFile(hugeStr);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrOverflow,
                "U2 preflight: oversized metadata string length rejected within bounded read");

            // 13. NVFP4 (40) fractal fork collision tag rejected
            string t40Fork = U2WriteSyntheticGguf(
                tmpDir, "t40_fractal.gguf", 3u,
                new[] {
                    new U2Kv { Key = "general.architecture", ValueType = 8u, Value = "llama" },
                    new U2Kv { Key = "general.quant_tag", ValueType = 8u, Value = "Fractal-64" }
                },
                new[] {
                    new U2TensorSpec { Name = "blk.0.ffn_down.weight", Dims = new long[] { 64, 4 }, GgmlType = (uint)Gm2GgmlType.NVFP4, PayloadBytes = 144UL }
                });
            r = GgufM2CompatOracleService.PreflightGgufFile(t40Fork);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrType40ForkCollision,
                "U2 preflight: NVFP4 (40) with Fractal-64 quant_tag rejected fail-closed");

            // 14. Missing file & null path fail cleanly
            r = GgufM2CompatOracleService.PreflightGgufFile(null);
            Check(r.Verdict == Gm2PreflightVerdict.Fail && r.Status == Gm2Status.ErrNullArg,
                "U2 preflight: null path fails closed cleanly");
            r = GgufM2CompatOracleService.PreflightGgufFile(Path.Combine(tmpDir, "does_not_exist.gguf"));
            Check(r.Verdict == Gm2PreflightVerdict.Fail,
                "U2 preflight: nonexistent file fails closed cleanly");
        } finally {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }
}
