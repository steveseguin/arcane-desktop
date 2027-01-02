using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal sealed class WindowsEngineValidationResult
    {
        internal bool Valid { get; set; }
        internal string EngineDirectory { get; set; }
        internal string EngineExecutable { get; set; }
        internal string TokenizerExecutable { get; set; }
        internal string OneApiLayout { get; set; } // "2026.3+" | "2026.0-2026.2" | "missing"
        internal string AotTarget { get; set; }
        internal string[] StagedDlls { get; set; } = Array.Empty<string>();
        internal string[] MissingDlls { get; set; } = Array.Empty<string>();
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string Error { get; set; }
    }

    // Pure non-UI native Windows 11 engine runtime validator, discovery helper, and
    // universal_server.py launcher builder supporting BOTH oneAPI <=2026.2 and oneAPI 2026.3.0+.
    internal static class WindowsEngineRuntime
    {
        static readonly Regex SyclReleaseDllPattern = new Regex(@"^sycl[0-9]+\.dll$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static readonly string[] CoreRequiredDlls = {
            "libmmd.dll",
            "ur_win_proxy_loader.dll",
            "umf.dll",
            "libhwloc-15.dll"
        };

        internal const string OneApi20263UrDll = "ur_loader_shared.dll";
        internal static readonly string[] LegacyOneApiUrDlls = {
            "ur_adapter_level_zero.dll",
            "ur_adapter_level_zero_v2.dll"
        };

        static bool IsNonEmptyFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            try { return new FileInfo(path).Length > 0; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static WindowsEngineValidationResult ValidateEngineDirectory(
            string directory,
            bool requireTokenizer = false)
        {
            var result = new WindowsEngineValidationResult {
                EngineDirectory = directory ?? "",
                OneApiLayout = "missing"
            };
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) {
                result.Error = "Windows engine directory does not exist.";
                return result;
            }

            string fullDir = Path.GetFullPath(directory);
            result.EngineDirectory = fullDir;

            string arcaneExe = Path.Combine(fullDir, "arcane.exe");
            string legacyExe = Path.Combine(fullDir, "b70_engine.exe");
            if (IsNonEmptyFile(arcaneExe)) result.EngineExecutable = arcaneExe;
            else if (IsNonEmptyFile(legacyExe)) result.EngineExecutable = legacyExe;

            string tokExe = Path.Combine(fullDir, "arcane_tokenizer.exe");
            if (IsNonEmptyFile(tokExe)) result.TokenizerExecutable = tokExe;

            var staged = new List<string>();
            var missing = new List<string>();
            var warnings = new List<string>();

            // Release SYCL runtime DLL (e.g. sycl9.dll, never sycl9d.dll or sycl9-preview.dll).
            string[] syclDlls;
            try {
                syclDlls = Directory.GetFiles(fullDir, "sycl*.dll", SearchOption.TopDirectoryOnly)
                    .Where(p => SyclReleaseDllPattern.IsMatch(Path.GetFileName(p)) && IsNonEmptyFile(p))
                    .Select(Path.GetFileName)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            } catch (IOException) {
                syclDlls = Array.Empty<string>();
            } catch (UnauthorizedAccessException) {
                syclDlls = Array.Empty<string>();
            }

            if (syclDlls.Length == 0) missing.Add("sycl*.dll");
            else staged.AddRange(syclDlls);

            foreach (string dll in CoreRequiredDlls) {
                if (IsNonEmptyFile(Path.Combine(fullDir, dll))) staged.Add(dll);
                else missing.Add(dll);
            }

            bool has20263Ur = IsNonEmptyFile(Path.Combine(fullDir, OneApi20263UrDll));
            bool hasLegacyL0 = IsNonEmptyFile(Path.Combine(fullDir, LegacyOneApiUrDlls[0]));
            bool hasLegacyL0V2 = IsNonEmptyFile(Path.Combine(fullDir, LegacyOneApiUrDlls[1]));

            if (has20263Ur) {
                result.OneApiLayout = "2026.3+";
                staged.Add(OneApi20263UrDll);
                if (hasLegacyL0 || hasLegacyL0V2) {
                    warnings.Add("Stale legacy UR adapter DLL(s) detected alongside ur_loader_shared.dll; rebuild with -StageRuntime to clean them.");
                }
            } else if (hasLegacyL0 && hasLegacyL0V2) {
                result.OneApiLayout = "2026.0-2026.2";
                staged.AddRange(LegacyOneApiUrDlls);
            } else if (hasLegacyL0 || hasLegacyL0V2) {
                result.OneApiLayout = "missing";
                if (hasLegacyL0) staged.Add(LegacyOneApiUrDlls[0]);
                else missing.Add(LegacyOneApiUrDlls[0]);
                if (hasLegacyL0V2) staged.Add(LegacyOneApiUrDlls[1]);
                else missing.Add(LegacyOneApiUrDlls[1]);
            } else {
                result.OneApiLayout = "missing";
                missing.Add("ur_loader_shared.dll (oneAPI 2026.3+) or ur_adapter_level_zero.dll + ur_adapter_level_zero_v2.dll (oneAPI <=2026.2)");
            }

            // Optional provenance metadata written by arcane/scripts/build_windows.ps1.
            string provPath = Path.Combine(fullDir, "arcane-build-provenance.json");
            if (IsNonEmptyFile(provPath)) {
                try {
                    if (new FileInfo(provPath).Length <= 1024 * 1024) {
                        var meta = Json.Read(File.ReadAllText(provPath));
                        result.AotTarget = Json.Str(meta, "aot_target");
                    }
                } catch { }
            }

            result.StagedDlls = staged.ToArray();
            result.MissingDlls = missing.ToArray();
            result.Warnings = warnings.ToArray();

            if (string.IsNullOrEmpty(result.EngineExecutable)) {
                result.Error = "Missing arcane.exe / b70_engine.exe in " + fullDir;
                result.Valid = false;
                return result;
            }
            if (requireTokenizer && string.IsNullOrEmpty(result.TokenizerExecutable)) {
                result.Error = "Missing arcane_tokenizer.exe in " + fullDir;
                result.Valid = false;
                return result;
            }
            if (missing.Count > 0) {
                result.Error = "Missing Intel runtime DLL(s): " + string.Join(", ", missing);
                result.Valid = false;
                return result;
            }

            result.Valid = true;
            return result;
        }

        internal static string[] DiscoverCandidateEngineDirs(string installedExe = null, string repoRootHint = null)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string dir)
            {
                if (string.IsNullOrWhiteSpace(dir)) return;
                string full;
                try { full = Path.GetFullPath(dir); }
                catch { return; }
                if (!Directory.Exists(full) || !seen.Add(full)) return;
                if (IsNonEmptyFile(Path.Combine(full, "arcane.exe")) || IsNonEmptyFile(Path.Combine(full, "b70_engine.exe")))
                    found.Add(full);
            }

            if (!string.IsNullOrWhiteSpace(installedExe))
                TryAdd(Path.GetDirectoryName(installedExe));

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
                TryAdd(Path.Combine(localAppData, "Arcane Engine"));

            if (!string.IsNullOrWhiteSpace(repoRootHint)) {
                TryAdd(Path.Combine(repoRootHint, "arcane", "build", "windows-intel_gpu_bmg_g31"));
                TryAdd(Path.Combine(repoRootHint, "arcane", "build", "windows-intel_gpu_bmg_g21"));
                TryAdd(Path.Combine(repoRootHint, "arcane", "build", "windows-xe-lpg"));
            }

            return found.ToArray();
        }

        static string QuoteArg(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            if (!value.Any(c => char.IsWhiteSpace(c) || c == '"')) return value;
            return AppConnection.Quote(value);
        }

        static void RejectControlChars(string value, string paramName)
        {
            if (value.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
                throw new ArgumentException("Argument contains illegal control characters.", paramName);
        }

        // Validates and formats 1..8 distinct non-negative GPU indices for universal_server.py --cards.
        internal static string FormatCardsArg(IEnumerable<int> cards)
        {
            if (cards == null)
                throw new ArgumentNullException(nameof(cards));
            var list = cards.ToArray();
            if (list.Length < 1 || list.Length > 8)
                throw new ArgumentOutOfRangeException(nameof(cards), "Card list must contain between 1 and 8 GPU indices.");
            var seen = new HashSet<int>();
            for (int i = 0; i < list.Length; i++) {
                if (list[i] < 0)
                    throw new ArgumentOutOfRangeException(nameof(cards), "Card index must be >= 0 (got " + list[i] + ").");
                if (!seen.Add(list[i]))
                    throw new ArgumentException("Duplicate GPU card index in --cards list: " + list[i] + ".", nameof(cards));
            }
            return string.Join(",", list.Select(c => c.ToString(CultureInfo.InvariantCulture)));
        }

        // Builds a ProcessStartInfo for launching universal_server.py with a native Windows arcane.exe.
        // Defaults to `python -B` (and supports isolated `-I -B` post-Wave HF-1 5df011971e).
        // Pass `cards` for explicit multi-card TP/EP launches (--cards 0,1,...).
        internal static ProcessStartInfo BuildUniversalServerLaunch(
            string pythonExecutable,
            string universalServerPy,
            string engineExe,
            string modelPath,
            int port = 8001,
            int contextLength = 32768,
            int card = 0,
            string kvDtype = null,
            Catalog preset = null,
            bool isolatedMode = false,
            bool validatePaths = true,
            IEnumerable<string> loraSpecs = null,
            IEnumerable<int> cards = null)
        {
            if (string.IsNullOrWhiteSpace(pythonExecutable))
                throw new ArgumentException("Python executable is required.", nameof(pythonExecutable));
            if (string.IsNullOrWhiteSpace(universalServerPy))
                throw new ArgumentException("universal_server.py path is required.", nameof(universalServerPy));
            if (string.IsNullOrWhiteSpace(engineExe))
                throw new ArgumentException("Engine executable path is required.", nameof(engineExe));
            if (string.IsNullOrWhiteSpace(modelPath))
                throw new ArgumentException("Model GGUF path is required.", nameof(modelPath));
            RejectControlChars(pythonExecutable, nameof(pythonExecutable));
            RejectControlChars(universalServerPy, nameof(universalServerPy));
            RejectControlChars(engineExe, nameof(engineExe));
            RejectControlChars(modelPath, nameof(modelPath));
            if (!string.IsNullOrEmpty(kvDtype))
                RejectControlChars(kvDtype, nameof(kvDtype));
            if (port < 1 || port > 65535)
                throw new ArgumentOutOfRangeException(nameof(port), "Port must be in 1..65535.");
            if (contextLength < 256)
                throw new ArgumentOutOfRangeException(nameof(contextLength), "Context length must be >= 256.");
            string cardsArg;
            if (cards != null) {
                cardsArg = FormatCardsArg(cards);
            } else {
                if (card < 0)
                    throw new ArgumentOutOfRangeException(nameof(card), "Card index must be >= 0.");
                cardsArg = card.ToString(CultureInfo.InvariantCulture);
            }

            string fullServer = Path.GetFullPath(universalServerPy);
            string fullEngine = Path.GetFullPath(engineExe);
            string fullModel = Path.GetFullPath(modelPath);
            string engineDir = Path.GetDirectoryName(fullEngine);

            if (validatePaths) {
                if (!File.Exists(fullServer))
                    throw new FileNotFoundException("universal_server.py not found.", fullServer);
                if (!File.Exists(fullModel))
                    throw new FileNotFoundException("Model file not found.", fullModel);
                var validation = ValidateEngineDirectory(engineDir);
                if (!validation.Valid)
                    throw new InvalidOperationException(validation.Error);
            }

            bool isNemochonk = preset != null && string.Equals(preset.Arch, "nemochonk", StringComparison.OrdinalIgnoreCase);
            string effectiveKv = string.IsNullOrWhiteSpace(kvDtype)
                ? (isNemochonk ? "f16" : (preset?.RecommendedKv ?? "q8_0"))
                : kvDtype.Trim();
            if (isNemochonk) {
                if (!string.Equals(effectiveKv, "f16", StringComparison.OrdinalIgnoreCase)) {
                    throw new ArgumentException(
                        "Model preset '" + preset.Name + "' (arch 'nemochonk') only supports --kv f16 on the current native engine (requested '" +
                        effectiveKv + "').", nameof(kvDtype));
                }
                effectiveKv = "f16";
            }

            var args = new List<string>();
            if (isolatedMode) args.Add("-I");
            args.Add("-B");
            args.Add(QuoteArg(fullServer));
            args.Add("--engine");
            args.Add(QuoteArg(fullEngine));
            args.Add("--model");
            args.Add(QuoteArg(fullModel));
            args.Add("--host");
            args.Add("127.0.0.1");
            args.Add("--port");
            args.Add(port.ToString(CultureInfo.InvariantCulture));
            args.Add("--cards");
            args.Add(cardsArg);
            args.Add("--ctx");
            args.Add(contextLength.ToString(CultureInfo.InvariantCulture));
            args.Add("--kv");
            args.Add(QuoteArg(effectiveKv));

            if (loraSpecs != null) {
                foreach (string rawSpec in loraSpecs) {
                    var parsed = LoraAdapterSpec.Parse(rawSpec);
                    args.Add("--lora");
                    args.Add(QuoteArg(parsed.ToCliValue()));
                }
            }

            var psi = new ProcessStartInfo {
                FileName = pythonExecutable.Trim(),
                Arguments = string.Join(" ", args),
                WorkingDirectory = engineDir ?? Path.GetDirectoryName(fullServer),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            if (preset != null) {
                foreach (var kv in preset.RecommendedServerEnv())
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
            }
            return psi;
        }
    }
}
