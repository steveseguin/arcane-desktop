using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    /// <summary>
    /// Constants, pinned SHAs, exact byte counts, and policy gates verified by the
    /// 2027-01-02 live M1/M11/M13/M10 watchlist audit (watchlist_pins_2027.json).
    /// </summary>
    internal static class M1WatchlistConstants
    {
        internal const string SchemaVersion = "arcane.watchlist.pins.v1";

        internal const long ParakeetCollisionBytes = 485425504L;
        internal const string ParakeetAirRepoId = "webAI-Official/Parakeet-Air";
        internal const string ParakeetAirSha256 = "14c12436640ccdd6f6890e791751454728897b7494ccbc0adb4a358a290e4fdb";
        internal const string ParakeetTdtRepoId = "handy-computer/parakeet-tdt-0.6b-v3-gguf";
        internal const string ParakeetTdtQ4Sha256 = "b68557be1e3c40207fd7c4bd9d63f1d3316b963f15325bfb0cc16a8bb0ffd181";

        internal const string Qwen38RepoId = "unsloth/Qwen3.8-27B-GGUF";
        internal const string Qwen38MtpFileName = "MTP/mtp-Qwen3.8-27B-Q4_0.gguf";
        internal const long Qwen38MtpBytes = 1369590656L;
        internal const double Qwen38MtpGib = 1.2755;
        internal const double Qwen38MtpGbSi = 1.3696;
        internal const string Qwen38MtpSha256 = "50d9ce5a6da381bbcfb31061cf73df94a90e6faf8efeddee379a9cb8f1501c6e";

        internal const string Qwen4RepoId = "unsloth/Qwen4-35B-A3B-GGUF";
        internal const long Qwen4SharedPleShard2Bytes = 11520258240L;
        internal const string Qwen4SharedPleShard2Sha256 = "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4";

        internal const string MiniCpm5CanonicalRepoId = "openbmb/MiniCPM5-15B-A2.5B-GGUF";
        internal const string MiniCpm5BartowskiRepoId = "bartowski/MiniCPM5-15B-A2.5B-GGUF";
        internal const string MiniCpm5DsparkRepoId = "openbmb/MiniCPM5-15B-A2.5B-DSpark-GGUF";
        internal const string MiniCpm5LcoRepoId = "openbmb/MiniCPM5-15B-A2.5B-Q4_K_M-LCO-GGUF";
        internal const long MiniCpm5OfficialQ4Bytes = 9115883936L;
        internal const long MiniCpm5BartowskiQ4Bytes = 9775936800L;

        internal const string Loyal6gbRepoId = "LoyalAI/loyal-6gb";
        internal const string Loyal6gbPatchPath = "runtime/llama-cpp-explicit-post.patch";
        internal const string Loyal6gbLlamaCppBaseCommit = "1f1e6cb26a478c772d8d1c1d456f62ecd1a3be6c";
        internal const string Loyal6gbHadamardSignMode = "explicit-post";

        internal const string LladaLiveTypoRepoId = "inclusionAI/LLaDA3.0-Live-GUFF";
        internal const string LladaLiveWrongRepoId = "inclusionAI/LLaDA3.0-Live-GGUF";

        internal const string MiniMaxH3RepoId = "MiniMaxAI/MiniMax-H3";
        internal const string MiniMaxH3ImageRepoId = "MiniMaxAI/MiniMax-H3-Image";
        internal const string MiniMaxM31FlashRepoId = "MiniMaxAI/MiniMax-M3.1-Flash";
        internal const string MiniMaxM31WrongRepoId = "MiniMaxAI/MiniMax-M3.1";
        internal const string MiniMaxM31Notice = "Built with MiniMax M3.1-Flash";
        internal const string MiniMaxM31NoticeEmail = "api@minimax.io";

        internal const string NemoChonkNanoRepoId = "mistralai/NemoChonk-Nano-95B-A7B-Preview";
        internal const string NemoChonkNanoGgufRepoId = "ggml-org/NemoChonk-Nano-95B-A7B-Preview-GGUF";
        internal const string NemoChonkFlashRepoId = "mistralai/NemoChonk-Flash-422B-A24B-Preview";
        internal const string NemoChonkFlashGgufRepoId = "ggml-org/NemoChonk-Flash-422B-A24B-Preview-GGUF";
        internal const string NemoChonkFlashUnslothWrongRepoId = "unsloth/NemoChonk-Flash-422B-A24B-Preview-GGUF";
        internal const string Qwen38Ud35WrongRepoId = "unsloth/Qwen3.8-27B-UD3.5-GGUF";

        internal const string Hy41FlashRepoId = "tencent/Hy4.1-flash";
        internal const string Ltx25RepoId = "Lightricks/LTX-2.5";
        internal const string TinyAsrHfRepoId = "TelegramMessenger/TinyASR";
        internal const string TinyAsrGhRepo = "dkaraush/tinyasr";
        internal const string Ajax9bRepoId = "pewdsiepie/Ajax-9B-GGUF";
        internal const string DevstralSmall2RepoId = "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF";
        internal const string Qwen38FlashNextRepoId = "unsloth/Qwen3.8-Flash-Next-GGUF";

        internal const long CohereNanoExactParams = 450000000L;

        internal static readonly string[] AllowedCommercialStatusPrefixes = {
            "WATCH_ONLY",
            "READY_",
            "RECOMMENDED_",
            "ALT_",
            "LICENSE_PASS",
            "LICENSE_CONDITIONAL",
            "LICENSE_CUSTOM",
            "DEFER_",
            "REGIONAL_GATE",
            "GATED_AUTO",
            "COMMERCIAL_ALT",
            "BLOCKED_"
        };

        internal static readonly string[] BlockedLicenseSubstrings = {
            "non-commercial",
            "nc-4.0",
            "agpl"
        };

        internal static readonly string[] OpaqueLayoutPatterns = {
            "-LCO-",
            "-LCO."
        };

        internal static readonly string[] RestrictedTerritories = {
            "US",
            "EU",
            "UK",
            "KR"
        };

        internal static readonly string[] Qwen38ReasoningEffortEnum = { "xhigh", "medium", "low" };
        internal static readonly string[] Qwen4ReasoningEffortEnum = { "xhigh", "high", "low", "off" };
    }

    internal sealed class M1WatchlistFilePin
    {
        internal string Rfilename { get; set; } = "";
        internal long Bytes { get; set; }
        internal double Gib { get; set; }
        internal double GbSi { get; set; }
        internal string Sha256 { get; set; } = "";

        internal M1WatchlistFilePin Clone()
        {
            return new M1WatchlistFilePin {
                Rfilename = Rfilename ?? "",
                Bytes = Bytes,
                Gib = Gib,
                GbSi = GbSi,
                Sha256 = Sha256 ?? ""
            };
        }
    }

    internal sealed class M1WatchlistEntry
    {
        internal string RepoId { get; set; } = "";
        internal string CanonicalId { get; set; } = "";
        internal string CommitSha { get; set; } = "";
        internal string LastModified { get; set; } = "";
        internal bool Gated { get; set; }
        internal string GatedMode { get; set; }
        internal string CardLicense { get; set; }
        internal string CardLicenseName { get; set; }
        internal string GgufArch { get; set; }
        internal string ExpectedGgufArch { get; set; }
        internal int? GgufCtx { get; set; }
        internal string ConfigModelType { get; set; }
        internal string BacklogTicket { get; set; } = "";
        internal string EffectiveLicense { get; set; } = "";
        internal bool? CommercialOk { get; set; }
        internal long? RevenueCapUsd { get; set; }
        internal long? MauCap { get; set; }
        internal bool MaasRequiresCommercialLicense { get; set; }
        internal bool HostedServiceRequiresWrittenAuth { get; set; }
        internal bool CommercialNoticeEmailRequired { get; set; }
        internal bool CompetitorProductRestriction { get; set; }
        internal string MandatoryUiNotice { get; set; }
        internal string[] ExcludedTerritories { get; set; } = Array.Empty<string>();
        internal string QuantRecipe { get; set; }
        internal bool? PreserveThinkingDefault { get; set; }
        internal string[] ReasoningEffortEnum { get; set; }
        internal string ReasoningEffortDefault { get; set; }
        internal string RequiresRuntimePatch { get; set; }
        internal string HadamardSignMode { get; set; }
        internal string ToolFormat { get; set; }
        internal bool LicenseTagMissingWarning { get; set; }
        internal bool FrontmatterLicenseDrift { get; set; }
        internal string RepoTypoNote { get; set; }
        internal string PresetStatus { get; set; } = "";
        internal string BlockReason { get; set; }
        internal M1WatchlistFilePin[] Files { get; set; } = Array.Empty<M1WatchlistFilePin>();

        internal M1WatchlistEntry Clone()
        {
            return new M1WatchlistEntry {
                RepoId = RepoId,
                CanonicalId = CanonicalId,
                CommitSha = CommitSha,
                LastModified = LastModified,
                Gated = Gated,
                GatedMode = GatedMode,
                CardLicense = CardLicense,
                CardLicenseName = CardLicenseName,
                GgufArch = GgufArch,
                ExpectedGgufArch = ExpectedGgufArch,
                GgufCtx = GgufCtx,
                ConfigModelType = ConfigModelType,
                BacklogTicket = BacklogTicket,
                EffectiveLicense = EffectiveLicense,
                CommercialOk = CommercialOk,
                RevenueCapUsd = RevenueCapUsd,
                MauCap = MauCap,
                MaasRequiresCommercialLicense = MaasRequiresCommercialLicense,
                HostedServiceRequiresWrittenAuth = HostedServiceRequiresWrittenAuth,
                CommercialNoticeEmailRequired = CommercialNoticeEmailRequired,
                CompetitorProductRestriction = CompetitorProductRestriction,
                MandatoryUiNotice = MandatoryUiNotice,
                ExcludedTerritories = ExcludedTerritories != null ? (string[])ExcludedTerritories.Clone() : Array.Empty<string>(),
                QuantRecipe = QuantRecipe,
                PreserveThinkingDefault = PreserveThinkingDefault,
                ReasoningEffortEnum = ReasoningEffortEnum != null ? (string[])ReasoningEffortEnum.Clone() : null,
                ReasoningEffortDefault = ReasoningEffortDefault,
                RequiresRuntimePatch = RequiresRuntimePatch,
                HadamardSignMode = HadamardSignMode,
                ToolFormat = ToolFormat,
                LicenseTagMissingWarning = LicenseTagMissingWarning,
                FrontmatterLicenseDrift = FrontmatterLicenseDrift,
                RepoTypoNote = RepoTypoNote,
                PresetStatus = PresetStatus,
                BlockReason = BlockReason,
                Files = Files != null ? Files.Select(f => f != null ? f.Clone() : null).ToArray() : Array.Empty<M1WatchlistFilePin>()
            };
        }
    }

    internal sealed class M1WatchlistGithubRepoPin
    {
        internal string Repo { get; set; } = "";
        internal string ExpectedSpdx { get; set; } = "";
        internal string PushedAt { get; set; } = "";
        internal int StarsSnapshot { get; set; }
    }

    internal sealed class M1WatchlistManifest
    {
        internal string SchemaVersion { get; set; } = M1WatchlistConstants.SchemaVersion;
        internal M1WatchlistEntry[] Repos { get; set; } = Array.Empty<M1WatchlistEntry>();
        internal M1WatchlistGithubRepoPin[] GithubRepos { get; set; } = Array.Empty<M1WatchlistGithubRepoPin>();
    }

    internal sealed class M1WatchlistValidationOptions
    {
        internal string TerritoryIso2 { get; set; }
        internal bool CheckKnownPolicyRules { get; set; } = true;
        internal bool IsCommercialUse { get; set; }
        internal long AnnualRevenueUsd { get; set; }
        internal bool IsMaasOrHostedService { get; set; }
        internal long MonthlyActiveUsers { get; set; }
        internal bool IsCompetingProduct { get; set; }
        internal string RequestedReasoningEffort { get; set; }
    }

    internal sealed class M1WatchlistValidationResult
    {
        internal bool Valid { get; set; }
        internal string NormalizedRepoId { get; set; } = "";
        internal string PresetStatus { get; set; } = "";
        internal string EffectiveLicense { get; set; } = "";
        internal bool CommercialAllowedInRegion { get; set; }
        internal bool RegionalGateTriggered { get; set; }
        internal bool RequiresRuntimePatch { get; set; }
        internal string RecommendedAlternativeRepoId { get; set; }
        internal string[] Errors { get; set; } = Array.Empty<string>();
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string[] RequiredNotices { get; set; } = Array.Empty<string>();

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["normalized_repo_id"] = NormalizedRepoId,
                ["preset_status"] = PresetStatus,
                ["effective_license"] = EffectiveLicense,
                ["commercial_allowed_in_region"] = CommercialAllowedInRegion,
                ["regional_gate_triggered"] = RegionalGateTriggered,
                ["requires_runtime_patch"] = RequiresRuntimePatch,
                ["recommended_alternative_repo_id"] = RecommendedAlternativeRepoId,
                ["errors"] = Errors ?? Array.Empty<string>(),
                ["warnings"] = Warnings ?? Array.Empty<string>(),
                ["required_notices"] = RequiredNotices ?? Array.Empty<string>()
            };
        }
    }

    internal sealed class M1WatchlistManifestValidationResult
    {
        internal bool Valid { get; set; }
        internal int RepoCount { get; set; }
        internal int GithubRepoCount { get; set; }
        internal string[] Errors { get; set; } = Array.Empty<string>();
    }

    internal sealed class M1ReasoningEffortCheckResult
    {
        internal bool Allowed { get; set; }
        internal string ModelFamily { get; set; } = "";
        internal string NormalizedEffort { get; set; } = "";
        internal string DefaultEffort { get; set; } = "";
        internal string[] AllowedEnum { get; set; } = Array.Empty<string>();
        internal string ErrorMessage { get; set; }
    }

    internal sealed class M1ArchCheckResult
    {
        internal bool Valid { get; set; }
        internal string RepoId { get; set; } = "";
        internal string ObservedArch { get; set; } = "";
        internal string ExpectedArch { get; set; } = "";
        internal string RuntimeNote { get; set; }
        internal bool RequiresRuntimePatch { get; set; }
        internal string ErrorMessage { get; set; }
    }

    internal sealed class M1ByteCollisionDisambiguationResult
    {
        internal bool Resolved { get; set; }
        internal bool AllowedCommercial { get; set; }
        internal bool IsCollisionByteSize { get; set; }
        internal string ResolvedRepoId { get; set; }
        internal string ResolvedLicense { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string RecommendedAlternativeRepoId { get; set; }
    }

    internal sealed class M1RepoNormalizationResult
    {
        internal string InputRepoId { get; set; } = "";
        internal string NormalizedRepoId { get; set; } = "";
        internal bool IsKnownTypoOrWrongRepo { get; set; }
        internal bool CasingNormalized { get; set; }
        internal bool MissingLicenseTagWarning { get; set; }
        internal string Note { get; set; } = "";
    }

    internal sealed class M1LicenseComplianceResult
    {
        internal bool Allowed { get; set; }
        internal bool RegionalBlocked { get; set; }
        internal bool RequiresWrittenAuth { get; set; }
        internal bool RequiresEmailNotice { get; set; }
        internal bool NonCommercialBlocked { get; set; }
        internal bool GatedAutoAuthRequired { get; set; }
        internal bool FrontmatterDriftDetected { get; set; }
        internal string EffectiveLicense { get; set; } = "";
        internal string PresetStatus { get; set; } = "";
        internal string[] RequiredNotices { get; set; } = Array.Empty<string>();
        internal string[] Errors { get; set; } = Array.Empty<string>();
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string RecommendedAlternativeRepoId { get; set; }
    }

    internal sealed class M1QuantPinCheckResult
    {
        internal bool Valid { get; set; }
        internal string ExpectedQuantRecipe { get; set; } = "";
        internal long? ExpectedBytes { get; set; }
        internal double? ExpectedGib { get; set; }
        internal double? ExpectedGbSi { get; set; }
        internal string[] Errors { get; set; } = Array.Empty<string>();
    }

    internal sealed class M1WatchlistCatalogOracleService
    {
        static readonly Regex Sha256Regex = new Regex("^[0-9a-f]{64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex CommitShaRegex = new Regex("^[0-9a-f]{40}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static M1WatchlistFilePin Pin(string rfilename, long bytes, double gib, double gbSi, string sha256)
        {
            return new M1WatchlistFilePin {
                Rfilename = rfilename,
                Bytes = bytes,
                Gib = gib,
                GbSi = gbSi,
                Sha256 = sha256
            };
        }

        internal static double ComputeExpectedGib(long bytes)
        {
            return Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 4, MidpointRounding.ToEven);
        }

        internal static double ComputeExpectedGbSi(long bytes)
        {
            return Math.Round(bytes / 1000000000.0, 4, MidpointRounding.ToEven);
        }

        internal static bool IsValidSha256(string sha256)
        {
            return !string.IsNullOrEmpty(sha256) && Sha256Regex.IsMatch(sha256);
        }

        internal static bool IsValidCommitSha(string commitSha)
        {
            return !string.IsNullOrEmpty(commitSha) && CommitShaRegex.IsMatch(commitSha);
        }

        /// <summary>
        /// Returns a fresh clone of the 34 HF repos + 1 GH repo verified in watchlist_pins_2027.json.
        /// </summary>
        internal static M1WatchlistManifest GetPinnedManifest()
        {
            return new M1WatchlistManifest {
                SchemaVersion = M1WatchlistConstants.SchemaVersion,
                Repos = new[] {
                    new M1WatchlistEntry {
                        RepoId = "openbmb/MiniCPM5-15B-A2.5B-GGUF", CanonicalId = "openbmb/MiniCPM5-15B-A2.5B-GGUF",
                        CommitSha = "b88a7997e986940c7c55bb6f584ff73d2322ae66", LastModified = "2026-12-14T09:02:25.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "minicpm5_moe", ExpectedGgufArch = "minicpm5_moe",
                        GgufCtx = 524288, BacklogTicket = "M13", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        PreserveThinkingDefault = true, ToolFormat = "xml_function_cdata_no_wrapper", PresetStatus = "WATCH_ONLY",
                        Files = new[] {
                            Pin("MiniCPM5-15B-A2.5B-Q4_K_M.gguf", 9115883936L, 8.4898, 9.1159, "658e7b698a9ad0a7bd061b9a676a48c5c6acc0cf8bb98e327d6b3c8b306cf523"),
                            Pin("MiniCPM5-15B-A2.5B-Q8_0.gguf", 15971711008L, 14.8748, 15.9717, "ae49af3be3980a40dd8761b9674e73b1324ff1e51afe25044ae3480eb2180f03")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "bartowski/MiniCPM5-15B-A2.5B-GGUF", CanonicalId = "bartowski/MiniCPM5-15B-A2.5B-GGUF",
                        CommitSha = "8af4eab0f09d09d81cfcaaa5b6e6b85be3ee128a", LastModified = "2026-12-03T15:27:10.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "minicpm5_moe", ExpectedGgufArch = "minicpm5_moe",
                        GgufCtx = 524288, BacklogTicket = "M13", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        PresetStatus = "WATCH_ONLY",
                        Files = new[] {
                            Pin("MiniCPM5-15B-A2.5B-Q4_K_M.gguf", 9775936800L, 9.1046, 9.7759, "ccf8adba767a0a9ab9314379fb6f0d73ccb099e65491879b9f7386a7f6100b27"),
                            Pin("MiniCPM5-15B-A2.5B-IQ4_XS.gguf", 8630564128L, 8.0378, 8.6306, "4419482e9db71bd039420acef4249937321e772ab299e8a1e30e30a44b1ed290")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "openbmb/MiniCPM5-15B-A2.5B-DSpark-GGUF", CanonicalId = "openbmb/MiniCPM5-15B-A2.5B-DSpark-GGUF",
                        CommitSha = "fbb7871fae0a29ca526185497e6aafe15e024e99", LastModified = "2026-12-01T03:17:04.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "dflash", ExpectedGgufArch = "dflash",
                        GgufCtx = 524288, BacklogTicket = "M13", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        PresetStatus = "WATCH_ONLY",
                        Files = new[] {
                            Pin("MiniCPM5-15B-A2.5B-DSpark.gguf", 862445472L, 0.8032, 0.8624, "13841d58795d722acfe260b30f8ef2bcd7dfa83709309287d399bb7ecd46df9e")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "openbmb/MiniCPM5-15B-A2.5B-Q4_K_M-LCO-GGUF", CanonicalId = "openbmb/MiniCPM5-15B-A2.5B-Q4_K_M-LCO-GGUF",
                        CommitSha = "cddaee7311219f8c53e42d01b669d4aa2ca2b7fd", LastModified = "2026-12-14T09:06:10.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "minicpm5_moe", ExpectedGgufArch = "minicpm5_moe",
                        GgufCtx = 524288, BacklogTicket = "M13", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        PresetStatus = "BLOCKED_OPAQUE_LAYOUT",
                        BlockReason = "Proprietary/non-stock LCO packing (reject in Arcane downloader).",
                        Files = new[] {
                            Pin("MiniCPM5-15B-A2_5B-Q4_K_M-LCO.gguf", 9186770944L, 8.5558, 9.1868, "82d72ba2decf548fc9d779d58f981723cf97d8c6db65f683833fa87aff1684f7")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "LoyalAI/loyal-6gb", CanonicalId = "LoyalAI/loyal-6gb",
                        CommitSha = "5a1e0aadca6e25468146e0ef18e1f191102de693", LastModified = "2026-12-18T14:37:42.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "qwen35", ExpectedGgufArch = "qwen35",
                        GgufCtx = 262144, BacklogTicket = "M13", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        RequiresRuntimePatch = M1WatchlistConstants.Loyal6gbPatchPath,
                        HadamardSignMode = M1WatchlistConstants.Loyal6gbHadamardSignMode,
                        PresetStatus = "BLOCKED_RUNTIME_PATCH",
                        BlockReason = "Requires explicit-post Walsh-Hadamard transform + TQ1_0 kernel.",
                        Files = new[] {
                            Pin("loyal-6gb.gguf", 6163839520L, 5.7405, 6.1638, "fd6c4ab8bad7bd626b70c14fe139818b2501c54ced96130672afc01aed8ec079")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "unsloth/Qwen3.8-27B-GGUF", CanonicalId = "unsloth/Qwen3.8-27B-GGUF",
                        CommitSha = "4af51b3542f775b0a8e4b310bfb3f17e01c306c9", LastModified = "2026-11-12T02:15:52.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "qwen35", ExpectedGgufArch = "qwen35",
                        GgufCtx = 262144, ConfigModelType = "qwen3_5", BacklogTicket = "M1",
                        EffectiveLicense = "Apache-2.0", CommercialOk = true, QuantRecipe = "UD3.1",
                        PreserveThinkingDefault = true,
                        ReasoningEffortEnum = new[] { "xhigh", "medium", "low" }, ReasoningEffortDefault = "xhigh",
                        PresetStatus = "READY_WITH_TEMPLATE_FIX",
                        Files = new[] {
                            Pin("Qwen3.8-27B-UD-IQ2_XS.gguf", 7625883648L, 7.1022, 7.6259, "be3842ebaaaf8412e434ce856cb05abb0ae9033494c61bff09b289a90d7f7f8e"),
                            Pin("Qwen3.8-27B-UD-IQ3_S.gguf", 12040883104L, 11.2139, 12.0409, "d847e2c1e4aa276e4b7b8e9ad7628050e61e165d49ab995407bc36677a6f3864"),
                            Pin("Qwen3.8-27B-UD-Q4_K_XL.gguf", 17659407264L, 16.4466, 17.6594, "2a5f3565f39cf885103da591182c1266da64745737b42b452fd3e675369f1211"),
                            Pin("Qwen3.8-27B-UD-Q5_K_XL.gguf", 20976962464L, 19.5363, 20.977, "a9c4a1d9f7298dfb00c95dd83241530bc07b141ee01ec6962cd31b39d746837c"),
                            Pin("MTP/mtp-Qwen3.8-27B-Q4_0.gguf", 1369590656L, 1.2755, 1.3696, "50d9ce5a6da381bbcfb31061cf73df94a90e6faf8efeddee379a9cb8f1501c6e"),
                            Pin("mmproj-F16.gguf", 927607488L, 0.8639, 0.9276, "cbb841a9ee0636b2ec172f5bb8df2ea8dfeb01e90fe7c6126581d662a0b4e43e")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "unsloth/Qwen4-35B-A3B-GGUF", CanonicalId = "unsloth/Qwen4-35B-A3B-GGUF",
                        CommitSha = "e1bd2361e113c6445bcacb4f1f9c8b99e46a2dda", LastModified = "2026-12-29T06:20:50.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "qwen4exp", ExpectedGgufArch = "qwen4exp",
                        GgufCtx = 1048576, BacklogTicket = "M1", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        QuantRecipe = "UD3.5", PreserveThinkingDefault = true,
                        ReasoningEffortEnum = new[] { "xhigh", "high", "low", "off" }, ReasoningEffortDefault = "high",
                        PresetStatus = "READY_UD35_PINNED",
                        Files = new[] {
                            Pin("UD-IQ2_XS/Qwen4-35B-A3B-UD-IQ2_XS-00001-of-00002.gguf", 12999819360L, 12.107, 12.9998, "b8c795d710b3c5c52a2546948237c2816d2b968ac1555ff6e357e85b265fbbad"),
                            Pin("UD-IQ2_XS/Qwen4-35B-A3B-UD-IQ2_XS-00002-of-00002.gguf", 11520258240L, 10.7291, 11.5203, "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4"),
                            Pin("UD-IQ3_S/Qwen4-35B-A3B-UD-IQ3_S-00001-of-00002.gguf", 18365120608L, 17.1039, 18.3651, "2a4b83f05d1f335012f9dc1368c8ddfc7ab409d4a00361c6fe8931e075be80bf"),
                            Pin("UD-IQ3_S/Qwen4-35B-A3B-UD-IQ3_S-00002-of-00002.gguf", 11520258240L, 10.7291, 11.5203, "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4"),
                            Pin("UD-Q4_K_XL/Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf", 25096552544L, 23.373, 25.0966, "a890a0e126b81d9718d67d35f848c6e92d63d25e34984d4d2d663cedb40fd9ce"),
                            Pin("UD-Q4_K_XL/Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf", 11520258240L, 10.7291, 11.5203, "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4"),
                            Pin("UD-Q5_K_XL/Qwen4-35B-A3B-UD-Q5_K_XL-00001-of-00002.gguf", 27838636640L, 25.9268, 27.8386, "22db74d363c3e30d1c5d6aee2a73cecbf845cb4d072119bafe2b942cd26639a3"),
                            Pin("UD-Q5_K_XL/Qwen4-35B-A3B-UD-Q5_K_XL-00002-of-00002.gguf", 15360344256L, 14.3054, 15.3603, "936673997e4764f046df6db5b59875c26b2b7cd0dfeb4e369458b02bb9c2f25e"),
                            Pin("MTP/dflash-Qwen4-35B-A3B-Q4_K_M.gguf", 240357440L, 0.2239, 0.2404, "6105d5449d575c797247cd624b72fe8c36f5507d371285ce1036a902edb8b4ca"),
                            Pin("MTP/mtp-Qwen4-35B-A3B-Q4_K.gguf", 1578429920L, 1.47, 1.5784, "7f8c0bb48b83d2cb25bc97d1106c6d751a8be588ef8dd4a109b18b15e86e33aa"),
                            Pin("mmproj-F16.gguf", 899283200L, 0.8375, 0.8993, "3805de49141d2695d7d399ec67766b9f9d9b5f7b00050c1f3e78b3793be77ac6")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "CohereLabs/cohere-transcribe-2.0", CanonicalId = "CohereLabs/cohere-transcribe-2.0",
                        CommitSha = "e7a14c47621a0b2f905fe22e42f601ac0e218201", LastModified = "2026-12-14T16:53:16.000Z",
                        Gated = false, CardLicense = "apache-2.0", ConfigModelType = "cohere_asr_v2",
                        BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "WATCH_ONLY",
                        Files = new[] { Pin("model.safetensors", 4294823566L, 3.9999, 4.2948, "fa297096a0ca09110b7d21c89a8987ed5e8bfbd377809221dd45f0da11319e30") }
                    },
                    new M1WatchlistEntry {
                        RepoId = "CohereLabs/cohere-transcribe-2.0-nano", CanonicalId = "CohereLabs/cohere-transcribe-2.0-nano",
                        CommitSha = "d99838e261282b5198596c33d7a106ca66230ff0", LastModified = "2026-12-14T16:53:17.000Z",
                        Gated = false, CardLicense = "apache-2.0", ConfigModelType = "cohere_asr_v2",
                        BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "WATCH_ONLY",
                        Files = new[] { Pin("model.safetensors", 912147414L, 0.8495, 0.9121, "4b59b6cec716eb988ac7e2e519293d42c5ddd6c615f58914849508f6d2bedc14") }
                    },
                    new M1WatchlistEntry {
                        RepoId = "handy-computer/cohere-transcribe-2.0-gguf", CanonicalId = "handy-computer/cohere-transcribe-2.0-gguf",
                        CommitSha = "c5ee570b152bafdede71a08da15a10526d889209", LastModified = "2026-12-07T13:36:59.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "cohere_v2", ExpectedGgufArch = "cohere_v2",
                        BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "RECOMMENDED_ASR_HELPER",
                        Files = new[] {
                            Pin("cohere-transcribe-2.0-Q4_K_M.gguf", 1404711296L, 1.3082, 1.4047, "27ce7f9d9a69bf00353e8d69a17a4a79f070fad993a3e836ab76514589da8890"),
                            Pin("cohere-transcribe-2.0-Q8_0.gguf", 2352361856L, 2.1908, 2.3524, "5541edf296d1c2eac72aa299d653ad750dc1161c8986e1a3df560c3f1507d9ca")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "handy-computer/cohere-transcribe-2.0-nano-gguf", CanonicalId = "handy-computer/cohere-transcribe-2.0-nano-gguf",
                        CommitSha = "e964315c3683c5c767418452ccce0819f455ac11", LastModified = "2026-12-07T13:37:01.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "cohere_v2", ExpectedGgufArch = "cohere_v2",
                        BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "RECOMMENDED_ASR_HELPER",
                        Files = new[] {
                            Pin("cohere-transcribe-2.0-nano-Q4_K_M.gguf", 334728224L, 0.3117, 0.3347, "96685bb54510d43e6cd7c729d02931a232466721cc4de3cec5d5d4f3438bcf81"),
                            Pin("cohere-transcribe-2.0-nano-Q8_0.gguf", 527797280L, 0.4915, 0.5278, "2afb16bce03e75f2c25aefc3dbc0eaba8734a98a6ddb3bba50147d6b6fcbcd89")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "cstr/cohere-transcribe-2.0-nano-GGUF", CanonicalId = "cstr/cohere-transcribe-2.0-nano-GGUF",
                        CommitSha = "e6ea048e799a67d0d41085ccb48d72f34a6aaecb", LastModified = "2026-12-09T08:34:50.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "cohere-transcribe-v2", ExpectedGgufArch = "cohere-transcribe-v2",
                        BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "ALT_ARCH_KEY_WATCH",
                        Files = new[] {
                            Pin("cohere-transcribe-2-nano-q4_k.gguf", 283641920L, 0.2642, 0.2836, "8371a9b6f043166d2775094de78bf070f949959abb5739be247c5300b8deb3b6"),
                            Pin("cohere-transcribe-2-nano-q8_0.gguf", 504498240L, 0.4699, 0.5045, "190d17c4cc5eb57cea55d4b8dae41ec1c033c6f7e8a7bd1efcd526d0cc4e9037")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "ggml-org/cohere-transcribe-2.0-GGUF", CanonicalId = "ggml-org/cohere-transcribe-2.0-GGUF",
                        CommitSha = "b26fe47af11efd31155c56ae45299a56840fcfb8", LastModified = "2026-12-20T03:07:09.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "cohere_asr_v2", ExpectedGgufArch = "cohere_asr_v2",
                        GgufCtx = 4096, BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "ALT_SPLIT_MMPROJ_WATCH",
                        Files = new[] {
                            Pin("cohere-transcribe-2.0-Q8_0.gguf", 160930880L, 0.1499, 0.1609, "5f116bff673ecc27741874ee67d1a21e81afac19ea6bdf0444a49d91dbf1077b"),
                            Pin("mmproj-cohere-transcribe-2.0-Q8_0.gguf", 2105130240L, 1.9606, 2.1051, "0e454afa0be67a1bd0b9bd9ee04ddd3edaec613a0ba709d0ef9b067000b94a7a")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "ggml-org/cohere-transcribe-2.0-nano-GGUF", CanonicalId = "ggml-org/cohere-transcribe-2.0-nano-GGUF",
                        CommitSha = "b136349f147af4160b079e667e00601eda37a4a8", LastModified = "2026-12-20T03:06:15.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "cohere_asr_v2", ExpectedGgufArch = "cohere_asr_v2",
                        GgufCtx = 4096, BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "ALT_SPLIT_MMPROJ_WATCH",
                        Files = new[] {
                            Pin("cohere-transcribe-2.0-nano-Q8_0.gguf", 89564544L, 0.0834, 0.0896, "f74c2d3aad7fd4d21a35d4f073c52f773174f23f08e45714310defbc5ca711b7"),
                            Pin("mmproj-cohere-transcribe-2.0-nano-Q8_0.gguf", 383457888L, 0.3571, 0.3835, "8d63b09ac86cea21f190e35a3e7dabd0a1357499590fa9c7984c6e72c51ef90c")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "inclusionAI/LLaDA3.0-Live", CanonicalId = "inclusionAI/LLaDA3.0-Live",
                        CommitSha = "b084919936022d849b9405ed1f2bdbe54efb313f", LastModified = "2026-12-31T09:13:52.000Z",
                        Gated = false, CardLicense = "apache-2.0", BacklogTicket = "M11",
                        EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "WATCH_ONLY",
                        Files = new[] {
                            Pin("thinker/model.safetensors", 17084573056L, 15.9112, 17.0846, "9d5763673ca1294a3f8bef503757e187ac946c5349253afe876206a76d9aff9e"),
                            Pin("talker/model.safetensors", 4974588948L, 4.6329, 4.9746, "a26e94305c53343ce392ff1a4c4ed78a232a9c9fe5b0a2fe528d59bd98e3fc6d")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "inclusionAI/LLaDA3.0-Live-GUFF", CanonicalId = "inclusionAI/LLaDA3.0-Live-GUFF",
                        CommitSha = "01f2a8997a00788e06c1956914a6765f5474a80c", LastModified = "2026-12-30T09:12:28.000Z",
                        Gated = false, CardLicense = null, GgufArch = "bailingmoe3", ExpectedGgufArch = "bailingmoe3",
                        GgufCtx = 262144, BacklogTicket = "M11",
                        EffectiveLicense = "Apache-2.0 (inherited from base_model; repo missing card license tag)",
                        CommercialOk = true, LicenseTagMissingWarning = true,
                        RepoTypoNote = "Exact live HF repo is '-GUFF' (not '-GGUF', which returns 401).",
                        PresetStatus = "WATCH_ONLY_CUSTOM_AUDIO_GRAPHS",
                        Files = new[] {
                            Pin("LLaDA3.0-Live-Thinker-Q4_K_M.gguf", 5220995296L, 4.8624, 5.221, "cdc2157f327701b0a79a7f1c2f00c25b9e381649558f6acad710ff0042b7f8f3"),
                            Pin("thinker/audio.gguf", 1294632864L, 1.2057, 1.2946, "9e23df433a18ce9bd2ac28e5840ef2a527b862e23fc54d072f25f37ebd627886"),
                            Pin("talker/talker-Q5_0.gguf", 2833225920L, 2.6386, 2.8332, "4444fd7a2f34df9b4528ce2d1671d0294865e65229baa617384da90da0306c0a")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "deepseek-ai/DeepSeek-V4.1-Flash-1214", CanonicalId = "deepseek-ai/DeepSeek-V4.1-Flash-1214",
                        CommitSha = "1589ebaad349c28fa53ee02584ff0b48c1728522", LastModified = "2026-12-14T15:00:11.000Z",
                        Gated = false, CardLicense = "mit", ConfigModelType = "deepseek_v41",
                        BacklogTicket = "M10", EffectiveLicense = "MIT", CommercialOk = true, PresetStatus = "LICENSE_PASS_MIT"
                    },
                    new M1WatchlistEntry {
                        RepoId = "zai-org/GLM-5.3-Flash", CanonicalId = "zai-org/GLM-5.3-Flash",
                        CommitSha = "46a050bec13002ad29ee795c16e61cf4fa3c4a9c", LastModified = "2026-10-15T06:32:52.000Z",
                        Gated = false, CardLicense = "mit", ConfigModelType = "glm5_next",
                        BacklogTicket = "M10", EffectiveLicense = "MIT", CommercialOk = true, PresetStatus = "LICENSE_PASS_MIT"
                    },
                    new M1WatchlistEntry {
                        RepoId = "unsloth/GLM-5.3-Flash-GGUF", CanonicalId = "unsloth/GLM-5.3-Flash-GGUF",
                        CommitSha = "a38483c8cd5df544f53d70fb281afe97369d5ab6", LastModified = "2026-10-05T22:23:39.000Z",
                        Gated = false, CardLicense = "mit", GgufArch = "glm5-next", ExpectedGgufArch = "glm5-next",
                        GgufCtx = 1048576, BacklogTicket = "M10", EffectiveLicense = "MIT", CommercialOk = true,
                        PresetStatus = "LICENSE_PASS_MIT_WARN_SHARD_REWRITE",
                        Files = new[] {
                            Pin("UD-Q2_K_XL/GLM-5.3-Flash-UD-Q2_K_XL-00001-of-00004.gguf", 9429984L, 0.0088, 0.0094, "2f32eba33ebc75a715e9c85a010faac4c67542e38e8970bd961d544bfe815f9e"),
                            Pin("mmproj-F16.gguf", 1128047296L, 1.0506, 1.128, "922b809664d6a89cc1e40bfeaa63618000edc6651baf4082ce0718a784adf947")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "mistralai/NemoChonk-Nano-95B-A7B-Preview", CanonicalId = "mistralai/NemoChonk-Nano-95B-A7B-Preview",
                        CommitSha = "001e8a39c5a0559a4da5683056bcc5547f0a2a18", LastModified = "2026-12-21T09:41:08.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "mistral-5-ecosystem-open-weight-license",
                        BacklogTicket = "M3", EffectiveLicense = "Mistral 5 Ecosystem Open-Weight License (modified MIT)",
                        CommercialOk = true, RevenueCapUsd = 1000000000L, MaasRequiresCommercialLicense = true,
                        PresetStatus = "LICENSE_CONDITIONAL_1B_MAAS"
                    },
                    new M1WatchlistEntry {
                        RepoId = "ggml-org/NemoChonk-Nano-95B-A7B-Preview-GGUF", CanonicalId = "ggml-org/NemoChonk-Nano-95B-A7B-Preview-GGUF",
                        CommitSha = "f3fb9c7ea5b4f026692ac12c81666e7692a6ed2b", LastModified = "2026-12-19T10:50:10.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "mistral-5-ecosystem-open-weight-license",
                        GgufArch = "nemochonk", ExpectedGgufArch = "nemochonk", GgufCtx = 1048576,
                        BacklogTicket = "M3", EffectiveLicense = "Mistral 5 Ecosystem Open-Weight License (modified MIT)",
                        CommercialOk = true, RevenueCapUsd = 1000000000L, MaasRequiresCommercialLicense = true,
                        PresetStatus = "LICENSE_CONDITIONAL_1B_MAAS",
                        Files = new[] {
                            Pin("NemoChonk-Nano-95B-A7B-Preview-MXFP4.gguf", 53382640032L, 49.7165, 53.3826, "ddd9c24d20d8d7b0d7c0a0f20a57f547eb09296ad45817645e0c3a2baa1d6347"),
                            Pin("mtp-NemoChonk-Nano-95B-A7B-Preview-MXFP4.gguf", 3530462432L, 3.288, 3.5305, "36ce093d088dd22895b633231b15a126de621ebe18b4b9d68d5d222734b51b19"),
                            Pin("mmproj-NemoChonk-Nano-95B-A7B-Preview-Q8_0.gguf", 1827190752L, 1.7017, 1.8272, "8684b6ce25ab0206fb4fdcf61d491ad9ae9d685c5f0282b580aee67778061345")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "mistralai/NemoChonk-Flash-422B-A24B-Preview", CanonicalId = "mistralai/NemoChonk-Flash-422B-A24B-Preview",
                        CommitSha = "5941d164b2d55751022d52304750b9878eafac29", LastModified = "2026-12-18T17:04:41.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "mistral-5-ecosystem-open-weight-license",
                        BacklogTicket = "M6", EffectiveLicense = "Mistral 5 Ecosystem Open-Weight License (modified MIT)",
                        CommercialOk = true, RevenueCapUsd = 1000000000L, MaasRequiresCommercialLicense = true,
                        PresetStatus = "LICENSE_CONDITIONAL_1B_MAAS"
                    },
                    new M1WatchlistEntry {
                        RepoId = "ggml-org/NemoChonk-Flash-422B-A24B-Preview-GGUF", CanonicalId = "ggml-org/NemoChonk-Flash-422B-A24B-Preview-GGUF",
                        CommitSha = "0ae3ff0111b4c61970dbc979d863cb626a465179", LastModified = "2026-12-19T10:44:48.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "mistral-5-ecosystem-open-weight-license",
                        GgufArch = "nemochonk", ExpectedGgufArch = "nemochonk", GgufCtx = 1048576,
                        BacklogTicket = "M6", EffectiveLicense = "Mistral 5 Ecosystem Open-Weight License (modified MIT)",
                        CommercialOk = true, RevenueCapUsd = 1000000000L, MaasRequiresCommercialLicense = true,
                        PresetStatus = "LICENSE_CONDITIONAL_1B_MAAS",
                        Files = new[] {
                            Pin("NemoChonk-Flash-422B-A24B-Preview-MXFP4-00001-of-00003.gguf", 98845376256L, 92.0569, 98.8454, "b99aee8b758e19103b687a1f8404d747ce7c7a60214745b8b0235cc3b8cbc4e9"),
                            Pin("NemoChonk-Flash-422B-A24B-Preview-MXFP4-00002-of-00003.gguf", 98826193664L, 92.0391, 98.8262, "7e22b353c5f738161ba0a637bef88ecda761139e3ab076f176ceeb63828cbed6"),
                            Pin("NemoChonk-Flash-422B-A24B-Preview-MXFP4-00003-of-00003.gguf", 35673117280L, 33.2232, 35.6731, "b26ae2e422fd06e88257489a2d2ae50cda6ad30cd44469837f7098b9dd18e8b8")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "tencent/Hy4.1-flash", CanonicalId = "tencent/Hy4.1-flash",
                        CommitSha = "e08355106a4203e212bc512c809912a28d2509ff", LastModified = "2026-12-24T08:06:30.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "tencent-hy-license",
                        ConfigModelType = "hy_v4_flash", BacklogTicket = "M10",
                        EffectiveLicense = "Tencent Hy License, Version 1.0 (non-OSI Apache-2.0 derivative)",
                        CommercialOk = true, RevenueCapUsd = 50000000L, MauCap = 100000000L,
                        MaasRequiresCommercialLicense = true, PresetStatus = "DEFER_MAAS_50M"
                    },
                    new M1WatchlistEntry {
                        RepoId = "MiniMaxAI/MiniMax-H3", CanonicalId = "MiniMaxAI/MiniMax-H3",
                        CommitSha = "12253298adb81e36757eabebb81d2ba1c0cc70cc", LastModified = "2026-11-24T04:56:04.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "minimax-h3-community-license-agreement",
                        BacklogTicket = "M11", EffectiveLicense = "MiniMax H3 Community License Agreement",
                        CommercialOk = true, RevenueCapUsd = 20000000L, MandatoryUiNotice = "MiniMax H3",
                        ExcludedTerritories = new[] { "EU", "UK", "KR", "US" },
                        PresetStatus = "REGIONAL_GATE_EU_UK_KR_US"
                    },
                    new M1WatchlistEntry {
                        RepoId = "MiniMaxAI/MiniMax-H3-Image", CanonicalId = "MiniMaxAI/MiniMax-H3-Image",
                        CommitSha = "8ced60068623def5b74b4d10558117cb61d6482d", LastModified = "2026-11-16T10:00:08.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "minimax-h3-image-community-license-agreement",
                        BacklogTicket = "M11", EffectiveLicense = "MiniMax-H3-Image Community License Agreement",
                        CommercialOk = true, RevenueCapUsd = 1000000L, HostedServiceRequiresWrittenAuth = true,
                        MandatoryUiNotice = "MiniMax-H3-Image",
                        ExcludedTerritories = new[] { "EU", "UK", "KR", "US" },
                        PresetStatus = "REGIONAL_GATE_PLUS_1M_HOSTED"
                    },
                    new M1WatchlistEntry {
                        RepoId = "MiniMaxAI/MiniMax-M3.1-Flash", CanonicalId = "MiniMaxAI/MiniMax-M3.1-Flash",
                        CommitSha = "ce7f4df87d2e05262f5775f373dac4772f134041", LastModified = "2026-11-05T00:55:30.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "minimax-community",
                        ConfigModelType = "minimax_m3_vl", BacklogTicket = "M10",
                        EffectiveLicense = "MiniMax Community License", CommercialOk = true,
                        RevenueCapUsd = 20000000L, CommercialNoticeEmailRequired = true,
                        MandatoryUiNotice = M1WatchlistConstants.MiniMaxM31Notice,
                        ExcludedTerritories = Array.Empty<string>(),
                        PresetStatus = "LICENSE_CONDITIONAL_20M_NO_TERRITORY_BLOCK"
                    },
                    new M1WatchlistEntry {
                        RepoId = "Lightricks/LTX-2.5", CanonicalId = "Lightricks/LTX-2.5",
                        CommitSha = "69ecadd4932572caf956135d41cbcdbd697aa442", LastModified = "2026-11-26T10:57:37.000Z",
                        Gated = true, GatedMode = "auto", CardLicense = "other",
                        CardLicenseName = "ltx-2.x-community-license-agreement", BacklogTicket = "M11",
                        EffectiveLicense = "LTX-2.x Community License Agreement", CommercialOk = true,
                        RevenueCapUsd = 10000000L, ExcludedTerritories = new[] { "OFAC_SANCTIONED" },
                        CompetitorProductRestriction = true, PresetStatus = "GATED_AUTO_10M_ARR",
                        Files = new[] {
                            Pin("diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors", 21504034224L, 20.0272, 21.504, "c4279eeff115cbeaca494bd2183e7d768c38fe85a184dc6afbb7159157c44334"),
                            Pin("text_encoders/gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors", 15372969374L, 14.3172, 15.373, "6ce688a0aa98a5fa36a9f1e6c3f42152a498cc2b53ee8c15674c64244f91487f")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "TelegramMessenger/TinyASR", CanonicalId = "TelegramMessenger/TinyASR",
                        CommitSha = "92e3cd22052e233b2eec70f91f5fafb6ceda338b", LastModified = "2027-01-02T12:38:13.000Z",
                        Gated = false, CardLicense = "apache-2.0", BacklogTicket = "M11",
                        EffectiveLicense = "Apache-2.0", CommercialOk = true, PresetStatus = "LICENSE_PASS_APACHE2"
                    },
                    new M1WatchlistEntry {
                        RepoId = "webAI-Official/Parakeet-Air", CanonicalId = "webAI-Official/Parakeet-Air",
                        CommitSha = "d4225887c71a8339ba8d80cfe4313669153b7c5a", LastModified = "2026-11-18T18:06:11.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "webai-non-commercial-license-ver.-1.0",
                        GgufArch = "parakeet", BacklogTicket = "M11",
                        EffectiveLicense = "webAI Non-Commercial License ver. 1.0", CommercialOk = false,
                        PresetStatus = "BLOCKED_NON_COMMERCIAL",
                        BlockReason = "Non-commercial research & educational use only; use handy-computer/parakeet-tdt-0.6b-v3-gguf (CC-BY-4.0) instead.",
                        Files = new[] {
                            Pin("Parakeet-Air-Q4_K_M.gguf", 485425504L, 0.4521, 0.4854, "14c12436640ccdd6f6890e791751454728897b7494ccbc0adb4a358a290e4fdb")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "handy-computer/parakeet-tdt-0.6b-v3-gguf", CanonicalId = "handy-computer/parakeet-tdt-0.6b-v3-gguf",
                        CommitSha = "d8d8c32cb2017c57e5307767343e97870f8a7f53", LastModified = "2026-10-16T08:29:26.000Z",
                        Gated = false, CardLicense = "cc-by-4.0", GgufArch = "parakeet", ExpectedGgufArch = "parakeet",
                        BacklogTicket = "M11", EffectiveLicense = "CC-BY-4.0", CommercialOk = true,
                        PresetStatus = "COMMERCIAL_ALT_CC_BY_4",
                        Files = new[] {
                            Pin("parakeet-tdt-0.6b-v3-Q4_K_M.gguf", 485425504L, 0.4521, 0.4854, "b68557be1e3c40207fd7c4bd9d63f1d3316b963f15325bfb0cc16a8bb0ffd181"),
                            Pin("parakeet-tdt-0.6b-v3-Q8_0.gguf", 739508576L, 0.6887, 0.7395, "5859f77944efcd8eafa23a6350731960b2b55b2203df51f319665c807d802cc7")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "pewdsiepie/Ajax-9B-GGUF", CanonicalId = "pewdsiepie/Ajax-9B-GGUF",
                        CommitSha = "9b5d7f1e836ebf8c3d1061264aedfb482ced73ed", LastModified = "2027-01-01T07:12:04.000Z",
                        Gated = false, CardLicense = "apache-2.0", GgufArch = "qwen35", ExpectedGgufArch = "qwen35",
                        BacklogTicket = "DRIFT_CHECK", EffectiveLicense = "Apache-2.0", CommercialOk = true,
                        PresetStatus = "LICENSE_PASS_APACHE2",
                        Files = new[] {
                            Pin("ajax-base-Q4_K_M.gguf", 5780098720L, 5.3831, 5.7801, "0484bdb9ce47c5ffc3f2bdee86c1a7a6a91ae3b31a1563baf73d707160b63723"),
                            Pin("ajax-adapter-f32.gguf", 346260896L, 0.3225, 0.3463, "9829109f27c7cd01a9ab11e3e9a1a4d8ed1b000d776d373aad05aec43428184f"),
                            Pin("mmproj-ajax-f16.gguf", 918165440L, 0.8551, 0.9182, "c8cdf77cfff9640da21570a7cd9a520eba6385d38f4fd825a3b1a9c6dde16ec9")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF", CanonicalId = "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF",
                        CommitSha = "6e458b8add42681bfd023de5eab93637694aaf82", LastModified = "2025-12-15T10:16:01.000Z",
                        Gated = false, CardLicense = "other", GgufArch = "mistral3", ExpectedGgufArch = "mistral3",
                        GgufCtx = 393216, ConfigModelType = "mistral3", BacklogTicket = "DRIFT_CHECK",
                        EffectiveLicense = "Apache-2.0 (YAML frontmatter tag drift: 'other')", CommercialOk = true,
                        FrontmatterLicenseDrift = true, PresetStatus = "LICENSE_PASS_WITH_TAG_DRIFT_NOTE",
                        Files = new[] {
                            Pin("Devstral-Small-2-24B-Instruct-2512-UD-Q4_K_XL.gguf", 14506151072L, 13.5099, 14.5062, "b44e34b78180fc3ab1abbe1edad9f1f3926fdca10eed3bfae168b065e683f6cd"),
                            Pin("mmproj-F16.gguf", 878054048L, 0.8178, 0.8781, "236bb4f0500620164917f26749cd402485b7d749034ea817c6a2d65253b126b9")
                        }
                    },
                    new M1WatchlistEntry {
                        RepoId = "unsloth/Qwen3.8-Flash-Next-GGUF", CanonicalId = "unsloth/Qwen3.8-Flash-Next-GGUF",
                        CommitSha = "f5d175de2cf7f720d45d6064019a81fcf056e986", LastModified = "2026-11-13T10:49:42.000Z",
                        Gated = false, CardLicense = "other", CardLicenseName = "qwen-community-1.0",
                        GgufArch = "qwen4exp", ExpectedGgufArch = "qwen4exp", GgufCtx = 262144,
                        BacklogTicket = "M7_BONUS", EffectiveLicense = "qwen-community-1.0 (NOT Apache-2.0)",
                        CommercialOk = true, PresetStatus = "LICENSE_CUSTOM_QWEN_COMMUNITY_1_0"
                    }
                },
                GithubRepos = new[] {
                    new M1WatchlistGithubRepoPin {
                        Repo = M1WatchlistConstants.TinyAsrGhRepo,
                        ExpectedSpdx = "Apache-2.0",
                        PushedAt = "2027-01-02T12:26:05Z",
                        StarsSnapshot = 16782
                    }
                }
            };
        }

        // =====================================================================
        // Upstream typo / canonicalization detection
        // =====================================================================

        internal static M1RepoNormalizationResult NormalizeAndDetectRepoTypo(string repoId)
        {
            string raw = (repoId ?? "").Trim();
            var res = new M1RepoNormalizationResult {
                InputRepoId = raw,
                NormalizedRepoId = raw
            };

            if (raw.StartsWith("OpenBMB/", StringComparison.Ordinal)) {
                res.NormalizedRepoId = "openbmb/" + raw.Substring("OpenBMB/".Length);
                res.CasingNormalized = true;
                res.Note = "Canonical HF org casing is lowercase 'openbmb/'.";
            }

            if (string.Equals(raw, M1WatchlistConstants.LladaLiveWrongRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.NormalizedRepoId = M1WatchlistConstants.LladaLiveTypoRepoId;
                res.IsKnownTypoOrWrongRepo = true;
                res.MissingLicenseTagWarning = true;
                res.Note = "HTTP 401 typo: live public repo is '" + M1WatchlistConstants.LladaLiveTypoRepoId +
                           "' (-GUFF, not -GGUF), inheriting Apache-2.0 from inclusionAI/LLaDA3.0-Live.";
            } else if (string.Equals(raw, M1WatchlistConstants.LladaLiveTypoRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.NormalizedRepoId = M1WatchlistConstants.LladaLiveTypoRepoId;
                res.MissingLicenseTagWarning = true;
                res.Note = "Confirmed live upstream repo spelling '-GUFF' (card_license is null; inherits Apache-2.0 from base_model).";
            } else if (string.Equals(raw, M1WatchlistConstants.MiniMaxM31WrongRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.NormalizedRepoId = M1WatchlistConstants.MiniMaxM31FlashRepoId;
                res.IsKnownTypoOrWrongRepo = true;
                res.Note = "HTTP 401 unverified alias: canonical live repo is '" + M1WatchlistConstants.MiniMaxM31FlashRepoId + "'.";
            } else if (string.Equals(raw, M1WatchlistConstants.NemoChonkFlashUnslothWrongRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.NormalizedRepoId = M1WatchlistConstants.NemoChonkFlashGgufRepoId;
                res.IsKnownTypoOrWrongRepo = true;
                res.Note = "HTTP 401 unverified repo: use '" + M1WatchlistConstants.NemoChonkFlashGgufRepoId + "'.";
            } else if (string.Equals(raw, M1WatchlistConstants.Qwen38Ud35WrongRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.NormalizedRepoId = M1WatchlistConstants.Qwen38RepoId;
                res.IsKnownTypoOrWrongRepo = true;
                res.Note = "HTTP 401 nonexistent repo: UD3.5 is live only on '" + M1WatchlistConstants.Qwen4RepoId +
                           "'; '" + M1WatchlistConstants.Qwen38RepoId + "' remains UD3.1.";
            }

            return res;
        }

        // =====================================================================
        // Reasoning effort enum matrix validation
        // =====================================================================

        internal static M1ReasoningEffortCheckResult ValidateReasoningEffort(string repoIdOrFamily, string effort)
        {
            string id = (repoIdOrFamily ?? "").Trim().ToLowerInvariant();
            string normEffort = (effort ?? "").Trim().ToLowerInvariant();

            if (id.Contains("qwen3.8-27b") || id.Contains("qwen3_8-27b") || id.Contains("qwen38")) {
                bool ok = M1WatchlistConstants.Qwen38ReasoningEffortEnum.Contains(normEffort, StringComparer.Ordinal);
                return new M1ReasoningEffortCheckResult {
                    Allowed = ok,
                    ModelFamily = "Qwen3.8-27B",
                    NormalizedEffort = normEffort,
                    DefaultEffort = "xhigh",
                    AllowedEnum = (string[])M1WatchlistConstants.Qwen38ReasoningEffortEnum.Clone(),
                    ErrorMessage = ok ? null : "Qwen3.8-27B accepts only ('xhigh','medium','low'); '" + normEffort + "' throws in Jinja chat template."
                };
            }

            if (id.Contains("qwen4-35b-a3b") || id.Contains("qwen4_35b_a3b") || id.Contains("qwen4exp") || id == "qwen4") {
                bool ok = M1WatchlistConstants.Qwen4ReasoningEffortEnum.Contains(normEffort, StringComparer.Ordinal);
                return new M1ReasoningEffortCheckResult {
                    Allowed = ok,
                    ModelFamily = "Qwen4-35B-A3B",
                    NormalizedEffort = normEffort,
                    DefaultEffort = "high",
                    AllowedEnum = (string[])M1WatchlistConstants.Qwen4ReasoningEffortEnum.Clone(),
                    ErrorMessage = ok ? null : "Qwen4-35B-A3B accepts only ('xhigh','high','low','off'); '" + normEffort + "' throws in Jinja chat template."
                };
            }

            return new M1ReasoningEffortCheckResult {
                Allowed = false,
                ModelFamily = repoIdOrFamily ?? "",
                NormalizedEffort = normEffort,
                ErrorMessage = "Unknown Qwen reasoning_effort profile for '" + (repoIdOrFamily ?? "") + "'."
            };
        }

        // =====================================================================
        // Architecture key validation (MiniCPM5 MoE, Cohere 3-way, LoyalAI, LLaDA3.0)
        // =====================================================================

        internal static M1ArchCheckResult ValidateArchitectureKey(string repoId, string observedArch)
        {
            M1RepoNormalizationResult norm = NormalizeAndDetectRepoTypo(repoId);
            string id = norm.NormalizedRepoId;
            string lowId = id.ToLowerInvariant();
            string obs = (observedArch ?? "").Trim();

            var res = new M1ArchCheckResult {
                RepoId = id,
                ObservedArch = obs,
                Valid = true
            };

            if (lowId.Contains("minicpm5-15b-a2.5b-dspark")) {
                res.ExpectedArch = "dflash";
                res.Valid = string.Equals(obs, "dflash", StringComparison.Ordinal);
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'dflash', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("minicpm5-15b-a2.5b")) {
                res.ExpectedArch = "minicpm5_moe";
                res.Valid = string.Equals(obs, "minicpm5_moe", StringComparison.Ordinal);
                res.RuntimeNote = "Unique XML tool format <function name=\"...\"><param name=\"...\"><![CDATA[...]]></param></function> (no <tool_call> wrapper).";
                if (!res.Valid) {
                    res.ErrorMessage = string.Equals(obs, "minicpm5", StringComparison.Ordinal)
                        ? id + ": stale arch key 'minicpm5' rejected; live GGUF arch is 'minicpm5_moe'."
                        : id + ": expected gguf_arch 'minicpm5_moe', got '" + obs + "'.";
                }
                return res;
            }
            if (lowId.StartsWith("handy-computer/cohere-transcribe-2.0", StringComparison.Ordinal)) {
                res.ExpectedArch = "cohere_v2";
                res.Valid = string.Equals(obs, "cohere_v2", StringComparison.Ordinal);
                res.RuntimeNote = "Single-file transcribe.cpp format (recommended). Never mix files with ggml-org or cstr Cohere repos.";
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'cohere_v2', got '" + obs + "'.";
                return res;
            }
            if (lowId.StartsWith("ggml-org/cohere-transcribe-2.0", StringComparison.Ordinal)) {
                res.ExpectedArch = "cohere_asr_v2";
                res.Valid = string.Equals(obs, "cohere_asr_v2", StringComparison.Ordinal);
                res.RuntimeNote = "Split decoder + mmproj encoder format. Incompatible with handy-computer (cohere_v2) and cstr (cohere-transcribe-v2).";
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'cohere_asr_v2', got '" + obs + "'.";
                return res;
            }
            if (lowId.StartsWith("cstr/cohere-transcribe-2.0-nano", StringComparison.Ordinal)) {
                res.ExpectedArch = "cohere-transcribe-v2";
                res.Valid = string.Equals(obs, "cohere-transcribe-v2", StringComparison.Ordinal);
                res.RuntimeNote = "Alternate single-file nano format (450M params). Incompatible with handy-computer (cohere_v2) and ggml-org (cohere_asr_v2).";
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'cohere-transcribe-v2', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("loyal-6gb")) {
                res.ExpectedArch = "qwen35";
                res.RequiresRuntimePatch = true;
                res.Valid = string.Equals(obs, "qwen35", StringComparison.Ordinal);
                res.RuntimeNote = "Requires " + M1WatchlistConstants.Loyal6gbPatchPath +
                                  " (base " + M1WatchlistConstants.Loyal6gbLlamaCppBaseCommit +
                                  ") for prism.hadamard.sign_mode='explicit-post' + CUDA TQ1_0.";
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'qwen35', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("llada3.0-live-guff")) {
                res.ExpectedArch = "bailingmoe3";
                res.Valid = string.Equals(obs, "bailingmoe3", StringComparison.Ordinal);
                res.RuntimeNote = "Root Thinker uses bailingmoe3; speech modules require custom llada3_live_audio and llada3_live_talker graphs.";
                if (!res.Valid) res.ErrorMessage = id + ": expected root Thinker gguf_arch 'bailingmoe3', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("unsloth/qwen4-35b-a3b") || lowId.Contains("qwen3.8-flash-next")) {
                res.ExpectedArch = "qwen4exp";
                res.Valid = string.Equals(obs, "qwen4exp", StringComparison.Ordinal);
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'qwen4exp', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("unsloth/qwen3.8-27b") || lowId.Contains("ajax-9b")) {
                res.ExpectedArch = "qwen35";
                res.Valid = string.Equals(obs, "qwen35", StringComparison.Ordinal);
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'qwen35', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("unsloth/glm-5.3-flash-gguf")) {
                res.ExpectedArch = "glm5-next";
                res.Valid = string.Equals(obs, "glm5-next", StringComparison.Ordinal);
                res.RuntimeNote = "HF config model_type uses 'glm5_next' while GGUF arch uses 'glm5-next'.";
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'glm5-next', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("nemochonk-")) {
                res.ExpectedArch = "nemochonk";
                res.Valid = string.Equals(obs, "nemochonk", StringComparison.Ordinal);
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'nemochonk', got '" + obs + "'.";
                return res;
            }
            if (lowId.Contains("devstral-small-2-24b-instruct-2512")) {
                res.ExpectedArch = "mistral3";
                res.Valid = string.Equals(obs, "mistral3", StringComparison.Ordinal);
                if (!res.Valid) res.ErrorMessage = id + ": expected gguf_arch 'mistral3', got '" + obs + "'.";
                return res;
            }
            return res;
        }

        // =====================================================================
        // Exact byte-size collision guard (485,425,504 B Parakeet-Air vs TDT v3)
        // =====================================================================

        internal static M1ByteCollisionDisambiguationResult DisambiguateByIdentity(
            long byteSize,
            string sha256,
            string repoId,
            string license)
        {
            string sha = (sha256 ?? "").Trim().ToLowerInvariant();
            string repo = (repoId ?? "").Trim();
            string lic = (license ?? "").Trim().ToLowerInvariant();

            bool isCollisionSize = byteSize == M1WatchlistConstants.ParakeetCollisionBytes;
            bool hasValidSha = IsValidSha256(sha);

            // Check spoofing / exact identity whenever SHA-256 or Parakeet collision size is present.
            if (hasValidSha) {
                if (sha == M1WatchlistConstants.ParakeetAirSha256) {
                    if (!string.IsNullOrEmpty(repo) && !string.Equals(repo, M1WatchlistConstants.ParakeetAirRepoId, StringComparison.OrdinalIgnoreCase)) {
                        return new M1ByteCollisionDisambiguationResult {
                            Resolved = false,
                            AllowedCommercial = false,
                            IsCollisionByteSize = isCollisionSize,
                            ResolvedRepoId = M1WatchlistConstants.ParakeetAirRepoId,
                            ResolvedLicense = "webAI Non-Commercial License ver. 1.0",
                            ErrorCode = "SHA256_REPO_SPOOF_NC",
                            ErrorMessage = "SHA-256 matches non-commercial Parakeet-Air, contradicting claimed repo '" + repo + "'.",
                            RecommendedAlternativeRepoId = M1WatchlistConstants.ParakeetTdtRepoId
                        };
                    }
                    return new M1ByteCollisionDisambiguationResult {
                        Resolved = true,
                        AllowedCommercial = false,
                        IsCollisionByteSize = isCollisionSize,
                        ResolvedRepoId = M1WatchlistConstants.ParakeetAirRepoId,
                        ResolvedLicense = "webAI Non-Commercial License ver. 1.0",
                        ErrorCode = "BLOCKED_NON_COMMERCIAL",
                        ErrorMessage = "Parakeet-Air Q4_K_M (485,425,504 B) is non-commercial research/educational only.",
                        RecommendedAlternativeRepoId = M1WatchlistConstants.ParakeetTdtRepoId
                    };
                }
                if (sha == M1WatchlistConstants.ParakeetTdtQ4Sha256) {
                    if (!string.IsNullOrEmpty(repo) && !string.Equals(repo, M1WatchlistConstants.ParakeetTdtRepoId, StringComparison.OrdinalIgnoreCase)) {
                        return new M1ByteCollisionDisambiguationResult {
                            Resolved = false,
                            AllowedCommercial = false,
                            IsCollisionByteSize = isCollisionSize,
                            ResolvedRepoId = M1WatchlistConstants.ParakeetTdtRepoId,
                            ResolvedLicense = "CC-BY-4.0",
                            ErrorCode = "SHA256_REPO_MISMATCH",
                            ErrorMessage = "SHA-256 matches handy-computer/parakeet-tdt-0.6b-v3-gguf, contradicting claimed repo '" + repo + "'."
                        };
                    }
                    if (!string.IsNullOrEmpty(lic) && lic.Contains("non-commercial")) {
                        return new M1ByteCollisionDisambiguationResult {
                            Resolved = false,
                            AllowedCommercial = false,
                            IsCollisionByteSize = isCollisionSize,
                            ResolvedRepoId = M1WatchlistConstants.ParakeetTdtRepoId,
                            ResolvedLicense = "CC-BY-4.0",
                            ErrorCode = "SHA256_LICENSE_MISMATCH",
                            ErrorMessage = "SHA-256 matches CC-BY-4.0 parakeet-tdt-0.6b-v3, contradicting non-commercial license claim."
                        };
                    }
                    return new M1ByteCollisionDisambiguationResult {
                        Resolved = true,
                        AllowedCommercial = true,
                        IsCollisionByteSize = isCollisionSize,
                        ResolvedRepoId = M1WatchlistConstants.ParakeetTdtRepoId,
                        ResolvedLicense = "CC-BY-4.0"
                    };
                }
            }

            if (isCollisionSize) {
                // NEVER trust 485,425,504 B byte size alone!
                if (!hasValidSha) {
                    bool claimsAir = string.Equals(repo, M1WatchlistConstants.ParakeetAirRepoId, StringComparison.OrdinalIgnoreCase) ||
                                     lic.Contains("webai") || lic.Contains("non-commercial");
                    bool claimsTdt = string.Equals(repo, M1WatchlistConstants.ParakeetTdtRepoId, StringComparison.OrdinalIgnoreCase) ||
                                     lic == "cc-by-4.0";

                    if (claimsAir && claimsTdt) {
                        return new M1ByteCollisionDisambiguationResult {
                            Resolved = false,
                            AllowedCommercial = false,
                            IsCollisionByteSize = true,
                            ErrorCode = "AMBIGUOUS_COLLISION_CONFLICT",
                            ErrorMessage = "485,425,504 B collision has conflicting Parakeet-Air NC and CC-BY-4.0 identity fields.",
                            RecommendedAlternativeRepoId = M1WatchlistConstants.ParakeetTdtRepoId
                        };
                    }
                    return new M1ByteCollisionDisambiguationResult {
                        Resolved = false,
                        AllowedCommercial = false,
                        IsCollisionByteSize = true,
                        ErrorCode = "SHA256_REQUIRED_FOR_BYTE_COLLISION",
                        ErrorMessage = "485,425,504 B is shared by non-commercial Parakeet-Air and CC-BY-4.0 parakeet-tdt-0.6b-v3-gguf; SHA-256 is mandatory to disambiguate.",
                        RecommendedAlternativeRepoId = M1WatchlistConstants.ParakeetTdtRepoId
                    };
                }

                // Has valid SHA-256, but not one of the two known Parakeet hashes.
                return new M1ByteCollisionDisambiguationResult {
                    Resolved = false,
                    AllowedCommercial = false,
                    IsCollisionByteSize = true,
                    ErrorCode = "UNKNOWN_SHA256_AT_COLLISION_SIZE",
                    ErrorMessage = "Unrecognized SHA-256 for 485,425,504 B artifact; fail-closed pending manual license verification.",
                    RecommendedAlternativeRepoId = M1WatchlistConstants.ParakeetTdtRepoId
                };
            }

            if (byteSize <= 0) {
                return new M1ByteCollisionDisambiguationResult {
                    Resolved = false,
                    AllowedCommercial = false,
                    IsCollisionByteSize = false,
                    ErrorCode = "INVALID_BYTE_SIZE",
                    ErrorMessage = "Byte size must be > 0."
                };
            }

            if (!hasValidSha) {
                return new M1ByteCollisionDisambiguationResult {
                    Resolved = false,
                    AllowedCommercial = false,
                    IsCollisionByteSize = false,
                    ErrorCode = "INVALID_OR_MISSING_SHA256",
                    ErrorMessage = "A valid 64-hex lowercase SHA-256 is required; never identify models by byte size alone."
                };
            }

            return new M1ByteCollisionDisambiguationResult {
                Resolved = true,
                AllowedCommercial = !M1WatchlistConstants.BlockedLicenseSubstrings.Any(b => lic.Contains(b)),
                IsCollisionByteSize = false,
                ResolvedRepoId = repo,
                ResolvedLicense = license ?? ""
            };
        }

        // =====================================================================
        // Regional & commercial license compliance (MiniMax H3 vs M3.1-Flash, etc.)
        // =====================================================================

        internal static M1LicenseComplianceResult EvaluateRegionalAndCommercialLicense(
            string repoId,
            string territoryIso2,
            bool isCommercial,
            long annualRevenueUsd = 0L,
            bool isMaasOrHosted = false,
            long monthlyActiveUsers = 0L,
            bool isCompetingProduct = false)
        {
            M1RepoNormalizationResult norm = NormalizeAndDetectRepoTypo(repoId);
            string id = norm.NormalizedRepoId;
            string lowId = id.ToLowerInvariant();
            string terr = (territoryIso2 ?? "").Trim().ToUpperInvariant();

            var errors = new List<string>();
            var warnings = new List<string>();
            var notices = new List<string>();
            var res = new M1LicenseComplianceResult {
                Allowed = true,
                EffectiveLicense = "Unknown",
                PresetStatus = "WATCH_ONLY"
            };

            if (norm.IsKnownTypoOrWrongRepo || norm.CasingNormalized)
                warnings.Add(norm.Note);

            if (string.Equals(id, M1WatchlistConstants.ParakeetAirRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "webAI Non-Commercial License ver. 1.0";
                res.PresetStatus = "BLOCKED_NON_COMMERCIAL";
                res.NonCommercialBlocked = true;
                res.RecommendedAlternativeRepoId = M1WatchlistConstants.ParakeetTdtRepoId;
                if (isCommercial) {
                    res.Allowed = false;
                    errors.Add("Parakeet-Air is non-commercial research & educational use only; use " + M1WatchlistConstants.ParakeetTdtRepoId + " (CC-BY-4.0).");
                }
            } else if (string.Equals(id, M1WatchlistConstants.ParakeetTdtRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "CC-BY-4.0";
                res.PresetStatus = "COMMERCIAL_ALT_CC_BY_4";
                notices.Add("CC-BY-4.0 attribution required.");
            } else if (string.Equals(id, M1WatchlistConstants.MiniMaxH3RepoId, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(id, "Comfy-Org/MiniMax-H3", StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "MiniMax H3 Community License Agreement";
                res.PresetStatus = "REGIONAL_GATE_EU_UK_KR_US";
                notices.Add("MiniMax H3");
                if (M1WatchlistConstants.RestrictedTerritories.Contains(terr, StringComparer.Ordinal)) {
                    res.RegionalBlocked = true;
                    res.Allowed = false;
                    errors.Add("MiniMax-H3 excludes territory '" + terr + "' (EU/UK/KR/US banned for weights and outputs).");
                }
                if (isCommercial && annualRevenueUsd > 20000000L) {
                    res.RequiresWrittenAuth = true;
                    res.Allowed = false;
                    errors.Add("MiniMax-H3 requires written authorization above $20M/yr revenue.");
                }
            } else if (string.Equals(id, M1WatchlistConstants.MiniMaxH3ImageRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "MiniMax-H3-Image Community License Agreement";
                res.PresetStatus = "REGIONAL_GATE_PLUS_1M_HOSTED";
                notices.Add("MiniMax-H3-Image");
                if (M1WatchlistConstants.RestrictedTerritories.Contains(terr, StringComparer.Ordinal)) {
                    res.RegionalBlocked = true;
                    res.Allowed = false;
                    errors.Add("MiniMax-H3-Image excludes territory '" + terr + "' (EU/UK/KR/US banned).");
                }
                if (isCommercial && (annualRevenueUsd > 1000000L || isMaasOrHosted)) {
                    res.RequiresWrittenAuth = true;
                    res.Allowed = false;
                    errors.Add("MiniMax-H3-Image requires written authorization for >$1M annualized revenue or any 3rd-party Hosted Service.");
                }
            } else if (string.Equals(id, M1WatchlistConstants.MiniMaxM31FlashRepoId, StringComparison.OrdinalIgnoreCase)) {
                // CRITICAL CATCH #1: MiniMax-M3.1-Flash has NO US/EU/UK/KR territory block!
                res.EffectiveLicense = "MiniMax Community License";
                res.PresetStatus = "LICENSE_CONDITIONAL_20M_NO_TERRITORY_BLOCK";
                res.RegionalBlocked = false;
                notices.Add(M1WatchlistConstants.MiniMaxM31Notice);
                if (isCommercial) {
                    if (annualRevenueUsd <= 20000000L) {
                        res.RequiresEmailNotice = true;
                        notices.Add("One-time commercial notice email required: " + M1WatchlistConstants.MiniMaxM31NoticeEmail + " (<= $20M/yr).");
                    } else {
                        res.RequiresWrittenAuth = true;
                        res.Allowed = false;
                        errors.Add("MiniMax-M3.1-Flash requires written authorization above $20M/yr revenue.");
                    }
                }
            } else if (lowId.Contains("nemochonk-")) {
                res.EffectiveLicense = "Mistral 5 Ecosystem Open-Weight License (modified MIT)";
                res.PresetStatus = "LICENSE_CONDITIONAL_1B_MAAS";
                if (isCommercial && (isMaasOrHosted || annualRevenueUsd > 1000000000L)) {
                    res.RequiresWrittenAuth = true;
                    res.Allowed = false;
                    errors.Add("NemoChonk requires separate commercial license for MaaS or >$1B 12-mo aggregate revenue.");
                }
            } else if (string.Equals(id, M1WatchlistConstants.Hy41FlashRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "Tencent Hy License, Version 1.0 (non-OSI Apache-2.0 derivative)";
                res.PresetStatus = "DEFER_MAAS_50M";
                if (isCommercial && isMaasOrHosted && (annualRevenueUsd > 50000000L || monthlyActiveUsers > 100000000L)) {
                    res.RequiresWrittenAuth = true;
                    res.Allowed = false;
                    errors.Add("Hy4.1-Flash MaaS requires written license above $50M gross revenue or 100M MAU.");
                }
            } else if (string.Equals(id, M1WatchlistConstants.Ltx25RepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "LTX-2.x Community License Agreement";
                res.PresetStatus = "GATED_AUTO_10M_ARR";
                res.GatedAutoAuthRequired = true;
                warnings.Add("LTX-2.5 is gated=auto (HF token required to download).");
                if (terr == "OFAC_SANCTIONED") {
                    res.RegionalBlocked = true;
                    res.Allowed = false;
                    errors.Add("LTX-2.5 blocks OFAC / comprehensively sanctioned territories.");
                }
                if (isCommercial && (annualRevenueUsd >= 10000000L || isCompetingProduct)) {
                    res.RequiresWrittenAuth = true;
                    res.Allowed = false;
                    errors.Add("LTX-2.5 requires paid Commercial Use Agreement for >=$10M annual revenue or competing products (§18/§20).");
                }
            } else if (string.Equals(id, M1WatchlistConstants.DevstralSmall2RepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "Apache-2.0 (YAML frontmatter tag drift: 'other')";
                res.PresetStatus = "LICENSE_PASS_WITH_TAG_DRIFT_NOTE";
                res.FrontmatterDriftDetected = true;
                warnings.Add("HF card_license='other' frontmatter drift; upstream and README verify Apache-2.0.");
            } else if (string.Equals(id, M1WatchlistConstants.Qwen38FlashNextRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "qwen-community-1.0 (NOT Apache-2.0)";
                res.PresetStatus = "LICENSE_CUSTOM_QWEN_COMMUNITY_1_0";
                warnings.Add("Qwen3.8-Flash-Next uses custom qwen-community-1.0 license, NOT Apache-2.0.");
            } else if (string.Equals(id, M1WatchlistConstants.LladaLiveTypoRepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "Apache-2.0 (inherited from base_model; repo missing card license tag)";
                res.PresetStatus = "WATCH_ONLY_CUSTOM_AUDIO_GRAPHS";
                warnings.Add("LLaDA3.0-Live-GUFF omits HF card_license tag; inherits Apache-2.0 from inclusionAI/LLaDA3.0-Live.");
            } else if (lowId.Contains("deepseek-v4.1-flash-1214") || lowId.Contains("glm-5.3-flash")) {
                res.EffectiveLicense = "MIT";
                res.PresetStatus = "LICENSE_PASS_MIT";
            } else if (string.Equals(id, M1WatchlistConstants.TinyAsrHfRepoId, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(id, M1WatchlistConstants.TinyAsrGhRepo, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(id, M1WatchlistConstants.Ajax9bRepoId, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(id, M1WatchlistConstants.Qwen38RepoId, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(id, M1WatchlistConstants.Qwen4RepoId, StringComparison.OrdinalIgnoreCase)) {
                res.EffectiveLicense = "Apache-2.0";
                res.PresetStatus = "LICENSE_PASS_APACHE2";
            }

            res.RequiredNotices = notices.ToArray();
            res.Errors = errors.ToArray();
            res.Warnings = warnings.ToArray();
            return res;
        }

        // =====================================================================
        // Quantization recipe & MTP size accuracy check (Catch #2)
        // =====================================================================

        internal static M1QuantPinCheckResult EvaluateQuantAndMtpMetadata(
            string repoId,
            string quantRecipe,
            string rfilename,
            long? claimedBytes,
            double? claimedGib,
            double? claimedGbSi)
        {
            var errors = new List<string>();
            M1RepoNormalizationResult norm = NormalizeAndDetectRepoTypo(repoId);
            string id = norm.NormalizedRepoId;
            string recipe = (quantRecipe ?? "").Trim();
            string fn = (rfilename ?? "").Trim();

            var res = new M1QuantPinCheckResult {
                ExpectedQuantRecipe = ""
            };

            if (norm.IsKnownTypoOrWrongRepo && string.Equals(norm.InputRepoId, M1WatchlistConstants.Qwen38Ud35WrongRepoId, StringComparison.OrdinalIgnoreCase)) {
                errors.Add(norm.Note);
            }

            if (string.Equals(id, M1WatchlistConstants.Qwen38RepoId, StringComparison.OrdinalIgnoreCase)) {
                res.ExpectedQuantRecipe = "UD3.1";
                if (!string.IsNullOrEmpty(recipe) && recipe.IndexOf("UD3.5", StringComparison.OrdinalIgnoreCase) >= 0) {
                    errors.Add("unsloth/Qwen3.8-27B-GGUF remains UD3.1 (NOT UD3.5 as of 2027-01-02); UD3.5 shipped only on unsloth/Qwen4-35B-A3B-GGUF.");
                }
                if (string.Equals(fn, M1WatchlistConstants.Qwen38MtpFileName, StringComparison.OrdinalIgnoreCase)) {
                    res.ExpectedBytes = M1WatchlistConstants.Qwen38MtpBytes;
                    res.ExpectedGib = M1WatchlistConstants.Qwen38MtpGib;
                    res.ExpectedGbSi = M1WatchlistConstants.Qwen38MtpGbSi;
                    if (claimedBytes.HasValue && claimedBytes.Value != M1WatchlistConstants.Qwen38MtpBytes)
                        errors.Add("MTP/mtp-Qwen3.8-27B-Q4_0.gguf exact bytes mismatch: " + claimedBytes.Value + " != " + M1WatchlistConstants.Qwen38MtpBytes);
                    if (claimedGib.HasValue && (!IsFinite(claimedGib.Value) || Math.Abs(claimedGib.Value - M1WatchlistConstants.Qwen38MtpGib) > 0.0005))
                        errors.Add("MTP/mtp-Qwen3.8-27B-Q4_0.gguf GiB mismatch: " + claimedGib.Value.ToString(CultureInfo.InvariantCulture) + " != 1.2755 GiB");
                    if (claimedGbSi.HasValue && (!IsFinite(claimedGbSi.Value) || Math.Abs(claimedGbSi.Value - M1WatchlistConstants.Qwen38MtpGbSi) > 0.0005))
                        errors.Add("MTP/mtp-Qwen3.8-27B-Q4_0.gguf GB(SI) mismatch: " + claimedGbSi.Value.ToString(CultureInfo.InvariantCulture) + " != 1.3696 GB (catalog 0.682 GB is 2x stale!).");
                }
            } else if (string.Equals(id, M1WatchlistConstants.Qwen4RepoId, StringComparison.OrdinalIgnoreCase)) {
                res.ExpectedQuantRecipe = "UD3.5";
                if (!string.IsNullOrEmpty(recipe) && recipe.IndexOf("UD3.1", StringComparison.OrdinalIgnoreCase) >= 0) {
                    errors.Add("unsloth/Qwen4-35B-A3B-GGUF ships UD3.5 (not UD3.1).");
                }
            }

            if (claimedBytes.HasValue && claimedBytes.Value > 0L) {
                double expGib = ComputeExpectedGib(claimedBytes.Value);
                double expGb = ComputeExpectedGbSi(claimedBytes.Value);
                if (!res.ExpectedBytes.HasValue) res.ExpectedBytes = claimedBytes.Value;
                if (!res.ExpectedGib.HasValue) res.ExpectedGib = expGib;
                if (!res.ExpectedGbSi.HasValue) res.ExpectedGbSi = expGb;
                if (claimedGib.HasValue && (!IsFinite(claimedGib.Value) || claimedGib.Value != expGib))
                    errors.Add(fn + ": GiB mismatch " + claimedGib.Value.ToString(CultureInfo.InvariantCulture) + " != " + expGib.ToString(CultureInfo.InvariantCulture));
                if (claimedGbSi.HasValue && (!IsFinite(claimedGbSi.Value) || claimedGbSi.Value != expGb))
                    errors.Add(fn + ": GB(SI) mismatch " + claimedGbSi.Value.ToString(CultureInfo.InvariantCulture) + " != " + expGb.ToString(CultureInfo.InvariantCulture));
            }

            res.Valid = errors.Count == 0;
            res.Errors = errors.ToArray();
            return res;
        }

        static bool IsFinite(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        // =====================================================================
        // Full entry & manifest validator (1:1 parity with validate_model_watchlist.py)
        // =====================================================================

        internal M1WatchlistValidationResult ValidateEntry(
            M1WatchlistEntry entry,
            M1WatchlistValidationOptions options = null)
        {
            var opts = options ?? new M1WatchlistValidationOptions();
            var errors = new List<string>();
            var warnings = new List<string>();
            var notices = new List<string>();

            if (entry == null) {
                return new M1WatchlistValidationResult {
                    Valid = false,
                    Errors = new[] { "Watchlist entry is null." }
                };
            }

            string rid = string.IsNullOrEmpty(entry.RepoId) ? "<missing>" : entry.RepoId;
            M1RepoNormalizationResult norm = NormalizeAndDetectRepoTypo(entry.RepoId);
            if (norm.CasingNormalized)
                warnings.Add(rid + ": " + norm.Note);
            if (norm.IsKnownTypoOrWrongRepo) {
                errors.Add(rid + ": " + norm.Note);
            } else if (norm.MissingLicenseTagWarning) {
                warnings.Add(rid + ": " + norm.Note);
            }

            if (string.IsNullOrEmpty(entry.CanonicalId))
                errors.Add(rid + ": missing canonical_id");
            if (!IsValidCommitSha(entry.CommitSha))
                errors.Add(rid + ": invalid commit_sha '" + (entry.CommitSha ?? "") + "'");

            string status = entry.PresetStatus ?? "";
            if (!M1WatchlistConstants.AllowedCommercialStatusPrefixes.Any(p => status.StartsWith(p, StringComparison.Ordinal)))
                errors.Add(rid + ": unrecognized preset_status '" + status + "'");

            // Non-commercial fail-closed gate
            string effLicLow = (entry.EffectiveLicense ?? "").ToLowerInvariant();
            if (M1WatchlistConstants.BlockedLicenseSubstrings.Any(b => effLicLow.Contains(b)) && entry.CommercialOk != false)
                errors.Add(rid + ": non-commercial license must set commercial_ok=false");
            if (entry.CommercialOk == false && !status.StartsWith("BLOCKED_", StringComparison.Ordinal))
                errors.Add(rid + ": commercial_ok=false must use BLOCKED_* preset_status");

            // Opaque LCO packing fail-closed gate
            if (M1WatchlistConstants.OpaqueLayoutPatterns.Any(tok => rid.IndexOf(tok, StringComparison.Ordinal) >= 0) &&
                !status.StartsWith("BLOCKED_", StringComparison.Ordinal)) {
                errors.Add(rid + ": LCO packed repo must use BLOCKED_* preset_status");
            }

            // Regional exclusion consistency
            bool hasRestrictedTerritory = false;
            if (entry.ExcludedTerritories == null) {
                errors.Add(rid + ": excluded_territories must be non-null list");
            } else {
                hasRestrictedTerritory = entry.ExcludedTerritories.Any(
                    t => M1WatchlistConstants.RestrictedTerritories.Contains((t ?? "").ToUpperInvariant(), StringComparer.Ordinal));
                if (hasRestrictedTerritory && !status.StartsWith("REGIONAL_GATE", StringComparison.Ordinal))
                    errors.Add(rid + ": US/EU/UK/KR exclusion must use REGIONAL_GATE* preset_status");
            }

            // Runtime patch guard (LoyalAI/loyal-6gb explicit-post Hadamard)
            bool requiresPatch = !string.IsNullOrEmpty(entry.RequiresRuntimePatch);
            if (requiresPatch && status.StartsWith("READY_", StringComparison.Ordinal))
                errors.Add(rid + ": repo requiring custom runtime patch cannot be marked READY_*");

            // Reasoning effort enum validation
            if (entry.ReasoningEffortEnum != null) {
                if (entry.ReasoningEffortEnum.Length == 0) {
                    errors.Add(rid + ": reasoning_effort_enum must be non-empty list");
                } else if (!entry.ReasoningEffortEnum.Contains(entry.ReasoningEffortDefault, StringComparer.Ordinal)) {
                    errors.Add(rid + ": reasoning_effort_default '" + (entry.ReasoningEffortDefault ?? "") +
                               "' not in [" + string.Join(", ", entry.ReasoningEffortEnum) + "]");
                }
            }

            // Expected vs observed GGUF arch consistency
            if (entry.ExpectedGgufArch != null && entry.GgufArch != null &&
                !string.Equals(entry.ExpectedGgufArch, entry.GgufArch, StringComparison.Ordinal)) {
                errors.Add(rid + ": gguf_arch mismatch expected=" + entry.ExpectedGgufArch + " observed=" + entry.GgufArch);
            }

            // Audit-specific policy enforcement (all 7 catches)
            string recommendedAlt = null;
            bool regionalGateTriggered = false;
            bool commercialAllowedInRegion = entry.CommercialOk != false;

            if (opts.CheckKnownPolicyRules) {
                string lowNorm = norm.NormalizedRepoId.ToLowerInvariant();

                // Catch #1: MiniMax-M3.1-Flash must NOT carry US/EU/UK/KR territory block
                if (string.Equals(norm.NormalizedRepoId, M1WatchlistConstants.MiniMaxM31FlashRepoId, StringComparison.OrdinalIgnoreCase)) {
                    if (hasRestrictedTerritory)
                        errors.Add(rid + ": MiniMax-M3.1-Flash has NO US/EU/UK/KR territory exclusion (do not confuse with MiniMax-H3).");
                    if (!string.Equals(entry.MandatoryUiNotice, M1WatchlistConstants.MiniMaxM31Notice, StringComparison.Ordinal))
                        errors.Add(rid + ": MiniMax-M3.1-Flash requires mandatory UI notice '" + M1WatchlistConstants.MiniMaxM31Notice + "'.");
                    if (!entry.CommercialNoticeEmailRequired)
                        errors.Add(rid + ": MiniMax-M3.1-Flash requires commercial_notice_email_required=true (<= $20M/yr api@minimax.io).");
                }

                // Catch #2: Qwen3.8-27B UD3.1 vs Qwen4-35B-A3B UD3.5 + MTP 1.2755 GiB pin
                if (string.Equals(norm.NormalizedRepoId, M1WatchlistConstants.Qwen38RepoId, StringComparison.OrdinalIgnoreCase)) {
                    if (!string.IsNullOrEmpty(entry.QuantRecipe) &&
                        entry.QuantRecipe.IndexOf("UD3.5", StringComparison.OrdinalIgnoreCase) >= 0) {
                        errors.Add(rid + ": Qwen3.8-27B-GGUF is still UD3.1 (NOT UD3.5); only Qwen4-35B-A3B-GGUF ships UD3.5.");
                    }
                    if (entry.ReasoningEffortEnum != null && entry.ReasoningEffortEnum.Contains("high", StringComparer.Ordinal))
                        errors.Add(rid + ": unsloth/Qwen3.8-27B-GGUF must NOT list 'high' in reasoning_effort_enum.");
                }
                if (string.Equals(norm.NormalizedRepoId, M1WatchlistConstants.Qwen4RepoId, StringComparison.OrdinalIgnoreCase)) {
                    if (entry.ReasoningEffortEnum != null && entry.ReasoningEffortEnum.Contains("medium", StringComparer.Ordinal))
                        errors.Add(rid + ": unsloth/Qwen4-35B-A3B-GGUF must NOT list 'medium' in reasoning_effort_enum.");
                }

                // Catch #4: LoyalAI/loyal-6gb explicit-post Hadamard patch requirement
                if (string.Equals(norm.NormalizedRepoId, M1WatchlistConstants.Loyal6gbRepoId, StringComparison.OrdinalIgnoreCase)) {
                    requiresPatch = true;
                    if (string.IsNullOrEmpty(entry.RequiresRuntimePatch) || status.StartsWith("READY_", StringComparison.Ordinal))
                        errors.Add(rid + ": LoyalAI/loyal-6gb requires explicit-post Hadamard patch and cannot be marked READY_*.");
                }

                // Catch #5 & #6 & #7: Architecture key checks
                if (!string.IsNullOrEmpty(entry.GgufArch) && !norm.IsKnownTypoOrWrongRepo) {
                    M1ArchCheckResult archCheck = ValidateArchitectureKey(entry.RepoId, entry.GgufArch);
                    if (!archCheck.Valid)
                        errors.Add(archCheck.ErrorMessage);
                    else if (!string.IsNullOrEmpty(archCheck.RuntimeNote))
                        warnings.Add(archCheck.RuntimeNote);
                } else if (lowNorm.Contains("minicpm5-15b-a2.5b") && !lowNorm.Contains("dspark") &&
                           string.Equals(entry.ExpectedGgufArch, "minicpm5", StringComparison.Ordinal)) {
                    errors.Add(rid + ": expected_gguf_arch must be 'minicpm5_moe', not 'minicpm5'.");
                }

                // Requested reasoning effort check (e.g. caller passes 'high' to Qwen3.8 or 'medium' to Qwen4)
                if (!string.IsNullOrEmpty(opts.RequestedReasoningEffort)) {
                    M1ReasoningEffortCheckResult reCheck = ValidateReasoningEffort(entry.RepoId, opts.RequestedReasoningEffort);
                    if (!reCheck.Allowed)
                        errors.Add(rid + ": " + reCheck.ErrorMessage);
                }

                // License / regional territory evaluation
                if (!string.IsNullOrEmpty(opts.TerritoryIso2) || opts.IsCommercialUse || opts.IsMaasOrHostedService || opts.IsCompetingProduct) {
                    M1LicenseComplianceResult licRes = EvaluateRegionalAndCommercialLicense(
                        entry.RepoId,
                        opts.TerritoryIso2,
                        opts.IsCommercialUse,
                        opts.AnnualRevenueUsd,
                        opts.IsMaasOrHostedService,
                        opts.MonthlyActiveUsers,
                        opts.IsCompetingProduct);
                    if (licRes.RequiredNotices != null) notices.AddRange(licRes.RequiredNotices);
                    if (licRes.RegionalBlocked) regionalGateTriggered = true;
                    if (!licRes.Allowed) {
                        commercialAllowedInRegion = false;
                        errors.AddRange(licRes.Errors);
                    }
                    if (!string.IsNullOrEmpty(licRes.RecommendedAlternativeRepoId))
                        recommendedAlt = licRes.RecommendedAlternativeRepoId;
                } else if (!string.IsNullOrEmpty(entry.MandatoryUiNotice)) {
                    notices.Add(entry.MandatoryUiNotice);
                }

                if (string.Equals(norm.NormalizedRepoId, M1WatchlistConstants.ParakeetAirRepoId, StringComparison.OrdinalIgnoreCase)) {
                    recommendedAlt = M1WatchlistConstants.ParakeetTdtRepoId;
                }
            } else if (!string.IsNullOrEmpty(entry.MandatoryUiNotice)) {
                notices.Add(entry.MandatoryUiNotice);
            }

            // File byte / GiB / GB / SHA-256 math checks + byte-collision disambiguation
            if (entry.Files != null) {
                for (int i = 0; i < entry.Files.Length; i++) {
                    M1WatchlistFilePin f = entry.Files[i];
                    if (f == null) {
                        errors.Add(rid + ": null file entry");
                        continue;
                    }
                    string fn = string.IsNullOrEmpty(f.Rfilename) ? "<missing>" : f.Rfilename;
                    if (f.Bytes <= 0L) {
                        errors.Add(rid + "/" + fn + ": invalid byte count " + f.Bytes);
                    } else {
                        double expGib = ComputeExpectedGib(f.Bytes);
                        double expGb = ComputeExpectedGbSi(f.Bytes);
                        if (!IsFinite(f.Gib) || f.Gib != expGib)
                            errors.Add(rid + "/" + fn + ": GiB mismatch " + f.Gib.ToString(CultureInfo.InvariantCulture) + " != " + expGib.ToString(CultureInfo.InvariantCulture));
                        if (!IsFinite(f.GbSi) || f.GbSi != expGb)
                            errors.Add(rid + "/" + fn + ": GB(SI) mismatch " + f.GbSi.ToString(CultureInfo.InvariantCulture) + " != " + expGb.ToString(CultureInfo.InvariantCulture));
                    }

                    if (!IsValidSha256(f.Sha256))
                        errors.Add(rid + "/" + fn + ": invalid/missing SHA-256 '" + (f.Sha256 ?? "") + "'");

                    if (opts.CheckKnownPolicyRules) {
                        // Catch #2 MTP size guard
                        if (string.Equals(norm.NormalizedRepoId, M1WatchlistConstants.Qwen38RepoId, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(fn, M1WatchlistConstants.Qwen38MtpFileName, StringComparison.OrdinalIgnoreCase) &&
                            f.Bytes != M1WatchlistConstants.Qwen38MtpBytes) {
                            errors.Add(rid + "/" + fn + ": expected exact MTP size 1,369,590,656 B (1.2755 GiB), got " + f.Bytes);
                        }

                        // Catch #8 Exact byte-size collision guard (485,425,504 B)
                        if (f.Bytes == M1WatchlistConstants.ParakeetCollisionBytes) {
                            M1ByteCollisionDisambiguationResult dis = DisambiguateByIdentity(
                                f.Bytes, f.Sha256, entry.RepoId, entry.EffectiveLicense);
                            if (!dis.Resolved) {
                                errors.Add(rid + "/" + fn + ": " + dis.ErrorMessage);
                            } else if (!dis.AllowedCommercial && entry.CommercialOk == true) {
                                errors.Add(rid + "/" + fn + ": SHA-256 resolves to non-commercial Parakeet-Air, contradicting commercial_ok=true.");
                            }
                            if (!string.IsNullOrEmpty(dis.RecommendedAlternativeRepoId))
                                recommendedAlt = dis.RecommendedAlternativeRepoId;
                        }
                    }
                }
            }

            return new M1WatchlistValidationResult {
                Valid = errors.Count == 0,
                NormalizedRepoId = norm.NormalizedRepoId,
                PresetStatus = status,
                EffectiveLicense = entry.EffectiveLicense ?? "",
                CommercialAllowedInRegion = commercialAllowedInRegion,
                RegionalGateTriggered = regionalGateTriggered,
                RequiresRuntimePatch = requiresPatch,
                RecommendedAlternativeRepoId = recommendedAlt,
                Errors = errors.ToArray(),
                Warnings = warnings.Distinct(StringComparer.Ordinal).ToArray(),
                RequiredNotices = notices.Distinct(StringComparer.Ordinal).ToArray()
            };
        }

        internal M1WatchlistManifestValidationResult ValidateManifest(M1WatchlistManifest manifest)
        {
            var errors = new List<string>();
            if (manifest == null) {
                return new M1WatchlistManifestValidationResult {
                    Valid = false,
                    Errors = new[] { "Manifest is null." }
                };
            }
            if (!string.Equals(manifest.SchemaVersion, M1WatchlistConstants.SchemaVersion, StringComparison.Ordinal))
                errors.Add("unexpected schema_version: " + (manifest.SchemaVersion ?? "<null>"));
            if (manifest.Repos == null || manifest.Repos.Length == 0) {
                errors.Add("manifest.repos must be a non-empty list");
                return new M1WatchlistManifestValidationResult {
                    Valid = false,
                    RepoCount = 0,
                    GithubRepoCount = manifest.GithubRepos != null ? manifest.GithubRepos.Length : 0,
                    Errors = errors.ToArray()
                };
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var byId = new Dictionary<string, M1WatchlistEntry>(StringComparer.Ordinal);
            for (int i = 0; i < manifest.Repos.Length; i++) {
                M1WatchlistEntry entry = manifest.Repos[i];
                string rid = entry != null ? (entry.RepoId ?? "") : "";
                if (!seen.Add(rid))
                    errors.Add("duplicate repo_id: " + rid);
                else if (entry != null)
                    byId[rid] = entry;

                M1WatchlistValidationResult entryRes = ValidateEntry(entry);
                if (!entryRes.Valid)
                    errors.AddRange(entryRes.Errors);
            }

            // Explicit cross-check matching validate_model_watchlist.py
            M1WatchlistEntry q38, q4;
            if (byId.TryGetValue(M1WatchlistConstants.Qwen38RepoId, out q38) &&
                byId.TryGetValue(M1WatchlistConstants.Qwen4RepoId, out q4)) {
                if (q38.ReasoningEffortEnum != null && q38.ReasoningEffortEnum.Contains("high", StringComparer.Ordinal))
                    errors.Add("unsloth/Qwen3.8-27B-GGUF must NOT list 'high' in reasoning_effort_enum (template rejects it)");
                if (q4.ReasoningEffortEnum != null && q4.ReasoningEffortEnum.Contains("medium", StringComparer.Ordinal))
                    errors.Add("unsloth/Qwen4-35B-A3B-GGUF must NOT list 'medium' in reasoning_effort_enum (template rejects it)");
            }

            return new M1WatchlistManifestValidationResult {
                Valid = errors.Count == 0,
                RepoCount = manifest.Repos.Length,
                GithubRepoCount = manifest.GithubRepos != null ? manifest.GithubRepos.Length : 0,
                Errors = errors.ToArray()
            };
        }
    }
}
