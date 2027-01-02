using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal enum EnvironmentValueSource
    {
        Default,
        Arcane,
        LegacyB70
    }

    internal sealed class EnvironmentLookupResult
    {
        internal string CanonicalName { get; set; } = "";
        internal string LegacyName { get; set; } = "";
        internal string Value { get; set; }
        internal string MatchedVariable { get; set; }
        internal EnvironmentValueSource Source { get; set; }
        internal bool HasBothSet { get; set; }
        internal string DeprecationWarning { get; set; }
        internal bool UsedLegacyFallback => Source == EnvironmentValueSource.LegacyB70;
    }

    // U9 central environment-variable compatibility helper.
    // Resolves canonical ARCANE_* variables first with transparent fallback to legacy B70_*
    // aliases, keeping 100% backward compatibility with existing B70_* callers and tooling.
    internal static class ArcaneEnvironmentCompat
    {
        internal const string ArcanePrefix = "ARCANE_";
        internal const string LegacyB70Prefix = "B70_";

        internal const string HostCacheMbCanonical = "ARCANE_HOST_CACHE_MB";
        internal const string HostCacheMbLegacy = "B70_HOST_CACHE_MB";

        internal const string ApiKeyCanonical = "ARCANE_API_KEY";
        internal const string ApiKeyLegacy = "B70_API_KEY";

        internal const string EndpointUrlCanonical = "ARCANE_ENDPOINT_URL";
        internal const string EndpointUrlLegacy = "B70_ENDPOINT_URL";

        internal const string ZeroArchiveCanonical = "ARCANE_ZERO_ARCHIVE";
        internal const string ZeroArchiveLegacy = "B70_ZERO_ARCHIVE";

        internal const string EnginePathCanonical = "ARCANE_ENGINE_PATH";
        internal const string EnginePathLegacy = "B70_ENGINE_PATH";

        internal const string InkSnapMaxMb = "INK_SNAP_MAX_MB";

        // U9 env_registry.json additions (Phase 1-2 dual-compat).
        internal const string QuietDeprecationsCanonical = "ARCANE_QUIET_DEPRECATIONS";
        internal const string ProfCanonical = "ARCANE_PROF";
        internal const string ProfLegacy = "B70_PROF";
        internal const string InkWideKvQ4Canonical = "ARCANE_INK_WIDE_KV_Q4";
        internal const string InkWideKvQ4Legacy = "B70_INK_WIDE_KV_Q4";
        internal const string TpP2pHcFusedCanonical = "ARCANE_TP_P2P_HC_FUSED";
        internal const string TpP2pHcFusedLegacy = "B70_TP_P2P_HC_FUSED";
        internal const string Df2AttnFastCanonical = "ARCANE_DF2_ATTN_FAST";
        internal const string Df2AttnFastLegacy = "B70_DF2_ATTN_FAST";
        internal const string Dsv41EpFusedHcCombineCanonical = "ARCANE_DSV41_EP_FUSED_HC_COMBINE";
        internal const string Dsv41EpFusedHcCombineLegacy = "B70_DSV41_EP_FUSED_HC_COMBINE";
        internal const string Dsv41Ep6ParallelDispatchCanonical = "ARCANE_DSV41_EP6_PARALLEL_DISPATCH";
        internal const string Dsv41Ep6ParallelDispatchLegacy = "B70_DSV41_EP6_PARALLEL_DISPATCH";
        internal const string OfflineCanonical = "ARCANE_OFFLINE";
        internal const string OfflineLegacy = "B70_OFFLINE";
        internal const string LogLevelCanonical = "ARCANE_LOG_LEVEL";

        static readonly HashSet<string> JsonFalseValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "0", "false", "no", "off"
        };

        static readonly object WarnLock = new object();
        static readonly HashSet<string> WarnedLegacyEnv = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<string> WarnedLegacyCli = new HashSet<string>(StringComparer.Ordinal);

        static readonly Regex ValidEnvNameRegex = new Regex(
            @"^[A-Za-z_][A-Za-z0-9_]*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static void NormalizePair(string name, out string canonicalName, out string legacyName)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Environment variable name is required.", nameof(name));
            string trimmed = name.Trim();
            if (trimmed.Any(char.IsControl) || !ValidEnvNameRegex.IsMatch(trimmed))
                throw new ArgumentException("Invalid environment variable name: '" + name + "'.", nameof(name));

            if (trimmed.StartsWith(ArcanePrefix, StringComparison.Ordinal)) {
                string suffix = trimmed.Substring(ArcanePrefix.Length);
                if (suffix.Length == 0)
                    throw new ArgumentException("Environment variable suffix after ARCANE_ must not be empty.", nameof(name));
                canonicalName = trimmed;
                legacyName = LegacyB70Prefix + suffix;
                return;
            }
            if (trimmed.StartsWith(LegacyB70Prefix, StringComparison.Ordinal)) {
                string suffix = trimmed.Substring(LegacyB70Prefix.Length);
                if (suffix.Length == 0)
                    throw new ArgumentException("Environment variable suffix after B70_ must not be empty.", nameof(name));
                canonicalName = ArcanePrefix + suffix;
                legacyName = trimmed;
                return;
            }

            canonicalName = ArcanePrefix + trimmed;
            legacyName = LegacyB70Prefix + trimmed;
        }

        internal static string ToCanonicalName(string name)
        {
            NormalizePair(name, out string canonical, out _);
            return canonical;
        }

        internal static string ToLegacyName(string name)
        {
            NormalizePair(name, out _, out string legacy);
            return legacy;
        }

        static bool IsSet(string value, bool raw) =>
            raw ? value != null : !string.IsNullOrWhiteSpace(value);

        static string NormalizeValue(string value, bool raw) =>
            raw ? value : value.Trim();

        internal static bool IsJsonArgTruthy(string[] argv)
        {
            if (argv == null) return false;
            for (int i = 0; i < argv.Length; i++) {
                string arg = argv[i];
                if (arg == null) continue;
                if (string.Equals(arg, "--", StringComparison.Ordinal)) break;
                if (string.Equals(arg, "--json", StringComparison.Ordinal)) return true;
                if (arg.StartsWith("--json=", StringComparison.Ordinal)) {
                    string raw = arg.Substring("--json=".Length).Trim();
                    if (raw.Length > 0 && !JsonFalseValues.Contains(raw))
                        return true;
                }
            }
            return false;
        }

        internal static bool IsDeprecationQuiet(
            bool quiet = false,
            string[] argv = null,
            Func<string, string> getter = null)
        {
            if (quiet) return true;
            Func<string, string> read = getter ?? Environment.GetEnvironmentVariable;
            if (string.Equals(read(QuietDeprecationsCanonical), "1", StringComparison.Ordinal))
                return true;
            return IsJsonArgTruthy(argv);
        }

        static string SanitizeAscii(string message)
        {
            if (message == null) return "";
            var sb = new StringBuilder(message.Length);
            for (int i = 0; i < message.Length; i++) {
                char c = message[i];
                sb.Append(c <= 0x7F ? c : '?');
            }
            return sb.ToString();
        }

        static void SafeWriteStderrLine(TextWriter stderrWriter, string message)
        {
            TextWriter target = stderrWriter ?? Console.Error;
            string safeMessage = message ?? "";
            var sw = target as StreamWriter;
            if (sw != null && sw.Encoding != null) {
                try {
                    sw.Encoding.GetByteCount(safeMessage);
                } catch (EncoderFallbackException) {
                    safeMessage = SanitizeAscii(safeMessage);
                }
            } else if (target.Encoding != null) {
                try {
                    target.Encoding.GetByteCount(safeMessage);
                } catch (EncoderFallbackException) {
                    safeMessage = SanitizeAscii(safeMessage);
                }
            }
            try {
                target.WriteLine(safeMessage);
            } catch (Exception ex) when (ex is IOException || ex is EncoderFallbackException) {
                try {
                    target.WriteLine(SanitizeAscii(safeMessage));
                } catch (Exception) {
                    // Best-effort stderr notice must never crash callers on closed/broken pipes.
                }
            }
        }

        internal static bool TryEmitLegacyDeprecationNotice(
            string legacyName,
            string canonicalName,
            bool quiet = false,
            string[] argv = null,
            Func<string, string> getter = null,
            TextWriter stderrWriter = null)
        {
            if (string.IsNullOrEmpty(legacyName) || string.IsNullOrEmpty(canonicalName))
                return false;
            if (IsDeprecationQuiet(quiet, argv, getter))
                return false;
            lock (WarnLock) {
                if (WarnedLegacyEnv.Contains(legacyName))
                    return false;
                WarnedLegacyEnv.Add(legacyName);
                SafeWriteStderrLine(
                    stderrWriter,
                    "[DEPRECATED] " + legacyName + " is deprecated; use " + canonicalName + " instead.");
                return true;
            }
        }

        internal static bool WarnLegacyCliInvocation(
            string legacyName = "b70",
            string canonicalName = "arcane",
            string sunset = "v2.14",
            bool quiet = false,
            string[] argv = null,
            Func<string, string> getter = null,
            TextWriter stderrWriter = null)
        {
            if (IsDeprecationQuiet(quiet, argv, getter))
                return false;
            lock (WarnLock) {
                if (WarnedLegacyCli.Contains(legacyName))
                    return false;
                WarnedLegacyCli.Add(legacyName);
                SafeWriteStderrLine(
                    stderrWriter,
                    "[DEPRECATED] '" + legacyName + "' is now '" + canonicalName +
                    "'; '" + legacyName + "' will remain supported through " + sunset + ".");
                return true;
            }
        }

        internal static void ResetDeprecationWarnings()
        {
            lock (WarnLock) {
                WarnedLegacyEnv.Clear();
                WarnedLegacyCli.Clear();
            }
        }

        internal static EnvironmentLookupResult LookupStrictSuffix(
            string bareSuffix,
            string defaultValue = null,
            bool quiet = false,
            string[] argv = null,
            Func<string, string> getter = null,
            TextWriter stderrWriter = null)
        {
            if (string.IsNullOrEmpty(bareSuffix))
                throw new ArgumentException("Environment variable suffix must be a non-empty string.", nameof(bareSuffix));
            if (bareSuffix.StartsWith(ArcanePrefix, StringComparison.Ordinal) ||
                bareSuffix.StartsWith(LegacyB70Prefix, StringComparison.Ordinal)) {
                throw new ArgumentException(
                    "Pass bare suffix without '" + ArcanePrefix + "' or '" + LegacyB70Prefix +
                    "' prefix, got '" + bareSuffix + "'.",
                    nameof(bareSuffix));
            }
            // raw=true preserves POSIX/dictionary empty-string precedence ("" beats B70_*).
            // Note: Win32 SetEnvironmentVariable(k, "") deletes the variable from the process block.
            return Lookup(
                bareSuffix,
                defaultValue,
                raw: true,
                getter: getter,
                quiet: quiet,
                argv: argv,
                stderrWriter: stderrWriter,
                emitNotice: true);
        }

        internal static EnvironmentLookupResult Lookup(
            string name,
            string defaultValue = null,
            bool raw = false,
            Func<string, string> getter = null,
            bool quiet = false,
            string[] argv = null,
            TextWriter stderrWriter = null,
            bool emitNotice = false)
        {
            NormalizePair(name, out string canonical, out string legacy);
            Func<string, string> read = getter ?? Environment.GetEnvironmentVariable;

            string canonicalVal = read(canonical);
            string legacyVal = read(legacy);
            bool hasCanonical = IsSet(canonicalVal, raw);
            bool hasLegacy = IsSet(legacyVal, raw);

            if (hasCanonical) {
                string normCanonical = NormalizeValue(canonicalVal, raw);
                string normLegacy = hasLegacy ? NormalizeValue(legacyVal, raw) : null;
                string warning = null;
                if (hasLegacy && !string.Equals(normCanonical, normLegacy, StringComparison.Ordinal)) {
                    warning = "Both " + canonical + " and deprecated " + legacy +
                        " are set with different values; using " + canonical + ".";
                }
                return new EnvironmentLookupResult {
                    CanonicalName = canonical,
                    LegacyName = legacy,
                    Value = normCanonical,
                    MatchedVariable = canonical,
                    Source = EnvironmentValueSource.Arcane,
                    HasBothSet = hasLegacy,
                    DeprecationWarning = warning
                };
            }

            if (hasLegacy) {
                if (emitNotice)
                    TryEmitLegacyDeprecationNotice(legacy, canonical, quiet, argv, read, stderrWriter);
                return new EnvironmentLookupResult {
                    CanonicalName = canonical,
                    LegacyName = legacy,
                    Value = NormalizeValue(legacyVal, raw),
                    MatchedVariable = legacy,
                    Source = EnvironmentValueSource.LegacyB70,
                    HasBothSet = false,
                    DeprecationWarning = legacy + " is deprecated; prefer " + canonical + "."
                };
            }

            return new EnvironmentLookupResult {
                CanonicalName = canonical,
                LegacyName = legacy,
                Value = defaultValue,
                MatchedVariable = null,
                Source = EnvironmentValueSource.Default,
                HasBothSet = false,
                DeprecationWarning = null
            };
        }

        internal static EnvironmentLookupResult LookupFromDictionary(
            IDictionary<string, string> env,
            string name,
            string defaultValue = null,
            bool raw = false)
        {
            return Lookup(
                name,
                defaultValue,
                raw,
                key => {
                    if (env == null) return null;
                    string found;
                    return env.TryGetValue(key, out found) ? found : null;
                });
        }

        internal static string Get(
            string name,
            string defaultValue = null,
            bool raw = false,
            Func<string, string> getter = null) =>
            Lookup(name, defaultValue, raw, getter).Value;

        internal static bool TryGetInt(
            string name,
            out int value,
            out EnvironmentLookupResult lookup,
            int? min = null,
            int? max = null,
            Func<string, string> getter = null)
        {
            value = 0;
            lookup = Lookup(name, defaultValue: null, raw: false, getter: getter);
            if (lookup.Source == EnvironmentValueSource.Default || lookup.Value == null)
                return false;

            int parsed;
            if (!int.TryParse(lookup.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return false;
            if (min.HasValue && parsed < min.Value) return false;
            if (max.HasValue && parsed > max.Value) return false;
            value = parsed;
            return true;
        }

        internal static int GetInt(
            string name,
            int defaultValue,
            int? min = null,
            int? max = null,
            Func<string, string> getter = null)
        {
            int parsed;
            EnvironmentLookupResult lookup;
            return TryGetInt(name, out parsed, out lookup, min, max, getter) ? parsed : defaultValue;
        }

        internal static bool TryGetBool(
            string name,
            out bool value,
            out EnvironmentLookupResult lookup,
            Func<string, string> getter = null)
        {
            value = false;
            lookup = Lookup(name, defaultValue: null, raw: false, getter: getter);
            if (lookup.Source == EnvironmentValueSource.Default || lookup.Value == null)
                return false;

            string norm = lookup.Value.ToLowerInvariant();
            if (norm == "1" || norm == "true" || norm == "yes" || norm == "on") {
                value = true;
                return true;
            }
            if (norm == "0" || norm == "false" || norm == "no" || norm == "off") {
                value = false;
                return true;
            }
            return false;
        }

        internal static bool GetBool(
            string name,
            bool defaultValue,
            Func<string, string> getter = null)
        {
            bool parsed;
            EnvironmentLookupResult lookup;
            return TryGetBool(name, out parsed, out lookup, getter) ? parsed : defaultValue;
        }

        internal static void SetWithLegacyAlias(IDictionary<string, string> target, string name, string value)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (value == null) throw new ArgumentNullException(nameof(value));
            NormalizePair(name, out string canonical, out string legacy);
            target[canonical] = value;
            target[legacy] = value;
        }

        internal static void RemovePair(IDictionary<string, string> target, string name)
        {
            if (target == null) return;
            NormalizePair(name, out string canonical, out string legacy);
            target.Remove(canonical);
            target.Remove(legacy);
        }

        internal static EnvironmentLookupResult ReadHostCacheMb(
            IDictionary<string, string> env = null,
            Func<string, string> getter = null)
        {
            if (env != null && getter == null)
                return LookupFromDictionary(env, HostCacheMbCanonical);
            return Lookup(HostCacheMbCanonical, getter: getter);
        }
    }
}
