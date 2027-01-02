using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ArcaneDesktop
{
    internal enum H1ActivationDtype
    {
        Fp16,
        Bf16,
        Fp32
    }

    internal enum H1TransportLane
    {
        None,
        OpenClPalPinnedHostPtr,
        HipDepth2DoubleBufferedRing
    }

    internal enum H1PayloadEncoding
    {
        None,
        UncompressedFp16,
        UncompressedBf16,
        UncompressedFp32,
        GpuQ80Packed
    }

    internal enum H1IntegrityMode
    {
        None,
        BitExactUncompressed,
        Sse42Crc32C
    }

    internal sealed class HopPayloadSpec
    {
        internal int BatchTokens { get; set; } = 1;
        internal int HiddenDim { get; set; } = 4096;
        internal H1ActivationDtype ActivationDtype { get; set; } = H1ActivationDtype.Fp16;
        internal bool CoResidentServerDetected { get; set; }
        internal double CoResidentReservedMiB { get; set; }
        internal double SecondaryGpuFreeVramMiB { get; set; } = 16384.0;
        internal double? RequestedAdditionalAllocationMiB { get; set; }
        internal double? MaxAdditionalAllocationMiB { get; set; }
        internal double MaxWddmSubmissionMs { get; set; } = H1HybridHopTransportAdvisor.DefaultMaxWddmSubmissionMs;
        internal double MinSqnrDb { get; set; } = H1HybridHopTransportAdvisor.DefaultMinSqnrDb;
        internal double? EstimatedFullBurstMs { get; set; }
        internal int MaxRingChunkBytes { get; set; } = H1HybridHopTransportAdvisor.DefaultMaxRingChunkBytes;
    }

    internal sealed class H1HopTransportPlan
    {
        internal bool Accepted { get; set; }
        internal string RejectionCode { get; set; }
        internal string RejectionReason { get; set; }
        internal H1TransportLane Lane { get; set; }
        internal H1PayloadEncoding Encoding { get; set; }
        internal H1IntegrityMode IntegrityMode { get; set; }
        internal int BatchTokens { get; set; }
        internal int HiddenDim { get; set; }
        internal H1ActivationDtype ActivationDtype { get; set; }
        internal long RawPayloadBytes { get; set; }
        internal long Q80PackedBytes { get; set; }
        internal long WirePayloadBytes { get; set; }
        internal double CompressionRatio { get; set; } = 1.0;
        internal bool RawExceedsPalCliff { get; set; }
        internal bool Q80RescuedPalCliff { get; set; }
        internal bool BitExact { get; set; }
        internal int RingDepth { get; set; }
        internal int ChunkCount { get; set; }
        internal long MaxChunkBytes { get; set; }
        internal double EstimatedBurstMs { get; set; }
        internal double EstimatedChunkSubmissionMs { get; set; }
        internal double MaxWddmSubmissionMs { get; set; }
        internal double MinSqnrDb { get; set; }
        internal double TargetLatencyUs { get; set; }
        internal bool CoResidentServerDetected { get; set; }
        internal double CoResidentReservedMiB { get; set; }
        internal double SecondaryGpuFreeVramMiB { get; set; }
        internal double MaxAllowedAdditionalVramMiB { get; set; }
        internal double EstimatedAdditionalVramMiB { get; set; }
        internal bool WithinVramBudget { get; set; }
        internal string[] Notes { get; set; } = Array.Empty<string>();
        internal string Rationale { get; set; } = "";
        internal string SummaryLine { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["accepted"] = Accepted,
                ["rejection_code"] = RejectionCode,
                ["rejection_reason"] = RejectionReason,
                ["lane"] = Lane.ToString(),
                ["encoding"] = Encoding.ToString(),
                ["integrity_mode"] = IntegrityMode.ToString(),
                ["batch_tokens"] = BatchTokens,
                ["hidden_dim"] = HiddenDim,
                ["activation_dtype"] = ActivationDtype.ToString().ToLowerInvariant(),
                ["raw_payload_bytes"] = RawPayloadBytes,
                ["q80_packed_bytes"] = Q80PackedBytes,
                ["wire_payload_bytes"] = WirePayloadBytes,
                ["compression_ratio"] = Math.Round(CompressionRatio, 4),
                ["raw_exceeds_pal_cliff"] = RawExceedsPalCliff,
                ["q80_rescued_pal_cliff"] = Q80RescuedPalCliff,
                ["bit_exact"] = BitExact,
                ["ring_depth"] = RingDepth,
                ["chunk_count"] = ChunkCount,
                ["max_chunk_bytes"] = MaxChunkBytes,
                ["estimated_burst_ms"] = Math.Round(EstimatedBurstMs, 4),
                ["estimated_chunk_submission_ms"] = Math.Round(EstimatedChunkSubmissionMs, 4),
                ["max_wddm_submission_ms"] = MaxWddmSubmissionMs,
                ["min_sqnr_db"] = MinSqnrDb,
                ["target_latency_us"] = TargetLatencyUs,
                ["co_resident_server_detected"] = CoResidentServerDetected,
                ["co_resident_reserved_mib"] = CoResidentReservedMiB,
                ["secondary_gpu_free_vram_mib"] = SecondaryGpuFreeVramMiB,
                ["max_allowed_additional_vram_mib"] = MaxAllowedAdditionalVramMiB,
                ["estimated_additional_vram_mib"] = Math.Round(EstimatedAdditionalVramMiB, 4),
                ["within_vram_budget"] = WithinVramBudget,
                ["notes"] = Notes ?? Array.Empty<string>(),
                ["rationale"] = Rationale ?? "",
                ["summary_line"] = SummaryLine ?? ""
            };
        }
    }

    internal sealed class H1HopTelemetrySample
    {
        internal double SqnrDb { get; set; }
        internal double SubmissionMs { get; set; }
        internal double? LatencyUs { get; set; }
        internal bool CrcValid { get; set; }
        internal long NonFiniteCount { get; set; }
        internal bool EnforceFastPathLatencyGate { get; set; }
    }

    internal sealed class H1HopTelemetryEvaluation
    {
        internal bool Accepted { get; set; }
        internal string Status { get; set; } = "fail"; // "pass" | "warn" | "fail"
        internal bool LatencyGatePassed { get; set; } = true;
        internal string[] FailureCodes { get; set; } = Array.Empty<string>();
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal double ObservedSqnrDb { get; set; }
        internal double RequiredMinSqnrDb { get; set; }
        internal double ObservedSubmissionMs { get; set; }
        internal double MaxWddmSubmissionMs { get; set; }
        internal double? ObservedLatencyUs { get; set; }
        internal bool CrcValid { get; set; }
        internal long NonFiniteCount { get; set; }
        internal string Summary { get; set; } = "";

        internal bool HasFailureCode(string code) =>
            FailureCodes != null && FailureCodes.Any(c => string.Equals(c, code, StringComparison.Ordinal));

        internal bool HasWarningCode(string code) =>
            Warnings != null && Warnings.Any(c => string.Equals(c, code, StringComparison.Ordinal));

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["accepted"] = Accepted,
                ["status"] = Status,
                ["latency_gate_passed"] = LatencyGatePassed,
                ["failure_codes"] = FailureCodes ?? Array.Empty<string>(),
                ["warnings"] = Warnings ?? Array.Empty<string>(),
                ["observed_sqnr_db"] = ObservedSqnrDb,
                ["required_min_sqnr_db"] = RequiredMinSqnrDb,
                ["observed_submission_ms"] = ObservedSubmissionMs,
                ["max_wddm_submission_ms"] = MaxWddmSubmissionMs,
                ["observed_latency_us"] = ObservedLatencyUs,
                ["crc_valid"] = CrcValid,
                ["nonfinite_count"] = NonFiniteCount,
                ["summary"] = Summary ?? ""
            };
        }
    }

    // Deterministic C# 7.3 transport planner encoding the live Win11 dual-GPU (B70 + RX 9060 XT)
    // H1 hybrid hop transfer contract: 64 KiB AMD OpenCL PAL fast-path cliff, GPU Q8_0 cliff
    // rescue for M >= 4, HIP depth-2 double-buffered ring with SSE4.2 CRC32C and <= 45 ms WDDM
    // submission chunking, plus fail-closed co-resident secondary-GPU VRAM budgeting.
    internal sealed class H1HybridHopTransportAdvisor
    {
        internal const int PalFastPathCliffBytes = 65536; // 64 KiB AMD OpenCL PAL fast-path boundary
        internal const int Q80BlockElements = 32;
        internal const int Q80BlockBytes = 34; // 2-byte FP16 delta + 32 int8 quants (GGML Q8_0)
        internal const int MinQ80RescueBatchTokens = 4;
        internal const int DefaultMaxRingChunkBytes = 1024 * 1024; // 1 MiB per ring slot
        internal const int MaxChunkCountLimit = 4096;
        internal const double DefaultMaxWddmSubmissionMs = 45.0;
        internal const double DefaultWddmSafetyFactor = 0.85;
        internal const double DefaultMinSqnrDb = 34.0;
        internal const double FastPathTargetLatencyUs = 30.0;
        internal const double CoResidentMaxAdditionalVramMiB = 1250.0;
        internal const double DefaultEstimatedBurstMsPerMiB = 2.0;
        internal const double PalCliffRescueSpeedupFactor = 4.28;
        internal const double BytesPerMiB = 1024.0 * 1024.0;

        internal static int BytesPerElement(H1ActivationDtype dtype)
        {
            switch (dtype) {
                case H1ActivationDtype.Fp16:
                case H1ActivationDtype.Bf16:
                    return 2;
                case H1ActivationDtype.Fp32:
                    return 4;
                default:
                    throw new ArgumentOutOfRangeException(nameof(dtype), dtype, "Unsupported H1ActivationDtype.");
            }
        }

        internal static H1PayloadEncoding UncompressedEncodingFor(H1ActivationDtype dtype)
        {
            switch (dtype) {
                case H1ActivationDtype.Fp16: return H1PayloadEncoding.UncompressedFp16;
                case H1ActivationDtype.Bf16: return H1PayloadEncoding.UncompressedBf16;
                case H1ActivationDtype.Fp32: return H1PayloadEncoding.UncompressedFp32;
                default:
                    throw new ArgumentOutOfRangeException(nameof(dtype), dtype, "Unsupported H1ActivationDtype.");
            }
        }

        internal static bool ExceedsPalFastPathCliff(long payloadBytes)
        {
            return payloadBytes > PalFastPathCliffBytes;
        }

        internal static long ComputeRawPayloadBytes(int batchTokens, int hiddenDim, H1ActivationDtype dtype)
        {
            if (batchTokens < 1) throw new ArgumentOutOfRangeException(nameof(batchTokens), "BatchTokens must be >= 1.");
            if (hiddenDim < 1) throw new ArgumentOutOfRangeException(nameof(hiddenDim), "HiddenDim must be >= 1.");
            int bpe = BytesPerElement(dtype);
            return checked((long)batchTokens * hiddenDim * bpe);
        }

        internal static long ComputeQ80PackedBytes(int batchTokens, int hiddenDim)
        {
            if (batchTokens < 1) throw new ArgumentOutOfRangeException(nameof(batchTokens), "BatchTokens must be >= 1.");
            if (hiddenDim < 1) throw new ArgumentOutOfRangeException(nameof(hiddenDim), "HiddenDim must be >= 1.");
            long blocksPerRow = ((long)hiddenDim + Q80BlockElements - 1) / Q80BlockElements;
            return checked((long)batchTokens * blocksPerRow * Q80BlockBytes);
        }

        internal static H1TransportLane SelectLaneForByteSizes(int batchTokens, long rawBytes, long q80PackedBytes)
        {
            if (batchTokens < 1 || rawBytes < 1 || q80PackedBytes < 1)
                return H1TransportLane.None;
            if (batchTokens == 1 || !ExceedsPalFastPathCliff(rawBytes))
                return H1TransportLane.OpenClPalPinnedHostPtr;
            if (batchTokens >= MinQ80RescueBatchTokens && !ExceedsPalFastPathCliff(q80PackedBytes))
                return H1TransportLane.OpenClPalPinnedHostPtr;
            return H1TransportLane.HipDepth2DoubleBufferedRing;
        }

        static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        static bool IsFiniteNonNegative(double value) =>
            IsFinite(value) && value >= 0.0;

        static bool IsFinitePositive(double value) =>
            IsFinite(value) && value > 0.0;

        static H1HopTransportPlan Reject(
            HopPayloadSpec spec,
            string code,
            string reason,
            long rawBytes = 0,
            long q80Bytes = 0,
            bool coResident = false,
            double maxAllowedVramMiB = 0.0,
            double estimatedVramMiB = 0.0)
        {
            string safeReason = SwanSpeculativeToolGuard.RedactSecrets(reason ?? "Plan rejected.");
            var plan = new H1HopTransportPlan {
                Accepted = false,
                RejectionCode = code ?? "invalid_spec",
                RejectionReason = safeReason,
                Lane = H1TransportLane.None,
                Encoding = H1PayloadEncoding.None,
                IntegrityMode = H1IntegrityMode.None,
                BatchTokens = spec != null ? spec.BatchTokens : 0,
                HiddenDim = spec != null ? spec.HiddenDim : 0,
                ActivationDtype = spec != null ? spec.ActivationDtype : H1ActivationDtype.Fp16,
                RawPayloadBytes = rawBytes,
                Q80PackedBytes = q80Bytes,
                WirePayloadBytes = 0,
                CompressionRatio = 0.0,
                RawExceedsPalCliff = ExceedsPalFastPathCliff(rawBytes),
                MaxWddmSubmissionMs = spec != null ? spec.MaxWddmSubmissionMs : DefaultMaxWddmSubmissionMs,
                MinSqnrDb = spec != null ? spec.MinSqnrDb : DefaultMinSqnrDb,
                CoResidentServerDetected = coResident,
                CoResidentReservedMiB = spec != null ? spec.CoResidentReservedMiB : 0.0,
                SecondaryGpuFreeVramMiB = spec != null ? spec.SecondaryGpuFreeVramMiB : 0.0,
                MaxAllowedAdditionalVramMiB = maxAllowedVramMiB,
                EstimatedAdditionalVramMiB = estimatedVramMiB,
                WithinVramBudget = false,
                Rationale = safeReason
            };
            plan.SummaryLine = SummarizePlan(plan);
            return plan;
        }

        internal H1HopTransportPlan Plan(HopPayloadSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));

            if (spec.BatchTokens < 1)
                return Reject(spec, "invalid_batch_tokens", "BatchTokens (M) must be >= 1.");
            if (spec.HiddenDim < 1)
                return Reject(spec, "invalid_hidden_dim", "HiddenDim (d) must be >= 1.");
            if (!Enum.IsDefined(typeof(H1ActivationDtype), spec.ActivationDtype))
                return Reject(spec, "invalid_dtype", "Unsupported activation dtype.");
            if (!IsFiniteNonNegative(spec.CoResidentReservedMiB))
                return Reject(spec, "invalid_co_resident_reserved", "CoResidentReservedMiB must be finite and >= 0.");
            if (!IsFiniteNonNegative(spec.SecondaryGpuFreeVramMiB))
                return Reject(spec, "invalid_free_vram", "SecondaryGpuFreeVramMiB must be finite and >= 0.");
            if (!IsFinitePositive(spec.MaxWddmSubmissionMs))
                return Reject(spec, "invalid_wddm_cap", "MaxWddmSubmissionMs must be finite and > 0.");
            if (!IsFinitePositive(spec.MinSqnrDb))
                return Reject(spec, "invalid_min_sqnr", "MinSqnrDb must be finite and > 0.");
            if (spec.MaxRingChunkBytes < 1)
                return Reject(spec, "invalid_ring_chunk_bytes", "MaxRingChunkBytes must be >= 1.");
            if (spec.RequestedAdditionalAllocationMiB.HasValue && !IsFiniteNonNegative(spec.RequestedAdditionalAllocationMiB.Value))
                return Reject(spec, "invalid_requested_vram", "RequestedAdditionalAllocationMiB must be finite and >= 0.");
            if (spec.MaxAdditionalAllocationMiB.HasValue && !IsFiniteNonNegative(spec.MaxAdditionalAllocationMiB.Value))
                return Reject(spec, "invalid_max_vram_budget", "MaxAdditionalAllocationMiB must be finite and >= 0.");
            if (spec.EstimatedFullBurstMs.HasValue && !IsFinitePositive(spec.EstimatedFullBurstMs.Value))
                return Reject(spec, "invalid_estimated_burst_ms", "EstimatedFullBurstMs must be finite and > 0.");

            long rawBytes;
            long q80Bytes;
            try {
                rawBytes = ComputeRawPayloadBytes(spec.BatchTokens, spec.HiddenDim, spec.ActivationDtype);
                q80Bytes = ComputeQ80PackedBytes(spec.BatchTokens, spec.HiddenDim);
            } catch (OverflowException) {
                return Reject(spec, "payload_size_overflow", "Payload byte size overflowed Int64.");
            }

            bool coResident = spec.CoResidentServerDetected || spec.CoResidentReservedMiB > 0.0;
            double maxAllowedVramMiB = spec.SecondaryGpuFreeVramMiB;
            if (coResident)
                maxAllowedVramMiB = Math.Min(maxAllowedVramMiB, CoResidentMaxAdditionalVramMiB);
            if (spec.MaxAdditionalAllocationMiB.HasValue)
                maxAllowedVramMiB = Math.Min(maxAllowedVramMiB, spec.MaxAdditionalAllocationMiB.Value);

            var notes = new List<string>();
            bool rawExceedsCliff = ExceedsPalFastPathCliff(rawBytes);
            bool q80FitsCliff = !ExceedsPalFastPathCliff(q80Bytes);

            H1TransportLane lane;
            H1PayloadEncoding encoding;
            H1IntegrityMode integrity;
            long wireBytes;
            int ringDepth;
            bool q80RescuedCliff = false;
            bool bitExact;
            double targetLatencyUs;
            string rationale;

            if (spec.BatchTokens == 1 || !rawExceedsCliff) {
                lane = H1TransportLane.OpenClPalPinnedHostPtr;
                encoding = UncompressedEncodingFor(spec.ActivationDtype);
                integrity = H1IntegrityMode.BitExactUncompressed;
                wireBytes = rawBytes;
                ringDepth = 1;
                bitExact = true;
                targetLatencyUs = FastPathTargetLatencyUs;
                if (spec.BatchTokens == 1 && rawExceedsCliff) {
                    notes.Add("M=1 raw payload exceeds 64 KiB OpenCL PAL cliff (" + rawBytes + " B > " +
                        PalFastPathCliffBytes + " B); keeping bit-exact uncompressed fast path, monitor <= 30 us latency gate.");
                    rationale = "Preserved bit-exact M=1 uncompressed decode path on OpenCL PAL pinned host ptr despite >64 KiB payload.";
                } else {
                    rationale = "Payload fits within 64 KiB OpenCL PAL fast-path cliff (" + rawBytes + " B <= " +
                        PalFastPathCliffBytes + " B); using uncompressed pinned host ptr to preserve bit-exact activations (target <= 30 us).";
                }
            } else if (spec.BatchTokens >= MinQ80RescueBatchTokens && q80FitsCliff) {
                lane = H1TransportLane.OpenClPalPinnedHostPtr;
                encoding = H1PayloadEncoding.GpuQ80Packed;
                integrity = H1IntegrityMode.Sse42Crc32C;
                wireBytes = q80Bytes;
                ringDepth = 1;
                q80RescuedCliff = true;
                bitExact = false;
                targetLatencyUs = FastPathTargetLatencyUs;
                notes.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "GPU-Q8_0 packing rescued payload back below 64 KiB OpenCL PAL cliff ({0} B -> {1} B; ~{2:0.00}x cliff-avoidance reference).",
                    rawBytes, q80Bytes, PalCliffRescueSpeedupFactor));
                rationale = "Batch crossed 64 KiB PAL cliff uncompressed, but GPU-Q8_0 fits <= 64 KiB; using OpenCL PAL pinned host ptr + Q8_0 cliff rescue.";
            } else {
                lane = H1TransportLane.HipDepth2DoubleBufferedRing;
                encoding = H1PayloadEncoding.GpuQ80Packed;
                integrity = H1IntegrityMode.Sse42Crc32C;
                wireBytes = q80Bytes;
                ringDepth = 2;
                bitExact = false;
                targetLatencyUs = 0.0;
                if (spec.BatchTokens < MinQ80RescueBatchTokens && q80FitsCliff) {
                    notes.Add("BatchTokens < 4 crossed 64 KiB cliff uncompressed; routed to depth-2 HIP ring with GPU-Q8_0 + SSE4.2 CRC32C.");
                }
                rationale = "Payload exceeds 64 KiB even after GPU-Q8_0 packing; using HIP depth-2 double-buffered ring + GPU-Q8_0 + SSE4.2 CRC32C with WDDM chunking.";
            }

            double estimatedBurstMs;
            if (spec.EstimatedFullBurstMs.HasValue) {
                estimatedBurstMs = spec.EstimatedFullBurstMs.Value;
            } else {
                estimatedBurstMs = Math.Max(0.025, (wireBytes / BytesPerMiB) * DefaultEstimatedBurstMsPerMiB);
            }

            int chunkCount = 1;
            long maxChunkBytes = wireBytes;
            if (lane == H1TransportLane.HipDepth2DoubleBufferedRing) {
                double safeChunkTargetMs = spec.MaxWddmSubmissionMs * DefaultWddmSafetyFactor;
                if (safeChunkTargetMs <= 0.0)
                    return Reject(spec, "invalid_wddm_cap", "Computed WDDM chunk target must be > 0.", rawBytes, q80Bytes, coResident, maxAllowedVramMiB);

                int chunksByTime = (int)Math.Ceiling(estimatedBurstMs / safeChunkTargetMs);
                int chunksByRing = (int)Math.Ceiling((double)wireBytes / spec.MaxRingChunkBytes);
                chunkCount = Math.Max(1, Math.Max(chunksByTime, chunksByRing));
                if (chunkCount > MaxChunkCountLimit) {
                    return Reject(
                        spec,
                        "chunk_count_exceeded",
                        "Required WDDM chunk count (" + chunkCount + ") exceeded limit (" + MaxChunkCountLimit + ").",
                        rawBytes,
                        q80Bytes,
                        coResident,
                        maxAllowedVramMiB);
                }
                maxChunkBytes = (wireBytes + chunkCount - 1) / chunkCount;
                notes.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "Depth-2 ring split burst into {0} chunk(s) (max {1} B/chunk, est {2:0.###} ms/chunk <= {3:0.###} ms WDDM cap).",
                    chunkCount, maxChunkBytes, estimatedBurstMs / chunkCount, spec.MaxWddmSubmissionMs));
            } else if (estimatedBurstMs > spec.MaxWddmSubmissionMs) {
                return Reject(
                    spec,
                    "wddm_submission_cap_exceeded",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Estimated single-submission hop duration ({0:0.###} ms) exceeds WDDM cap ({1:0.###} ms).",
                        estimatedBurstMs, spec.MaxWddmSubmissionMs),
                    rawBytes,
                    q80Bytes,
                    coResident,
                    maxAllowedVramMiB);
            }

            double estimatedChunkMs = estimatedBurstMs / chunkCount;
            if (estimatedChunkMs > spec.MaxWddmSubmissionMs) {
                return Reject(
                    spec,
                    "wddm_submission_cap_exceeded",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Estimated chunk submission ({0:0.###} ms) exceeds WDDM cap ({1:0.###} ms).",
                        estimatedChunkMs, spec.MaxWddmSubmissionMs),
                    rawBytes,
                    q80Bytes,
                    coResident,
                    maxAllowedVramMiB);
            }

            // Deterministic secondary-GPU additional allocation estimate (staging + ring slots + packing scratch).
            double estimatedBufferBytes = (double)rawBytes + (double)maxChunkBytes * ringDepth +
                (encoding == H1PayloadEncoding.GpuQ80Packed ? (double)q80Bytes : 0.0);
            double computedVramMiB = estimatedBufferBytes / BytesPerMiB;
            double estimatedAdditionalVramMiB = spec.RequestedAdditionalAllocationMiB.HasValue
                ? Math.Max(spec.RequestedAdditionalAllocationMiB.Value, computedVramMiB)
                : computedVramMiB;

            if (estimatedAdditionalVramMiB > maxAllowedVramMiB) {
                bool hitCoResidentCap = coResident &&
                    maxAllowedVramMiB <= CoResidentMaxAdditionalVramMiB &&
                    estimatedAdditionalVramMiB > CoResidentMaxAdditionalVramMiB &&
                    (!spec.MaxAdditionalAllocationMiB.HasValue || spec.MaxAdditionalAllocationMiB.Value >= CoResidentMaxAdditionalVramMiB);
                string errCode = hitCoResidentCap
                    ? "co_resident_vram_budget_exceeded"
                    : "secondary_gpu_vram_exhausted";
                string errReason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Additional secondary-GPU allocation {0:0.00} MiB exceeds safety budget {1:0.00} MiB (co_resident={2}, free_vram={3:0.00} MiB).",
                    estimatedAdditionalVramMiB, maxAllowedVramMiB, coResident, spec.SecondaryGpuFreeVramMiB);
                return Reject(spec, errCode, errReason, rawBytes, q80Bytes, coResident, maxAllowedVramMiB, estimatedAdditionalVramMiB);
            }

            if (coResident) {
                notes.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "Co-resident server active (reserved={0:0.0} MiB); secondary-GPU cap enforced at <= {1:0.0} MiB.",
                    spec.CoResidentReservedMiB, maxAllowedVramMiB));
            }

            var plan = new H1HopTransportPlan {
                Accepted = true,
                Lane = lane,
                Encoding = encoding,
                IntegrityMode = integrity,
                BatchTokens = spec.BatchTokens,
                HiddenDim = spec.HiddenDim,
                ActivationDtype = spec.ActivationDtype,
                RawPayloadBytes = rawBytes,
                Q80PackedBytes = q80Bytes,
                WirePayloadBytes = wireBytes,
                CompressionRatio = wireBytes > 0 ? (double)rawBytes / wireBytes : 1.0,
                RawExceedsPalCliff = rawExceedsCliff,
                Q80RescuedPalCliff = q80RescuedCliff,
                BitExact = bitExact,
                RingDepth = ringDepth,
                ChunkCount = chunkCount,
                MaxChunkBytes = maxChunkBytes,
                EstimatedBurstMs = estimatedBurstMs,
                EstimatedChunkSubmissionMs = estimatedChunkMs,
                MaxWddmSubmissionMs = spec.MaxWddmSubmissionMs,
                MinSqnrDb = spec.MinSqnrDb,
                TargetLatencyUs = targetLatencyUs,
                CoResidentServerDetected = coResident,
                CoResidentReservedMiB = spec.CoResidentReservedMiB,
                SecondaryGpuFreeVramMiB = spec.SecondaryGpuFreeVramMiB,
                MaxAllowedAdditionalVramMiB = maxAllowedVramMiB,
                EstimatedAdditionalVramMiB = estimatedAdditionalVramMiB,
                WithinVramBudget = true,
                Notes = notes.ToArray(),
                Rationale = rationale
            };
            plan.SummaryLine = SummarizePlan(plan);
            return plan;
        }

        internal H1HopTelemetryEvaluation EvaluateObservedHopTelemetry(
            HopPayloadSpec spec,
            H1HopTelemetrySample sample)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (sample == null) throw new ArgumentNullException(nameof(sample));
            H1HopTransportPlan plan = Plan(spec);
            return EvaluateObservedHopTelemetry(plan, sample);
        }

        internal H1HopTelemetryEvaluation EvaluateObservedHopTelemetry(
            H1HopTransportPlan plan,
            H1HopTelemetrySample sample)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (sample == null) throw new ArgumentNullException(nameof(sample));

            var failures = new List<string>();
            var warnings = new List<string>();

            double minSqnr = IsFinitePositive(plan.MinSqnrDb) ? plan.MinSqnrDb : DefaultMinSqnrDb;
            double maxWddm = IsFinitePositive(plan.MaxWddmSubmissionMs) ? plan.MaxWddmSubmissionMs : DefaultMaxWddmSubmissionMs;

            if (!plan.Accepted)
                failures.Add("plan_rejected");

            if (double.IsNaN(sample.SqnrDb) || double.IsInfinity(sample.SqnrDb))
                failures.Add("invalid_sqnr");
            else if (sample.SqnrDb < minSqnr)
                failures.Add("sqnr_below_floor");

            if (double.IsNaN(sample.SubmissionMs) || double.IsInfinity(sample.SubmissionMs) || sample.SubmissionMs < 0.0)
                failures.Add("invalid_submission_ms");
            else if (sample.SubmissionMs > maxWddm)
                failures.Add("wddm_submission_exceeded");

            if (!sample.CrcValid)
                failures.Add("crc_mismatch");

            if (sample.NonFiniteCount != 0)
                failures.Add("nonfinite_detected");

            bool latencyGatePassed = true;
            if (sample.LatencyUs.HasValue) {
                double lat = sample.LatencyUs.Value;
                if (double.IsNaN(lat) || double.IsInfinity(lat) || lat < 0.0) {
                    latencyGatePassed = false;
                    failures.Add("invalid_latency_us");
                } else if (plan.TargetLatencyUs > 0.0 && lat > plan.TargetLatencyUs) {
                    latencyGatePassed = false;
                    if (sample.EnforceFastPathLatencyGate)
                        failures.Add("fast_path_latency_exceeded");
                    else
                        warnings.Add("fast_path_latency_above_30us");
                }
            }

            bool accepted = failures.Count == 0;
            string status = !accepted ? "fail" : (warnings.Count > 0 ? "warn" : "pass");
            var sb = new StringBuilder();
            sb.Append("hop_telemetry: status=").Append(status);
            sb.Append(" sqnr_db=").Append(IsFinite(sample.SqnrDb) ? sample.SqnrDb.ToString("0.###", CultureInfo.InvariantCulture) : "nonfinite");
            sb.Append(" min_sqnr_db=").Append(minSqnr.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(" submission_ms=").Append(IsFinite(sample.SubmissionMs) ? sample.SubmissionMs.ToString("0.###", CultureInfo.InvariantCulture) : "nonfinite");
            sb.Append(" max_wddm_ms=").Append(maxWddm.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(" crc_valid=").Append(sample.CrcValid ? "true" : "false");
            sb.Append(" nonfinite=").Append(sample.NonFiniteCount.ToString(CultureInfo.InvariantCulture));
            if (failures.Count > 0) sb.Append(" failures=").Append(string.Join(",", failures.ToArray()));
            if (warnings.Count > 0) sb.Append(" warnings=").Append(string.Join(",", warnings.ToArray()));

            return new H1HopTelemetryEvaluation {
                Accepted = accepted,
                Status = status,
                LatencyGatePassed = latencyGatePassed,
                FailureCodes = failures.ToArray(),
                Warnings = warnings.ToArray(),
                ObservedSqnrDb = sample.SqnrDb,
                RequiredMinSqnrDb = minSqnr,
                ObservedSubmissionMs = sample.SubmissionMs,
                MaxWddmSubmissionMs = maxWddm,
                ObservedLatencyUs = sample.LatencyUs,
                CrcValid = sample.CrcValid,
                NonFiniteCount = sample.NonFiniteCount,
                Summary = sb.ToString()
            };
        }

        internal static string SummarizePlan(H1HopTransportPlan plan)
        {
            if (plan == null) return "hop_advisor: not_run";
            if (!plan.Accepted) {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "hop_advisor: rejected code={0} M={1} d={2} raw_bytes={3} q80_bytes={4} reason={5}",
                    plan.RejectionCode ?? "unknown",
                    plan.BatchTokens,
                    plan.HiddenDim,
                    plan.RawPayloadBytes,
                    plan.Q80PackedBytes,
                    plan.RejectionReason ?? "");
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "hop_advisor: lane={0} encoding={1} integrity={2} M={3} d={4} raw={5}B wire={6}B chunks={7} ring={8} q80_rescue={9} est_chunk_ms={10:0.###} vram_mib={11:0.###}/{12:0.###}",
                plan.Lane,
                plan.Encoding,
                plan.IntegrityMode,
                plan.BatchTokens,
                plan.HiddenDim,
                plan.RawPayloadBytes,
                plan.WirePayloadBytes,
                plan.ChunkCount,
                plan.RingDepth,
                plan.Q80RescuedPalCliff ? "true" : "false",
                plan.EstimatedChunkSubmissionMs,
                plan.EstimatedAdditionalVramMiB,
                plan.MaxAllowedAdditionalVramMiB);
        }
    }
}
