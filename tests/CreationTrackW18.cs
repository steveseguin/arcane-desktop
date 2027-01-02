using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW18Backend()
    {
        CheckW18CompanionAutoAttachPlanning();
        CheckW18ExactSizeCollisionGuardsAndBom();
        CheckW18Win11SafeZipValidation();
        CheckW18Zip0x7075BinaryAndContainment();
        CheckW18TransactionalSwapPlanU7();
        CheckW18SpacedHomePathPiiScrubber();
        CheckW18DuplicatePciVramMatcher934();
        CheckW18WorkbenchFacadeAndDispose();
    }

    static bool W18Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static byte[] W18Build0x7075Extra(byte version, uint crc, byte[] unicodeNameBytes)
    {
        int len = 5 + unicodeNameBytes.Length;
        var buf = new byte[4 + len];
        buf[0] = 0x75;
        buf[1] = 0x70;
        buf[2] = (byte)(len & 0xFF);
        buf[3] = (byte)((len >> 8) & 0xFF);
        buf[4] = version;
        buf[5] = (byte)(crc & 0xFF);
        buf[6] = (byte)((crc >> 8) & 0xFF);
        buf[7] = (byte)((crc >> 16) & 0xFF);
        buf[8] = (byte)((crc >> 24) & 0xFF);
        Buffer.BlockCopy(unicodeNameBytes, 0, buf, 9, unicodeNameBytes.Length);
        return buf;
    }

    static IEnumerable<T[]> W18Permutations<T>(T[] items)
    {
        if (items.Length <= 1) {
            yield return (T[])items.Clone();
            yield break;
        }
        for (int i = 0; i < items.Length; i++) {
            var rest = new T[items.Length - 1];
            int k = 0;
            for (int j = 0; j < items.Length; j++) {
                if (j != i) rest[k++] = items[j];
            }
            foreach (T[] perm in W18Permutations(rest)) {
                var result = new T[items.Length];
                result[0] = items[i];
                Array.Copy(perm, 0, result, 1, perm.Length);
                yield return result;
            }
        }
    }

    static string W18Sha256Hex(byte[] data)
    {
        using (var sha = SHA256.Create()) {
            byte[] h = sha.ComputeHash(data);
            var sb = new StringBuilder(64);
            for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }
    }

    // =========================================================================
    // 1. Kit #7 v1.1 Patch B: pull_autoattach companion auto-ON & opt-outs
    // =========================================================================

    static void CheckW18CompanionAutoAttachPlanning()
    {
        Check(W18AutoAttachAndWin11SecurityService.PullAutoAttachSchemaVersion == "arcane.pull_autoattach.v1",
            "W18 PatchB: schema version matches arcane.pull_autoattach.v1");

        // Null entry fails closed
        CompanionSelectionResult nullSel = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(null);
        Check(!nullSel.Ok && nullSel.ErrorCode == "NULL_ENTRY",
            "W18 PatchB: null companion entry fails closed");

        // Ajax-9B: lora + vision default ON with explicit opt-outs
        var ajax = new CompanionEntryDescriptor {
            Id = "ajax-9b",
            Architecture = "qwen35",
            Files = new[] {
                new CompanionArtifactSpec { Filename = "ajax-base-Q4_K_M.gguf", HfRepo = "pewdsiepie/Ajax-9B-GGUF", BytesSize = 5780098720L, Role = "main" },
                new CompanionArtifactSpec { Filename = "ajax-adapter-f32.gguf", HfRepo = "pewdsiepie/Ajax-9B-GGUF", BytesSize = 346260896L, Role = "lora", DefaultScale = 1.0 },
                new CompanionArtifactSpec { Filename = "mmproj-ajax-f16.gguf", HfRepo = "pewdsiepie/Ajax-9B-GGUF", BytesSize = 918165440L, Role = "vision" }
            }
        };
        CompanionSelectionResult ajaxDef = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(ajax);
        Check(ajaxDef.Ok, "W18 PatchB: Ajax-9B default selection ok");
        Check(ajaxDef.SelectedSpecs.Select(s => s.Role).SequenceEqual(new[] { "main", "lora", "vision" }),
            "W18 PatchB: Ajax-9B defaults main + lora + vision ON");
        Check(ajaxDef.IncludeLora && ajaxDef.IncludeVision && ajaxDef.HasLoraCompanion && ajaxDef.HasVisionCompanion,
            "W18 PatchB: Ajax-9B sets companion flags true");
        Check(ajaxDef.TotalBytes == 5780098720L + 346260896L + 918165440L,
            "W18 PatchB: Ajax-9B total bytes sums main + lora + vision");
        Check(ajaxDef.Summary.Contains("--no-vision") && ajaxDef.Summary.Contains("--no-lora"),
            "W18 PatchB: Ajax-9B summary advertises opt-out flags");
        Check(ajaxDef.Summary.Contains("7.04 GB"),
            "W18 PatchB: Ajax-9B summary formats total download size");
        Check(ajaxDef.ToPublicJsonObject()["schema_version"].Equals("arcane.pull_autoattach.v1"),
            "W18 PatchB: selection JSON includes schema_version");

        CompanionSelectionResult ajaxNoVis = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            ajax, new CompanionSelectionOptions { NoVision = true });
        Check(ajaxNoVis.Ok && ajaxNoVis.SelectedSpecs.Select(s => s.Role).SequenceEqual(new[] { "main", "lora" }),
            "W18 PatchB: Ajax-9B NoVision skips vision only");
        Check(ajaxNoVis.SkippedSpecs.Length == 1 && ajaxNoVis.SkippedSpecs[0].Reason == "opt_out_no_vision",
            "W18 PatchB: Ajax-9B NoVision records opt_out_no_vision");

        CompanionSelectionResult ajaxNoBoth = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            ajax, new CompanionSelectionOptions { NoVision = true, NoLora = true });
        Check(ajaxNoBoth.Ok && ajaxNoBoth.SelectedSpecs.Select(s => s.Role).SequenceEqual(new[] { "main" }),
            "W18 PatchB: Ajax-9B NoVision + NoLora keeps main only");
        Check(ajaxNoBoth.Summary.StartsWith("Main model only.", StringComparison.Ordinal),
            "W18 PatchB: main-only summary wording matches kit");

        // Muse Glimmer DFlash + drafter_alt + vision + mmproj + mtp + draft roles
        var muse = new CompanionEntryDescriptor {
            Id = "muse-glimmer-1.5-30b",
            Architecture = "muse-glimmer",
            Files = new[] {
                new CompanionArtifactSpec { Filename = "Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf", HfRepo = "org/muse", BytesSize = 15686273440L, Role = "main" },
                new CompanionArtifactSpec { Filename = "dflash-Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf", HfRepo = "org/muse", BytesSize = 1883980192L, Role = "drafter" },
                new CompanionArtifactSpec { Filename = "dflash-alt.gguf", HfRepo = "org/muse", BytesSize = 100L, Role = "drafter_alt" },
                new CompanionArtifactSpec { Filename = "mmproj-Muse-Glimmer-1.5-30B-INT4.gguf", HfRepo = "org/muse", BytesSize = 1664293760L, Role = "mmproj" },
                new CompanionArtifactSpec { Filename = "mtp-head.gguf", HfRepo = "org/muse", BytesSize = 512000000L, Role = "mtp" },
                new CompanionArtifactSpec { Filename = "draft-tiny.gguf", HfRepo = "org/muse", BytesSize = 128000000L, Role = "draft" },
                new CompanionArtifactSpec { Filename = "missing-repo.gguf", HfRepo = "", BytesSize = 64L, Role = "draft" }
            }
        };
        CompanionSelectionResult museDef = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(muse);
        Check(museDef.Ok && museDef.SelectedSpecs.Select(s => s.Role).SequenceEqual(new[] { "main", "drafter", "mmproj", "mtp", "draft" }),
            "W18 PatchB: mmproj, drafter, mtp, and draft default ON while drafter_alt and empty repo skip");
        Check(museDef.HasDrafterCompanion && museDef.HasVisionCompanion,
            "W18 PatchB: HasDrafterCompanion and HasVisionCompanion recognize aliases");
        Check(museDef.SkippedSpecs.Any(s => s.Reason == "fallback_only") &&
              museDef.SkippedSpecs.Any(s => s.Reason == "missing_hf_repo"),
            "W18 PatchB: skipped reasons record fallback_only and missing_hf_repo");

        CompanionSelectionResult museNoDraft = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            muse, new CompanionSelectionOptions { NoDrafter = true });
        Check(museNoDraft.Ok && museNoDraft.SelectedSpecs.Select(s => s.Role).SequenceEqual(new[] { "main", "mmproj" }),
            "W18 PatchB: NoDrafter opts out drafter, mtp, and draft roles");

        // Omni sidecars & explicit NoVision precedence even with Omni=true
        var minicpm = new CompanionEntryDescriptor {
            Id = "minicpm-o-5.5",
            Architecture = "minicpm5",
            Modality = "omni",
            Files = new[] {
                new CompanionArtifactSpec { Filename = "main.gguf", HfRepo = "org/minicpm", BytesSize = 1000L, Role = "main" },
                new CompanionArtifactSpec { Filename = "mmproj.gguf", HfRepo = "org/minicpm", BytesSize = 200L, Role = "vision", HfSubdir = "vision" },
                new CompanionArtifactSpec { Filename = "audio.gguf", HfRepo = "org/minicpm", BytesSize = 300L, Role = "audio", HfSubdir = "audio" },
                new CompanionArtifactSpec { Filename = "tts.gguf", HfRepo = "org/minicpm", BytesSize = 400L, Role = "tts", HfSubdir = "tts" },
                new CompanionArtifactSpec { Filename = "tok2wav.gguf", HfRepo = "org/minicpm", BytesSize = 500L, Role = "token2wav", HfSubdir = "token2wav-gguf" },
                new CompanionArtifactSpec { Filename = "future.gguf", HfRepo = "org/minicpm", BytesSize = 600L, Role = "vision", Supported = false }
            }
        };
        CompanionSelectionResult omniDef = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(minicpm);
        Check(omniDef.Ok && omniDef.SelectedSpecs.Select(s => s.Filename).SequenceEqual(new[] { "main.gguf", "mmproj.gguf" }),
            "W18 PatchB: default MiniCPM selects main + mmproj and skips audio/tts/unsupported");
        Check(omniDef.SkippedSpecs.Any(s => s.Reason == "opt_in_audio") &&
              omniDef.SkippedSpecs.Any(s => s.Reason == "opt_in_tts") &&
              omniDef.SkippedSpecs.Any(s => s.Reason == "unsupported"),
            "W18 PatchB: default MiniCPM records opt_in_audio, opt_in_tts, and unsupported");

        CompanionSelectionResult omniFull = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            minicpm, new CompanionSelectionOptions { Omni = true });
        Check(omniFull.Ok && omniFull.SelectedSpecs.Select(s => s.Filename).SequenceEqual(
            new[] { "main.gguf", "mmproj.gguf", "audio.gguf", "tts.gguf", "tok2wav.gguf" }),
            "W18 PatchB: Omni=true includes vision + audio + tts + token2wav");

        CompanionSelectionResult omniNoVis = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            minicpm, new CompanionSelectionOptions { Omni = true, NoVision = true });
        Check(omniNoVis.Ok && !omniNoVis.SelectedSpecs.Any(s => s.Filename == "mmproj.gguf") &&
              omniNoVis.SelectedSpecs.Any(s => s.Filename == "audio.gguf"),
            "W18 PatchB: explicit NoVision wins over Omni=true");

        CompanionSelectionResult audOnly = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            minicpm, new CompanionSelectionOptions { IncludeAudio = true });
        Check(audOnly.Ok && audOnly.SelectedSpecs.Any(s => s.Filename == "audio.gguf") &&
              !audOnly.SelectedSpecs.Any(s => s.Filename == "tts.gguf"),
            "W18 PatchB: IncludeAudio adds audio without tts");

        CompanionSelectionResult ttsOnly = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            minicpm, new CompanionSelectionOptions { IncludeTts = true });
        Check(ttsOnly.Ok && ttsOnly.SelectedSpecs.Any(s => s.Filename == "tts.gguf") &&
              ttsOnly.SelectedSpecs.Any(s => s.Filename == "tok2wav.gguf") &&
              !ttsOnly.SelectedSpecs.Any(s => s.Filename == "audio.gguf"),
            "W18 PatchB: IncludeTts adds tts + token2wav without audio");

        // PLE override skips Qwen4 shard 2 and explicit IsEmbedding=true
        var qwen4 = new CompanionEntryDescriptor {
            Id = "qwen4-35b-a3b",
            Architecture = "qwen4exp",
            Files = new[] {
                new CompanionArtifactSpec { Filename = "Qwen4-00001-of-00002.gguf", HfRepo = "org/qwen4", BytesSize = 100L, Role = "main" },
                new CompanionArtifactSpec { Filename = "Qwen4-00002-of-00002.gguf", HfRepo = "org/qwen4", BytesSize = 200L, Role = "shard" },
                new CompanionArtifactSpec { Filename = "dflash.safetensors", HfRepo = "org/qwen4", BytesSize = 50L, Role = "dflash" }
            }
        };
        CompanionSelectionResult pleSel = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(
            qwen4, new CompanionSelectionOptions { PleOverride = "C:\\models\\custom-ple.gguf" });
        Check(pleSel.Ok && pleSel.SelectedSpecs.Select(s => s.Filename).SequenceEqual(
            new[] { "Qwen4-00001-of-00002.gguf", "dflash.safetensors" }),
            "W18 PatchB: PLE override skips Qwen4 embedding shard");
        Check(pleSel.SkippedSpecs.Length == 1 && pleSel.SkippedSpecs[0].Reason == "ple_override",
            "W18 PatchB: PLE override records ple_override skip reason");

        // BuildAutoAttachCliFlags: real files, custom lora scale, opt-outs, and fail-closed missing/corrupt
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w18-comp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            string lora = Path.Combine(tmp, "adapter.gguf");
            string vis = Path.Combine(tmp, "mmproj.gguf");
            string draft = Path.Combine(tmp, "dflash.gguf");
            string empty = Path.Combine(tmp, "corrupt.gguf");
            string missing = Path.Combine(tmp, "missing-mmproj.gguf");
            File.WriteAllBytes(lora, new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(vis, new byte[] { 5, 6, 7, 8 });
            File.WriteAllBytes(draft, new byte[] { 9, 10, 11, 12 });
            File.WriteAllBytes(empty, Array.Empty<byte>());

            var customEntry = new CompanionEntryDescriptor {
                Id = "custom",
                Files = new[] { new CompanionArtifactSpec { Filename = "adapter.gguf", HfRepo = "o/r", Role = "lora", DefaultScale = 0.75 } },
                LoraPath = lora,
                VisionPath = vis,
                DrafterPath = draft
            };
            AutoAttachFlagsResult allFlags = W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(customEntry);
            Check(allFlags.Ok && allFlags.Flags.SequenceEqual(new[] { "--lora", lora + ":0.75", "--vision", vis, "--draft", draft }),
                "W18 PatchB: auto-attach emits --lora:0.75, --vision, --draft");
            AutoAttachFlagsResult noDraftFlags = W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(customEntry, noDrafter: true);
            Check(noDraftFlags.Ok && noDraftFlags.Flags.SequenceEqual(new[] { "--lora", lora + ":0.75", "--vision", vis }),
                "W18 PatchB: auto-attach honors noDrafter");
            AutoAttachFlagsResult noneFlags = W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(customEntry, noLora: true, noVision: true, noDrafter: true);
            Check(noneFlags.Ok && noneFlags.Flags.Length == 0,
                "W18 PatchB: auto-attach honors all opt-outs");

            // Bad/zero/NaN lora scale falls back to 1
            var badScale = new CompanionEntryDescriptor {
                Id = "bad-scale",
                Files = new[] { new CompanionArtifactSpec { Filename = "adapter.gguf", HfRepo = "o/r", Role = "lora", DefaultScale = double.NaN } },
                LoraPath = lora
            };
            Check(W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(badScale).Flags.SequenceEqual(new[] { "--lora", lora + ":1" }),
                "W18 PatchB: NaN lora scale safely falls back to 1");

            // Missing path omitted by default, fails closed when failClosedOnMissing=true
            var missEntry = new CompanionEntryDescriptor { Id = "miss", LoraPath = lora, VisionPath = missing };
            Check(W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(missEntry).Flags.SequenceEqual(new[] { "--lora", lora + ":1" }),
                "W18 PatchB: missing companion omitted when failClosedOnMissing=false");
            Check(W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(missEntry, requireExists: false).Flags.Length == 4,
                "W18 PatchB: requireExists=false emits unresolved vision flag");
            AutoAttachFlagsResult missFail = W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(missEntry, failClosedOnMissing: true);
            Check(!missFail.Ok && missFail.ErrorCode == "COMPANION_MISSING",
                "W18 PatchB: missing companion fails closed with COMPANION_MISSING");

            // Empty/corrupt companion fails closed
            var emptyEntry = new CompanionEntryDescriptor { Id = "empty", DrafterPath = empty };
            AutoAttachFlagsResult emptyFail = W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(emptyEntry, failClosedOnMissing: true);
            Check(!emptyFail.Ok && emptyFail.ErrorCode == "COMPANION_CORRUPT",
                "W18 PatchB: zero-byte companion fails closed with COMPANION_CORRUPT");

            // Symlink/reparse hook fails closed
            AutoAttachFlagsResult symFail = W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(
                new CompanionEntryDescriptor { Id = "sym", VisionPath = vis },
                failClosedOnMissing: true,
                isReparseOrSymlink: _ => true);
            Check(!symFail.Ok && symFail.ErrorCode == "COMPANION_UNSAFE_PATH",
                "W18 PatchB: reparse/symlink companion fails closed");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static void CheckW18ExactSizeCollisionGuardsAndBom()
    {
        Check(W18AutoAttachAndWin11SecurityService.GetCollisionGroups().Count == 3,
            "W18 Collision: ships 3 verified exact-size collision groups");

        // Negative size & invalid hash
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(-1L).Status == "INVALID_SIZE",
            "W18 Collision: negative size rejected");
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes, "not-a-hash").Status == "INVALID_SHA256",
            "W18 Collision: malformed SHA-256 rejected");
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(12345L, "").Ok,
            "W18 Collision: non-colliding byte count allowed");

        // Parakeet-Air vs parakeet-tdt-0.6b-v3 (485,425,504 B)
        CollisionCheckResult pkNoSha = W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes, "");
        Check(!pkNoSha.Ok && pkNoSha.Status == "COLLISION_SHA256_REQUIRED" &&
              pkNoSha.CollisionGroupId == "parakeet_air_vs_tdt_v3_q4_k_m" && pkNoSha.SafeAlternative != null,
            "W18 Collision: Parakeet size-only match fails closed");

        CollisionCheckResult pkAir = W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes,
            "SHA256:" + W18AutoAttachAndWin11SecurityService.ParakeetAirSha256.ToUpperInvariant(),
            "webAI-Official/Parakeet-Air",
            "Parakeet-Air-Q4_K_M.gguf");
        Check(!pkAir.Ok && pkAir.Status == "BLOCKED_LICENSE" && pkAir.Verdict == "BLOCK_NC" &&
              pkAir.SafeAlternative != null && pkAir.Message.Contains("handy-computer/parakeet-tdt-0.6b-v3-gguf"),
            "W18 Collision: Parakeet-Air BLOCK_NC with SHA256: prefix and safe alternative");

        CollisionCheckResult pkTdt = W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes,
            W18AutoAttachAndWin11SecurityService.ParakeetTdtSha256,
            "handy-computer/parakeet-tdt-0.6b-v3-gguf",
            "./parakeet-tdt-0.6b-v3-Q4_K_M.gguf");
        Check(pkTdt.Ok && pkTdt.Status == "OK" && pkTdt.Verdict == "ALLOW_WITH_CONDITIONS" &&
              pkTdt.LicenseNote == "CC-BY-4.0",
            "W18 Collision: parakeet-tdt-0.6b-v3 allowed with CC-BY-4.0");

        CollisionCheckResult pkMismatch = W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes,
            W18AutoAttachAndWin11SecurityService.ParakeetTdtSha256,
            "webAI-Official/Parakeet-Air");
        Check(!pkMismatch.Ok && pkMismatch.Status == "COLLISION_MISMATCH",
            "W18 Collision: Parakeet repo mismatch caught");

        // LTX-2.5 distilled vs dev (21,504,034,224 B)
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.Ltx25CollisionBytes).Status == "COLLISION_SHA256_REQUIRED",
            "W18 Collision: LTX-2.5 size-only match requires SHA-256");
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.Ltx25CollisionBytes,
            W18AutoAttachAndWin11SecurityService.Ltx25DistilledSha256,
            "Lightricks/LTX-2.5",
            "diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors").Ok,
            "W18 Collision: LTX-2.5 distilled verified OK");
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.Ltx25CollisionBytes,
            W18AutoAttachAndWin11SecurityService.Ltx25DevSha256,
            "Lightricks/LTX-2.5",
            "diffusion_models\\ltx-2.5-22b-dev-transformer-comfy-int8-convrot.safetensors").Ok,
            "W18 Collision: LTX-2.5 dev canonicalizes backslash path");
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.Ltx25CollisionBytes,
            W18AutoAttachAndWin11SecurityService.Ltx25DevSha256,
            "Lightricks/LTX-2.5",
            "diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors").Status == "COLLISION_MISMATCH",
            "W18 Collision: LTX-2.5 swapped dev/distilled caught");
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.Ltx25CollisionBytes,
            new string('0', 64)).Status == "COLLISION_UNKNOWN_DIGEST",
            "W18 Collision: LTX-2.5 unknown digest rejected");

        // F5-TTS both variants blocked (1,348,435,761 B)
        Check(W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.F5TtsCollisionBytes).Status == "COLLISION_SHA256_REQUIRED",
            "W18 Collision: F5-TTS size-only requires SHA-256");
        CollisionCheckResult f5Base = W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.F5TtsCollisionBytes,
            W18AutoAttachAndWin11SecurityService.F5TtsBaseSha256);
        Check(!f5Base.Ok && f5Base.Status == "BLOCKED_LICENSE" && f5Base.LicenseNote == "CC-BY-NC-4.0",
            "W18 Collision: F5-TTS Base blocked CC-BY-NC-4.0");
        CollisionCheckResult f5NoZ = W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(
            W18AutoAttachAndWin11SecurityService.F5TtsCollisionBytes,
            W18AutoAttachAndWin11SecurityService.F5TtsNoZeroInitSha256);
        Check(!f5NoZ.Ok && f5NoZ.Status == "BLOCKED_LICENSE" && f5NoZ.LicenseNote == "CC-BY-NC-4.0",
            "W18 Collision: F5-TTS no_zero_init blocked CC-BY-NC-4.0");

        // Companion selection enforces collision guard fail-closed
        var badEntry = new CompanionEntryDescriptor {
            Id = "parakeet-air",
            Files = new[] {
                new CompanionArtifactSpec {
                    Filename = "Parakeet-Air-Q4_K_M.gguf",
                    HfRepo = "webAI-Official/Parakeet-Air",
                    BytesSize = W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes
                }
            }
        };
        CompanionSelectionResult badSel = W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(badEntry);
        Check(!badSel.Ok && badSel.ErrorCode == "COLLISION_SHA256_REQUIRED" && badSel.CollisionFailure != null,
            "W18 Collision: ResolveCompanionSelection fails closed on colliding size without SHA-256");

        // VerifyFileSha256Strict streaming hash + mismatch + symlink + reserved name + missing
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w18-sha-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            string p = Path.Combine(tmp, "weights.gguf");
            byte[] payload = Encoding.ASCII.GetBytes("arcane-local-test-payload-w18-collision");
            File.WriteAllBytes(p, payload);
            string actual = W18Sha256Hex(payload);
            Check(W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(p, actual).Ok,
                "W18 Collision: VerifyFileSha256Strict accepts matching file digest");
            Check(W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(p, new string('f', 64)).Status == "COLLISION_MISMATCH",
                "W18 Collision: VerifyFileSha256Strict rejects mismatched digest");
            Check(W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(p, "bad!").Status == "INVALID_SHA256",
                "W18 Collision: VerifyFileSha256Strict rejects invalid expected digest");
            Check(W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(p, actual, isReparseOrSymlink: _ => true).Status == "UNSAFE_PATH",
                "W18 Collision: VerifyFileSha256Strict rejects reparse point");
            Check(W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(Path.Combine(tmp, "CON.gguf")).Status == "UNSAFE_PATH",
                "W18 Collision: VerifyFileSha256Strict rejects reserved Windows name");
            Check(W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(Path.Combine(tmp, "nope.gguf")).Status == "FILE_NOT_FOUND",
                "W18 Collision: VerifyFileSha256Strict reports missing file");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }

        // Strict BOM/UTF-32 rejection (UTF-32 LE must NOT be mislabeled UTF-16 LE)
        Check(W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x7B, 0x00, 0x00, 0x00 }, "u32le.json").ErrorCode == "BOM_UTF32_LE",
            "W18 BOM: UTF-32 LE rejected with BOM_UTF32_LE");
        Check(W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x7B }, "u32be.json").ErrorCode == "BOM_UTF32_BE",
            "W18 BOM: UTF-32 BE rejected with BOM_UTF32_BE");
        Check(W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            new byte[] { 0xFF, 0xFE, 0x7B, 0x00 }, "u16le.json").ErrorCode == "BOM_UTF16_LE",
            "W18 BOM: UTF-16 LE rejected with BOM_UTF16_LE");
        Check(W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            new byte[] { 0xFE, 0xFF, 0x00, 0x7B }, "u16be.json").ErrorCode == "BOM_UTF16_BE",
            "W18 BOM: UTF-16 BE rejected with BOM_UTF16_BE");
        Check(W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x7D }, "u8bom.json").ErrorCode == "BOM_UTF8",
            "W18 BOM: UTF-8 BOM rejected with BOM_UTF8");
        Check(W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            new byte[] { 0x80, 0xFF }, "bad.json").ErrorCode == "INVALID_UTF8",
            "W18 BOM: invalid UTF-8 rejected");
        StrictUtf8DecodeResult goodUtf8 = W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(
            Encoding.UTF8.GetBytes("{\"ok\": true}"));
        Check(goodUtf8.Ok && goodUtf8.Text == "{\"ok\": true}",
            "W18 BOM: clean UTF-8 without BOM decoded OK");
    }

    // =========================================================================
    // 2. cli_p0 v1.1: Win11 Safe ZIP Entry Validation & 0x7075 Parser
    // =========================================================================

    static void CheckW18Win11SafeZipValidation()
    {
        // Archive kind helper
        Check(W18AutoAttachAndWin11SecurityService.ClassifyReleaseArchiveKind("arcane-win.zip") == "zip" &&
              W18AutoAttachAndWin11SecurityService.ClassifyReleaseArchiveKind("rel.TAR.GZ") == "tar.gz" &&
              W18AutoAttachAndWin11SecurityService.ClassifyReleaseArchiveKind("rel.tgz") == "tar.gz" &&
              W18AutoAttachAndWin11SecurityService.ClassifyReleaseArchiveKind("rel.7z") == null,
            "W18 Zip: ClassifyReleaseArchiveKind accepts .zip/.tar.gz/.tgz and rejects .7z");

        // Valid paths
        string[] validPaths = {
            "arcane/bin/arcane.exe",
            "pkg/caf\u00e9.txt",
            "pkg/v1.2.3/model..bin",
            "CONSOLE.txt",
            "COMMON/COM0/LPT0.dat",
            "./pkg/run.sh",
            "."
        };
        for (int i = 0; i < validPaths.Length; i++) {
            ZipEntryValidationResult vr = W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11(validPaths[i]);
            Check(vr.Valid, "W18 Zip: valid path accepted: " + validPaths[i]);
        }
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11(".").IsRootDirectory,
            "W18 Zip: '.' marked IsRootDirectory");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("./pkg/run.sh").NormalizedName == "pkg/run.sh",
            "W18 Zip: normalizes leading ./");

        // Attack matrix: empty, traversal, backslash, leading slash, drive letters, UNC, ADS, NUL, ctrl, trailing dot/space
        var badCases = new[] {
            new[] { "", "EMPTY_NAME" },
            new[] { "../evil.txt", "PARENT_TRAVERSAL" },
            new[] { "pkg/../../escape.dll", "PARENT_TRAVERSAL" },
            new[] { "..\\evil.dll", "BACKSLASH" },
            new[] { "sub\\..\\..\\escape", "BACKSLASH" },
            new[] { "pkg\\evil.txt", "BACKSLASH" },
            new[] { "/etc/passwd", "ABSOLUTE_PATH" },
            new[] { "\\windows\\system32\\cmd.exe", "BACKSLASH" },
            new[] { "C:\\Windows\\System32\\evil.dll", "DRIVE_LETTER" },
            new[] { "C:/evil.txt", "DRIVE_LETTER" },
            new[] { "C:foo", "DRIVE_LETTER" },
            new[] { "d:relative.exe", "DRIVE_LETTER" },
            new[] { "\\\\server\\share\\evil.dll", "UNC_PATH" },
            new[] { "//server/share/evil.dll", "UNC_PATH" },
            new[] { "pkg/app.exe:stream", "NTFS_ADS" },
            new[] { "pkg/ok.txt\0../evil.txt", "NUL_BYTE" },
            new[] { "pkg/bad\bname.txt", "CONTROL_CHAR" },
            new[] { "pkg/bad\nname.txt", "CONTROL_CHAR" },
            new[] { "pkg/bad\x7F" + "name.txt", "CONTROL_CHAR" },
            new[] { "pkg/foo.", "TRAILING_DOT_OR_SPACE" },
            new[] { "pkg/bar ", "TRAILING_DOT_OR_SPACE" },
            new[] { "pkg/dir./file.txt", "TRAILING_DOT_OR_SPACE" },
            new[] { "pkg/dir /file.txt", "TRAILING_DOT_OR_SPACE" }
        };
        for (int i = 0; i < badCases.Length; i++) {
            ZipEntryValidationResult vr = W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11(badCases[i][0]);
            Check(!vr.Valid && vr.ErrorCode == badCases[i][1],
                "W18 Zip: rejects case[" + i + "] with " + badCases[i][1] + " (got " + vr.ErrorCode + ")");
        }

        // All 22 Windows reserved device names (CON, PRN, AUX, NUL, COM1..COM9, LPT1..LPT9)
        var reserved = new List<string> { "CON", "PRN", "AUX", "NUL" };
        for (int n = 1; n <= 9; n++) reserved.Add("COM" + n);
        for (int n = 1; n <= 9; n++) reserved.Add("LPT" + n);
        for (int i = 0; i < reserved.Count; i++) {
            string dev = reserved[i];
            ZipEntryValidationResult r1 = W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/" + dev);
            ZipEntryValidationResult r2 = W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/" + dev.ToLowerInvariant() + ".gguf");
            Check(!r1.Valid && r1.ErrorCode == "RESERVED_DEVICE_NAME" && r1.ReservedNameHit == dev,
                "W18 Zip: rejects reserved device " + dev);
            Check(!r2.Valid && r2.ErrorCode == "RESERVED_DEVICE_NAME" && r2.ReservedNameHit == dev,
                "W18 Zip: rejects lowercase reserved device with ext " + dev);
        }

        // LFH raw name mismatch & backslash injection
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok_1.txt", "pkg/ok_1.txt").Valid,
            "W18 Zip: matching LFH accepted");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok_1.txt", "pkg/evil.txt").ErrorCode == "LFH_MISMATCH",
            "W18 Zip: LFH/CD mismatch rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok_1.txt", "pkg\\ok_1.txt").ErrorCode == "BACKSLASH",
            "W18 Zip: LFH backslash rewrite attack rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok_1.txt", "pkg/ok_1.txt\0evil").ErrorCode == "NUL_BYTE",
            "W18 Zip: LFH NUL truncation attack rejected");

        // Info-ZIP 0x7075 Unicode Path extra mismatch & backslash injection
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok.txt", "pkg/ok.txt", "pkg/ok.txt").Valid,
            "W18 Zip: matching CD + LFH + 0x7075 accepted");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok.txt", "pkg/ok.txt", "pkg/evil.txt").ErrorCode == "UNICODE_EXTRA_0X7075_MISMATCH",
            "W18 Zip: 0x7075/CD name mismatch rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok.txt", "pkg/ok.txt", "pkg\\evil.txt").ErrorCode == "BACKSLASH",
            "W18 Zip: 0x7075 backslash rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11("pkg/ok.txt", null, "../evil.txt").ErrorCode == "PARENT_TRAVERSAL",
            "W18 Zip: 0x7075 traversal rejected");

        // Entry metadata: encrypted bit & UNIX non-regular modes (symlink, FIFO, CHR, BLK)
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/a.txt", 0x0001, 0x81A40000u).ErrorCode == "ENCRYPTED_ENTRY",
            "W18 Zip: encrypted zip entry rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/link", 0x0000, 0xA1FF0000u).ErrorCode == "NON_REGULAR_MODE",
            "W18 Zip: UNIX symlink mode rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/pipe", 0x0000, 0x11A40000u).ErrorCode == "NON_REGULAR_MODE",
            "W18 Zip: UNIX FIFO mode rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/chr", 0x0000, 0x21800000u).ErrorCode == "NON_REGULAR_MODE",
            "W18 Zip: UNIX char device rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/blk", 0x0000, 0x61800000u).ErrorCode == "NON_REGULAR_MODE",
            "W18 Zip: UNIX block device rejected");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/bin.exe", 0x0000, 0x81ED0000u).Valid,
            "W18 Zip: regular file mode 0100755 accepted");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/dir/", 0x0000, 0x41ED0000u).Valid,
            "W18 Zip: directory mode 0040755 accepted");
        Check(W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11("pkg/win.exe", 0x0000, 0x00000020u).Valid,
            "W18 Zip: Windows-origin mode type 0 accepted");
    }

    static void CheckW18Zip0x7075BinaryAndContainment()
    {
        byte[] origBytes = Encoding.UTF8.GetBytes("pkg/ok.txt");
        uint crc = W18AutoAttachAndWin11SecurityService.ComputeCrc32(origBytes);
        // Benign UTF-8 Unicode path in raw 0x7075 TLV
        byte[] goodUp = Encoding.UTF8.GetBytes("pkg/caf\u00e9.txt");
        byte[] goodExtra = W18Build0x7075Extra(1, crc, goodUp);
        Zip0x7075ParseResult okParse = W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(goodExtra, origBytes);
        Check(okParse.Valid && okParse.AppliedUnicodePaths.Length == 1 && okParse.AppliedUnicodePaths[0] == "pkg/caf\u00e9.txt",
            "W18 0x7075: valid UTF-8 CRC-matched extra field parsed cleanly");

        // Backslash in raw 0x7075
        byte[] bsExtra = W18Build0x7075Extra(1, crc, Encoding.UTF8.GetBytes("pkg\\evil.txt"));
        Zip0x7075ParseResult bsParse = W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(bsExtra, origBytes);
        Check(!bsParse.Valid && bsParse.ErrorCode == "BACKSLASH",
            "W18 0x7075: raw backslash rejected before sanitize");

        // NUL byte in raw 0x7075
        byte[] nulExtra = W18Build0x7075Extra(1, crc, new byte[] { (byte)'p', 0x00, (byte)'x' });
        Zip0x7075ParseResult nulParse = W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(nulExtra, origBytes);
        Check(!nulParse.Valid && nulParse.ErrorCode == "NUL_BYTE",
            "W18 0x7075: raw NUL byte rejected");

        // Truncated header, corrupt length, malformed short 0x7075, invalid UTF-8
        Check(W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(new byte[] { 0x75, 0x70 }, origBytes).ErrorCode == "EXTRA_TRUNCATED",
            "W18 0x7075: truncated extra header rejected");
        Check(W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(new byte[] { 0x75, 0x70, 0x20, 0x00, 0x01 }, origBytes).ErrorCode == "EXTRA_CORRUPT",
            "W18 0x7075: overflowing extra length rejected");
        Check(W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(new byte[] { 0x75, 0x70, 0x03, 0x00, 0x01, 0x02, 0x03 }, origBytes).ErrorCode == "EXTRA_0X7075_MALFORMED",
            "W18 0x7075: malformed <5 byte payload rejected");
        byte[] badUtf8Extra = W18Build0x7075Extra(1, crc, new byte[] { 0xC0, 0xAF });
        Check(W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(badUtf8Extra, origBytes).ErrorCode == "EXTRA_0X7075_INVALID_UTF8",
            "W18 0x7075: invalid UTF-8 rejected");

        // Root containment check
        string root = Path.Combine(Path.GetTempPath(), "arcane-w18-ziproot");
        string resolved, err;
        Check(W18AutoAttachAndWin11SecurityService.IsPathContainedInRoot(root, "bin/arcane.exe", out resolved, out err) &&
              resolved.EndsWith(Path.Combine("bin", "arcane.exe"), StringComparison.OrdinalIgnoreCase),
            "W18 Zip: valid member resolves strictly under root");
        Check(!W18AutoAttachAndWin11SecurityService.IsPathContainedInRoot(root, "../outside.exe", out resolved, out err),
            "W18 Zip: traversal blocked by containment guard");
        Check(W18AutoAttachAndWin11SecurityService.IsPathContainedInRoot(root, ".", out resolved, out err),
            "W18 Zip: root '.' resolves cleanly");
    }

    // =========================================================================
    // 3. U7 Transactional Engine Swap Plan
    // =========================================================================

    static void CheckW18TransactionalSwapPlanU7()
    {
        string active = @"C:\ProgramData\Arcane\engines\current";
        string staged = @"C:\ProgramData\Arcane\engines\.unpack-v2";
        string backup = @"C:\ProgramData\Arcane\engines\.backup-v1";

        TransactionalSwapPlan plan = W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, staged, backup);
        Check(plan.Accepted, "W18 U7: valid sibling swap plan accepted");
        Check(!plan.DeletesActiveBeforeVerification && !plan.DeletesActiveBeforeBackup,
            "W18 U7: invariant flags forbid deleting active before verification or backup");
        Check(plan.RequiresExclusiveLock && plan.RequiresSameVolume,
            "W18 U7: plan requires exclusive lock and same volume");

        int verifyIdx = Array.FindIndex(plan.Steps, s => s.Id == "verify_staging_manifest_and_sha256");
        int lockIdx = Array.FindIndex(plan.Steps, s => s.Id == "acquire_exclusive_lock");
        int preSmokeIdx = Array.FindIndex(plan.Steps, s => s.Id == "pre_swap_smoke_check");
        int backupIdx = Array.FindIndex(plan.Steps, s => s.Id == "rename_active_to_backup");
        int swapIdx = Array.FindIndex(plan.Steps, s => s.Id == "rename_staged_to_active");
        int postSmokeIdx = Array.FindIndex(plan.Steps, s => s.Id == "post_swap_smoke_check");
        int delBackupIdx = Array.FindIndex(plan.Steps, s => s.Id == "delete_backup_after_commit");
        Check(verifyIdx == 0 && lockIdx == 1 && preSmokeIdx == 2 &&
              backupIdx == 3 && swapIdx == 4 && postSmokeIdx == 5 && delBackupIdx == 6,
            "W18 U7: exact step ordering verify -> lock -> pre-smoke -> backup -> swap -> post-smoke -> delete backup");
        Check(!plan.Steps[backupIdx].Destructive && !plan.Steps[swapIdx].Destructive && plan.Steps[delBackupIdx].Destructive,
            "W18 U7: only final post-commit backup removal is destructive");
        Check(plan.RollbackSteps.Any(s => s.Id == "quarantine_failed_active") &&
              plan.RollbackSteps.Any(s => s.Id == "restore_backup_to_active") &&
              plan.RollbackSteps.Any(s => s.Id == "cleanup_staging_dir"),
            "W18 U7: rollback plan quarantines failed active, restores backup, cleans staging");
        Check(plan.ToPublicJsonObject().ContainsKey("rollback_steps"),
            "W18 U7: swap plan JSON exposes rollback_steps");

        // Fresh install (activeDirExists=false) omits backup rename & delete backup
        TransactionalSwapPlan fresh = W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, staged, backup, true, false);
        Check(fresh.Accepted && !fresh.Steps.Any(s => s.Id == "rename_active_to_backup") &&
              !fresh.Steps.Any(s => s.Id == "delete_backup_after_commit") &&
              !fresh.RollbackSteps.Any(s => s.Id == "restore_backup_to_active"),
            "W18 U7: fresh install plan skips backup rename/restore cleanly");

        // Fail-closed negatives
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, staged, backup, false).ErrorCode == "STAGING_UNVERIFIED",
            "W18 U7: unverified staging refused fail-closed");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap("relative/active", staged, backup).ErrorCode == "RELATIVE_PATH",
            "W18 U7: relative activeDir refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, active, backup).ErrorCode == "OVERLAPPING_DIRS",
            "W18 U7: identical active and staged refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, active + @"\child", backup).ErrorCode == "OVERLAPPING_DIRS",
            "W18 U7: nested staged inside active refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, staged, active + @"\bak").ErrorCode == "OVERLAPPING_DIRS",
            "W18 U7: nested backup inside active refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(active, @"D:\Arcane\.unpack-v2", backup).ErrorCode == "CROSS_VOLUME_SWAP",
            "W18 U7: cross-volume swap refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(@"C:\Arcane\CON", staged, backup).ErrorCode == "RESERVED_DEVICE_NAME",
            "W18 U7: reserved device name in swap path refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap("", staged, backup).ErrorCode == "EMPTY_PATH",
            "W18 U7: empty path refused");
        Check(W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap("C:\\bad\npath", staged, backup).ErrorCode == "CONTROL_CHAR",
            "W18 U7: control char in swap path refused");
    }

    // =========================================================================
    // 4. P0-1 Spaced Home-Path PII Scrubber (preserving loopback)
    // =========================================================================

    static void CheckW18SpacedHomePathPiiScrubber()
    {
        var cases = new[] {
            new[] { @"C:\Users\Jane Doe\models\test.gguf", "Jane", "Doe", @"\models\test.gguf" },
            new[] { @"C:/Users/Jane Doe/models/test.gguf", "Jane", "Doe", "/models/test.gguf" },
            new[] { @"C:\\Users\\Jane Doe\\models\\test.gguf", "Jane", "Doe", @"\\models\\test.gguf" },
            new[] { "file:///C:/Users/Jane%20Doe/models/test.gguf", "Jane", "Doe", "file:///<USER_HOME>/models/test.gguf" },
            new[] { "/mnt/c/Users/Jane Doe/models/test.gguf", "Jane", "Doe", "/models/test.gguf" },
            new[] { "/home/jane doe/work/repo", "jane", "doe", "/work/repo" },
            new[] { "/Users/Jane Doe/work/repo", "Jane", "Doe", "/work/repo" },
            new[] { @"C:\Users\Jane Marie Doe\AppData\Local\x", "Marie", "Doe", @"\AppData\Local\x" },
            new[] { "{\"home\": \"C:\\\\Users\\\\Jane Doe\", \"ok\": 1}", "Jane", "Doe", "\"ok\": 1" },
            new[] { "dir=C:\\Users\\Jane Doe\tnext=ok", "Jane", "Doe", "\tnext=ok" },
            new[] { "dir=C:\\Users\\Jane Doe\nnext=ok", "Jane", "Doe", "\nnext=ok" },
            new[] { "loaded from /home/Jane Doe/models/qwen.gguf on Linux", "Jane", "Doe", "/models/qwen.gguf on Linux" },
            new[] { "file:///C:/Users/Jane Doe/models/a.gguf", "Jane", "Doe", "file:///<USER_HOME>/models/a.gguf" }
        };

        for (int i = 0; i < cases.Length; i++) {
            string raw = cases[i][0];
            string tok1 = cases[i][1];
            string tok2 = cases[i][2];
            string keep = cases[i][3];
            string[] rawAudit = W18AutoAttachAndWin11SecurityService.AuditSpacedHomePathPii(raw);
            Check(rawAudit.Length > 0, "W18 P0-1: audit detects raw leak case[" + i + "]");
            string scrubbed = W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(raw);
            Check(scrubbed.IndexOf(tok1, StringComparison.OrdinalIgnoreCase) < 0 &&
                  scrubbed.IndexOf(tok2, StringComparison.OrdinalIgnoreCase) < 0,
                "W18 P0-1: scrubbed case[" + i + "] leaks zero name/surname tokens");
            Check(scrubbed.Contains("<USER_HOME>"), "W18 P0-1: scrubbed case[" + i + "] uses <USER_HOME>");
            Check(scrubbed.Contains(keep), "W18 P0-1: scrubbed case[" + i + "] preserves tail: " + keep);
            Check(W18AutoAttachAndWin11SecurityService.AuditSpacedHomePathPii(scrubbed).Length == 0,
                "W18 P0-1: post-scrub audit is clean for case[" + i + "]");
            Check(W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(scrubbed) == scrubbed,
                "W18 P0-1: scrubber is idempotent for case[" + i + "]");
        }

        // Strict loopback preservation
        string loopbackSample = "server=http://127.0.0.1:8001/v1 alt=http://localhost:8002/health v6=http://[::1]:8003/v1 path=C:\\Users\\Jane Doe\\m.gguf";
        string scrubbedLoop = W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(loopbackSample, "Jane Doe", @"C:\Users\Jane Doe");
        Check(scrubbedLoop.Contains("127.0.0.1:8001") &&
              scrubbedLoop.Contains("localhost:8002") &&
              scrubbedLoop.Contains("[::1]:8003") &&
              !scrubbedLoop.Contains("Jane") && !scrubbedLoop.Contains("Doe"),
            "W18 P0-1: preserves 127.0.0.1, localhost, and ::1 while redacting spaced home path");

        // Passing loopback names as userName never redacts loopback
        string unchangedLoop = W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(
            "http://127.0.0.1:8001 http://localhost:8001 [::1]:8001", "localhost");
        Check(unchangedLoop == "http://127.0.0.1:8001 http://localhost:8001 [::1]:8001",
            "W18 P0-1: safe skip prevents redacting localhost");
        Check(W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii("127.0.0.1", "127.0.0.1") == "127.0.0.1" &&
              W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii("::1", "::1") == "::1",
            "W18 P0-1: safe skip prevents redacting 127.0.0.1 or ::1");

        // Explicit homeDir & userName variants (raw, %20, double-backslash, WSL)
        string explicitText = "home=C:\\Users\\Alice Smith, json=C:\\\\Users\\\\Alice Smith, uri=file:///C:/Users/Alice%20Smith/m.gguf, wsl=/mnt/c/Users/Alice Smith/x, owner=Alice Smith";
        string explicitScrub = W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(
            explicitText, "Alice Smith", @"C:\Users\Alice Smith\");
        Check(!explicitScrub.Contains("Alice") && !explicitScrub.Contains("Smith") &&
              explicitScrub.Contains("<USER_HOME>") && explicitScrub.Contains("owner=<USER>"),
            "W18 P0-1: explicit homeDir and userName redact all encoded variants to <USER_HOME>/<USER>");
        Check(W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii("") == "" &&
              W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(null) == "",
            "W18 P0-1: empty/null text returns empty string safely");
    }

    // =========================================================================
    // 5. #934 Deterministic Duplicate-PCI VRAM Matcher
    // =========================================================================

    static void CheckW18DuplicatePciVramMatcher934()
    {
        const ulong GiB = 1073741824UL;

        // 64-bit QWORD conversion never caps at uint32 4 GiB
        byte[] qword32g = BitConverter.GetBytes(32UL * GiB);
        byte[] dword2g = BitConverter.GetBytes(2u * 1073741824u);
        Check(W18AutoAttachAndWin11SecurityService.ConvertRegistryQwMemorySizeToUInt64(qword32g) == 32UL * GiB,
            "W18 #934: QWORD decoder preserves full 32 GiB");
        Check(W18AutoAttachAndWin11SecurityService.ConvertRegistryQwMemorySizeToUInt64(dword2g) == 2UL * GiB,
            "W18 #934: DWORD decoder handles 4-byte value");
        Check(W18AutoAttachAndWin11SecurityService.ConvertRegistryQwMemorySizeToUInt64(new byte[] { 1, 2 }) == null,
            "W18 #934: short byte array returns null");

        // 1. Generic vs specific: all 6 permutations pick most specific SUBSYS+REV (24 GiB)
        var adapter1 = new PciAdapterCandidate {
            AdapterIndex = 0,
            PnpDeviceId = @"PCI\VEN_1234&DEV_5678&SUBSYS_11111111&REV_01\FAKE",
            VendorHex = "0x1234",
            DeviceHex = "5678",
            DriverDesc = "Fake GPU",
            DriverVersion = "1.0.0.1",
            AdapterRamBytesU32 = 4293918720UL
        };
        var rows3 = new[] {
            new RegistryVramRecord { RegKey = "0000", MatchingId = @"PCI\VEN_1234&DEV_5678", DriverDesc = "Fake GPU", DriverVersion = "1.0.0.1", QwMemorySizeBytes = 8UL * GiB },
            new RegistryVramRecord { RegKey = "0001", MatchingId = @"PCI\VEN_1234&DEV_5678&SUBSYS_11111111", DriverDesc = "Fake GPU", DriverVersion = "1.0.0.1", QwMemorySizeBytes = 16UL * GiB },
            new RegistryVramRecord { RegKey = "0002", MatchingId = @"PCI\VEN_1234&DEV_5678&SUBSYS_11111111&REV_01", DriverDesc = "Fake GPU", DriverVersion = "1.0.0.1", QwMemorySizeBytes = 24UL * GiB }
        };
        foreach (RegistryVramRecord[] perm in W18Permutations(rows3)) {
            PciVramMatchResult r = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { adapter1 }, perm)[0];
            Check(r.Matched && !r.Ambiguous && r.VramBytes == 24UL * GiB &&
                  r.MatchTier == "matching_id_boundary" && !r.AdapterRamCappedU32 &&
                  r.VramSource == "registry_qwMemorySize",
                "W18 #934: permutation picks 24 GiB SUBSYS+REV row deterministically");
        }

        // 2. Hex boundary blocks false prefix match (SUBSYS_1111 and DEV_56789)
        var partial = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_5678&SUBSYS_1111", DriverDesc = "Other", DriverVersion = "0.1", QwMemorySizeBytes = 4UL * GiB };
        var generic = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_5678", DriverDesc = "Other", DriverVersion = "0.1", QwMemorySizeBytes = 16UL * GiB };
        foreach (RegistryVramRecord[] perm in W18Permutations(new[] { partial, generic })) {
            PciVramMatchResult r = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { adapter1 }, perm)[0];
            Check(r.Matched && !r.Ambiguous && r.VramBytes == 16UL * GiB,
                "W18 #934: rejects partial SUBSYS_1111 prefix match");
        }
        var badDev = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_56789&SUBSYS_11111111", DriverDesc = "Fake GPU", DriverVersion = "1.0.0.1", QwMemorySizeBytes = 32UL * GiB };
        PciVramMatchResult badDevRes = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { adapter1 }, new[] { badDev })[0];
        Check(!badDevRes.Matched && !badDevRes.Ambiguous && badDevRes.AdapterRamCappedU32 && badDevRes.VramSource == "win32_adapter_ram_u32",
            "W18 #934: rejects DEV_56789 false prefix and reports capped uint32 fallback");

        // 3. Exact PCI BDF match wins & prevents cross-slot steal
        var bdf1 = new PciAdapterCandidate {
            AdapterIndex = 0, PciBdf = "0000:03:00.0", PnpDeviceId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111&REV_01\SLOT1",
            VendorHex = "8086", DeviceHex = "e222", DriverDesc = "Arc Pro B70", DriverVersion = "32.0.101.9261"
        };
        var bdf2 = new PciAdapterCandidate {
            AdapterIndex = 1, PciBdf = "08:00.0", PnpDeviceId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111&REV_01\SLOT2",
            VendorHex = "8086", DeviceHex = "e222", DriverDesc = "Arc Pro B70", DriverVersion = "32.0.101.9261"
        };
        var recBdf1 = new RegistryVramRecord { RegKey = "0001", PciBdf = "03:00.0", MatchingId = @"PCI\VEN_8086&DEV_E222", QwMemorySizeBytes = 32UL * GiB };
        var recBdf2 = new RegistryVramRecord { RegKey = "0002", PciBdf = "0000:08:00.0", MatchingId = @"PCI\VEN_8086&DEV_E222", QwMemorySizeBytes = 16UL * GiB };
        foreach (RegistryVramRecord[] perm in W18Permutations(new[] { recBdf1, recBdf2 })) {
            PciVramMatchResult[] res = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { bdf1, bdf2 }, perm);
            Check(res[0].Matched && res[0].MatchTier == "exact_bdf" && res[0].VramBytes == 32UL * GiB &&
                  res[1].Matched && res[1].MatchTier == "exact_bdf" && res[1].VramBytes == 16UL * GiB,
                "W18 #934: exact PCI BDF matches each same-VID/DID card across domain/short form");
        }
        // Wrong BDF must NOT steal other slot
        PciVramMatchResult noStealBdf = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { bdf2 }, new[] { recBdf1 })[0];
        Check(!noStealBdf.Matched && !noStealBdf.Ambiguous, "W18 #934: BDF mismatch never steals another slot's VRAM");

        // 4. Exact InstanceId match wins & prevents cross-slot steal
        string slot2Pnp = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111&REV_01\FAKE_SLOT2";
        var instAdapter = new PciAdapterCandidate {
            AdapterIndex = 1, PnpDeviceId = slot2Pnp, VendorHex = "8086", DeviceHex = "e222",
            DriverDesc = "Fake B65 Super", DriverVersion = "32.0.101.9261"
        };
        var slot1Rec = new RegistryVramRecord { InstanceId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111&REV_01\FAKE_SLOT1", MatchingId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111", QwMemorySizeBytes = 16UL * GiB };
        var slot2Rec = new RegistryVramRecord { InstanceId = slot2Pnp, MatchingId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111", QwMemorySizeBytes = 32UL * GiB };
        foreach (RegistryVramRecord[] perm in W18Permutations(new[] { slot1Rec, slot2Rec })) {
            PciVramMatchResult r = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { instAdapter }, perm)[0];
            Check(r.Matched && !r.Ambiguous && r.MatchTier == "exact_instance" && r.VramBytes == 32UL * GiB,
                "W18 #934: exact InstanceId wins across permutations");
        }
        Check(!W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { instAdapter }, new[] { slot1Rec })[0].Matched,
            "W18 #934: missing slot2 instance never steals slot1");

        // 5. Identical same-byte 32 GiB chooses smallest RegKey; conflicting sizes mark Ambiguous=true
        var sameA = new RegistryVramRecord { RegKey = "0001", MatchingId = @"PCI\VEN_8086&DEV_E222", DriverDesc = "Fake B70", DriverVersion = "32.0.101.9261", QwMemorySizeBytes = 34359738368UL };
        var sameB = new RegistryVramRecord { RegKey = "0000", MatchingId = @"PCI\VEN_8086&DEV_E222", DriverDesc = "Fake B70", DriverVersion = "32.0.101.9261", QwMemorySizeBytes = 34359738368UL };
        var b70Cand = new PciAdapterCandidate { PnpDeviceId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111&REV_01\FAKE", VendorHex = "8086", DeviceHex = "e222", DriverDesc = "Fake B70", DriverVersion = "32.0.101.9261" };
        foreach (RegistryVramRecord[] perm in W18Permutations(new[] { sameA, sameB })) {
            PciVramMatchResult r = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { b70Cand }, perm)[0];
            Check(r.Matched && !r.Ambiguous && r.VramBytes == 34359738368UL && r.MatchedRegKey == "0000" && r.VramGiB == 32.0,
                "W18 #934: identical 32 GiB rows tie-break to lowest RegKey 0000");
        }

        var diffA = new RegistryVramRecord { RegKey = "0000", MatchingId = @"PCI\VEN_8086&DEV_E222", DriverDesc = "Fake Dual", DriverVersion = "32.0.101.9261", QwMemorySizeBytes = 16UL * GiB };
        var diffB = new RegistryVramRecord { RegKey = "0001", MatchingId = @"PCI\VEN_8086&DEV_E222", DriverDesc = "Fake Dual", DriverVersion = "32.0.101.9261", QwMemorySizeBytes = 32UL * GiB };
        var dualCand = new PciAdapterCandidate { PnpDeviceId = @"PCI\VEN_8086&DEV_E222&SUBSYS_11111111&REV_01\FAKE", VendorHex = "8086", DeviceHex = "e222", DriverDesc = "Fake Dual", DriverVersion = "32.0.101.9261", AdapterRamBytesU32 = 4293918720UL };
        foreach (RegistryVramRecord[] perm in W18Permutations(new[] { diffA, diffB })) {
            PciVramMatchResult r = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { dualCand }, perm)[0];
            Check(!r.Matched && r.Ambiguous && r.CandidateCount == 2 && r.AdapterRamCappedU32,
                "W18 #934: conflicting equal-rank sizes mark Ambiguous=true without guessing");
            Check((bool)r.ToPublicJsonObject()["ambiguous"], "W18 #934: JSON serializes ambiguous=true");
        }

        // 6. Desc/Ver tiebreaks and zero-byte row skipped
        var weak = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_5678&SUBSYS_AAAA0001", DriverDesc = "Other", DriverVersion = "31.0.0.1", QwMemorySizeBytes = 8UL * GiB };
        var verOnly = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_5678&SUBSYS_AAAA0002", DriverDesc = "Other", DriverVersion = "32.0.101.9000", QwMemorySizeBytes = 12UL * GiB };
        var descVer = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_5678&SUBSYS_AAAA0003", DriverDesc = "Fake Card", DriverVersion = "32.0.101.9000", QwMemorySizeBytes = 16UL * GiB };
        var cardCand = new PciAdapterCandidate { PnpDeviceId = @"PCI\VEN_1234&DEV_5678&SUBSYS_99999999&REV_01\FAKE", VendorHex = "1234", DeviceHex = "5678", DriverDesc = "Fake Card", DriverVersion = "32.0.101.9000" };
        foreach (RegistryVramRecord[] perm in W18Permutations(new[] { weak, verOnly, descVer })) {
            PciVramMatchResult r = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { cardCand }, perm)[0];
            Check(r.Matched && !r.Ambiguous && r.MatchTier == "desc_or_ver_fallback" && r.VramBytes == 16UL * GiB,
                "W18 #934: desc+ver fallback beats ver-only and weak fallback");
        }

        var zeroRow = new RegistryVramRecord { MatchingId = @"PCI\VEN_1234&DEV_5678", QwMemorySizeBytes = 0UL };
        PciVramMatchResult zeroSkip = W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(new[] { cardCand }, new[] { zeroRow, generic })[0];
        Check(zeroSkip.Matched && zeroSkip.VramBytes == 16UL * GiB,
            "W18 #934: ignores zero-byte registry rows");

        Check(W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(null, new[] { generic }).Length == 0,
            "W18 #934: null adapter list returns empty array");
    }

    // =========================================================================
    // 6. Facade Wiring & ThrowIfDisposed() Guards
    // =========================================================================

    static void CheckW18WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w18-facade-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(tmp)) {
                Check(svc.W18SecurityService != null, "W18 Facade: exposes W18SecurityService");
                Check(svc.CheckArtifactCollisionGuard(W18AutoAttachAndWin11SecurityService.ParakeetCollisionBytes).Status == "COLLISION_SHA256_REQUIRED",
                    "W18 Facade: CheckArtifactCollisionGuard wired");
                Check(svc.VerifyArtifactFileSha256Strict(Path.Combine(tmp, "missing.gguf")).Status == "FILE_NOT_FOUND",
                    "W18 Facade: VerifyArtifactFileSha256Strict wired");
                Check(svc.ResolveCompanionSelection(new CompanionEntryDescriptor {
                    Id = "ok", Files = new[] { new CompanionArtifactSpec { Filename = "m.gguf", HfRepo = "o/r", BytesSize = 10 } }
                }).Ok, "W18 Facade: ResolveCompanionSelection wired");
                Check(svc.BuildCompanionAutoAttachFlags(new CompanionEntryDescriptor { Id = "ok" }).Ok,
                    "W18 Facade: BuildCompanionAutoAttachFlags wired");
                Check(svc.DecodeUtf8StrictRejectBom(Encoding.UTF8.GetBytes("{}")).Ok,
                    "W18 Facade: DecodeUtf8StrictRejectBom wired");
                Check(!svc.ValidateZipEntryNameWin11("..\\evil.dll").Valid,
                    "W18 Facade: ValidateZipEntryNameWin11 wired");
                Check(!svc.ValidateZipEntryMetadataWin11("pkg/a.bin", 1, 0).Valid,
                    "W18 Facade: ValidateZipEntryMetadataWin11 wired");
                Check(svc.ParseAndValidateZip0x7075Extra(Array.Empty<byte>(), Array.Empty<byte>()).Valid,
                    "W18 Facade: ParseAndValidateZip0x7075Extra wired");
                Check(svc.PlanTransactionalSwap(@"C:\a\cur", @"C:\a\stg", @"C:\a\bak").Accepted,
                    "W18 Facade: PlanTransactionalSwap wired");
                Check(svc.ScrubSpacedHomePathPii(@"C:\Users\Jane Doe\m.gguf").Contains("<USER_HOME>"),
                    "W18 Facade: ScrubSpacedHomePathPii wired");
                Check(svc.AuditSpacedHomePathPii(@"C:\Users\Jane Doe\m.gguf").Length == 1,
                    "W18 Facade: AuditSpacedHomePathPii wired");
                Check(svc.MatchDuplicatePciVramDeterministic(Array.Empty<PciAdapterCandidate>(), Array.Empty<RegistryVramRecord>()).Length == 0,
                    "W18 Facade: MatchDuplicatePciVramDeterministic wired");
            }

            Check(W18Throws<ObjectDisposedException>(() => svc.CheckArtifactCollisionGuard(10)),
                "W18 dispose guard: CheckArtifactCollisionGuard");
            Check(W18Throws<ObjectDisposedException>(() => svc.VerifyArtifactFileSha256Strict("x")),
                "W18 dispose guard: VerifyArtifactFileSha256Strict");
            Check(W18Throws<ObjectDisposedException>(() => svc.ResolveCompanionSelection(null)),
                "W18 dispose guard: ResolveCompanionSelection");
            Check(W18Throws<ObjectDisposedException>(() => svc.BuildCompanionAutoAttachFlags(null)),
                "W18 dispose guard: BuildCompanionAutoAttachFlags");
            Check(W18Throws<ObjectDisposedException>(() => svc.DecodeUtf8StrictRejectBom(null)),
                "W18 dispose guard: DecodeUtf8StrictRejectBom");
            Check(W18Throws<ObjectDisposedException>(() => svc.ValidateZipEntryNameWin11("a")),
                "W18 dispose guard: ValidateZipEntryNameWin11");
            Check(W18Throws<ObjectDisposedException>(() => svc.ValidateZipEntryMetadataWin11("a", 0, 0)),
                "W18 dispose guard: ValidateZipEntryMetadataWin11");
            Check(W18Throws<ObjectDisposedException>(() => svc.ParseAndValidateZip0x7075Extra(null, null)),
                "W18 dispose guard: ParseAndValidateZip0x7075Extra");
            Check(W18Throws<ObjectDisposedException>(() => svc.PlanTransactionalSwap(@"C:\a\cur", @"C:\a\stg", @"C:\a\bak")),
                "W18 dispose guard: PlanTransactionalSwap");
            Check(W18Throws<ObjectDisposedException>(() => svc.ScrubSpacedHomePathPii("x")),
                "W18 dispose guard: ScrubSpacedHomePathPii");
            Check(W18Throws<ObjectDisposedException>(() => svc.AuditSpacedHomePathPii("x")),
                "W18 dispose guard: AuditSpacedHomePathPii");
            Check(W18Throws<ObjectDisposedException>(() => svc.MatchDuplicatePciVramDeterministic(null, null)),
                "W18 dispose guard: MatchDuplicatePciVramDeterministic");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
