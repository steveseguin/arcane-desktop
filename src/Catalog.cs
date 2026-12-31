using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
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

        internal readonly string Id, Name, FileName, Hash, Source;
        internal readonly long Size;
        internal readonly string Tier, Arch, Quant, RecommendedKv, MinEngineRelease, HardwareNote;
        internal readonly int MinB70Cards, RecommendedB70Cards, MaxB70Cards;
        internal readonly int MinVramGiB, FullVramGiB, MinHostRamGiB, RecommendedHostCacheMiB, RecommendedInkSnapMaxMiB, RecommendedContext;
        internal readonly bool SupportsDFlash, SupportsOmni, SupportsVision, SupportsTools, SupportsThinking;

        internal bool HasVerifiedHash => !string.IsNullOrEmpty(Hash) && Hash.Length == 64;
        internal bool IsFlagship => Tier == Tier1 || Tier == Tier2;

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
            int recommendedInkSnapMaxMiB = 0)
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
            MinEngineRelease = minEngineRelease ?? ArcaneReleaseVersion.RecommendedEngineRelease;
            HardwareNote = hardwareNote ?? "";
        }

        // Hardware-verified Tier-1 & Tier-2 flagships for arcane-v2.11-universal (1x-6x Arc Pro B70),
        // plus one SHA-256 verified compact starter for Xe-LPG & offline smoke tests.
        internal static readonly Catalog[] Choices = {
            new Catalog(
                id: "qwen4-35b-a3b",
                name: "Qwen4 35B-A3B · XeBit4 / UD-Q4_K_XL + DBlaze-V4",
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
                hardwareNote: "1x B70 flagship coding agent: 472.5 t/s decode with DBlaze-V4 DFlash-2 and 8.97x warm 24K prefix cache (B70_HOST_CACHE_MB=1024)."),

            new Catalog(
                id: "qwen3.8-27b",
                name: "Qwen 3.8 27B · Q4_K_M",
                file: "Qwen3.8-27B-Q4_K_M.gguf",
                source: "Qwen/Qwen3.8-27B-GGUF",
                size: 19327352832L,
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
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Dense 64-layer 27B on 1x B70; 24K q8_0 KV is 3,151.1 MiB so B70_HOST_CACHE_MB>=4096 is required for warm prefix cache."),

            new Catalog(
                id: "inkling-2-mini",
                name: "Inkling 2 Mini · UD-IQ4_XS + DFlash-2",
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
                hardwareNote: "1x-6x B70 reasoning & tool flagship with DFlash-2 speculative decoding; requires INK_SNAP_MAX_MB>=1536 (24K snapshot ~981-1,000 MiB) and B70_HOST_CACHE_MB>=1024.",
                recommendedInkSnapMaxMiB: 1536),

            new Catalog(
                id: "muse-glimmer-1.5-30b",
                name: "Muse Glimmer 1.5 30B · INT4 / UD-Q4_K_XL + DFlash-2",
                file: "Muse-Glimmer-1.5-30B-UD-Q4_K_XL.gguf",
                source: "steveseguin/arcane-v2.11-flagships",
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
                hardwareNote: "1x B70 ATEM tool-calling and reasoning flagship with DFlash-2 drafting; set B70_HOST_CACHE_MB>=1024 (2048 recommended for 32K multi-turn)."),

            new Catalog(
                id: "minicpm-o-5.5-omni",
                name: "MiniCPM-o 5.5 Live Omni · Q4_K_M + mmproj + voice",
                file: "MiniCPM-o-5.5-Q4_K_M.gguf",
                source: "openbmb/MiniCPM-o-5.5-gguf",
                size: 7516192768L,
                hash: "",
                tier: Tier1,
                arch: "minicpm5",
                quant: "Q4_K_M + mmproj + voice",
                minB70Cards: 1,
                recommendedB70Cards: 1,
                maxB70Cards: 1,
                minVramGiB: 10,
                fullVramGiB: 10,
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
                hardwareNote: "Native --omni live duplex voice + camera/screen streaming over /v1/realtime; requires --kv f16."),

            new Catalog(
                id: "gemma-4-26b-a4b",
                name: "Gemma 4 26B-A4B · Q4_K_M (1x) / UD-Q8_K_XL (2x TP2)",
                file: "gemma-4-26b-a4b-Q4_K_M.gguf",
                source: "unsloth/gemma-4-26b-a4b-GGUF",
                size: 17179869184L,
                hash: "",
                tier: Tier1,
                arch: "gemma4",
                quant: "Q4_K_M (1x) / UD-Q8_K_XL (2x TP2)",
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
                hardwareNote: "Q4_K_M fits 1x B70; UD-Q8_K_XL runs on 2x B70 TP2 (15.25 GiB/card, 29.21x warm 26K cache; B70_HOST_CACHE_MB>=1024, 2048 recommended for 32K multi-turn)."),

            new Catalog(
                id: "gemma-4-12b",
                name: "Gemma 4 12B · Q4_K_M",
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
                hardwareNote: "Compact multimodal Gemma 4 12B for 1x B70 or high-VRAM single-GPU workstations."),

            new Catalog(
                id: "mistral-5-nano-nemochonk-95b",
                name: "Mistral 5 Nano (NemoChonk 95B) · UD-Q4_K_XL",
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
                recommendedHostCacheMiB: 2048,
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "Mistral 5 Nano (NemoChonk 95B): runs on 1x B70 + >=48 GiB host RAM (hybrid offload) or fully in VRAM on 2x-4x B70."),

            new Catalog(
                id: "deepseek-v4.1-flash-1214",
                name: "DeepSeek V4.1 Flash 1214 (748B) · 1-6x B70",
                file: "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS.gguf",
                source: "unsloth/DeepSeek-V4.1-Flash-1214-GGUF",
                size: 214748364800L,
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
                recommendedKv: "q8_0",
                recommendedContext: 32768,
                supportsDFlash: false,
                supportsOmni: false,
                supportsVision: false,
                supportsTools: true,
                supportsThinking: true,
                minEngineRelease: ArcaneReleaseVersion.RecommendedEngineRelease,
                hardwareNote: "748B MLA+MoE flagship scaling across 1x-6x Arc Pro B70 (requires >=220 GiB combined VRAM + host RAM)."),

            new Catalog(
                id: "qwen3-0.6b-compact",
                name: "Qwen3 0.6B · Q4_K_M (Compact / Test)",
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

        internal static Catalog[] Flagships => Choices.Where(c => c.IsFlagship).ToArray();

        internal Dictionary<string, string> RecommendedServerEnv(
            int? requestedHostCacheMiB = null,
            int? requestedInkSnapMaxMiB = null)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            int hostCache = Math.Max(RecommendedHostCacheMiB, requestedHostCacheMiB ?? RecommendedHostCacheMiB);
            if (hostCache > 0)
                env["B70_HOST_CACHE_MB"] = hostCache.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int inkSnap = Math.Max(RecommendedInkSnapMaxMiB, requestedInkSnapMaxMiB ?? RecommendedInkSnapMaxMiB);
            if (inkSnap > 0)
                env["INK_SNAP_MAX_MB"] = inkSnap.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return env;
        }

        internal CatalogHardwareFit CheckHardwareFit(
            int b70Cards,
            double totalVramGiB,
            double hostRamGiB,
            int? requestedHostCacheMiB = null,
            int? requestedInkSnapMaxMiB = null)
        {
            int effectiveCache = Math.Max(RecommendedHostCacheMiB, requestedHostCacheMiB ?? RecommendedHostCacheMiB);
            int effectiveInkSnap = Math.Max(RecommendedInkSnapMaxMiB, requestedInkSnapMaxMiB ?? RecommendedInkSnapMaxMiB);
            var warns = new List<string>();
            if (requestedHostCacheMiB.HasValue && requestedHostCacheMiB.Value < RecommendedHostCacheMiB) {
                warns.Add(Name + " requires B70_HOST_CACHE_MB>=" + RecommendedHostCacheMiB +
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

            if (hostRamGiB < MinHostRamGiB) {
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
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Directory.CreateDirectory(directory);
            if (new DriveInfo(Path.GetPathRoot(directory)).AvailableFreeSpace < Size)
                throw new IOException("Not enough space for this model.");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var client = new HttpClient()) {
                timeout.CancelAfter(TimeSpan.FromMinutes(30));
                var url = "https://huggingface.co/" + Source + "/" + FileName;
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
