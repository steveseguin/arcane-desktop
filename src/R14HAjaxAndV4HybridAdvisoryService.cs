// Pure C# 7.3 / .NET Framework 4.8 advisories for Track W15 add-ons:
//   - R14H: Ajax-9B (qwen35) slots=1 + --kv f16 --mode lossless default advisory
//           for single-user latency and quality on Windows B70 / Arc.
//   - V4:   Hybrid adaptive s0 boundary-ring codec selector implementing the
//           live-measured OLS crossover at chunk_bytes >= 2.62 MiB (2,747,269 B):
//             * >= 2,747,269 B -> s0_fp16 (2x wire reduction, ndiff=0, -10% to -24% bnd_ms)
//             * <  2,747,269 B -> s0_fp32 (avoids pack/unpack + WDDM wake overhead)
//             * Always honors explicit user overrides (fp32 / fp16 / q8_0).
//
// Strict rules: pure managed C# 7.3, zero unsafe, zero #pragma, zero IsFinite APIs, pure ASCII.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcaneDesktop
{
    internal sealed class Ajax9bDefaultAdvisory
    {
        internal bool Applies { get; set; }
        internal bool IsOptimal { get; set; }
        internal string ModelOrArch { get; set; } = "";
        internal int RequestedSlots { get; set; }
        internal string RequestedKv { get; set; } = "";
        internal string RequestedMode { get; set; } = "";
        internal int RecommendedSlots { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bRecommendedSlots;
        internal string RecommendedKv { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bRecommendedKv;
        internal string RecommendedMode { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bRecommendedMode;
        internal string RecommendedFlags { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bRecommendedFlags;
        internal string Severity { get; set; } = "ok"; // "ok" | "info" | "warn"
        internal string[] WarningCodes { get; set; } = Array.Empty<string>();
        internal string Summary { get; set; } = "";
        internal string Remediation { get; set; } = "";
        internal string VisionOcrNote { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["applies"] = Applies,
                ["is_optimal"] = IsOptimal,
                ["model_or_arch"] = ModelOrArch,
                ["requested_slots"] = RequestedSlots,
                ["requested_kv"] = RequestedKv,
                ["requested_mode"] = RequestedMode,
                ["recommended_slots"] = RecommendedSlots,
                ["recommended_kv"] = RecommendedKv,
                ["recommended_mode"] = RecommendedMode,
                ["recommended_flags"] = RecommendedFlags,
                ["severity"] = Severity,
                ["warning_codes"] = WarningCodes ?? Array.Empty<string>(),
                ["summary"] = Summary,
                ["remediation"] = Remediation,
                ["vision_ocr_note"] = VisionOcrNote
            };
        }
    }

    internal sealed class Ajax9bImageOcrGeometryAdvisory
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal int WidthPx { get; set; }
        internal int HeightPx { get; set; }
        internal int ShortStripThresholdPx { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bShortStripHeightThresholdPx;
        internal bool PadRequiredForFineOcr { get; set; }
        internal int RecommendedPadHeightPx { get; set; }
        internal int PaddingRowsToAdd { get; set; }
        internal string Severity { get; set; } = "info"; // "info" | "warn" | "invalid"
        internal string Summary { get; set; } = "";
        internal string Remediation { get; set; } = "";
        internal string VisionOcrNote { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["width_px"] = WidthPx,
                ["height_px"] = HeightPx,
                ["short_strip_threshold_px"] = ShortStripThresholdPx,
                ["pad_required_for_fine_ocr"] = PadRequiredForFineOcr,
                ["recommended_pad_height_px"] = RecommendedPadHeightPx,
                ["padding_rows_to_add"] = PaddingRowsToAdd,
                ["severity"] = Severity,
                ["summary"] = Summary,
                ["remediation"] = Remediation,
                ["vision_ocr_note"] = VisionOcrNote
            };
        }
    }

    internal sealed class V4S0CodecSelection
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal ulong ChunkBytes { get; set; }
        internal ulong ThresholdBytes { get; set; } = R14HAjaxAndV4HybridAdvisoryService.S0Fp16ThresholdBytes;
        internal string SelectedCodec { get; set; } = "";
        internal string AdaptiveRecommendation { get; set; } = "";
        internal bool UsedOverride { get; set; }
        internal string RawOverride { get; set; }
        internal bool MatchesAdaptiveRecommendation { get; set; }
        internal double WireReductionFactor { get; set; }
        internal ulong EstimatedWireBytes { get; set; }
        internal int Ndiff { get; set; }
        internal string ExpectedBndDeltaRange { get; set; } = "";
        internal string Reason { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["chunk_bytes"] = ChunkBytes,
                ["threshold_bytes"] = ThresholdBytes,
                ["threshold_mib"] = R14HAjaxAndV4HybridAdvisoryService.S0Fp16ThresholdMib,
                ["selected_codec"] = SelectedCodec,
                ["adaptive_recommendation"] = AdaptiveRecommendation,
                ["used_override"] = UsedOverride,
                ["raw_override"] = RawOverride,
                ["matches_adaptive"] = MatchesAdaptiveRecommendation,
                ["wire_reduction_factor"] = WireReductionFactor,
                ["estimated_wire_bytes"] = EstimatedWireBytes,
                ["ndiff"] = Ndiff,
                ["expected_bnd_delta_range"] = ExpectedBndDeltaRange,
                ["reason"] = Reason
            };
        }
    }

    internal sealed class R14HAjaxAndV4HybridAdvisoryService
    {
        // R14H constants: Ajax-9B (qwen35) clean single-user default on Windows B70 / Arc.
        internal const int Ajax9bRecommendedSlots = 1;
        internal const string Ajax9bRecommendedKv = "f16";
        internal const string Ajax9bRecommendedMode = "lossless";
        internal const string Ajax9bRecommendedFlags = "--slots 1 --kv f16 --mode lossless";

        internal const string WarnAjax9bMultiSlot = "AJAX9B_MULTISLOT_OVERHEAD";
        internal const string WarnAjax9bNonLosslessKv = "AJAX9B_NON_LOSSLESS_KV";
        internal const string WarnAjax9bBalancedMode = "AJAX9B_BALANCED_MODE_SLOWDOWN";
        internal const string Ajax9bVisionOcrNote =
            "Vision/OCR note: Ajax-9B + mmproj-ajax-f16 matches llama.cpp CPU token-for-token (not an Arcane bug and not a <576-row bug). Natural photos and coarse shapes work cleanly, while crisp un-resampled synthetic text edges (e.g., A1/A10/Aa/AIA) are model-intrinsic (0/10 crisp vs 10/10 with light ~0.3px Gaussian blur or gentle bicubic resample). Prefer Venus or Agnes mmproj for mission-critical fine synthetic OCR.";

        // Ajax-9B OCR geometry heuristic constants: NOT an Arcane bug and NOT a <576-row bug;
        // matches llama.cpp CPU token-for-token. Small/crisp synthetic strips benefit from light anti-aliasing.
        internal const int Ajax9bShortStripHeightThresholdPx = 576;
        internal const int Ajax9bRecommendedPadHeightPx = 1024;
        internal const string ErrInvalidImageDimensions = "INVALID_IMAGE_DIMENSIONS";

        // V4 constants: live-measured OLS crossover at 2.62 MiB (2,747,269 bytes).
        internal const double S0Fp16ThresholdMib = 2.62;
        internal const ulong S0Fp16ThresholdBytes = 2747269UL;
        internal const string S0CodecFp32 = "s0_fp32";
        internal const string S0CodecFp16 = "s0_fp16";
        internal const string S0CodecQ80 = "s0_q8_0";

        internal static bool IsAjax9bOrQwen35(string modelOrArch)
        {
            if (string.IsNullOrWhiteSpace(modelOrArch)) return false;
            string s = modelOrArch.Trim().ToLowerInvariant();
            if (s.Contains("ajax-9b") || s.Contains("ajax9b") || s.Contains("ajax_9b"))
                return true;
            if (s.Contains("qwen35") || s.Contains("qwen3.5") || s.Contains("qwen3_5") || s.Contains("qwen3-5"))
                return true;
            string arch = FitCheckerService.ResolveModelArch(modelOrArch);
            return string.Equals(arch, "qwen35", StringComparison.OrdinalIgnoreCase);
        }

        static string NormalizeKv(string kv)
        {
            if (string.IsNullOrWhiteSpace(kv)) return Ajax9bRecommendedKv;
            string k = kv.Trim().ToLowerInvariant();
            if (k == "fp16" || k == "f16") return "f16";
            if (k == "q8" || k == "q8_0") return "q8_0";
            if (k == "q4" || k == "q4_0") return "q4_0";
            return k;
        }

        static string NormalizeMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return Ajax9bRecommendedMode;
            return mode.Trim().ToLowerInvariant();
        }

        internal static Ajax9bDefaultAdvisory EvaluateAjax9bDefault(
            string modelOrArch,
            int slots,
            string kv = null,
            string mode = null,
            bool isWindowsArc = true)
        {
            int effSlots = slots <= 0 ? Ajax9bRecommendedSlots : slots;
            string kvNorm = NormalizeKv(kv);
            string modeNorm = NormalizeMode(mode);
            bool applies = IsAjax9bOrQwen35(modelOrArch);

            if (!applies) {
                return new Ajax9bDefaultAdvisory {
                    Applies = false,
                    IsOptimal = true,
                    ModelOrArch = modelOrArch ?? "",
                    RequestedSlots = effSlots,
                    RequestedKv = kvNorm,
                    RequestedMode = modeNorm,
                    Severity = "ok",
                    WarningCodes = Array.Empty<string>(),
                    Summary = "Ajax-9B single-user default advisory does not apply to this model.",
                    Remediation = ""
                };
            }

            var codes = new List<string>();
            var reasons = new List<string>();

            if (effSlots > Ajax9bRecommendedSlots) {
                codes.Add(WarnAjax9bMultiSlot);
                reasons.Add("slots=" + effSlots.ToString(CultureInfo.InvariantCulture) + " allocates extra KV memory and lowers single-user latency headroom compared with slots=1");
            }
            if (!string.Equals(kvNorm, Ajax9bRecommendedKv, StringComparison.Ordinal)) {
                codes.Add(WarnAjax9bNonLosslessKv);
                reasons.Add("--kv " + kvNorm + " departs from lossless f16 KV precision (and q8_0 forces balanced mode on qwen35)");
            }
            if (!string.Equals(modeNorm, Ajax9bRecommendedMode, StringComparison.Ordinal)) {
                codes.Add(WarnAjax9bBalancedMode);
                reasons.Add("--mode " + modeNorm + " can slow down Ajax-9B / qwen35 prefill compared with --mode lossless");
            }

            string targetLabel = isWindowsArc ? "Windows B70 / Arc" : "this device";
            if (codes.Count == 0) {
                return new Ajax9bDefaultAdvisory {
                    Applies = true,
                    IsOptimal = true,
                    ModelOrArch = modelOrArch ?? "",
                    RequestedSlots = effSlots,
                    RequestedKv = kvNorm,
                    RequestedMode = modeNorm,
                    Severity = "ok",
                    WarningCodes = Array.Empty<string>(),
                    Summary = "Ajax-9B (qwen35) is using the recommended default (" + Ajax9bRecommendedFlags + ") for single-user latency and lossless quality on " + targetLabel + ".",
                    Remediation = "",
                    VisionOcrNote = Ajax9bVisionOcrNote
                };
            }

            return new Ajax9bDefaultAdvisory {
                Applies = true,
                IsOptimal = false,
                ModelOrArch = modelOrArch ?? "",
                RequestedSlots = effSlots,
                RequestedKv = kvNorm,
                RequestedMode = modeNorm,
                Severity = "warn",
                WarningCodes = codes.ToArray(),
                Summary = "Ajax-9B (qwen35) on " + targetLabel + " recommends " + Ajax9bRecommendedFlags + " by default: " + string.Join("; ", reasons) + ".",
                Remediation = "Switch to " + Ajax9bRecommendedFlags + " unless you explicitly need concurrent multi-slot batching or compressed KV cache.",
                VisionOcrNote = Ajax9bVisionOcrNote
            };
        }

        static bool TryNormalizeS0Override(string userOverride, out string canonical, out bool hasOverride)
        {
            canonical = null;
            hasOverride = false;
            if (string.IsNullOrWhiteSpace(userOverride)) return true;
            string s = userOverride.Trim().ToLowerInvariant();
            if (s == "auto") return true;

            hasOverride = true;
            if (s == "fp32" || s == "f32" || s == "s0_fp32") {
                canonical = S0CodecFp32;
                return true;
            }
            if (s == "fp16" || s == "f16" || s == "s0_fp16") {
                canonical = S0CodecFp16;
                return true;
            }
            if (s == "q8_0" || s == "q8" || s == "s0_q8_0") {
                canonical = S0CodecQ80;
                return true;
            }
            return false;
        }

        internal static ulong EstimateS0BoundaryWireBytes(ulong chunkBytes, string canonicalCodec)
        {
            if (chunkBytes == 0UL) return 0UL;
            if (string.Equals(canonicalCodec, S0CodecFp16, StringComparison.Ordinal))
                return (chunkBytes + 1UL) / 2UL;
            if (string.Equals(canonicalCodec, S0CodecQ80, StringComparison.Ordinal)) {
                // Q8_0: 34 bytes per 32 elems vs FP32 128 bytes per 32 elems (heuristic).
                ulong q = chunkBytes / 128UL;
                ulong rem = chunkBytes % 128UL;
                ulong num = rem * 34UL;
                return q * 34UL + (num == 0UL ? 0UL : (num + 127UL) / 128UL);
            }
            return chunkBytes;
        }

        internal static V4S0CodecSelection SelectAdaptiveS0BoundaryCodec(ulong chunkBytes, string userOverrideCodec = null)
        {
            string overrideCanonical;
            bool hasOverride;
            if (!TryNormalizeS0Override(userOverrideCodec, out overrideCanonical, out hasOverride)) {
                return new V4S0CodecSelection {
                    Valid = false,
                    ErrorCode = "INVALID_S0_CODEC_OVERRIDE",
                    ErrorMessage = "Unsupported s0 boundary codec override '" + (userOverrideCodec ?? "") + "'; expected auto, fp32, fp16, or q8_0.",
                    ChunkBytes = chunkBytes,
                    RawOverride = userOverrideCodec
                };
            }
            if (chunkBytes == 0UL) {
                return new V4S0CodecSelection {
                    Valid = false,
                    ErrorCode = "INVALID_CHUNK_BYTES",
                    ErrorMessage = "chunk_bytes must be greater than 0.",
                    ChunkBytes = 0UL,
                    RawOverride = userOverrideCodec
                };
            }

            bool aboveCrossover = chunkBytes >= S0Fp16ThresholdBytes;
            string adaptiveCodec = aboveCrossover ? S0CodecFp16 : S0CodecFp32;
            string selected = hasOverride ? overrideCanonical : adaptiveCodec;
            bool matchesAdaptive = string.Equals(selected, adaptiveCodec, StringComparison.Ordinal);
            ulong wireBytes = EstimateS0BoundaryWireBytes(chunkBytes, selected);

            double reduction = selected == S0CodecFp16
                ? 2.0
                : (selected == S0CodecQ80 ? (128.0 / 34.0) : 1.0);
            int ndiff = selected == S0CodecQ80 ? -1 : 0; // -1 = lossy (not ndiff=0)
            string deltaRange;
            string reason;

            if (hasOverride) {
                if (selected == S0CodecFp16) {
                    deltaRange = aboveCrossover ? "-10% to -24%" : "variable (below 2.62 MiB crossover)";
                    reason = "Explicit user override selected s0_fp16 (2x wire reduction, ndiff=0)." +
                             (matchesAdaptive ? " Matches adaptive V4 recommendation." : " Note: chunk_bytes is below the 2.62 MiB crossover where s0_fp32 avoids pack/unpack + WDDM wake overhead.");
                } else if (selected == S0CodecFp32) {
                    deltaRange = "0%";
                    reason = "Explicit user override selected s0_fp32 (zero pack/unpack overhead, ndiff=0)." +
                             (matchesAdaptive ? " Matches adaptive V4 recommendation." : " Note: chunk_bytes is at or above 2.62 MiB where s0_fp16 gives 2x wire reduction and -10% to -24% live bnd_ms.");
                } else {
                    deltaRange = "~4x wire reduction (quantized)";
                    reason = "Explicit user override selected s0_q8_0 (honored verbatim; not lossless ndiff=0).";
                }
            } else if (aboveCrossover) {
                deltaRange = "-10% to -24%";
                reason = "chunk_bytes (" + chunkBytes.ToString(CultureInfo.InvariantCulture) + " B) >= 2.62 MiB (" +
                         S0Fp16ThresholdBytes.ToString(CultureInfo.InvariantCulture) + " B) V4 OLS crossover: recommending s0_fp16 (2x wire reduction, ndiff=0, -10% to -24% live bnd_ms).";
            } else {
                deltaRange = "0% (avoids pack/unpack + WDDM wake overhead)";
                reason = "chunk_bytes (" + chunkBytes.ToString(CultureInfo.InvariantCulture) + " B) < 2.62 MiB (" +
                         S0Fp16ThresholdBytes.ToString(CultureInfo.InvariantCulture) + " B) V4 OLS crossover: recommending s0_fp32 to avoid pack/unpack and WDDM wake overhead.";
            }

            return new V4S0CodecSelection {
                Valid = true,
                ChunkBytes = chunkBytes,
                ThresholdBytes = S0Fp16ThresholdBytes,
                SelectedCodec = selected,
                AdaptiveRecommendation = adaptiveCodec,
                UsedOverride = hasOverride,
                RawOverride = hasOverride ? userOverrideCodec : null,
                MatchesAdaptiveRecommendation = matchesAdaptive,
                WireReductionFactor = reduction,
                EstimatedWireBytes = wireBytes,
                Ndiff = ndiff,
                ExpectedBndDeltaRange = deltaRange,
                Reason = reason
            };
        }

        internal static Ajax9bImageOcrGeometryAdvisory EvaluateAjax9bImageOcrGeometry(int widthPx, int heightPx)
        {
            if (widthPx <= 0 || heightPx <= 0) {
                string msg = "Image width and height must both be positive whole-pixel sizes.";
                return new Ajax9bImageOcrGeometryAdvisory {
                    Valid = false,
                    ErrorCode = ErrInvalidImageDimensions,
                    ErrorMessage = msg,
                    WidthPx = widthPx,
                    HeightPx = heightPx,
                    PadRequiredForFineOcr = false,
                    RecommendedPadHeightPx = 0,
                    PaddingRowsToAdd = 0,
                    Severity = "invalid",
                    Summary = msg,
                    Remediation = "Provide valid positive image dimensions (widthPx > 0 and heightPx > 0).",
                    VisionOcrNote = ""
                };
            }

            if (heightPx < Ajax9bShortStripHeightThresholdPx) {
                int padRows = Ajax9bRecommendedPadHeightPx - heightPx;
                return new Ajax9bImageOcrGeometryAdvisory {
                    Valid = true,
                    WidthPx = widthPx,
                    HeightPx = heightPx,
                    PadRequiredForFineOcr = true,
                    RecommendedPadHeightPx = Ajax9bRecommendedPadHeightPx,
                    PaddingRowsToAdd = padRows,
                    Severity = "warn",
                    Summary = "Small image strip (" + widthPx.ToString(CultureInfo.InvariantCulture) + "x" +
                              heightPx.ToString(CultureInfo.InvariantCulture) + " px; height < 576): Ajax-9B mmproj-ajax-f16 matches llama.cpp CPU token-for-token (not an Arcane bug and not a <576-row bug). " +
                              "Natural photos work cleanly; if this contains crisp un-resampled synthetic text, light anti-aliasing (e.g., gentle bicubic resize to 1024 rows or ~0.3px Gaussian blur) softens hard edges. " +
                              "For mission-critical fine OCR, still prefer Venus or Agnes mmproj.",
                    Remediation = "For crisp un-resampled synthetic text strips, apply light anti-aliasing (~0.3px Gaussian blur or gentle bicubic resize/letterbox to " +
                                  Ajax9bRecommendedPadHeightPx.ToString(CultureInfo.InvariantCulture) + " rows, +" +
                                  padRows.ToString(CultureInfo.InvariantCulture) +
                                  " rows); natural photos need no change. Prefer Venus or Agnes mmproj for mission-critical fine OCR.",
                    VisionOcrNote = Ajax9bVisionOcrNote
                };
            }

            return new Ajax9bImageOcrGeometryAdvisory {
                Valid = true,
                WidthPx = widthPx,
                HeightPx = heightPx,
                PadRequiredForFineOcr = false,
                RecommendedPadHeightPx = heightPx,
                PaddingRowsToAdd = 0,
                Severity = "info",
                Summary = "Image height (" + heightPx.ToString(CultureInfo.InvariantCulture) +
                          " px) meets the 576-row heuristic; no vertical resizing or padding is suggested. " +
                          "Ajax-9B mmproj-ajax-f16 matches llama.cpp CPU token-for-token (not an Arcane bug and not a <576-row bug): natural photos work cleanly, while crisp un-resampled synthetic text may benefit from light anti-aliasing (~0.3px Gaussian blur or gentle bicubic resample). " +
                          "For mission-critical fine OCR, still prefer Venus or Agnes mmproj.",
                Remediation = "No padding needed; natural photos work cleanly. For crisp un-resampled synthetic text, try light ~0.3px Gaussian blur or gentle bicubic resample, or use Venus or Agnes mmproj for mission-critical fine OCR.",
                VisionOcrNote = Ajax9bVisionOcrNote
            };
        }

        // Instance facade helpers
        internal Ajax9bDefaultAdvisory EvaluateAjax9b(string modelOrArch, int slots, string kv = null, string mode = null, bool isWindowsArc = true)
        {
            return EvaluateAjax9bDefault(modelOrArch, slots, kv, mode, isWindowsArc);
        }

        internal Ajax9bImageOcrGeometryAdvisory EvaluateImageOcrGeometry(int widthPx, int heightPx)
        {
            return EvaluateAjax9bImageOcrGeometry(widthPx, heightPx);
        }

        internal V4S0CodecSelection SelectS0BoundaryCodec(ulong chunkBytes, string userOverrideCodec = null)
        {
            return SelectAdaptiveS0BoundaryCodec(chunkBytes, userOverrideCodec);
        }
    }
}
