using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Validated --lora PATH[:SCALE] specification matching arcane/serve/universal_server.py:_parse_lora_spec.
    internal sealed class LoraAdapterSpec
    {
        static readonly Regex AsciiFloatPattern = new Regex(
            @"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal readonly string Path;
        internal readonly float Scale;
        internal readonly bool HasExplicitScale;
        internal readonly string RawSpec;

        LoraAdapterSpec(string path, float scale, bool hasExplicitScale, string rawSpec)
        {
            Path = path;
            Scale = scale;
            HasExplicitScale = hasExplicitScale;
            RawSpec = rawSpec;
        }

        internal static LoraAdapterSpec Parse(string spec)
        {
            if (string.IsNullOrEmpty(spec))
                throw new ArgumentException("--lora requires a non-empty PATH[:SCALE].", nameof(spec));

            int lastSep = Math.Max(spec.LastIndexOf('/'), spec.LastIndexOf('\\'));
            int lastColon = spec.LastIndexOf(':');
            string path = spec;
            float scale = 1.0f;
            bool hasScale = false;

            if (lastColon > lastSep) {
                path = spec.Substring(0, lastColon);
                string scaleText = spec.Substring(lastColon + 1);
                if (!AsciiFloatPattern.IsMatch(scaleText))
                    throw new ArgumentException("Invalid --lora scale in '" + spec + "'; expected an ASCII decimal float.", nameof(spec));

                int expIdx = scaleText.IndexOfAny(new[] { 'e', 'E' });
                string mantissa = expIdx >= 0 ? scaleText.Substring(0, expIdx) : scaleText;
                bool nonzeroText = mantissa.Any(ch => ch >= '1' && ch <= '9');

                double parsedDouble;
                if (!double.TryParse(scaleText, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedDouble) ||
                    double.IsNaN(parsedDouble) || double.IsInfinity(parsedDouble)) {
                    throw new ArgumentException("Invalid --lora scale in '" + spec + "'; scale must be a finite float32 value.", nameof(spec));
                }

                float scaleF32 = (float)parsedDouble;
                if (float.IsNaN(scaleF32) || float.IsInfinity(scaleF32) || (nonzeroText && scaleF32 == 0.0f)) {
                    throw new ArgumentException("Invalid --lora scale in '" + spec + "'; scale must be a finite non-underflowing float32 value.", nameof(spec));
                }

                scale = scaleF32;
                hasScale = true;
            }

            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("--lora path must not be empty in '" + spec + "'.", nameof(spec));
            if (path.StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException("--lora path must not start with '-' (use ./ or an absolute path): '" + path + "'.", nameof(spec));
            if (path.Any(ch => ch < 32 || ch == 127))
                throw new ArgumentException("--lora path must not contain control characters: '" + spec + "'.", nameof(spec));

            return new LoraAdapterSpec(path, scale, hasScale, spec);
        }

        internal static string Format(string path, float? scale = null)
        {
            string spec = scale.HasValue
                ? path + ":" + scale.Value.ToString("R", CultureInfo.InvariantCulture)
                : path;
            return Parse(spec).ToCliValue();
        }

        internal string ToCliValue() =>
            HasExplicitScale
                ? Path + ":" + Scale.ToString("R", CultureInfo.InvariantCulture)
                : Path;
    }

    internal sealed class CatalogArtifactRevision
    {
        internal readonly string Revision;
        internal readonly long SizeBytes;
        internal readonly string Sha256;
        internal readonly string Note;

        internal CatalogArtifactRevision(string revision, long sizeBytes, string sha256 = "", string note = "")
        {
            Revision = (revision ?? "").Trim();
            SizeBytes = sizeBytes < 0 ? 0 : sizeBytes;
            Sha256 = (sha256 ?? "").Trim().ToLowerInvariant();
            Note = note ?? "";
        }
    }

    internal sealed class CatalogArtifact
    {
        internal readonly string FileName;
        internal readonly string HfRepo;
        internal readonly string Revision;
        internal readonly string HfSubdir;
        internal readonly string LocalSubdir;
        internal readonly long SizeBytes;
        internal readonly string Sha256;
        internal readonly string Role; // "main" | "shard" | "engram" | "drafter" | "dflash" | "lora" | "vision" | "audio" | "tts" | "token2wav" | "metadata"
        internal readonly bool Required;
        internal readonly string[] LocalAliases;
        internal readonly CatalogArtifactRevision[] KnownLegacyRevisions;

        internal bool HasPinnedSha256 => !string.IsNullOrEmpty(Sha256) && Sha256.Length == 64;

        internal CatalogArtifact(
            string fileName,
            string hfRepo,
            string revision = "main",
            string hfSubdir = "",
            string localSubdir = "",
            long sizeBytes = 0,
            string sha256 = "",
            string role = "main",
            bool required = true,
            string[] localAliases = null,
            CatalogArtifactRevision[] knownLegacyRevisions = null)
        {
            FileName = fileName ?? "";
            HfRepo = hfRepo ?? "";
            Revision = string.IsNullOrWhiteSpace(revision) ? "main" : revision.Trim();
            HfSubdir = (hfSubdir ?? "").Trim('/');
            LocalSubdir = (localSubdir ?? "").Trim('/', '\\');
            SizeBytes = sizeBytes < 0 ? 0 : sizeBytes;
            Sha256 = (sha256 ?? "").Trim().ToLowerInvariant();
            Role = string.IsNullOrWhiteSpace(role) ? "main" : role.Trim().ToLowerInvariant();
            Required = required;
            LocalAliases = localAliases ?? Array.Empty<string>();
            KnownLegacyRevisions = knownLegacyRevisions ?? Array.Empty<CatalogArtifactRevision>();
        }

        internal string RelativeLocalPath =>
            string.IsNullOrEmpty(LocalSubdir)
                ? FileName
                : Path.Combine(LocalSubdir.Replace('/', Path.DirectorySeparatorChar), FileName);

        internal string ResolveDownloadUrl(string baseOrigin = "https://huggingface.co")
        {
            string origin = string.IsNullOrWhiteSpace(baseOrigin)
                ? "https://huggingface.co"
                : baseOrigin.Trim().TrimEnd('/');
            string repo = HfRepo.Trim('/');
            string relPath = string.IsNullOrEmpty(HfSubdir) ? FileName : HfSubdir + "/" + FileName;
            if (repo.IndexOf("/resolve/", StringComparison.OrdinalIgnoreCase) >= 0)
                return origin + "/" + repo + "/" + relPath;
            return origin + "/" + repo + "/resolve/" + Revision + "/" + relPath;
        }
    }

    internal sealed class CatalogHardwareFit
    {
        internal bool Fits { get; set; }
        internal string Mode { get; set; } // "vram" | "hybrid_host_offload" | "insufficient"
        internal int EffectiveHostCacheMiB { get; set; }
        internal int EffectiveInkSnapMaxMiB { get; set; }
        internal string Warning { get; set; }
        internal string RecommendedQuant { get; set; }
    }

    internal sealed class Catalog
    {
        internal static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arcane Desktop", "Models");

        internal const string Tier1 = "Tier-1 Flagship";
        internal const string Tier2 = "Tier-2 Multi-Card Flagship";
        internal const string TierCompact = "Compact / Test";
        internal const string CompactStarterId = "qwen3-0.6b-compact";
        internal const string Gemma26BCanonicalRevision = "c099eb48e663fd284577b04978a94ffccb261841";
        internal const long Gemma26BCanonicalQ8Bytes = 27636232928L;
        internal const string Gemma26BCanonicalQ8Sha256 = "d4bf9791d727d7b88aeea89aba309c68086a4d51cf337047c4e51dde7e243058";
        internal const string Gemma26BLegacyQ8Revision = "3bb10d594514ef4edb7f3a65d41a7e4eb8c5767a";
        internal const long Gemma26BLegacyQ8Bytes = 27636230944L;
        internal const string Gemma26BLegacyQ8Sha256 = "50e180d69641e017d7e08a6f602988effde8232ff6bc0231e839636fdcc03d8f";

        // Publisher-verified UD-Q4_K_M option kept distinct from canonical Q8 and local Q4 aliases (#21).
        internal static readonly CatalogArtifact Gemma26BPublisherQ4 = new CatalogArtifact(
            "gemma-4-26B-A4B-it-UD-Q4_K_M.gguf",
            "unsloth/gemma-4-26B-A4B-it-GGUF",
            revision: Gemma26BCanonicalRevision,
            sizeBytes: 16947541728L,
            sha256: "f2c28b3dc4776931ac6f879e11f203dec637ea0f14267a86ec8f6165f63f293f",
            role: "main",
            required: true);

        internal readonly string Id, Name, FileName, Hash, Source;
        internal readonly long Size;
        internal readonly string Tier, Arch, Quant, RecommendedKv, MinEngineRelease, HardwareNote;
        internal readonly int MinB70Cards, RecommendedB70Cards, MaxB70Cards;
        internal readonly int MinVramGiB, FullVramGiB, MinHostRamGiB, RecommendedHostCacheMiB, RecommendedInkSnapMaxMiB, RecommendedContext;
        internal readonly bool SupportsDFlash, SupportsOmni, SupportsVision, SupportsTools, SupportsThinking, SupportsLora;
        internal readonly CatalogArtifact[] BundleFiles;

        internal bool HasVerifiedHash => !string.IsNullOrEmpty(Hash) && Hash.Length == 64;
        internal bool IsFlagship => Tier == Tier1 || Tier == Tier2;
        internal bool HasBundleMetadata => BundleFiles != null && BundleFiles.Length > 0;
        internal bool CanDirectDownload =>
            HasVerifiedHash &&
            (BundleFiles == null || !BundleFiles.Any(f => f.Required && !string.Equals(f.Role, "main", StringComparison.OrdinalIgnoreCase)));
        internal long RequiredBundleBytes => BundleFiles == null ? Size : BundleFiles.Where(f => f.Required).Sum(f => f.SizeBytes);

        // Backward-compatible 5-arg constructor used by Smoke.cs download verification tests.
        internal Catalog(string name, string file, string source, long size, string hash)
            : this(
                id: file ?? name ?? "custom",
                name: name,
                file: file,
                source: source,
                size: size,
                hash: hash,
                tier: TierCompact,
                arch: "qwen3",
                quant: "Q4_K_M",
                minB70Cards: 0,
                recommendedB70Cards: 0,
                maxB70Cards: 1,
                minVramGiB: 1,
                fullVramGiB: 1,
                minHostRamGiB: 4,
                recommendedHostCacheMiB: 256,
                recommendedKv: "q8_0",
                recommendedContext: 8192,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: false,
                supportsThinking: false,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Compact local model")
        {
        }

        internal Catalog(
            string id,
            string name,
            string file,
            string source,
            long size,
            string hash,
            string tier,
            string arch,
            string quant,
            int minB70Cards,
            int recommendedB70Cards,
            int maxB70Cards,
            int minVramGiB,
            int fullVramGiB,
            int minHostRamGiB,
            int recommendedHostCacheMiB,
            string recommendedKv,
            int recommendedContext,
            bool supportsDFlash,
            bool supportsOmni,
            bool supportsVision,
            bool supportsTools,
            bool supportsThinking,
            string minEngineRelease,
            string hardwareNote,
            int recommendedInkSnapMaxMiB = 0,
            CatalogArtifact[] bundleFiles = null,
            bool supportsLora = false)
        {
            Id = id;
            Name = name;
            FileName = file;
            Source = source;
            Size = size;
            Hash = hash ?? "";
            Tier = tier;
            Arch = arch;
            Quant = quant;
            MinB70Cards = minB70Cards;
            RecommendedB70Cards = recommendedB70Cards;
            MaxB70Cards = maxB70Cards;
            MinVramGiB = minVramGiB;
            FullVramGiB = fullVramGiB;
            MinHostRamGiB = minHostRamGiB;
            RecommendedHostCacheMiB = recommendedHostCacheMiB;
            RecommendedInkSnapMaxMiB = recommendedInkSnapMaxMiB;
            RecommendedKv = recommendedKv;
            RecommendedContext = recommendedContext;
            SupportsDFlash = supportsDFlash;
            SupportsOmni = supportsOmni;
            SupportsVision = supportsVision;
            SupportsTools = supportsTools;
            SupportsThinking = supportsThinking;
            SupportsLora = supportsLora;
            MinEngineRelease = minEngineRelease ?? ArcaneReleaseVersion.RecommendedEngineRelease;
            HardwareNote = hardwareNote ?? "";
            BundleFiles = (bundleFiles != null && bundleFiles.Length > 0)
                ? bundleFiles
                : new[] {
                    new CatalogArtifact(
                        fileName: file,
                        hfRepo: source,
                        sizeBytes: size,
                        sha256: hash ?? "",
                        role: "main",
                        required: true)
                };
        }

        // Hardware-verified Tier-1 & Tier-2 flagships for arcane-v2.11-universal (1x-6x Arc Pro B70),
        // plus one SHA-256 verified compact starter for Xe-LPG & offline smoke tests.
        internal static readonly Catalog[] Choices = {
            new Catalog(
                id: "qwen4-35b-a3b",
                name: "Qwen4 35B-A3B \u00b7 XeBit4 / UD-Q4_K_XL + DBlaze-V4",
                file: "Qwen4-35B-A3B-XeBit4.gguf",
                source: "steveseguin/arcane-v2.11-flagships",
                size: 20401094656L,
                hash: "",
                tier: Tier1,
                arch: "qwen4exp",
                quant: "XeBit4 / UD-Q4_K_XL",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 2,
                minVramGiB: 21,
                fullVramGiB: 21,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 1024,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: true,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "1x B70 flagship coding agent: XeBit4 receipt 4ed8b483 measures ~19 GiB / 472.5 t/s with DBlaze-V4 DFlash-2 and 8.97x warm 24K prefix cache (ARCANE_HOST_CACHE_MB=1024); downloadable UD-Q4_K_XL 2-shard bundle totals 33.75 GiB (separate representation, estimate only).",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf",
                        "unsloth/Qwen4-35B-A3B-GGUF",
                        revision: "85a51187d937d87d799be9a10fa30732ee31432c",
                        hfSubdir: "UD-Q4_K_XL",
                        sizeBytes: 24719106144L,
                        sha256: "c70ce391c1a6bb464837e52c5c5648292cb48b7ab38fb01b2238ed0676b97cb8",
                        role: "main",
                        required: true,
                        localAliases: new[] { "Qwen4-35B-A3B-XeBit4.gguf" }),
                    new CatalogArtifact(
                        "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf",
                        "unsloth/Qwen4-35B-A3B-GGUF",
                        revision: "85a51187d937d87d799be9a10fa30732ee31432c",
                        hfSubdir: "UD-Q4_K_XL",
                        sizeBytes: 11520258240L,
                        sha256: "419b93856e79a6f2338160d98d3b6b75042c57786af92c3010405b7b808dc4b4",
                        role: "shard",
                        required: true),
                    new CatalogArtifact(
                        "config.json",
                        "nxtlvltech/Qwen4-35B-A3B-B-Line-DBlaze-V4",
                        revision: "99772ed0c7b45cf7c1a4cced3c1a8891c884301b",
                        localSubdir: "DBlaze-V4-Qwen4-35B-A3B",
                        sizeBytes: 2098L,
                        sha256: "732f6d6f74fe7f54111ba252cff614e247fb1ce1728944e28e5f0129578337ba",
                        role: "dflash",
                        required: false),
                    new CatalogArtifact(
                        "model.safetensors",
                        "nxtlvltech/Qwen4-35B-A3B-B-Line-DBlaze-V4",
                        revision: "99772ed0c7b45cf7c1a4cced3c1a8891c884301b",
                        localSubdir: "DBlaze-V4-Qwen4-35B-A3B",
                        sizeBytes: 790326352L,
                        sha256: "9cc406cf084482652d47f2f8a0792ca88e41f44a1c88fd7e1af98bbd2965240c",
                        role: "dflash",
                        required: false),
                    new CatalogArtifact(
                        "mmproj-BF16.gguf",
                        "unsloth/Qwen4-35B-A3B-GGUF",
                        revision: "3260a77d6f04ad2a5b227b1915b6a1d148140fad",
                        sizeBytes: 902822144L,
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "qwen3.8-27b",
                name: "Qwen 3.8 27B \u00b7 Q4_K_M",
                file: "Qwen3.8-27B-Q4_K_M.gguf",
                source: "unsloth/Qwen3.8-27B-GGUF",
                size: 16564259744L,
                hash: "",
                tier: Tier1,
                arch: "qwen35",
                quant: "Q4_K_M",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 2,
                minVramGiB: 20,
                fullVramGiB: 20,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 4096,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: true,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Dense 64-layer 27B on 1x B70; 24K q8_0 KV is 3,151.1 MiB so ARCANE_HOST_CACHE_MB>=4096 is required for warm prefix cache.",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "Qwen3.8-27B-UD-Q4_K_M.gguf",
                        "unsloth/Qwen3.8-27B-GGUF",
                        revision: "4af51b3542f775b0a8e4b310bfb3f17e01c306c9",
                        sizeBytes: 16564259744L,
                        sha256: "1bce504dfecd84153666928a41d8a66706f0158d3a317bc519b672819d7dc529",
                        role: "main",
                        required: true,
                        localAliases: new[] { "Qwen3.8-27B-Q4_K_M.gguf" }),
                    new CatalogArtifact(
                        "mtp-Qwen3.8-27B-Q4_0.gguf",
                        "unsloth/Qwen3.8-27B-GGUF",
                        revision: "4af51b3542f775b0a8e4b310bfb3f17e01c306c9",
                        hfSubdir: "MTP",
                        sizeBytes: 1369590656L,
                        role: "drafter",
                        required: false),
                    new CatalogArtifact(
                        "mmproj-BF16.gguf",
                        "unsloth/Qwen3.8-27B-GGUF",
                        revision: "4af51b3542f775b0a8e4b310bfb3f17e01c306c9",
                        sizeBytes: 931146432L,
                        sha256: "83ee4f4f205fa514161778c41df1ea14144faa0f713510893b63c2395f5c2d53",
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "inkling-2-mini",
                name: "Inkling 2 Mini \u00b7 UD-IQ4_XS + DFlash-2",
                file: "Inkling-2-Mini-UD-IQ4_XS.gguf",
                source: "unsloth/Inkling-2-Mini-GGUF",
                size: 17179869184L,
                hash: "",
                tier: Tier1,
                arch: "inkling2",
                quant: "UD-IQ4_XS",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 6,
                minVramGiB: 18,
                fullVramGiB: 18,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 1024,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: true,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "1x-6x B70 reasoning & tool flagship with DFlash-2 speculative decoding; requires INK_SNAP_MAX_MB>=1536 (24K snapshot ~981-1,000 MiB) and ARCANE_HOST_CACHE_MB>=1024.",
                recommendedInkSnapMaxMiB: 1536,
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "Inkling-2-Mini-UD-IQ4_XS.gguf",
                        "unsloth/Inkling-2-Mini-GGUF",
                        revision: "45fd08764f2b0bf16b03a5483a80e5c7aaec8772",
                        sizeBytes: 15733755232L,
                        sha256: "a861d21e7c6d7bc69d8cdcdfb9eb195fd37ef1cd2ab31499db61cd7d30d9b3a1",
                        role: "main",
                        required: true),
                    new CatalogArtifact(
                        "dflash2-Inkling-2-Mini-Q8_0.gguf",
                        "unsloth/Inkling-2-Mini-GGUF",
                        revision: "main",
                        role: "drafter",
                        required: false,
                        localAliases: new[] { "dspark-Inkling-2-Mini-Q8_0.gguf" }),
                    new CatalogArtifact(
                        "mmproj-BF16.gguf",
                        "unsloth/Inkling-2-Mini-GGUF",
                        revision: "45fd08764f2b0bf16b03a5483a80e5c7aaec8772",
                        sizeBytes: 641805760L,
                        sha256: "2c165c78790e78a3f45a2d1e9e931083e52ee69d45ff2a0dc9c281fdf1a666e7",
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "muse-glimmer-1.5-30b",
                name: "Muse Glimmer 1.5 30B \u00b7 INT4 / UD-Q4_K_XL + DFlash-2",
                file: "Muse-Glimmer-1.5-30B-UD-Q4_K_XL.gguf",
                source: "meta-models/Muse-Glimmer-1.5-30B-GGUF",
                size: 18253611008L,
                hash: "",
                tier: Tier1,
                arch: "muse-glimmer",
                quant: "INT4 / UD-Q4_K_XL",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 2,
                minVramGiB: 18,
                fullVramGiB: 18,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 2048,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: true,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "1x B70 ATEM tool-calling and reasoning flagship with DFlash-2 drafting; set ARCANE_HOST_CACHE_MB>=1024 (2048 recommended for 32K multi-turn).",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf",
                        "meta-models/Muse-Glimmer-1.5-30B-GGUF",
                        revision: "916bf4e6737f6e99751310a7d4c569f21da516aa",
                        sizeBytes: 15686273440L,
                        sha256: "ded20b3bb3e98b9872a53e6e4c59b4b2e4c77d793c9559ac5c534d415addeb91",
                        role: "main",
                        required: true,
                        localAliases: new[] { "Muse-Glimmer-1.5-30B-UD-Q4_K_XL.gguf" }),
                    new CatalogArtifact(
                        "dflash-Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf",
                        "meta-models/Muse-Glimmer-1.5-30B-GGUF",
                        revision: "916bf4e6737f6e99751310a7d4c569f21da516aa",
                        sizeBytes: 1883980192L,
                        sha256: "f60ab6dee1087d830cea161e8b9aa0190fe4e1dd857a78caa892aa2664f461d2",
                        role: "drafter",
                        required: false),
                    new CatalogArtifact(
                        "mmproj-Muse-Glimmer-1.5-30B-INT4.gguf",
                        "meta-models/Muse-Glimmer-1.5-30B-GGUF",
                        revision: "916bf4e6737f6e99751310a7d4c569f21da516aa",
                        sizeBytes: 1664293760L,
                        sha256: "7b7ccaf0d05732d42c6c41add16616086cffdf426c7c55b9460db82429da2827",
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "minicpm-o-5.5-omni",
                name: "MiniCPM-o 5.5 Live Omni \u00b7 Q4_K_M + mmproj + voice",
                file: "MiniCPM-o-5_5-Q4_K_M.gguf",
                source: "openbmb/MiniCPM-o-5_5-gguf",
                size: 21166323776L,
                hash: "",
                tier: Tier1,
                arch: "qwen35moe",
                quant: "Q4_K_M + mmproj + voice",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 1,
                minVramGiB: 24,
                fullVramGiB: 24,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 1024,
                recommendedKv: "f16",
                recommendedContext: 16384,
                supportsDFlash: false,
                supportsOmni: true,
                supportsVision: true,
                supportsTools: false,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Native --omni live duplex voice + camera/screen streaming over /v1/realtime; requires --kv f16.",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "MiniCPM-o-5_5-Q4_K_M.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        sizeBytes: 21166323776L,
                        sha256: "20988ab7be8e2236c7d6fd3eed3647bb2ff240d09a8c02a3c0e94f63d194389b",
                        role: "main",
                        required: true,
                        localAliases: new[] { "MiniCPM-o-5.5-Q4_K_M.gguf" }),
                    new CatalogArtifact(
                        "MiniCPM-o-5_5-vision-F16.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "vision",
                        localSubdir: "vision",
                        sizeBytes: 1106898496L,
                        sha256: "f7db92342114362372ad502159ff1ed2f457c04d2de0145a48ad57bfed8c7d6b",
                        role: "vision",
                        required: true),
                    new CatalogArtifact(
                        "MiniCPM-o-5_5-audio-F16.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "audio",
                        localSubdir: "audio",
                        sizeBytes: 630791392L,
                        sha256: "b7e0f0c105a0acfd4da33c858c50e69a2bb57f68f81d8fdf89f26cd386f45cef",
                        role: "audio",
                        required: true),
                    new CatalogArtifact(
                        "MiniCPM-o-5_5-tts-F16.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "tts",
                        localSubdir: "tts",
                        sizeBytes: 837197888L,
                        sha256: "124ecc2d496e5cd44a694bb47db9fbc2247d73be987e77ce979591f9be03f521",
                        role: "tts",
                        required: true),
                    new CatalogArtifact(
                        "MiniCPM-o-5_5-projector-F16.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "tts",
                        localSubdir: "tts",
                        sizeBytes: 4331808L,
                        sha256: "3e60e7ecb957016c24c502f23358af95127116e6010445439ef063176f7353fd",
                        role: "tts",
                        required: true),
                    new CatalogArtifact(
                        "encoder.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "token2wav-gguf",
                        localSubdir: "token2wav-gguf",
                        sizeBytes: 151338848L,
                        sha256: "b8184d7a78d5bc40ae88aee946fdec898f4dd07f10fc966258dc951dc5db93b8",
                        role: "token2wav",
                        required: true),
                    new CatalogArtifact(
                        "flow_matching.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "token2wav-gguf",
                        localSubdir: "token2wav-gguf",
                        sizeBytes: 458250144L,
                        sha256: "f8d710a1bd986f2a4e8e826df42580f10b7f700150a653c4f6534d0bb8b00ad7",
                        role: "token2wav",
                        required: true),
                    new CatalogArtifact(
                        "flow_extra.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "token2wav-gguf",
                        localSubdir: "token2wav-gguf",
                        sizeBytes: 13663232L,
                        sha256: "df73ff4e43f7b1f96b8ffcf546c5d0fc49fa177c3d9f6d5c4b9acfe9e61c4905",
                        role: "token2wav",
                        required: true),
                    new CatalogArtifact(
                        "causal_hift.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "token2wav-gguf",
                        localSubdir: "token2wav-gguf",
                        sizeBytes: 83079104L,
                        sha256: "9bbba4ea8d102c6c31d20d889c054c3845eb99c5180959acd8b5f234a8415a73",
                        role: "token2wav",
                        required: true),
                    new CatalogArtifact(
                        "prompt_cache.gguf",
                        "openbmb/MiniCPM-o-5_5-gguf",
                        revision: "002d2dcc2976b2a8619b6ee9d8fd6e9898a9557b",
                        hfSubdir: "token2wav-gguf",
                        localSubdir: "token2wav-gguf",
                        sizeBytes: 211612928L,
                        sha256: "419aeed1da6d65e37453b93e3f71637176ac3fc04900f59151b8dd0aa6ed3486",
                        role: "token2wav",
                        required: true)
                }),

            new Catalog(
                id: "gemma-4-26b-a4b",
                name: "Gemma 4 26B-A4B \u00b7 Q4_K_M (1x) / UD-Q8_K_XL (2x TP2)",
                file: "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf",
                source: "unsloth/gemma-4-26B-A4B-it-GGUF",
                size: Gemma26BCanonicalQ8Bytes,
                hash: "",
                tier: Tier1,
                arch: "gemma4",
                quant: "UD-Q8_K_XL (2x TP2) / local Q4_K_M (1x)",
                minB70Cards: 1,
                recommendedB70Cards: 2,
                maxB70Cards: 2,
                minVramGiB: 20,
                fullVramGiB: 36,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 2048,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: true,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Local Q4_K_M fits 1x B70; canonical pinned UD-Q8_K_XL (25.74 GiB, rev c099eb48) is qualified on 2x B70 TP2 (15.25 GiB/card, 29.21x warm 26K cache; ARCANE_HOST_CACHE_MB>=1024, 2048 recommended for 32K multi-turn).",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf",
                        "unsloth/gemma-4-26B-A4B-it-GGUF",
                        revision: Gemma26BCanonicalRevision,
                        sizeBytes: Gemma26BCanonicalQ8Bytes,
                        sha256: Gemma26BCanonicalQ8Sha256,
                        role: "main",
                        required: true,
                        knownLegacyRevisions: new[] {
                            new CatalogArtifactRevision(
                                Gemma26BLegacyQ8Revision,
                                Gemma26BLegacyQ8Bytes,
                                Gemma26BLegacyQ8Sha256,
                                "Earlier Gemma 4 26B-A4B UD-Q8_K_XL revision (1,984 bytes shorter than pinned rev " + Gemma26BCanonicalRevision + ").")
                        }),
                    new CatalogArtifact(
                        "mmproj-BF16.gguf",
                        "unsloth/gemma-4-26B-A4B-it-GGUF",
                        revision: Gemma26BCanonicalRevision,
                        sizeBytes: 1194828256L,
                        sha256: "41926ed5f1403cf5add23b0684992805ea6f97253096132e769e65646b8cef9d",
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "gemma-4-12b",
                name: "Gemma 4 12B \u00b7 Q4_K_M",
                file: "gemma-4-12b-Q4_K_M.gguf",
                source: "unsloth/gemma-4-12b-GGUF",
                size: 7516192768L,
                hash: "",
                tier: Tier1,
                arch: "gemma4",
                quant: "Q4_K_M",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 1,
                minVramGiB: 10,
                fullVramGiB: 10,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 1024,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: true,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Compact multimodal Gemma 4 12B for 1x B70 or high-VRAM single-GPU workstations.",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "gemma-4-12b-Q4_K_M.gguf",
                        "unsloth/gemma-4-12b-GGUF",
                        sizeBytes: 7516192768L,
                        role: "main",
                        required: true,
                        localAliases: new[] { "gemma-4-12b-it-Q4_K_M.gguf" }),
                    new CatalogArtifact(
                        "mmproj-BF16.gguf",
                        "unsloth/gemma-4-12b-GGUF",
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "ajax-9b",
                name: "Ajax-9B (PewDiePie) \u00b7 Q4_K_M + LoRA",
                file: "ajax-base-Q4_K_M.gguf",
                source: "pewdsiepie/Ajax-9B-GGUF",
                size: 5780098720L,
                hash: "0484bdb9ce47c5ffc3f2bdee86c1a7a6a91ae3b31a1563baf73d707160b63723",
                tier: Tier1,
                arch: "qwen35",
                quant: "Q4_K_M",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 1,
                minVramGiB: 8,
                fullVramGiB: 8,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 1024,
                recommendedKv: "f16",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: true,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.V212EngineRelease,
                hardwareNote: "Day-1 Ajax-9B (qwen35) with native GGUF --lora <path>[:scale] runtime low-rank adapter support (base 84.08 tok/s, LoRA :0.0 bit-exact 84.46 tok/s, LoRA :1.0 61.17 tok/s on 1x B70; requires v2.12+ and lossless --kv f16; mandatory ajax-adapter-f32.gguf).",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "ajax-base-Q4_K_M.gguf",
                        "pewdsiepie/Ajax-9B-GGUF",
                        revision: "9b5d7f1e836ebf8c3d1061264aedfb482ced73ed",
                        sizeBytes: 5780098720L,
                        sha256: "0484bdb9ce47c5ffc3f2bdee86c1a7a6a91ae3b31a1563baf73d707160b63723",
                        role: "main",
                        required: true),
                    new CatalogArtifact(
                        "mmproj-ajax-f16.gguf",
                        "pewdsiepie/Ajax-9B-GGUF",
                        revision: "9b5d7f1e836ebf8c3d1061264aedfb482ced73ed",
                        sizeBytes: 918165440L,
                        sha256: "c8cdf77cfff9640da21570a7cd9a520eba6385d38f4fd825a3b1a9c6dde16ec9",
                        role: "vision",
                        required: false),
                    new CatalogArtifact(
                        "ajax-adapter-f32.gguf",
                        "pewdsiepie/Ajax-9B-GGUF",
                        revision: "9b5d7f1e836ebf8c3d1061264aedfb482ced73ed",
                        sizeBytes: 346260896L,
                        sha256: "9829109f27c7cd01a9ab11e3e9a1a4d8ed1b000d776d373aad05aec43428184f",
                        role: "lora",
                        required: true)
                },
                supportsLora: true),

            new Catalog(
                id: "mistral-5-nano-nemochonk-95b",
                name: "Mistral 5 Nano (NemoChonk 95B) \u00b7 UD-Q4_K_XL",
                file: "Mistral-5-Nano-NemoChonk-95B-UD-Q4_K_XL.gguf",
                source: "unsloth/Mistral-5-Nano-NemoChonk-95B-GGUF",
                size: 55834574848L,
                hash: "",
                tier: Tier2,
                arch: "nemochonk",
                quant: "UD-Q4_K_XL",
                minB70Cards: 1,
                recommendedB70Cards: 2,
                maxB70Cards: 4,
                minVramGiB: 28,
                fullVramGiB: 60,
                minHostRamGiB: 48,
                recommendedHostCacheMiB: 0,
                recommendedKv: "f16",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Mistral 5 Nano (NemoChonk 95B): runs on 1x B70 + >=48 GiB host RAM (hybrid offload) or 100% VRAM-resident on 2x-4x B70 EP2/EP4 (with optional MTP k=3). Requires --kv f16; host-prefix cache is disabled on the current native engine.",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "Mistral-5-Nano-NemoChonk-95B-UD-Q4_K_XL-00001-of-00002.gguf",
                        "unsloth/Mistral-5-Nano-NemoChonk-95B-GGUF",
                        hfSubdir: "UD-Q4_K_XL",
                        sizeBytes: 30064771072L,
                        role: "main",
                        required: true,
                        localAliases: new[] { "Mistral-5-Nano-NemoChonk-95B-UD-Q4_K_XL.gguf" }),
                    new CatalogArtifact(
                        "Mistral-5-Nano-NemoChonk-95B-UD-Q4_K_XL-00002-of-00002.gguf",
                        "unsloth/Mistral-5-Nano-NemoChonk-95B-GGUF",
                        hfSubdir: "UD-Q4_K_XL",
                        sizeBytes: 25769803776L,
                        role: "shard",
                        required: true)
                }),

            new Catalog(
                id: "deepseek-v4.1-flash-1214",
                name: "DeepSeek V4.1 Flash 1214 (748B) \u00b7 1-6x B70",
                file: "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS.gguf",
                source: "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                size: 300475475709L,
                hash: "",
                tier: Tier2,
                arch: "deepseek41",
                quant: "UD-IQ2_XXS / UD-Q4_K_XL",
                minB70Cards: 1,
                recommendedB70Cards: 6,
                maxB70Cards: 6,
                minVramGiB: 28,
                fullVramGiB: 180,
                minHostRamGiB: 192,
                recommendedHostCacheMiB: 2048,
                recommendedKv: "f16",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "748B MLA+MoE flagship scaling across 1x-6x Arc Pro B70 (requires >=220 GiB combined VRAM + host RAM; verified 6x B70 EP6 receipt a5c5f936).",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00001-of-00006.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        hfSubdir: "UD-IQ2_XXS",
                        sizeBytes: 5782365L,
                        sha256: "a8c9b1b8f47f2fbc3075988a8018fc18a65bb927c86aad9315143db7c36544d0",
                        role: "main",
                        required: true,
                        localAliases: new[] { "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS.gguf" }),
                    new CatalogArtifact(
                        "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00002-of-00006.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        hfSubdir: "UD-IQ2_XXS",
                        sizeBytes: 49955898528L,
                        sha256: "65de4f0f898ee8068f0817e8114f999dea63f4e06d51438632f0251a0f5627b0",
                        role: "shard",
                        required: true),
                    new CatalogArtifact(
                        "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00003-of-00006.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        hfSubdir: "UD-IQ2_XXS",
                        sizeBytes: 49950677152L,
                        sha256: "bc677326ac1815424a424648bba16b00c9af13b1282c3ba9f45067f1265dd993",
                        role: "shard",
                        required: true),
                    new CatalogArtifact(
                        "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00004-of-00006.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        hfSubdir: "UD-IQ2_XXS",
                        sizeBytes: 48971472032L,
                        sha256: "0ecbbb359fd4a513054055601ecd1b10b45d4fd8919960495f9aadeb7aafedb0",
                        role: "shard",
                        required: true),
                    new CatalogArtifact(
                        "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00005-of-00006.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        hfSubdir: "UD-IQ2_XXS",
                        sizeBytes: 16419623840L,
                        sha256: "0ad37bcc349a6b025b689431a88cf6c90e60b2e7aa1649ba186225444c588773",
                        role: "shard",
                        required: true),
                    new CatalogArtifact(
                        "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00006-of-00006.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        hfSubdir: "UD-IQ2_XXS",
                        sizeBytes: 135172021792L,
                        sha256: "f3bc6fdadc2a644899973fe3360753b521cf709faf2cf3b3d6ab8aea2efdc78e",
                        role: "engram",
                        required: true),
                    new CatalogArtifact(
                        "dspark-DeepSeek-V4.1-Flash-1214-Q8_0.gguf",
                        "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                        revision: "d84dcdef7b153330554f89c54070152486b12b8f",
                        sizeBytes: 7976914912L,
                        sha256: "adb95a4eaf057dfbf5b7431e6479e56eaa83ca83af2587675de6d2f0d974c887",
                        role: "drafter",
                        required: false)
                }),

            new Catalog(
                id: "gemma-4-26b-a4b-ud-q4_k_m",
                name: "Gemma 4 26B-A4B \u00b7 UD-Q4_K_M (1x B70)",
                file: Gemma26BPublisherQ4.FileName,
                source: Gemma26BPublisherQ4.HfRepo,
                size: Gemma26BPublisherQ4.SizeBytes,
                hash: Gemma26BPublisherQ4.Sha256,
                tier: Tier1,
                arch: "gemma4",
                quant: "UD-Q4_K_M",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 2,
                minVramGiB: 18,
                fullVramGiB: 18,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 2048,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: true,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Standalone publisher-verified UD-Q4_K_M (16,947,541,728 B, rev c099eb48, SHA-256 f2c28b3d...) for 1x B70; distinct from canonical 2x B70 TP2 UD-Q8_K_XL (gemma-4-26b-a4b).",
                bundleFiles: new[] {
                    Gemma26BPublisherQ4,
                    new CatalogArtifact(
                        "mmproj-BF16.gguf",
                        "unsloth/gemma-4-26B-A4B-it-GGUF",
                        revision: Gemma26BCanonicalRevision,
                        sizeBytes: 1194828256L,
                        sha256: "41926ed5f1403cf5add23b0684992805ea6f97253096132e769e65646b8cef9d",
                        role: "vision",
                        required: false)
                }),

            new Catalog(
                id: "skycua-27b",
                name: "SkyCUA-27B \u00b7 UD-Q4_K_M + LoRA (Silicon: N/A)",
                file: "SkyCUA-27B-UD-Q4_K_M.gguf",
                source: "local/SkyCUA-27B-GGUF",
                size: 0L,
                hash: "",
                tier: Tier1,
                arch: "qwen35",
                quant: "UD-Q4_K_M",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 2,
                minVramGiB: 20,
                fullVramGiB: 20,
                minHostRamGiB: 16,
                recommendedHostCacheMiB: 4096,
                recommendedKv: "f16",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: true,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.V212EngineRelease,
                hardwareNote: "Silicon: N/A (not yet receipt-verified on B70). Computer-use Qwen3.8-27B LoRA (alpha=128/r=64): never double-scale with :2.0 (use default :1.0), and never pass --lora onto a pre-merged SkyCUA-27B-UD-* GGUF. Requires v2.12+ and lossless --kv f16.",
                bundleFiles: new[] {
                    new CatalogArtifact(
                        "SkyCUA-27B-UD-Q4_K_M.gguf",
                        "local/SkyCUA-27B-GGUF",
                        sizeBytes: 0L,
                        role: "main",
                        required: true),
                    new CatalogArtifact(
                        "SkyCUA-27B-LoRA-F16.gguf",
                        "local/SkyCUA-27B-GGUF",
                        sizeBytes: 0L,
                        role: "lora",
                        required: false)
                },
                supportsLora: true),

            new Catalog(
                id: "qwen3-0.6b-compact",
                name: "Qwen3 0.6B \u00b7 Q4_K_M (Compact / Test)",
                file: "Qwen3-0.6B-Q4_K_M.gguf",
                source: "unsloth/Qwen3-0.6B-GGUF/resolve/50968a4468ef4233ed78cd7c3de230dd1d61a56b",
                size: 396705472L,
                hash: "ac2d97712095a558e31573f62f466a3f9d93990898b0ec79d7c974c1780d524a",
                tier: TierCompact,
                arch: "qwen3",
                quant: "Q4_K_M",
                minB70Cards: 0,
                recommendedB70Cards: 0,
                maxB70Cards: 1,
                minVramGiB: 1,
                fullVramGiB: 1,
                minHostRamGiB: 4,
                recommendedHostCacheMiB: 256,
                recommendedKv: "q8_0",
                recommendedContext: 8192,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "SHA-256 verified compact model for Intel Xe-LPG iGPUs and offline smoke validation.")
        };

        internal static Catalog FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            return Choices.FirstOrDefault(c => string.Equals(c.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        // Selects the verified compact first-run starter by stable ID/capability rather than array index (#12).
        internal static Catalog FindCompactStarter(IEnumerable<Catalog> choices = null)
        {
            var list = (choices ?? Choices).Where(c => c != null).ToArray();
            var byId = list.FirstOrDefault(c =>
                string.Equals(c.Id, CompactStarterId, StringComparison.OrdinalIgnoreCase) &&
                c.Tier == TierCompact &&
                c.CanDirectDownload);
            if (byId != null) return byId;
            return list
                .Where(c => c.Tier == TierCompact && c.CanDirectDownload)
                .OrderBy(c => c.Size > 0 ? c.Size : long.MaxValue)
                .ThenBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        internal static string DescribeLibraryAction(
            Catalog option,
            bool hasLocalMatch,
            bool isRecommendedStart,
            out bool downloadEnabled,
            out string subtitleSuffix)
        {
            if (hasLocalMatch) {
                downloadEnabled = false;
                subtitleSuffix = "";
                return "Found locally";
            }
            if (option != null && option.CanDirectDownload) {
                downloadEnabled = true;
                subtitleSuffix = "";
                return isRecommendedStart ? "Download and open" : "Download";
            }
            downloadEnabled = false;
            subtitleSuffix = "  \u00b7  Use verified bundle, local GGUF, or server";
            return (option != null && option.HasBundleMetadata) ? "Use bundle / local" : "Local / Server only";
        }

        internal const int SkyCuaLoraAlpha = 128;
        internal const int SkyCuaLoraRank = 64;

        // Guard against double-applying SkyCUA-27B-LoRA-F16.gguf onto a pre-merged SkyCUA-27B-UD-* GGUF.
        internal static bool IsPreMergedSkyCuaModel(string pathOrFileName)
        {
            if (string.IsNullOrWhiteSpace(pathOrFileName)) return false;
            string name = Path.GetFileName(pathOrFileName).ToLowerInvariant();
            return name.Contains("skycua") && name.Contains("-ud-") && !name.Contains("-lora");
        }

        // Guard against double-scaling SkyCUA LoRA (alpha=128/r=64 already encoded as ratio 2.0).
        internal static string CheckSkyCuaLoraScaleGuard(string adapterPathOrSpec)
        {
            if (string.IsNullOrWhiteSpace(adapterPathOrSpec)) return null;
            LoraAdapterSpec spec;
            try { spec = LoraAdapterSpec.Parse(adapterPathOrSpec); }
            catch { return null; }
            string name = Path.GetFileName(spec.Path).ToLowerInvariant();
            float ratio = (float)SkyCuaLoraAlpha / SkyCuaLoraRank;
            if (name.Contains("skycua") && spec.HasExplicitScale && Math.Abs(spec.Scale - ratio) < 1e-4f) {
                return "Double-scale guard: '" + Path.GetFileName(spec.Path) +
                    "' already encodes alpha=128/r=64 (ratio 2.0); refusing explicit :2.0 scale to avoid double-scaling (use :1.0 or omit scale).";
            }
            return null;
        }

        internal static Catalog[] Flagships => Choices.Where(c => c.IsFlagship).ToArray();

        internal Dictionary<string, string> RecommendedServerEnv(
            int? requestedHostCacheMiB = null,
            int? requestedInkSnapMaxMiB = null)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            bool hostCacheSupported = !string.Equals(Arch, "nemochonk", StringComparison.OrdinalIgnoreCase);
            if (hostCacheSupported) {
                int hostCache = Math.Max(RecommendedHostCacheMiB, requestedHostCacheMiB ?? RecommendedHostCacheMiB);
                if (hostCache > 0)
                    ArcaneEnvironmentCompat.SetWithLegacyAlias(
                        env,
                        ArcaneEnvironmentCompat.HostCacheMbCanonical,
                        hostCache.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            int inkSnap = Math.Max(RecommendedInkSnapMaxMiB, requestedInkSnapMaxMiB ?? RecommendedInkSnapMaxMiB);
            if (inkSnap > 0)
                env[ArcaneEnvironmentCompat.InkSnapMaxMb] = inkSnap.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return env;
        }

        internal CatalogHardwareFit CheckHardwareFit(
            int b70Cards,
            double totalVramGiB,
            double hostRamGiB,
            int? requestedHostCacheMiB = null,
            int? requestedInkSnapMaxMiB = null)
        {
            bool isNemochonk = string.Equals(Arch, "nemochonk", StringComparison.OrdinalIgnoreCase);
            int effectiveCache = isNemochonk
                ? 0
                : Math.Max(RecommendedHostCacheMiB, requestedHostCacheMiB ?? RecommendedHostCacheMiB);
            int effectiveInkSnap = Math.Max(RecommendedInkSnapMaxMiB, requestedInkSnapMaxMiB ?? RecommendedInkSnapMaxMiB);
            var warns = new List<string>();
            if (isNemochonk && requestedHostCacheMiB.HasValue && requestedHostCacheMiB.Value > 0) {
                warns.Add(Name + " does not support host-prefix cache on the current native engine; leaving ARCANE_HOST_CACHE_MB disabled (0 MiB).");
            } else if (!isNemochonk && requestedHostCacheMiB.HasValue && requestedHostCacheMiB.Value < RecommendedHostCacheMiB) {
                warns.Add(Name + " requires ARCANE_HOST_CACHE_MB>=" + RecommendedHostCacheMiB +
                    " (requested " + requestedHostCacheMiB.Value + " MiB); raising to " + effectiveCache + " MiB.");
            }
            if (RecommendedInkSnapMaxMiB > 0 && requestedInkSnapMaxMiB.HasValue && requestedInkSnapMaxMiB.Value < RecommendedInkSnapMaxMiB) {
                warns.Add(Name + " requires INK_SNAP_MAX_MB>=" + RecommendedInkSnapMaxMiB +
                    " (requested " + requestedInkSnapMaxMiB.Value + " MiB); raising to " + effectiveInkSnap + " MiB.");
            }
            string cacheWarn = warns.Count > 0 ? string.Join(" ", warns) : null;

            if (totalVramGiB < MinVramGiB) {
                return new CatalogHardwareFit {
                    Fits = false,
                    Mode = "insufficient",
                    EffectiveHostCacheMiB = effectiveCache,
                    EffectiveInkSnapMaxMiB = effectiveInkSnap,
                    RecommendedQuant = Quant,
                    Warning = Name + " requires at least " + MinVramGiB + " GiB VRAM (found " +
                        totalVramGiB.ToString("0.0") + " GiB)."
                };
            }

            if (Id == "mistral-5-nano-nemochonk-95b") {
                if (totalVramGiB >= FullVramGiB) {
                    return new CatalogHardwareFit {
                        Fits = true,
                        Mode = "vram",
                        EffectiveHostCacheMiB = effectiveCache,
                        EffectiveInkSnapMaxMiB = effectiveInkSnap,
                        RecommendedQuant = "UD-Q4_K_XL",
                        Warning = cacheWarn
                    };
                }
                if (hostRamGiB >= MinHostRamGiB) {
                    return new CatalogHardwareFit {
                        Fits = true,
                        Mode = "hybrid_host_offload",
                        EffectiveHostCacheMiB = effectiveCache,
                        EffectiveInkSnapMaxMiB = effectiveInkSnap,
                        RecommendedQuant = "UD-Q4_K_XL",
                        Warning = cacheWarn ?? "Running Mistral 5 Nano (NemoChonk 95B) in 1x B70 + >=48 GiB host-RAM hybrid offload mode."
                    };
                }
                return new CatalogHardwareFit {
                    Fits = false,
                    Mode = "insufficient",
                    EffectiveHostCacheMiB = effectiveCache,
                    EffectiveInkSnapMaxMiB = effectiveInkSnap,
                    RecommendedQuant = "UD-Q4_K_XL",
                    Warning = "Mistral 5 Nano (NemoChonk 95B) requires either >=60 GiB VRAM (2x-4x B70) or 1x B70 + >=48 GiB host RAM."
                };
            }

            if (Id == "deepseek-v4.1-flash-1214") {
                double combined = totalVramGiB + hostRamGiB;
                if (combined < 220.0) {
                    return new CatalogHardwareFit {
                        Fits = false,
                        Mode = "insufficient",
                        EffectiveHostCacheMiB = effectiveCache,
                        EffectiveInkSnapMaxMiB = effectiveInkSnap,
                        RecommendedQuant = Quant,
                        Warning = "DeepSeek V4.1 Flash 1214 (748B) requires >=220 GiB combined VRAM + host RAM across 1-6x B70."
                    };
                }
                bool fullVram = b70Cards >= 6 && totalVramGiB >= FullVramGiB;
                return new CatalogHardwareFit {
                    Fits = true,
                    Mode = fullVram ? "vram" : "hybrid_host_offload",
                    EffectiveHostCacheMiB = effectiveCache,
                    EffectiveInkSnapMaxMiB = effectiveInkSnap,
                    RecommendedQuant = fullVram ? "UD-IQ2_XXS (6x B70)" : "UD-IQ2_XXS (host offload)",
                    Warning = cacheWarn
                };
            }

            if (Id == "gemma-4-26b-a4b") {
                bool tp2 = b70Cards >= 2 && totalVramGiB >= FullVramGiB;
                return new CatalogHardwareFit {
                    Fits = true,
                    Mode = "vram",
                    EffectiveHostCacheMiB = effectiveCache,
                    EffectiveInkSnapMaxMiB = effectiveInkSnap,
                    RecommendedQuant = tp2 ? "UD-Q8_K_XL (2x TP2)" : "Q4_K_M (1x B70)",
                    Warning = cacheWarn
                };
            }

            // Allow 0.5 GiB BIOS/iGPU reserve tolerance so 16 GB DIMMs reporting 15.5-15.9 GiB are not falsely rejected.
            if (hostRamGiB + 0.5 < MinHostRamGiB) {
                return new CatalogHardwareFit {
                    Fits = false,
                    Mode = "insufficient",
                    EffectiveHostCacheMiB = effectiveCache,
                    EffectiveInkSnapMaxMiB = effectiveInkSnap,
                    RecommendedQuant = Quant,
                    Warning = Name + " requires at least " + MinHostRamGiB + " GiB host RAM."
                };
            }

            return new CatalogHardwareFit {
                Fits = true,
                Mode = "vram",
                EffectiveHostCacheMiB = effectiveCache,
                EffectiveInkSnapMaxMiB = effectiveInkSnap,
                RecommendedQuant = Quant,
                Warning = cacheWarn
            };
        }

        internal async Task<string> Fetch(string directory, IProgress<int> progress, CancellationToken token)
        {
            if (!HasVerifiedHash)
                throw new InvalidOperationException(
                    "Direct single-file download requires a pinned SHA-256 digest. Load " + Name +
                    " from a verified Arcane release bundle or connect to a 1x-6x B70 Arcane server.");
            var extraRequired = BundleFiles?
                .Where(f => f.Required && !string.Equals(f.Role, "main", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.FileName)
                .ToArray();
            if (extraRequired != null && extraRequired.Length > 0)
                throw new InvalidOperationException(
                    Name + " requires companion artifact(s) (" + string.Join(", ", extraRequired) +
                    "); use multi-file bundle download (ModelBundleFetcher.FetchBundleAsync) instead of single-file Fetch.");
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Directory.CreateDirectory(directory);
            if (new DriveInfo(Path.GetPathRoot(directory)).AvailableFreeSpace < Size)
                throw new IOException("Not enough space for this model.");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var client = new HttpClient()) {
                timeout.CancelAfter(TimeSpan.FromMinutes(30));
                var mainArtifact = BundleFiles?.FirstOrDefault(f => string.Equals(f.Role, "main", StringComparison.OrdinalIgnoreCase));
                var url = (mainArtifact != null && Source.IndexOf("/resolve/", StringComparison.OrdinalIgnoreCase) < 0 && !string.IsNullOrEmpty(mainArtifact.HfRepo))
                    ? mainArtifact.ResolveDownloadUrl()
                    : "https://huggingface.co/" + Source + "/" + FileName;
                using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)) {
                    response.EnsureSuccessStatusCode();
                    if (response.RequestMessage.RequestUri.Scheme != "https")
                        throw new IOException("The model host redirected to an insecure connection.");
                    using (var stream = await response.Content.ReadAsStreamAsync())
                    using (timeout.Token.Register(stream.Dispose))
                        return await Store(stream, directory, progress, timeout.Token);
                }
            }
        }

        internal async Task<string> Store(Stream source, string directory, IProgress<int> progress, CancellationToken token)
        {
            if (!HasVerifiedHash)
                throw new InvalidDataException("Cannot verify download without a pinned SHA-256 digest.");
            var path = Path.Combine(directory, FileName);
            var temp = Path.Combine(directory, Guid.NewGuid() + ".part");
            try {
                long total = 0;
                int last = -1;
                using (var sha = SHA256.Create())
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true)) {
                    var buffer = new byte[131072];
                    int n;
                    while ((n = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0) {
                        total += n;
                        if (total > Size) throw new InvalidDataException("Download larger than expected.");
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        await output.WriteAsync(buffer, 0, n, token).ConfigureAwait(false);
                        int percent = (int)(100 * total / Size);
                        if (percent != last) progress?.Report(last = percent);
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    if (total != Size || !Hash.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Model verification failed. The download was discarded.");
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp, path); // Same directory. Never replace an existing model.
                return path;
            } finally { File.Delete(temp); }
        }
    }
}
