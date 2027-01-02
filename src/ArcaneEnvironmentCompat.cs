using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

        internal static EnvironmentLookupResult Lookup(
            string name,
            string defaultValue = null,
            bool raw = false,
            Func<string, string> getter = null)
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
