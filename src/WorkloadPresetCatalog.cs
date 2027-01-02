using System;
using System.Collections.Generic;
using System.Linq;

namespace ArcaneDesktop
{
    internal sealed class WorkloadModelChoice
    {
        internal string ModelId { get; set; } = "";
        internal string DesktopCatalogId { get; set; }
        internal string DisplayName { get; set; } = "";
        internal string Arch { get; set; } = "";
        internal string Quant { get; set; } = "";
        internal double? VerifiedModelGb { get; set; }
        internal double? HostMappedPleMiB { get; set; }
        internal bool SupportsVision { get; set; }
        internal bool SupportsOmni { get; set; }
        internal bool SupportsTools { get; set; }
        internal bool SupportsLora { get; set; }
        internal string PlainEnglishNote { get; set; } = "";
    }

    internal sealed class WorkloadFitBadge
    {
        internal string PresetId { get; set; } = "";
        internal string ModelId { get; set; } = "";
        internal string Status { get; set; } = "not_evaluated"; // "ok" | "warn" | "no_fit" | "not_evaluated"
        internal string BadgeLabel { get; set; } = "Not checked yet";
        internal string PlainEnglishReason { get; set; } = "";
        internal FitCheckResult FitResult { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                preset_id = PresetId,
                model_id = ModelId,
                status = Status,
                badge_label = BadgeLabel,
                plain_english_reason = PlainEnglishReason,
                fit = FitResult?.Fit,
                source = FitResult?.Source,
                gpu_vram_mb = FitResult?.GpuVramMb,
                required_vram_mb = FitResult?.RequiredVramMb,
                required_commit_mb = FitResult?.RequiredCommitMb
            };
        }
    }

    internal sealed class WorkloadPreset
    {
        internal string Id { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string ShortLabel { get; set; } = "";
        internal string Summary { get; set; } = "";
        internal string BestFor { get; set; } = "";
        internal string PlainEnglishConnectionHint { get; set; } = "";
        internal WorkloadModelChoice PrimaryModel { get; set; }
        internal WorkloadModelChoice[] AlternativeModels { get; set; } = Array.Empty<WorkloadModelChoice>();
        internal string KvCacheDtype { get; set; } = "f16";
        internal bool LosslessKv { get; set; } = true;
        internal int RecommendedContext { get; set; } = 8192;
        internal int RecommendedSlots { get; set; } = 1;
        internal bool UsesBuiltInChatOnly { get; set; }
        internal string[] ConnectAppTargets { get; set; } = Array.Empty<string>();
        internal bool RecommendedVdoNinjaMcpOptIn { get; set; } = false;

        internal string[] AllModelIds =>
            new[] { PrimaryModel }
                .Concat(AlternativeModels ?? Array.Empty<WorkloadModelChoice>())
                .Where(m => m != null && !string.IsNullOrEmpty(m.ModelId))
                .Select(m => m.ModelId)
                .ToArray();

        internal FitCheckRequest BuildFitCheckRequest(
            WorkloadModelChoice modelChoice = null,
            double? gpuVramMb = null,
            double? commitLimitMb = null,
            double? commitAvailMb = null,
            double? physTotalMb = null,
            bool? pagefileSystemManaged = null,
            double hpcBudgetMb = FitCheckerService.DefaultHpcBudgetMb)
        {
            var chosen = modelChoice ?? PrimaryModel;
            if (chosen == null) throw new InvalidOperationException("Preset '" + Id + "' has no model configured.");

            double? modelGb = chosen.VerifiedModelGb;
            if (!modelGb.HasValue && !string.IsNullOrEmpty(chosen.DesktopCatalogId)) {
                var cat = Catalog.FindById(chosen.DesktopCatalogId);
                if (cat != null && cat.RequiredBundleBytes > 0)
                    modelGb = Math.Round(cat.RequiredBundleBytes / (1024.0 * 1024.0 * 1024.0), 3);
            }

            return new FitCheckRequest {
                Model = chosen.ModelId,
                ModelGb = modelGb,
                HostMappedPleMiB = chosen.HostMappedPleMiB,
                HpcBudgetMb = hpcBudgetMb,
                Slots = RecommendedSlots,
                Ctx = RecommendedContext,
                Kv = KvCacheDtype,
                Mode = LosslessKv ? "lossless" : "balanced",
                GpuVramMb = gpuVramMb,
                CommitLimitMb = commitLimitMb,
                CommitAvailMb = commitAvailMb,
                PhysTotalMb = physTotalMb,
                PagefileSystemManaged = pagefileSystemManaged
            };
        }

        internal WorkloadFitBadge EvaluateFit(
            IFitCheckerService fitChecker,
            WorkloadModelChoice modelChoice = null,
            double? gpuVramMb = null,
            double? commitLimitMb = null,
            double? commitAvailMb = null,
            double? physTotalMb = null,
            bool? pagefileSystemManaged = null,
            WindowsMemoryCommitSnapshot commitOverride = null)
        {
            var chosen = modelChoice ?? PrimaryModel;
            if (fitChecker == null || chosen == null) {
                return new WorkloadFitBadge {
                    PresetId = Id,
                    ModelId = chosen?.ModelId ?? "",
                    Status = "not_evaluated",
                    BadgeLabel = "Not checked yet",
                    PlainEnglishReason = "Run a quick hardware check to see how smoothly this preset fits your PC."
                };
            }
            var req = BuildFitCheckRequest(
                chosen, gpuVramMb, commitLimitMb, commitAvailMb, physTotalMb, pagefileSystemManaged);
            var fit = fitChecker.EvaluateLocal(req, commitOverride);
            return WorkloadPresetCatalog.BuildFitBadge(Id, chosen.ModelId, fit);
        }

        internal ConnectAppExport[] BuildConnectExports(
            IConnectExporterService exporterService,
            int port = 8001,
            string host = "127.0.0.1",
            string scheme = "http",
            bool authRequired = false,
            bool? includeVdoNinjaMcp = null,
            bool honorThinkFalse = false,
            string obsLanHost = null)
        {
            if (exporterService == null) throw new ArgumentNullException(nameof(exporterService));
            if (ConnectAppTargets == null || ConnectAppTargets.Length == 0)
                return Array.Empty<ConnectAppExport>();

            var target = new ConnectTarget {
                Host = host,
                Port = port,
                Scheme = scheme,
                ModelId = PrimaryModel?.ModelId ?? "ajax-9b",
                ContextLength = RecommendedContext,
                ObsLanHost = obsLanHost,
                IncludeVdoNinjaMcp = includeVdoNinjaMcp ?? RecommendedVdoNinjaMcpOptIn,
                AuthRequired = authRequired,
                HonorThinkFalse = honorThinkFalse
            };
            var bundle = exporterService.ExportAll(target, includeVdoNinjaMcp ?? RecommendedVdoNinjaMcpOptIn, honorThinkFalse);
            return ConnectAppTargets
                .Select(app => bundle.GetApp(app))
                .Where(e => e != null)
                .ToArray();
        }

        internal object ToPublicJsonObject(WorkloadFitBadge fitBadge = null)
        {
            return new {
                id = Id,
                display_name = DisplayName,
                short_label = ShortLabel,
                summary = Summary,
                best_for = BestFor,
                connection_hint = PlainEnglishConnectionHint,
                primary_model = PrimaryModel == null ? null : new {
                    model_id = PrimaryModel.ModelId,
                    desktop_catalog_id = PrimaryModel.DesktopCatalogId,
                    display_name = PrimaryModel.DisplayName,
                    arch = PrimaryModel.Arch,
                    quant = PrimaryModel.Quant,
                    verified_model_gb = PrimaryModel.VerifiedModelGb,
                    host_mapped_ple_mib = PrimaryModel.HostMappedPleMiB,
                    supports_vision = PrimaryModel.SupportsVision,
                    supports_omni = PrimaryModel.SupportsOmni,
                    supports_tools = PrimaryModel.SupportsTools,
                    supports_lora = PrimaryModel.SupportsLora,
                    note = PrimaryModel.PlainEnglishNote
                },
                alternative_models = (AlternativeModels ?? Array.Empty<WorkloadModelChoice>()).Select(m => new {
                    model_id = m.ModelId,
                    desktop_catalog_id = m.DesktopCatalogId,
                    display_name = m.DisplayName,
                    arch = m.Arch,
                    quant = m.Quant,
                    verified_model_gb = m.VerifiedModelGb,
                    note = m.PlainEnglishNote
                }).ToArray(),
                kv_cache_dtype = KvCacheDtype,
                lossless_kv = LosslessKv,
                recommended_context = RecommendedContext,
                recommended_slots = RecommendedSlots,
                uses_built_in_chat_only = UsesBuiltInChatOnly,
                connect_app_targets = ConnectAppTargets ?? Array.Empty<string>(),
                recommended_vdoninja_mcp_opt_in = RecommendedVdoNinjaMcpOptIn,
                fit_badge = fitBadge?.ToPublicJsonObject()
            };
        }
    }

    // Plain-English workload preset catalog (designed for ages 10-80) mapping everyday tasks
    // to verified local models, lossless f16 KV defaults, recommended context/slots,
    // optional IFitCheckerService fit badges, and ConnectExporterService app targets.
    internal static class WorkloadPresetCatalog
    {
        internal const string SimpleChatId = "simple_chat";
        internal const string CodingId = "coding";
        internal const string LiveStreamOmniId = "live_stream_omni";
        internal const string MultiAppServerId = "multi_app_server";

        static readonly WorkloadModelChoice ModelAjax9B = new WorkloadModelChoice {
            ModelId = "ajax-9b",
            DesktopCatalogId = "ajax-9b",
            DisplayName = "Ajax-9B",
            Arch = "qwen35",
            Quant = "Q4_K_M + LoRA",
            VerifiedModelGb = ComputeCatalogRequiredGiB("ajax-9b", 5.706),
            SupportsVision = true,
            SupportsTools = true,
            SupportsLora = true,
            PlainEnglishNote = "Quick, compact everyday helper that also reads screenshots and fits comfortably on smaller graphics cards."
        };

        static readonly WorkloadModelChoice ModelGemma4E4B = new WorkloadModelChoice {
            ModelId = "gemma-4-e4b",
            DesktopCatalogId = null,
            DisplayName = "Gemma 4 E4B",
            Arch = "gemma4",
            Quant = "Q8_0",
            VerifiedModelGb = null, // Exact local download size depends on chosen quant file.
            SupportsVision = true,
            SupportsTools = true,
            PlainEnglishNote = "Friendly compact backup for everyday questions and quick image lookups."
        };

        static readonly WorkloadModelChoice ModelAgentVenus35BA3B = new WorkloadModelChoice {
            ModelId = "agent-venus-35ba3b",
            DesktopCatalogId = null,
            DisplayName = "Agent-Venus 35B-A3B",
            Arch = "qwen4exp",
            Quant = "Q4_K_M",
            VerifiedModelGb = 32.77,
            HostMappedPleMiB = FitCheckerService.AgentVenusDefaultPleMiB,
            SupportsVision = true,
            SupportsTools = true,
            PlainEnglishNote = "Strong coding and problem-solving model. Keeps its extra lookup table in system RAM so it fits on one 32 GB Arc Pro B70."
        };

        static readonly WorkloadModelChoice ModelAgnes31Flash = new WorkloadModelChoice {
            ModelId = "agnes-3.1-flash",
            DesktopCatalogId = null,
            DisplayName = "Agnes 3.1 Flash",
            Arch = "qwen4exp",
            Quant = "Q4_K_M / IQ2_S",
            VerifiedModelGb = 24.84, // Verified pinned IQ2_S size (26,673,311,072 B); Q4_K_M is 36.08 GiB.
            SupportsVision = true,
            SupportsTools = true,
            PlainEnglishNote = "Very fast writer and multi-user server model with crisp screenshot understanding."
        };

        static readonly WorkloadModelChoice ModelMiniCpmO55 = new WorkloadModelChoice {
            ModelId = "minicpm-o-5.5",
            DesktopCatalogId = "minicpm-o-5.5-omni",
            DisplayName = "MiniCPM-o 5.5 Live Omni",
            Arch = "minicpm5",
            Quant = "Q4_K_M + vision/audio/voice",
            VerifiedModelGb = ComputeCatalogRequiredGiB("minicpm-o-5.5-omni", 22.876),
            SupportsVision = true,
            SupportsOmni = true,
            SupportsTools = false,
            PlainEnglishNote = "All-in-one live voice, camera, and screen companion. Uses lossless f16 memory."
        };

        internal static readonly WorkloadPreset SimpleChat = new WorkloadPreset {
            Id = SimpleChatId,
            DisplayName = "Simple Chat",
            ShortLabel = "Chat",
            Summary = "Ask questions, draft emails, summarize notes, and share screenshots right inside Arcane Desktop.",
            BestFor = "Everyday chat, homework help, writing, and quick answers with zero extra setup.",
            PlainEnglishConnectionHint = "Just type or speak right here in Arcane Desktop — no extra apps needed.",
            PrimaryModel = ModelAjax9B,
            AlternativeModels = new[] { ModelGemma4E4B },
            KvCacheDtype = "f16",
            LosslessKv = true,
            RecommendedContext = 8192,
            RecommendedSlots = 1,
            UsesBuiltInChatOnly = true,
            ConnectAppTargets = Array.Empty<string>(),
            RecommendedVdoNinjaMcpOptIn = false
        };

        internal static readonly WorkloadPreset Coding = new WorkloadPreset {
            Id = CodingId,
            DisplayName = "Coding Assistant",
            ShortLabel = "Coding",
            Summary = "Plan, write, review, and fix code inside your favorite coding app with full-quality memory.",
            BestFor = "Developers using Claude Code, Codex CLI, OpenCode, Cline, or Odysseus locally.",
            PlainEnglishConnectionHint = "Copy one ready-made setup file for Claude Code, Codex, OpenCode, Cline, or Odysseus.",
            PrimaryModel = ModelAgentVenus35BA3B,
            AlternativeModels = new[] { ModelAgnes31Flash, ModelAjax9B },
            KvCacheDtype = "f16",
            LosslessKv = true,
            RecommendedContext = 32768,
            RecommendedSlots = 1,
            UsesBuiltInChatOnly = false,
            ConnectAppTargets = new[] {
                ConnectExporterService.AppClaudeCode,
                ConnectExporterService.AppCodex,
                ConnectExporterService.AppOpenCode,
                ConnectExporterService.AppCline,
                ConnectExporterService.AppOdysseus
            },
            RecommendedVdoNinjaMcpOptIn = false
        };

        internal static readonly WorkloadPreset LiveStreamOmni = new WorkloadPreset {
            Id = LiveStreamOmniId,
            DisplayName = "Live Voice & Stream",
            ShortLabel = "Stream",
            Summary = "Talk naturally, share your screen or camera, and connect safely to OBS and Social Stream Ninja.",
            BestFor = "Live voice chats, screen help, streamers, and read-only chat room companions.",
            PlainEnglishConnectionHint = "Pairs with Social Stream Ninja and OBS using safe read-only stream tools.",
            PrimaryModel = ModelMiniCpmO55,
            AlternativeModels = new[] { ModelGemma4E4B },
            KvCacheDtype = "f16",
            LosslessKv = true,
            RecommendedContext = 16384,
            RecommendedSlots = 1,
            UsesBuiltInChatOnly = false,
            ConnectAppTargets = new[] { ConnectExporterService.AppSsn },
            RecommendedVdoNinjaMcpOptIn = false
        };

        internal static readonly WorkloadPreset MultiAppServer = new WorkloadPreset {
            Id = MultiAppServerId,
            DisplayName = "Multi-App Local Server",
            ShortLabel = "Server",
            Summary = "Run one fast local AI server that handles up to four connected apps at the same time.",
            BestFor = "Power users sharing one PC across coding tools, chat, and stream apps together.",
            PlainEnglishConnectionHint = "Serves all 6 supported apps from one local address on your computer.",
            PrimaryModel = ModelAgnes31Flash,
            AlternativeModels = new[] { ModelAgentVenus35BA3B, ModelAjax9B },
            KvCacheDtype = "f16",
            LosslessKv = true,
            RecommendedContext = 32768,
            RecommendedSlots = 4,
            UsesBuiltInChatOnly = false,
            ConnectAppTargets = new[] {
                ConnectExporterService.AppClaudeCode,
                ConnectExporterService.AppCodex,
                ConnectExporterService.AppOpenCode,
                ConnectExporterService.AppCline,
                ConnectExporterService.AppOdysseus,
                ConnectExporterService.AppSsn
            },
            RecommendedVdoNinjaMcpOptIn = false
        };

        internal static readonly WorkloadPreset[] All = {
            SimpleChat,
            Coding,
            LiveStreamOmni,
            MultiAppServer
        };

        static double? ComputeCatalogRequiredGiB(string catalogId, double fallbackGiB)
        {
            var cat = Catalog.FindById(catalogId);
            if (cat != null && cat.RequiredBundleBytes > 0)
                return Math.Round(cat.RequiredBundleBytes / (1024.0 * 1024.0 * 1024.0), 3);
            return fallbackGiB;
        }

        internal static WorkloadPreset FindById(string presetId)
        {
            if (string.IsNullOrWhiteSpace(presetId)) return null;
            string norm = presetId.Trim().ToLowerInvariant();
            return All.FirstOrDefault(p =>
                string.Equals(p.Id, norm, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.ShortLabel, norm, StringComparison.OrdinalIgnoreCase));
        }

        internal static WorkloadFitBadge BuildFitBadge(string presetId, string modelId, FitCheckResult fit)
        {
            if (fit == null) {
                return new WorkloadFitBadge {
                    PresetId = presetId ?? "",
                    ModelId = modelId ?? "",
                    Status = "not_evaluated",
                    BadgeLabel = "Not checked yet",
                    PlainEnglishReason = "Run a quick hardware check to see how smoothly this preset fits your PC."
                };
            }
            string status = (fit.Fit ?? "ok").Trim().ToLowerInvariant();
            string label;
            string reason;
            if (status == "no_fit") {
                label = "Too big for this PC";
                reason = (fit.Warnings != null && fit.Warnings.Length > 0)
                    ? string.Join(" ", fit.Warnings)
                    : "Try the smaller backup model or lower the memory size.";
            } else if (status == "warn") {
                label = "Tight fit";
                reason = (fit.Warnings != null && fit.Warnings.Length > 0)
                    ? string.Join(" ", fit.Warnings)
                    : "This works, though closing heavy apps or using a smaller model will give more breathing room.";
            } else {
                status = "ok";
                label = "Great fit";
                reason = "Ready to run smoothly with full-quality (f16) memory on your hardware.";
            }
            return new WorkloadFitBadge {
                PresetId = presetId ?? "",
                ModelId = modelId ?? "",
                Status = status,
                BadgeLabel = label,
                PlainEnglishReason = reason,
                FitResult = fit
            };
        }

        internal static WorkloadFitBadge[] EvaluateAllFits(
            IFitCheckerService fitChecker,
            double? gpuVramMb = null,
            double? commitLimitMb = null,
            double? commitAvailMb = null,
            double? physTotalMb = null,
            bool? pagefileSystemManaged = null,
            WindowsMemoryCommitSnapshot commitOverride = null)
        {
            return All.Select(p => p.EvaluateFit(
                fitChecker,
                modelChoice: p.PrimaryModel,
                gpuVramMb: gpuVramMb,
                commitLimitMb: commitLimitMb,
                commitAvailMb: commitAvailMb,
                physTotalMb: physTotalMb,
                pagefileSystemManaged: pagefileSystemManaged,
                commitOverride: commitOverride)).ToArray();
        }
    }
}
