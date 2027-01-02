// Pure C# 7.3 / .NET Framework 4.8 port of u9_arcane_rename_win11_kit (MIT-0).
// Track W12 / U9: Canonical ARCANE_* Env Registry, Thread-Safe Warn-Once B70_* Legacy Fallback,
// Legacy CLI Alias Deprecation Notice, BOM-Aware UTF-8/UTF-16 Decoder (UTF-32 & NUL Rejection),
// and Static Env Linter for Python, C/C++, and Shell trees.
//
// Zero external dependencies, pure managed C# 7.3.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal static class U9Constants
    {
        internal const string ArcanePrefix = ArcaneEnvironmentCompat.ArcanePrefix;
        internal const string LegacyPrefix = ArcaneEnvironmentCompat.LegacyB70Prefix;
        internal const string QuietEnvVar = ArcaneEnvironmentCompat.QuietDeprecationsCanonical;
        internal const string SchemaVersion = "1.0";
        internal const string Phase = "phase1-dual-compat";

        internal static readonly HashSet<string> TrueValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "1", "true", "yes", "on"
        };

        internal static readonly HashSet<string> FalseValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "0", "false", "no", "off"
        };

        internal static readonly HashSet<string> PythonExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".py", ".pyi"
        };

        internal static readonly HashSet<string> CppExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".c", ".cc", ".cpp", ".cxx", ".h", ".hh", ".hpp", ".hxx", ".inl"
        };

        internal static readonly HashSet<string> ShellExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".sh", ".bash", ".zsh", ".ksh"
        };

        internal static readonly HashSet<string> DefaultExcludedDirs = new HashSet<string>(StringComparer.Ordinal) {
            ".git", "__pycache__", "node_modules", ".venv", "venv", "build", "dist"
        };

        internal static readonly HashSet<string> FrozenEvidenceDirs = new HashSet<string>(StringComparer.Ordinal) {
            "results", "experiments", "drafts"
        };

        internal static readonly HashSet<string> HelperFuncNames = new HashSet<string>(StringComparer.Ordinal) {
            "get_arcane_env", "get_arcane_env_bool", "get_arcane_env_int", "get_arcane_env_with_source"
        };
    }

    internal sealed class U9EnvVarEntry
    {
        internal string Name { get; set; } = "";
        internal string Suffix { get; set; } = "";
        internal string VarType { get; set; } = "string";
        internal string DefaultValue { get; set; } = "";
        internal string SafetyClass { get; set; } = "safe";
        internal string Status { get; set; } = "active";
        internal string DeprecatedAliasOf { get; set; }
        internal string SunsetRelease { get; set; }
        internal string[] LegacyAliases { get; set; } = Array.Empty<string>();
        internal string[] AllowedValues { get; set; } = Array.Empty<string>();
        internal string Description { get; set; } = "";
    }

    internal sealed class U9EnvRegistry
    {
        internal string SchemaVersion { get; set; } = U9Constants.SchemaVersion;
        internal string Phase { get; set; } = U9Constants.Phase;
        internal string CanonicalPrefix { get; set; } = U9Constants.ArcanePrefix;
        internal string LegacyPrefix { get; set; } = U9Constants.LegacyPrefix;
        internal string QuietEnvVar { get; set; } = U9Constants.QuietEnvVar;
        internal Dictionary<string, U9EnvVarEntry> Entries { get; set; } = new Dictionary<string, U9EnvVarEntry>(StringComparer.Ordinal);
        internal HashSet<string> CanonicalVars { get; set; } = new HashSet<string>(StringComparer.Ordinal);
        internal HashSet<string> CanonicalSuffixes { get; set; } = new HashSet<string>(StringComparer.Ordinal);
        internal Dictionary<string, string> LegacyAliases { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        internal void ValidateBidirectional()
        {
            foreach (var kv in Entries) {
                string name = kv.Key;
                U9EnvVarEntry meta = kv.Value;
                if (meta == null)
                    throw new FormatException("Registry entry '" + name + "' must not be null.");

                if (string.Equals(meta.Status, "active", StringComparison.Ordinal)) {
                    if (!name.StartsWith(U9Constants.ArcanePrefix, StringComparison.Ordinal))
                        throw new FormatException("Active registry entry '" + name + "' must start with '" + U9Constants.ArcanePrefix + "'.");
                    if (meta.LegacyAliases != null) {
                        for (int i = 0; i < meta.LegacyAliases.Length; i++) {
                            string alias = meta.LegacyAliases[i];
                            U9EnvVarEntry aliasMeta;
                            if (!Entries.TryGetValue(alias, out aliasMeta))
                                throw new FormatException("Active entry '" + name + "' lists missing legacy alias '" + alias + "'.");
                            if (!string.Equals(aliasMeta.DeprecatedAliasOf, name, StringComparison.Ordinal))
                                throw new FormatException("Legacy alias '" + alias + "' does not point back to '" + name + "'.");
                        }
                    }
                    if ((string.Equals(meta.SafetyClass, "experimental", StringComparison.Ordinal) ||
                         string.Equals(meta.SafetyClass, "performance", StringComparison.Ordinal)) &&
                        !string.Equals(meta.DefaultValue, "0", StringComparison.Ordinal)) {
                        throw new FormatException("Safety class '" + meta.SafetyClass + "' entry '" + name + "' must default to '0'.");
                    }
                } else if (string.Equals(meta.Status, "deprecated_alias", StringComparison.Ordinal)) {
                    if (string.IsNullOrEmpty(meta.DeprecatedAliasOf))
                        throw new FormatException("Registry alias '" + name + "' missing valid 'deprecated_alias_of'.");
                    U9EnvVarEntry target;
                    if (!Entries.TryGetValue(meta.DeprecatedAliasOf, out target) ||
                        !string.Equals(target.Status, "active", StringComparison.Ordinal)) {
                        throw new FormatException("Registry alias '" + name + "' points to missing or inactive target '" + meta.DeprecatedAliasOf + "'.");
                    }
                    if (target.LegacyAliases == null || !target.LegacyAliases.Contains(name, StringComparer.Ordinal))
                        throw new FormatException("Target '" + meta.DeprecatedAliasOf + "' missing reverse legacy_aliases entry for '" + name + "'.");
                    if (!string.Equals(meta.Suffix, target.Suffix, StringComparison.Ordinal))
                        throw new FormatException("Registry alias '" + name + "' suffix mismatch against target '" + meta.DeprecatedAliasOf + "'.");
                } else {
                    throw new FormatException("Registry entry '" + name + "' has unknown status '" + meta.Status + "'.");
                }
            }
        }
    }

    internal sealed class U9EnvResolveResult
    {
        internal string Value { get; set; }
        internal string SourceKey { get; set; }
        internal bool UsedLegacy { get; set; }
        internal bool WarningEmitted { get; set; }
        internal string WarningMessage { get; set; }
    }

    internal sealed class U9LintFinding
    {
        internal string RuleId { get; set; } = "";
        internal string Severity { get; set; } = "error";
        internal string File { get; set; } = "";
        internal int Line { get; set; }
        internal int Column { get; set; }
        internal string EnvVar { get; set; } = "";
        internal string Message { get; set; } = "";
    }

    internal sealed class U9AuditReport
    {
        internal int FilesScanned { get; set; }
        internal U9LintFinding[] Findings { get; set; } = Array.Empty<U9LintFinding>();
    }

    internal sealed class U9ArcaneEnvRenameService
    {
        static readonly Regex RawB70Regex = new Regex(@"^B70_[A-Za-z0-9_]+$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex CppGetenvRegex = new Regex(
            @"(?<![A-Za-z0-9_.>])(?:std::|::)?(?:secure_)?getenv\s*\(\s*(?:R""([^\s()\\]{0,16})\((B70_[A-Za-z0-9_]*)\)\1""|""(B70_[A-Za-z0-9_]*)"")",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex CppDupenvRegex = new Regex(
            @"(?<![A-Za-z0-9_.>])_dupenv_s\s*\(\s*[^,]+,\s*[^,]+,\s*""(B70_[A-Za-z0-9_]*)""",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex CppHelperRegex = new Regex(
            @"(?<![A-Za-z0-9_.>])(?:(?:arcane::env::|::arcane::env::)?(?:get_arcane_env_with_source|get_arcane_env_bool|get_arcane_env_int|get_arcane_env))\s*\(\s*""([A-Za-z0-9_]+)""",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ShCompliantFallbackRegex = new Regex(
            @"\$\{ARCANE_([A-Za-z0-9_]+):?-\$\{B70_\1(?:[:\-+][^}]*)?\}\}",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ShB70BracedRegex = new Regex(
            @"\$\{!?(B70_[A-Za-z0-9_]+)(?=[:\-+=?}/%]|\})",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ShB70SimpleRegex = new Regex(
            @"\$(B70_[A-Za-z0-9_]+)(?![A-Za-z0-9_])",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ShPrintenvRegex = new Regex(
            @"(?<![A-Za-z0-9_-])printenv\s+(?:-[0-9a-zA-Z]+\s+)*[""']?(B70_[A-Za-z0-9_]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex PyImportOsRegex = new Regex(
            @"\bimport\s+([^;\r\n#]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex PyFromOsImportRegex = new Regex(
            @"\bfrom\s+os\s+import\s+([^\r\n;#]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal U9EnvRegistry Registry { get; }

        internal U9ArcaneEnvRenameService(U9EnvRegistry registry = null)
        {
            Registry = registry ?? BuildDefaultRegistry();
        }

        // ---------------------------------------------------------------------
        // Embedded Canonical Registry (matches env_registry.json verbatim)
        // ---------------------------------------------------------------------

        static void AddPair(
            U9EnvRegistry reg,
            string suffix,
            string varType,
            string defaultValue,
            string safetyClass,
            string description,
            string legacyDescription = null)
        {
            string canon = U9Constants.ArcanePrefix + suffix;
            string legacy = U9Constants.LegacyPrefix + suffix;
            reg.Entries[canon] = new U9EnvVarEntry {
                Name = canon,
                Suffix = suffix,
                VarType = varType,
                DefaultValue = defaultValue,
                SafetyClass = safetyClass,
                Status = "active",
                LegacyAliases = new[] { legacy },
                Description = description
            };
            reg.Entries[legacy] = new U9EnvVarEntry {
                Name = legacy,
                Suffix = suffix,
                VarType = varType,
                DefaultValue = defaultValue,
                SafetyClass = safetyClass,
                Status = "deprecated_alias",
                DeprecatedAliasOf = canon,
                SunsetRelease = "v3.0",
                Description = legacyDescription ?? ("Deprecated Phase 1-2 compatibility alias for " + canon + ".")
            };
            reg.CanonicalVars.Add(canon);
            reg.CanonicalSuffixes.Add(suffix);
            reg.LegacyAliases[legacy] = canon;
        }

        static void AddCanonicalOnly(
            U9EnvRegistry reg,
            string suffix,
            string varType,
            string defaultValue,
            string safetyClass,
            string description,
            string[] allowedValues = null)
        {
            string canon = U9Constants.ArcanePrefix + suffix;
            reg.Entries[canon] = new U9EnvVarEntry {
                Name = canon,
                Suffix = suffix,
                VarType = varType,
                DefaultValue = defaultValue,
                SafetyClass = safetyClass,
                Status = "active",
                LegacyAliases = Array.Empty<string>(),
                AllowedValues = allowedValues ?? Array.Empty<string>(),
                Description = description
            };
            reg.CanonicalVars.Add(canon);
            reg.CanonicalSuffixes.Add(suffix);
        }

        internal static U9EnvRegistry BuildDefaultRegistry()
        {
            var reg = new U9EnvRegistry();
            AddPair(reg, "PROF", "bool", "0", "diagnostic",
                "Enable per-stage profiling breakdown logs (keep 0 for ABBA timing).");
            AddPair(reg, "HOST_CACHE_MB", "int", "0", "safe",
                "Optional host-RAM KV/weight cache budget in MiB (0 disables override).");
            AddPair(reg, "INK_WIDE_KV_Q4", "bool", "0", "experimental",
                "Enable wide Q4 KV cache path for Ink models (default off).");
            AddPair(reg, "TP_P2P_HC_FUSED", "bool", "0", "performance",
                "Enable fused P2P hyper-connection TP collective path (default off).");
            AddPair(reg, "DF2_ATTN_FAST", "bool", "0", "experimental",
                "Enable DF2 fast attention kernel override (default safely off).");
            AddPair(reg, "DSV41_EP_FUSED_HC_COMBINE", "bool", "0", "performance",
                "Enable fused EP hyper-connection combine kernel for DSv4.1 (default off).");
            AddPair(reg, "DSV41_EP6_PARALLEL_DISPATCH", "bool", "0", "experimental",
                "Enable experimental EP6 parallel dispatch path (default safely off).");
            AddPair(reg, "OFFLINE", "bool", "0", "safe",
                "Disallow outbound network fetches and require local model/cache assets.");
            AddCanonicalOnly(reg, "LOG_LEVEL", "enum", "info", "safe",
                "Canonical runtime log verbosity level.",
                new[] { "debug", "info", "warn", "error" });
            AddCanonicalOnly(reg, "QUIET_DEPRECATIONS", "bool", "0", "safe",
                "Set to 1 to suppress one-time stderr deprecation notices for legacy B70_* env vars and b70 CLI alias.");
            reg.ValidateBidirectional();
            return reg;
        }

        internal static U9EnvRegistry LoadRegistryFromFile(string path)
        {
            string text = DecodeTextBytes(File.ReadAllBytes(path), strict: true);
            return LoadRegistryFromJson(text);
        }

        internal static U9EnvRegistry LoadRegistryFromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new FormatException("Registry JSON must not be empty.");
            object parsed;
            try {
                parsed = Json.Read(json);
            } catch (Exception ex) {
                throw new FormatException("Invalid registry JSON: " + ex.Message);
            }
            var root = parsed as IDictionary<string, object>;
            if (root == null)
                throw new FormatException("Invalid registry: expected top-level object with 'variables' map.");
            object varsObj;
            if (!root.TryGetValue("variables", out varsObj) || !(varsObj is IDictionary<string, object> varsMap))
                throw new FormatException("Invalid registry: expected top-level object with 'variables' map.");

            var reg = new U9EnvRegistry {
                SchemaVersion = (Json.Str(root, "schema_version")) ?? U9Constants.SchemaVersion,
                Phase = (Json.Str(root, "phase")) ?? U9Constants.Phase,
                CanonicalPrefix = (Json.Str(root, "canonical_prefix")) ?? U9Constants.ArcanePrefix,
                LegacyPrefix = (Json.Str(root, "legacy_prefix")) ?? U9Constants.LegacyPrefix,
                QuietEnvVar = (Json.Str(root, "quiet_env_var")) ?? U9Constants.QuietEnvVar
            };

            foreach (var kv in varsMap) {
                var meta = kv.Value as IDictionary<string, object>;
                if (meta == null)
                    throw new FormatException("Registry entry '" + kv.Key + "' must be an object.");
                string status = meta.ContainsKey("status") ? (meta["status"] as string ?? "") : "active";
                string suffix = Json.Str(meta, "suffix") ?? "";
                string aliasOf = Json.Str(meta, "deprecated_alias_of");
                var legacyList = new List<string>();
                object laObj = Json.Get(meta, "legacy_aliases");
                if (laObj is object[] laArr) {
                    for (int i = 0; i < laArr.Length; i++) {
                        if (laArr[i] is string ls) legacyList.Add(ls);
                    }
                }
                var allowedList = new List<string>();
                object avObj = Json.Get(meta, "allowed_values");
                if (avObj is object[] avArr) {
                    for (int i = 0; i < avArr.Length; i++) {
                        if (avArr[i] is string av) allowedList.Add(av);
                    }
                }

                var entry = new U9EnvVarEntry {
                    Name = kv.Key,
                    Suffix = suffix,
                    VarType = Json.Str(meta, "type") ?? "string",
                    DefaultValue = Json.Str(meta, "default") ?? "",
                    SafetyClass = Json.Str(meta, "safety_class") ?? "safe",
                    Status = status,
                    DeprecatedAliasOf = aliasOf,
                    SunsetRelease = Json.Str(meta, "sunset_release"),
                    LegacyAliases = legacyList.ToArray(),
                    AllowedValues = allowedList.ToArray(),
                    Description = Json.Str(meta, "description") ?? ""
                };
                reg.Entries[kv.Key] = entry;

                if (string.Equals(status, "active", StringComparison.Ordinal)) {
                    reg.CanonicalVars.Add(kv.Key);
                    if (!string.IsNullOrEmpty(suffix) &&
                        string.Equals(kv.Key, U9Constants.ArcanePrefix + suffix, StringComparison.Ordinal)) {
                        reg.CanonicalSuffixes.Add(suffix);
                    }
                } else if (string.Equals(status, "deprecated_alias", StringComparison.Ordinal)) {
                    if (string.IsNullOrEmpty(aliasOf))
                        throw new FormatException("Registry alias '" + kv.Key + "' missing valid 'deprecated_alias_of'.");
                    reg.LegacyAliases[kv.Key] = aliasOf;
                } else {
                    throw new FormatException("Registry entry '" + kv.Key + "' has unknown status '" + status + "'.");
                }
            }

            foreach (var kv in reg.LegacyAliases) {
                if (!reg.CanonicalVars.Contains(kv.Value))
                    throw new FormatException("Registry alias '" + kv.Key + "' points to missing or inactive target '" + kv.Value + "'.");
            }
            reg.ValidateBidirectional();
            return reg;
        }

        // ---------------------------------------------------------------------
        // Warn-Once Canonical-First Env Resolver
        // ---------------------------------------------------------------------

        internal static string NormalizeSuffix(string suffix)
        {
            if (string.IsNullOrEmpty(suffix))
                throw new ArgumentException("Environment variable suffix must be a non-empty string.", nameof(suffix));
            if (suffix.StartsWith(U9Constants.ArcanePrefix, StringComparison.Ordinal) ||
                suffix.StartsWith(U9Constants.LegacyPrefix, StringComparison.Ordinal)) {
                throw new ArgumentException(
                    "Pass bare suffix without '" + U9Constants.ArcanePrefix + "' or '" + U9Constants.LegacyPrefix +
                    "' prefix, got '" + suffix + "'.",
                    nameof(suffix));
            }
            return suffix;
        }

        internal static bool ArgvRequestsJson(IList<string> argv)
        {
            return ArcaneEnvironmentCompat.IsJsonArgTruthy(argv == null ? null : argv.ToArray());
        }

        internal static bool IsDeprecationQuiet(
            bool quiet = false,
            IList<string> argv = null,
            Func<string, string> envProvider = null)
        {
            return ArcaneEnvironmentCompat.IsDeprecationQuiet(quiet, argv == null ? null : argv.ToArray(), envProvider);
        }

        internal U9EnvResolveResult Resolve(
            string suffix,
            Func<string, string> envProvider = null,
            string fallback = null,
            bool quiet = false,
            IList<string> argv = null,
            TextWriter warnStream = null)
        {
            string cleanSuffix = NormalizeSuffix(suffix);
            string[] argArr = argv == null ? null : argv.ToArray();
            TextWriter capture = null;
            StringWriter probe = null;
            bool emitted = false;
            string warningMsg = null;

            // Delegate single-source-of-truth lookup and once-per-key suppression to ArcaneEnvironmentCompat.
            if (warnStream != null) {
                probe = new StringWriter(CultureInfo.InvariantCulture);
                capture = probe;
            }
            EnvironmentLookupResult rawRes = ArcaneEnvironmentCompat.LookupStrictSuffix(
                cleanSuffix,
                fallback,
                quiet,
                argArr,
                envProvider,
                capture);
            if (probe != null) {
                string captured = probe.ToString();
                if (captured.Length > 0) {
                    emitted = true;
                    warningMsg = captured.TrimEnd('\r', '\n');
                    string toWrite = captured;
                    if (warnStream.Encoding != null) {
                        try {
                            warnStream.Encoding.GetByteCount(toWrite);
                        } catch (EncoderFallbackException) {
                            var sb = new StringBuilder(toWrite.Length);
                            for (int i = 0; i < toWrite.Length; i++)
                                sb.Append(toWrite[i] <= 0x7F ? toWrite[i] : '?');
                            toWrite = sb.ToString();
                        }
                    }
                    try {
                        warnStream.Write(toWrite);
                    } catch (EncoderFallbackException) {
                        var sb = new StringBuilder(toWrite.Length);
                        for (int i = 0; i < toWrite.Length; i++)
                            sb.Append(toWrite[i] <= 0x7F ? toWrite[i] : '?');
                        warnStream.Write(sb.ToString());
                    }
                }
            } else if (rawRes.UsedLegacyFallback && !IsDeprecationQuiet(quiet, argArr, envProvider)) {
                warningMsg = "[DEPRECATED] " + rawRes.LegacyName + " is deprecated; use " + rawRes.CanonicalName + " instead.";
            }

            return new U9EnvResolveResult {
                Value = rawRes.Value,
                SourceKey = rawRes.MatchedVariable,
                UsedLegacy = rawRes.UsedLegacyFallback,
                WarningEmitted = emitted,
                WarningMessage = warningMsg
            };
        }

        internal string Get(
            string suffix,
            Func<string, string> envProvider = null,
            string fallback = null,
            bool quiet = false,
            IList<string> argv = null,
            TextWriter warnStream = null)
        {
            return Resolve(suffix, envProvider, fallback, quiet, argv, warnStream).Value;
        }

        internal bool GetBool(
            string suffix,
            Func<string, string> envProvider = null,
            bool fallback = false,
            bool quiet = false,
            IList<string> argv = null,
            TextWriter warnStream = null)
        {
            U9EnvResolveResult res = Resolve(suffix, envProvider, null, quiet, argv, warnStream);
            if (res.Value == null)
                return fallback;
            string norm = res.Value.Trim();
            if (U9Constants.TrueValues.Contains(norm)) return true;
            if (U9Constants.FalseValues.Contains(norm)) return false;
            throw new FormatException("Invalid boolean value for " + res.SourceKey + ": '" + res.Value + "'");
        }

        internal int? GetInt(
            string suffix,
            Func<string, string> envProvider = null,
            int? fallback = null,
            int? minValue = null,
            int? maxValue = null,
            bool quiet = false,
            IList<string> argv = null,
            TextWriter warnStream = null)
        {
            U9EnvResolveResult res = Resolve(suffix, envProvider, null, quiet, argv, warnStream);
            if (res.Value == null)
                return fallback;
            int parsed;
            if (!int.TryParse(res.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                throw new FormatException("Invalid integer value for " + res.SourceKey + ": '" + res.Value + "'");
            if (minValue.HasValue && parsed < minValue.Value)
                throw new ArgumentOutOfRangeException(suffix, "Value for " + res.SourceKey + " (" + parsed + ") is below minimum " + minValue.Value);
            if (maxValue.HasValue && parsed > maxValue.Value)
                throw new ArgumentOutOfRangeException(suffix, "Value for " + res.SourceKey + " (" + parsed + ") exceeds maximum " + maxValue.Value);
            return parsed;
        }

        internal bool WarnLegacyCliInvocation(
            string legacyName = "b70",
            string canonicalName = "arcane",
            string sunset = "v2.14",
            bool quiet = false,
            IList<string> argv = null,
            Func<string, string> envProvider = null,
            TextWriter warnStream = null)
        {
            return ArcaneEnvironmentCompat.WarnLegacyCliInvocation(
                legacyName,
                canonicalName,
                sunset,
                quiet,
                argv == null ? null : argv.ToArray(),
                envProvider,
                warnStream);
        }

        internal void ResetWarnings()
        {
            ArcaneEnvironmentCompat.ResetDeprecationWarnings();
        }

        // ---------------------------------------------------------------------
        // BOM-Aware Decoder (UTF-8 / UTF-8-SIG / UTF-16LE / UTF-16BE; rejects UTF-32)
        // ---------------------------------------------------------------------

        internal static string DecodeTextBytes(byte[] data, bool strict = true)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            // Check and reject UTF-32 FIRST because UTF-32LE shares leading FF FE with UTF-16LE.
            if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xFE && data[2] == 0x00 && data[3] == 0x00)
                throw new FormatException("Unsupported UTF-32LE BOM detected.");
            if (data.Length >= 4 && data[0] == 0x00 && data[1] == 0x00 && data[2] == 0xFE && data[3] == 0xFF)
                throw new FormatException("Unsupported UTF-32BE BOM detected.");

            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) {
                int bodyLen = data.Length - 2;
                if (strict && (bodyLen % 2) != 0)
                    throw new FormatException("Truncated odd-byte UTF-16LE payload.");
                bodyLen -= (bodyLen % 2);
                return new UnicodeEncoding(false, false, strict).GetString(data, 2, bodyLen);
            }
            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) {
                int bodyLen = data.Length - 2;
                if (strict && (bodyLen % 2) != 0)
                    throw new FormatException("Truncated odd-byte UTF-16BE payload.");
                bodyLen -= (bodyLen % 2);
                return new UnicodeEncoding(true, false, strict).GetString(data, 2, bodyLen);
            }
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                return new UTF8Encoding(false, strict).GetString(data, 3, data.Length - 3);
            return new UTF8Encoding(false, strict).GetString(data, 0, data.Length);
        }

        internal static bool IsWithinDirectory(string child, string parent)
        {
            return H7TwoLaneP2pService.IsPathWithin(parent, child);
        }

        internal static string DetectLanguage(string path, byte[] headBytes = null)
        {
            string ext = Path.GetExtension(path ?? "");
            if (U9Constants.PythonExts.Contains(ext)) return "python";
            if (U9Constants.CppExts.Contains(ext)) return "cpp";
            if (U9Constants.ShellExts.Contains(ext)) return "shell";
            if (!string.IsNullOrEmpty(ext)) return null;

            byte[] head = headBytes;
            if (head == null && !string.IsNullOrEmpty(path) && File.Exists(path)) {
                try {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                        var buf = new byte[320];
                        int n = fs.Read(buf, 0, buf.Length);
                        head = new byte[n];
                        if (n > 0) Buffer.BlockCopy(buf, 0, head, 0, n);
                    }
                } catch (Exception) {
                    return null;
                }
            }
            if (head == null || head.Length == 0) return null;
            if (head.Length >= 4 &&
                ((head[0] == 0xFF && head[1] == 0xFE && head[2] == 0x00 && head[3] == 0x00) ||
                 (head[0] == 0x00 && head[1] == 0x00 && head[2] == 0xFE && head[3] == 0xFF))) {
                return null;
            }
            string decoded;
            try {
                decoded = DecodeTextBytes(head, strict: false);
            } catch (Exception) {
                return null;
            }
            int nl = decoded.IndexOfAny(new[] { '\r', '\n' });
            string firstLine = nl >= 0 ? decoded.Substring(0, nl) : decoded;
            if (firstLine.StartsWith("#!", StringComparison.Ordinal)) {
                if (firstLine.IndexOf("python", StringComparison.Ordinal) >= 0) return "python";
                if (firstLine.IndexOf("/sh", StringComparison.Ordinal) >= 0 ||
                    firstLine.IndexOf("bash", StringComparison.Ordinal) >= 0 ||
                    firstLine.IndexOf("zsh", StringComparison.Ordinal) >= 0 ||
                    firstLine.IndexOf("ksh", StringComparison.Ordinal) >= 0) {
                    return "shell";
                }
            }
            return null;
        }

        internal static bool ShouldExcludeRelativePath(
            string relativePath,
            IList<string> excludeGlobs = null,
            bool includeFrozen = false)
        {
            if (string.IsNullOrEmpty(relativePath)) return false;
            string norm = relativePath.Replace('\\', '/');
            string[] parts = norm.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length - 1; i++) {
                if (U9Constants.DefaultExcludedDirs.Contains(parts[i]))
                    return true;
                if (!includeFrozen && U9Constants.FrozenEvidenceDirs.Contains(parts[i]))
                    return true;
            }
            if (excludeGlobs != null) {
                string fileName = parts.Length > 0 ? parts[parts.Length - 1] : norm;
                for (int i = 0; i < excludeGlobs.Count; i++) {
                    string pat = excludeGlobs[i];
                    if (string.IsNullOrEmpty(pat)) continue;
                    string normPat = pat.Replace('\\', '/');
                    if (GlobMatch(norm, normPat) || GlobMatch(fileName, normPat))
                        return true;
                }
            }
            return false;
        }

        static bool GlobMatch(string text, string pattern)
        {
            string regexPat = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
            return Regex.IsMatch(text, regexPat, RegexOptions.CultureInvariant);
        }

        // ---------------------------------------------------------------------
        // Static Env Linter (Python, C/C++, Shell)
        // ---------------------------------------------------------------------

        internal static U9LintFinding[] AuditText(
            string language,
            string text,
            string filePath = "<memory>",
            U9EnvRegistry registry = null)
        {
            if (text == null) return Array.Empty<U9LintFinding>();
            string lang = (language ?? "").Trim().ToLowerInvariant();
            if (lang == "python" || lang == "py")
                return ScanPython(filePath, text, registry);
            if (lang == "cpp" || lang == "c++" || lang == "c")
                return ScanCpp(filePath, text, registry);
            if (lang == "shell" || lang == "sh" || lang == "bash")
                return ScanShell(filePath, text, registry);
            throw new ArgumentException("Unsupported audit language '" + language + "'.", nameof(language));
        }

        internal static U9LintFinding[] AuditLines(
            string language,
            IList<string> lines,
            string filePath = "<memory>",
            U9EnvRegistry registry = null)
        {
            string joined = lines == null ? "" : string.Join("\n", lines);
            return AuditText(language, joined, filePath, registry);
        }

        internal static U9LintFinding[] AuditBytes(
            string filePath,
            byte[] rawBytes,
            U9EnvRegistry registry = null,
            string languageOverride = null)
        {
            if (rawBytes == null) return Array.Empty<U9LintFinding>();
            string lang = languageOverride ?? DetectLanguage(filePath, rawBytes);
            if (lang == null) return Array.Empty<U9LintFinding>();

            string text;
            try {
                text = DecodeTextBytes(rawBytes, strict: false);
            } catch (FormatException ex) {
                return new[] {
                    new U9LintFinding {
                        RuleId = "B70-ENC001",
                        Severity = "warning",
                        File = filePath ?? "<memory>",
                        Line = 1,
                        Column = 1,
                        EnvVar = "",
                        Message = "Rejected unsupported encoding: " + ex.Message
                    }
                };
            }
            return AuditText(lang, text, filePath, registry);
        }

        internal U9AuditReport AuditDirectory(
            string rootDir,
            U9EnvRegistry registry = null,
            IList<string> excludeGlobs = null,
            bool includeFrozen = false)
        {
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir))
                throw new DirectoryNotFoundException("Target path does not exist: " + rootDir);
            U9EnvRegistry effReg = registry ?? Registry;
            string rootFull = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string[] allFiles = Directory.GetFiles(rootFull, "*", SearchOption.AllDirectories);
            Array.Sort(allFiles, StringComparer.Ordinal);

            int scanned = 0;
            var findings = new List<U9LintFinding>();
            for (int i = 0; i < allFiles.Length; i++) {
                string file = allFiles[i];
                if (!IsWithinDirectory(file, rootFull)) continue;
                string rel = file.Substring(rootFull.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (ShouldExcludeRelativePath(rel, excludeGlobs, includeFrozen)) continue;
                string lang = DetectLanguage(file);
                if (lang == null) continue;
                byte[] raw;
                try {
                    raw = File.ReadAllBytes(file);
                } catch (IOException) {
                    continue;
                }
                scanned++;
                findings.AddRange(AuditBytes(file, raw, effReg, lang));
            }
            findings.Sort((a, b) => {
                int c = string.CompareOrdinal(a.File, b.File);
                if (c != 0) return c;
                c = a.Line.CompareTo(b.Line);
                if (c != 0) return c;
                c = a.Column.CompareTo(b.Column);
                if (c != 0) return c;
                return string.CompareOrdinal(a.RuleId, b.RuleId);
            });
            return new U9AuditReport {
                FilesScanned = scanned,
                Findings = findings.ToArray()
            };
        }

        static List<int> BuildLineStarts(string text)
        {
            var starts = new List<int> { 0 };
            int idx = text.IndexOf('\n');
            while (idx >= 0) {
                starts.Add(idx + 1);
                idx = text.IndexOf('\n', idx + 1);
            }
            return starts;
        }

        static void OffsetToLineCol(List<int> starts, int offset, out int line, out int col)
        {
            int pos = starts.BinarySearch(offset);
            int idx = pos >= 0 ? pos : (~pos - 1);
            if (idx < 0) idx = 0;
            line = idx + 1;
            col = (offset - starts[idx]) + 1;
        }

        static void CheckRegistryForB70(
            List<U9LintFinding> findings,
            U9EnvRegistry registry,
            string filePath,
            int line,
            int col,
            string envVar)
        {
            if (registry == null) return;
            if (!registry.LegacyAliases.ContainsKey(envVar)) {
                findings.Add(new U9LintFinding {
                    RuleId = "B70-REG001",
                    Severity = "error",
                    File = filePath,
                    Line = line,
                    Column = col,
                    EnvVar = envVar,
                    Message = "Legacy env var '" + envVar + "' is not registered as a deprecated alias in env_registry.json."
                });
            }
        }

        static void CheckRegistryForSuffix(
            List<U9LintFinding> findings,
            U9EnvRegistry registry,
            string filePath,
            int line,
            int col,
            string suffix)
        {
            if (registry == null) return;
            if (!registry.CanonicalSuffixes.Contains(suffix)) {
                findings.Add(new U9LintFinding {
                    RuleId = "B70-REG001",
                    Severity = "error",
                    File = filePath,
                    Line = line,
                    Column = col,
                    EnvVar = U9Constants.ArcanePrefix + suffix,
                    Message = "Suffix '" + suffix + "' ('" + U9Constants.ArcanePrefix + suffix + "') is not registered in env_registry.json."
                });
            }
        }

        // ------------------------- Python Linter -----------------------------

        static string StripPythonCommentsAndExtractStrings(string text, out List<Tuple<int, int, string>> strTokens)
        {
            // Returns code with comments and string contents masked to spaces (quotes retained),
            // and records every string literal (startOffset, endOffset, decodedContent).
            var sb = new StringBuilder(text.Length);
            strTokens = new List<Tuple<int, int, string>>();
            int n = text.Length;
            int i = 0;
            while (i < n) {
                char c = text[i];
                if (c == '#') {
                    while (i < n && text[i] != '\n') {
                        sb.Append(' ');
                        i++;
                    }
                    continue;
                }
                if (c == '"' || c == '\'') {
                    char q = c;
                    bool isTriple = (i + 2 < n && text[i + 1] == q && text[i + 2] == q);
                    int start = i;
                    int contentStart = start + (isTriple ? 3 : 1);
                    i = contentStart;
                    var content = new StringBuilder();
                    while (i < n) {
                        if (isTriple) {
                            if (i + 2 < n && text[i] == q && text[i + 1] == q && text[i + 2] == q) {
                                i += 3;
                                break;
                            }
                        } else {
                            if (text[i] == '\\' && i + 1 < n) {
                                content.Append(text[i + 1]);
                                i += 2;
                                continue;
                            }
                            if (text[i] == q) {
                                i++;
                                break;
                            }
                        }
                        content.Append(text[i]);
                        i++;
                    }
                    strTokens.Add(Tuple.Create(start, i, content.ToString()));
                    for (int k = start; k < i; k++)
                        sb.Append(text[k] == '\n' ? '\n' : ' ');
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        static bool HasPythonSyntaxIssue(string maskedCode)
        {
            int parens = 0, brackets = 0, braces = 0;
            for (int i = 0; i < maskedCode.Length; i++) {
                char c = maskedCode[i];
                if (c == '(') parens++;
                else if (c == ')') { parens--; if (parens < 0) return true; }
                else if (c == '[') brackets++;
                else if (c == ']') { brackets--; if (brackets < 0) return true; }
                else if (c == '{') braces++;
                else if (c == '}') { braces--; if (braces < 0) return true; }
            }
            if (parens != 0 || brackets != 0 || braces != 0) return true;
            if (Regex.IsMatch(maskedCode, @"\bdef\s+[A-Za-z_][A-Za-z0-9_]*\s*\(\s*:", RegexOptions.CultureInvariant))
                return true;
            return false;
        }

        internal static U9LintFinding[] ScanPython(string filePath, string text, U9EnvRegistry registry = null)
        {
            string f = filePath ?? "<memory>";
            if (text.IndexOf('\0') >= 0) {
                return new[] {
                    new U9LintFinding {
                        RuleId = "B70-PY000",
                        Severity = "warning",
                        File = f,
                        Line = 1,
                        Column = 1,
                        EnvVar = "",
                        Message = "Failed to parse Python AST: source code string cannot contain null bytes"
                    }
                };
            }

            List<Tuple<int, int, string>> strTokens;
            string code = StripPythonCommentsAndExtractStrings(text, out strTokens);
            if (HasPythonSyntaxIssue(code)) {
                return new[] {
                    new U9LintFinding {
                        RuleId = "B70-PY000",
                        Severity = "warning",
                        File = f,
                        Line = 1,
                        Column = 1,
                        EnvVar = "",
                        Message = "Failed to parse Python AST: syntax error"
                    }
                };
            }

            var osAliases = new HashSet<string>(StringComparer.Ordinal);
            var environNames = new HashSet<string>(StringComparer.Ordinal);
            var getenvNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (Match m in PyImportOsRegex.Matches(code)) {
                string list = m.Groups[1].Value;
                string[] parts = list.Split(',');
                for (int i = 0; i < parts.Length; i++) {
                    var am = Regex.Match(parts[i].Trim(), @"^os(?:\s+as\s+([A-Za-z_][A-Za-z0-9_]*))?$", RegexOptions.CultureInvariant);
                    if (am.Success)
                        osAliases.Add(am.Groups[1].Success ? am.Groups[1].Value : "os");
                }
            }
            foreach (Match m in PyFromOsImportRegex.Matches(code)) {
                string list = m.Groups[1].Value;
                string[] parts = list.Split(',');
                for (int i = 0; i < parts.Length; i++) {
                    var am = Regex.Match(parts[i].Trim(), @"^([A-Za-z_][A-Za-z0-9_]*)(?:\s+as\s+([A-Za-z_][A-Za-z0-9_]*))?$", RegexOptions.CultureInvariant);
                    if (!am.Success) continue;
                    string sym = am.Groups[1].Value;
                    string local = am.Groups[2].Success ? am.Groups[2].Value : sym;
                    if (sym == "environ") environNames.Add(local);
                    else if (sym == "getenv" || sym == "getenvb") getenvNames.Add(local);
                }
            }

            var starts = BuildLineStarts(text);
            var findings = new List<U9LintFinding>();
            var envExprParts = new List<string>();
            foreach (string n in environNames) envExprParts.Add(Regex.Escape(n));
            foreach (string a in osAliases) envExprParts.Add(Regex.Escape(a) + @"\.environ");
            string envExprAlt = envExprParts.Count > 0 ? "(?:" + string.Join("|", envExprParts) + ")" : null;

            // Scan each string token with its exact surrounding code context.
            for (int ti = 0; ti < strTokens.Count; ti++) {
                var tok = strTokens[ti];
                int tokStart = tok.Item1;
                int tokEnd = tok.Item2;
                string key = tok.Item3;
                if (string.IsNullOrEmpty(key)) continue;

                // Optional b"..." bytes literal prefix
                int prefixStart = tokStart;
                if (prefixStart > 0 && (code[prefixStart - 1] == 'b' || code[prefixStart - 1] == 'B'))
                    prefixStart--;

                string before = code.Substring(0, prefixStart).TrimEnd();
                string after = tokEnd < code.Length ? code.Substring(tokEnd) : "";
                string afterTrim = after.TrimStart();

                bool matched = false;
                int line, col;

                // 1) env["B70_..."]
                if (!matched && envExprAlt != null && RawB70Regex.IsMatch(key)) {
                    var subMatch = Regex.Match(before, @"(?<![A-Za-z0-9_.])(" + envExprAlt + @")\s*\[\s*$", RegexOptions.CultureInvariant);
                    if (subMatch.Success && afterTrim.StartsWith("]", StringComparison.Ordinal)) {
                        OffsetToLineCol(starts, subMatch.Index, out line, out col);
                        string suffix = key.Substring(4);
                        findings.Add(new U9LintFinding {
                            RuleId = "B70-PY001",
                            Severity = "error",
                            File = f,
                            Line = line,
                            Column = col,
                            EnvVar = key,
                            Message = "Raw os.environ['" + key + "'] bypasses get_arcane_env('" + suffix + "')."
                        });
                        CheckRegistryForB70(findings, registry, f, line, col, key);
                        matched = true;
                    }
                }

                // 2) "B70_..." in env / not in env
                if (!matched && envExprAlt != null && RawB70Regex.IsMatch(key)) {
                    var inMatch = Regex.Match(after, @"^\s+(?:not\s+)?in\s+" + envExprAlt + @"(?![A-Za-z0-9_.])", RegexOptions.CultureInvariant);
                    if (inMatch.Success) {
                        OffsetToLineCol(starts, prefixStart, out line, out col);
                        string suffix = key.Substring(4);
                        findings.Add(new U9LintFinding {
                            RuleId = "B70-PY003",
                            Severity = "error",
                            File = f,
                            Line = line,
                            Column = col,
                            EnvVar = key,
                            Message = "Raw membership test '" + key + "' in os.environ bypasses get_arcane_env('" + suffix + "')."
                        });
                        CheckRegistryForB70(findings, registry, f, line, col, key);
                        matched = true;
                    }
                }

                // 3) os.getenv("B70_...") / os.getenvb(b"B70_...") / alias("B70_...")
                if (!matched && RawB70Regex.IsMatch(key)) {
                    var geParts = new List<string>();
                    foreach (string g in getenvNames) geParts.Add(Regex.Escape(g));
                    foreach (string a in osAliases) geParts.Add(Regex.Escape(a) + @"\.getenvb?");
                    if (geParts.Count > 0) {
                        var geMatch = Regex.Match(
                            before,
                            @"(?<![A-Za-z0-9_.])(" + string.Join("|", geParts) + @")\s*\(\s*(?:(?:key|suffix)\s*=\s*)?$",
                            RegexOptions.CultureInvariant);
                        if (geMatch.Success) {
                            OffsetToLineCol(starts, geMatch.Index, out line, out col);
                            string suffix = key.Substring(4);
                            findings.Add(new U9LintFinding {
                                RuleId = "B70-PY001",
                                Severity = "error",
                                File = f,
                                Line = line,
                                Column = col,
                                EnvVar = key,
                                Message = "Raw os.getenv('" + key + "') bypasses get_arcane_env('" + suffix + "')."
                            });
                            CheckRegistryForB70(findings, registry, f, line, col, key);
                            matched = true;
                        }
                    }
                }

                // 4) env.get/pop/setdefault("B70_...")
                if (!matched && envExprAlt != null && RawB70Regex.IsMatch(key)) {
                    var mMatch = Regex.Match(
                        before,
                        @"(?<![A-Za-z0-9_.])(" + envExprAlt + @"\.(get|pop|setdefault))\s*\(\s*(?:key\s*=\s*)?$",
                        RegexOptions.CultureInvariant);
                    if (mMatch.Success) {
                        OffsetToLineCol(starts, mMatch.Index, out line, out col);
                        string attr = mMatch.Groups[2].Value;
                        string suffix = key.Substring(4);
                        findings.Add(new U9LintFinding {
                            RuleId = "B70-PY001",
                            Severity = "error",
                            File = f,
                            Line = line,
                            Column = col,
                            EnvVar = key,
                            Message = "Raw os.environ." + attr + "('" + key + "') bypasses get_arcane_env('" + suffix + "')."
                        });
                        CheckRegistryForB70(findings, registry, f, line, col, key);
                        matched = true;
                    }
                }

                // 5) get_arcane_env*(...)
                if (!matched) {
                    var hMatch = Regex.Match(
                        before,
                        @"(?<![A-Za-z0-9_])((?:[A-Za-z_][A-Za-z0-9_]*\.)?(?:get_arcane_env_with_source|get_arcane_env_bool|get_arcane_env_int|get_arcane_env))\s*\(\s*(?:(?:key|suffix)\s*=\s*)?$",
                        RegexOptions.CultureInvariant);
                    if (hMatch.Success) {
                        OffsetToLineCol(starts, hMatch.Index, out line, out col);
                        if (key.StartsWith(U9Constants.LegacyPrefix, StringComparison.Ordinal) ||
                            key.StartsWith(U9Constants.ArcanePrefix, StringComparison.Ordinal)) {
                            int under = key.IndexOf('_');
                            string bare = under >= 0 ? key.Substring(under + 1) : key;
                            findings.Add(new U9LintFinding {
                                RuleId = "B70-PY002",
                                Severity = "error",
                                File = f,
                                Line = line,
                                Column = col,
                                EnvVar = key,
                                Message = "Pass bare suffix '" + bare + "' instead of prefixed '" + key + "' to " + hMatch.Groups[1].Value + "()."
                            });
                        } else {
                            CheckRegistryForSuffix(findings, registry, f, line, col, key);
                        }
                    }
                }
            }

            findings.Sort((a, b) => {
                int c = a.Line.CompareTo(b.Line);
                if (c != 0) return c;
                c = a.Column.CompareTo(b.Column);
                if (c != 0) return c;
                return string.CompareOrdinal(a.RuleId, b.RuleId);
            });
            return findings.ToArray();
        }

        // ------------------------- C/C++ Linter ------------------------------

        static string StripCppCommentsPreserveLayout(string text)
        {
            var sb = new StringBuilder(text.Length);
            int n = text.Length;
            int i = 0;
            while (i < n) {
                char ch = text[i];
                char nxt = (i + 1 < n) ? text[i + 1] : '\0';

                // C++ raw string literal: R"delim(...)delim"
                if (ch == 'R' && nxt == '"') {
                    int openParen = text.IndexOf('(', i + 2);
                    if (openParen >= 0 && openParen - (i + 2) <= 16) {
                        string delim = text.Substring(i + 2, openParen - (i + 2));
                        if (delim.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '\\', ')' }) < 0) {
                            string endMarker = ")" + delim + "\"";
                            int endIdx = text.IndexOf(endMarker, openParen + 1, StringComparison.Ordinal);
                            if (endIdx >= 0) {
                                int endPos = endIdx + endMarker.Length;
                                sb.Append(text, i, endPos - i);
                                i = endPos;
                                continue;
                            }
                        }
                    }
                }

                if (ch == '"' || ch == '\'') {
                    char quote = ch;
                    int start = i;
                    i++;
                    while (i < n) {
                        if (text[i] == '\\' && i + 1 < n) {
                            i += 2;
                            continue;
                        }
                        if (text[i] == quote) {
                            i++;
                            break;
                        }
                        i++;
                    }
                    sb.Append(text, start, i - start);
                    continue;
                }

                if (ch == '/' && nxt == '/') {
                    sb.Append("  ");
                    i += 2;
                    while (i < n && text[i] != '\n') {
                        sb.Append(' ');
                        i++;
                    }
                    continue;
                }

                if (ch == '/' && nxt == '*') {
                    sb.Append("  ");
                    i += 2;
                    while (i < n) {
                        if (text[i] == '*' && i + 1 < n && text[i + 1] == '/') {
                            sb.Append("  ");
                            i += 2;
                            break;
                        }
                        sb.Append(text[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    continue;
                }

                sb.Append(ch);
                i++;
            }
            return sb.ToString();
        }

        internal static U9LintFinding[] ScanCpp(string filePath, string text, U9EnvRegistry registry = null)
        {
            string f = filePath ?? "<memory>";
            string cleaned = StripCppCommentsPreserveLayout(text);
            var starts = BuildLineStarts(cleaned);
            var findings = new List<U9LintFinding>();

            foreach (Match m in CppGetenvRegex.Matches(cleaned)) {
                string envVar = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                int line, col;
                OffsetToLineCol(starts, m.Index, out line, out col);
                string suffix = envVar.Length >= 4 ? envVar.Substring(4) : envVar;
                findings.Add(new U9LintFinding {
                    RuleId = "B70-CPP001",
                    Severity = "error",
                    File = f,
                    Line = line,
                    Column = col,
                    EnvVar = envVar,
                    Message = "Raw getenv('" + envVar + "') bypasses get_arcane_env(\"" + suffix + "\")."
                });
                CheckRegistryForB70(findings, registry, f, line, col, envVar);
            }

            foreach (Match m in CppDupenvRegex.Matches(cleaned)) {
                string envVar = m.Groups[1].Value;
                int line, col;
                OffsetToLineCol(starts, m.Index, out line, out col);
                string suffix = envVar.Length >= 4 ? envVar.Substring(4) : envVar;
                findings.Add(new U9LintFinding {
                    RuleId = "B70-CPP001",
                    Severity = "error",
                    File = f,
                    Line = line,
                    Column = col,
                    EnvVar = envVar,
                    Message = "Raw _dupenv_s(..., \"" + envVar + "\") bypasses get_arcane_env(\"" + suffix + "\")."
                });
                CheckRegistryForB70(findings, registry, f, line, col, envVar);
            }

            foreach (Match m in CppHelperRegex.Matches(cleaned)) {
                string arg = m.Groups[1].Value;
                int line, col;
                OffsetToLineCol(starts, m.Index, out line, out col);
                if (arg.StartsWith(U9Constants.LegacyPrefix, StringComparison.Ordinal) ||
                    arg.StartsWith(U9Constants.ArcanePrefix, StringComparison.Ordinal)) {
                    int under = arg.IndexOf('_');
                    string bare = under >= 0 ? arg.Substring(under + 1) : arg;
                    findings.Add(new U9LintFinding {
                        RuleId = "B70-CPP002",
                        Severity = "error",
                        File = f,
                        Line = line,
                        Column = col,
                        EnvVar = arg,
                        Message = "Pass bare suffix \"" + bare + "\" instead of prefixed \"" + arg + "\" to get_arcane_env*()."
                    });
                } else {
                    CheckRegistryForSuffix(findings, registry, f, line, col, arg);
                }
            }

            findings.Sort((a, b) => {
                int c = a.Line.CompareTo(b.Line);
                if (c != 0) return c;
                c = a.Column.CompareTo(b.Column);
                if (c != 0) return c;
                return string.CompareOrdinal(a.RuleId, b.RuleId);
            });
            return findings.ToArray();
        }

        // ------------------------- Shell Linter ------------------------------

        static string MaskShellCommentsAndSingleQuotes(string line)
        {
            char[] chars = line.ToCharArray();
            int n = chars.Length;
            int i = 0;
            bool inDouble = false;
            bool inSingle = false;
            while (i < n) {
                char ch = chars[i];
                if (inSingle) {
                    if (ch == '\'') inSingle = false;
                    chars[i] = ' ';
                    i++;
                    continue;
                }
                if (inDouble) {
                    if (ch == '\\' && i + 1 < n) {
                        i += 2;
                        continue;
                    }
                    if (ch == '"') inDouble = false;
                    i++;
                    continue;
                }
                if (ch == '\\' && i + 1 < n) {
                    i += 2;
                    continue;
                }
                if (ch == '\'') {
                    inSingle = true;
                    chars[i] = ' ';
                    i++;
                    continue;
                }
                if (ch == '"') {
                    inDouble = true;
                    i++;
                    continue;
                }
                if (ch == '#') {
                    char prev = i > 0 ? chars[i - 1] : ' ';
                    if (" \t;|&({".IndexOf(prev) >= 0) {
                        if (!(prev == '{' && i >= 2 && chars[i - 2] == '$')) {
                            for (int j = i; j < n; j++)
                                chars[j] = ' ';
                            break;
                        }
                    }
                }
                i++;
            }
            return new string(chars);
        }

        internal static U9LintFinding[] ScanShell(string filePath, string text, U9EnvRegistry registry = null)
        {
            string f = filePath ?? "<memory>";
            var findings = new List<U9LintFinding>();
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++) {
                int lineNo = lineIdx + 1;
                string scannable = MaskShellCommentsAndSingleQuotes(lines[lineIdx]);
                if (scannable.IndexOf("B70_", StringComparison.Ordinal) < 0 &&
                    scannable.IndexOf("ARCANE_", StringComparison.Ordinal) < 0) {
                    continue;
                }

                char[] chars = scannable.ToCharArray();
                foreach (Match fb in ShCompliantFallbackRegex.Matches(scannable)) {
                    string suffix = fb.Groups[1].Value;
                    CheckRegistryForSuffix(findings, registry, f, lineNo, fb.Index + 1, suffix);
                    for (int k = fb.Index; k < fb.Index + fb.Length; k++)
                        chars[k] = ' ';
                }
                string residual = new string(chars);
                if (residual.IndexOf("B70_", StringComparison.Ordinal) < 0)
                    continue;

                var seenSpans = new HashSet<long>();
                var checks = new[] {
                    Tuple.Create(ShB70BracedRegex, "parameter expansion"),
                    Tuple.Create(ShB70SimpleRegex, "variable expansion"),
                    Tuple.Create(ShPrintenvRegex, "printenv lookup")
                };
                for (int ci = 0; ci < checks.Length; ci++) {
                    Regex rx = checks[ci].Item1;
                    string label = checks[ci].Item2;
                    foreach (Match m in rx.Matches(residual)) {
                        long spanKey = ((long)m.Groups[1].Index << 32) | (uint)m.Groups[1].Length;
                        if (!seenSpans.Add(spanKey)) continue;
                        string envVar = m.Groups[1].Value;
                        string suffix = envVar.Length >= 4 ? envVar.Substring(4) : envVar;
                        int col = m.Index + 1;
                        findings.Add(new U9LintFinding {
                            RuleId = "B70-SH001",
                            Severity = "error",
                            File = f,
                            Line = lineNo,
                            Column = col,
                            EnvVar = envVar,
                            Message = "Raw shell " + label + " for '" + envVar +
                                      "' bypasses canonical '${ARCANE_" + suffix + ":-${" + envVar + ":-...}}' fallback."
                        });
                        CheckRegistryForB70(findings, registry, f, lineNo, col, envVar);
                    }
                }
            }

            findings.Sort((a, b) => {
                int c = a.Line.CompareTo(b.Line);
                if (c != 0) return c;
                c = a.Column.CompareTo(b.Column);
                if (c != 0) return c;
                return string.CompareOrdinal(a.RuleId, b.RuleId);
            });
            return findings.ToArray();
        }
    }
}
