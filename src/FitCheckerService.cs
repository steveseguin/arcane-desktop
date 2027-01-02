using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal interface IFitCheckerService
    {
        FitCheckResult EvaluateLocal(FitCheckRequest request, WindowsMemoryCommitSnapshot commitOverride = null);
        FitCheckResult ParseFitResponseJson(string json, FitCheckRequest request = null);
        Task<FitCheckResult> CheckFitAsync(Uri serverBaseUri, FitCheckRequest request, CancellationToken cancellationToken = default);
        Task<FitCheckResult> CheckFitWithFallbackAsync(Uri serverBaseUri, FitCheckRequest request, WindowsMemoryCommitSnapshot commitOverride = null, CancellationToken cancellationToken = default);
    }

    internal sealed class FitCheckRequest
    {
        internal string Model { get; set; }
        internal double? ModelGb { get; set; }
        internal double? VramMb { get; set; }
        internal double VmmReservedVaMb { get; set; }
        internal double HpcBudgetMb { get; set; } = FitCheckerService.DefaultHpcBudgetMb;
        internal int Slots { get; set; } = 1;
        internal int Ctx { get; set; } = 4096;
        internal string Kv { get; set; } = "q8_0";
        internal string Mode { get; set; }
        internal string Quality { get; set; }
        internal string PleVramMode { get; set; } = FitCheckerService.DefaultPleVramMode;
        internal double? HostMappedPleMiB { get; set; }
        internal double? GpuVramMb { get; set; }
        internal double? CommitLimitMb { get; set; }
        internal double? CommitAvailMb { get; set; }
        internal double? PhysTotalMb { get; set; }
        internal bool? PagefileSystemManaged { get; set; }
    }

    internal sealed class FitAdvisory
    {
        internal string Severity { get; set; } // "info" | "warn" | "critical"
        internal string Code { get; set; }
        internal string Message { get; set; }
        internal string Remediation { get; set; }
    }

    internal sealed class FitCheckResult
    {
        internal string Object { get; set; } = "hardware_fit";
        internal string Fit { get; set; } = "ok"; // "ok" | "warn" | "no_fit"
        internal int GpuVramMb { get; set; }
        internal int RequiredVramMb { get; set; }
        internal int VmmReservedVaMb { get; set; }
        internal int HpcBudgetMb { get; set; }
        internal int RequiredCommitMb { get; set; }
        internal int? CommitLimitMb { get; set; }
        internal int? CommitAvailMb { get; set; }
        internal bool? PagefileSystemManaged { get; set; }
        internal string Formula { get; set; } = FitCheckerService.DellT2CommitFormula;
        internal int Slots { get; set; } = 1;
        internal int Ctx { get; set; } = 4096;
        internal string Kv { get; set; } = "q8_0";
        internal string Mode { get; set; }
        internal string Model { get; set; }
        internal string PleVramMode { get; set; } = FitCheckerService.DefaultPleVramMode;
        internal double? HostMappedPleMiB { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string[] Remediation { get; set; } = Array.Empty<string>();
        internal FitAdvisory[] Advisories { get; set; } = Array.Empty<FitAdvisory>();
        internal string Source { get; set; } = "local_heuristic"; // "server" | "local_heuristic"
        internal string RawError { get; set; }

        internal bool Fits => !string.Equals(Fit, "no_fit", StringComparison.OrdinalIgnoreCase);
        internal bool HasAdvisory(string code) =>
            Advisories != null && Advisories.Any(a => a != null && string.Equals(a.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    // Client and offline heuristic fallback for Arcane / b70 GET /v1/fit.
    // Mirrors b70-optimization-lab/cli/b70_cli/doctor.py:evaluate_hardware_fit and
    // reuses ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB.
    internal sealed class FitCheckerService : IFitCheckerService, IDisposable
    {
        internal const string FitEndpointPath = "/v1/fit";
        internal const string DellT2CommitFormula = "ceil(1.011*(vram+vmm_reserved_va)+hpc_budget+1000)";
        internal const double DefaultHpcBudgetMb = 1024.0;
        internal const double MaxSafeMb = 1000000000.0;
        internal const double MaxSafeModelGb = 1000000.0;
        internal const string DefaultPleVramMode = "host";
        internal const double DefaultPartialPleHostRatio = 0.5;
        // Live Dell T2 R8C-2 Agent-Venus-35BA3B measurement: 32.77 GiB file with 9.3 GiB host-mapped PLE
        // (~23.50 GiB GPU VRAM, ~26.3 GiB Win11 WDDM commit delta).
        internal const double AgentVenusDefaultPleMiB = 9.3 * 1024.0;
        internal const int MaxResponseBytes = 2 * 1024 * 1024;
        const double DefaultHeuristicOverheadMb = 768.0;
        const double ConservativeKvElemsPerToken = 65536.0; // 32L x 8KVH x 128D x 2 (K+V)

        static readonly HashSet<string> ValidPleVramModes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "host", "partial", "full" };

        static readonly Dictionary<string, double> KvBytesPerElement =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) {
                ["f16"] = 2.0,
                ["fp16"] = 2.0,
                ["bf16"] = 2.0,
                ["q8_0"] = 1.0625,
                ["q8"] = 1.0625,
                ["fp4"] = 0.5625,
                ["q4_0"] = 0.5625,
                ["q4"] = 0.5625
            };

        static readonly HashSet<string> ValidModes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "lossless", "balanced", "speed" };

        readonly HttpClient httpClient;
        readonly bool ownsClient;
        readonly TimeSpan requestTimeout;
        readonly Func<bool?> pagefileSystemManagedProbe;
        int disposed;

        internal FitCheckerService(HttpMessageHandler handler = null, TimeSpan? timeout = null, Func<bool?> pagefileSystemManagedProbe = null)
        {
            requestTimeout = timeout.HasValue && timeout.Value > TimeSpan.Zero
                ? timeout.Value
                : TimeSpan.FromSeconds(5);
            this.pagefileSystemManagedProbe = pagefileSystemManagedProbe;
            ownsClient = handler == null;
            httpClient = new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            }, disposeHandler: ownsClient) {
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = MaxResponseBytes
            };
        }

        internal static string BuildFitQueryPath(FitCheckRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            NormalizeAndValidate(request, out string kvNorm, out string modeNorm, out string pleVramNorm);

            var pairs = new List<string>();
            if (!string.IsNullOrWhiteSpace(request.Model))
                pairs.Add("model=" + Uri.EscapeDataString(request.Model.Trim()));
            if (request.ModelGb.HasValue)
                pairs.Add("model_gb=" + request.ModelGb.Value.ToString("R", CultureInfo.InvariantCulture));
            if (request.VramMb.HasValue)
                pairs.Add("vram_mb=" + request.VramMb.Value.ToString("R", CultureInfo.InvariantCulture));
            pairs.Add("vmm_reserved_va_mb=" + request.VmmReservedVaMb.ToString("R", CultureInfo.InvariantCulture));
            pairs.Add("hpc_budget_mb=" + request.HpcBudgetMb.ToString("R", CultureInfo.InvariantCulture));
            pairs.Add("slots=" + request.Slots.ToString(CultureInfo.InvariantCulture));
            pairs.Add("ctx=" + request.Ctx.ToString(CultureInfo.InvariantCulture));
            pairs.Add("kv=" + Uri.EscapeDataString(kvNorm));
            if (!string.IsNullOrEmpty(modeNorm))
                pairs.Add("mode=" + Uri.EscapeDataString(modeNorm));
            pairs.Add("ple_vram=" + Uri.EscapeDataString(pleVramNorm));
            return FitEndpointPath + "?" + string.Join("&", pairs);
        }

        static void ValidateFiniteRange(double value, double maxVal, string fieldName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 || value > maxVal)
                throw new ArgumentException(fieldName + " must be a finite number in [0, " + maxVal.ToString("G", CultureInfo.InvariantCulture) + "].", "request");
        }

        static int CeilClampNonNegToInt(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite.");
            if (value <= 0.0) return 0;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Ceiling(value);
        }

        static int RoundClampNonNegToInt(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite.");
            if (value <= 0.0) return 0;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(value);
        }

        static void NormalizeAndValidate(FitCheckRequest request, out string kvNorm, out string modeNorm, out string pleVramNorm)
        {
            ValidateFiniteRange(request.VmmReservedVaMb, MaxSafeMb, "vmm_reserved_va_mb");
            ValidateFiniteRange(request.HpcBudgetMb, MaxSafeMb, "hpc_budget_mb");
            if (request.VramMb.HasValue)
                ValidateFiniteRange(request.VramMb.Value, MaxSafeMb, "vram_mb");
            if (request.ModelGb.HasValue)
                ValidateFiniteRange(request.ModelGb.Value, MaxSafeModelGb, "model_gb");
            if (request.HostMappedPleMiB.HasValue)
                ValidateFiniteRange(request.HostMappedPleMiB.Value, MaxSafeMb, "host_mapped_ple_mib");
            if (request.GpuVramMb.HasValue)
                ValidateFiniteRange(request.GpuVramMb.Value, MaxSafeMb, "gpu_vram_mb");
            if (request.CommitLimitMb.HasValue)
                ValidateFiniteRange(request.CommitLimitMb.Value, MaxSafeMb, "commit_limit_mb");
            if (request.CommitAvailMb.HasValue)
                ValidateFiniteRange(request.CommitAvailMb.Value, MaxSafeMb, "commit_avail_mb");
            if (request.PhysTotalMb.HasValue)
                ValidateFiniteRange(request.PhysTotalMb.Value, MaxSafeMb, "phys_total_mb");
            if (request.Slots < 1)
                throw new ArgumentException("slots must be >= 1.", nameof(request));
            if (request.Ctx < 1)
                throw new ArgumentException("ctx must be >= 1.", nameof(request));

            kvNorm = string.IsNullOrWhiteSpace(request.Kv) ? "q8_0" : request.Kv.Trim().ToLowerInvariant();
            if (!KvBytesPerElement.ContainsKey(kvNorm))
                throw new ArgumentException("Unsupported kv dtype '" + request.Kv + "'.", nameof(request));

            string rawMode = !string.IsNullOrWhiteSpace(request.Mode) ? request.Mode : request.Quality;
            modeNorm = string.IsNullOrWhiteSpace(rawMode) ? null : rawMode.Trim().ToLowerInvariant();
            if (modeNorm != null && !ValidModes.Contains(modeNorm))
                throw new ArgumentException("Unsupported mode/quality '" + rawMode + "'; expected lossless, balanced, or speed.", nameof(request));

            pleVramNorm = string.IsNullOrWhiteSpace(request.PleVramMode) ? DefaultPleVramMode : request.PleVramMode.Trim().ToLowerInvariant();
            if (!ValidPleVramModes.Contains(pleVramNorm))
                throw new ArgumentException("Unsupported ple_vram mode '" + request.PleVramMode + "'; expected host, partial, or full.", nameof(request));
        }

        internal static string ResolveModelArch(string modelStr)
        {
            if (string.IsNullOrWhiteSpace(modelStr)) return "";
            string trimmed = modelStr.Trim();
            var catalog = Catalog.FindById(trimmed);
            if (catalog != null && !string.IsNullOrWhiteSpace(catalog.Arch))
                return catalog.Arch.Trim().ToLowerInvariant();

            string low = trimmed.ToLowerInvariant();
            if (low.Contains("qwen3.5") || low.Contains("qwen35") || low.Contains("ajax-9b") || low.Contains("ajax9b"))
                return "qwen35";
            if (low.Contains("qwen4exp") || low.Contains("qwen4") || low.Contains("agent-venus") || low.Contains("agent_venus") || low.Contains("agentvenus"))
                return "qwen4exp";
            return "";
        }

        static bool HasPleNameHint(string modelStr)
        {
            if (string.IsNullOrWhiteSpace(modelStr)) return false;
            string low = modelStr.ToLowerInvariant();
            if (low.Contains("agent-venus") || low.Contains("agent_venus") || low.Contains("agentvenus") || low.Contains("engram"))
                return true;
            return System.Text.RegularExpressions.Regex.IsMatch(low, @"(?:^|[^a-z0-9])ple(?:[^a-z0-9]|$)");
        }

        static double ResolveDeclaredPleMiB(FitCheckRequest request, string modelStr, double baseWeightsMb)
        {
            if (request.HostMappedPleMiB.HasValue)
                return Math.Max(0.0, request.HostMappedPleMiB.Value);
            if (!string.IsNullOrEmpty(modelStr)) {
                var catalog = Catalog.FindById(modelStr);
                if (catalog?.BundleFiles != null) {
                    long engramBytes = 0;
                    foreach (var art in catalog.BundleFiles) {
                        if (art != null && string.Equals(art.Role, "engram", StringComparison.OrdinalIgnoreCase) && art.SizeBytes > 0)
                            engramBytes += art.SizeBytes;
                    }
                    if (engramBytes > 0)
                        return engramBytes / (1024.0 * 1024.0);
                }
                if (HasPleNameHint(modelStr) && baseWeightsMb > AgentVenusDefaultPleMiB)
                    return AgentVenusDefaultPleMiB;
                if (string.Equals(ResolveModelArch(modelStr), "qwen4exp", StringComparison.OrdinalIgnoreCase) && baseWeightsMb >= 28.0 * 1024.0)
                    return AgentVenusDefaultPleMiB;
            }
            return 0.0;
        }

        static double GetPleHostRatio(string pleVramNorm)
        {
            if (string.Equals(pleVramNorm, "full", StringComparison.OrdinalIgnoreCase)) return 0.0;
            if (string.Equals(pleVramNorm, "partial", StringComparison.OrdinalIgnoreCase)) return DefaultPartialPleHostRatio;
            return 1.0;
        }

        internal static bool? ParsePagingFilesSystemManaged(IEnumerable<string> entries)
        {
            if (entries == null) return null;
            foreach (string raw in entries) {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string entry = raw.Trim();
                if (entry.StartsWith("?:", StringComparison.OrdinalIgnoreCase))
                    return true;
                string[] parts = entry.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 &&
                    string.Equals(parts[parts.Length - 2], "0", StringComparison.Ordinal) &&
                    string.Equals(parts[parts.Length - 1], "0", StringComparison.Ordinal)) {
                    return true;
                }
            }
            return false;
        }

        internal static bool? ReadWindowsPagefileSystemManaged()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return null;
            try {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", writable: false)) {
                    if (key == null) return null;
                    object raw = key.GetValue("PagingFiles");
                    if (raw == null) return null;
                    var multi = raw as string[];
                    if (multi != null) return ParsePagingFilesSystemManaged(multi);
                    var single = raw as string;
                    if (single != null) return ParsePagingFilesSystemManaged(new[] { single });
                    return null;
                }
            } catch {
                return null;
            }
        }

        internal static string BuildPagefileRemediation(int requiredCommitMb, int? physTotalMb, int deficitMb) =>
            BuildPagefileRemediation(requiredCommitMb, physTotalMb, deficitMb, null);

        internal static string BuildPagefileRemediation(int requiredCommitMb, int? physTotalMb, int deficitMb, bool? systemManaged)
        {
            long safeDeficit = Math.Max(0L, (long)deficitMb);
            long minPfMbL = physTotalMb.HasValue
                ? Math.Max(safeDeficit + 4096L, Math.Max(0L, (long)requiredCommitMb - physTotalMb.Value) + 4096L)
                : safeDeficit + 4096L;
            if (minPfMbL > int.MaxValue) minPfMbL = int.MaxValue;
            long minPfGiBL = (long)Math.Ceiling(minPfMbL / 1024.0);
            string msg = "Increase the Windows NVMe pagefile in System Properties -> Advanced -> Performance -> Virtual Memory to at least " +
                         minPfMbL.ToString(CultureInfo.InvariantCulture) + " MiB (~" +
                         minPfGiBL.ToString(CultureInfo.InvariantCulture) + " GiB initial/max) so OS commit limit >= " +
                         requiredCommitMb.ToString(CultureInfo.InvariantCulture) + " MiB.";
            if (systemManaged == true) {
                msg += " (Windows system-managed pagefile will typically auto-grow on demand up to available disk / OS cap.)";
            }
            return msg;
        }

        static double EstimateKvCacheMb(int slots, int ctx, string kvNorm)
        {
            double bpe = KvBytesPerElement[kvNorm];
            return (ctx * (double)slots * ConservativeKvElemsPerToken * bpe) / (1024.0 * 1024.0);
        }

        static void AppendSharedAdvisories(
            string modelStr,
            string kvNorm,
            string modeNorm,
            int slots,
            int ctx,
            int gpuVramMb,
            int reqVramMb,
            int requiredCommitMb,
            int? commitLimitMb,
            int? commitAvailMb,
            int? physTotalMb,
            List<FitAdvisory> advisories,
            bool? pagefileSystemManaged = null)
        {
            string arch = ResolveModelArch(modelStr);
            bool q8Kv = string.Equals(kvNorm, "q8_0", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(kvNorm, "q8", StringComparison.OrdinalIgnoreCase);
            bool balanced = string.Equals(modeNorm, "balanced", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(arch, "qwen35", StringComparison.OrdinalIgnoreCase) && (balanced || q8Kv)) {
                var reasons = new List<string>();
                if (balanced) reasons.Add("--mode balanced");
                if (q8Kv) reasons.Add("--kv q8_0 (which forces mode=balanced even when --mode lossless is set)");
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "QWEN35_BALANCED_SLOWDOWN",
                    Message = "qwen35 " + string.Join(" + ", reasons) +
                              " triggers a known Qwen3.5-9B balanced slowdown: --mode balanced is 2.33x slower on prefill " +
                              "(f16+balanced 8K=775 vs 1805 tok/s, 32K=753 vs 1687 tok/s), and --kv q8_0 --mode lossless silently forces mode=balanced.",
                    Remediation = "Use default --mode lossless --kv f16 on qwen35 (Qwen3.5-9B) until upstream fixes balanced."
                });
            }

            if (slots >= 4 && ctx >= 8192) {
                string regimeLabel = (slots == 4 && ctx == 8192) ? "4x8K"
                    : (slots == 4 && ctx == 32768) ? "4x32K"
                    : slots.ToString(CultureInfo.InvariantCulture) + "x" + ctx.ToString(CultureInfo.InvariantCulture);
                double approxKvMb = EstimateKvCacheMb(slots, ctx, KvBytesPerElement.ContainsKey(kvNorm) ? kvNorm : "q8_0");
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "MULTISLOT_LONG_CTX",
                    Message = "Filled long-context multi-slot regime (" + regimeLabel +
                              "; ~" + CeilClampNonNegToInt(approxKvMb).ToString(CultureInfo.InvariantCulture) +
                              " MiB heuristic KV) may experience multi-slot slowdown and elevated memory pressure until the upstream multi-slot kernel fix lands.",
                    Remediation = "Reduce concurrent --slots or --ctx if latency spikes or VRAM/commit headroom tightens."
                });
            }

            if (gpuVramMb > 0 && reqVramMb > gpuVramMb) {
                long deficitL = Math.Max(0L, (long)reqVramMb - gpuVramMb);
                int deficit = deficitL > int.MaxValue ? int.MaxValue : (int)deficitL;
                advisories.Add(new FitAdvisory {
                    Severity = "critical",
                    Code = "VRAM_NO_FIT",
                    Message = "Required VRAM " + reqVramMb.ToString(CultureInfo.InvariantCulture) +
                              " MiB exceeds detected GPU VRAM " + gpuVramMb.ToString(CultureInfo.InvariantCulture) +
                              " MiB by " + deficit.ToString(CultureInfo.InvariantCulture) + " MiB.",
                    Remediation = "Use a smaller quantization, reduce --ctx/--slots, switch --kv q8_0/fp4, or add another GPU."
                });
            } else if (gpuVramMb > 0 && reqVramMb > gpuVramMb * 0.90) {
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "VRAM_TIGHT_HEADROOM",
                    Message = "Tight VRAM headroom: " + reqVramMb.ToString(CultureInfo.InvariantCulture) +
                              " MiB required of " + gpuVramMb.ToString(CultureInfo.InvariantCulture) + " MiB detected (>90%).",
                    Remediation = "Reduce --ctx or --slots if runtime allocations hit OOM."
                });
            } else if (gpuVramMb == 0 && reqVramMb > 0) {
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "VRAM_UNVERIFIED",
                    Message = "No discrete GPU VRAM detected to verify against required_vram_mb.",
                    Remediation = "Confirm Intel Arc Pro driver status and available VRAM before loading."
                });
            }

            if (commitLimitMb.HasValue && requiredCommitMb > commitLimitMb.Value) {
                long deficitL = Math.Max(0L, (long)requiredCommitMb - commitLimitMb.Value);
                int deficit = deficitL > int.MaxValue ? int.MaxValue : (int)deficitL;
                if (pagefileSystemManaged == true) {
                    advisories.Add(new FitAdvisory {
                        Severity = "warn",
                        Code = "WDDM_COMMIT_PAGEFILE_AUTOGROW",
                        Message = "Required OS commit " + requiredCommitMb.ToString(CultureInfo.InvariantCulture) +
                                  " MiB exceeds current commit limit " + commitLimitMb.Value.ToString(CultureInfo.InvariantCulture) +
                                  " MiB by " + deficit.ToString(CultureInfo.InvariantCulture) +
                                  " MiB; Windows system-managed pagefile can auto-grow to cover it if free system-drive space is available.",
                        Remediation = BuildPagefileRemediation(requiredCommitMb, physTotalMb, deficit, systemManaged: true)
                    });
                } else {
                    advisories.Add(new FitAdvisory {
                        Severity = "critical",
                        Code = "WDDM_COMMIT_EXCEEDS_LIMIT",
                        Message = "Required OS commit " + requiredCommitMb.ToString(CultureInfo.InvariantCulture) +
                                  " MiB exceeds commit limit " + commitLimitMb.Value.ToString(CultureInfo.InvariantCulture) +
                                  " MiB by " + deficit.ToString(CultureInfo.InvariantCulture) + " MiB.",
                        Remediation = BuildPagefileRemediation(requiredCommitMb, physTotalMb, deficit, systemManaged: pagefileSystemManaged)
                    });
                }
            } else if (commitAvailMb.HasValue && requiredCommitMb > commitAvailMb.Value) {
                long deficitL = Math.Max(0L, (long)requiredCommitMb - commitAvailMb.Value);
                int deficit = deficitL > int.MaxValue ? int.MaxValue : (int)deficitL;
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "WDDM_COMMIT_EXCEEDS_AVAIL",
                    Message = "Required OS commit " + requiredCommitMb.ToString(CultureInfo.InvariantCulture) +
                              " MiB exceeds currently available commit " + commitAvailMb.Value.ToString(CultureInfo.InvariantCulture) +
                              " MiB by " + deficit.ToString(CultureInfo.InvariantCulture) + " MiB.",
                    Remediation = BuildPagefileRemediation(requiredCommitMb, physTotalMb, deficit, systemManaged: pagefileSystemManaged) + " Or close memory-heavy apps before loading."
                });
            } else if (commitAvailMb.HasValue && commitAvailMb.Value > 0 && requiredCommitMb > commitAvailMb.Value * 0.85) {
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "WDDM_COMMIT_HEADROOM_TIGHT",
                    Message = "Required OS commit " + requiredCommitMb.ToString(CultureInfo.InvariantCulture) +
                              " MiB consumes >85% of currently available commit headroom (" +
                              commitAvailMb.Value.ToString(CultureInfo.InvariantCulture) + " MiB).",
                    Remediation = "Close memory-heavy applications or expand the NVMe pagefile before multi-slot runs."
                });
            }
        }

        public FitCheckResult EvaluateLocal(FitCheckRequest request, WindowsMemoryCommitSnapshot commitOverride = null)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            NormalizeAndValidate(request, out string kvNorm, out string modeNorm, out string pleVramNorm);

            var warnings = new List<string>();
            var remediation = new List<string>();
            string modelStr = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim();

            double baseWeightsMb = 0.0;
            double extraMb = 0.0;
            bool hasEstimate = false;
            if (request.VramMb.HasValue) {
                baseWeightsMb = request.VramMb.Value;
                hasEstimate = true;
            } else if (request.ModelGb.HasValue) {
                baseWeightsMb = request.ModelGb.Value * 1024.0;
                extraMb = EstimateKvCacheMb(request.Slots, request.Ctx, kvNorm) + DefaultHeuristicOverheadMb;
                hasEstimate = true;
                warnings.Add("KV cache estimated from model_gb using conservative 32L/8KVH/128D heuristic.");
            } else if (modelStr != null) {
                var catalog = Catalog.FindById(modelStr);
                if (catalog != null) {
                    long bytes = catalog.Size > 0 ? catalog.Size : catalog.RequiredBundleBytes;
                    baseWeightsMb = bytes / (1024.0 * 1024.0);
                    extraMb = EstimateKvCacheMb(request.Slots, request.Ctx, kvNorm) + DefaultHeuristicOverheadMb;
                    hasEstimate = true;
                    warnings.Add("Model weights estimated from local catalog metadata and KV cache with conservative 32L/8KVH/128D heuristic.");
                } else {
                    warnings.Add("Model '" + modelStr + "' not found in local catalog; pass vram_mb or model_gb for exact memory estimation.");
                }
            }

            double declaredPleMiB = hasEstimate ? ResolveDeclaredPleMiB(request, modelStr, baseWeightsMb) : (request.HostMappedPleMiB ?? 0.0);
            double effectiveHostMappedPleMiB = 0.0;
            if (hasEstimate && declaredPleMiB > 0.0 && !string.Equals(pleVramNorm, "full", StringComparison.OrdinalIgnoreCase)) {
                effectiveHostMappedPleMiB = Math.Min(baseWeightsMb, declaredPleMiB * GetPleHostRatio(pleVramNorm));
            }
            int reqVramMb = hasEstimate
                ? CeilClampNonNegToInt(Math.Max(0.0, baseWeightsMb - effectiveHostMappedPleMiB) + extraMb)
                : 0;

            double? reportedHostMappedPleMiB = (declaredPleMiB > 0.0 || request.HostMappedPleMiB.HasValue)
                ? (double?)effectiveHostMappedPleMiB
                : null;

            int gpuVramMb = request.GpuVramMb.HasValue
                ? RoundClampNonNegToInt(request.GpuVramMb.Value)
                : 0;

            int? commitLimitMb = request.CommitLimitMb.HasValue ? (int?)RoundClampNonNegToInt(request.CommitLimitMb.Value) : null;
            int? commitAvailMb = request.CommitAvailMb.HasValue ? (int?)RoundClampNonNegToInt(request.CommitAvailMb.Value) : null;
            int? physTotalMb = request.PhysTotalMb.HasValue ? (int?)RoundClampNonNegToInt(request.PhysTotalMb.Value) : null;

            if (!commitLimitMb.HasValue && commitOverride != null && commitOverride.Measured) {
                commitLimitMb = RoundClampNonNegToInt(commitOverride.CommitLimitGiB * 1024.0);
                commitAvailMb = RoundClampNonNegToInt(commitOverride.CommitAvailableGiB * 1024.0);
                physTotalMb = RoundClampNonNegToInt(commitOverride.TotalPhysicalGiB * 1024.0);
            }

            bool hasExplicitCommitInput = request.CommitLimitMb.HasValue || (commitOverride != null && commitOverride.Measured);
            bool? pagefileSystemManaged;
            if (request.PagefileSystemManaged.HasValue)
                pagefileSystemManaged = request.PagefileSystemManaged.Value;
            else if (pagefileSystemManagedProbe != null)
                pagefileSystemManaged = pagefileSystemManagedProbe();
            else if (hasExplicitCommitInput)
                pagefileSystemManaged = null;
            else
                pagefileSystemManaged = ReadWindowsPagefileSystemManaged();

            // R8C-2 calibration: pass GPU-resident VRAM (post host-mapped PLE separation) so Win11 WDDM commit
            // tracks Dell T2's live Agent-Venus-35BA3B measurement (~23.50 GiB VRAM, ~26.3 GiB commit delta
            // vs 32.77 GiB file size with 9.3 GiB host-mapped PLE).
            int requiredCommitMb = CeilClampNonNegToInt(ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(
                reqVramMb, request.VmmReservedVaMb, request.HpcBudgetMb));

            var advisories = new List<FitAdvisory>();
            if (effectiveHostMappedPleMiB > 0.0) {
                advisories.Add(new FitAdvisory {
                    Severity = "info",
                    Code = "PLE_HOST_MAPPED",
                    Message = "Separated " + effectiveHostMappedPleMiB.ToString("0.0", CultureInfo.InvariantCulture) +
                              " MiB host-mapped PLE/Engram table bytes from GPU VRAM (ple_vram=" + pleVramNorm + ").",
                    Remediation = ""
                });
            }
            AppendSharedAdvisories(
                modelStr, kvNorm, modeNorm, request.Slots, request.Ctx,
                gpuVramMb, reqVramMb, requiredCommitMb,
                commitLimitMb, commitAvailMb, physTotalMb, advisories, pagefileSystemManaged);

            string fit = "ok";
            foreach (var adv in advisories) {
                if (!string.Equals(adv.Severity, "info", StringComparison.OrdinalIgnoreCase))
                    warnings.Add(adv.Message);
                if (!string.IsNullOrEmpty(adv.Remediation) && !remediation.Contains(adv.Remediation))
                    remediation.Add(adv.Remediation);
                if (adv.Code == "VRAM_NO_FIT" || adv.Code == "WDDM_COMMIT_EXCEEDS_LIMIT")
                    fit = "no_fit";
                else if (fit == "ok" && (
                    adv.Code == "VRAM_TIGHT_HEADROOM" ||
                    adv.Code == "VRAM_UNVERIFIED" ||
                    adv.Code == "WDDM_COMMIT_PAGEFILE_AUTOGROW" ||
                    adv.Code == "WDDM_COMMIT_EXCEEDS_AVAIL" ||
                    adv.Code == "WDDM_COMMIT_HEADROOM_TIGHT"))
                    fit = "warn";
            }

            return new FitCheckResult {
                Object = "hardware_fit",
                Fit = fit,
                GpuVramMb = gpuVramMb,
                RequiredVramMb = reqVramMb,
                VmmReservedVaMb = CeilClampNonNegToInt(request.VmmReservedVaMb),
                HpcBudgetMb = CeilClampNonNegToInt(request.HpcBudgetMb),
                RequiredCommitMb = requiredCommitMb,
                CommitLimitMb = commitLimitMb,
                CommitAvailMb = commitAvailMb,
                PagefileSystemManaged = pagefileSystemManaged,
                Formula = DellT2CommitFormula,
                Slots = request.Slots,
                Ctx = request.Ctx,
                Kv = kvNorm,
                Mode = modeNorm,
                Model = modelStr,
                PleVramMode = pleVramNorm,
                HostMappedPleMiB = reportedHostMappedPleMiB,
                Warnings = warnings.ToArray(),
                Remediation = remediation.ToArray(),
                Advisories = advisories.ToArray(),
                Source = "local_heuristic"
            };
        }

        internal static bool HasInvalidBareJsonToken(string json)
        {
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < json.Length; i++) {
                char c = json[i];
                if (inString) {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') {
                    inString = true;
                    continue;
                }
                if (char.IsLetter(c) && (i == 0 || (!char.IsLetterOrDigit(json[i - 1]) && json[i - 1] != '_'))) {
                    int start = i;
                    while (i + 1 < json.Length && (char.IsLetterOrDigit(json[i + 1]) || json[i + 1] == '_'))
                        i++;
                    string tok = json.Substring(start, i - start + 1);
                    if (tok != "true" && tok != "false" && tok != "null")
                        return true;
                }
            }
            return false;
        }

        static bool TryReadInt(object obj, string key, out int? value)
        {
            value = null;
            object raw = Json.Get(obj, key);
            if (raw == null) return true;
            if (raw is int i) { value = i; return true; }
            if (raw is long l && l >= int.MinValue && l <= int.MaxValue) { value = (int)l; return true; }
            if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d) && d >= int.MinValue && d <= int.MaxValue) {
                value = (int)Math.Round(d);
                return true;
            }
            if (raw is decimal dec && dec >= int.MinValue && dec <= int.MaxValue) {
                value = (int)Math.Round(dec);
                return true;
            }
            return false;
        }

        static bool TryReadDouble(object obj, string key, out double? value)
        {
            value = null;
            object raw = Json.Get(obj, key);
            if (raw == null) return true;
            if (raw is int i) { value = i; return true; }
            if (raw is long l) { value = l; return true; }
            if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d)) { value = d; return true; }
            if (raw is decimal dec) { value = (double)dec; return true; }
            return false;
        }

        static string[] ReadStringArray(object obj, string key)
        {
            var raw = Json.Get(obj, key) as object[];
            if (raw == null) return Array.Empty<string>();
            return raw.OfType<string>().ToArray();
        }

        public FitCheckResult ParseFitResponseJson(string json, FitCheckRequest request = null)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("Empty response body from /v1/fit.");
            if (HasInvalidBareJsonToken(json))
                throw new InvalidDataException("Invalid JSON token (NaN/Infinity/unquoted identifier) in /v1/fit response.");

            var root = Json.Map(Json.Read(json));
            string objType = Json.Str(root, "object");
            if (!string.Equals(objType, "hardware_fit", StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected /v1/fit object type: '" + (objType ?? "") + "' (expected 'hardware_fit').");

            string fit = (Json.Str(root, "fit") ?? "").Trim().ToLowerInvariant();
            if (fit != "ok" && fit != "warn" && fit != "no_fit")
                throw new InvalidDataException("Invalid /v1/fit status: '" + fit + "' (expected ok, warn, or no_fit).");

            if (!TryReadInt(root, "gpu_vram_mb", out int? gpuVramMb) || !gpuVramMb.HasValue)
                throw new InvalidDataException("/v1/fit missing numeric gpu_vram_mb.");
            if (!TryReadInt(root, "required_vram_mb", out int? reqVramMb) || !reqVramMb.HasValue)
                throw new InvalidDataException("/v1/fit missing numeric required_vram_mb.");
            if (!TryReadInt(root, "vmm_reserved_va_mb", out int? vmmMb))
                throw new InvalidDataException("/v1/fit has invalid vmm_reserved_va_mb.");
            if (!TryReadInt(root, "hpc_budget_mb", out int? hpcMb))
                throw new InvalidDataException("/v1/fit has invalid hpc_budget_mb.");
            if (!TryReadInt(root, "required_commit_mb", out int? reqCommitMb) || !reqCommitMb.HasValue)
                throw new InvalidDataException("/v1/fit missing numeric required_commit_mb.");
            if (!TryReadInt(root, "commit_limit_mb", out int? commitLimitMb))
                throw new InvalidDataException("/v1/fit has invalid commit_limit_mb.");
            if (!TryReadInt(root, "commit_avail_mb", out int? commitAvailMb))
                throw new InvalidDataException("/v1/fit has invalid commit_avail_mb.");
            if (!TryReadInt(root, "slots", out int? slots))
                throw new InvalidDataException("/v1/fit has invalid slots.");
            if (!TryReadInt(root, "ctx", out int? ctx))
                throw new InvalidDataException("/v1/fit has invalid ctx.");

            string kv = Json.Str(root, "kv") ?? request?.Kv ?? "q8_0";
            string mode = Json.Str(root, "mode") ?? request?.Mode ?? request?.Quality;
            string model = Json.Str(root, "model") ?? request?.Model;
            string rawPleVram = Json.Str(root, "ple_vram") ?? request?.PleVramMode ?? DefaultPleVramMode;
            string pleVram = string.IsNullOrWhiteSpace(rawPleVram) ? DefaultPleVramMode : rawPleVram.Trim().ToLowerInvariant();
            if (!ValidPleVramModes.Contains(pleVram))
                throw new InvalidDataException("/v1/fit has invalid ple_vram: '" + rawPleVram + "' (expected host, partial, or full).");
            if (!TryReadDouble(root, "host_mapped_ple_mib", out double? hostPleMib) ||
                (hostPleMib.HasValue && hostPleMib.Value < 0.0))
                throw new InvalidDataException("/v1/fit has invalid host_mapped_ple_mib.");
            if (!hostPleMib.HasValue &&
                (!TryReadDouble(root, "host_mapped_ple_mb", out hostPleMib) ||
                 (hostPleMib.HasValue && hostPleMib.Value < 0.0)))
                throw new InvalidDataException("/v1/fit has invalid host_mapped_ple_mb.");
            if (!hostPleMib.HasValue && request?.HostMappedPleMiB.HasValue == true)
                hostPleMib = request.HostMappedPleMiB.Value;
            bool? pagefileSystemManaged = null;
            object rawPf = Json.Get(root, "pagefile_system_managed");
            if (rawPf != null) {
                if (rawPf is bool b) pagefileSystemManaged = b;
                else throw new InvalidDataException("/v1/fit has invalid pagefile_system_managed (expected boolean or null).");
            } else if (request?.PagefileSystemManaged.HasValue == true) {
                pagefileSystemManaged = request.PagefileSystemManaged.Value;
            }

            string formula = Json.Str(root, "formula") ?? DellT2CommitFormula;
            string[] warnings = ReadStringArray(root, "warnings");
            string[] remediation = ReadStringArray(root, "remediation");
            int effSlots = slots ?? request?.Slots ?? 1;
            int effCtx = ctx ?? request?.Ctx ?? 4096;
            int? physTotalMb = (request?.PhysTotalMb.HasValue == true &&
                                !double.IsNaN(request.PhysTotalMb.Value) &&
                                !double.IsInfinity(request.PhysTotalMb.Value) &&
                                request.PhysTotalMb.Value >= 0.0)
                ? (int?)RoundClampNonNegToInt(request.PhysTotalMb.Value)
                : null;

            var advisories = new List<FitAdvisory>();
            AppendSharedAdvisories(
                model, kv, mode, effSlots, effCtx,
                gpuVramMb.Value, reqVramMb.Value, reqCommitMb.Value,
                commitLimitMb, commitAvailMb, physTotalMb, advisories, pagefileSystemManaged);

            return new FitCheckResult {
                Object = objType,
                Fit = fit,
                GpuVramMb = gpuVramMb.Value,
                RequiredVramMb = reqVramMb.Value,
                VmmReservedVaMb = vmmMb ?? (request != null ? CeilClampNonNegToInt(request.VmmReservedVaMb) : 0),
                HpcBudgetMb = hpcMb ?? (request != null ? CeilClampNonNegToInt(request.HpcBudgetMb) : (int)DefaultHpcBudgetMb),
                RequiredCommitMb = reqCommitMb.Value,
                CommitLimitMb = commitLimitMb,
                CommitAvailMb = commitAvailMb,
                PagefileSystemManaged = pagefileSystemManaged,
                Formula = formula,
                Slots = effSlots,
                Ctx = effCtx,
                Kv = kv,
                Mode = mode,
                Model = model,
                PleVramMode = pleVram,
                HostMappedPleMiB = hostPleMib,
                Warnings = warnings,
                Remediation = remediation,
                Advisories = advisories.ToArray(),
                Source = "server"
            };
        }

        static Uri ValidateBaseUri(Uri serverBaseUri)
        {
            if (serverBaseUri == null) throw new ArgumentNullException(nameof(serverBaseUri));
            if (!serverBaseUri.IsAbsoluteUri)
                throw new ArgumentException("Server base URI must be absolute.", nameof(serverBaseUri));
            bool okScheme = string.Equals(serverBaseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                            (string.Equals(serverBaseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && serverBaseUri.IsLoopback);
            if (!okScheme || !string.IsNullOrEmpty(serverBaseUri.UserInfo))
                throw new ArgumentException("Only https:// or loopback http:// server origins are allowed for /v1/fit.", nameof(serverBaseUri));
            return new Uri(serverBaseUri.GetLeftPart(UriPartial.Authority));
        }

        public async Task<FitCheckResult> CheckFitAsync(Uri serverBaseUri, FitCheckRequest request, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref disposed) != 0)
                throw new ObjectDisposedException(nameof(FitCheckerService));
            Uri origin = ValidateBaseUri(serverBaseUri);
            string relPath = BuildFitQueryPath(request);
            var target = new Uri(origin, relPath);

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                linked.CancelAfter(requestTimeout);
                using (var req = new HttpRequestMessage(HttpMethod.Get, target)) {
                    req.Headers.Accept.ParseAdd("application/json");
                    using (var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false)) {
                        string body = await ReadBoundedStringAsync(resp.Content, linked.Token).ConfigureAwait(false);
                        if (!resp.IsSuccessStatusCode) {
                            throw new HttpRequestException(
                                "/v1/fit returned HTTP " + (int)resp.StatusCode +
                                (string.IsNullOrWhiteSpace(body) ? "" : ": " + body.Substring(0, Math.Min(body.Length, 256))));
                        }
                        return ParseFitResponseJson(body, request);
                    }
                }
            }
        }

        public async Task<FitCheckResult> CheckFitWithFallbackAsync(
            Uri serverBaseUri,
            FitCheckRequest request,
            WindowsMemoryCommitSnapshot commitOverride = null,
            CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            try {
                if (serverBaseUri != null)
                    return await CheckFitAsync(serverBaseUri, request, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                var fallback = EvaluateLocal(request, commitOverride);
                fallback.RawError = ex.Message;
                return fallback;
            }
            return EvaluateLocal(request, commitOverride);
        }

        static async Task<string> ReadBoundedStringAsync(HttpContent content, CancellationToken ct)
        {
            if (content == null) return "";
            if (content.Headers.ContentLength.HasValue && content.Headers.ContentLength.Value > MaxResponseBytes)
                throw new InvalidDataException("/v1/fit response exceeds maximum allowed size.");
            using (var stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var ms = new MemoryStream()) {
                var buf = new byte[8192];
                int n;
                while ((n = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0) {
                    if (ms.Length + n > MaxResponseBytes)
                        throw new InvalidDataException("/v1/fit response exceeds maximum allowed size.");
                    ms.Write(buf, 0, n);
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            if (ownsClient) {
                try { httpClient.Dispose(); } catch { }
            }
        }
    }
}
