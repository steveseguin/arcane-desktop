using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackT2Backend()
    {
        CheckTrackT2HopAdvisorFastPathAndCliff();
        CheckTrackT2HopAdvisorRescueAndRing();
        CheckTrackT2HopAdvisorVramBudgetAndValidation();
        CheckTrackT2HopAdvisorTelemetry();
        CheckTrackT2SupportBundleDeterminismAndCanaries();
        CheckTrackT2SupportBundlePathScrubAndLeakAudit();
        CheckTrackT2SupportBundleDiskExportSecurity();
        CheckTrackT2SupportBundleWorkbenchAndIkcIntegration();
    }

    static string CreateTempT2Dir(string suffix)
    {
        string path = Path.Combine(Path.GetTempPath(), "arcane-t2-" + suffix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    static void SafeDeleteT2Dir(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try {
            foreach (string entry in Directory.GetFileSystemEntries(path)) {
                try {
                    FileAttributes attrs = File.GetAttributes(entry);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) {
                        if ((attrs & FileAttributes.Directory) != 0) Directory.Delete(entry, recursive: false);
                        else File.Delete(entry);
                    } else if ((attrs & FileAttributes.Directory) != 0) {
                        SafeDeleteT2Dir(entry);
                    } else {
                        File.SetAttributes(entry, FileAttributes.Normal);
                        File.Delete(entry);
                    }
                } catch { }
            }
            File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(path, recursive: false);
        } catch { }
    }

    static bool TryCreateJunctionT2(string linkPath, string targetPath)
    {
        try {
            var psi = new ProcessStartInfo {
                FileName = "cmd.exe",
                Arguments = "/c mklink /J \"" + linkPath + "\" \"" + targetPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi)) {
                proc.WaitForExit(5000);
                return proc.ExitCode == 0 && Directory.Exists(linkPath);
            }
        } catch {
            return false;
        }
    }

    static void CheckTrackT2HopAdvisorFastPathAndCliff()
    {
        var advisor = new H1HybridHopTransportAdvisor();

        // 1. Constants match live Win11 B70 + RX 9060 XT H1 transfer contract.
        Check(H1HybridHopTransportAdvisor.PalFastPathCliffBytes == 65536,
            "T2 H1 hop: PAL fast-path cliff constant is exact 65,536 bytes (64 KiB)");
        Check(H1HybridHopTransportAdvisor.DefaultMaxWddmSubmissionMs == 45.0,
            "T2 H1 hop: default WDDM submission cap is 45.0 ms");
        Check(H1HybridHopTransportAdvisor.DefaultMinSqnrDb == 34.0,
            "T2 H1 hop: default minimum SQNR floor is 34.0 dB");
        Check(H1HybridHopTransportAdvisor.CoResidentMaxAdditionalVramMiB == 1250.0,
            "T2 H1 hop: co-resident secondary-GPU allocation cap is 1,250 MiB");
        Check(H1HybridHopTransportAdvisor.Q80BlockElements == 32 &&
            H1HybridHopTransportAdvisor.Q80BlockBytes == 34,
            "T2 H1 hop: GGML Q8_0 packing geometry is 34 bytes per 32 elements");

        // 2. M=1 fast-path regimes: 4 KiB, 8 KiB, 16 KiB (FP16).
        var m1_4k = advisor.Plan(new HopPayloadSpec { BatchTokens = 1, HiddenDim = 2048, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(m1_4k.Accepted && m1_4k.RawPayloadBytes == 4096 && m1_4k.WirePayloadBytes == 4096 &&
            m1_4k.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            m1_4k.Encoding == H1PayloadEncoding.UncompressedFp16 &&
            m1_4k.IntegrityMode == H1IntegrityMode.BitExactUncompressed &&
            m1_4k.BitExact && m1_4k.TargetLatencyUs == 30.0 && m1_4k.RingDepth == 1 && m1_4k.ChunkCount == 1,
            "T2 H1 hop: M=1 4 KiB FP16 selects OpenClPalPinnedHostPtr + UncompressedFp16 bit-exact fast path");

        var m1_8k = advisor.Plan(new HopPayloadSpec { BatchTokens = 1, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(m1_8k.Accepted && m1_8k.RawPayloadBytes == 8192 &&
            m1_8k.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            m1_8k.Encoding == H1PayloadEncoding.UncompressedFp16 && m1_8k.BitExact,
            "T2 H1 hop: M=1 8 KiB FP16 selects OpenClPalPinnedHostPtr + UncompressedFp16");

        var m1_16k = advisor.Plan(new HopPayloadSpec { BatchTokens = 1, HiddenDim = 8192, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(m1_16k.Accepted && m1_16k.RawPayloadBytes == 16384 &&
            m1_16k.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            m1_16k.Encoding == H1PayloadEncoding.UncompressedFp16 && m1_16k.BitExact,
            "T2 H1 hop: M=1 16 KiB FP16 selects OpenClPalPinnedHostPtr + UncompressedFp16");

        // 3. Bit-exact preservation for M=1 BF16 and FP32.
        var m1_bf16 = advisor.Plan(new HopPayloadSpec { BatchTokens = 1, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Bf16 });
        Check(m1_bf16.Accepted && m1_bf16.RawPayloadBytes == 8192 &&
            m1_bf16.Encoding == H1PayloadEncoding.UncompressedBf16 && m1_bf16.BitExact,
            "T2 H1 hop: M=1 BF16 preserves bit-exact UncompressedBf16 encoding");

        var m1_fp32 = advisor.Plan(new HopPayloadSpec { BatchTokens = 1, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp32 });
        Check(m1_fp32.Accepted && m1_fp32.RawPayloadBytes == 16384 &&
            m1_fp32.Encoding == H1PayloadEncoding.UncompressedFp32 && m1_fp32.BitExact,
            "T2 H1 hop: M=1 FP32 preserves bit-exact UncompressedFp32 encoding");

        // 4. M=1 oversized (> 64 KiB) keeps OpenClPalPinnedHostPtr bit-exact with warning note.
        var m1_big = advisor.Plan(new HopPayloadSpec { BatchTokens = 1, HiddenDim = 40960, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(m1_big.Accepted && m1_big.RawExceedsPalCliff &&
            m1_big.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            m1_big.Encoding == H1PayloadEncoding.UncompressedFp16 &&
            m1_big.BitExact && m1_big.Notes.Any(n => n.Contains("64 KiB")),
            "T2 H1 hop: M=1 > 64 KiB keeps bit-exact fast path and records PAL cliff note");

        // 5. Exact 65,536 B vs 65,537 B cliff boundary checks.
        Check(!H1HybridHopTransportAdvisor.ExceedsPalFastPathCliff(65536),
            "T2 H1 hop: exact 65,536 B does NOT exceed PAL cliff");
        Check(H1HybridHopTransportAdvisor.ExceedsPalFastPathCliff(65537),
            "T2 H1 hop: 65,537 B DOES exceed PAL cliff");
        Check(H1HybridHopTransportAdvisor.SelectLaneForByteSizes(8, 65536, 34816) == H1TransportLane.OpenClPalPinnedHostPtr,
            "T2 H1 hop: raw 65,536 B stays on OpenClPalPinnedHostPtr");
        Check(H1HybridHopTransportAdvisor.SelectLaneForByteSizes(8, 65537, 65536) == H1TransportLane.OpenClPalPinnedHostPtr,
            "T2 H1 hop: raw 65,537 B with packed 65,536 B rescues onto OpenClPalPinnedHostPtr (M>=4)");
        Check(H1HybridHopTransportAdvisor.SelectLaneForByteSizes(8, 65537, 65537) == H1TransportLane.HipDepth2DoubleBufferedRing,
            "T2 H1 hop: raw 65,537 B and packed 65,537 B shifts to HipDepth2DoubleBufferedRing");
        Check(H1HybridHopTransportAdvisor.SelectLaneForByteSizes(3, 65537, 34816) == H1TransportLane.HipDepth2DoubleBufferedRing,
            "T2 H1 hop: M=3 crossing 65,537 B does not enter M>=4 Q8_0 PAL rescue lane");

        // Real shape sitting EXACTLY on 65,536 B: M=8, d=4096, FP16 -> 65,536 B.
        var exact64k = advisor.Plan(new HopPayloadSpec { BatchTokens = 8, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(exact64k.Accepted && exact64k.RawPayloadBytes == 65536 && !exact64k.RawExceedsPalCliff &&
            !exact64k.Q80RescuedPalCliff && exact64k.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            exact64k.Encoding == H1PayloadEncoding.UncompressedFp16,
            "T2 H1 hop: M=8 d=4096 FP16 (exact 65,536 B) stays uncompressed on PAL fast path");

        // Stepping 1 token past exact 64 KiB: M=9, d=4096, FP16 -> 73,728 B raw, 39,168 B Q8_0.
        var justOver64k = advisor.Plan(new HopPayloadSpec { BatchTokens = 9, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(justOver64k.Accepted && justOver64k.RawPayloadBytes == 73728 && justOver64k.Q80PackedBytes == 39168 &&
            justOver64k.RawExceedsPalCliff && justOver64k.Q80RescuedPalCliff &&
            justOver64k.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            justOver64k.Encoding == H1PayloadEncoding.GpuQ80Packed &&
            justOver64k.IntegrityMode == H1IntegrityMode.Sse42Crc32C,
            "T2 H1 hop: M=9 d=4096 FP16 crosses cliff uncompressed and triggers GPU-Q8_0 PAL cliff rescue");

        // Non-multiple-of-32 hidden dim rounds Q8_0 blocks up conservatively.
        Check(H1HybridHopTransportAdvisor.ComputeQ80PackedBytes(1, 33) == 68,
            "T2 H1 hop: Q8_0 byte count rounds partial 32-element block upward (33 -> 2 blocks -> 68 B)");
    }

    static void CheckTrackT2HopAdvisorRescueAndRing()
    {
        var advisor = new H1HybridHopTransportAdvisor();

        // 1. Live Win11 cliff-rescue regime: M=12, d=4096, FP16 (98,304 B raw -> 52,224 B Q8_0 <= 65,536 B).
        var rescue = advisor.Plan(new HopPayloadSpec { BatchTokens = 12, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(rescue.Accepted && rescue.RawPayloadBytes == 98304 && rescue.Q80PackedBytes == 52224 &&
            rescue.WirePayloadBytes == 52224 && rescue.RawExceedsPalCliff && rescue.Q80RescuedPalCliff &&
            rescue.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            rescue.Encoding == H1PayloadEncoding.GpuQ80Packed &&
            rescue.IntegrityMode == H1IntegrityMode.Sse42Crc32C &&
            !rescue.BitExact && rescue.CompressionRatio > 1.8 &&
            rescue.Notes.Any(n => n.Contains("4.28x")),
            "T2 H1 hop: M=12 d=4096 FP16 triggers 4.28x GPU-Q8_0 cliff rescue onto OpenClPalPinnedHostPtr");

        // 2. Boundary M=4 cliff rescue: M=4, d=8193, FP16 (65,544 B raw -> 34,952 B Q8_0 <= 65,536 B).
        var m4Rescue = advisor.Plan(new HopPayloadSpec { BatchTokens = 4, HiddenDim = 8193, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(m4Rescue.Accepted && m4Rescue.RawExceedsPalCliff && m4Rescue.Q80RescuedPalCliff &&
            m4Rescue.Lane == H1TransportLane.OpenClPalPinnedHostPtr &&
            m4Rescue.Encoding == H1PayloadEncoding.GpuQ80Packed,
            "T2 H1 hop: M=4 crossing 64 KiB raw with Q8_0 <= 64 KiB rescues onto PAL pinned host ptr");

        // 3. M=2 crossing 64 KiB raw falls into HipDepth2DoubleBufferedRing rather than M>=4 rescue.
        var m2NoRescue = advisor.Plan(new HopPayloadSpec { BatchTokens = 2, HiddenDim = 16385, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(m2NoRescue.Accepted && !m2NoRescue.Q80RescuedPalCliff &&
            m2NoRescue.Lane == H1TransportLane.HipDepth2DoubleBufferedRing &&
            m2NoRescue.Encoding == H1PayloadEncoding.GpuQ80Packed &&
            m2NoRescue.IntegrityMode == H1IntegrityMode.Sse42Crc32C &&
            m2NoRescue.RingDepth == 2,
            "T2 H1 hop: M=2 crossing 64 KiB routes to HipDepth2DoubleBufferedRing (M>=4 required for rescue)");

        // 4. Large prefill burst: M=256, d=8192, FP16 (4 MiB raw, 2.125 MiB Q8_0 > 64 KiB).
        var burst = advisor.Plan(new HopPayloadSpec { BatchTokens = 256, HiddenDim = 8192, ActivationDtype = H1ActivationDtype.Fp16 });
        Check(burst.Accepted && burst.RawPayloadBytes == 4194304 && burst.Q80PackedBytes == 2228224 &&
            burst.WirePayloadBytes == 2228224 &&
            burst.Lane == H1TransportLane.HipDepth2DoubleBufferedRing &&
            burst.Encoding == H1PayloadEncoding.GpuQ80Packed &&
            burst.IntegrityMode == H1IntegrityMode.Sse42Crc32C &&
            burst.RingDepth == 2 && burst.ChunkCount == 3 &&
            burst.MaxChunkBytes <= H1HybridHopTransportAdvisor.DefaultMaxRingChunkBytes &&
            burst.EstimatedChunkSubmissionMs <= 45.0,
            "T2 H1 hop: M=256 d=8192 FP16 uses depth-2 HIP ring + Q8_0 + CRC32C with 3 chunks <= 45 ms");

        // 5. WDDM 45 ms submission cap drives chunk count upward for slow large prefill burst.
        var wddmChunked = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 256,
            HiddenDim = 8192,
            ActivationDtype = H1ActivationDtype.Fp16,
            MaxWddmSubmissionMs = 45.0,
            EstimatedFullBurstMs = 160.0
        });
        Check(wddmChunked.Accepted && wddmChunked.ChunkCount == 5 &&
            wddmChunked.EstimatedChunkSubmissionMs <= 45.0 &&
            wddmChunked.EstimatedChunkSubmissionMs == 32.0,
            "T2 H1 hop: 160 ms burst splits into 5 chunks (32 ms/chunk <= 45 ms WDDM cap)");

        // 6. Tighter custom WDDM cap (20 ms) splits further cleanly.
        var wddmTight = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 256,
            HiddenDim = 8192,
            MaxWddmSubmissionMs = 20.0,
            EstimatedFullBurstMs = 100.0
        });
        Check(wddmTight.Accepted && wddmTight.ChunkCount >= 6 &&
            wddmTight.EstimatedChunkSubmissionMs <= 20.0,
            "T2 H1 hop: custom 20 ms WDDM cap increases chunk count to keep every submission <= 20 ms");

        // 7. Public JSON serialization & summary line.
        string planJson = Json.Write(burst.ToPublicJsonObject());
        Check(planJson.Contains("\"lane\":\"HipDepth2DoubleBufferedRing\"") &&
            planJson.Contains("\"integrity_mode\":\"Sse42Crc32C\"") &&
            burst.SummaryLine.Contains("hop_advisor: lane=HipDepth2DoubleBufferedRing"),
            "T2 H1 hop: ToPublicJsonObject and SummaryLine emit complete deterministic contract");
    }

    static void CheckTrackT2HopAdvisorVramBudgetAndValidation()
    {
        var advisor = new H1HybridHopTransportAdvisor();

        // 1. Co-resident server exact boundary: 1,250 MiB passes, 1,250.1 MiB fails closed!
        var coResExact = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 12,
            HiddenDim = 4096,
            CoResidentServerDetected = true,
            CoResidentReservedMiB = 11500.0,
            SecondaryGpuFreeVramMiB = 4096.0,
            RequestedAdditionalAllocationMiB = 1250.0
        });
        Check(coResExact.Accepted && coResExact.WithinVramBudget &&
            coResExact.MaxAllowedAdditionalVramMiB == 1250.0 &&
            coResExact.CoResidentServerDetected,
            "T2 H1 hop: co-resident secondary GPU accepts exact 1,250 MiB additional allocation");

        var coResOver = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 12,
            HiddenDim = 4096,
            CoResidentReservedMiB = 11500.0,
            SecondaryGpuFreeVramMiB = 4096.0,
            RequestedAdditionalAllocationMiB = 1250.1
        });
        Check(!coResOver.Accepted && !coResOver.WithinVramBudget &&
            coResOver.RejectionCode == "co_resident_vram_budget_exceeded" &&
            coResOver.Lane == H1TransportLane.None,
            "T2 H1 hop: co-resident secondary GPU rejects 1,250.1 MiB fail-closed even when free VRAM > 1,250 MiB");

        // 2. Caller cannot loosen co-resident cap above 1,250 MiB, only tighten below it.
        var coResCannotLoosen = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 12,
            HiddenDim = 4096,
            CoResidentServerDetected = true,
            SecondaryGpuFreeVramMiB = 8192.0,
            MaxAdditionalAllocationMiB = 3000.0,
            RequestedAdditionalAllocationMiB = 1500.0
        });
        Check(!coResCannotLoosen.Accepted &&
            coResCannotLoosen.RejectionCode == "co_resident_vram_budget_exceeded" &&
            coResCannotLoosen.MaxAllowedAdditionalVramMiB == 1250.0,
            "T2 H1 hop: caller MaxAdditionalAllocationMiB cannot raise co-resident cap above 1,250 MiB");

        var coResTightened = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 12,
            HiddenDim = 4096,
            CoResidentServerDetected = true,
            SecondaryGpuFreeVramMiB = 8192.0,
            MaxAdditionalAllocationMiB = 512.0,
            RequestedAdditionalAllocationMiB = 600.0
        });
        Check(!coResTightened.Accepted && coResTightened.MaxAllowedAdditionalVramMiB == 512.0 &&
            coResTightened.RejectionCode == "secondary_gpu_vram_exhausted",
            "T2 H1 hop: caller can tighten co-resident cap below 1,250 MiB");

        // 3. Standalone (non-co-resident) allows > 1,250 MiB when free VRAM permits, rejects if free VRAM insufficient.
        var standaloneOk = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 12,
            HiddenDim = 4096,
            CoResidentServerDetected = false,
            CoResidentReservedMiB = 0.0,
            SecondaryGpuFreeVramMiB = 4096.0,
            RequestedAdditionalAllocationMiB = 2000.0
        });
        Check(standaloneOk.Accepted && standaloneOk.MaxAllowedAdditionalVramMiB == 4096.0,
            "T2 H1 hop: standalone mode allows 2,000 MiB when 4,096 MiB free VRAM available");

        var standaloneOom = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 12,
            HiddenDim = 4096,
            SecondaryGpuFreeVramMiB = 256.0,
            RequestedAdditionalAllocationMiB = 300.0
        });
        Check(!standaloneOom.Accepted && standaloneOom.RejectionCode == "secondary_gpu_vram_exhausted",
            "T2 H1 hop: rejects allocation exceeding SecondaryGpuFreeVramMiB");

        // 4. Single-submission fast path rejects EstimatedFullBurstMs exceeding WDDM cap.
        var fastWddmOver = advisor.Plan(new HopPayloadSpec {
            BatchTokens = 1,
            HiddenDim = 4096,
            MaxWddmSubmissionMs = 45.0,
            EstimatedFullBurstMs = 46.0
        });
        Check(!fastWddmOver.Accepted && fastWddmOver.RejectionCode == "wddm_submission_cap_exceeded",
            "T2 H1 hop: single-submission PAL fast path rejects estimated time > 45 ms");

        // 5. Invalid spec inputs fail closed cleanly.
        Check(!advisor.Plan(new HopPayloadSpec { BatchTokens = 0 }).Accepted,
            "T2 H1 hop: rejects BatchTokens == 0");
        Check(!advisor.Plan(new HopPayloadSpec { HiddenDim = -1 }).Accepted,
            "T2 H1 hop: rejects negative HiddenDim");
        Check(!advisor.Plan(new HopPayloadSpec { MaxWddmSubmissionMs = double.NaN }).Accepted,
            "T2 H1 hop: rejects NaN MaxWddmSubmissionMs");
        Check(!advisor.Plan(new HopPayloadSpec { MinSqnrDb = 0.0 }).Accepted,
            "T2 H1 hop: rejects zero MinSqnrDb");
        Check(!advisor.Plan(new HopPayloadSpec { SecondaryGpuFreeVramMiB = double.PositiveInfinity }).Accepted,
            "T2 H1 hop: rejects infinite SecondaryGpuFreeVramMiB");
        Check(!advisor.Plan(new HopPayloadSpec { CoResidentReservedMiB = -5.0 }).Accepted,
            "T2 H1 hop: rejects negative CoResidentReservedMiB");
        Check(!advisor.Plan(new HopPayloadSpec { MaxRingChunkBytes = 0 }).Accepted,
            "T2 H1 hop: rejects zero MaxRingChunkBytes");
        Check(!advisor.Plan(new HopPayloadSpec { RequestedAdditionalAllocationMiB = double.NaN }).Accepted,
            "T2 H1 hop: rejects NaN RequestedAdditionalAllocationMiB");
        Check(!advisor.Plan(new HopPayloadSpec { EstimatedFullBurstMs = -1.0 }).Accepted,
            "T2 H1 hop: rejects negative EstimatedFullBurstMs");

        bool nullThrown = false;
        try { advisor.Plan(null); } catch (ArgumentNullException) { nullThrown = true; }
        Check(nullThrown, "T2 H1 hop: Plan(null) throws ArgumentNullException");
    }

    static void CheckTrackT2HopAdvisorTelemetry()
    {
        var advisor = new H1HybridHopTransportAdvisor();
        var spec = new HopPayloadSpec { BatchTokens = 12, HiddenDim = 4096 };
        var plan = advisor.Plan(spec);

        // 1. Clean passing telemetry (including exact boundary values).
        var ok = advisor.EvaluateObservedHopTelemetry(spec, new H1HopTelemetrySample {
            SqnrDb = 34.0,
            SubmissionMs = 45.0,
            LatencyUs = 29.8,
            CrcValid = true,
            NonFiniteCount = 0
        });
        Check(ok.Accepted && ok.Status == "pass" && ok.LatencyGatePassed &&
            ok.FailureCodes.Length == 0 && ok.Warnings.Length == 0,
            "T2 H1 telemetry: exact boundary SqnrDb=34.0, SubmissionMs=45.0, CrcValid=true, NonFinite=0 passes");

        // 2. SQNR below floor fails closed.
        var lowSqnr = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 33.99,
            SubmissionMs = 4.0,
            CrcValid = true,
            NonFiniteCount = 0
        });
        Check(!lowSqnr.Accepted && lowSqnr.Status == "fail" && lowSqnr.HasFailureCode("sqnr_below_floor"),
            "T2 H1 telemetry: SQNR 33.99 dB < 34.0 dB fails closed");

        // 3. WDDM submission timeout (> 45 ms) fails closed.
        var slowWddm = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 42.0,
            SubmissionMs = 45.01,
            CrcValid = true,
            NonFiniteCount = 0
        });
        Check(!slowWddm.Accepted && slowWddm.HasFailureCode("wddm_submission_exceeded"),
            "T2 H1 telemetry: SubmissionMs 45.01 > 45.0 fails closed");

        // 4. CRC mismatch fails closed.
        var badCrc = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 42.0,
            SubmissionMs = 2.0,
            CrcValid = false,
            NonFiniteCount = 0
        });
        Check(!badCrc.Accepted && badCrc.HasFailureCode("crc_mismatch"),
            "T2 H1 telemetry: CrcValid=false fails closed");

        // 5. Non-finite count > 0 or < 0 fails closed.
        var nanFound = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 42.0,
            SubmissionMs = 2.0,
            CrcValid = true,
            NonFiniteCount = 1
        });
        Check(!nanFound.Accepted && nanFound.HasFailureCode("nonfinite_detected"),
            "T2 H1 telemetry: NonFiniteCount=1 fails closed");

        var negNf = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 42.0,
            SubmissionMs = 2.0,
            CrcValid = true,
            NonFiniteCount = -1
        });
        Check(!negNf.Accepted && negNf.HasFailureCode("nonfinite_detected"),
            "T2 H1 telemetry: negative NonFiniteCount fails closed");

        // 6. NaN/Inf telemetry fields fail closed without throwing.
        var nanMetrics = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = double.NaN,
            SubmissionMs = double.PositiveInfinity,
            LatencyUs = double.NegativeInfinity,
            CrcValid = true,
            NonFiniteCount = 0
        });
        Check(!nanMetrics.Accepted &&
            nanMetrics.HasFailureCode("invalid_sqnr") &&
            nanMetrics.HasFailureCode("invalid_submission_ms") &&
            nanMetrics.HasFailureCode("invalid_latency_us") &&
            nanMetrics.Summary.Contains("nonfinite"),
            "T2 H1 telemetry: NaN/Infinity SQNR, SubmissionMs, and LatencyUs all fail closed");

        // 7. Fast-path latency > 30 us warns by default, fails when EnforceFastPathLatencyGate=true.
        var slowFastPathWarn = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 40.0,
            SubmissionMs = 1.0,
            LatencyUs = 35.0,
            CrcValid = true,
            NonFiniteCount = 0
        });
        Check(slowFastPathWarn.Accepted && slowFastPathWarn.Status == "warn" &&
            !slowFastPathWarn.LatencyGatePassed &&
            slowFastPathWarn.HasWarningCode("fast_path_latency_above_30us"),
            "T2 H1 telemetry: LatencyUs=35.0 warns against 30 us fast-path target");

        var slowFastPathStrict = advisor.EvaluateObservedHopTelemetry(plan, new H1HopTelemetrySample {
            SqnrDb = 40.0,
            SubmissionMs = 1.0,
            LatencyUs = 35.0,
            CrcValid = true,
            NonFiniteCount = 0,
            EnforceFastPathLatencyGate = true
        });
        Check(!slowFastPathStrict.Accepted && slowFastPathStrict.HasFailureCode("fast_path_latency_exceeded"),
            "T2 H1 telemetry: EnforceFastPathLatencyGate=true fails LatencyUs > 30 us");

        // 8. Telemetry evaluated against a rejected plan inherits plan_rejected failure.
        var rejectedPlan = advisor.Plan(new HopPayloadSpec { BatchTokens = 0 });
        var rejEval = advisor.EvaluateObservedHopTelemetry(rejectedPlan, new H1HopTelemetrySample {
            SqnrDb = 42.0,
            SubmissionMs = 1.0,
            CrcValid = true,
            NonFiniteCount = 0
        });
        Check(!rejEval.Accepted && rejEval.HasFailureCode("plan_rejected"),
            "T2 H1 telemetry: rejected transport plan causes telemetry evaluation to fail closed");
    }

    static void CheckTrackT2SupportBundleDeterminismAndCanaries()
    {
        var exporter = new SupportBundleExporterService();
        var fixedTime = new DateTimeOffset(2027, 1, 2, 11, 15, 0, TimeSpan.Zero);

        // 1. Deterministic canonical SHA-256 across repeated builds with identical inputs.
        var req1 = new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            ExtraEnvironmentVars = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["B70_HOST_CACHE_MB"] = "2048",
                ["ARCANE_ZERO_ARCHIVE"] = "1"
            },
            CustomNotes = new[] { "note-alpha", "note-beta" }
        };
        var req2 = new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            ExtraEnvironmentVars = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ARCANE_ZERO_ARCHIVE"] = "1",
                ["B70_HOST_CACHE_MB"] = "2048"
            },
            CustomNotes = new[] { "note-alpha", "note-beta" }
        };
        var doc1 = exporter.BuildBundle(req1);
        var doc2 = exporter.BuildBundle(req2);
        Check(doc1.SchemaVersion == "arcane-support-bundle-v1" &&
            doc1.GeneratedUtc == "2027-01-02T11:15:00.0000000+00:00" &&
            doc1.SecretLeakAuditPassed &&
            IkcReceiptVerifierService.IsSha256Hex(doc1.CanonicalSha256) &&
            doc1.CanonicalSha256 == doc2.CanonicalSha256 &&
            doc1.BundleJson == doc2.BundleJson &&
            doc1.BundleMarkdown == doc2.BundleMarkdown &&
            doc1.CanonicalSha256 == SupportBundleExporterService.ComputeCanonicalSha256(doc1),
            "T2 bundle: identical inputs in different dict order yield identical canonical SHA-256, JSON, and Markdown");

        // Changing a single note changes canonical SHA-256.
        var doc3 = exporter.BuildBundle(new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            ExtraEnvironmentVars = req1.ExtraEnvironmentVars,
            CustomNotes = new[] { "note-alpha", "note-gamma" }
        });
        Check(doc3.CanonicalSha256 != doc1.CanonicalSha256,
            "T2 bundle: mutating note content changes canonical SHA-256");

        // 2. Comprehensive secret-canary scrubbing across env vars, error strings, and custom notes.
        string awsCanary = "AKIAFAKE0123456789AB";
        string openaiCanary = "sk-proj-CanarySecretValue9876543210";
        string anthropicCanary = "sk-ant-api03-CanaryAnthropicSecret123456789";
        string githubCanary = "ghp_CanaryGitHubTokenValue1234567890";
        string pemCanary = "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEAFAKECANARYKEYDATA\n-----END RSA PRIVATE KEY-----";
        string truncatedPemCanary = "-----BEGIN EC PRIVATE KEY-----\nMHcCAQEEIFAKETRUNCATEDKEYDATA";
        string jwtCanary = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJjYW5hcnkxMjM0In0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";
        string bearerCanary = "Bearer CanaryBearerSecretValue987654";
        string httpPwdCanary = "https://alice:SuperCanaryPwd99@internal.local:8443/v1/chat";
        string pgPwdCanary = "postgres://dbadmin:PgCanaryPwd88@127.0.0.1:5432/arcane";
        string queryPwdCanary = "https://internal.local/api?api_key=QueryCanaryKey777&mode=fast";
        string rawEnvSecretVal = "OpaqueSecretWithoutPrefix-42";

        var canaryBundle = exporter.BuildBundle(new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            ExtraEnvironmentVars = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ARCANE_API_KEY"] = openaiCanary,
                ["B70_API_KEY"] = rawEnvSecretVal,
                ["MY_CUSTOM_TOKEN"] = "",
                ["AWS_ACCESS_KEY_ID"] = awsCanary,
                ["GITHUB_TOKEN"] = githubCanary,
                ["DB_PASSWORD"] = "RawPasswordNotPrefixed99"
            },
            CustomNotes = new[] {
                "AWS key leak " + awsCanary,
                "OpenAI " + openaiCanary + " Anthropic " + anthropicCanary,
                "GitHub " + githubCanary,
                "PEM " + pemCanary,
                "Truncated " + truncatedPemCanary,
                "JWT " + jwtCanary,
                "Auth header " + bearerCanary
            },
            ErrorStrings = new[] {
                "Connect failed for " + httpPwdCanary,
                "DB error on " + pgPwdCanary,
                "Query failed: " + queryPwdCanary
            }
        });

        string allSerialized = canaryBundle.BundleJson + "\n" + canaryBundle.BundleMarkdown;
        string[] forbiddenFragments = {
            awsCanary, openaiCanary, anthropicCanary, githubCanary,
            "MIIEowIBAAKCAQEAFAKECANARYKEYDATA", "MHcCAQEEIFAKETRUNCATEDKEYDATA",
            jwtCanary, "CanaryBearerSecretValue987654",
            "SuperCanaryPwd99", "PgCanaryPwd88", "QueryCanaryKey777",
            rawEnvSecretVal, "RawPasswordNotPrefixed99"
        };
        for (int i = 0; i < forbiddenFragments.Length; i++) {
            Check(!allSerialized.Contains(forbiddenFragments[i]),
                "T2 bundle redaction: canary #" + (i + 1) + " completely scrubbed from JSON and Markdown");
        }
        Check(canaryBundle.SecretLeakAuditPassed && canaryBundle.RedactionCount >= 12,
            "T2 bundle redaction: self-audit passed and RedactionCount tracked all secrets (" + canaryBundle.RedactionCount + ")");
        Check(canaryBundle.EnvCompatSummary.Contains("MY_CUSTOM_TOKEN=[EMPTY]") &&
            canaryBundle.EnvCompatSummary.Contains("B70_API_KEY=[REDACTED]") &&
            canaryBundle.EnvCompatSummary.Contains("legacy_alias->ARCANE_API_KEY"),
            "T2 bundle redaction: empty secret env uses [EMPTY] and legacy B70_* alias notes canonical ARCANE_* name");
        Check(canaryBundle.BundleJson.Contains("alice:[REDACTED]@internal.local") &&
            canaryBundle.BundleJson.Contains("dbadmin:[REDACTED]@127.0.0.1"),
            "T2 bundle redaction: both HTTP and non-HTTP URI basic-auth passwords are redacted");

        // 3. Bundle byte-size bound enforcement with oversized notes.
        var bigNotes = Enumerable.Range(0, 60).Select(i => "line-" + i + "-" + new string('x', 500)).ToArray();
        var boundedDoc = exporter.BuildBundle(new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            CustomNotes = bigNotes,
            MaxBundleBytes = 8192
        });
        Check(Encoding.UTF8.GetByteCount(boundedDoc.BundleJson) <= 8192 &&
            Encoding.UTF8.GetByteCount(boundedDoc.BundleMarkdown) <= 8192 &&
            boundedDoc.CanonicalSha256 == SupportBundleExporterService.ComputeCanonicalSha256(boundedDoc),
            "T2 bundle: MaxBundleBytes bounds JSON/Markdown and preserves valid canonical SHA-256");

        // Public JSON object parses cleanly via strict JSON validator.
        object parsedPub;
        string pCode, pMsg;
        Check(ToolChoiceValidator.TryParseStrictJson(boundedDoc.BundleJson, out parsedPub, out pCode, out pMsg) &&
            parsedPub is IDictionary<string, object>,
            "T2 bundle: BundleJson passes ToolChoiceValidator.TryParseStrictJson cleanly");
    }

    static void CheckTrackT2SupportBundlePathScrubAndLeakAudit()
    {
        var exporter = new SupportBundleExporterService();
        var fixedTime = new DateTimeOffset(2027, 1, 2, 11, 20, 0, TimeSpan.Zero);

        // 1. Local username/path scrubbing enabled by default.
        var scrubbed = exporter.BuildBundle(new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            ScrubLocalUserPaths = true,
            LocalUserNameOverride = "AliceDev",
            CustomNotes = new[] {
                @"Win path C:\Users\AliceDev\.arcane\models\foo.gguf",
                @"Win slash C:/Users/AliceDev/cache/bar",
                @"Unix path /home/alicedev/.arcane/logs/out.log",
                @"macOS path /Users/AliceDev/arcane",
                @"Public profile C:\Users\Public\Documents\ok.txt",
                @"Mentioned alicedev in note"
            }
        });
        Check(!scrubbed.BundleJson.Contains("AliceDev") &&
            !scrubbed.BundleJson.Contains("alicedev") &&
            scrubbed.BundleJson.Contains(@"Users\\<USER>") &&
            scrubbed.BundleJson.Contains("/home/<USER>/") &&
            scrubbed.BundleJson.Contains("/Users/<USER>/") &&
            scrubbed.BundleJson.Contains(@"Users\\Public"),
            "T2 bundle path scrub: scrubs Win/Unix/macOS user paths and explicit username while keeping Public profile");

        // 2. Opting out preserves paths when caller explicitly requests ScrubLocalUserPaths = false.
        var unscrubbed = exporter.BuildBundle(new SupportBundleExportRequest {
            GeneratedAtUtc = fixedTime,
            ScrubLocalUserPaths = false,
            CustomNotes = new[] { @"Win path C:\Users\BobTester\.arcane\logs\a.log" }
        });
        Check(unscrubbed.BundleJson.Contains("BobTester"),
            "T2 bundle path scrub: ScrubLocalUserPaths=false preserves local user path when requested");

        // 3. VerifyZeroSecretLeaks catches every unredacted secret pattern fail-closed.
        string[] leaks;
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("AKIAFAKE0123456789AB", out leaks) &&
            leaks.Contains("aws_access_key"),
            "T2 leak audit: catches raw AWS access key");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("sk-proj-CanarySecretValue9876543210", out leaks) &&
            leaks.Contains("openai_anthropic_key"),
            "T2 leak audit: catches raw OpenAI/Anthropic key");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("ghp_CanaryGitHubTokenValue1234567890", out leaks) &&
            leaks.Contains("github_token"),
            "T2 leak audit: catches raw GitHub token");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("-----BEGIN PRIVATE KEY-----\nabc", out leaks) &&
            leaks.Contains("pem_private_key"),
            "T2 leak audit: catches raw truncated PEM private key header");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJjYW5hcnkxMjM0In0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c", out leaks) &&
            leaks.Contains("jwt"),
            "T2 leak audit: catches raw JWT");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("Bearer CanaryBearerSecretValue987654", out leaks) &&
            leaks.Contains("bearer_token"),
            "T2 leak audit: catches raw Bearer token");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("postgres://admin:secretpw@host/db", out leaks) &&
            leaks.Contains("url_basic_auth"),
            "T2 leak audit: catches raw non-HTTP URL basic auth password");
        Check(!SupportBundleExporterService.VerifyZeroSecretLeaks("PASSWORD=rawsecretvalue", out leaks) &&
            leaks.Contains("env_secret_assignment"),
            "T2 leak audit: catches raw PASSWORD assignment");
        Check(SupportBundleExporterService.VerifyZeroSecretLeaks("Bearer [REDACTED_TOKEN] PASSWORD=[REDACTED] MY_KEY=[EMPTY]", out leaks) &&
            leaks.Length == 0,
            "T2 leak audit: accepts properly redacted placeholders without false positives");
    }

    static void CheckTrackT2SupportBundleDiskExportSecurity()
    {
        var exporter = new SupportBundleExporterService();
        var bundle = exporter.BuildBundle(new SupportBundleExportRequest {
            GeneratedAtUtc = new DateTimeOffset(2027, 1, 2, 11, 25, 0, TimeSpan.Zero),
            CustomNotes = new[] { "disk export smoke" }
        });

        string root = CreateTempT2Dir("export");
        try {
            // 1. Valid bounded write into nested subdirectory inside allowedBaseDirectory.
            string outDir = Path.Combine(root, "bundles", "run1");
            var wr = exporter.WriteBundleToDirectory(bundle, outDir, allowedBaseDirectory: root, fileStem: "diag-t2");
            Check(wr.Written && File.Exists(wr.JsonPath) && File.Exists(wr.MarkdownPath) &&
                wr.JsonBytes > 0 && wr.MarkdownBytes > 0 &&
                wr.CanonicalSha256 == bundle.CanonicalSha256 &&
                File.ReadAllText(wr.JsonPath, Encoding.UTF8) == bundle.BundleJson &&
                File.ReadAllText(wr.MarkdownPath, Encoding.UTF8) == bundle.BundleMarkdown,
                "T2 disk export: writes exact JSON and Markdown atomically inside allowedBaseDirectory");

            // 2. Rejects path traversal ('..') in targetDirectory and fileStem.
            var travDir = exporter.WriteBundleToDirectory(bundle, Path.Combine(root, "a", "..", "b"), root);
            Check(!travDir.Written && travDir.ErrorCode == "blocked_path_traversal",
                "T2 disk export: rejects '..' traversal in targetDirectory");
            var travStem = exporter.WriteBundleToDirectory(bundle, outDir, root, fileStem: "../escape");
            Check(!travStem.Written && travStem.ErrorCode == "blocked_invalid_file_stem",
                "T2 disk export: rejects slash traversal in fileStem");

            // 3. Rejects NTFS alternate data streams (':') in targetDirectory and fileStem.
            var adsDir = exporter.WriteBundleToDirectory(bundle, outDir + ":stream", root);
            Check(!adsDir.Written && adsDir.ErrorCode == "blocked_ads_path",
                "T2 disk export: rejects NTFS ADS ':' in targetDirectory");
            var adsStem = exporter.WriteBundleToDirectory(bundle, outDir, root, fileStem: "bundle:ads");
            Check(!adsStem.Written && adsStem.ErrorCode == "blocked_invalid_file_stem",
                "T2 disk export: rejects NTFS ADS ':' in fileStem");

            // 4. Rejects reserved Windows device name, UNC path, device path, and control char.
            var conStem = exporter.WriteBundleToDirectory(bundle, outDir, root, fileStem: "CON");
            Check(!conStem.Written && conStem.ErrorCode == "blocked_reserved_device_name",
                "T2 disk export: rejects Windows reserved device name fileStem 'CON'");
            var uncRes = exporter.WriteBundleToDirectory(bundle, @"\\server\share\bundle");
            Check(!uncRes.Written && uncRes.ErrorCode == "blocked_unc_path",
                "T2 disk export: rejects UNC path");
            var devRes = exporter.WriteBundleToDirectory(bundle, @"\\?\C:\temp\bundle");
            Check(!devRes.Written && devRes.ErrorCode == "blocked_device_path",
                "T2 disk export: rejects Windows device path");
            var ctrlRes = exporter.WriteBundleToDirectory(bundle, outDir + "\n");
            Check(!ctrlRes.Written && ctrlRes.ErrorCode == "invalid_target_directory",
                "T2 disk export: rejects control characters in targetDirectory");

            // 5. Rejects target directory outside allowedBaseDirectory.
            string outside = CreateTempT2Dir("outside");
            try {
                var outsideRes = exporter.WriteBundleToDirectory(bundle, outside, allowedBaseDirectory: root);
                Check(!outsideRes.Written && outsideRes.ErrorCode == "outside_allowed_directory",
                    "T2 disk export: rejects targetDirectory outside allowedBaseDirectory");
            } finally {
                SafeDeleteT2Dir(outside);
            }

            // 6. Rejects target path pointing to an existing regular file.
            string filePath = Path.Combine(root, "not-a-dir.txt");
            File.WriteAllText(filePath, "hi", Encoding.UTF8);
            var fileTargetRes = exporter.WriteBundleToDirectory(bundle, filePath, allowedBaseDirectory: root);
            Check(!fileTargetRes.Written && fileTargetRes.ErrorCode == "invalid_target_directory",
                "T2 disk export: rejects existing regular file as targetDirectory");

            // 7. Rejects tampered bundle failing zero-secret-leak audit before touching disk.
            var poisoned = exporter.BuildBundle(new SupportBundleExportRequest {
                GeneratedAtUtc = new DateTimeOffset(2027, 1, 2, 11, 25, 0, TimeSpan.Zero)
            });
            poisoned.BundleJson = "{\"leak\":\"ghp_PoisonedTokenValue12345678901234\"}";
            string poisonDir = Path.Combine(root, "poison-out");
            var poisonRes = exporter.WriteBundleToDirectory(poisoned, poisonDir, allowedBaseDirectory: root);
            Check(!poisonRes.Written && poisonRes.ErrorCode == "secret_leak_detected" && !Directory.Exists(poisonDir),
                "T2 disk export: refuses to write poisoned bundle failing leak audit and creates no files");

            // 8. Rejects reparse point / NTFS junction fail-closed.
            string realTarget = Path.Combine(root, "real-target");
            Directory.CreateDirectory(realTarget);
            string junctionPath = Path.Combine(root, "junction-out");
            if (TryCreateJunctionT2(junctionPath, realTarget)) {
                var juncRes = exporter.WriteBundleToDirectory(bundle, junctionPath, allowedBaseDirectory: root);
                Check(!juncRes.Written && juncRes.ErrorCode == "blocked_reparse_point",
                    "T2 disk export: rejects NTFS junction reparse point fail-closed");
            } else {
                Check(true, "T2 disk export: junction creation unavailable on host (skipped cleanly)");
            }

            // 9. Rejects bundle exceeding caller maxBundleBytes limit.
            var tooSmallLimit = exporter.WriteBundleToDirectory(bundle, outDir, allowedBaseDirectory: root, maxBundleBytes: 10);
            // Clamped floor is 4096 bytes; make a larger bundle > 4096 bytes to verify size guard!
            var bigBundle = exporter.BuildBundle(new SupportBundleExportRequest {
                GeneratedAtUtc = new DateTimeOffset(2027, 1, 2, 11, 25, 0, TimeSpan.Zero),
                CustomNotes = Enumerable.Range(0, 20).Select(i => new string('z', 400)).ToArray(),
                MaxBundleBytes = 16384
            });
            var overWriteLimit = exporter.WriteBundleToDirectory(bigBundle, outDir, allowedBaseDirectory: root, maxBundleBytes: 4096);
            Check(tooSmallLimit.Written && !overWriteLimit.Written && overWriteLimit.ErrorCode == "bundle_size_out_of_bounds",
                "T2 disk export: enforces bounded bundle size cap on write");
        } finally {
            SafeDeleteT2Dir(root);
        }
    }

    static void CheckTrackT2SupportBundleWorkbenchAndIkcIntegration()
    {
        string workspace = CreateTempT2Dir("wb-ws");
        string fakeHome = CreateTempT2Dir("wb-home");
        try {
            // Seed legacy ~/.b70 directory so path migration summary reports legacy fallback cleanly.
            string legacyLogs = Path.Combine(fakeHome, ".b70", "logs");
            Directory.CreateDirectory(legacyLogs);

            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                [ArcaneEnvironmentCompat.HostCacheMbLegacy] = "1536",
                [ArcaneEnvironmentCompat.ApiKeyLegacy] = "sk-proj-WorkbenchSecretKey1234567890"
            };

            using (var wb = ArcaneWorkbenchServices.CreateDefault(workspace, env, baseHomeDir: fakeHome)) {
                var preflight = wb.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                    IncludeCacheScan = false,
                    SelectedPresetId = WorkloadPresetCatalog.SimpleChat.Id
                });

                var verifier = new IkcReceiptVerifierService();
                var scanRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: "intel-xe", status: "pass"));
                var xvRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["suite_id"] = IkcReceiptVerifierService.CrossVendorSuiteId,
                    ["manifest_sha256"] = S4ValidSha256,
                    ["cases"] = MakeS4SevenPassingCases()
                }));

                var advisor = new H1HybridHopTransportAdvisor();
                var hopPlan = advisor.Plan(new HopPayloadSpec { BatchTokens = 12, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16 });
                var hopEval = advisor.EvaluateObservedHopTelemetry(hopPlan, new H1HopTelemetrySample {
                    SqnrDb = 41.5,
                    SubmissionMs = 2.4,
                    LatencyUs = 24.0,
                    CrcValid = true,
                    NonFiniteCount = 0
                });

                var exporter = new SupportBundleExporterService();
                var bundle = exporter.BuildBundle(new SupportBundleExportRequest {
                    Workbench = wb,
                    PreflightSnapshot = preflight,
                    IkcKernelScan = scanRes,
                    IkcCrossVendor = xvRes,
                    HopPlan = hopPlan,
                    HopTelemetry = hopEval,
                    GeneratedAtUtc = new DateTimeOffset(2027, 1, 2, 11, 30, 0, TimeSpan.Zero),
                    CustomNotes = new[] { "full Track T2 integration" }
                });

                Check(bundle.SecretLeakAuditPassed &&
                    !bundle.BundleJson.Contains("sk-proj-WorkbenchSecretKey1234567890") &&
                    bundle.PreflightSummary.Contains("selected_preset=simple_chat") &&
                    bundle.EnvCompatSummary.Contains("B70_HOST_CACHE_MB=1536") &&
                    bundle.EnvCompatSummary.Contains("B70_API_KEY=[REDACTED]") &&
                    bundle.PathMigrationSummary.Contains("needs_migration=true") &&
                    bundle.DoctorSummary.Contains("doctor:") &&
                    bundle.FitSummary.Contains("fit:") &&
                    bundle.IkcSummary.Contains("kernel_scan: verified=true profile=intel-xe") &&
                    bundle.IkcSummary.Contains("cross_vendor: verified=true suite=IKCXV01 passed=7/7") &&
                    bundle.IkcSummary.Contains("numerics: all_passed=true") &&
                    bundle.HopAdvisorSummary.Contains("q80_rescue=true") &&
                    bundle.HopAdvisorSummary.Contains("hop_telemetry: status=pass"),
                    "T2 integration: builds complete redacted bundle from ArcaneWorkbenchServices, IKC verifier, and H1 hop advisor");

                Check(bundle.BundleMarkdown.Contains("# Arcane Diagnostic Support Bundle") &&
                    bundle.BundleMarkdown.Contains("## IKC Verification") &&
                    bundle.BundleMarkdown.Contains("## H1 Hybrid Hop Advisor") &&
                    bundle.BundleMarkdown.Contains(bundle.CanonicalSha256),
                    "T2 integration: Markdown report contains all sections and matching canonical SHA-256");

                // Write integrated bundle to disk and verify round-trip digest match.
                string outDir = Path.Combine(workspace, "support-out");
                var writeRes = exporter.WriteBundleToDirectory(bundle, outDir, allowedBaseDirectory: workspace);
                Check(writeRes.Written &&
                    File.ReadAllText(writeRes.JsonPath, Encoding.UTF8).Contains(bundle.CanonicalSha256),
                    "T2 integration: writes integrated bundle cleanly into workspace subdirectory");
            }
        } finally {
            SafeDeleteT2Dir(workspace);
            SafeDeleteT2Dir(fakeHome);
        }
    }
}
