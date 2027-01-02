using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // =========================================================================
    // M11 v1.1 Commercial-Safe Audio / Omni Registry, Collision Guard & WAV Conformance
    // Pure C# 7.3 / .NET Framework 4.x port of m11_audio_omni_compat_kit.
    // =========================================================================

    internal sealed class M11PinnedFile
    {
        internal string Rfilename { get; set; } = "";
        internal long Bytes { get; set; }
        internal double Gib { get; set; }
        internal double GbSi { get; set; }
        internal string Sha256 { get; set; } = "";
    }

    internal sealed class M11RepoEntry
    {
        internal string RepoId { get; set; } = "";
        internal string CanonicalId { get; set; } = "";
        internal string CommitSha { get; set; } = "";
        internal string LastModified { get; set; }
        internal string Gated { get; set; } = "false"; // "false" | "true" | "auto"
        internal string CardLicense { get; set; }
        internal string CardLicenseName { get; set; }
        internal string[] BaseModels { get; set; } = Array.Empty<string>();
        internal string GgufArch { get; set; }
        internal string ExpectedGgufArch { get; set; }
        internal string Category { get; set; } = "";
        internal string BacklogTicket { get; set; } = "M11";
        internal string EffectiveLicense { get; set; } = "";
        internal string CommercialVerdict { get; set; } = "UNVERIFIED";
        internal string[] PolicyTags { get; set; } = Array.Empty<string>();
        internal long? RevenueCapUsd { get; set; }
        internal string[] ExcludedTerritories { get; set; } = Array.Empty<string>();
        internal string RuntimeTarget { get; set; } = "";
        internal string InheritedLicenseFrom { get; set; }
        internal string UpstreamGithubRef { get; set; }
        internal bool IsSiliconVerified { get; set; }
        internal string ArcaneB580Speed { get; set; } = "N/A";
        internal string ArcaneB60Speed { get; set; } = "N/A";
        internal string ArcaneB70Speed { get; set; } = "N/A";
        internal string Notes { get; set; } = "";
        internal M11PinnedFile[] Files { get; set; } = Array.Empty<M11PinnedFile>();

        internal M11RepoEntry Clone()
        {
            return new M11RepoEntry {
                RepoId = RepoId,
                CanonicalId = CanonicalId,
                CommitSha = CommitSha,
                LastModified = LastModified,
                Gated = Gated,
                CardLicense = CardLicense,
                CardLicenseName = CardLicenseName,
                BaseModels = (BaseModels ?? Array.Empty<string>()).ToArray(),
                GgufArch = GgufArch,
                ExpectedGgufArch = ExpectedGgufArch,
                Category = Category,
                BacklogTicket = BacklogTicket,
                EffectiveLicense = EffectiveLicense,
                CommercialVerdict = CommercialVerdict,
                PolicyTags = (PolicyTags ?? Array.Empty<string>()).ToArray(),
                RevenueCapUsd = RevenueCapUsd,
                ExcludedTerritories = (ExcludedTerritories ?? Array.Empty<string>()).ToArray(),
                RuntimeTarget = RuntimeTarget,
                InheritedLicenseFrom = InheritedLicenseFrom,
                UpstreamGithubRef = UpstreamGithubRef,
                IsSiliconVerified = IsSiliconVerified,
                ArcaneB580Speed = ArcaneB580Speed,
                ArcaneB60Speed = ArcaneB60Speed,
                ArcaneB70Speed = ArcaneB70Speed,
                Notes = Notes,
                Files = (Files ?? Array.Empty<M11PinnedFile>())
                    .Select(f => new M11PinnedFile {
                        Rfilename = f.Rfilename,
                        Bytes = f.Bytes,
                        Gib = f.Gib,
                        GbSi = f.GbSi,
                        Sha256 = f.Sha256
                    }).ToArray()
            };
        }
    }

    internal sealed class M11CollisionPair
    {
        internal string Id { get; set; } = "";
        internal string Severity { get; set; } = "";
        internal long SharedBytes { get; set; }
        internal string Description { get; set; } = "";
        internal string SideARepoId { get; set; } = "";
        internal string SideARfilename { get; set; } = "";
        internal string SideASha256 { get; set; } = "";
        internal string SideAVerdict { get; set; }
        internal string SideBRepoId { get; set; } = "";
        internal string SideBRfilename { get; set; } = "";
        internal string SideBSha256 { get; set; } = "";
        internal string SideBVerdict { get; set; }
        internal bool IsBlockedAllowedPair { get; set; }
    }

    internal sealed class M11CohereArchSpec
    {
        internal string ArchKey { get; set; } = "";
        internal string Layout { get; set; } = "";
        internal string[] Repos { get; set; } = Array.Empty<string>();
        internal string[] CompatibleRuntimes { get; set; } = Array.Empty<string>();
    }

    internal sealed class M11RepoTypoGuard
    {
        internal string BadRepoId { get; set; } = "";
        internal int ExpectedHttpStatus { get; set; }
        internal string VerificationStatus { get; set; } = "[UNVERIFIED]";
        internal string LiveCanonicalRepoId { get; set; } = "";
        internal string Reason { get; set; } = "";
    }

    internal sealed class M11UnverifiedEndpoint
    {
        internal string RepoId { get; set; } = "";
        internal int ObservedHttpStatus { get; set; }
        internal string VerificationStatus { get; set; } = "[UNVERIFIED]";
        internal string Note { get; set; } = "";
        internal string FabricatedSha256 { get; set; }
        internal M11PinnedFile[] FabricatedFiles { get; set; }
    }

    internal sealed class M11Registry
    {
        internal string SchemaVersion { get; set; } = M11AudioOmniCompatService.SchemaVersion;
        internal M11CollisionPair[] CollisionPairs { get; set; } = Array.Empty<M11CollisionPair>();
        internal Dictionary<string, M11CohereArchSpec> CohereArchMatrix { get; set; } =
            new Dictionary<string, M11CohereArchSpec>(StringComparer.Ordinal);
        internal M11RepoTypoGuard[] RepoTypoGuards { get; set; } = Array.Empty<M11RepoTypoGuard>();
        internal M11UnverifiedEndpoint[] UnverifiedEndpoints { get; set; } = Array.Empty<M11UnverifiedEndpoint>();
        internal M11RepoEntry[] Repos { get; set; } = Array.Empty<M11RepoEntry>();

        internal M11RepoEntry FindRepo(string repoId)
        {
            if (string.IsNullOrEmpty(repoId) || Repos == null) return null;
            for (int i = 0; i < Repos.Length; i++) {
                if (string.Equals(Repos[i].RepoId, repoId, StringComparison.OrdinalIgnoreCase))
                    return Repos[i];
            }
            return null;
        }
    }

    internal sealed class M11FileIdentityResult
    {
        internal bool Allowed { get; set; }
        internal string Status { get; set; } = "";
        internal string RepoId { get; set; }
        internal string Rfilename { get; set; }
        internal long? Bytes { get; set; }
        internal string Sha256 { get; set; }
        internal string EffectiveLicense { get; set; }
        internal string[] PolicyTags { get; set; } = Array.Empty<string>();
        internal string[] Conditions { get; set; } = Array.Empty<string>();
        internal string[] CollisionIds { get; set; } = Array.Empty<string>();
        internal string Reason { get; set; } = "";
    }

    internal sealed class M11LicensePolicyResult
    {
        internal string RepoId { get; set; } = "";
        internal bool Allowed { get; set; }
        internal string Decision { get; set; } = "";
        internal string[] Reasons { get; set; } = Array.Empty<string>();
        internal string[] Conditions { get; set; } = Array.Empty<string>();
        internal string[] PolicyTags { get; set; } = Array.Empty<string>();
    }

    internal sealed class M11CohereResolvedItem
    {
        internal string Input { get; set; } = "";
        internal string ArchKey { get; set; } = "";
    }

    internal sealed class M11CohereCompatResult
    {
        internal bool Compatible { get; set; }
        internal string TargetRuntime { get; set; } = "";
        internal string[] DistinctArches { get; set; } = Array.Empty<string>();
        internal M11CohereResolvedItem[] Resolved { get; set; } = Array.Empty<M11CohereResolvedItem>();
        internal string[] Errors { get; set; } = Array.Empty<string>();
    }

    internal sealed class M11RepoTypoResult
    {
        internal string RepoId { get; set; } = "";
        internal bool IsTypo { get; set; }
        internal bool IsUpstreamTypoLive { get; set; }
        internal string VerificationStatus { get; set; } = "[UNVERIFIED]";
        internal int? ExpectedHttpStatus { get; set; }
        internal string SuggestedRepoId { get; set; }
        internal string Reason { get; set; } = "";
    }

    internal sealed class M11WavInfo
    {
        internal int AudioFormat { get; set; }
        internal int Channels { get; set; }
        internal int SampleRate { get; set; }
        internal int ByteRate { get; set; }
        internal int BlockAlign { get; set; }
        internal int BitsPerSample { get; set; }
        internal int DataBytes { get; set; }
        internal double DurationSec { get; set; }
    }

    internal sealed class M11ConformanceExchange
    {
        internal string Name { get; set; } = "";
        internal int HttpStatus { get; set; }
        internal string ResponseBody { get; set; } = "";
        internal byte[] ResponseBytes { get; set; }
        internal Dictionary<string, string> ResponseHeaders { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal string RequestAuthToken { get; set; }
    }

    internal sealed class M11ConformanceEvaluationRequest
    {
        internal string BaseUrl { get; set; } = "http://127.0.0.1:8000";
        internal string AuthToken { get; set; }
        internal string WrongProbeToken { get; set; } = "sk-wrong-probe-token-0000";
        internal M11ConformanceExchange[] Exchanges { get; set; } = Array.Empty<M11ConformanceExchange>();
    }

    internal sealed class M11ConformanceCheckResult
    {
        internal string Name { get; set; } = "";
        internal bool Passed { get; set; }
        internal int Status { get; set; }
        internal string Detail { get; set; } = "";
    }

    internal sealed class M11ConformanceReport
    {
        internal string BaseUrl { get; set; } = "";
        internal bool AuthEnabled { get; set; }
        internal int TotalChecks { get; set; }
        internal int Passed { get; set; }
        internal int Failed { get; set; }
        internal bool Ok { get; set; }
        internal M11ConformanceCheckResult[] Checks { get; set; } = Array.Empty<M11ConformanceCheckResult>();
    }

    internal sealed class M11ArtifactValidationRequest
    {
        internal string RepoId { get; set; }
        internal string Rfilename { get; set; }
        internal long? SizeBytes { get; set; }
        internal string Sha256 { get; set; }
        internal bool CommercialUse { get; set; } = true;
        internal string UserTerritory { get; set; }
        internal long? AnnualRevenueUsd { get; set; }
        internal bool HostedService { get; set; }
        internal string[] CohereItems { get; set; }
        internal string TargetRuntime { get; set; } = "transcribe.cpp";
    }

    internal sealed class M11ArtifactValidationResult
    {
        internal bool Allowed { get; set; }
        internal string Status { get; set; } = "";
        internal M11RepoTypoResult RepoCheck { get; set; }
        internal M11FileIdentityResult FileCheck { get; set; }
        internal M11LicensePolicyResult PolicyCheck { get; set; }
        internal M11CohereCompatResult CohereCheck { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string[] Errors { get; set; } = Array.Empty<string>();
    }

    internal static class M11AudioOmniCompatService
    {
        internal const string SchemaVersion = "arcane.m11.audio_registry.v1";
        internal const string AllowedHfHost = "huggingface.co";
        internal const int MaxRedirects = 3;
        internal const int MaxApiBodyBytes = 4 * 1024 * 1024;
        internal const int DefaultSampleRate = 24000;
        internal const int MinSampleRate = 8000;
        internal const int MaxSampleRate = 96000;
        internal const double MinAudioDurationS = 0.05;
        internal const double MaxAudioDurationS = 60.0;
        internal const long ParakeetCollisionBytes = 485425504L;
        internal const long Ltx25CollisionBytes = 21504034224L;
        internal const long F5TtsCollisionBytes = 1348435761L;

        static readonly Regex Sha256Re = new Regex(@"^[0-9a-f]{64}$", RegexOptions.Compiled);
        static readonly Regex CommitRe = new Regex(@"^[0-9a-f]{40}$", RegexOptions.Compiled);
        static readonly Regex RepoIdRe = new Regex(@"^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$", RegexOptions.Compiled);
        static readonly Regex ControlCharRe = new Regex(@"[\x00-\x1f\x7f-\x9f]", RegexOptions.Compiled);
        static readonly Regex OpaqueLcoRe = new Regex(@"(^|/)LCO-|[-_]LCO[-.]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BearerRe = new Regex(@"(?i)(Bearer\s+)[A-Za-z0-9._~+/=-]+", RegexOptions.Compiled);
        static readonly Regex SkTokenRe = new Regex(@"\bsk-[A-Za-z0-9_\-]{8,}\b", RegexOptions.Compiled);

        internal static readonly HashSet<string> AllowedVerdicts = new HashSet<string>(StringComparer.Ordinal) {
            "ALLOW", "ALLOW_WITH_CONDITIONS", "BLOCK_NC", "REGIONAL_GATE", "REVIEW_REQUIRED", "UNVERIFIED"
        };
        internal static readonly HashSet<string> AllowedPolicyTags = new HashSet<string>(StringComparer.Ordinal) {
            "commercial_safe", "nc_blocked", "revenue_cap", "territory_excluded", "gated_auto",
            "retired_unmaintained", "license_ambiguity", "inherited_license", "custom_graphs_required",
            "lco_sibling_present", "repo_typo_live", "attribution_required", "branding_required",
            "non_compete_clause", "unverified_endpoint"
        };
        internal static readonly HashSet<string> HighRiskTerritories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "EU", "UK", "KR", "US"
        };
        internal static readonly HashSet<string> ExpectedCohereKeys = new HashSet<string>(StringComparer.Ordinal) {
            "cohere_v2", "cohere_asr_v2", "cohere-transcribe-v2"
        };

        static readonly Dictionary<string, int> VerdictRank = new Dictionary<string, int>(StringComparer.Ordinal) {
            ["BLOCK_NC"] = 5,
            ["REGIONAL_GATE"] = 4,
            ["REVIEW_REQUIRED"] = 3,
            ["UNVERIFIED"] = 2,
            ["ALLOW_WITH_CONDITIONS"] = 1,
            ["ALLOW"] = 0
        };

        internal static M11Registry BuildDefaultRegistry()
        {
            return new M11Registry {
                SchemaVersion = SchemaVersion,
                CollisionPairs = new[] {
                new M11CollisionPair { Id = "parakeet_air_vs_tdt_v3_q4_k_m", Severity = "CRITICAL_CROSS_LICENSE", SharedBytes = 485425504L, Description = "Exact byte-size collision (485,425,504 B) between non-commercial webAI Parakeet-Air and CC-BY-4.0 Parakeet TDT 0.6B v3 Q4_K_M. size_bytes alone is NEVER accepted.", SideARepoId = "webAI-Official/Parakeet-Air", SideARfilename = "Parakeet-Air-Q4_K_M.gguf", SideASha256 = "14c12436640ccdd6f6890e791751454728897b7494ccbc0adb4a358a290e4fdb", SideAVerdict = "BLOCK_NC", SideBRepoId = "handy-computer/parakeet-tdt-0.6b-v3-gguf", SideBRfilename = "parakeet-tdt-0.6b-v3-Q4_K_M.gguf", SideBSha256 = "b68557be1e3c40207fd7c4bd9d63f1d3316b963f15325bfb0cc16a8bb0ffd181", SideBVerdict = "ALLOW_WITH_CONDITIONS", IsBlockedAllowedPair = true },
                new M11CollisionPair { Id = "ltx25_distilled_vs_dev_int8_convrot", Severity = "WEIGHT_VARIANT_COLLISION", SharedBytes = 21504034224L, Description = "LTX-2.5 distilled and dev int8-convrot checkpoints share identical 21,504,034,224 B size with distinct SHA-256 digests.", SideARepoId = "Lightricks/LTX-2.5", SideARfilename = "diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors", SideASha256 = "c4279eeff115cbeaca494bd2183e7d768c38fe85a184dc6afbb7159157c44334", SideAVerdict = null, SideBRepoId = "Lightricks/LTX-2.5", SideBRfilename = "diffusion_models/ltx-2.5-22b-dev-transformer-comfy-int8-convrot.safetensors", SideBSha256 = "2edbdb4465cd6c3b532cd67a31ddb38a63e97dcad20be3729675e2a4e8caf92b", SideBVerdict = null, IsBlockedAllowedPair = false },
                new M11CollisionPair { Id = "f5_tts_v1_base_vs_no_zero_init", Severity = "BLOCKED_VARIANT_COLLISION", SharedBytes = 1348435761L, Description = "Both F5-TTS v1 safetensors variants share 1,348,435,761 B size and distinct SHA-256 digests; both are CC-BY-NC-4.0 blocked.", SideARepoId = "SWivid/F5-TTS", SideARfilename = "F5TTS_v1_Base/model_1250000.safetensors", SideASha256 = "670900fd14e6c458b95da6e9ed317cdb20dbaf7a1c02ac06a05475a9d32b6a38", SideAVerdict = null, SideBRepoId = "SWivid/F5-TTS", SideBRfilename = "F5TTS_v1_Base_no_zero_init/model_1250000.safetensors", SideBSha256 = "790d5b83e2afea3cc879fabfed58b2b4da214c882ef34513adfed82684a4c47f", SideBVerdict = null, IsBlockedAllowedPair = false },
                },
                CohereArchMatrix = new Dictionary<string, M11CohereArchSpec>(StringComparer.Ordinal) {
                    ["cohere_v2"] = new M11CohereArchSpec {
                        ArchKey = "cohere_v2",
                        Layout = "single_file",
                        Repos = new[] {
                            "handy-computer/cohere-transcribe-2.0-gguf",
                            "handy-computer/cohere-transcribe-2.0-nano-gguf"
                        },
                        CompatibleRuntimes = new[] { "transcribe.cpp" }
                    },
                    ["cohere_asr_v2"] = new M11CohereArchSpec {
                        ArchKey = "cohere_asr_v2",
                        Layout = "split_decoder_plus_mmproj",
                        Repos = new[] {
                            "ggml-org/cohere-transcribe-2.0-GGUF",
                            "ggml-org/cohere-transcribe-2.0-nano-GGUF"
                        },
                        CompatibleRuntimes = new[] { "llama.cpp-split-mmproj" }
                    },
                    ["cohere-transcribe-v2"] = new M11CohereArchSpec {
                        ArchKey = "cohere-transcribe-v2",
                        Layout = "single_file",
                        Repos = new[] { "cstr/cohere-transcribe-2.0-nano-GGUF" },
                        CompatibleRuntimes = new[] { "alt-cohere-transcribe-v2" }
                    }
                },
                RepoTypoGuards = new[] {
                    new M11RepoTypoGuard {
                        BadRepoId = "inclusionAI/LLaDA3.0-Live-GGUF",
                        ExpectedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        LiveCanonicalRepoId = "inclusionAI/LLaDA3.0-Live-GUFF",
                        Reason = "Upstream published the GGUF repo with a literal '-GUFF' typo; '-GGUF' returns HTTP 401. Note '-GUFF' lacks card license metadata and inherits Apache-2.0 from inclusionAI/LLaDA3.0-Live."
                    },
                    new M11RepoTypoGuard {
                        BadRepoId = "ResembleAI/chatterbox-v3",
                        ExpectedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        LiveCanonicalRepoId = "ResembleAI/chatterbox",
                        Reason = "No standalone ResembleAI/chatterbox-v3 repo exists (HTTP 401). v3 safetensors (s3gen_v3.safetensors, t3_mtl23ls_v3.safetensors) live inside ResembleAI/chatterbox (MIT, retired Aug 2026)."
                    },
                    new M11RepoTypoGuard {
                        BadRepoId = "ResembleAI/chatterbox-multilingual",
                        ExpectedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        LiveCanonicalRepoId = "ResembleAI/chatterbox",
                        Reason = "Standalone multilingual repo returns HTTP 401; multilingual v3 weights live inside ResembleAI/chatterbox."
                    },
                    new M11RepoTypoGuard {
                        BadRepoId = "canopyai/orpheus-3b-0.1-ft",
                        ExpectedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        LiveCanonicalRepoId = "canopylabs/orpheus-3b-0.1-ft",
                        Reason = "Org slug is 'canopylabs', not 'canopyai' (HTTP 401). Note live repo is gated=auto with Llama 3.2 license ambiguity."
                    }
                },
                UnverifiedEndpoints = new[] {
                    new M11UnverifiedEndpoint {
                        RepoId = "inclusionAI/LLaDA3.0-Live-GGUF",
                        ObservedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        Note = "Repo typo; real repo is inclusionAI/LLaDA3.0-Live-GUFF."
                    },
                    new M11UnverifiedEndpoint {
                        RepoId = "ResembleAI/chatterbox-v3",
                        ObservedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        Note = "v3 files live inside ResembleAI/chatterbox; standalone repo does not exist publicly."
                    },
                    new M11UnverifiedEndpoint {
                        RepoId = "ResembleAI/chatterbox-multilingual",
                        ObservedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        Note = "Use ResembleAI/chatterbox (retired Aug 2026)."
                    },
                    new M11UnverifiedEndpoint {
                        RepoId = "canopyai/orpheus-3b-0.1-ft",
                        ObservedHttpStatus = 401,
                        VerificationStatus = "[UNVERIFIED]",
                        Note = "Org typo; real org is canopylabs/orpheus-3b-0.1-ft."
                    }
                },
                Repos = new[] {
                new M11RepoEntry { RepoId = "webAI-Official/Parakeet-Air", CanonicalId = "webAI-Official/Parakeet-Air", CommitSha = "d4225887c71a8339ba8d80cfe4313669153b7c5a", LastModified = "2026-11-18T18:06:11.000Z", Gated = "false", CardLicense = "other", CardLicenseName = "webai-non-commercial-license-ver.-1.0", BaseModels = new[] { "nvidia/parakeet-tdt-0.6b-v3" }, GgufArch = "parakeet", ExpectedGgufArch = "parakeet", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "webAI Non-Commercial License ver. 1.0", CommercialVerdict = "BLOCK_NC", PolicyTags = new[] { "nc_blocked" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "blocked", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "HARD BLOCK: non-commercial only (sec 3.3). Exact 485,425,504 B size collision with CC-BY-4.0 parakeet-tdt-0.6b-v3-Q4_K_M.gguf; MUST discriminate by SHA-256.", Files = new[] { new M11PinnedFile { Rfilename = "Parakeet-Air-Q4_K_M.gguf", Bytes = 485425504L, Gib = 0.4521, GbSi = 0.4854, Sha256 = "14c12436640ccdd6f6890e791751454728897b7494ccbc0adb4a358a290e4fdb" } } },
                new M11RepoEntry { RepoId = "handy-computer/parakeet-tdt-0.6b-v3-gguf", CanonicalId = "handy-computer/parakeet-tdt-0.6b-v3-gguf", CommitSha = "d8d8c32cb2017c57e5307767343e97870f8a7f53", LastModified = "2026-10-16T08:29:26.000Z", Gated = "false", CardLicense = "cc-by-4.0", CardLicenseName = null, BaseModels = new[] { "nvidia/parakeet-tdt-0.6b-v3" }, GgufArch = "parakeet", ExpectedGgufArch = "parakeet", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "CC-BY-4.0", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe", "attribution_required" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Commercial-safe CC-BY-4.0 alternative (attribution required). Q4_K_M shares exact 485,425,504 B size with blocked Parakeet-Air; verify SHA-256 b68557be...!", Files = new[] { new M11PinnedFile { Rfilename = "parakeet-tdt-0.6b-v3-Q4_K_M.gguf", Bytes = 485425504L, Gib = 0.4521, GbSi = 0.4854, Sha256 = "b68557be1e3c40207fd7c4bd9d63f1d3316b963f15325bfb0cc16a8bb0ffd181" }, new M11PinnedFile { Rfilename = "parakeet-tdt-0.6b-v3-Q8_0.gguf", Bytes = 739508576L, Gib = 0.6887, GbSi = 0.7395, Sha256 = "5859f77944efcd8eafa23a6350731960b2b55b2203df51f319665c807d802cc7" } } },
                new M11RepoEntry { RepoId = "TelegramMessenger/TinyASR", CanonicalId = "TelegramMessenger/TinyASR", CommitSha = "92e3cd22052e233b2eec70f91f5fafb6ceda338b", LastModified = "2027-01-02T12:38:13.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "tinyasr-cpu", InheritedLicenseFrom = null, UpstreamGithubRef = "https://github.com/dkaraush/tinyasr", IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Relicensed from GPL-3.0 to Apache-2.0 (Dec 29, 2026); zero-VRAM CPU fallback. Silero VAD dependency is MIT.", Files = new[] { new M11PinnedFile { Rfilename = "checkpoints/float32/en-es-it-pt/eou_head.dequantized.safetensors", Bytes = 1001368L, Gib = 0.0009, GbSi = 0.001, Sha256 = "1ef032447773da379a00fefba5735dfa91a96acd742bc804aa8c569a95517e67" }, new M11PinnedFile { Rfilename = "checkpoints/float32/en-es-it-pt/model.safetensors", Bytes = 263823856L, Gib = 0.2457, GbSi = 0.2638, Sha256 = "d1e1800a1db4a6ea9c4d1f019bc933efa05076c44087b348a7c77e1a2bc85532" } } },
                new M11RepoEntry { RepoId = "handy-computer/cohere-transcribe-2.0-gguf", CanonicalId = "handy-computer/cohere-transcribe-2.0-gguf", CommitSha = "c5ee570b152bafdede71a08da15a10526d889209", LastModified = "2026-12-07T13:36:59.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "CohereLabs/cohere-transcribe-2.0" }, GgufArch = "cohere_v2", ExpectedGgufArch = "cohere_v2", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Recommended single-file Cohere Transcribe 2.0 (2B) for transcribe.cpp (arch=cohere_v2). Do NOT mix with ggml-org (cohere_asr_v2) or cstr (cohere-transcribe-v2).", Files = new[] { new M11PinnedFile { Rfilename = "cohere-transcribe-2.0-Q4_K_M.gguf", Bytes = 1404711296L, Gib = 1.3082, GbSi = 1.4047, Sha256 = "27ce7f9d9a69bf00353e8d69a17a4a79f070fad993a3e836ab76514589da8890" }, new M11PinnedFile { Rfilename = "cohere-transcribe-2.0-Q8_0.gguf", Bytes = 2352361856L, Gib = 2.1908, GbSi = 2.3524, Sha256 = "5541edf296d1c2eac72aa299d653ad750dc1161c8986e1a3df560c3f1507d9ca" } } },
                new M11RepoEntry { RepoId = "handy-computer/cohere-transcribe-2.0-nano-gguf", CanonicalId = "handy-computer/cohere-transcribe-2.0-nano-gguf", CommitSha = "e964315c3683c5c767418452ccce0819f455ac11", LastModified = "2026-12-07T13:37:01.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "CohereLabs/cohere-transcribe-2.0-nano" }, GgufArch = "cohere_v2", ExpectedGgufArch = "cohere_v2", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Recommended single-file Cohere Transcribe 2.0 Nano (450M params) for transcribe.cpp (arch=cohere_v2).", Files = new[] { new M11PinnedFile { Rfilename = "cohere-transcribe-2.0-nano-Q4_K_M.gguf", Bytes = 334728224L, Gib = 0.3117, GbSi = 0.3347, Sha256 = "96685bb54510d43e6cd7c729d02931a232466721cc4de3cec5d5d4f3438bcf81" }, new M11PinnedFile { Rfilename = "cohere-transcribe-2.0-nano-Q8_0.gguf", Bytes = 527797280L, Gib = 0.4915, GbSi = 0.5278, Sha256 = "2afb16bce03e75f2c25aefc3dbc0eaba8734a98a6ddb3bba50147d6b6fcbcd89" } } },
                new M11RepoEntry { RepoId = "cstr/cohere-transcribe-2.0-nano-GGUF", CanonicalId = "cstr/cohere-transcribe-2.0-nano-GGUF", CommitSha = "e6ea048e799a67d0d41085ccb48d72f34a6aaecb", LastModified = "2026-12-09T08:34:50.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "CohereLabs/cohere-transcribe-2.0-nano" }, GgufArch = "cohere-transcribe-v2", ExpectedGgufArch = "cohere-transcribe-v2", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "alt-cohere-transcribe-v2", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Alternate incompatible GGUF arch key 'cohere-transcribe-v2' (single-file). Incompatible with transcribe.cpp 'cohere_v2' and ggml-org 'cohere_asr_v2'.", Files = new[] { new M11PinnedFile { Rfilename = "cohere-transcribe-2-nano-q4_k.gguf", Bytes = 283641920L, Gib = 0.2642, GbSi = 0.2836, Sha256 = "8371a9b6f043166d2775094de78bf070f949959abb5739be247c5300b8deb3b6" }, new M11PinnedFile { Rfilename = "cohere-transcribe-2-nano-q8_0.gguf", Bytes = 504498240L, Gib = 0.4699, GbSi = 0.5045, Sha256 = "190d17c4cc5eb57cea55d4b8dae41ec1c033c6f7e8a7bd1efcd526d0cc4e9037" } } },
                new M11RepoEntry { RepoId = "ggml-org/cohere-transcribe-2.0-GGUF", CanonicalId = "ggml-org/cohere-transcribe-2.0-GGUF", CommitSha = "b26fe47af11efd31155c56ae45299a56840fcfb8", LastModified = "2026-12-20T03:07:09.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "CohereLabs/cohere-transcribe-2.0" }, GgufArch = "cohere_asr_v2", ExpectedGgufArch = "cohere_asr_v2", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "llama.cpp-split-mmproj", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Alternate incompatible split decoder+mmproj GGUF arch key 'cohere_asr_v2'. Cannot be swapped with handy-computer 'cohere_v2'.", Files = new[] { new M11PinnedFile { Rfilename = "cohere-transcribe-2.0-Q8_0.gguf", Bytes = 160930880L, Gib = 0.1499, GbSi = 0.1609, Sha256 = "5f116bff673ecc27741874ee67d1a21e81afac19ea6bdf0444a49d91dbf1077b" }, new M11PinnedFile { Rfilename = "mmproj-cohere-transcribe-2.0-Q8_0.gguf", Bytes = 2105130240L, Gib = 1.9606, GbSi = 2.1051, Sha256 = "0e454afa0be67a1bd0b9bd9ee04ddd3edaec613a0ba709d0ef9b067000b94a7a" } } },
                new M11RepoEntry { RepoId = "ggml-org/cohere-transcribe-2.0-nano-GGUF", CanonicalId = "ggml-org/cohere-transcribe-2.0-nano-GGUF", CommitSha = "b136349f147af4160b079e667e00601eda37a4a8", LastModified = "2026-12-20T03:06:15.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "CohereLabs/cohere-transcribe-2.0-nano" }, GgufArch = "cohere_asr_v2", ExpectedGgufArch = "cohere_asr_v2", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "llama.cpp-split-mmproj", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Alternate incompatible split decoder+mmproj GGUF arch key 'cohere_asr_v2' (Nano 450M).", Files = new[] { new M11PinnedFile { Rfilename = "cohere-transcribe-2.0-nano-Q8_0.gguf", Bytes = 89564544L, Gib = 0.0834, GbSi = 0.0896, Sha256 = "f74c2d3aad7fd4d21a35d4f073c52f773174f23f08e45714310defbc5ca711b7" }, new M11PinnedFile { Rfilename = "mmproj-cohere-transcribe-2.0-nano-Q8_0.gguf", Bytes = 383457888L, Gib = 0.3571, GbSi = 0.3835, Sha256 = "8d63b09ac86cea21f190e35a3e7dabd0a1357499590fa9c7984c6e72c51ef90c" } } },
                new M11RepoEntry { RepoId = "CohereLabs/cohere-transcribe-2.0", CanonicalId = "CohereLabs/cohere-transcribe-2.0", CommitSha = "e7a14c47621a0b2f905fe22e42f601ac0e218201", LastModified = "2026-12-14T16:53:16.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transformers-or-vllm", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Upstream 2B safetensors base checkpoint (Apache-2.0).", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 4294823566L, Gib = 3.9999, GbSi = 4.2948, Sha256 = "fa297096a0ca09110b7d21c89a8987ed5e8bfbd377809221dd45f0da11319e30" } } },
                new M11RepoEntry { RepoId = "CohereLabs/cohere-transcribe-2.0-nano", CanonicalId = "CohereLabs/cohere-transcribe-2.0-nano", CommitSha = "d99838e261282b5198596c33d7a106ca66230ff0", LastModified = "2026-12-14T16:53:17.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transformers-or-vllm", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Upstream Nano (450M) safetensors base checkpoint (Apache-2.0).", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 912147414L, Gib = 0.8495, GbSi = 0.9121, Sha256 = "4b59b6cec716eb988ac7e2e519293d42c5ddd6c615f58914849508f6d2bedc14" } } },
                new M11RepoEntry { RepoId = "handy-computer/Qwen3-ASR-1.7B-gguf", CanonicalId = "handy-computer/Qwen3-ASR-1.7B-gguf", CommitSha = "0e0a596e3959c3f3f2ab7d443a5b6f0f4a4bba6f", LastModified = "2026-10-16T08:29:43.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "Qwen/Qwen3-ASR-1.7B" }, GgufArch = "qwen3_asr", ExpectedGgufArch = "qwen3_asr", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Top multilingual ASR helper (Apache-2.0, 52 languages/dialects, arch=qwen3_asr).", Files = new[] { new M11PinnedFile { Rfilename = "Qwen3-ASR-1.7B-Q4_K_M.gguf", Bytes = 1319830496L, Gib = 1.2292, GbSi = 1.3198, Sha256 = "b7afe3674f653fa84f712ed2440353c6e7cf7f93697fef76b05a26538b24844e" }, new M11PinnedFile { Rfilename = "Qwen3-ASR-1.7B-Q8_0.gguf", Bytes = 2185030624L, Gib = 2.035, GbSi = 2.185, Sha256 = "9a0d81792dfea2d5f278b8a63deb3ea6e02139ce42c2301f32ea19c4f77526b7" } } },
                new M11RepoEntry { RepoId = "handy-computer/Qwen3-ASR-0.6B-gguf", CanonicalId = "handy-computer/Qwen3-ASR-0.6B-gguf", CommitSha = "7e7c69a577fa2725dfedbe34b5e999336e30a19b", LastModified = "2026-10-16T08:29:36.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "Qwen/Qwen3-ASR-0.6B" }, GgufArch = "qwen3_asr", ExpectedGgufArch = "qwen3_asr", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Compact multilingual ASR helper (Apache-2.0, arch=qwen3_asr).", Files = new[] { new M11PinnedFile { Rfilename = "Qwen3-ASR-0.6B-Q4_K_M.gguf", Bytes = 589560480L, Gib = 0.5491, GbSi = 0.5896, Sha256 = "5b58f32a58ffa2c8783e0b0963485623e286e6272d953dfc9e28bc3447dee0c0" }, new M11PinnedFile { Rfilename = "Qwen3-ASR-0.6B-Q8_0.gguf", Bytes = 850423456L, Gib = 0.792, GbSi = 0.8504, Sha256 = "f081b2d5e23bd669d92cc331d722a8a0681943b8e6f34b48996fd5c319b5acd8" } } },
                new M11RepoEntry { RepoId = "openai/whisper-large-v3-turbo", CanonicalId = "openai/whisper-large-v3-turbo", CommitSha = "41f01f3fe87f28c78e2fbf8b568835947dd65ed9", LastModified = "2024-10-04T14:51:11.000Z", Gated = "false", CardLicense = "mit", CardLicenseName = null, BaseModels = new[] { "openai/whisper-large-v3" }, GgufArch = null, ExpectedGgufArch = null, Category = "asr", BacklogTicket = "M11", EffectiveLicense = "MIT", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "whisper.cpp-or-transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Legacy fallback ASR (MIT, 99 languages).", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 1617824864L, Gib = 1.5067, GbSi = 1.6178, Sha256 = "542566a422ae4f3fd23f1ba11add198fca01bbf82e66e6a2857b3f608b1eb9d1" } } },
                new M11RepoEntry { RepoId = "handy-computer/Voxtral-Mini-4B-Realtime-2602-gguf", CanonicalId = "handy-computer/Voxtral-Mini-4B-Realtime-2602-gguf", CommitSha = "7fd3d424fc558edca2c53808578b0541ef52a81a", LastModified = "2026-10-16T08:29:59.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "mistralai/Voxtral-Mini-4B-Realtime-2602" }, GgufArch = "voxtral_realtime", ExpectedGgufArch = "voxtral_realtime", Category = "asr", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transcribe.cpp", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Low-latency streaming captions ASR (Apache-2.0, arch=voxtral_realtime; not in stock llama.cpp).", Files = new[] { new M11PinnedFile { Rfilename = "Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf", Bytes = 2830493984L, Gib = 2.6361, GbSi = 2.8305, Sha256 = "39dc1f65539373a406edea7490505822d77c12edff521744678717eef4da4723" }, new M11PinnedFile { Rfilename = "Voxtral-Mini-4B-Realtime-2602-Q8_0.gguf", Bytes = 4731791648L, Gib = 4.4068, GbSi = 4.7318, Sha256 = "6fb22249463c1e7a600d920ad732e2dd0a231510e9db59fb8061d3d1d48d0c67" } } },
                new M11RepoEntry { RepoId = "hexgrad/Kokoro-82M", CanonicalId = "hexgrad/Kokoro-82M", CommitSha = "f3ff3571791e39611d31c381e3a41a3af07b4987", LastModified = "2025-04-10T18:12:48.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "yl4579/StyleTTS2-LJSpeech" }, GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "kokoro-cpu-or-gpu", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Tier-1 zero-VRAM/edge TTS pillar (Apache-2.0, 54 preset voices, no cloning; needs espeak-ng for OOV).", Files = new[] { new M11PinnedFile { Rfilename = "kokoro-v1_0.pth", Bytes = 327212226L, Gib = 0.3047, GbSi = 0.3272, Sha256 = "496dba118d1a58f5f3db2efc88dbdc216e0483fc89fe6e47ee1f2c53f18ad1e4" } } },
                new M11RepoEntry { RepoId = "onnx-community/Kokoro-82M-v1.0-ONNX", CanonicalId = "onnx-community/Kokoro-82M-v1.0-ONNX", CommitSha = "1939ad2a8e416c0acfeecc08a694d14ef25f2231", LastModified = "2025-02-08T12:15:27.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "hexgrad/Kokoro-82M" }, GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "onnxruntime-cpu", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "ONNX export of Kokoro-82M (Apache-2.0) for turnkey zero-VRAM CPU TTS helper.", Files = new[] { new M11PinnedFile { Rfilename = "onnx/model.onnx", Bytes = 325532232L, Gib = 0.3032, GbSi = 0.3255, Sha256 = "8fbea51ea711f2af382e88c833d9e288c6dc82ce5e98421ea61c058ce21a34cb" }, new M11PinnedFile { Rfilename = "onnx/model_q8f16.onnx", Bytes = 86033585L, Gib = 0.0801, GbSi = 0.086, Sha256 = "04c658aec1b6008857c2ad10f8c589d4180d0ec427e7e6118ceb487e215c3cd0" }, new M11PinnedFile { Rfilename = "onnx/model_quantized.onnx", Bytes = 92361116L, Gib = 0.086, GbSi = 0.0924, Sha256 = "fbae9257e1e05ffc727e951ef9b9c98418e6d79f1c9b6b13bd59f5c9028a1478" } } },
                new M11RepoEntry { RepoId = "Qwen/Qwen3-TTS-12Hz-0.6B-CustomVoice", CanonicalId = "Qwen/Qwen3-TTS-12Hz-0.6B-CustomVoice", CommitSha = "85e237c12c027371202489a0ec509ded67b5e4b5", LastModified = "2026-01-29T08:01:51.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "qwen3-tts", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Streaming 12 Hz TTS (Apache-2.0, 9 preset voices). Apply text normalization for codes/addresses.", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 1811626576L, Gib = 1.6872, GbSi = 1.8116, Sha256 = "bc3c7e785eb961179c25450d1acff03f839e0002f2f3a5aeb67b5735c0fa2adb" }, new M11PinnedFile { Rfilename = "speech_tokenizer/model.safetensors", Bytes = 682293092L, Gib = 0.6354, GbSi = 0.6823, Sha256 = "836b7b357f5ea43e889936a3709af68dfe3751881acefe4ecf0dbd30ba571258" } } },
                new M11RepoEntry { RepoId = "Qwen/Qwen3-TTS-12Hz-1.7B-CustomVoice", CanonicalId = "Qwen/Qwen3-TTS-12Hz-1.7B-CustomVoice", CommitSha = "0c0e3051f131929182e2c023b9537f8b1c68adfe", LastModified = "2026-01-29T08:00:54.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "qwen3-tts", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Higher-quality streaming 12 Hz TTS (Apache-2.0). Apply text normalization for codes/addresses.", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 3833402552L, Gib = 3.5701, GbSi = 3.8334, Sha256 = "38b1d5971bdbd982b561cccec982669a53b0537c3cf5e9bd4778ed07bb2f5137" }, new M11PinnedFile { Rfilename = "speech_tokenizer/model.safetensors", Bytes = 682293092L, Gib = 0.6354, GbSi = 0.6823, Sha256 = "836b7b357f5ea43e889936a3709af68dfe3751881acefe4ecf0dbd30ba571258" } } },
                new M11RepoEntry { RepoId = "Qwen/Qwen3-TTS-12Hz-0.6B-Base", CanonicalId = "Qwen/Qwen3-TTS-12Hz-0.6B-Base", CommitSha = "5d83992436eae1d760afd27aff78a71d676296fc", LastModified = "2026-01-29T08:01:19.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "qwen3-tts", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Zero-shot voice cloning base (Apache-2.0, 3s ref audio). Apply text normalization.", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 1829344272L, Gib = 1.7037, GbSi = 1.8293, Sha256 = "180b3b10eb1c9f1b4db7806d5475bae3071c0243c299d49926bab1da3b6946f6" }, new M11PinnedFile { Rfilename = "speech_tokenizer/model.safetensors", Bytes = 682293092L, Gib = 0.6354, GbSi = 0.6823, Sha256 = "836b7b357f5ea43e889936a3709af68dfe3751881acefe4ecf0dbd30ba571258" } } },
                new M11RepoEntry { RepoId = "Qwen/Qwen3-TTS-12Hz-1.7B-Base", CanonicalId = "Qwen/Qwen3-TTS-12Hz-1.7B-Base", CommitSha = "fd4b254389122332181a7c3db7f27e918eec64e3", LastModified = "2026-01-23T05:25:33.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "qwen3-tts", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Higher-quality zero-shot voice cloning base (Apache-2.0, 3s ref audio).", Files = new[] { new M11PinnedFile { Rfilename = "model.safetensors", Bytes = 3857413744L, Gib = 3.5925, GbSi = 3.8574, Sha256 = "38fc7fc51c5e776e840414b6fd443962e9411b9654888fd7913e4da643cb857c" }, new M11PinnedFile { Rfilename = "speech_tokenizer/model.safetensors", Bytes = 682293092L, Gib = 0.6354, GbSi = 0.6823, Sha256 = "836b7b357f5ea43e889936a3709af68dfe3751881acefe4ecf0dbd30ba571258" } } },
                new M11RepoEntry { RepoId = "ResembleAI/chatterbox", CanonicalId = "ResembleAI/chatterbox", CommitSha = "5bb1f6ee58e50c3b8d408bc82a6d3740c2db6e18", LastModified = "2026-06-10T21:16:06.000Z", Gated = "false", CardLicense = "mit", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "MIT", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe", "retired_unmaintained" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "legacy-chatterbox", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "MIT-licensed weights (includes v3 safetensors files inside main repo; separate ResembleAI/chatterbox-v3 repo returns HTTP 401 [UNVERIFIED]). Archived/retired by Resemble AI Aug 2026; embeds Perth watermark.", Files = new[] { new M11PinnedFile { Rfilename = "s3gen_v3.safetensors", Bytes = 1056381804L, Gib = 0.9838, GbSi = 1.0564, Sha256 = "4a46190f3dccc2230fbb3488a930bccc925862ee68f2662433dfcfe93ce6c2cb" }, new M11PinnedFile { Rfilename = "t3_mtl23ls_v3.safetensors", Bytes = 2143989928L, Gib = 1.9967, GbSi = 2.144, Sha256 = "5abca8321ede76f8e61f1cc0d19aea6c946b28871017ce8726f8a69203f05953" }, new M11PinnedFile { Rfilename = "ve.safetensors", Bytes = 5695784L, Gib = 0.0053, GbSi = 0.0057, Sha256 = "f0921cab452fa278bc25cd23ffd59d36f816d7dc5181dd1bef9751a7fb61f63c" } } },
                new M11RepoEntry { RepoId = "ResembleAI/chatterbox-turbo", CanonicalId = "ResembleAI/chatterbox-turbo", CommitSha = "749d1c1a46eb10492095d68fbcf55691ccf137cd", LastModified = "2025-12-15T15:56:20.000Z", Gated = "false", CardLicense = "mit", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "MIT", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe", "retired_unmaintained" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "legacy-chatterbox", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "MIT-licensed Turbo weights; repository archived/unmaintained Aug 2026. Prefer Qwen3-TTS for new builds.", Files = new[] { new M11PinnedFile { Rfilename = "s3gen.safetensors", Bytes = 1056484620L, Gib = 0.9839, GbSi = 1.0565, Sha256 = "2b78103c654207393955e4900aac14a12de8ef25f4b09424f1ef91941f161d4e" }, new M11PinnedFile { Rfilename = "t3_turbo_v1.safetensors", Bytes = 1915480052L, Gib = 1.7839, GbSi = 1.9155, Sha256 = "fcf1f8c1d651bb7e3acd69ee5be269b4ac10c02980b7708213d598bc9f7cdf87" }, new M11PinnedFile { Rfilename = "ve.safetensors", Bytes = 5695784L, Gib = 0.0053, GbSi = 0.0057, Sha256 = "f0921cab452fa278bc25cd23ffd59d36f816d7dc5181dd1bef9751a7fb61f63c" } } },
                new M11RepoEntry { RepoId = "ResembleAI/chatterbox-nano", CanonicalId = "ResembleAI/chatterbox-nano", CommitSha = "71ccd1d0081b430592cea481f4307e764e07bc64", LastModified = "2026-07-21T10:54:35.000Z", Gated = "false", CardLicense = "mit", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "MIT", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe", "retired_unmaintained" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "legacy-chatterbox", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "MIT-licensed Nano weights (lastModified 2026-07-21); retired/unmaintained Aug 2026.", Files = new[] { new M11PinnedFile { Rfilename = "s3gen.safetensors", Bytes = 1056484620L, Gib = 0.9839, GbSi = 1.0565, Sha256 = "2b78103c654207393955e4900aac14a12de8ef25f4b09424f1ef91941f161d4e" }, new M11PinnedFile { Rfilename = "t3_nano_v1.safetensors", Bytes = 869899204L, Gib = 0.8102, GbSi = 0.8699, Sha256 = "72b110185087d945dbdf54dee4e333848e1811bdd5fd6cb16ceb8da50006f0c9" }, new M11PinnedFile { Rfilename = "ve.safetensors", Bytes = 5695784L, Gib = 0.0053, GbSi = 0.0057, Sha256 = "f0921cab452fa278bc25cd23ffd59d36f816d7dc5181dd1bef9751a7fb61f63c" } } },
                new M11RepoEntry { RepoId = "SWivid/F5-TTS", CanonicalId = "SWivid/F5-TTS", CommitSha = "84e5a410d9cead4de2f847e7c9369a6440bdfaca", LastModified = "2025-03-21T05:05:00.000Z", Gated = "false", CardLicense = "cc-by-nc-4.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "CC-BY-NC-4.0 (weights; code is MIT)", CommercialVerdict = "BLOCK_NC", PolicyTags = new[] { "nc_blocked" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "blocked", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "HARD BLOCK: code is MIT, but weights are CC-BY-NC-4.0 (non-commercial). Note also F5TTS_v1_Base and F5TTS_v1_Base_no_zero_init share identical 1,348,435,761 B size with different SHA-256.", Files = new[] { new M11PinnedFile { Rfilename = "F5TTS_v1_Base/model_1250000.safetensors", Bytes = 1348435761L, Gib = 1.2558, GbSi = 1.3484, Sha256 = "670900fd14e6c458b95da6e9ed317cdb20dbaf7a1c02ac06a05475a9d32b6a38" }, new M11PinnedFile { Rfilename = "F5TTS_v1_Base_no_zero_init/model_1250000.safetensors", Bytes = 1348435761L, Gib = 1.2558, GbSi = 1.3484, Sha256 = "790d5b83e2afea3cc879fabfed58b2b4da214c882ef34513adfed82684a4c47f" } } },
                new M11RepoEntry { RepoId = "canopylabs/orpheus-3b-0.1-ft", CanonicalId = "canopylabs/orpheus-3b-0.1-ft", CommitSha = "4206a56e5a68cf6cf96900a8a78acd3370c02eb6", LastModified = "2025-05-06T17:40:48.000Z", Gated = "auto", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "meta-llama/Llama-3.2-3B-Instruct", "canopylabs/orpheus-3b-0.1-pretrained" }, GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0 card vs gated Llama-3.2 derived terms [REVIEW]", CommercialVerdict = "REVIEW_REQUIRED", PolicyTags = new[] { "gated_auto", "license_ambiguity" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "orpheus-review", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "HF card metadata says apache-2.0, but repo is gated=auto and upstream Llama 3.2 Community License terms create redistribution ambiguity.", Files = Array.Empty<M11PinnedFile>() },
                new M11RepoEntry { RepoId = "sesame/csm-1b", CanonicalId = "sesame/csm-1b", CommitSha = "c92a71e1c419772e25be7dc14d952c2521a740ab", LastModified = "2025-12-01T10:14:56.000Z", Gated = "auto", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "tts", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0 (CSM) + gated Llama-3.2-1B dependency", CommercialVerdict = "REVIEW_REQUIRED", PolicyTags = new[] { "gated_auto", "license_ambiguity" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "csm-review", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "CSM weights are gated=auto and depend on gated Llama 3.2 1B; English-first base model complicates turnkey bundling.", Files = Array.Empty<M11PinnedFile>() },
                new M11RepoEntry { RepoId = "openbmb/MiniCPM-o-5_5-gguf", CanonicalId = "openbmb/MiniCPM-o-5_5-gguf", CommitSha = "10d718abc4539883118d92889be08c662f84c3de", LastModified = "2026-12-31T16:39:25.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = new[] { "openbmb/MiniCPM-o-5_5" }, GgufArch = "qwen35moe", ExpectedGgufArch = "qwen35moe", Category = "omni", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe", "lco_sibling_present" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "llama.cpp-omni", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Standard Apache-2.0 split pack pinned (NON-LCO files only; repo also hosts opaque LCO-MiniCPM-o-5_5-*.gguf siblings which MUST be excluded from presets). Arcane engine silicon speed tracked separately outside this helper registry.", Files = new[] { new M11PinnedFile { Rfilename = "MiniCPM-o-5_5-Q4_K_M.gguf", Bytes = 21166323776L, Gib = 19.7127, GbSi = 21.1663, Sha256 = "20988ab7be8e2236c7d6fd3eed3647bb2ff240d09a8c02a3c0e94f63d194389b" }, new M11PinnedFile { Rfilename = "audio/MiniCPM-o-5_5-audio-F16.gguf", Bytes = 630791392L, Gib = 0.5875, GbSi = 0.6308, Sha256 = "b7e0f0c105a0acfd4da33c858c50e69a2bb57f68f81d8fdf89f26cd386f45cef" }, new M11PinnedFile { Rfilename = "tts/MiniCPM-o-5_5-projector-F16.gguf", Bytes = 4331808L, Gib = 0.004, GbSi = 0.0043, Sha256 = "3e60e7ecb957016c24c502f23358af95127116e6010445439ef063176f7353fd" }, new M11PinnedFile { Rfilename = "tts/MiniCPM-o-5_5-tts-F16.gguf", Bytes = 837197888L, Gib = 0.7797, GbSi = 0.8372, Sha256 = "124ecc2d496e5cd44a694bb47db9fbc2247d73be987e77ce979591f9be03f521" }, new M11PinnedFile { Rfilename = "vision/MiniCPM-o-5_5-vision-F16.gguf", Bytes = 1106898496L, Gib = 1.0309, GbSi = 1.1069, Sha256 = "f7db92342114362372ad502159ff1ed2f457c04d2de0145a48ad57bfed8c7d6b" } } },
                new M11RepoEntry { RepoId = "inclusionAI/LLaDA3.0-Live", CanonicalId = "inclusionAI/LLaDA3.0-Live", CommitSha = "b084919936022d849b9405ed1f2bdbe54efb313f", LastModified = "2026-12-31T09:13:52.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "omni", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "transformers-llada3-live", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Live canonical base repo (Apache-2.0 confirmed). 7.9B/1.3B active MoE Thinker + 24 kHz Talker (Chinese/English).", Files = new[] { new M11PinnedFile { Rfilename = "talker/model.safetensors", Bytes = 4974588948L, Gib = 4.6329, GbSi = 4.9746, Sha256 = "a26e94305c53343ce392ff1a4c4ed78a232a9c9fe5b0a2fe528d59bd98e3fc6d" }, new M11PinnedFile { Rfilename = "thinker/model.safetensors", Bytes = 17084573056L, Gib = 15.9112, GbSi = 17.0846, Sha256 = "9d5763673ca1294a3f8bef503757e187ac946c5349253afe876206a76d9aff9e" } } },
                new M11RepoEntry { RepoId = "inclusionAI/LLaDA3.0-Live-GUFF", CanonicalId = "inclusionAI/LLaDA3.0-Live-GUFF", CommitSha = "01f2a8997a00788e06c1956914a6765f5474a80c", LastModified = "2026-12-30T09:12:28.000Z", Gated = "false", CardLicense = null, CardLicenseName = null, BaseModels = new[] { "inclusionAI/LLaDA3.0-Live" }, GgufArch = "bailingmoe3", ExpectedGgufArch = "bailingmoe3", Category = "omni", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0 (inherited from base_model; repo missing card license tag)", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "commercial_safe", "inherited_license", "custom_graphs_required", "repo_typo_live" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "custom-llada3-live", InheritedLicenseFrom = "inclusionAI/LLaDA3.0-Live", UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "EXACT LIVE REPO TYPO is '-GUFF' (NOT '-GGUF', which returns HTTP 401). Card license is null; inherits Apache-2.0 from inclusionAI/LLaDA3.0-Live. Requires custom llada3_live_audio & llada3_live_talker graphs.", Files = new[] { new M11PinnedFile { Rfilename = "LLaDA3.0-Live-Thinker-Q4_K_M.gguf", Bytes = 5220995296L, Gib = 4.8624, GbSi = 5.221, Sha256 = "cdc2157f327701b0a79a7f1c2f00c25b9e381649558f6acad710ff0042b7f8f3" }, new M11PinnedFile { Rfilename = "talker/talker-Q5_0.gguf", Bytes = 2833225920L, Gib = 2.6386, GbSi = 2.8332, Sha256 = "4444fd7a2f34df9b4528ce2d1671d0294865e65229baa617384da90da0306c0a" }, new M11PinnedFile { Rfilename = "thinker/audio.gguf", Bytes = 1294632864L, Gib = 1.2057, GbSi = 1.2946, Sha256 = "9e23df433a18ce9bd2ac28e5840ef2a527b862e23fc54d072f25f37ebd627886" } } },
                new M11RepoEntry { RepoId = "Lightricks/LTX-2.5", CanonicalId = "Lightricks/LTX-2.5", CommitSha = "69ecadd4932572caf956135d41cbcdbd697aa442", LastModified = "2026-11-26T10:57:37.000Z", Gated = "auto", CardLicense = "other", CardLicenseName = "ltx-2.x-community-license-agreement", BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "video", BacklogTicket = "M11", EffectiveLicense = "LTX-2.x Community License Agreement", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "revenue_cap", "territory_excluded", "gated_auto", "non_compete_clause" }, RevenueCapUsd = 10000000L, ExcludedTerritories = new[] { "OFAC_SANCTIONED" }, RuntimeTarget = "comfyui-intel-arc-xpu", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Free commercial use strictly <$10M ARR (paid license >=$10M ARR). OFAC sanctions clause (sec 7), non-compete clauses (sec 18/20), gated=auto HF download. Distilled & dev int8-convrot share exact 21,504,034,224 B size with different SHA-256!", Files = new[] { new M11PinnedFile { Rfilename = "diffusion_models/ltx-2.5-22b-dev-transformer-comfy-int8-convrot.safetensors", Bytes = 21504034224L, Gib = 20.0272, GbSi = 21.504, Sha256 = "2edbdb4465cd6c3b532cd67a31ddb38a63e97dcad20be3729675e2a4e8caf92b" }, new M11PinnedFile { Rfilename = "diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors", Bytes = 21504034224L, Gib = 20.0272, GbSi = 21.504, Sha256 = "c4279eeff115cbeaca494bd2183e7d768c38fe85a184dc6afbb7159157c44334" }, new M11PinnedFile { Rfilename = "text_encoders/gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors", Bytes = 15372969374L, Gib = 14.3172, GbSi = 15.373, Sha256 = "6ce688a0aa98a5fa36a9f1e6c3f42152a498cc2b53ee8c15674c64244f91487f" } } },
                new M11RepoEntry { RepoId = "Wan-AI/Wan2.2-TI2V-5B", CanonicalId = "Wan-AI/Wan2.2-TI2V-5B", CommitSha = "921dbaf3f1674a56f47e83fb80a34bac8a8f203e", LastModified = "2025-08-07T10:22:24.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "video", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "comfyui-intel-arc-xpu", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Universal Apache-2.0 commercial-safe video fallback (no revenue or territory restrictions; Wan 2.5-3.0 remain API-only).", Files = new[] { new M11PinnedFile { Rfilename = "Wan2.2_VAE.pth", Bytes = 2818839170L, Gib = 2.6252, GbSi = 2.8188, Sha256 = "20eb789667fa5e60e7516bf509512f6cb61f01b0aa0695eadaea930c13892b36" }, new M11PinnedFile { Rfilename = "diffusion_pytorch_model-00003-of-00003.safetensors", Bytes = 178558176L, Gib = 0.1663, GbSi = 0.1786, Sha256 = "6306f7894c345de9093ad588771c2abfaeb668a81f7a6d9a918bd26ba3568e49" } } },
                new M11RepoEntry { RepoId = "Wan-AI/Wan2.2-T2V-A14B", CanonicalId = "Wan-AI/Wan2.2-T2V-A14B", CommitSha = "c8c270b13ee05bfa474194ac9fb07a5868a97cea", LastModified = "2025-08-07T09:43:34.000Z", Gated = "false", CardLicense = "apache-2.0", CardLicenseName = null, BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "video", BacklogTicket = "M11", EffectiveLicense = "Apache-2.0", CommercialVerdict = "ALLOW", PolicyTags = new[] { "commercial_safe" }, RevenueCapUsd = null, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "comfyui-intel-arc-xpu", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "Apache-2.0 A14B MoE video model (zero revenue or territory limits).", Files = new[] { new M11PinnedFile { Rfilename = "Wan2.1_VAE.pth", Bytes = 507609880L, Gib = 0.4727, GbSi = 0.5076, Sha256 = "38071ab59bd94681c686fa51d75a1968f64e470262043be31f7a094e442fd981" } } },
                new M11RepoEntry { RepoId = "MiniMaxAI/MiniMax-H3", CanonicalId = "MiniMaxAI/MiniMax-H3", CommitSha = "12253298adb81e36757eabebb81d2ba1c0cc70cc", LastModified = "2026-11-24T04:56:04.000Z", Gated = "false", CardLicense = "other", CardLicenseName = "minimax-h3-community-license-agreement", BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "video", BacklogTicket = "M11", EffectiveLicense = "MiniMax H3 Community License Agreement", CommercialVerdict = "REGIONAL_GATE", PolicyTags = new[] { "territory_excluded", "revenue_cap", "branding_required" }, RevenueCapUsd = 20000000L, ExcludedTerritories = new[] { "EU", "UK", "KR", "US" }, RuntimeTarget = "regional-gated-comfyui", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "HARD REGIONAL EXCLUSION: EU, UK, KR, US excluded (weights AND outputs). >$20M/yr requires written auth; mandatory 'MiniMax H3' UI branding; no training competing models.", Files = Array.Empty<M11PinnedFile>() },
                new M11RepoEntry { RepoId = "MiniMaxAI/MiniMax-H3-Image", CanonicalId = "MiniMaxAI/MiniMax-H3-Image", CommitSha = "8ced60068623def5b74b4d10558117cb61d6482d", LastModified = "2026-11-16T10:00:08.000Z", Gated = "false", CardLicense = "other", CardLicenseName = "minimax-h3-image-community-license-agreement", BaseModels = new[] { "MiniMaxAI/MiniMax-H3" }, GgufArch = null, ExpectedGgufArch = null, Category = "image", BacklogTicket = "M11", EffectiveLicense = "MiniMax-H3-Image Community License Agreement", CommercialVerdict = "REGIONAL_GATE", PolicyTags = new[] { "territory_excluded", "revenue_cap", "branding_required" }, RevenueCapUsd = 1000000L, ExcludedTerritories = new[] { "EU", "UK", "KR", "US" }, RuntimeTarget = "regional-gated-comfyui", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "HARD REGIONAL EXCLUSION: EU, UK, KR, US excluded. Stricter >$1M annualized rev OR any 3rd-party Hosted Service requires written auth.", Files = Array.Empty<M11PinnedFile>() },
                new M11RepoEntry { RepoId = "MiniMaxAI/MiniMax-M3.1-Flash", CanonicalId = "MiniMaxAI/MiniMax-M3.1-Flash", CommitSha = "ce7f4df87d2e05262f5775f373dac4772f134041", LastModified = "2026-11-05T00:55:30.000Z", Gated = "false", CardLicense = "other", CardLicenseName = "minimax-community", BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "llm_license_contrast", BacklogTicket = "M10", EffectiveLicense = "MiniMax Community License", CommercialVerdict = "ALLOW_WITH_CONDITIONS", PolicyTags = new[] { "revenue_cap", "branding_required" }, RevenueCapUsd = 20000000L, ExcludedTerritories = Array.Empty<string>(), RuntimeTarget = "b70-future-m10", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "CONTRAST CHECK (corrects BACKLOG M10): NO EU/UK/KR/US territory ban! Requires 'Built with MiniMax M3.1-Flash' UI notice + api@minimax.io notice (<= $20M/yr) or written auth (> $20M/yr).", Files = Array.Empty<M11PinnedFile>() },
                new M11RepoEntry { RepoId = "tencent/HunyuanVideo-1.5", CanonicalId = "tencent/HunyuanVideo-1.5", CommitSha = "9b49404b3f5df2a8f0b31df27a0c7ab872e7b038", LastModified = "2025-12-25T03:58:59.000Z", Gated = "false", CardLicense = "other", CardLicenseName = "tencent-hunyuan-community", BaseModels = Array.Empty<string>(), GgufArch = null, ExpectedGgufArch = null, Category = "video", BacklogTicket = "M11", EffectiveLicense = "Tencent Hunyuan Community License", CommercialVerdict = "REGIONAL_GATE", PolicyTags = new[] { "territory_excluded" }, RevenueCapUsd = null, ExcludedTerritories = new[] { "EU", "UK", "KR" }, RuntimeTarget = "regional-gated-comfyui", InheritedLicenseFrom = null, UpstreamGithubRef = null, IsSiliconVerified = false, ArcaneB580Speed = "N/A", ArcaneB60Speed = "N/A", ArcaneB70Speed = "N/A", Notes = "HARD REGIONAL EXCLUSION: EU, UK, KR excluded (weights and outputs); >100M MAU restriction; no training competing models.", Files = Array.Empty<M11PinnedFile>() },
                }
            };
        }

        internal static bool IsOpaqueLcoFilename(string filename)
        {
            return !string.IsNullOrEmpty(filename) && OpaqueLcoRe.IsMatch(filename);
        }

        internal static string SanitizeUntrusted(object value, int maxLen = 240)
        {
            string text = value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            string cleaned = ControlCharRe.Replace(text, m => "\\x" + ((int)m.Value[0]).ToString("x2", CultureInfo.InvariantCulture));
            if (cleaned.Length > maxLen)
                return cleaned.Substring(0, Math.Max(0, maxLen - 3)) + "...";
            return cleaned;
        }

        internal static string ValidateRepoId(string repoId)
        {
            if (string.IsNullOrEmpty(repoId) || !RepoIdRe.IsMatch(repoId))
                throw new ArgumentException("Invalid HF repo_id: " + SanitizeUntrusted(repoId));
            int slash = repoId.IndexOf('/');
            string owner = repoId.Substring(0, slash);
            string name = repoId.Substring(slash + 1);
            if (owner == "." || owner == ".." || name == "." || name == "..")
                throw new ArgumentException("Path traversal in HF repo_id: " + SanitizeUntrusted(repoId));
            return repoId;
        }

        internal static string ValidateHfUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || ControlCharRe.IsMatch(url) || url.Any(char.IsWhiteSpace))
                throw new ArgumentException("Blocked malformed URL: " + SanitizeUntrusted(url));
            Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed))
                throw new ArgumentException("Blocked malformed URL: " + SanitizeUntrusted(url));
            if (!string.Equals(parsed.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Blocked non-HTTPS URL: " + SanitizeUntrusted(url));
            if (!string.IsNullOrEmpty(parsed.UserInfo))
                throw new ArgumentException("Blocked URL with userinfo: " + SanitizeUntrusted(url));
            if (!string.IsNullOrEmpty(parsed.Fragment) || url.IndexOf('#') >= 0)
                throw new ArgumentException("Blocked URL with fragment: " + SanitizeUntrusted(url));
            string host = (parsed.Host ?? "").ToLowerInvariant();
            if (host != AllowedHfHost)
                throw new ArgumentException("Blocked non-huggingface.co host '" + SanitizeUntrusted(host) + "'");
            IPAddress ignoredIp;
            if (IPAddress.TryParse(host, out ignoredIp))
                throw new ArgumentException("Blocked raw IP host '" + SanitizeUntrusted(host) + "'");
            if (!parsed.IsDefaultPort && parsed.Port != 443)
                throw new ArgumentException("Blocked non-443 port '" + parsed.Port + "'");
            return url;
        }

        internal static string RedactConformanceText(string text, string secret = null, int maxLen = 240)
        {
            string outText = text ?? "";
            if (!string.IsNullOrEmpty(secret))
                outText = outText.Replace(secret, "[REDACTED]");
            outText = BearerRe.Replace(outText, "$1[REDACTED]");
            outText = SkTokenRe.Replace(outText, "[REDACTED_KEY]");
            outText = ControlCharRe.Replace(outText, m => "\\x" + ((int)m.Value[0]).ToString("x2", CultureInfo.InvariantCulture));
            if (outText.Length > maxLen)
                return outText.Substring(0, Math.Max(0, maxLen - 3)) + "...";
            return outText;
        }

        internal static string ValidateLoopbackBaseUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl) || ControlCharRe.IsMatch(baseUrl))
                throw new ArgumentException("invalid base URL");
            Uri parsed;
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out parsed))
                throw new ArgumentException("invalid base URL");
            string scheme = parsed.Scheme.ToLowerInvariant();
            if (scheme != "http" && scheme != "https")
                throw new ArgumentException("unsupported scheme '" + parsed.Scheme + "' (expected http or https)");
            if (!string.IsNullOrEmpty(parsed.UserInfo) || baseUrl.IndexOf('@') >= 0)
                throw new ArgumentException("userinfo in base URL is forbidden");
            if (!string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment) ||
                baseUrl.IndexOf('?') >= 0 || baseUrl.IndexOf('#') >= 0)
                throw new ArgumentException("query/fragment in base URL is forbidden");
            string host = parsed.Host;
            if (string.IsNullOrEmpty(host))
                throw new ArgumentException("base URL missing host");
            string hostL = host.Trim('[', ']').ToLowerInvariant();
            if (hostL == "0.0.0.0" || hostL == "::")
                throw new ArgumentException("wildcard host '" + host + "' is forbidden; use 127.0.0.1 or ::1");

            bool ok = false;
            IPAddress ip;
            if (IPAddress.TryParse(hostL, out ip)) {
                ok = IPAddress.IsLoopback(ip);
            } else if (hostL == "localhost") {
                try {
                    IPAddress[] addrs = Dns.GetHostAddresses(hostL);
                    ok = addrs != null && addrs.Length > 0 && addrs.All(IPAddress.IsLoopback);
                } catch (SocketException ex) {
                    throw new ArgumentException("cannot resolve localhost safely: " + ex.Message);
                }
            }
            if (!ok)
                throw new ArgumentException("non-loopback host '" + host + "' blocked; harness is loopback-only");
            return baseUrl.TrimEnd('/');
        }

        internal static M11FileIdentityResult VerifyFileIdentity(
            long? sizeBytes,
            string sha256,
            M11Registry registry = null)
        {
            M11Registry reg = registry ?? BuildDefaultRegistry();
            var collisions = new List<string>();
            if (sizeBytes.HasValue && reg.CollisionPairs != null) {
                for (int i = 0; i < reg.CollisionPairs.Length; i++) {
                    if (reg.CollisionPairs[i].SharedBytes == sizeBytes.Value)
                        collisions.Add(reg.CollisionPairs[i].Id);
                }
            }

            if (string.IsNullOrWhiteSpace(sha256)) {
                return new M11FileIdentityResult {
                    Allowed = false,
                    Status = "REJECT_SIZE_ONLY",
                    Reason = "size_bytes alone is NEVER accepted; provide exact 64-hex lowercase SHA-256.",
                    CollisionIds = collisions.ToArray()
                };
            }

            string shaNorm = sha256.Trim().ToLowerInvariant();
            if (!Sha256Re.IsMatch(shaNorm)) {
                return new M11FileIdentityResult {
                    Allowed = false,
                    Status = "REJECT_INVALID_SHA256",
                    Reason = "Malformed SHA-256 digest: " + SanitizeUntrusted(sha256),
                    CollisionIds = collisions.ToArray()
                };
            }

            var matches = new List<Tuple<M11RepoEntry, M11PinnedFile>>();
            if (reg.Repos != null) {
                for (int i = 0; i < reg.Repos.Length; i++) {
                    M11RepoEntry entry = reg.Repos[i];
                    if (entry.Files == null) continue;
                    for (int j = 0; j < entry.Files.Length; j++) {
                        M11PinnedFile f = entry.Files[j];
                        if (string.Equals(f.Sha256, shaNorm, StringComparison.OrdinalIgnoreCase))
                            matches.Add(Tuple.Create(entry, f));
                    }
                }
            }

            if (matches.Count == 0) {
                if (collisions.Count > 0) {
                    return new M11FileIdentityResult {
                        Allowed = false,
                        Status = "REJECT_COLLISION_UNVERIFIED_SHA",
                        Reason = "Byte size " + sizeBytes.Value + " hits known collision pair(s) [" +
                            string.Join(", ", collisions) + "], and SHA-256 is not in the verified registry.",
                        CollisionIds = collisions.ToArray()
                    };
                }
                return new M11FileIdentityResult {
                    Allowed = false,
                    Status = "REJECT_UNKNOWN_SHA",
                    Reason = "SHA-256 is not present in the verified M11 registry.",
                    CollisionIds = collisions.ToArray()
                };
            }

            for (int i = 0; i < matches.Count; i++) {
                M11RepoEntry mEntry = matches[i].Item1;
                M11PinnedFile mFile = matches[i].Item2;
                if (sizeBytes.HasValue && mFile.Bytes != sizeBytes.Value) {
                    return new M11FileIdentityResult {
                        Allowed = false,
                        Status = "REJECT_SIZE_MISMATCH",
                        RepoId = mEntry.RepoId,
                        Rfilename = mFile.Rfilename,
                        Reason = "SHA-256 matched " + mEntry.RepoId + "/" + mFile.Rfilename +
                            " but byte size " + sizeBytes.Value + " != expected " + mFile.Bytes + ".",
                        CollisionIds = collisions.ToArray()
                    };
                }
            }

            Tuple<M11RepoEntry, M11PinnedFile> best = matches[0];
            int bestRank = GetVerdictRank(best.Item1.CommercialVerdict);
            for (int i = 1; i < matches.Count; i++) {
                int r = GetVerdictRank(matches[i].Item1.CommercialVerdict);
                if (r > bestRank) {
                    best = matches[i];
                    bestRank = r;
                }
            }

            M11RepoEntry winner = best.Item1;
            M11PinnedFile winFile = best.Item2;
            string verdict = winner.CommercialVerdict ?? "UNVERIFIED";
            string[] tags = (winner.PolicyTags ?? Array.Empty<string>()).ToArray();
            bool allowed = verdict == "ALLOW" || verdict == "ALLOW_WITH_CONDITIONS";
            var conditions = new List<string>();
            if (tags.Contains("attribution_required")) conditions.Add("attribution_required (e.g., CC-BY-4.0 notice)");
            if (tags.Contains("branding_required")) conditions.Add("branding_required (UI attribution clause)");
            if (tags.Contains("revenue_cap") && winner.RevenueCapUsd.HasValue) {
                string op = winner.RepoId == "Lightricks/LTX-2.5" ? "<" : "<=";
                conditions.Add("revenue_cap (" + op + " $" + winner.RevenueCapUsd.Value.ToString("N0", CultureInfo.InvariantCulture) + " USD ARR threshold check)");
            }
            if (tags.Contains("territory_excluded") && winner.ExcludedTerritories != null && winner.ExcludedTerritories.Length > 0)
                conditions.Add("territory_excluded: [" + string.Join(", ", winner.ExcludedTerritories) + "]");
            if (tags.Contains("retired_unmaintained"))
                conditions.Add("retired_unmaintained (prefer Qwen3-TTS or Kokoro-82M for new builds)");
            if (tags.Contains("inherited_license"))
                conditions.Add("inherited_license from " + winner.InheritedLicenseFrom);
            if (tags.Contains("custom_graphs_required"))
                conditions.Add("custom_graphs_required (non-standard GGUF audio/talker graphs)");
            if (tags.Contains("gated_auto"))
                conditions.Add("gated_auto (requires user Hugging Face token & license acceptance)");
            if (tags.Contains("non_compete_clause"))
                conditions.Add("non_compete_clause (review competing-product/training restrictions)");

            string reason = "Exact SHA-256 verified as " + winner.RepoId + "/" + winFile.Rfilename +
                " (" + winner.EffectiveLicense + ").";
            if (collisions.Count > 0)
                reason += " Safely disambiguated collision pair(s): [" + string.Join(", ", collisions) + "].";

            return new M11FileIdentityResult {
                Allowed = allowed,
                Status = verdict,
                RepoId = winner.RepoId,
                Rfilename = winFile.Rfilename,
                Bytes = winFile.Bytes,
                Sha256 = winFile.Sha256,
                EffectiveLicense = winner.EffectiveLicense,
                PolicyTags = tags,
                Conditions = conditions.ToArray(),
                CollisionIds = collisions.ToArray(),
                Reason = reason
            };
        }

        static int GetVerdictRank(string verdict)
        {
            int rank;
            return verdict != null && VerdictRank.TryGetValue(verdict, out rank) ? rank : 2;
        }

        internal static M11LicensePolicyResult EvaluateLicensePolicy(
            M11RepoEntry entry,
            bool commercialUse = true,
            string userTerritory = null,
            long? annualRevenueUsd = null,
            bool hostedService = false)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            string rid = entry.RepoId ?? "<unknown>";
            string[] tags = (entry.PolicyTags ?? Array.Empty<string>()).ToArray();
            string[] excl = (entry.ExcludedTerritories ?? Array.Empty<string>()).Select(t => t.ToUpperInvariant()).ToArray();
            long? cap = entry.RevenueCapUsd;

            var reasons = new List<string>();
            var conditions = new List<string>();
            bool allowed = true;
            string decision = "ALLOW";

            if (tags.Contains("nc_blocked")) {
                if (commercialUse) {
                    allowed = false;
                    decision = "BLOCK_NC";
                    reasons.Add("Non-commercial license (" + entry.EffectiveLicense + ") blocks commercial use.");
                } else {
                    decision = "ALLOW_NON_COMMERCIAL_ONLY";
                    conditions.Add("Strictly non-commercial research/educational use only.");
                }
            }

            if (tags.Contains("license_ambiguity") && allowed) {
                allowed = false;
                decision = "REVIEW_REQUIRED";
                reasons.Add("License ambiguity (e.g. gated Llama 3.2 derived terms vs HF card metadata).");
            }

            if (excl.Length > 0 && allowed) {
                if (string.IsNullOrWhiteSpace(userTerritory)) {
                    allowed = false;
                    decision = "REGIONAL_GATE_CHECK_REQUIRED";
                    reasons.Add("Territory-restricted model excludes [" + string.Join(", ", excl) + "]; caller must declare user_territory.");
                } else {
                    string terr = userTerritory.Trim().ToUpperInvariant();
                    if (excl.Contains(terr, StringComparer.Ordinal)) {
                        allowed = false;
                        decision = "BLOCK_TERRITORY";
                        reasons.Add("Territory '" + terr + "' is explicitly excluded by license ([" + string.Join(", ", excl) + "]).");
                    } else {
                        conditions.Add("Excluded territories: [" + string.Join(", ", excl) + "] (caller '" + terr + "' not listed).");
                    }
                }
            }

            if (cap.HasValue && allowed) {
                bool strictLt = rid == "Lightricks/LTX-2.5";
                if (!annualRevenueUsd.HasValue) {
                    decision = "ALLOW_WITH_CONDITIONS";
                    string op = strictLt ? "<" : "<=";
                    conditions.Add("Commercial license required unless annual revenue " + op + " $" + cap.Value.ToString("N0", CultureInfo.InvariantCulture) + " USD.");
                } else {
                    bool over = strictLt ? (annualRevenueUsd.Value >= cap.Value) : (annualRevenueUsd.Value > cap.Value);
                    if (over) {
                        allowed = false;
                        decision = "BLOCK_REVENUE_CAP";
                        reasons.Add("Annual revenue $" + annualRevenueUsd.Value.ToString("N0", CultureInfo.InvariantCulture) +
                            " exceeds free tier cap ($" + cap.Value.ToString("N0", CultureInfo.InvariantCulture) + " USD).");
                    } else {
                        conditions.Add("Annual revenue $" + annualRevenueUsd.Value.ToString("N0", CultureInfo.InvariantCulture) +
                            " within cap ($" + cap.Value.ToString("N0", CultureInfo.InvariantCulture) + " USD).");
                    }
                }
            }

            if (rid == "MiniMaxAI/MiniMax-H3-Image" && hostedService && allowed) {
                allowed = false;
                decision = "BLOCK_HOSTED_SERVICE";
                reasons.Add("MiniMax-H3-Image requires separate written authorization for 3rd-party Hosted Service.");
            }

            string[] condTags = {
                "attribution_required", "branding_required", "gated_auto", "retired_unmaintained",
                "inherited_license", "custom_graphs_required", "non_compete_clause", "lco_sibling_present"
            };
            for (int i = 0; i < condTags.Length; i++) {
                if (tags.Contains(condTags[i])) conditions.Add(condTags[i]);
            }

            if (allowed && conditions.Count > 0 && decision == "ALLOW")
                decision = "ALLOW_WITH_CONDITIONS";

            return new M11LicensePolicyResult {
                RepoId = rid,
                Allowed = allowed,
                Decision = decision,
                Reasons = reasons.ToArray(),
                Conditions = conditions.ToArray(),
                PolicyTags = tags
            };
        }

        internal static M11CohereCompatResult CheckCohereCompatibility(
            IEnumerable<string> items,
            M11Registry registry = null,
            string targetRuntime = "transcribe.cpp")
        {
            M11Registry reg = registry ?? BuildDefaultRegistry();
            var archs = reg.CohereArchMatrix ?? new Dictionary<string, M11CohereArchSpec>(StringComparer.Ordinal);
            var repoToArch = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in archs) {
                if (kv.Value.Repos == null) continue;
                for (int i = 0; i < kv.Value.Repos.Length; i++)
                    repoToArch[kv.Value.Repos[i]] = kv.Key;
            }

            var list = items == null ? new List<string>() : items.ToList();
            if (list.Count == 0) {
                return new M11CohereCompatResult {
                    Compatible = false,
                    TargetRuntime = targetRuntime ?? "",
                    Errors = new[] { "No Cohere arch keys or repos supplied." }
                };
            }

            var resolved = new List<M11CohereResolvedItem>();
            var errors = new List<string>();
            var seenArches = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < list.Count; i++) {
                string key = (list[i] ?? "").Trim();
                string archKey;
                if (archs.ContainsKey(key)) {
                    archKey = key;
                } else if (!repoToArch.TryGetValue(key, out archKey)) {
                    errors.Add("Unknown Cohere repo or arch key: " + SanitizeUntrusted(key));
                    continue;
                }
                seenArches.Add(archKey);
                resolved.Add(new M11CohereResolvedItem { Input = key, ArchKey = archKey });
                string[] compatRuntimes = archs[archKey].CompatibleRuntimes ?? Array.Empty<string>();
                if (!string.IsNullOrEmpty(targetRuntime) && !compatRuntimes.Contains(targetRuntime, StringComparer.Ordinal)) {
                    errors.Add("Arch key '" + archKey + "' (from '" + SanitizeUntrusted(key) +
                        "') is incompatible with runtime '" + SanitizeUntrusted(targetRuntime) +
                        "' (supported: [" + string.Join(", ", compatRuntimes) + "]).");
                }
            }

            var distinct = seenArches.OrderBy(a => a, StringComparer.Ordinal).ToArray();
            if (distinct.Length > 1) {
                errors.Add("Incompatible Cohere GGUF arch keys mixed: [" + string.Join(", ", distinct) +
                    "]. Never combine files across cohere_v2, cohere_asr_v2, and cohere-transcribe-v2.");
            }

            return new M11CohereCompatResult {
                Compatible = errors.Count == 0,
                TargetRuntime = targetRuntime ?? "",
                DistinctArches = distinct,
                Resolved = resolved.ToArray(),
                Errors = errors.ToArray()
            };
        }

        internal static M11RepoTypoResult CheckRepoTypo(string repoId, M11Registry registry = null)
        {
            M11Registry reg = registry ?? BuildDefaultRegistry();
            string needle = (repoId ?? "").Trim();
            if (reg.RepoTypoGuards != null) {
                for (int i = 0; i < reg.RepoTypoGuards.Length; i++) {
                    M11RepoTypoGuard g = reg.RepoTypoGuards[i];
                    if (string.Equals(g.BadRepoId, needle, StringComparison.OrdinalIgnoreCase)) {
                        return new M11RepoTypoResult {
                            RepoId = repoId ?? "",
                            IsTypo = true,
                            IsUpstreamTypoLive = false,
                            VerificationStatus = g.VerificationStatus,
                            ExpectedHttpStatus = g.ExpectedHttpStatus,
                            SuggestedRepoId = g.LiveCanonicalRepoId,
                            Reason = g.Reason
                        };
                    }
                }
            }
            M11RepoEntry entry = reg.FindRepo(needle);
            if (entry != null) {
                bool liveTypo = entry.PolicyTags != null && entry.PolicyTags.Contains("repo_typo_live");
                return new M11RepoTypoResult {
                    RepoId = entry.RepoId,
                    IsTypo = false,
                    IsUpstreamTypoLive = liveTypo,
                    VerificationStatus = "LIVE_VERIFIED",
                    SuggestedRepoId = entry.RepoId,
                    Reason = liveTypo ? entry.Notes : "Exact canonical repo ID."
                };
            }
            return new M11RepoTypoResult {
                RepoId = repoId ?? "",
                IsTypo = false,
                IsUpstreamTypoLive = false,
                VerificationStatus = "[UNVERIFIED]",
                SuggestedRepoId = null,
                Reason = "Repo ID not found in M11 registry."
            };
        }

        internal static List<string> VerifyEntryOffline(M11RepoEntry entry)
        {
            var errs = new List<string>();
            if (entry == null) { errs.Add("<null>: entry is null"); return errs; }
            string rid = entry.RepoId ?? "<missing>";
            if (!RepoIdRe.IsMatch(rid)) errs.Add(rid + ": invalid repo_id format");
            if (string.IsNullOrEmpty(entry.CanonicalId)) errs.Add(rid + ": missing canonical_id");
            if (!CommitRe.IsMatch(entry.CommitSha ?? "")) errs.Add(rid + ": invalid commit_sha '" + SanitizeUntrusted(entry.CommitSha) + "'");
            if (!AllowedVerdicts.Contains(entry.CommercialVerdict ?? "")) errs.Add(rid + ": invalid commercial_verdict '" + SanitizeUntrusted(entry.CommercialVerdict) + "'");

            string[] tags = entry.PolicyTags ?? Array.Empty<string>();
            if (tags.Length == 0) {
                errs.Add(rid + ": policy_tags must be a non-empty list");
            } else {
                for (int i = 0; i < tags.Length; i++) {
                    if (!AllowedPolicyTags.Contains(tags[i]))
                        errs.Add(rid + ": unknown policy_tag '" + SanitizeUntrusted(tags[i]) + "'");
                }
            }

            string effLic = (entry.EffectiveLicense ?? "").ToLowerInvariant();
            if ((effLic.Contains("non-commercial") || effLic.Contains("cc-by-nc")) && !tags.Contains("nc_blocked"))
                errs.Add(rid + ": non-commercial license must include 'nc_blocked' tag");
            if (tags.Contains("nc_blocked") && entry.CommercialVerdict != "BLOCK_NC")
                errs.Add(rid + ": 'nc_blocked' tag requires commercial_verdict='BLOCK_NC'");

            string[] excl = entry.ExcludedTerritories ?? Array.Empty<string>();
            if (excl.Any(t => HighRiskTerritories.Contains(t))) {
                if (!tags.Contains("territory_excluded"))
                    errs.Add(rid + ": EU/UK/KR/US exclusion requires 'territory_excluded' tag");
                if (entry.CommercialVerdict != "REGIONAL_GATE")
                    errs.Add(rid + ": EU/UK/KR/US exclusion requires commercial_verdict='REGIONAL_GATE'");
            }

            if (tags.Contains("revenue_cap") && (!entry.RevenueCapUsd.HasValue || entry.RevenueCapUsd.Value <= 0))
                errs.Add(rid + ": 'revenue_cap' tag requires positive integer revenue_cap_usd");
            if (tags.Contains("inherited_license") && string.IsNullOrEmpty(entry.InheritedLicenseFrom))
                errs.Add(rid + ": 'inherited_license' tag requires inherited_license_from");

            if (!entry.IsSiliconVerified) {
                if (entry.ArcaneB580Speed != "N/A") errs.Add(rid + ": arcane_b580_speed must be strictly 'N/A'");
                if (entry.ArcaneB60Speed != "N/A") errs.Add(rid + ": arcane_b60_speed must be strictly 'N/A'");
                if (entry.ArcaneB70Speed != "N/A") errs.Add(rid + ": arcane_b70_speed must be strictly 'N/A'");
            }

            if (entry.ExpectedGgufArch != null && entry.GgufArch != null && entry.ExpectedGgufArch != entry.GgufArch)
                errs.Add(rid + ": gguf_arch mismatch expected=" + entry.ExpectedGgufArch + " observed=" + entry.GgufArch);

            M11PinnedFile[] files = entry.Files ?? Array.Empty<M11PinnedFile>();
            for (int i = 0; i < files.Length; i++) {
                M11PinnedFile f = files[i];
                string fn = f.Rfilename ?? "<missing>";
                if (IsOpaqueLcoFilename(fn))
                    errs.Add(rid + "/" + fn + ": opaque LCO-packed file MUST NOT be pinned in M11 registry");
                if (f.Bytes <= 0) {
                    errs.Add(rid + "/" + fn + ": invalid byte count " + f.Bytes);
                } else {
                    double expGib = W9Compat.RoundHalfToEven(f.Bytes / 1073741824.0, 4);
                    double expGb = W9Compat.RoundHalfToEven(f.Bytes / 1e9, 4);
                    if (f.Gib != expGib) errs.Add(rid + "/" + fn + ": GiB mismatch " + f.Gib + " != " + expGib);
                    if (f.GbSi != expGb) errs.Add(rid + "/" + fn + ": GB(SI) mismatch " + f.GbSi + " != " + expGb);
                }
                if (!Sha256Re.IsMatch(f.Sha256 ?? ""))
                    errs.Add(rid + "/" + fn + ": invalid/missing SHA-256 '" + SanitizeUntrusted(f.Sha256) + "'");
            }
            return errs;
        }

        internal static List<string> VerifyOffline(M11Registry registry = null)
        {
            M11Registry reg = registry ?? BuildDefaultRegistry();
            var errs = new List<string>();
            if (reg.SchemaVersion != SchemaVersion)
                errs.Add("unexpected schema_version: " + SanitizeUntrusted(reg.SchemaVersion));
            if (reg.Repos == null || reg.Repos.Length == 0) {
                errs.Add("registry.repos must be a non-empty list");
                return errs;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var byId = new Dictionary<string, M11RepoEntry>(StringComparer.Ordinal);
            for (int i = 0; i < reg.Repos.Length; i++) {
                M11RepoEntry entry = reg.Repos[i];
                string rid = entry.RepoId ?? "";
                if (!seen.Add(rid)) errs.Add("duplicate repo_id: " + rid);
                if (!byId.ContainsKey(rid)) byId[rid] = entry;
                errs.AddRange(VerifyEntryOffline(entry));
            }

            M11RepoEntry h3;
            if (byId.TryGetValue("MiniMaxAI/MiniMax-H3", out h3)) {
                string[] required = { "EU", "UK", "KR", "US" };
                var h3Excl = new HashSet<string>(h3.ExcludedTerritories ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                if (required.Any(t => !h3Excl.Contains(t)))
                    errs.Add("MiniMaxAI/MiniMax-H3 must exclude all of EU, UK, KR, US");
            }
            M11RepoEntry m31;
            if (byId.TryGetValue("MiniMaxAI/MiniMax-M3.1-Flash", out m31)) {
                if ((m31.ExcludedTerritories ?? Array.Empty<string>()).Any(t => HighRiskTerritories.Contains(t)))
                    errs.Add("MiniMaxAI/MiniMax-M3.1-Flash must NOT list EU/UK/KR/US in excluded_territories");
            }

            M11CollisionPair[] cps = reg.CollisionPairs ?? Array.Empty<M11CollisionPair>();
            if (!cps.Any(c => c.Id == "parakeet_air_vs_tdt_v3_q4_k_m"))
                errs.Add("collision_pairs missing required 'parakeet_air_vs_tdt_v3_q4_k_m' entry");
            for (int i = 0; i < cps.Length; i++) {
                M11CollisionPair cp = cps[i];
                if (cp.SharedBytes <= 0) errs.Add("collision_pair " + cp.Id + ": invalid shared_bytes");
                if (!Sha256Re.IsMatch(cp.SideASha256 ?? "") || !Sha256Re.IsMatch(cp.SideBSha256 ?? "") ||
                    string.Equals(cp.SideASha256, cp.SideBSha256, StringComparison.OrdinalIgnoreCase)) {
                    errs.Add("collision_pair " + cp.Id + ": sides must have distinct valid SHA-256 digests");
                }
                if (cp.IsBlockedAllowedPair) {
                    if (cp.SideAVerdict != "BLOCK_NC")
                        errs.Add("collision_pair " + cp.Id + ": blocked side must have verdict BLOCK_NC");
                    VerifyCollisionSide(byId, cp.Id, "blocked", cp.SideARepoId, cp.SideARfilename, cp.SideASha256, cp.SharedBytes, errs);
                    VerifyCollisionSide(byId, cp.Id, "allowed", cp.SideBRepoId, cp.SideBRfilename, cp.SideBSha256, cp.SharedBytes, errs);
                }
            }

            if (reg.CohereArchMatrix == null || reg.CohereArchMatrix.Count != ExpectedCohereKeys.Count ||
                !ExpectedCohereKeys.All(k => reg.CohereArchMatrix.ContainsKey(k))) {
                errs.Add("cohere_transcribe_2_arch_matrix keys mismatch expected 3-key set");
            }

            if (reg.RepoTypoGuards == null || !reg.RepoTypoGuards.Any(g => g.BadRepoId == "inclusionAI/LLaDA3.0-Live-GGUF"))
                errs.Add("repo_typo_guards missing 'inclusionAI/LLaDA3.0-Live-GGUF'");

            if (reg.UnverifiedEndpoints != null) {
                for (int i = 0; i < reg.UnverifiedEndpoints.Length; i++) {
                    M11UnverifiedEndpoint ue = reg.UnverifiedEndpoints[i];
                    if (ue.VerificationStatus != "[UNVERIFIED]")
                        errs.Add("unverified_endpoint " + ue.RepoId + ": must be marked '[UNVERIFIED]'");
                    if (!string.IsNullOrEmpty(ue.FabricatedSha256) || (ue.FabricatedFiles != null && ue.FabricatedFiles.Length > 0))
                        errs.Add("unverified_endpoint " + ue.RepoId + ": must not fabricate hashes/files");
                }
            }

            return errs;
        }

        static void VerifyCollisionSide(
            Dictionary<string, M11RepoEntry> byId,
            string cid,
            string side,
            string repoId,
            string rfilename,
            string sha256,
            long sharedBytes,
            List<string> errs)
        {
            M11RepoEntry entry;
            if (!byId.TryGetValue(repoId ?? "", out entry)) {
                errs.Add("collision_pair " + cid + "." + side + ": repo not in registry");
                return;
            }
            M11PinnedFile pf = (entry.Files ?? Array.Empty<M11PinnedFile>()).FirstOrDefault(f => f.Rfilename == rfilename);
            if (pf == null) {
                errs.Add("collision_pair " + cid + "." + side + ": file " + rfilename + " not pinned");
            } else {
                if (pf.Bytes != sharedBytes) errs.Add("collision_pair " + cid + "." + side + ": bytes mismatch");
                if (pf.Sha256 != sha256) errs.Add("collision_pair " + cid + "." + side + ": sha256 mismatch vs repo pin");
            }
        }

        internal static M11ArtifactValidationResult ValidateArtifact(
            M11ArtifactValidationRequest request,
            M11Registry registry = null)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            M11Registry reg = registry ?? BuildDefaultRegistry();
            var warnings = new List<string>();
            var errors = new List<string>();
            bool allowed = true;
            string status = "ALLOW";

            M11RepoTypoResult repoCheck = null;
            M11RepoEntry repoEntry = null;
            if (!string.IsNullOrWhiteSpace(request.RepoId)) {
                repoCheck = CheckRepoTypo(request.RepoId, reg);
                if (repoCheck.IsTypo) {
                    allowed = false;
                    status = "REPO_TYPO_BLOCKED";
                    errors.Add(repoCheck.Reason);
                } else if (repoCheck.IsUpstreamTypoLive) {
                    warnings.Add("Upstream live repo uses literal typo '" + repoCheck.RepoId + "'.");
                }
                repoEntry = reg.FindRepo(request.RepoId);
                if (repoEntry != null && repoEntry.PolicyTags != null && repoEntry.PolicyTags.Contains("lco_sibling_present")) {
                    warnings.Add("Repo hosts opaque LCO-* sibling packs; exclude LCO-* files from presets.");
                }
            }

            if (IsOpaqueLcoFilename(request.Rfilename)) {
                allowed = false;
                status = "REJECT_OPAQUE_LCO";
                errors.Add("Opaque LCO-packed artifact '" + SanitizeUntrusted(request.Rfilename) + "' is blocked in M11.");
            }

            M11FileIdentityResult fileCheck = null;
            if (request.SizeBytes.HasValue || request.Sha256 != null) {
                fileCheck = VerifyFileIdentity(request.SizeBytes, request.Sha256, reg);
                if (!fileCheck.Allowed) {
                    allowed = false;
                    status = fileCheck.Status;
                    errors.Add(fileCheck.Reason);
                } else {
                    if (status == "ALLOW") status = fileCheck.Status;
                    if (repoEntry == null && fileCheck.RepoId != null)
                        repoEntry = reg.FindRepo(fileCheck.RepoId);
                }
            }

            M11LicensePolicyResult policyCheck = null;
            if (repoEntry != null) {
                policyCheck = EvaluateLicensePolicy(
                    repoEntry,
                    request.CommercialUse,
                    request.UserTerritory,
                    request.AnnualRevenueUsd,
                    request.HostedService);
                if (!policyCheck.Allowed) {
                    allowed = false;
                    status = policyCheck.Decision;
                    errors.AddRange(policyCheck.Reasons);
                } else if (status == "ALLOW" && policyCheck.Decision != "ALLOW") {
                    status = policyCheck.Decision;
                }
                if (policyCheck.Conditions != null && policyCheck.Conditions.Contains("lco_sibling_present")) {
                    string w = "MiniCPM-o opaque LCO-* sibling warning: keep non-LCO split packs only.";
                    if (!warnings.Contains(w)) warnings.Add(w);
                }
            }

            M11CohereCompatResult cohereCheck = null;
            if (request.CohereItems != null && request.CohereItems.Length > 0) {
                cohereCheck = CheckCohereCompatibility(request.CohereItems, reg, request.TargetRuntime);
                if (!cohereCheck.Compatible) {
                    allowed = false;
                    status = "COHERE_ARCH_MISMATCH";
                    errors.AddRange(cohereCheck.Errors);
                }
            }

            return new M11ArtifactValidationResult {
                Allowed = allowed,
                Status = status,
                RepoCheck = repoCheck,
                FileCheck = fileCheck,
                PolicyCheck = policyCheck,
                CohereCheck = cohereCheck,
                Warnings = warnings.ToArray(),
                Errors = errors.ToArray()
            };
        }

        // ---- Pure C# PCM RIFF/WAVE Generator & Bounds Validator ----

        internal static byte[] MakeWavBytes(
            int sampleRate = 16000,
            int channels = 1,
            int sampwidth = 2,
            double durationSec = 0.25,
            double freqHz = 440.0)
        {
            if (sampwidth != 2) throw new ArgumentException("MakeWavBytes supports 16-bit PCM (sampwidth=2)");
            if (channels < 1 || channels > 2) throw new ArgumentException("channels must be 1 or 2");
            if (sampleRate < 1) throw new ArgumentException("sampleRate must be positive");
            if (!W9Compat.IsFinite(durationSec) || durationSec <= 0.0) throw new ArgumentException("durationSec must be positive finite");

            int numFrames = Math.Max(1, (int)W9Compat.RoundHalfToEven(sampleRate * durationSec, 0));
            int dataLen = checked(numFrames * channels * 2);
            int byteRate = checked(sampleRate * channels * sampwidth);
            ushort blockAlign = (ushort)(channels * sampwidth);
            int riffSize = checked(36 + dataLen);

            var wav = new byte[44 + dataLen];
            WriteAscii4(wav, 0, "RIFF");
            WriteUInt32LE(wav, 4, (uint)riffSize);
            WriteAscii4(wav, 8, "WAVE");
            WriteAscii4(wav, 12, "fmt ");
            WriteUInt32LE(wav, 16, 16u);
            WriteUInt16LE(wav, 20, 1); // PCM
            WriteUInt16LE(wav, 22, (ushort)channels);
            WriteUInt32LE(wav, 24, (uint)sampleRate);
            WriteUInt32LE(wav, 28, (uint)byteRate);
            WriteUInt16LE(wav, 32, blockAlign);
            WriteUInt16LE(wav, 34, (ushort)(sampwidth * 8));
            WriteAscii4(wav, 36, "data");
            WriteUInt32LE(wav, 40, (uint)dataLen);

            int offset = 44;
            for (int i = 0; i < numFrames; i++) {
                short sample = (short)(12000.0 * Math.Sin(2.0 * Math.PI * freqHz * i / sampleRate));
                for (int ch = 0; ch < channels; ch++) {
                    wav[offset] = (byte)(sample & 0xFF);
                    wav[offset + 1] = (byte)((sample >> 8) & 0xFF);
                    offset += 2;
                }
            }
            return wav;
        }

        internal static M11WavInfo ParseAndValidateWav(
            byte[] data,
            int minSampleRate = MinSampleRate,
            int maxSampleRate = MaxSampleRate,
            double minDurationSec = MinAudioDurationS,
            double maxDurationSec = MaxAudioDurationS)
        {
            if (data == null || data.Length < 44)
                throw new ArgumentException("WAV too short (" + (data == null ? 0 : data.Length) + " < 44 bytes)");
            if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F' ||
                data[8] != 'W' || data[9] != 'A' || data[10] != 'V' || data[11] != 'E')
                throw new ArgumentException("missing RIFF/WAVE magic header");

            uint riffSizeU = ReadUInt32LE(data, 4);
            long limit = (long)riffSizeU + 8L;
            if (limit > data.Length)
                throw new ArgumentException("truncated RIFF payload (declared " + limit + ", got " + data.Length + ")");

            long pos = 12;
            bool hasFmt = false;
            bool hasData = false;
            int audioFormat = 0, channels = 0, sampleRate = 0, byteRate = 0, blockAlign = 0, bitsPerSample = 0;
            uint dataSize = 0;

            while (pos + 8L <= limit) {
                string chunkId = Encoding.ASCII.GetString(data, (int)pos, 4);
                uint chunkSize = ReadUInt32LE(data, (int)pos + 4);
                long payloadStart = pos + 8L;
                long payloadEnd = payloadStart + chunkSize;
                if (payloadEnd > data.Length)
                    throw new ArgumentException("chunk '" + SanitizeUntrusted(chunkId) + "' overflows file length");
                if (chunkId == "fmt ") {
                    if (chunkSize < 16u) throw new ArgumentException("fmt chunk shorter than 16 bytes");
                    audioFormat = ReadUInt16LE(data, (int)payloadStart);
                    channels = ReadUInt16LE(data, (int)payloadStart + 2);
                    uint srU = ReadUInt32LE(data, (int)payloadStart + 4);
                    uint brU = ReadUInt32LE(data, (int)payloadStart + 8);
                    blockAlign = ReadUInt16LE(data, (int)payloadStart + 12);
                    bitsPerSample = ReadUInt16LE(data, (int)payloadStart + 14);
                    if (srU > int.MaxValue || brU > int.MaxValue) throw new ArgumentException("fmt rate overflows Int32");
                    sampleRate = (int)srU;
                    byteRate = (int)brU;
                    hasFmt = true;
                } else if (chunkId == "data") {
                    dataSize = chunkSize;
                    hasData = true;
                }
                pos = payloadEnd + (chunkSize & 1u);
            }

            if (!hasFmt) throw new ArgumentException("missing fmt chunk");
            if (!hasData) throw new ArgumentException("missing data chunk");
            if (audioFormat != 1 && audioFormat != 3)
                throw new ArgumentException("unsupported WAV format tag " + audioFormat + " (expected PCM=1 or float=3)");
            if (channels != 1 && channels != 2)
                throw new ArgumentException("unsupported channel count " + channels);
            if (bitsPerSample != 16 && bitsPerSample != 24 && bitsPerSample != 32)
                throw new ArgumentException("unsupported bits_per_sample " + bitsPerSample);
            if (sampleRate < minSampleRate || sampleRate > maxSampleRate)
                throw new ArgumentException("sample_rate " + sampleRate + " out of bounds [" + minSampleRate + ", " + maxSampleRate + "]");
            int expectedBlockAlign = channels * (bitsPerSample / 8);
            if (blockAlign != expectedBlockAlign)
                throw new ArgumentException("invalid block_align " + blockAlign + " != " + expectedBlockAlign);
            if ((long)byteRate != (long)sampleRate * expectedBlockAlign)
                throw new ArgumentException("invalid byte_rate in fmt header");
            if (dataSize == 0 || (dataSize % (uint)expectedBlockAlign) != 0)
                throw new ArgumentException("invalid data chunk size " + dataSize + " for block_align " + expectedBlockAlign);

            double durationS = (double)(dataSize / (uint)expectedBlockAlign) / sampleRate;
            if (durationS < minDurationSec || durationS > maxDurationSec)
                throw new ArgumentException("duration " + durationS.ToString("F3", CultureInfo.InvariantCulture) + "s out of bounds [" + minDurationSec + ", " + maxDurationSec + "]");

            return new M11WavInfo {
                AudioFormat = audioFormat,
                Channels = channels,
                SampleRate = sampleRate,
                ByteRate = byteRate,
                BlockAlign = blockAlign,
                BitsPerSample = bitsPerSample,
                DataBytes = (int)dataSize,
                DurationSec = W9Compat.RoundHalfToEven(durationS, 4)
            };
        }

        internal static M11ConformanceReport EvaluateConformanceExchanges(M11ConformanceEvaluationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            string safeBase = ValidateLoopbackBaseUrl(request.BaseUrl);
            string authToken = string.IsNullOrEmpty(request.AuthToken) ? null : request.AuthToken;
            string wrongTok = string.IsNullOrEmpty(request.WrongProbeToken) ? "sk-wrong-probe-token-0000" : request.WrongProbeToken;
            var checks = new List<M11ConformanceCheckResult>();

            M11ConformanceExchange[] exchanges = request.Exchanges ?? Array.Empty<M11ConformanceExchange>();
            for (int i = 0; i < exchanges.Length; i++) {
                M11ConformanceExchange ex = exchanges[i];
                if (ex == null) continue;
                bool leakedConfigured = HasTokenLeak(ex, authToken);
                bool leakedProbe = HasTokenLeak(ex, ex.RequestAuthToken) || HasTokenLeak(ex, wrongTok);
                bool isRedirect = ex.HttpStatus >= 300 && ex.HttpStatus < 400;
                bool passed;
                string detail;

                if (isRedirect) {
                    passed = false;
                    detail = "Redirects forbidden by loopback conformance harness";
                } else if (ex.Name == "transcriptions_empty_rejected" || ex.Name == "speech_empty_input_rejected") {
                    passed = ex.HttpStatus == 400 && !leakedConfigured;
                    detail = "expected 400, got " + ex.HttpStatus;
                } else if (ex.Name == "transcriptions_non_wav_rejected") {
                    passed = (ex.HttpStatus == 400 || ex.HttpStatus == 415) && !leakedConfigured;
                    detail = "expected 400/415, got " + ex.HttpStatus;
                } else if (ex.Name == "transcriptions_oversize_rejected") {
                    passed = ex.HttpStatus == 413 && !leakedConfigured;
                    detail = "expected 413, got " + ex.HttpStatus;
                } else if (ex.Name == "transcriptions_bad_format_rejected") {
                    passed = (ex.HttpStatus == 400 || ex.HttpStatus == 422) && !leakedConfigured;
                    detail = "expected 400/422, got " + ex.HttpStatus;
                } else if (ex.Name == "transcriptions_missing_auth_401" || ex.Name == "speech_missing_auth_401") {
                    passed = ex.HttpStatus == 401 && !leakedConfigured;
                    detail = "expected 401, got " + ex.HttpStatus;
                } else if (ex.Name == "transcriptions_wrong_auth_401_redacted") {
                    passed = ex.HttpStatus == 401 && !leakedConfigured && !leakedProbe;
                    detail = passed ? "401 w/ zero token echo" : "401 auth leak or wrong status " + ex.HttpStatus;
                } else if (ex.Name == "speech_wav_valid") {
                    if (ex.HttpStatus != 200 || leakedConfigured) {
                        passed = false;
                        detail = "expected 200 w/ no leak, got " + ex.HttpStatus;
                    } else {
                        try {
                            M11WavInfo wi = ParseAndValidateWav(ex.ResponseBytes);
                            passed = true;
                            detail = "RIFF OK sr=" + wi.SampleRate + "Hz dur=" + wi.DurationSec + "s";
                        } catch (ArgumentException argEx) {
                            passed = false;
                            detail = "invalid WAV: " + argEx.Message;
                        }
                    }
                } else if (ex.Name == "speech_invalid_voice_rejected") {
                    passed = (ex.HttpStatus == 400 || ex.HttpStatus == 404) && !leakedConfigured;
                    detail = "expected 400/404, got " + ex.HttpStatus;
                } else if (ex.Name == "speech_invalid_format_rejected") {
                    passed = (ex.HttpStatus == 400 || ex.HttpStatus == 415 || ex.HttpStatus == 422) && !leakedConfigured;
                    detail = "expected 400/415/422, got " + ex.HttpStatus;
                } else if (ex.Name == "speech_oversize_input_rejected") {
                    passed = (ex.HttpStatus == 400 || ex.HttpStatus == 413) && !leakedConfigured;
                    detail = "expected 400/413, got " + ex.HttpStatus;
                } else {
                    passed = ex.HttpStatus == 200 && !leakedConfigured && !leakedProbe;
                    detail = passed ? "OK" : "HTTP " + ex.HttpStatus + (leakedConfigured || leakedProbe ? " (token leak detected)" : "");
                }

                checks.Add(new M11ConformanceCheckResult {
                    Name = ex.Name,
                    Passed = passed,
                    Status = ex.HttpStatus,
                    Detail = RedactConformanceText(detail, authToken, 300)
                });
            }

            int passedCount = checks.Count(c => c.Passed);
            return new M11ConformanceReport {
                BaseUrl = safeBase,
                AuthEnabled = authToken != null,
                TotalChecks = checks.Count,
                Passed = passedCount,
                Failed = checks.Count - passedCount,
                Ok = checks.Count > 0 && passedCount == checks.Count,
                Checks = checks.ToArray()
            };
        }

        static bool HasTokenLeak(M11ConformanceExchange ex, string secret)
        {
            if (string.IsNullOrEmpty(secret)) return false;
            if (!string.IsNullOrEmpty(ex.ResponseBody) && ex.ResponseBody.IndexOf(secret, StringComparison.Ordinal) >= 0)
                return true;
            if (ex.ResponseBytes != null && ex.ResponseBytes.Length > 0) {
                string txt = Encoding.UTF8.GetString(ex.ResponseBytes);
                if (txt.IndexOf(secret, StringComparison.Ordinal) >= 0) return true;
            }
            if (ex.ResponseHeaders != null) {
                foreach (var kv in ex.ResponseHeaders) {
                    if (kv.Value != null && kv.Value.IndexOf(secret, StringComparison.Ordinal) >= 0)
                        return true;
                }
            }
            return false;
        }

        static void WriteAscii4(byte[] buf, int offset, string tag)
        {
            buf[offset] = (byte)tag[0];
            buf[offset + 1] = (byte)tag[1];
            buf[offset + 2] = (byte)tag[2];
            buf[offset + 3] = (byte)tag[3];
        }

        static void WriteUInt16LE(byte[] buf, int offset, ushort val)
        {
            buf[offset] = (byte)(val & 0xFF);
            buf[offset + 1] = (byte)((val >> 8) & 0xFF);
        }

        static void WriteUInt32LE(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)(val & 0xFF);
            buf[offset + 1] = (byte)((val >> 8) & 0xFF);
            buf[offset + 2] = (byte)((val >> 16) & 0xFF);
            buf[offset + 3] = (byte)((val >> 24) & 0xFF);
        }

        static ushort ReadUInt16LE(byte[] buf, int offset)
        {
            return (ushort)(buf[offset] | (buf[offset + 1] << 8));
        }

        static uint ReadUInt32LE(byte[] buf, int offset)
        {
            return (uint)(buf[offset] | (buf[offset + 1] << 8) | (buf[offset + 2] << 16) | (buf[offset + 3] << 24));
        }
    }
}
