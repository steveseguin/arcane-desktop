// Pure C# 7.3 / .NET Framework 4.8 services for Track W16 parity and safety guards:
//   - R14T: Strict --ctx CLI/API validation guard (> 0 and <= 2,097,152, optional "auto" mode)
//           with calm plain-English age 10-80 error messages (no raw FormatException jargon).
//   - R14Q: T=0 vs T>0 KV prefix-cache temperature guidance (rejecting NaN/Inf and < 0).
//   - Wave 15 Dense K1 / M8 / M9 calibration constants summary helper + Qwen4 PLE helper
//     grounded strictly in verified constants present in this repository.
//
// Strict rules: pure managed C# 7.3, zero unsafe, zero #pragma, zero IsFinite APIs, pure ASCII.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcaneDesktop
{
    internal sealed class CtxValidationResult
    {
        internal bool Valid { get; set; }
        internal bool IsAuto { get; set; }
        internal string Mode { get; set; } = "invalid"; // "fixed" | "auto" | "invalid"
        internal int? Tokens { get; set; }
        internal string RawValue { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string Summary { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["is_auto"] = IsAuto,
                ["mode"] = Mode,
                ["tokens"] = Tokens,
                ["raw_value"] = RawValue,
                ["min_tokens"] = W16ParityAndGuardsService.MinCtxTokens,
                ["max_tokens"] = W16ParityAndGuardsService.MaxCtxTokens,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["summary"] = Summary
            };
        }
    }

    internal sealed class PrefixCacheTemperatureGuidance
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal double Temperature { get; set; }
        internal bool PrefixCacheEnabled { get; set; }
        internal string SamplingMode { get; set; } = "invalid"; // "greedy" | "sampled" | "invalid"
        internal bool DeterministicContinuation { get; set; }
        internal bool BitExactPrefixReuse { get; set; }
        internal bool AcceleratesTtft { get; set; }
        internal bool FixedSeedRequiredForRepeatability { get; set; }
        internal bool IsPrefixCacheBug { get; set; }
        internal string Summary { get; set; } = "";
        internal string GuidanceNote { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["temperature"] = Valid ? (object)Temperature : null,
                ["prefix_cache_enabled"] = PrefixCacheEnabled,
                ["sampling_mode"] = SamplingMode,
                ["deterministic_continuation"] = DeterministicContinuation,
                ["bit_exact_prefix_reuse"] = BitExactPrefixReuse,
                ["accelerates_ttft"] = AcceleratesTtft,
                ["fixed_seed_required_for_repeatability"] = FixedSeedRequiredForRepeatability,
                ["is_prefix_cache_bug"] = IsPrefixCacheBug,
                ["summary"] = Summary,
                ["guidance_note"] = GuidanceNote
            };
        }
    }

    internal sealed class Qwen4PleHostMappingResult
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string PleVramMode { get; set; } = FitCheckerService.DefaultPleVramMode;
        internal double DeclaredPleMiB { get; set; }
        internal double HostMappedPleMiB { get; set; }
        internal double GpuResidentPleMiB { get; set; }
        internal double HostRatio { get; set; }
        internal string Summary { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["ple_vram_mode"] = PleVramMode,
                ["declared_ple_mib"] = Valid ? (object)DeclaredPleMiB : null,
                ["host_mapped_ple_mib"] = Valid ? (object)HostMappedPleMiB : null,
                ["gpu_resident_ple_mib"] = Valid ? (object)GpuResidentPleMiB : null,
                ["host_ratio"] = Valid ? (object)HostRatio : null,
                ["summary"] = Summary
            };
        }
    }

    internal sealed class Wave15CalibrationSummary
    {
        // Qwen4 / Agent-Venus K1 Phase 2 WCS/WCA + PLE constants (repo-verified subset).
        internal string Qwen4Arch { get; set; } = "qwen4exp";
        internal string Qwen4DefaultPleVramMode { get; set; } = FitCheckerService.DefaultPleVramMode;
        internal double Qwen4PartialPleHostRatio { get; set; } = FitCheckerService.DefaultPartialPleHostRatio;
        internal double Qwen4AgentVenusDefaultPleMiB { get; set; } = FitCheckerService.AgentVenusDefaultPleMiB;
        internal double Qwen4V4S0Fp16ThresholdMib { get; set; } = R14HAjaxAndV4HybridAdvisoryService.S0Fp16ThresholdMib;
        internal ulong Qwen4V4S0Fp16ThresholdBytes { get; set; } = R14HAjaxAndV4HybridAdvisoryService.S0Fp16ThresholdBytes;
        internal string Qwen4K1Phase2WcsWcaProvenance { get; set; } = W16ParityAndGuardsService.Qwen4WcsWcaProvenanceTag;

        // K3 WDDM stress gate (#936 drain invariant).
        internal ulong K3StressMinTotalCmds { get; set; } = K3WddmConstants.StressMinTotalCmds;
        internal uint K3StressMinCmdsPerSubmit { get; set; } = K3WddmConstants.StressMinCmdsPerSubmit;
        internal uint K3RingSize { get; set; } = K3WddmConstants.RingSize;
        internal bool K3StressGateRequiresDrainIssue936 { get; set; } = true;

        // M8 Dory2.0-4B (52L / 4-loop) constants + #937 monotonic ring invariant.
        internal uint M8TotalLayers { get; set; } = M8Dory2GdpService.RealTotalLayers;
        internal uint M8InputLayers { get; set; } = M8Dory2GdpService.RealNInputLayers;
        internal uint M8RecurrentLayers { get; set; } = M8Dory2GdpService.RealNRecurrentLayers;
        internal uint M8OutputLayers { get; set; } = M8Dory2GdpService.RealNOutputLayers;
        internal uint M8InputGdpLayers { get; set; } = M8Dory2GdpService.RealIGdp;
        internal uint M8InputAttnLayers { get; set; } = M8Dory2GdpService.RealIAttn;
        internal uint M8RecurrentGdpLayers { get; set; } = M8Dory2GdpService.RealRGdp;
        internal uint M8RecurrentAttnLayers { get; set; } = M8Dory2GdpService.RealRAttn;
        internal uint M8OutputGdpLayers { get; set; } = M8Dory2GdpService.RealOGdp;
        internal uint M8OutputAttnLayers { get; set; } = M8Dory2GdpService.RealOAttn;
        internal uint M8DefaultTrapLoops { get; set; } = M8Dory2GdpService.RealDefaultTrapLoops;
        internal uint M8RecommendedLoops { get; set; } = M8Dory2GdpService.RealRecommendedLoops;
        internal uint M8MaxLoops { get; set; } = M8Dory2GdpService.RealMaxLoops;
        internal uint M8NV { get; set; } = M8Dory2GdpService.RealNV;
        internal uint M8DV { get; set; } = M8Dory2GdpService.RealDV;
        internal uint M8NK { get; set; } = M8Dory2GdpService.RealNK;
        internal uint M8DK { get; set; } = M8Dory2GdpService.RealDK;
        internal uint M8MHh { get; set; } = M8Dory2GdpService.RealMHh;
        internal uint M8KConv { get; set; } = M8Dory2GdpService.RealKConv;
        internal uint M8NKv { get; set; } = M8Dory2GdpService.RealNKv;
        internal uint M8HeadDim { get; set; } = M8Dory2GdpService.RealHeadDim;
        internal bool M8MonotonicValidStartIssue937 { get; set; } = true;

        // M9 Nemotron Cascade-3 30B-A3B (52L / 23-Mamba2) constants.
        internal uint M9NumLayers { get; set; } = M9NemotronHService.C3NumLayers;
        internal uint M9NumMambaLayers { get; set; } = M9NemotronHService.C3NumMambaLayers;
        internal uint M9NumMoeLayers { get; set; } = M9NemotronHService.C3NumMoeLayers;
        internal uint M9NumAttnLayers { get; set; } = M9NemotronHService.C3NumAttnLayers;
        internal uint M9DModel { get; set; } = M9NemotronHService.C3DModel;
        internal uint M9VocabSize { get; set; } = M9NemotronHService.C3VocabSize;
        internal uint M9InnerSize { get; set; } = M9NemotronHService.C3InnerSize;
        internal uint M9NHead { get; set; } = M9NemotronHService.C3NHead;
        internal uint M9DHead { get; set; } = M9NemotronHService.C3DHead;
        internal uint M9NGroups { get; set; } = M9NemotronHService.C3NGroups;
        internal uint M9DState { get; set; } = M9NemotronHService.C3DState;
        internal uint M9ConvKernel { get; set; } = M9NemotronHService.C3ConvKernel;
        internal uint M9ChunkSize { get; set; } = M9NemotronHService.C3ChunkSize;
        internal uint M9ExpertCount { get; set; } = M9NemotronHService.C3ExpertCount;
        internal uint M9ExpertUsed { get; set; } = M9NemotronHService.C3ExpertUsed;
        internal M9Cascade3StateFootprint M9StateFootprint { get; set; } = M9NemotronHService.Cascade3RealStateBytes();

        // Ajax-9B OCR anti-aliasing geometry heuristic constants (matches llama.cpp CPU token-for-token).
        internal int Ajax9bShortStripThresholdPx { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bShortStripHeightThresholdPx;
        internal int Ajax9bRecommendedPadHeightPx { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bRecommendedPadHeightPx;
        internal string Ajax9bOcrParityNote { get; set; } = R14HAjaxAndV4HybridAdvisoryService.Ajax9bVisionOcrNote;

        // R14T context validation bounds.
        internal int MinCtxTokens { get; set; } = W16ParityAndGuardsService.MinCtxTokens;
        internal int MaxCtxTokens { get; set; } = W16ParityAndGuardsService.MaxCtxTokens;

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["qwen4_k1_phase2"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["arch"] = Qwen4Arch,
                    ["default_ple_vram_mode"] = Qwen4DefaultPleVramMode,
                    ["partial_ple_host_ratio"] = Qwen4PartialPleHostRatio,
                    ["agent_venus_default_ple_mib"] = Qwen4AgentVenusDefaultPleMiB,
                    ["v4_s0_fp16_threshold_mib"] = Qwen4V4S0Fp16ThresholdMib,
                    ["v4_s0_fp16_threshold_bytes"] = Qwen4V4S0Fp16ThresholdBytes,
                    ["wcs_wca_provenance"] = Qwen4K1Phase2WcsWcaProvenance
                },
                ["k3_stress_gate"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["min_total_cmds"] = K3StressMinTotalCmds,
                    ["min_cmds_per_submit"] = K3StressMinCmdsPerSubmit,
                    ["ring_size"] = K3RingSize,
                    ["requires_drain_issue_936"] = K3StressGateRequiresDrainIssue936
                },
                ["m8_dory2_52l"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["total_layers"] = M8TotalLayers,
                    ["input_layers"] = M8InputLayers,
                    ["recurrent_layers"] = M8RecurrentLayers,
                    ["output_layers"] = M8OutputLayers,
                    ["default_trap_loops"] = M8DefaultTrapLoops,
                    ["recommended_loops"] = M8RecommendedLoops,
                    ["max_loops"] = M8MaxLoops,
                    ["n_v"] = M8NV,
                    ["d_v"] = M8DV,
                    ["n_k"] = M8NK,
                    ["d_k"] = M8DK,
                    ["m_hh"] = M8MHh,
                    ["k_conv"] = M8KConv,
                    ["n_kv"] = M8NKv,
                    ["head_dim"] = M8HeadDim,
                    ["monotonic_valid_start_issue_937"] = M8MonotonicValidStartIssue937
                },
                ["m9_cascade3_52l"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["num_layers"] = M9NumLayers,
                    ["num_mamba_layers"] = M9NumMambaLayers,
                    ["num_moe_layers"] = M9NumMoeLayers,
                    ["num_attn_layers"] = M9NumAttnLayers,
                    ["d_model"] = M9DModel,
                    ["vocab_size"] = M9VocabSize,
                    ["inner_size"] = M9InnerSize,
                    ["n_head"] = M9NHead,
                    ["d_head"] = M9DHead,
                    ["n_groups"] = M9NGroups,
                    ["d_state"] = M9DState,
                    ["conv_kernel"] = M9ConvKernel,
                    ["chunk_size"] = M9ChunkSize,
                    ["expert_count"] = M9ExpertCount,
                    ["expert_used"] = M9ExpertUsed,
                    ["f16_state_bytes_all_23l"] = M9StateFootprint != null ? M9StateFootprint.F16BytesAll23L : 0UL,
                    ["f32_state_bytes_all_23l"] = M9StateFootprint != null ? M9StateFootprint.F32BytesAll23L : 0UL,
                    ["f64_state_bytes_all_23l"] = M9StateFootprint != null ? M9StateFootprint.F64BytesAll23L : 0UL
                },
                ["ajax9b_ocr_geometry"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["short_strip_threshold_px"] = Ajax9bShortStripThresholdPx,
                    ["recommended_pad_height_px"] = Ajax9bRecommendedPadHeightPx,
                    ["parity_note"] = Ajax9bOcrParityNote
                },
                ["ctx_bounds"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["min_tokens"] = MinCtxTokens,
                    ["max_tokens"] = MaxCtxTokens
                }
            };
        }
    }

    internal sealed class W16ParityAndGuardsService
    {
        // R14T context validation bounds.
        internal const int MinCtxTokens = 1;
        internal const int MaxCtxTokens = 2_097_152;

        // Error codes.
        internal const string ErrCtxEmpty = "CTX_EMPTY";
        internal const string ErrCtxAutoNotAllowed = "CTX_AUTO_NOT_ALLOWED";
        internal const string ErrCtxNotPositive = "CTX_NOT_POSITIVE";
        internal const string ErrCtxNotInteger = "CTX_NOT_INTEGER";
        internal const string ErrCtxOutOfRange = "CTX_OUT_OF_RANGE";

        internal const string ErrTempNonFinite = "INVALID_TEMPERATURE_NON_FINITE";
        internal const string ErrTempNegative = "INVALID_TEMPERATURE_NEGATIVE";

        internal const string ErrPleInvalidValue = "INVALID_PLE_MIB";
        internal const string ErrPleInvalidMode = "INVALID_PLE_VRAM_MODE";

        // Provenance label stating honestly which Qwen4 K1 Phase 2 numbers are verified in this repo.
        internal const string Qwen4WcsWcaProvenanceTag = "repo_verified_ple_and_v4_only_wcs_wca_pending_upstream_header";

        static bool IsFiniteDouble(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        static bool IsAllAsciiDigits(string text, int startIndex)
        {
            if (string.IsNullOrEmpty(text) || startIndex < 0 || startIndex >= text.Length)
                return false;
            for (int i = startIndex; i < text.Length; i++) {
                char c = text[i];
                if (c < '0' || c > '9')
                    return false;
            }
            return true;
        }

        static string CtxRangeHint(bool allowAuto)
        {
            return "between 1 and 2,097,152" + (allowAuto ? " (or 'auto')." : ".");
        }

        internal static CtxValidationResult ValidateCtxArg(string rawValue, bool allowAuto = false)
        {
            if (string.IsNullOrWhiteSpace(rawValue)) {
                string msg = "Please enter a context length (--ctx) as a positive whole number " + CtxRangeHint(allowAuto);
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxEmpty,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }

            if (string.Equals(rawValue, "auto", StringComparison.OrdinalIgnoreCase)) {
                if (allowAuto) {
                    string okAuto = "Automatic context length selected -- Arcane will pick a safe size for your graphics card memory.";
                    return new CtxValidationResult {
                        Valid = true,
                        IsAuto = true,
                        Mode = "auto",
                        Tokens = null,
                        RawValue = rawValue,
                        Summary = okAuto
                    };
                }
                string noAuto = "Automatic context length ('auto') is not supported for this command. Please enter a whole number between 1 and 2,097,152.";
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxAutoNotAllowed,
                    ErrorMessage = noAuto,
                    Summary = noAuto
                };
            }

            // Reject leading/trailing whitespace strictly.
            if (!string.Equals(rawValue, rawValue.Trim(), StringComparison.Ordinal)) {
                string msg = "Context length (--ctx) should not include extra spaces. Please enter a positive whole number " + CtxRangeHint(allowAuto);
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxNotInteger,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }

            if (rawValue[0] == '-' && IsAllAsciiDigits(rawValue, 1)) {
                string msg = "Context length (--ctx) must be a positive whole number greater than 0 " + CtxRangeHint(allowAuto);
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxNotPositive,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }

            if (!IsAllAsciiDigits(rawValue, 0)) {
                string detail = rawValue.IndexOf('.') >= 0
                    ? "whole number without decimals"
                    : "positive whole number";
                string msg = "Context length (--ctx) must be a " + detail + " " + CtxRangeHint(allowAuto);
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxNotInteger,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }

            int firstNonZero = 0;
            while (firstNonZero < rawValue.Length && rawValue[firstNonZero] == '0')
                firstNonZero++;

            if (firstNonZero == rawValue.Length) {
                string msg = "Context length (--ctx) must be at least 1. Please choose a whole number " + CtxRangeHint(allowAuto);
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxNotPositive,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }

            string significant = rawValue.Substring(firstNonZero);
            int parsed;
            if (significant.Length > 7 ||
                !int.TryParse(significant, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) ||
                parsed > MaxCtxTokens) {
                string msg = "Context length (--ctx) is too large. Please choose a whole number " + CtxRangeHint(allowAuto);
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = rawValue,
                    ErrorCode = ErrCtxOutOfRange,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }

            return new CtxValidationResult {
                Valid = true,
                IsAuto = false,
                Mode = "fixed",
                Tokens = parsed,
                RawValue = rawValue,
                Summary = "Context length set to " + parsed.ToString("N0", CultureInfo.InvariantCulture) + " tokens."
            };
        }

        internal static CtxValidationResult ValidateCtxTokens(int? tokens)
        {
            if (!tokens.HasValue) {
                string msg = "Please enter a context length (--ctx) as a positive whole number between 1 and 2,097,152.";
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = null,
                    ErrorCode = ErrCtxEmpty,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }
            int v = tokens.Value;
            if (v <= 0) {
                string msg = "Context length (--ctx) must be a positive whole number greater than 0 (between 1 and 2,097,152).";
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = v.ToString(CultureInfo.InvariantCulture),
                    ErrorCode = ErrCtxNotPositive,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }
            if (v > MaxCtxTokens) {
                string msg = "Context length (--ctx) is too large. Please choose a whole number between 1 and 2,097,152.";
                return new CtxValidationResult {
                    Valid = false,
                    IsAuto = false,
                    Mode = "invalid",
                    Tokens = null,
                    RawValue = v.ToString(CultureInfo.InvariantCulture),
                    ErrorCode = ErrCtxOutOfRange,
                    ErrorMessage = msg,
                    Summary = msg
                };
            }
            return new CtxValidationResult {
                Valid = true,
                IsAuto = false,
                Mode = "fixed",
                Tokens = v,
                RawValue = v.ToString(CultureInfo.InvariantCulture),
                Summary = "Context length set to " + v.ToString("N0", CultureInfo.InvariantCulture) + " tokens."
            };
        }

        internal static PrefixCacheTemperatureGuidance EvaluatePrefixCacheTemperatureGuidance(
            double temperature,
            bool prefixCacheEnabled)
        {
            if (!IsFiniteDouble(temperature)) {
                string msg = "Sampling temperature must be a normal finite number (0 or higher).";
                return new PrefixCacheTemperatureGuidance {
                    Valid = false,
                    ErrorCode = ErrTempNonFinite,
                    ErrorMessage = msg,
                    Temperature = temperature,
                    PrefixCacheEnabled = prefixCacheEnabled,
                    SamplingMode = "invalid",
                    Summary = msg
                };
            }
            if (temperature < 0.0) {
                string msg = "Sampling temperature must be 0 or higher.";
                return new PrefixCacheTemperatureGuidance {
                    Valid = false,
                    ErrorCode = ErrTempNegative,
                    ErrorMessage = msg,
                    Temperature = temperature,
                    PrefixCacheEnabled = prefixCacheEnabled,
                    SamplingMode = "invalid",
                    Summary = msg
                };
            }

            double effTemp = temperature == 0.0 ? 0.0 : temperature;
            if (effTemp == 0.0) {
                string note = prefixCacheEnabled
                    ? "Greedy mode (T=0): KV prefix reuse is bit-exact and continuation is deterministic -- ideal for parity benchmarks and repeatable agent tool calls."
                    : "Greedy mode (T=0): continuation is deterministic (ideal for parity benchmarks and repeatable agent tool calls); enabling prefix caching also adds bit-exact KV prefix reuse to speed up shared prompts.";
                return new PrefixCacheTemperatureGuidance {
                    Valid = true,
                    Temperature = 0.0,
                    PrefixCacheEnabled = prefixCacheEnabled,
                    SamplingMode = "greedy",
                    DeterministicContinuation = true,
                    BitExactPrefixReuse = prefixCacheEnabled,
                    AcceleratesTtft = prefixCacheEnabled,
                    FixedSeedRequiredForRepeatability = false,
                    IsPrefixCacheBug = false,
                    Summary = note,
                    GuidanceNote = note
                };
            }

            string tempStr = effTemp.ToString("G", CultureInfo.InvariantCulture);
            string sampledNote = prefixCacheEnabled
                ? "Sampled mode (T=" + tempStr + "): KV prefix reuse still accelerates time-to-first-token (TTFT) identically across shared prompts, while post-prefix tokens naturally vary across runs unless a fixed RNG seed is supplied (this is normal sampling, not a prefix-cache bug)."
                : "Sampled mode (T=" + tempStr + "): post-prefix tokens naturally vary across runs unless a fixed RNG seed is supplied. Enabling prefix caching still accelerates time-to-first-token (TTFT) identically across shared prompts without changing sampling behavior.";
            return new PrefixCacheTemperatureGuidance {
                Valid = true,
                Temperature = effTemp,
                PrefixCacheEnabled = prefixCacheEnabled,
                SamplingMode = "sampled",
                DeterministicContinuation = false,
                BitExactPrefixReuse = false,
                AcceleratesTtft = prefixCacheEnabled,
                FixedSeedRequiredForRepeatability = true,
                IsPrefixCacheBug = false,
                Summary = sampledNote,
                GuidanceNote = sampledNote
            };
        }

        internal static Qwen4PleHostMappingResult ComputeQwen4HostMappedPleMiB(
            double declaredPleMiB,
            string pleVramMode = null)
        {
            if (!IsFiniteDouble(declaredPleMiB) || declaredPleMiB < 0.0) {
                string msg = "PLE table size must be a non-negative finite number in MiB.";
                return new Qwen4PleHostMappingResult {
                    Valid = false,
                    ErrorCode = ErrPleInvalidValue,
                    ErrorMessage = msg,
                    PleVramMode = pleVramMode ?? "",
                    Summary = msg
                };
            }

            string mode = string.IsNullOrWhiteSpace(pleVramMode)
                ? FitCheckerService.DefaultPleVramMode
                : pleVramMode.Trim().ToLowerInvariant();
            double hostRatio;
            if (string.Equals(mode, "host", StringComparison.Ordinal)) {
                hostRatio = 1.0;
            } else if (string.Equals(mode, "partial", StringComparison.Ordinal)) {
                hostRatio = FitCheckerService.DefaultPartialPleHostRatio;
            } else if (string.Equals(mode, "full", StringComparison.Ordinal)) {
                hostRatio = 0.0;
            } else {
                string msg = "Unsupported PLE placement mode '" + (pleVramMode ?? "") + "'. Please choose 'host', 'partial', or 'full'.";
                return new Qwen4PleHostMappingResult {
                    Valid = false,
                    ErrorCode = ErrPleInvalidMode,
                    ErrorMessage = msg,
                    PleVramMode = mode,
                    Summary = msg
                };
            }

            double effDeclared = declaredPleMiB == 0.0 ? 0.0 : declaredPleMiB;
            double hostMapped = effDeclared * hostRatio;
            double gpuResident = effDeclared - hostMapped;
            return new Qwen4PleHostMappingResult {
                Valid = true,
                PleVramMode = mode,
                DeclaredPleMiB = effDeclared,
                HostMappedPleMiB = hostMapped,
                GpuResidentPleMiB = gpuResident,
                HostRatio = hostRatio,
                Summary = "PLE mode '" + mode + "' maps " +
                          hostMapped.ToString("0.0", CultureInfo.InvariantCulture) + " MiB to host RAM and keeps " +
                          gpuResident.ToString("0.0", CultureInfo.InvariantCulture) + " MiB in GPU memory."
            };
        }

        internal static Wave15CalibrationSummary BuildWave15CalibrationSummary()
        {
            return new Wave15CalibrationSummary();
        }

        // Instance facade helpers.
        internal CtxValidationResult ValidateCtx(string rawValue, bool allowAuto = false)
        {
            return ValidateCtxArg(rawValue, allowAuto);
        }

        internal CtxValidationResult ValidateCtx(int? tokens)
        {
            return ValidateCtxTokens(tokens);
        }

        internal PrefixCacheTemperatureGuidance EvaluatePrefixCacheTemperature(double temperature, bool prefixCacheEnabled)
        {
            return EvaluatePrefixCacheTemperatureGuidance(temperature, prefixCacheEnabled);
        }

        internal Qwen4PleHostMappingResult ComputePleHostMapping(double declaredPleMiB, string pleVramMode = null)
        {
            return ComputeQwen4HostMappedPleMiB(declaredPleMiB, pleVramMode);
        }

        internal Wave15CalibrationSummary GetWave15CalibrationSummary()
        {
            return BuildWave15CalibrationSummary();
        }
    }
}
