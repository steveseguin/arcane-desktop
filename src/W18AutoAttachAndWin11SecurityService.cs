// Pure C# 7.3 / .NET Framework 4.8 services for Track W18 parity & security:
//   1. pull_autoattach (Kit #7 v1.1 Patch B): companion auto-ON planner (lora, vision/mmproj,
//      drafter/dflash/mtp/draft, omni audio/tts/token2wav) with opt-outs and fail-closed
//      missing/corrupt companion checks, exact-size SHA-256 license-collision registry
//      (Parakeet-Air, LTX-2.5, F5-TTS), and strict BOM/UTF-32 rejection.
//   2. cli_p0 v1.1 & U7: Win11 safe ZIP entry validator (backslash, traversal, leading slash,
//      drive letters, UNC, ADS, NUL/control chars, trailing dots/spaces, Win32 reserved device
//      names, encrypted/non-regular mode rejection, raw LFH & Info-ZIP 0x7075 Unicode Path
//      extra-field mismatch guards) and transactional active/staged/backup swap planner.
//   3. P0-1 spaced home-path PII scrubber & #934 deterministic duplicate-PCI VRAM matcher
//      (exact PCI BDF / InstanceId / boundary ranking, 64-bit qwMemorySize, ambiguity flag,
//      strict loopback preservation).
//
// Pure managed C# 7.3, pure ASCII, net48-compatible (no pointers or directives).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // =========================================================================
    // 1. Companion Auto-ON & Exact-Size SHA-256 License-Collision Guard
    // =========================================================================

    internal sealed class CollisionSafeAlternative
    {
        internal string RepoId { get; set; } = "";
        internal string Rfilename { get; set; } = "";
        internal string Sha256 { get; set; } = "";
        internal string License { get; set; } = "";

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["repo_id"] = RepoId,
                ["rfilename"] = Rfilename,
                ["sha256"] = Sha256,
                ["license"] = License
            };
        }
    }

    internal sealed class CollisionVariantInfo
    {
        internal string Sha256 { get; set; } = "";
        internal string RepoId { get; set; } = "";
        internal string Rfilename { get; set; } = "";
        internal string Revision { get; set; } = "";
        internal string Verdict { get; set; } = "";
        internal string License { get; set; } = "";
        internal string Reason { get; set; } = "";
    }

    internal sealed class CollisionGroupDefinition
    {
        internal string Id { get; set; } = "";
        internal string Severity { get; set; } = "";
        internal long SharedBytes { get; set; }
        internal string Description { get; set; } = "";
        internal CollisionSafeAlternative SafeAlternative { get; set; }
        internal Dictionary<string, CollisionVariantInfo> Variants { get; set; } =
            new Dictionary<string, CollisionVariantInfo>(StringComparer.Ordinal);
    }

    internal sealed class CollisionCheckResult
    {
        internal bool Ok { get; set; }
        internal string Status { get; set; } = "";
        internal long SizeBytes { get; set; }
        internal string Sha256 { get; set; } = "";
        internal string CollisionGroupId { get; set; }
        internal string MatchedRepoId { get; set; }
        internal string MatchedRfilename { get; set; }
        internal string Verdict { get; set; }
        internal string LicenseNote { get; set; }
        internal CollisionSafeAlternative SafeAlternative { get; set; }
        internal string Message { get; set; } = "";

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = W18AutoAttachAndWin11SecurityService.PullAutoAttachSchemaVersion,
                ["ok"] = Ok,
                ["status"] = Status,
                ["size_bytes"] = SizeBytes,
                ["sha256"] = Sha256,
                ["collision_group_id"] = CollisionGroupId,
                ["matched_repo_id"] = MatchedRepoId,
                ["matched_rfilename"] = MatchedRfilename,
                ["verdict"] = Verdict,
                ["license_note"] = LicenseNote,
                ["safe_alternative"] = SafeAlternative == null ? null : SafeAlternative.ToPublicJsonObject(),
                ["message"] = Message
            };
        }
    }

    internal sealed class CompanionArtifactSpec
    {
        internal string Filename { get; set; } = "";
        internal string HfRepo { get; set; } = "";
        internal string Revision { get; set; } = "main";
        internal long BytesSize { get; set; }
        internal string Sha256 { get; set; } = "";
        internal string Role { get; set; } = "main";
        internal string HfSubdir { get; set; } = "";
        internal bool Supported { get; set; } = true;
        internal double DefaultScale { get; set; } = 1.0;
        internal bool? IsEmbedding { get; set; }
    }

    internal sealed class CompanionEntryDescriptor
    {
        internal string Id { get; set; } = "";
        internal string Architecture { get; set; } = "";
        internal string Modality { get; set; } = "text";
        internal IReadOnlyList<CompanionArtifactSpec> Files { get; set; } = Array.Empty<CompanionArtifactSpec>();
        internal string LocalPath { get; set; }
        internal string DrafterPath { get; set; }
        internal string VisionPath { get; set; }
        internal string LoraPath { get; set; }
    }

    internal sealed class CompanionSkippedSpec
    {
        internal CompanionArtifactSpec Spec { get; set; }
        internal string Reason { get; set; } = "";
    }

    internal sealed class CompanionSelectionOptions
    {
        internal bool NoLora { get; set; }
        internal bool NoVision { get; set; }
        internal bool NoDrafter { get; set; }
        internal bool IncludeAudio { get; set; }
        internal bool IncludeTts { get; set; }
        internal bool Omni { get; set; }
        internal string PleOverride { get; set; }
        internal bool EnforceCollisionGuard { get; set; } = true;
    }

    internal sealed class CompanionSelectionResult
    {
        internal bool Ok { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal CollisionCheckResult CollisionFailure { get; set; }
        internal CompanionArtifactSpec[] SelectedSpecs { get; set; } = Array.Empty<CompanionArtifactSpec>();
        internal CompanionSkippedSpec[] SkippedSpecs { get; set; } = Array.Empty<CompanionSkippedSpec>();
        internal bool IncludeLora { get; set; }
        internal bool IncludeVision { get; set; }
        internal bool IncludeDrafter { get; set; }
        internal bool IncludeAudio { get; set; }
        internal bool IncludeTts { get; set; }
        internal long TotalBytes { get; set; }
        internal bool HasVisionCompanion { get; set; }
        internal bool HasLoraCompanion { get; set; }
        internal bool HasDrafterCompanion { get; set; }
        internal string Summary { get; set; } = "";

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            var selected = new List<object>();
            for (int i = 0; i < SelectedSpecs.Length; i++) {
                CompanionArtifactSpec s = SelectedSpecs[i];
                selected.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["filename"] = s.Filename ?? "",
                    ["hf_repo"] = s.HfRepo ?? "",
                    ["role"] = s.Role ?? "main",
                    ["bytes_size"] = s.BytesSize,
                    ["sha256"] = s.Sha256 ?? ""
                });
            }
            var skipped = new List<object>();
            for (int i = 0; i < SkippedSpecs.Length; i++) {
                CompanionArtifactSpec s = SkippedSpecs[i].Spec;
                skipped.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["filename"] = s == null ? "" : (s.Filename ?? ""),
                    ["hf_repo"] = s == null ? "" : (s.HfRepo ?? ""),
                    ["role"] = s == null ? "" : (s.Role ?? "main"),
                    ["bytes_size"] = s == null ? 0L : s.BytesSize,
                    ["sha256"] = s == null ? "" : (s.Sha256 ?? ""),
                    ["reason"] = SkippedSpecs[i].Reason ?? ""
                });
            }
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = W18AutoAttachAndWin11SecurityService.PullAutoAttachSchemaVersion,
                ["ok"] = Ok,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["selected"] = selected,
                ["skipped"] = skipped,
                ["include_lora"] = IncludeLora,
                ["include_vision"] = IncludeVision,
                ["include_drafter"] = IncludeDrafter,
                ["include_audio"] = IncludeAudio,
                ["include_tts"] = IncludeTts,
                ["total_bytes"] = TotalBytes,
                ["has_vision_companion"] = HasVisionCompanion,
                ["has_lora_companion"] = HasLoraCompanion,
                ["has_drafter_companion"] = HasDrafterCompanion,
                ["summary"] = Summary
            };
        }
    }

    internal sealed class AutoAttachFlagsResult
    {
        internal bool Ok { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string[] Flags { get; set; } = Array.Empty<string>();

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["ok"] = Ok,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["flags"] = Flags
            };
        }
    }

    internal sealed class StrictUtf8DecodeResult
    {
        internal bool Ok { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string Text { get; set; }
    }

    // =========================================================================
    // 2. Win11 Safe ZIP Extraction & Transactional Swap Plan (cli_p0 v1.1 + U7)
    // =========================================================================

    internal sealed class ZipEntryValidationResult
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string EntryName { get; set; } = "";
        internal string NormalizedName { get; set; } = "";
        internal string ReservedNameHit { get; set; }
        internal bool IsRootDirectory { get; set; }

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["entry_name"] = EntryName,
                ["normalized_name"] = NormalizedName,
                ["reserved_name_hit"] = ReservedNameHit,
                ["is_root_directory"] = IsRootDirectory
            };
        }
    }

    internal sealed class Zip0x7075ParseResult
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string[] AppliedUnicodePaths { get; set; } = Array.Empty<string>();
    }

    internal sealed class TransactionalSwapStep
    {
        internal int Order { get; set; }
        internal string Id { get; set; } = "";
        internal string Action { get; set; } = "";
        internal string SourcePath { get; set; }
        internal string TargetPath { get; set; }
        internal bool MutatesActiveDir { get; set; }
        internal bool Destructive { get; set; }

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["order"] = Order,
                ["id"] = Id,
                ["action"] = Action,
                ["source_path"] = SourcePath,
                ["target_path"] = TargetPath,
                ["mutates_active_dir"] = MutatesActiveDir,
                ["destructive"] = Destructive
            };
        }
    }

    internal sealed class TransactionalSwapPlan
    {
        internal bool Accepted { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string ActiveDir { get; set; } = "";
        internal string StagedDir { get; set; } = "";
        internal string BackupDir { get; set; } = "";
        internal string LockPath { get; set; } = "";
        internal string FailedDir { get; set; } = "";
        internal bool ActiveDirExists { get; set; }
        internal bool StagingHashVerified { get; set; }
        internal bool DeletesActiveBeforeVerification { get; set; }
        internal bool DeletesActiveBeforeBackup { get; set; }
        internal bool RequiresExclusiveLock { get; set; } = true;
        internal bool RequiresSameVolume { get; set; } = true;
        internal TransactionalSwapStep[] Steps { get; set; } = Array.Empty<TransactionalSwapStep>();
        internal TransactionalSwapStep[] RollbackSteps { get; set; } = Array.Empty<TransactionalSwapStep>();

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["accepted"] = Accepted,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["active_dir"] = ActiveDir,
                ["staged_dir"] = StagedDir,
                ["backup_dir"] = BackupDir,
                ["lock_path"] = LockPath,
                ["failed_dir"] = FailedDir,
                ["active_dir_exists"] = ActiveDirExists,
                ["staging_hash_verified"] = StagingHashVerified,
                ["deletes_active_before_verification"] = DeletesActiveBeforeVerification,
                ["deletes_active_before_backup"] = DeletesActiveBeforeBackup,
                ["requires_exclusive_lock"] = RequiresExclusiveLock,
                ["requires_same_volume"] = RequiresSameVolume,
                ["steps"] = Steps.Select(s => s.ToPublicJsonObject()).ToArray(),
                ["rollback_steps"] = RollbackSteps.Select(s => s.ToPublicJsonObject()).ToArray()
            };
        }
    }

    // =========================================================================
    // 3. #934 Deterministic Duplicate-PCI VRAM Matcher
    // =========================================================================

    internal sealed class PciAdapterCandidate
    {
        internal int AdapterIndex { get; set; }
        internal string PnpDeviceId { get; set; } = "";
        internal string InstanceId { get; set; } = "";
        internal string PciBdf { get; set; } = "";
        internal string VendorHex { get; set; } = "";
        internal string DeviceHex { get; set; } = "";
        internal string DriverDesc { get; set; } = "";
        internal string DriverVersion { get; set; } = "";
        internal ulong? AdapterRamBytesU32 { get; set; }
    }

    internal sealed class RegistryVramRecord
    {
        internal string RegKey { get; set; } = "";
        internal string MatchingId { get; set; } = "";
        internal string InstanceId { get; set; } = "";
        internal string PnpDeviceId { get; set; } = "";
        internal string PciBdf { get; set; } = "";
        internal string DriverDesc { get; set; } = "";
        internal string DriverVersion { get; set; } = "";
        internal ulong QwMemorySizeBytes { get; set; }
    }

    internal sealed class PciVramMatchResult
    {
        internal int AdapterIndex { get; set; }
        internal string PnpDeviceId { get; set; } = "";
        internal string PciBdf { get; set; } = "";
        internal string VendorHex { get; set; } = "";
        internal string DeviceHex { get; set; } = "";
        internal bool Matched { get; set; }
        internal RegistryVramRecord MatchedRecord { get; set; }
        internal string MatchedRegKey { get; set; } = "";
        internal bool Ambiguous { get; set; }
        internal string MatchTier { get; set; } = "none";
        internal int CandidateCount { get; set; }
        internal ulong VramBytes { get; set; }
        internal double VramGiB { get; set; }
        internal string VramSource { get; set; } = "none";
        internal bool AdapterRamCappedU32 { get; set; }

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["adapter_index"] = AdapterIndex,
                ["pnp_device_id"] = PnpDeviceId,
                ["pci_bdf"] = PciBdf,
                ["vendor_hex"] = VendorHex,
                ["device_hex"] = DeviceHex,
                ["matched"] = Matched,
                ["matched_reg_key"] = MatchedRegKey,
                ["ambiguous"] = Ambiguous,
                ["match_tier"] = MatchTier,
                ["candidate_count"] = CandidateCount,
                ["vram_bytes"] = VramBytes,
                ["vram_gib"] = VramGiB,
                ["vram_source"] = VramSource,
                ["adapter_ram_capped_u32"] = AdapterRamCappedU32
            };
        }
    }

    // =========================================================================
    // Main Track W18 Service
    // =========================================================================

    internal sealed class W18AutoAttachAndWin11SecurityService
    {
        internal const string PullAutoAttachSchemaVersion = "arcane.pull_autoattach.v1";

        internal const long ParakeetCollisionBytes = 485425504L;
        internal const string ParakeetAirSha256 = "14c12436640ccdd6f6890e791751454728897b7494ccbc0adb4a358a290e4fdb";
        internal const string ParakeetTdtSha256 = "b68557be1e3c40207fd7c4bd9d63f1d3316b963f15325bfb0cc16a8bb0ffd181";

        internal const long Ltx25CollisionBytes = 21504034224L;
        internal const string Ltx25DistilledSha256 = "c4279eeff115cbeaca494bd2183e7d768c38fe85a184dc6afbb7159157c44334";
        internal const string Ltx25DevSha256 = "2edbdb4465cd6c3b532cd67a31ddb38a63e97dcad20be3729675e2a4e8caf92b";

        internal const long F5TtsCollisionBytes = 1348435761L;
        internal const string F5TtsBaseSha256 = "670900fd14e6c458b95da6e9ed317cdb20dbaf7a1c02ac06a05475a9d32b6a38";
        internal const string F5TtsNoZeroInitSha256 = "790d5b83e2afea3cc879fabfed58b2b4da214c882ef34513adfed82684a4c47f";

        internal const string RedactedHomeToken = "<USER_HOME>";
        internal const string RedactedUserToken = "<USER>";

        const FileAttributes ReparsePointFlag = FileAttributes.ReparsePoint;
        const ulong AdapterRamU32CapThreshold = 4293918720UL;
        const double BytesPerGiB = 1073741824.0;

        static readonly Regex Sha256Regex = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex WinReservedRegex = new Regex("^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex PnpHasInstanceRegex = new Regex(@"^[^\\]+\\[^\\]+\\.+$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex SubsysRegex = new Regex(@"SUBSYS_([0-9A-F]{8})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex RevRegex = new Regex(@"REV_([0-9A-F]{2})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex BdfNormalizedRegex = new Regex(@"^(?:([0-9a-f]{4}):)?([0-9a-f]{2}:[0-9a-f]{2}\.[0-7])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        // P0-1 spaced home-path regexes (strict order: WSL -> Windows/file-URI -> POSIX).
        static readonly Regex WslHomePathRegex = new Regex(
            @"(?<![A-Za-z0-9_])/mnt/[A-Za-z]/Users/(?!<USER_HOME>)[^\\/""'\r\n\t\v\f<>|:,;)\]}]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex WindowsHomePathRegex = new Regex(
            @"[A-Za-z]:(?:\\\\|\\|/)+Users(?:\\\\|\\|/)+(?!<USER_HOME>)[^\\/""'\r\n\t\v\f<>|:,;)\]}]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex PosixHomePathRegex = new Regex(
            @"(?<![A-Za-z0-9_])/(?:home|Users)/(?!<USER_HOME>)[^\\/""'\r\n\t\v\f<>|:,;)\]}]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly HashSet<string> WinReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        static readonly HashSet<string> SafeIdentitySkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "", "user", "admin", "administrator", "root", "system", "default", "public",
            "guest", "none", "null", "unknown", "test", "all", "home", "localhost",
            "127.0.0.1", "::1", "0.0.0.0"
        };

        static readonly uint[] Crc32Table = BuildCrc32Table();

        static readonly CollisionGroupDefinition[] DefaultCollisionGroups = BuildDefaultCollisionGroups();

        static readonly string[] VramTierNames = {
            "ven_dev_fallback",
            "desc_or_ver_fallback",
            "matching_id_boundary",
            "exact_instance",
            "exact_bdf"
        };

        static uint[] BuildCrc32Table()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++) {
                uint c = i;
                for (int bit = 0; bit < 8; bit++) {
                    c = (c & 1u) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                }
                table[i] = c;
            }
            return table;
        }

        static CollisionGroupDefinition[] BuildDefaultCollisionGroups()
        {
            var parakeetAlt = new CollisionSafeAlternative {
                RepoId = "handy-computer/parakeet-tdt-0.6b-v3-gguf",
                Rfilename = "parakeet-tdt-0.6b-v3-Q4_K_M.gguf",
                Sha256 = ParakeetTdtSha256,
                License = "CC-BY-4.0 (attribution required)"
            };

            return new[] {
                new CollisionGroupDefinition {
                    Id = "parakeet_air_vs_tdt_v3_q4_k_m",
                    Severity = "CRITICAL_CROSS_LICENSE",
                    SharedBytes = ParakeetCollisionBytes,
                    Description = "Exact 485,425,504 B collision between non-commercial webAI Parakeet-Air and CC-BY-4.0 parakeet-tdt-0.6b-v3-Q4_K_M.gguf; SHA-256 is mandatory.",
                    SafeAlternative = parakeetAlt,
                    Variants = new Dictionary<string, CollisionVariantInfo>(StringComparer.Ordinal) {
                        [ParakeetAirSha256] = new CollisionVariantInfo {
                            Sha256 = ParakeetAirSha256,
                            RepoId = "webAI-Official/Parakeet-Air",
                            Rfilename = "Parakeet-Air-Q4_K_M.gguf",
                            Revision = "d4225887c71a8339ba8d80cfe4313669153b7c5a",
                            Verdict = "BLOCK_NC",
                            License = "webAI Non-Commercial License ver. 1.0",
                            Reason = "Blocked: non-commercial license only. Use CC-BY-4.0 parakeet-tdt-0.6b-v3-gguf instead."
                        },
                        [ParakeetTdtSha256] = new CollisionVariantInfo {
                            Sha256 = ParakeetTdtSha256,
                            RepoId = "handy-computer/parakeet-tdt-0.6b-v3-gguf",
                            Rfilename = "parakeet-tdt-0.6b-v3-Q4_K_M.gguf",
                            Revision = "d8d8c32cb2017c57e5307767343e97870f8a7f53",
                            Verdict = "ALLOW_WITH_CONDITIONS",
                            License = "CC-BY-4.0",
                            Reason = "Allowed with attribution required (CC-BY-4.0)."
                        }
                    }
                },
                new CollisionGroupDefinition {
                    Id = "ltx25_distilled_vs_dev_int8_convrot",
                    Severity = "WEIGHT_VARIANT_COLLISION",
                    SharedBytes = Ltx25CollisionBytes,
                    Description = "LTX-2.5 distilled and dev int8-convrot checkpoints share identical 21,504,034,224 B size with distinct SHA-256 digests; SHA-256 is mandatory.",
                    SafeAlternative = null,
                    Variants = new Dictionary<string, CollisionVariantInfo>(StringComparer.Ordinal) {
                        [Ltx25DistilledSha256] = new CollisionVariantInfo {
                            Sha256 = Ltx25DistilledSha256,
                            RepoId = "Lightricks/LTX-2.5",
                            Rfilename = "diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors",
                            Revision = "69ecadd4932572caf956135d41cbcdbd697aa442",
                            Verdict = "ALLOW_WITH_CONDITIONS",
                            License = "LTX-2.x Community License (<$10M ARR free; gated=auto; OFAC clause)",
                            Reason = "Allowed under LTX-2.x Community License conditions (distilled variant)."
                        },
                        [Ltx25DevSha256] = new CollisionVariantInfo {
                            Sha256 = Ltx25DevSha256,
                            RepoId = "Lightricks/LTX-2.5",
                            Rfilename = "diffusion_models/ltx-2.5-22b-dev-transformer-comfy-int8-convrot.safetensors",
                            Revision = "69ecadd4932572caf956135d41cbcdbd697aa442",
                            Verdict = "ALLOW_WITH_CONDITIONS",
                            License = "LTX-2.x Community License (<$10M ARR free; gated=auto; OFAC clause)",
                            Reason = "Allowed under LTX-2.x Community License conditions (dev variant)."
                        }
                    }
                },
                new CollisionGroupDefinition {
                    Id = "f5_tts_v1_base_vs_no_zero_init",
                    Severity = "BLOCKED_VARIANT_COLLISION",
                    SharedBytes = F5TtsCollisionBytes,
                    Description = "Both F5-TTS v1 safetensors variants share identical 1,348,435,761 B size and distinct SHA-256 digests; both are non-commercial CC-BY-NC-4.0 blocked.",
                    SafeAlternative = null,
                    Variants = new Dictionary<string, CollisionVariantInfo>(StringComparer.Ordinal) {
                        [F5TtsBaseSha256] = new CollisionVariantInfo {
                            Sha256 = F5TtsBaseSha256,
                            RepoId = "SWivid/F5-TTS",
                            Rfilename = "F5TTS_v1_Base/model_1250000.safetensors",
                            Revision = "84e5a410d9cead4de2f847e7c9369a6440bdfaca",
                            Verdict = "BLOCK_NC",
                            License = "CC-BY-NC-4.0",
                            Reason = "Blocked: non-commercial CC-BY-NC-4.0 license (Base variant)."
                        },
                        [F5TtsNoZeroInitSha256] = new CollisionVariantInfo {
                            Sha256 = F5TtsNoZeroInitSha256,
                            RepoId = "SWivid/F5-TTS",
                            Rfilename = "F5TTS_v1_Base_no_zero_init/model_1250000.safetensors",
                            Revision = "84e5a410d9cead4de2f847e7c9369a6440bdfaca",
                            Verdict = "BLOCK_NC",
                            License = "CC-BY-NC-4.0",
                            Reason = "Blocked: non-commercial CC-BY-NC-4.0 license (no_zero_init variant)."
                        }
                    }
                }
            };
        }

        internal static IReadOnlyList<CollisionGroupDefinition> GetCollisionGroups()
        {
            return DefaultCollisionGroups;
        }

        // ---------------------------------------------------------------------
        // Section 1: pull_autoattach & Collision Guard
        // ---------------------------------------------------------------------

        internal static bool IsReservedWindowsName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return WinReservedRegex.IsMatch(name);
        }

        internal static bool TryNormalizeSha256(string value, out string normalized, out string error)
        {
            string raw = (value ?? "").Trim().ToLowerInvariant();
            if (raw.StartsWith("sha256:", StringComparison.Ordinal))
                raw = raw.Substring(7).Trim();
            if (raw.Length == 0) {
                normalized = "";
                error = null;
                return true;
            }
            if (!Sha256Regex.IsMatch(raw)) {
                normalized = (value ?? "").Trim();
                error = "Invalid SHA-256 digest (expected 64 hex chars): '" + (value ?? "") + "'";
                return false;
            }
            normalized = raw;
            error = null;
            return true;
        }

        static string CanonicalizeRepo(string value)
        {
            return (value ?? "").Trim().ToLowerInvariant();
        }

        static string CanonicalizeRfile(string value)
        {
            string s = (value ?? "").Trim().Replace('\\', '/');
            int i = 0;
            while (i < s.Length && (s[i] == '.' || s[i] == '/')) i++;
            return s.Substring(i).ToLowerInvariant();
        }

        static string FormatSizeShort(long numBytes)
        {
            if (numBytes <= 0) return "size unknown";
            if (numBytes >= 1000000000L)
                return (numBytes / 1000000000.0).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (numBytes >= 1000000L)
                return (numBytes / 1000000.0).ToString("0", CultureInfo.InvariantCulture) + " MB";
            if (numBytes >= 1000L)
                return (numBytes / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
            return numBytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        static bool IsVisionRole(string role)
        {
            return string.Equals(role, "vision", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, "mmproj", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsDrafterRole(string role)
        {
            return string.Equals(role, "drafter", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, "dflash", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, "mtp", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, "draft", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsEmbeddingSpec(CompanionArtifactSpec spec)
        {
            if (spec == null) return false;
            if (spec.IsEmbedding.HasValue) return spec.IsEmbedding.Value;
            string role = spec.Role ?? "";
            string filename = spec.Filename ?? "";
            return string.Equals(role, "engram", StringComparison.OrdinalIgnoreCase) ||
                   (string.Equals(role, "shard", StringComparison.OrdinalIgnoreCase) &&
                    filename.StartsWith("Qwen4-", StringComparison.Ordinal) &&
                    filename.EndsWith("-00002-of-00002.gguf", StringComparison.Ordinal));
        }

        static bool HasPathReparseOrReservedComponent(string path, Func<string, bool> isReparseOrSymlink, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path)) {
                error = "Path must not be empty.";
                return true;
            }
            string[] segments = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++) {
                string seg = segments[i];
                if (seg.Length == 2 && seg[1] == ':' && IsAsciiLetter(seg[0])) continue;
                if (IsReservedWindowsName(seg)) {
                    error = "Refusing Windows reserved device path component: '" + seg + "'.";
                    return true;
                }
            }
            if (isReparseOrSymlink != null) {
                if (isReparseOrSymlink(path)) {
                    error = "Refusing symlink or Windows reparse point: '" + path + "'.";
                    return true;
                }
                return false;
            }
            try {
                if (File.Exists(path) || Directory.Exists(path)) {
                    FileAttributes attrs = File.GetAttributes(path);
                    if ((attrs & ReparsePointFlag) != 0) {
                        error = "Refusing symlink or Windows reparse point: '" + path + "'.";
                        return true;
                    }
                }
            } catch (Exception ex) {
                error = "Cannot inspect path attributes: " + ex.Message;
                return true;
            }
            return false;
        }

        internal static StrictUtf8DecodeResult DecodeUtf8StrictRejectBom(byte[] data, string source = "<bytes>")
        {
            string label = string.IsNullOrEmpty(source) ? "<bytes>" : source;
            if (data == null) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "NULL_DATA",
                    ErrorMessage = label + ": input bytes must not be null."
                };
            }
            // Check UTF-32 LE before UTF-16 LE because FF FE 00 00 starts with FF FE.
            if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xFE && data[2] == 0x00 && data[3] == 0x00) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "BOM_UTF32_LE",
                    ErrorMessage = label + ": UTF-32 LE BOM rejected; save as UTF-8 without BOM."
                };
            }
            if (data.Length >= 4 && data[0] == 0x00 && data[1] == 0x00 && data[2] == 0xFE && data[3] == 0xFF) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "BOM_UTF32_BE",
                    ErrorMessage = label + ": UTF-32 BE BOM rejected; save as UTF-8 without BOM."
                };
            }
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "BOM_UTF16_LE",
                    ErrorMessage = label + ": UTF-16 LE BOM rejected; save as UTF-8 without BOM."
                };
            }
            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "BOM_UTF16_BE",
                    ErrorMessage = label + ": UTF-16 BE BOM rejected; save as UTF-8 without BOM."
                };
            }
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "BOM_UTF8",
                    ErrorMessage = label + ": UTF-8 BOM rejected; save as UTF-8 without BOM."
                };
            }
            try {
                var strictUtf8 = new UTF8Encoding(false, true);
                return new StrictUtf8DecodeResult {
                    Ok = true,
                    Text = strictUtf8.GetString(data)
                };
            } catch (DecoderFallbackException ex) {
                return new StrictUtf8DecodeResult {
                    Ok = false,
                    ErrorCode = "INVALID_UTF8",
                    ErrorMessage = label + ": invalid UTF-8 sequence: " + ex.Message
                };
            }
        }

        internal static CollisionCheckResult CheckArtifactCollision(
            long sizeBytes,
            string sha256 = null,
            string expectedRepoId = null,
            string expectedRfilename = null,
            IReadOnlyList<CollisionGroupDefinition> registry = null)
        {
            if (sizeBytes < 0) {
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "INVALID_SIZE",
                    SizeBytes = sizeBytes,
                    Sha256 = (sha256 ?? "").Trim(),
                    Message = "size_bytes must be non-negative (got " + sizeBytes.ToString(CultureInfo.InvariantCulture) + ")."
                };
            }

            string digest;
            string shaErr;
            if (!TryNormalizeSha256(sha256, out digest, out shaErr)) {
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "INVALID_SHA256",
                    SizeBytes = sizeBytes,
                    Sha256 = digest,
                    Message = shaErr
                };
            }

            IReadOnlyList<CollisionGroupDefinition> groupsSrc = registry ?? DefaultCollisionGroups;
            var groups = new List<CollisionGroupDefinition>();
            for (int i = 0; i < groupsSrc.Count; i++) {
                if (groupsSrc[i] != null && groupsSrc[i].SharedBytes == sizeBytes)
                    groups.Add(groupsSrc[i]);
            }

            if (groups.Count == 0) {
                return new CollisionCheckResult {
                    Ok = true,
                    Status = "OK",
                    SizeBytes = sizeBytes,
                    Sha256 = digest,
                    Message = "No known exact-size collision for this byte count."
                };
            }

            CollisionGroupDefinition firstGroup = groups[0];
            if (digest.Length == 0) {
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "COLLISION_SHA256_REQUIRED",
                    SizeBytes = sizeBytes,
                    Sha256 = "",
                    CollisionGroupId = firstGroup.Id,
                    SafeAlternative = firstGroup.SafeAlternative,
                    Message = "Refusing size-only match for " + sizeBytes.ToString("N0", CultureInfo.InvariantCulture) +
                              " B (" + firstGroup.Id + "): multiple files share this exact byte size. Verify full SHA-256 first."
                };
            }

            CollisionGroupDefinition matchedGroup = firstGroup;
            CollisionVariantInfo variant = null;
            for (int i = 0; i < groups.Count; i++) {
                CollisionVariantInfo found;
                if (groups[i].Variants != null && groups[i].Variants.TryGetValue(digest, out found)) {
                    matchedGroup = groups[i];
                    variant = found;
                    break;
                }
            }

            if (variant == null) {
                string shortDigest = digest.Length > 12 ? digest.Substring(0, 12) : digest;
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "COLLISION_UNKNOWN_DIGEST",
                    SizeBytes = sizeBytes,
                    Sha256 = digest,
                    CollisionGroupId = firstGroup.Id,
                    SafeAlternative = firstGroup.SafeAlternative,
                    Message = "Unrecognized SHA-256 " + shortDigest + "... for colliding size " +
                              sizeBytes.ToString("N0", CultureInfo.InvariantCulture) + " B (" + firstGroup.Id +
                              "). Refusing until verified against a pinned upstream digest."
                };
            }

            if (string.Equals(variant.Verdict, "BLOCK_NC", StringComparison.Ordinal)) {
                string altHint = "";
                if (matchedGroup.SafeAlternative != null) {
                    altHint = " Safe alternative: " + matchedGroup.SafeAlternative.RepoId +
                              " (" + matchedGroup.SafeAlternative.Rfilename + ", " +
                              matchedGroup.SafeAlternative.License + ").";
                }
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "BLOCKED_LICENSE",
                    SizeBytes = sizeBytes,
                    Sha256 = digest,
                    CollisionGroupId = matchedGroup.Id,
                    MatchedRepoId = variant.RepoId,
                    MatchedRfilename = variant.Rfilename,
                    Verdict = variant.Verdict,
                    LicenseNote = variant.License,
                    SafeAlternative = matchedGroup.SafeAlternative,
                    Message = variant.Reason + " (matched " + variant.RepoId + "/" + variant.Rfilename + ")." + altHint
                };
            }

            bool repoMismatch = expectedRepoId != null &&
                                !string.Equals(CanonicalizeRepo(expectedRepoId), CanonicalizeRepo(variant.RepoId), StringComparison.Ordinal);
            bool fileMismatch = expectedRfilename != null &&
                                !string.Equals(CanonicalizeRfile(expectedRfilename), CanonicalizeRfile(variant.Rfilename), StringComparison.Ordinal);
            if (repoMismatch || fileMismatch) {
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "COLLISION_MISMATCH",
                    SizeBytes = sizeBytes,
                    Sha256 = digest,
                    CollisionGroupId = matchedGroup.Id,
                    MatchedRepoId = variant.RepoId,
                    MatchedRfilename = variant.Rfilename,
                    Verdict = variant.Verdict,
                    LicenseNote = variant.License,
                    SafeAlternative = matchedGroup.SafeAlternative,
                    Message = "SHA-256 mismatch for colliding size " + sizeBytes.ToString("N0", CultureInfo.InvariantCulture) +
                              " B (" + matchedGroup.Id + "): expected " + (expectedRepoId ?? "?") + "/" + (expectedRfilename ?? "?") +
                              ", but digest matches " + variant.RepoId + "/" + variant.Rfilename + "."
                };
            }

            return new CollisionCheckResult {
                Ok = true,
                Status = "OK",
                SizeBytes = sizeBytes,
                Sha256 = digest,
                CollisionGroupId = matchedGroup.Id,
                MatchedRepoId = variant.RepoId,
                MatchedRfilename = variant.Rfilename,
                Verdict = variant.Verdict,
                LicenseNote = variant.License,
                SafeAlternative = matchedGroup.SafeAlternative,
                Message = string.IsNullOrEmpty(variant.Reason)
                    ? ("Verified colliding artifact " + variant.RepoId + "/" + variant.Rfilename + ".")
                    : variant.Reason
            };
        }

        internal static CollisionCheckResult VerifyFileSha256Strict(
            string filePath,
            string expectedSha256 = null,
            string expectedRepoId = null,
            string expectedRfilename = null,
            Func<string, bool> isReparseOrSymlink = null)
        {
            string safetyErr;
            if (HasPathReparseOrReservedComponent(filePath, isReparseOrSymlink, out safetyErr)) {
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "UNSAFE_PATH",
                    SizeBytes = 0,
                    Sha256 = "",
                    Message = safetyErr
                };
            }
            if (!File.Exists(filePath)) {
                return new CollisionCheckResult {
                    Ok = false,
                    Status = "FILE_NOT_FOUND",
                    SizeBytes = 0,
                    Sha256 = "",
                    Message = "File not found: '" + filePath + "'."
                };
            }

            long sizeBytes = 0;
            string actualSha;
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                sizeBytes = fs.Length;
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                actualSha = sb.ToString();
            }

            if (expectedSha256 != null && expectedSha256.Trim().Length > 0) {
                string expectedNorm;
                string normErr;
                if (!TryNormalizeSha256(expectedSha256, out expectedNorm, out normErr)) {
                    return new CollisionCheckResult {
                        Ok = false,
                        Status = "INVALID_SHA256",
                        SizeBytes = sizeBytes,
                        Sha256 = actualSha,
                        Message = normErr
                    };
                }
                if (!string.Equals(actualSha, expectedNorm, StringComparison.Ordinal)) {
                    return new CollisionCheckResult {
                        Ok = false,
                        Status = "COLLISION_MISMATCH",
                        SizeBytes = sizeBytes,
                        Sha256 = actualSha,
                        Message = "Digest mismatch for " + Path.GetFileName(filePath) + ": expected " +
                                  expectedNorm.Substring(0, 12) + "..., got " + actualSha.Substring(0, 12) + "..."
                    };
                }
            }

            return CheckArtifactCollision(sizeBytes, actualSha, expectedRepoId, expectedRfilename);
        }

        internal static bool EntrySupportsVision(CompanionEntryDescriptor entry)
        {
            if (entry == null || entry.Files == null) return false;
            for (int i = 0; i < entry.Files.Count; i++) {
                CompanionArtifactSpec spec = entry.Files[i];
                if (spec != null && spec.Supported && !string.IsNullOrEmpty(spec.HfRepo) && IsVisionRole(spec.Role))
                    return true;
            }
            return false;
        }

        internal static bool EntrySupportsDrafter(CompanionEntryDescriptor entry)
        {
            if (entry == null || entry.Files == null) return false;
            for (int i = 0; i < entry.Files.Count; i++) {
                CompanionArtifactSpec spec = entry.Files[i];
                if (spec != null && spec.Supported && !string.IsNullOrEmpty(spec.HfRepo) && IsDrafterRole(spec.Role))
                    return true;
            }
            return false;
        }

        internal static CompanionSelectionResult ResolveCompanionSelection(
            CompanionEntryDescriptor entry,
            CompanionSelectionOptions options = null)
        {
            if (entry == null) {
                return new CompanionSelectionResult {
                    Ok = false,
                    ErrorCode = "NULL_ENTRY",
                    ErrorMessage = "Companion entry descriptor must not be null."
                };
            }
            var opts = options ?? new CompanionSelectionOptions();
            IReadOnlyList<CompanionArtifactSpec> files = entry.Files ?? Array.Empty<CompanionArtifactSpec>();

            bool wantLora = !opts.NoLora;
            bool hasVision = EntrySupportsVision(entry);
            bool hasDrafter = EntrySupportsDrafter(entry);
            bool hasLora = false;
            for (int i = 0; i < files.Count; i++) {
                CompanionArtifactSpec s = files[i];
                if (s != null && s.Supported && !string.IsNullOrEmpty(s.HfRepo) &&
                    string.Equals(s.Role, "lora", StringComparison.OrdinalIgnoreCase)) {
                    hasLora = true;
                    break;
                }
            }
            // Explicit --no-vision wins even if --omni is set.
            bool wantVision = (hasVision || opts.Omni) && !opts.NoVision;
            bool wantDrafter = !opts.NoDrafter;
            bool wantAudio = opts.IncludeAudio || opts.Omni;
            bool wantTts = opts.IncludeTts || opts.Omni;

            var selected = new List<CompanionArtifactSpec>();
            var skipped = new List<CompanionSkippedSpec>();

            for (int i = 0; i < files.Count; i++) {
                CompanionArtifactSpec spec = files[i];
                if (spec == null) continue;
                string role = string.IsNullOrEmpty(spec.Role) ? "main" : spec.Role.Trim().ToLowerInvariant();
                if (!spec.Supported) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "unsupported" });
                    continue;
                }
                if (string.IsNullOrEmpty(spec.HfRepo)) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "missing_hf_repo" });
                    continue;
                }
                if (role == "drafter_alt") {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "fallback_only" });
                    continue;
                }
                if (role == "lora" && !wantLora) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "opt_out_no_lora" });
                    continue;
                }
                if (IsVisionRole(role) && !wantVision) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "opt_out_no_vision" });
                    continue;
                }
                if (IsDrafterRole(role) && !wantDrafter) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "opt_out_no_drafter" });
                    continue;
                }
                if (role == "audio" && !wantAudio) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "opt_in_audio" });
                    continue;
                }
                if ((role == "tts" || role == "token2wav") && !wantTts) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "opt_in_tts" });
                    continue;
                }
                if (IsEmbeddingSpec(spec) && opts.PleOverride != null) {
                    skipped.Add(new CompanionSkippedSpec { Spec = spec, Reason = "ple_override" });
                    continue;
                }

                if (opts.EnforceCollisionGuard) {
                    string subdir = (spec.HfSubdir ?? "").Trim().Trim('/');
                    string fname = spec.Filename ?? "";
                    string rfile = subdir.Length > 0 ? (subdir + "/" + fname) : fname;
                    CollisionCheckResult col = CheckArtifactCollision(spec.BytesSize, spec.Sha256, spec.HfRepo, rfile);
                    if (!col.Ok) {
                        return new CompanionSelectionResult {
                            Ok = false,
                            ErrorCode = col.Status,
                            ErrorMessage = col.Message,
                            CollisionFailure = col,
                            IncludeLora = wantLora,
                            IncludeVision = wantVision,
                            IncludeDrafter = wantDrafter,
                            IncludeAudio = wantAudio,
                            IncludeTts = wantTts,
                            HasVisionCompanion = hasVision,
                            HasLoraCompanion = hasLora,
                            HasDrafterCompanion = hasDrafter
                        };
                    }
                }

                selected.Add(spec);
            }

            long totalBytes = 0;
            for (int i = 0; i < selected.Count; i++) totalBytes += selected[i].BytesSize;

            var summaryBits = new List<string>();
            var optOuts = new List<string>();
            AddRoleSummaryBit(selected, r => r == "lora", "LoRA adapter", "--no-lora", summaryBits, optOuts);
            AddRoleSummaryBit(selected, IsVisionRole, "vision", "--no-vision", summaryBits, optOuts);
            AddRoleSummaryBit(selected, r => r == "drafter" || r == "draft", "speed drafter", "--no-drafter", summaryBits, optOuts);
            AddRoleSummaryBit(selected, r => r == "dflash", "DFlash drafter", "--no-drafter", summaryBits, optOuts);
            AddRoleSummaryBit(selected, r => r == "mtp", "MTP drafter", "--no-drafter", summaryBits, optOuts);
            AddRoleSummaryBit(selected, r => r == "audio", "audio input", "", summaryBits, optOuts);
            AddRoleSummaryBit(selected, r => r == "tts", "speech output", "", summaryBits, optOuts);

            string summary;
            if (summaryBits.Count > 0) {
                string hint = optOuts.Count > 0
                    ? (" Skip optional extras with " + string.Join(", ", optOuts) + ".")
                    : "";
                summary = "Includes " + string.Join(", ", summaryBits) + ". Total download: " +
                          FormatSizeShort(totalBytes) + "." + hint;
            } else {
                summary = "Main model only. Total download: " + FormatSizeShort(totalBytes) + ".";
            }

            return new CompanionSelectionResult {
                Ok = true,
                SelectedSpecs = selected.ToArray(),
                SkippedSpecs = skipped.ToArray(),
                IncludeLora = wantLora,
                IncludeVision = wantVision,
                IncludeDrafter = wantDrafter,
                IncludeAudio = wantAudio,
                IncludeTts = wantTts,
                TotalBytes = totalBytes,
                HasVisionCompanion = hasVision,
                HasLoraCompanion = hasLora,
                HasDrafterCompanion = hasDrafter,
                Summary = summary
            };
        }

        static void AddRoleSummaryBit(
            List<CompanionArtifactSpec> selected,
            Func<string, bool> matcher,
            string label,
            string optOutFlag,
            List<string> bits,
            List<string> optOuts)
        {
            bool matched = false;
            long roleBytes = 0;
            for (int i = 0; i < selected.Count; i++) {
                string r = string.IsNullOrEmpty(selected[i].Role) ? "main" : selected[i].Role.Trim().ToLowerInvariant();
                if (matcher(r)) {
                    matched = true;
                    roleBytes += selected[i].BytesSize;
                }
            }
            if (matched) {
                bits.Add(label + " (" + FormatSizeShort(roleBytes) + ")");
                if (optOutFlag.Length > 0 && !optOuts.Contains(optOutFlag)) optOuts.Add(optOutFlag);
            }
        }

        static double DefaultLoraScale(CompanionEntryDescriptor entry)
        {
            if (entry == null || entry.Files == null) return 1.0;
            for (int i = 0; i < entry.Files.Count; i++) {
                CompanionArtifactSpec spec = entry.Files[i];
                if (spec != null && string.Equals(spec.Role, "lora", StringComparison.OrdinalIgnoreCase)) {
                    double scale = spec.DefaultScale;
                    if (!double.IsNaN(scale) && !double.IsInfinity(scale) && scale > 0.0)
                        return scale;
                    return 1.0;
                }
            }
            return 1.0;
        }

        internal static AutoAttachFlagsResult BuildAutoAttachCliFlags(
            CompanionEntryDescriptor entry,
            bool noLora = false,
            bool noVision = false,
            bool noDrafter = false,
            bool requireExists = true,
            bool failClosedOnMissing = false,
            Func<string, bool> fileExists = null,
            Func<string, long> fileLength = null,
            Func<string, bool> isReparseOrSymlink = null)
        {
            if (entry == null) {
                return new AutoAttachFlagsResult {
                    Ok = false,
                    ErrorCode = "NULL_ENTRY",
                    ErrorMessage = "Companion entry descriptor must not be null."
                };
            }
            Func<string, bool> existsFn = fileExists ?? File.Exists;
            Func<string, long> lenFn = fileLength ?? (p => new FileInfo(p).Length);

            var flags = new List<string>();
            if (!noLora && !string.IsNullOrWhiteSpace(entry.LoraPath)) {
                string errCode, errMsg;
                if (CheckCompanionReady(entry.LoraPath, "lora", requireExists, failClosedOnMissing, existsFn, lenFn, isReparseOrSymlink, out errCode, out errMsg)) {
                    double scale = DefaultLoraScale(entry);
                    flags.Add("--lora");
                    flags.Add(entry.LoraPath.Trim() + ":" + scale.ToString("G", CultureInfo.InvariantCulture));
                } else if (failClosedOnMissing) {
                    return new AutoAttachFlagsResult { Ok = false, ErrorCode = errCode, ErrorMessage = errMsg };
                }
            }
            if (!noVision && !string.IsNullOrWhiteSpace(entry.VisionPath)) {
                string errCode, errMsg;
                if (CheckCompanionReady(entry.VisionPath, "vision", requireExists, failClosedOnMissing, existsFn, lenFn, isReparseOrSymlink, out errCode, out errMsg)) {
                    flags.Add("--vision");
                    flags.Add(entry.VisionPath.Trim());
                } else if (failClosedOnMissing) {
                    return new AutoAttachFlagsResult { Ok = false, ErrorCode = errCode, ErrorMessage = errMsg };
                }
            }
            if (!noDrafter && !string.IsNullOrWhiteSpace(entry.DrafterPath)) {
                string errCode, errMsg;
                if (CheckCompanionReady(entry.DrafterPath, "drafter", requireExists, failClosedOnMissing, existsFn, lenFn, isReparseOrSymlink, out errCode, out errMsg)) {
                    flags.Add("--draft");
                    flags.Add(entry.DrafterPath.Trim());
                } else if (failClosedOnMissing) {
                    return new AutoAttachFlagsResult { Ok = false, ErrorCode = errCode, ErrorMessage = errMsg };
                }
            }

            return new AutoAttachFlagsResult {
                Ok = true,
                Flags = flags.ToArray()
            };
        }

        static bool CheckCompanionReady(
            string rawPath,
            string kind,
            bool requireExists,
            bool failClosed,
            Func<string, bool> existsFn,
            Func<string, long> lenFn,
            Func<string, bool> isReparseOrSymlink,
            out string errCode,
            out string errMsg)
        {
            errCode = null;
            errMsg = null;
            string p = rawPath.Trim();
            if (failClosed) {
                string safetyErr;
                if (HasPathReparseOrReservedComponent(p, isReparseOrSymlink, out safetyErr)) {
                    errCode = "COMPANION_UNSAFE_PATH";
                    errMsg = kind + " companion path rejected: " + safetyErr;
                    return false;
                }
            }
            if (requireExists || failClosed) {
                if (!existsFn(p)) {
                    errCode = "COMPANION_MISSING";
                    errMsg = "Missing " + kind + " companion file: '" + p + "'.";
                    return false;
                }
                if (failClosed) {
                    long len;
                    try { len = lenFn(p); }
                    catch (Exception ex) {
                        errCode = "COMPANION_CORRUPT";
                        errMsg = "Cannot read " + kind + " companion file '" + p + "': " + ex.Message;
                        return false;
                    }
                    if (len <= 0) {
                        errCode = "COMPANION_CORRUPT";
                        errMsg = "Empty/corrupt " + kind + " companion file: '" + p + "'.";
                        return false;
                    }
                }
            }
            return true;
        }

        // ---------------------------------------------------------------------
        // Section 2: Win11 Safe ZIP Extraction & Transactional Swap Guard (U7)
        // ---------------------------------------------------------------------

        internal static string ClassifyReleaseArchiveKind(string archiveName)
        {
            if (string.IsNullOrWhiteSpace(archiveName)) return null;
            string lower = archiveName.Trim().ToLowerInvariant();
            if (lower.EndsWith(".tar.gz", StringComparison.Ordinal) || lower.EndsWith(".tgz", StringComparison.Ordinal))
                return "tar.gz";
            if (lower.EndsWith(".zip", StringComparison.Ordinal))
                return "zip";
            return null;
        }

        static bool IsAsciiLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        static ZipEntryValidationResult FailZip(string entryName, string code, string message, string reservedHit = null)
        {
            return new ZipEntryValidationResult {
                Valid = false,
                ErrorCode = code,
                ErrorMessage = message,
                EntryName = entryName ?? "",
                ReservedNameHit = reservedHit
            };
        }

        static ZipEntryValidationResult ValidateSingleArchivePath(string name, string roleLabel)
        {
            if (name == null || name.Length == 0)
                return FailZip(name, "EMPTY_NAME", "Rejected zip member (empty " + roleLabel + ").");

            for (int i = 0; i < name.Length; i++) {
                char ch = name[i];
                if (ch == '\0')
                    return FailZip(name, "NUL_BYTE", "Rejected zip member (NUL byte in " + roleLabel + ").");
                if (ch < 0x20 || ch == 0x7F)
                    return FailZip(name, "CONTROL_CHAR", "Rejected zip member (control char 0x" + ((int)ch).ToString("X2", CultureInfo.InvariantCulture) + " in " + roleLabel + ").");
            }

            // UNC paths: \\server\share or //server/share
            if (name.StartsWith("\\\\", StringComparison.Ordinal) || name.StartsWith("//", StringComparison.Ordinal))
                return FailZip(name, "UNC_PATH", "Rejected zip member (UNC path in " + roleLabel + "): '" + name + "'.");

            // Drive-letter prefixes: C:\..., C:/..., C:foo
            if (name.Length >= 2 && IsAsciiLetter(name[0]) && name[1] == ':')
                return FailZip(name, "DRIVE_LETTER", "Rejected zip member (drive letter in " + roleLabel + "): '" + name + "'.");

            // Backslash anywhere (catches ..\evil.dll, sub\..\..\escape, pkg\evil.txt)
            if (name.IndexOf('\\') >= 0)
                return FailZip(name, "BACKSLASH", "Rejected zip member (backslash in " + roleLabel + "): '" + name + "'.");

            // Absolute POSIX-style root path
            if (name[0] == '/')
                return FailZip(name, "ABSOLUTE_PATH", "Rejected zip member (leading slash in " + roleLabel + "): '" + name + "'.");

            // NTFS alternate data stream or stray colon
            if (name.IndexOf(':') >= 0)
                return FailZip(name, "NTFS_ADS", "Rejected zip member (colon/NTFS ADS in " + roleLabel + "): '" + name + "'.");

            string[] rawSegs = name.Split('/');
            var cleanParts = new List<string>(rawSegs.Length);
            for (int i = 0; i < rawSegs.Length; i++) {
                string seg = rawSegs[i];
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                    return FailZip(name, "PARENT_TRAVERSAL", "Rejected zip member (parent traversal '..' in " + roleLabel + "): '" + name + "'.");
                if (seg[seg.Length - 1] == '.' || seg[seg.Length - 1] == ' ')
                    return FailZip(name, "TRAILING_DOT_OR_SPACE", "Rejected zip member (trailing dot or space in " + roleLabel + "): '" + name + "'.");
                int dotIdx = seg.IndexOf('.');
                string stem = dotIdx >= 0 ? seg.Substring(0, dotIdx) : seg;
                if (WinReservedNames.Contains(stem))
                    return FailZip(name, "RESERVED_DEVICE_NAME", "Rejected zip member (Windows reserved device name '" + stem.ToUpperInvariant() + "' in " + roleLabel + "): '" + name + "'.", stem.ToUpperInvariant());
                cleanParts.Add(seg);
            }

            if (cleanParts.Count == 0) {
                return new ZipEntryValidationResult {
                    Valid = true,
                    EntryName = name,
                    NormalizedName = ".",
                    IsRootDirectory = true
                };
            }

            return new ZipEntryValidationResult {
                Valid = true,
                EntryName = name,
                NormalizedName = string.Join("/", cleanParts)
            };
        }

        internal static ZipEntryValidationResult ValidateZipEntryNameWin11(
            string entryName,
            string lfhRawName = null,
            string extra0x7075UnicodeName = null)
        {
            ZipEntryValidationResult primary = ValidateSingleArchivePath(entryName, "central directory name");
            if (!primary.Valid) return primary;

            if (lfhRawName != null) {
                ZipEntryValidationResult lfhCheck = ValidateSingleArchivePath(lfhRawName, "local file header name");
                if (!lfhCheck.Valid) {
                    lfhCheck.EntryName = entryName ?? "";
                    return lfhCheck;
                }
                if (!string.Equals(lfhRawName, entryName, StringComparison.Ordinal)) {
                    return FailZip(entryName, "LFH_MISMATCH",
                        "Rejected zip member (local file header mismatch): LFH '" + lfhRawName + "' != CD '" + entryName + "'.");
                }
            }

            if (extra0x7075UnicodeName != null) {
                ZipEntryValidationResult upCheck = ValidateSingleArchivePath(extra0x7075UnicodeName, "0x7075 Unicode Path extra field");
                if (!upCheck.Valid) {
                    upCheck.EntryName = entryName ?? "";
                    return upCheck;
                }
                if (!string.Equals(extra0x7075UnicodeName, entryName, StringComparison.Ordinal)) {
                    return FailZip(entryName, "UNICODE_EXTRA_0X7075_MISMATCH",
                        "Rejected zip member (Info-ZIP 0x7075 Unicode Path mismatch): extra '" + extra0x7075UnicodeName + "' != CD '" + entryName + "'.");
                }
            }

            return primary;
        }

        internal static ZipEntryValidationResult ValidateZipEntryMetadataWin11(
            string entryName,
            ushort flagBits,
            uint externalAttributes,
            string lfhRawName = null,
            string extra0x7075UnicodeName = null)
        {
            if ((flagBits & 0x1) != 0)
                return FailZip(entryName, "ENCRYPTED_ENTRY", "Rejected zip member (encrypted entry not permitted): '" + (entryName ?? "") + "'.");

            uint unixMode = externalAttributes >> 16;
            uint modeType = unixMode & 0xF000u;
            if (modeType != 0u && modeType != 0x8000u && modeType != 0x4000u) {
                return FailZip(entryName, "NON_REGULAR_MODE",
                    "Rejected zip member (non-regular UNIX mode 0x" + modeType.ToString("X4", CultureInfo.InvariantCulture) + "): '" + (entryName ?? "") + "'.");
            }

            return ValidateZipEntryNameWin11(entryName, lfhRawName, extra0x7075UnicodeName);
        }

        internal static uint ComputeCrc32(byte[] data)
        {
            if (data == null || data.Length == 0) return 0u;
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < data.Length; i++) {
                crc = Crc32Table[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            }
            return ~crc;
        }

        internal static Zip0x7075ParseResult ParseAndValidateZip0x7075Extra(byte[] extraBytes, byte[] origNameBytes)
        {
            if (extraBytes == null || extraBytes.Length == 0)
                return new Zip0x7075ParseResult { Valid = true };

            uint expectedCrc = origNameBytes == null ? 0u : ComputeCrc32(origNameBytes);
            var applied = new List<string>();
            int pos = 0;
            int end = extraBytes.Length;

            while (pos < end) {
                if (pos + 4 > end) {
                    return new Zip0x7075ParseResult {
                        Valid = false,
                        ErrorCode = "EXTRA_TRUNCATED",
                        ErrorMessage = "Rejected zip member (truncated extra field header)."
                    };
                }
                ushort tp = (ushort)(extraBytes[pos] | (extraBytes[pos + 1] << 8));
                ushort ln = (ushort)(extraBytes[pos + 2] | (extraBytes[pos + 3] << 8));
                pos += 4;
                if (pos + ln > end) {
                    return new Zip0x7075ParseResult {
                        Valid = false,
                        ErrorCode = "EXTRA_CORRUPT",
                        ErrorMessage = "Rejected zip member (extra field length exceeds buffer)."
                    };
                }
                if (tp == 0x7075) {
                    if (ln < 5) {
                        return new Zip0x7075ParseResult {
                            Valid = false,
                            ErrorCode = "EXTRA_0X7075_MALFORMED",
                            ErrorMessage = "Rejected zip member (malformed 0x7075 field shorter than 5 bytes)."
                        };
                    }
                    byte upVersion = extraBytes[pos];
                    uint upCrc = (uint)(extraBytes[pos + 1] |
                                        (extraBytes[pos + 2] << 8) |
                                        (extraBytes[pos + 3] << 16) |
                                        (extraBytes[pos + 4] << 24));
                    int nameLen = ln - 5;
                    var upBytes = new byte[nameLen];
                    Buffer.BlockCopy(extraBytes, pos + 5, upBytes, 0, nameLen);

                    for (int i = 0; i < upBytes.Length; i++) {
                        if (upBytes[i] == 0x5C || upBytes[i] == 0x00) {
                            return new Zip0x7075ParseResult {
                                Valid = false,
                                ErrorCode = upBytes[i] == 0x5C ? "BACKSLASH" : "NUL_BYTE",
                                ErrorMessage = "Rejected zip member (backslash or NUL byte in raw 0x7075 Unicode Path field)."
                            };
                        }
                    }

                    if (upVersion == 1) {
                        string upName;
                        try {
                            upName = new UTF8Encoding(false, true).GetString(upBytes);
                        } catch (DecoderFallbackException) {
                            return new Zip0x7075ParseResult {
                                Valid = false,
                                ErrorCode = "EXTRA_0X7075_INVALID_UTF8",
                                ErrorMessage = "Rejected zip member (invalid UTF-8 in 0x7075 Unicode Path field)."
                            };
                        }
                        ZipEntryValidationResult nameCheck = ValidateSingleArchivePath(upName, "0x7075 Unicode Path extra field");
                        if (!nameCheck.Valid) {
                            return new Zip0x7075ParseResult {
                                Valid = false,
                                ErrorCode = nameCheck.ErrorCode,
                                ErrorMessage = nameCheck.ErrorMessage
                            };
                        }
                        if (origNameBytes != null && upCrc == expectedCrc)
                            applied.Add(upName);
                    }
                }
                pos += ln;
            }

            return new Zip0x7075ParseResult {
                Valid = true,
                AppliedUnicodePaths = applied.ToArray()
            };
        }

        internal static bool IsPathContainedInRoot(string rootDir, string candidateRelativeEntry, out string resolvedTarget, out string error)
        {
            resolvedTarget = null;
            error = null;
            ZipEntryValidationResult check = ValidateSingleArchivePath(candidateRelativeEntry, "archive entry");
            if (!check.Valid) {
                error = check.ErrorMessage;
                return false;
            }
            if (string.IsNullOrWhiteSpace(rootDir)) {
                error = "Destination root must not be empty.";
                return false;
            }
            string fullRoot;
            string fullTarget;
            try {
                fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (check.IsRootDirectory) {
                    resolvedTarget = fullRoot;
                    return true;
                }
                string relOs = check.NormalizedName.Replace('/', Path.DirectorySeparatorChar);
                fullTarget = Path.GetFullPath(Path.Combine(fullRoot, relOs));
            } catch (Exception ex) {
                error = "Invalid destination or member path: " + ex.Message;
                return false;
            }

            string rootPrefix = fullRoot + Path.DirectorySeparatorChar;
            if (!fullTarget.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) {
                error = "Archive member escapes destination root: '" + candidateRelativeEntry + "'.";
                return false;
            }
            resolvedTarget = fullTarget;
            return true;
        }

        static bool TryNormalizeAbsoluteDir(string rawPath, string label, out string normalized, out string errorCode, out string errorMsg)
        {
            normalized = null;
            errorCode = null;
            errorMsg = null;
            if (string.IsNullOrWhiteSpace(rawPath)) {
                errorCode = "EMPTY_PATH";
                errorMsg = label + " must not be empty.";
                return false;
            }
            for (int i = 0; i < rawPath.Length; i++) {
                if (rawPath[i] < 0x20 || rawPath[i] == 0x7F) {
                    errorCode = "CONTROL_CHAR";
                    errorMsg = label + " contains control character.";
                    return false;
                }
            }
            string trimmed = rawPath.Trim();
            bool isRooted = false;
            if (trimmed.Length >= 3 && IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && (trimmed[2] == '\\' || trimmed[2] == '/'))
                isRooted = true;
            else if (trimmed.StartsWith("/", StringComparison.Ordinal))
                isRooted = true;
            if (!isRooted) {
                errorCode = "RELATIVE_PATH";
                errorMsg = label + " must be an absolute rooted path (atomic rename requires explicit paths): '" + trimmed + "'.";
                return false;
            }
            try {
                normalized = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            } catch (Exception ex) {
                errorCode = "INVALID_PATH";
                errorMsg = label + " is invalid: " + ex.Message;
                return false;
            }
            string[] segs = normalized.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++) {
                string seg = segs[i];
                if (seg.Length == 2 && seg[1] == ':' && IsAsciiLetter(seg[0])) continue;
                if (IsReservedWindowsName(seg)) {
                    errorCode = "RESERVED_DEVICE_NAME";
                    errorMsg = label + " contains Windows reserved device name '" + seg + "'.";
                    return false;
                }
            }
            return true;
        }

        static bool ArePathsOverlapping(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            string sep = Path.DirectorySeparatorChar.ToString();
            string aPfx = a.EndsWith(sep, StringComparison.Ordinal) ? a : (a + sep);
            string bPfx = b.EndsWith(sep, StringComparison.Ordinal) ? b : (b + sep);
            return a.StartsWith(bPfx, StringComparison.OrdinalIgnoreCase) ||
                   b.StartsWith(aPfx, StringComparison.OrdinalIgnoreCase);
        }

        static string GetVolumeRootToken(string fullPath)
        {
            if (fullPath.Length >= 2 && IsAsciiLetter(fullPath[0]) && fullPath[1] == ':')
                return fullPath.Substring(0, 2).ToUpperInvariant();
            if (fullPath.StartsWith("/", StringComparison.Ordinal))
                return "/";
            return "";
        }

        internal static TransactionalSwapPlan PlanTransactionalSwap(
            string activeDir,
            string stagedDir,
            string backupDir,
            bool stagingHashVerified = true,
            bool activeDirExists = true)
        {
            string activeNorm, stagedNorm, backupNorm, errCode, errMsg;
            if (!TryNormalizeAbsoluteDir(activeDir, "activeDir", out activeNorm, out errCode, out errMsg))
                return FailSwapPlan(errCode, errMsg);
            if (!TryNormalizeAbsoluteDir(stagedDir, "stagedDir", out stagedNorm, out errCode, out errMsg))
                return FailSwapPlan(errCode, errMsg);
            if (!TryNormalizeAbsoluteDir(backupDir, "backupDir", out backupNorm, out errCode, out errMsg))
                return FailSwapPlan(errCode, errMsg);

            if (!stagingHashVerified) {
                return FailSwapPlan(
                    "STAGING_UNVERIFIED",
                    "U7 violation: refusing to plan swap or remove activeDir before stagedDir passes manifest and SHA-256 verification.");
            }

            if (ArePathsOverlapping(activeNorm, stagedNorm) ||
                ArePathsOverlapping(activeNorm, backupNorm) ||
                ArePathsOverlapping(stagedNorm, backupNorm)) {
                return FailSwapPlan(
                    "OVERLAPPING_DIRS",
                    "U7 violation: activeDir, stagedDir, and backupDir must be distinct, non-nested sibling directories.");
            }

            string volA = GetVolumeRootToken(activeNorm);
            string volS = GetVolumeRootToken(stagedNorm);
            string volB = GetVolumeRootToken(backupNorm);
            if (!string.Equals(volA, volS, StringComparison.Ordinal) ||
                !string.Equals(volA, volB, StringComparison.Ordinal)) {
                return FailSwapPlan(
                    "CROSS_VOLUME_SWAP",
                    "U7 violation: activeDir, stagedDir, and backupDir must reside on the same volume for atomic rename.");
            }

            string parentDir = Path.GetDirectoryName(activeNorm) ?? activeNorm;
            string activeName = Path.GetFileName(activeNorm);
            string lockPath = Path.Combine(parentDir, "." + activeName + ".lock");
            string failedDir = Path.Combine(parentDir, ".failed-" + activeName);

            var steps = new List<TransactionalSwapStep> {
                new TransactionalSwapStep {
                    Order = 1,
                    Id = "verify_staging_manifest_and_sha256",
                    Action = "verify_manifest_sha256",
                    SourcePath = stagedNorm,
                    MutatesActiveDir = false,
                    Destructive = false
                },
                new TransactionalSwapStep {
                    Order = 2,
                    Id = "acquire_exclusive_lock",
                    Action = "lock_exclusive",
                    SourcePath = lockPath,
                    MutatesActiveDir = false,
                    Destructive = false
                },
                new TransactionalSwapStep {
                    Order = 3,
                    Id = "pre_swap_smoke_check",
                    Action = "smoke_check_staged",
                    SourcePath = stagedNorm,
                    MutatesActiveDir = false,
                    Destructive = false
                }
            };

            int nextOrder = 4;
            if (activeDirExists) {
                steps.Add(new TransactionalSwapStep {
                    Order = nextOrder++,
                    Id = "rename_active_to_backup",
                    Action = "atomic_rename",
                    SourcePath = activeNorm,
                    TargetPath = backupNorm,
                    MutatesActiveDir = true,
                    Destructive = false
                });
            }

            steps.Add(new TransactionalSwapStep {
                Order = nextOrder++,
                Id = "rename_staged_to_active",
                Action = "atomic_rename",
                SourcePath = stagedNorm,
                TargetPath = activeNorm,
                MutatesActiveDir = true,
                Destructive = false
            });
            steps.Add(new TransactionalSwapStep {
                Order = nextOrder++,
                Id = "post_swap_smoke_check",
                Action = "smoke_check_active",
                SourcePath = activeNorm,
                MutatesActiveDir = false,
                Destructive = false
            });
            if (activeDirExists) {
                steps.Add(new TransactionalSwapStep {
                    Order = nextOrder++,
                    Id = "delete_backup_after_commit",
                    Action = "delete_backup",
                    SourcePath = backupNorm,
                    MutatesActiveDir = false,
                    Destructive = true
                });
            }

            var rollback = new List<TransactionalSwapStep> {
                new TransactionalSwapStep {
                    Order = 1,
                    Id = "quarantine_failed_active",
                    Action = "atomic_rename_if_swapped_in",
                    SourcePath = activeNorm,
                    TargetPath = failedDir,
                    MutatesActiveDir = true,
                    Destructive = false
                }
            };
            if (activeDirExists) {
                rollback.Add(new TransactionalSwapStep {
                    Order = 2,
                    Id = "restore_backup_to_active",
                    Action = "atomic_rename_if_swapped_out",
                    SourcePath = backupNorm,
                    TargetPath = activeNorm,
                    MutatesActiveDir = true,
                    Destructive = false
                });
            }
            rollback.Add(new TransactionalSwapStep {
                Order = activeDirExists ? 3 : 2,
                Id = "remove_quarantined_failed_dir",
                Action = "delete_if_exists",
                SourcePath = failedDir,
                MutatesActiveDir = false,
                Destructive = true
            });
            rollback.Add(new TransactionalSwapStep {
                Order = activeDirExists ? 4 : 3,
                Id = "cleanup_staging_dir",
                Action = "delete_if_exists",
                SourcePath = stagedNorm,
                MutatesActiveDir = false,
                Destructive = true
            });

            return new TransactionalSwapPlan {
                Accepted = true,
                ActiveDir = activeNorm,
                StagedDir = stagedNorm,
                BackupDir = backupNorm,
                LockPath = lockPath,
                FailedDir = failedDir,
                ActiveDirExists = activeDirExists,
                StagingHashVerified = true,
                DeletesActiveBeforeVerification = false,
                DeletesActiveBeforeBackup = false,
                RequiresExclusiveLock = true,
                RequiresSameVolume = true,
                Steps = steps.ToArray(),
                RollbackSteps = rollback.ToArray()
            };
        }

        static TransactionalSwapPlan FailSwapPlan(string code, string message)
        {
            return new TransactionalSwapPlan {
                Accepted = false,
                ErrorCode = code,
                ErrorMessage = message,
                DeletesActiveBeforeVerification = false,
                DeletesActiveBeforeBackup = false
            };
        }

        // ---------------------------------------------------------------------
        // Section 3A: P0-1 Spaced Home-Path PII Scrubber
        // ---------------------------------------------------------------------

        internal static string[] AuditSpacedHomePathPii(string text, string userName = null, string homeDir = null)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            var hits = new List<string>();

            if (!string.IsNullOrWhiteSpace(homeDir)) {
                string[] homeForms = BuildHomeDirVariants(homeDir);
                for (int i = 0; i < homeForms.Length; i++) {
                    if (text.IndexOf(homeForms[i], StringComparison.OrdinalIgnoreCase) >= 0) {
                        hits.Add("EXPLICIT_HOME_DIR");
                        break;
                    }
                }
            }
            if (WslHomePathRegex.IsMatch(text)) hits.Add("WSL_HOME_PATH");
            if (WindowsHomePathRegex.IsMatch(text)) hits.Add("WINDOWS_HOME_PATH");
            if (PosixHomePathRegex.IsMatch(text)) hits.Add("POSIX_HOME_PATH");

            if (!string.IsNullOrWhiteSpace(userName)) {
                string u = userName.Trim();
                if (!SafeIdentitySkip.Contains(u) && u.Length >= 2) {
                    var uRe = BuildUserTokenRegex(u);
                    if (uRe.IsMatch(text)) hits.Add("EXPLICIT_USER_NAME");
                }
            }
            return hits.ToArray();
        }

        internal static string ScrubSpacedHomePathPii(string text, string userName = null, string homeDir = null)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            string s = text;

            // 1. Explicit homeDir variants first (raw, forward-slash, JSON-escaped double-backslash, %20-encoded, WSL).
            if (!string.IsNullOrWhiteSpace(homeDir)) {
                string[] homeForms = BuildHomeDirVariants(homeDir);
                for (int i = 0; i < homeForms.Length; i++) {
                    s = Regex.Replace(
                        s,
                        Regex.Escape(homeForms[i]),
                        RedactedHomeToken,
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                }
            }

            // 2. WSL /mnt/<drive>/Users/<name> BEFORE generic POSIX /Users/<name>.
            s = WslHomePathRegex.Replace(s, RedactedHomeToken);

            // 3. Windows C:\Users\<name>, C:/Users/<name>, C:\\Users\\<name>, file:///C:/Users/<name%20surname>.
            s = WindowsHomePathRegex.Replace(s, RedactedHomeToken);

            // 4. POSIX /home/<name> and /Users/<name> (including spaced usernames and %20).
            s = PosixHomePathRegex.Replace(s, RedactedHomeToken);

            // 5. Explicit userName token (strictly skipping loopback and generic system names).
            if (!string.IsNullOrWhiteSpace(userName)) {
                string u = userName.Trim();
                if (!SafeIdentitySkip.Contains(u) && u.Length >= 2) {
                    s = BuildUserTokenRegex(u).Replace(s, RedactedUserToken);
                    if (u.IndexOf(' ') >= 0) {
                        string encoded = Uri.EscapeDataString(u);
                        if (!string.Equals(encoded, u, StringComparison.Ordinal)) {
                            s = BuildUserTokenRegex(encoded).Replace(s, RedactedUserToken);
                        }
                    }
                }
            }

            return s;
        }

        static string[] BuildHomeDirVariants(string homeDir)
        {
            string trimmed = homeDir.Trim().TrimEnd('\\', '/');
            if (trimmed.Length == 0) return Array.Empty<string>();
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ordered = new List<string>();

            Action<string> add = v => {
                if (v.Length >= 3 && set.Add(v)) ordered.Add(v);
            };

            string fwd = trimmed.Replace('\\', '/');
            string bwd = trimmed.Replace('/', '\\');
            string jsonBwd = bwd.Replace("\\", "\\\\");
            string fwdEnc = fwd.Replace(" ", "%20");
            string bwdEnc = bwd.Replace(" ", "%20");

            // Longest forms first so double-backslash replaces before single-backslash.
            add(jsonBwd);
            add(fwdEnc);
            add(bwdEnc);
            add(fwd);
            add(bwd);
            if (bwd.Length >= 3 && IsAsciiLetter(bwd[0]) && bwd[1] == ':' && bwd[2] == '\\') {
                string drive = bwd.Substring(0, 1).ToLowerInvariant();
                string wsl = "/mnt/" + drive + fwd.Substring(2);
                add(wsl.Replace(" ", "%20"));
                add(wsl);
            }
            ordered.Sort((a, b) => b.Length.CompareTo(a.Length));
            return ordered.ToArray();
        }

        static Regex BuildUserTokenRegex(string token)
        {
            string esc = Regex.Escape(token);
            return new Regex("(?<![A-Za-z0-9_])" + esc + "(?![A-Za-z0-9_])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // ---------------------------------------------------------------------
        // Section 3B: #934 Deterministic Duplicate-PCI VRAM Matcher
        // ---------------------------------------------------------------------

        internal static ulong? ConvertRegistryQwMemorySizeToUInt64(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length < 4) return null;
            if (rawBytes.Length >= 8) return BitConverter.ToUInt64(rawBytes, 0);
            return BitConverter.ToUInt32(rawBytes, 0);
        }

        static string NormalizeHexId(string value)
        {
            string s = (value ?? "").Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return s.Trim().ToLowerInvariant();
        }

        static string NormalizeBdf(string value, out string busDevFuncOnly)
        {
            busDevFuncOnly = "";
            string s = (value ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return "";
            Match m = BdfNormalizedRegex.Match(s);
            if (!m.Success) return s;
            busDevFuncOnly = m.Groups[2].Value;
            return m.Groups[1].Success ? (m.Groups[1].Value + ":" + busDevFuncOnly) : busDevFuncOnly;
        }

        static bool BdfMatches(string leftFull, string leftShort, string rightFull, string rightShort)
        {
            if (leftFull.Length == 0 || rightFull.Length == 0) return false;
            if (string.Equals(leftFull, rightFull, StringComparison.Ordinal)) return true;
            if (leftShort.Length > 0 && rightShort.Length > 0 &&
                (leftFull.Length == leftShort.Length || rightFull.Length == rightShort.Length)) {
                return string.Equals(leftShort, rightShort, StringComparison.Ordinal);
            }
            return false;
        }

        static bool IsAsciiWordChar(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
        }

        static bool TestPciBoundaryMatch(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
            int start = 0;
            while (start <= haystack.Length - needle.Length) {
                int idx = haystack.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return false;
                int after = idx + needle.Length;
                bool beforeOk = idx == 0 || !IsAsciiWordChar(haystack[idx - 1]);
                bool afterOk = after >= haystack.Length || !IsAsciiWordChar(haystack[after]);
                if (beforeOk && afterOk) return true;
                start = idx + 1;
            }
            return false;
        }

        static int CompareRank(int[] left, int[] right)
        {
            for (int i = 0; i < left.Length; i++) {
                if (left[i] > right[i]) return 1;
                if (left[i] < right[i]) return -1;
            }
            return 0;
        }

        static PciVramMatchResult MatchSingleAdapter(PciAdapterCandidate adapter, IReadOnlyList<RegistryVramRecord> registryRecords)
        {
            string pnpTrim = (adapter.PnpDeviceId ?? "").Trim();
            string instTrim = (adapter.InstanceId ?? "").Trim();
            string bdfShort;
            string bdfFull = NormalizeBdf(adapter.PciBdf, out bdfShort);
            string venTrim = NormalizeHexId(adapter.VendorHex);
            string devTrim = NormalizeHexId(adapter.DeviceHex);
            string descTrim = (adapter.DriverDesc ?? "").Trim();
            string verTrim = (adapter.DriverVersion ?? "").Trim();

            var fallbackResult = new PciVramMatchResult {
                AdapterIndex = adapter.AdapterIndex,
                PnpDeviceId = pnpTrim,
                PciBdf = bdfFull,
                VendorHex = venTrim,
                DeviceHex = devTrim,
                Matched = false,
                Ambiguous = false,
                MatchTier = "none",
                CandidateCount = 0
            };
            if (adapter.AdapterRamBytesU32.HasValue && adapter.AdapterRamBytesU32.Value > 0UL) {
                fallbackResult.VramBytes = adapter.AdapterRamBytesU32.Value;
                fallbackResult.VramGiB = Math.Round(adapter.AdapterRamBytesU32.Value / BytesPerGiB, 2);
                fallbackResult.VramSource = "win32_adapter_ram_u32";
                fallbackResult.AdapterRamCappedU32 = adapter.AdapterRamBytesU32.Value >= AdapterRamU32CapThreshold;
            }

            if (registryRecords == null || registryRecords.Count == 0 || venTrim.Length == 0 || devTrim.Length == 0)
                return fallbackResult;

            var venDevRegex = new Regex(
                "VEN_" + Regex.Escape(venTrim) + "&DEV_" + Regex.Escape(devTrim) + "(?![0-9A-F])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            bool pnpHasInstance = PnpHasInstanceRegex.IsMatch(pnpTrim);
            Match mSub = SubsysRegex.Match(pnpTrim);
            Match mRev = RevRegex.Match(pnpTrim);
            string pnpSubsys = mSub.Success ? mSub.Groups[1].Value : "";
            string pnpRev = mRev.Success ? mRev.Groups[1].Value : "";

            int[] bestRank = null;
            var topCandidates = new List<RegistryVramRecord>();

            for (int i = 0; i < registryRecords.Count; i++) {
                RegistryVramRecord row = registryRecords[i];
                if (row == null || row.QwMemorySizeBytes == 0UL) continue;

                string midTrim = (row.MatchingId ?? "").Trim();
                string rowDesc = (row.DriverDesc ?? "").Trim();
                string rowVer = (row.DriverVersion ?? "").Trim();
                string rowBdfShort;
                string rowBdfFull = NormalizeBdf(row.PciBdf, out rowBdfShort);
                string rowInst = !string.IsNullOrWhiteSpace(row.InstanceId)
                    ? row.InstanceId.Trim()
                    : (row.PnpDeviceId ?? "").Trim();

                bool isExactBdf = false;
                if (rowBdfFull.Length > 0 && bdfFull.Length > 0) {
                    if (BdfMatches(rowBdfFull, rowBdfShort, bdfFull, bdfShort))
                        isExactBdf = true;
                    else
                        continue; // Explicit PCI BDF belongs to a different physical slot.
                }

                bool isExactInstance = false;
                if (rowInst.Length > 0) {
                    if (pnpTrim.Length > 0 && string.Equals(rowInst, pnpTrim, StringComparison.OrdinalIgnoreCase))
                        isExactInstance = true;
                    else if (instTrim.Length > 0 && string.Equals(rowInst, instTrim, StringComparison.OrdinalIgnoreCase))
                        isExactInstance = true;
                    else if (pnpTrim.Length > 0 || instTrim.Length > 0)
                        continue; // Explicit instance identity belongs to a different adapter instance.
                }
                if (!isExactInstance && pnpHasInstance && midTrim.Length > 0 &&
                    string.Equals(midTrim, pnpTrim, StringComparison.OrdinalIgnoreCase)) {
                    isExactInstance = true;
                }

                bool venDevOk = midTrim.Length > 0 && venDevRegex.IsMatch(midTrim);
                if (!isExactBdf && !isExactInstance && !venDevOk) continue;
                if ((isExactBdf || isExactInstance) && midTrim.Length > 0 && !venDevOk) continue;

                int descMatch = (descTrim.Length > 0 && rowDesc.Length > 0 &&
                                 string.Equals(rowDesc, descTrim, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
                int verMatch = (verTrim.Length > 0 && rowVer.Length > 0 &&
                                string.Equals(rowVer, verTrim, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;

                Match ms = SubsysRegex.Match(midTrim);
                Match mr = RevRegex.Match(midTrim);
                string rowSubsys = ms.Success ? ms.Groups[1].Value : "";
                string rowRev = mr.Success ? mr.Groups[1].Value : "";
                int noSubsysConflict = (pnpSubsys.Length > 0 && rowSubsys.Length > 0 &&
                                        !string.Equals(pnpSubsys, rowSubsys, StringComparison.OrdinalIgnoreCase)) ? 0 : 1;
                int noRevConflict = (pnpRev.Length > 0 && rowRev.Length > 0 &&
                                     !string.Equals(pnpRev, rowRev, StringComparison.OrdinalIgnoreCase)) ? 0 : 1;

                int tier = 0;
                int matchLen = 0;
                if (isExactBdf) {
                    tier = 4;
                } else if (isExactInstance) {
                    tier = 3;
                } else if (pnpTrim.Length > 0 && TestPciBoundaryMatch(pnpTrim, midTrim)) {
                    tier = 2;
                    matchLen = midTrim.Length;
                } else if (descMatch == 1 || verMatch == 1) {
                    tier = 1;
                }

                var rank = new[] { tier, noSubsysConflict, noRevConflict, matchLen, descMatch, verMatch };
                if (bestRank == null) {
                    bestRank = rank;
                    topCandidates.Add(row);
                } else {
                    int cmp = CompareRank(rank, bestRank);
                    if (cmp > 0) {
                        bestRank = rank;
                        topCandidates.Clear();
                        topCandidates.Add(row);
                    } else if (cmp == 0) {
                        topCandidates.Add(row);
                    }
                }
            }

            if (topCandidates.Count == 0 || bestRank == null)
                return fallbackResult;

            string tierName = VramTierNames[bestRank[0]];
            var uniqueBytes = new HashSet<ulong>();
            for (int i = 0; i < topCandidates.Count; i++)
                uniqueBytes.Add(topCandidates[i].QwMemorySizeBytes);

            if (uniqueBytes.Count > 1) {
                fallbackResult.Ambiguous = true;
                fallbackResult.MatchTier = tierName;
                fallbackResult.CandidateCount = topCandidates.Count;
                return fallbackResult;
            }

            RegistryVramRecord chosen = topCandidates[0];
            string chosenKey = (chosen.RegKey ?? "").Trim();
            for (int i = 1; i < topCandidates.Count; i++) {
                string candKey = (topCandidates[i].RegKey ?? "").Trim();
                bool curEmpty = chosenKey.Length == 0;
                bool candEmpty = candKey.Length == 0;
                if (curEmpty && !candEmpty) {
                    chosen = topCandidates[i];
                    chosenKey = candKey;
                } else if (!curEmpty && !candEmpty &&
                           string.Compare(candKey, chosenKey, StringComparison.OrdinalIgnoreCase) < 0) {
                    chosen = topCandidates[i];
                    chosenKey = candKey;
                }
            }

            return new PciVramMatchResult {
                AdapterIndex = adapter.AdapterIndex,
                PnpDeviceId = pnpTrim,
                PciBdf = bdfFull,
                VendorHex = venTrim,
                DeviceHex = devTrim,
                Matched = true,
                MatchedRecord = chosen,
                MatchedRegKey = chosenKey,
                Ambiguous = false,
                MatchTier = tierName,
                CandidateCount = topCandidates.Count,
                VramBytes = chosen.QwMemorySizeBytes,
                VramGiB = Math.Round(chosen.QwMemorySizeBytes / BytesPerGiB, 2),
                VramSource = "registry_qwMemorySize",
                AdapterRamCappedU32 = false
            };
        }

        internal static PciVramMatchResult[] MatchDuplicatePciVramDeterministic(
            IReadOnlyList<PciAdapterCandidate> adapters,
            IReadOnlyList<RegistryVramRecord> registryRecords)
        {
            if (adapters == null || adapters.Count == 0)
                return Array.Empty<PciVramMatchResult>();

            var results = new PciVramMatchResult[adapters.Count];
            for (int i = 0; i < adapters.Count; i++) {
                PciAdapterCandidate adapter = adapters[i];
                if (adapter == null) {
                    results[i] = new PciVramMatchResult { AdapterIndex = i, MatchTier = "none", VramSource = "none" };
                    continue;
                }
                results[i] = MatchSingleAdapter(adapter, registryRecords);
            }
            return results;
        }
    }
}
