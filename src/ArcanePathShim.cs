using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ArcaneDesktop
{
    internal enum ArcanePathKind
    {
        Home,
        Cache,
        Models,
        Config,
        Logs
    }

    internal enum PathResolutionSource
    {
        EnvArcane,
        EnvLegacyB70,
        CanonicalExisting,
        LegacyFallbackExisting,
        DefaultCanonical
    }

    internal sealed class PathResolutionResult
    {
        internal ArcanePathKind Kind { get; set; }
        internal string CanonicalEnvName { get; set; } = "";
        internal string LegacyEnvName { get; set; } = "";
        internal string ResolvedPath { get; set; } = "";
        internal string CanonicalPath { get; set; } = "";
        internal string LegacyPath { get; set; } = "";
        internal PathResolutionSource Source { get; set; }
        internal bool UsedLegacyFallback { get; set; }
        internal string DeprecationWarning { get; set; }
        internal bool NeedsMigration { get; set; }
    }

    // U9 canonical ~/.arcane path-shim helper complementing ArcaneEnvironmentCompat.
    // Resolves ARCANE_* path env vars first, falls back transparently to B70_* aliases,
    // then checks existing canonical ~/.arcane paths before read-falling back to legacy ~/.b70.
    internal static class ArcanePathShim
    {
        internal const string CanonicalDirName = ".arcane";
        internal const string LegacyDirName = ".b70";

        internal const string HomeCanonical = "ARCANE_HOME";
        internal const string HomeLegacy = "B70_HOME";

        internal const string CacheDirCanonical = "ARCANE_CACHE_DIR";
        internal const string CacheDirLegacy = "B70_CACHE_DIR";

        internal const string ModelsDirCanonical = "ARCANE_MODELS_DIR";
        internal const string ModelsDirLegacy = "B70_MODELS_DIR";

        internal const string ConfigDirCanonical = "ARCANE_CONFIG_DIR";
        internal const string ConfigDirLegacy = "B70_CONFIG_DIR";

        internal const string LogsDirCanonical = "ARCANE_LOGS_DIR";
        internal const string LogsDirLegacy = "B70_LOGS_DIR";

        static readonly char[] InvalidSubpathChars = { '<', '>', '"', '|', '?', '*' };

        internal static void GetEnvPair(ArcanePathKind kind, out string canonicalName, out string legacyName)
        {
            switch (kind) {
                case ArcanePathKind.Home:
                    ArcaneEnvironmentCompat.NormalizePair(HomeCanonical, out canonicalName, out legacyName);
                    return;
                case ArcanePathKind.Cache:
                    ArcaneEnvironmentCompat.NormalizePair(CacheDirCanonical, out canonicalName, out legacyName);
                    return;
                case ArcanePathKind.Models:
                    ArcaneEnvironmentCompat.NormalizePair(ModelsDirCanonical, out canonicalName, out legacyName);
                    return;
                case ArcanePathKind.Config:
                    ArcaneEnvironmentCompat.NormalizePair(ConfigDirCanonical, out canonicalName, out legacyName);
                    return;
                case ArcanePathKind.Logs:
                    ArcaneEnvironmentCompat.NormalizePair(LogsDirCanonical, out canonicalName, out legacyName);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported ArcanePathKind.");
            }
        }

        internal static string GetDefaultSubdirectoryName(ArcanePathKind kind)
        {
            switch (kind) {
                case ArcanePathKind.Home: return null;
                case ArcanePathKind.Cache: return "cache";
                case ArcanePathKind.Models: return "models";
                case ArcanePathKind.Config: return "config";
                case ArcanePathKind.Logs: return "logs";
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported ArcanePathKind.");
            }
        }

        static string DefaultBaseHomeDir()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile)) return profile;
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData)) return localAppData;
            return Environment.CurrentDirectory;
        }

        static string ValidateEnvPath(string rawPath, string envName)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                throw new ArgumentException("Environment path '" + envName + "' must not be empty.", envName);
            if (rawPath.IndexOf('\0') >= 0 || rawPath.Any(char.IsControl))
                throw new ArgumentException("Environment path '" + envName + "' contains NUL or control characters.", envName);

            string trimmed = rawPath.Trim();
            // Reject alternate data streams (':') anywhere outside a Windows drive prefix (e.g. "C:\").
            int colonIdx = trimmed.IndexOf(':');
            if (colonIdx >= 0) {
                bool isDrivePrefix = colonIdx == 1 && trimmed.Length >= 2 &&
                    ((trimmed[0] >= 'A' && trimmed[0] <= 'Z') || (trimmed[0] >= 'a' && trimmed[0] <= 'z'));
                if (!isDrivePrefix || trimmed.IndexOf(':', 2) >= 0)
                    throw new ArgumentException("Environment path '" + envName + "' contains an invalid ':' alternate data stream marker.", envName);
            }
            return trimmed;
        }

        static Func<string, string> CreateEnvGetter(IDictionary<string, string> env)
        {
            if (env == null) return Environment.GetEnvironmentVariable;
            return key => {
                string val;
                return env.TryGetValue(key, out val) ? val : null;
            };
        }

        static bool HasPathWithinRoot(string candidatePath, string rootDir)
        {
            string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullCandidate = Path.GetFullPath(candidatePath);
            if (string.Equals(fullCandidate, fullRoot, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = fullRoot + Path.DirectorySeparatorChar;
            return fullCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static string ValidateRelativeSubpath(string relativeSubpath)
        {
            if (string.IsNullOrWhiteSpace(relativeSubpath))
                throw new ArgumentException("Relative subpath must not be empty.", nameof(relativeSubpath));
            if (relativeSubpath.IndexOf('\0') >= 0 || relativeSubpath.Any(char.IsControl))
                throw new ArgumentException("Relative subpath contains NUL or control characters.", nameof(relativeSubpath));
            if (relativeSubpath.IndexOf(':') >= 0)
                throw new ArgumentException("Relative subpath must not contain ':' (drive prefix or alternate data stream).", nameof(relativeSubpath));
            if (relativeSubpath.IndexOfAny(InvalidSubpathChars) >= 0)
                throw new ArgumentException("Relative subpath contains invalid filename characters.", nameof(relativeSubpath));
            if (relativeSubpath[0] == '/' || relativeSubpath[0] == '\\' || Path.IsPathRooted(relativeSubpath))
                throw new ArgumentException("Relative subpath must not be rooted.", nameof(relativeSubpath));

            string[] rawSegments = relativeSubpath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
            var cleanSegments = new List<string>(rawSegments.Length);
            foreach (string seg in rawSegments) {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                    throw new ArgumentException("Relative subpath must not contain '..' traversal segments.", nameof(relativeSubpath));
                cleanSegments.Add(seg);
            }
            if (cleanSegments.Count == 0)
                throw new ArgumentException("Relative subpath must reference a descendant path.", nameof(relativeSubpath));

            return string.Join(Path.DirectorySeparatorChar.ToString(), cleanSegments.ToArray());
        }

        internal static PathResolutionResult Resolve(
            ArcanePathKind kind,
            IDictionary<string, string> env = null,
            string baseHomeDir = null,
            Func<string, bool> directoryExists = null,
            Func<string, bool> fileExists = null)
        {
            string canonicalEnv;
            string legacyEnv;
            GetEnvPair(kind, out canonicalEnv, out legacyEnv);

            string homeRoot = string.IsNullOrWhiteSpace(baseHomeDir) ? DefaultBaseHomeDir() : baseHomeDir;
            string canonicalRoot = Path.Combine(homeRoot, CanonicalDirName);
            string legacyRoot = Path.Combine(homeRoot, LegacyDirName);
            string subDir = GetDefaultSubdirectoryName(kind);

            string canonicalPath = subDir == null ? canonicalRoot : Path.Combine(canonicalRoot, subDir);
            string legacyPath = subDir == null ? legacyRoot : Path.Combine(legacyRoot, subDir);

            Func<string, string> getter = CreateEnvGetter(env);
            Func<string, bool> dirCheck = directoryExists ?? Directory.Exists;
            Func<string, bool> fileCheck = fileExists ?? File.Exists;
            Func<string, bool> exists = p => dirCheck(p) || fileCheck(p);

            EnvironmentLookupResult direct = ArcaneEnvironmentCompat.Lookup(canonicalEnv, defaultValue: null, raw: false, getter: getter);
            if (direct.Source == EnvironmentValueSource.Arcane) {
                string validated = ValidateEnvPath(direct.Value, direct.CanonicalName);
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = canonicalEnv,
                    LegacyEnvName = legacyEnv,
                    ResolvedPath = validated,
                    CanonicalPath = canonicalPath,
                    LegacyPath = legacyPath,
                    Source = PathResolutionSource.EnvArcane,
                    UsedLegacyFallback = false,
                    DeprecationWarning = direct.DeprecationWarning,
                    NeedsMigration = false
                };
            }
            if (direct.Source == EnvironmentValueSource.LegacyB70) {
                string validated = ValidateEnvPath(direct.Value, direct.LegacyName);
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = canonicalEnv,
                    LegacyEnvName = legacyEnv,
                    ResolvedPath = validated,
                    CanonicalPath = canonicalPath,
                    LegacyPath = legacyPath,
                    Source = PathResolutionSource.EnvLegacyB70,
                    UsedLegacyFallback = true,
                    DeprecationWarning = direct.DeprecationWarning,
                    NeedsMigration = true
                };
            }

            if (kind != ArcanePathKind.Home) {
                EnvironmentLookupResult homeOverride = ArcaneEnvironmentCompat.Lookup(HomeCanonical, defaultValue: null, raw: false, getter: getter);
                if (homeOverride.Source == EnvironmentValueSource.Arcane) {
                    string homeVal = ValidateEnvPath(homeOverride.Value, homeOverride.CanonicalName);
                    string resolved = Path.Combine(homeVal, subDir);
                    return new PathResolutionResult {
                        Kind = kind,
                        CanonicalEnvName = canonicalEnv,
                        LegacyEnvName = legacyEnv,
                        ResolvedPath = resolved,
                        CanonicalPath = resolved,
                        LegacyPath = legacyPath,
                        Source = PathResolutionSource.EnvArcane,
                        UsedLegacyFallback = false,
                        DeprecationWarning = homeOverride.DeprecationWarning,
                        NeedsMigration = false
                    };
                }
                if (homeOverride.Source == EnvironmentValueSource.LegacyB70) {
                    string homeVal = ValidateEnvPath(homeOverride.Value, homeOverride.LegacyName);
                    string resolved = Path.Combine(homeVal, subDir);
                    return new PathResolutionResult {
                        Kind = kind,
                        CanonicalEnvName = canonicalEnv,
                        LegacyEnvName = legacyEnv,
                        ResolvedPath = resolved,
                        CanonicalPath = canonicalPath,
                        LegacyPath = resolved,
                        Source = PathResolutionSource.EnvLegacyB70,
                        UsedLegacyFallback = true,
                        DeprecationWarning = homeOverride.DeprecationWarning,
                        NeedsMigration = true
                    };
                }
            }

            if (exists(canonicalPath)) {
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = canonicalEnv,
                    LegacyEnvName = legacyEnv,
                    ResolvedPath = canonicalPath,
                    CanonicalPath = canonicalPath,
                    LegacyPath = legacyPath,
                    Source = PathResolutionSource.CanonicalExisting,
                    UsedLegacyFallback = false,
                    DeprecationWarning = null,
                    NeedsMigration = false
                };
            }

            if (exists(legacyPath)) {
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = canonicalEnv,
                    LegacyEnvName = legacyEnv,
                    ResolvedPath = legacyPath,
                    CanonicalPath = canonicalPath,
                    LegacyPath = legacyPath,
                    Source = PathResolutionSource.LegacyFallbackExisting,
                    UsedLegacyFallback = true,
                    DeprecationWarning = "Legacy path '" + legacyPath + "' is deprecated; migrate to '" + canonicalPath + "'.",
                    NeedsMigration = true
                };
            }

            return new PathResolutionResult {
                Kind = kind,
                CanonicalEnvName = canonicalEnv,
                LegacyEnvName = legacyEnv,
                ResolvedPath = canonicalPath,
                CanonicalPath = canonicalPath,
                LegacyPath = legacyPath,
                Source = PathResolutionSource.DefaultCanonical,
                UsedLegacyFallback = false,
                DeprecationWarning = null,
                NeedsMigration = false
            };
        }

        internal static PathResolutionResult ResolveSubpath(
            ArcanePathKind kind,
            string relativeSubpath,
            IDictionary<string, string> env = null,
            string baseHomeDir = null,
            Func<string, bool> directoryExists = null,
            Func<string, bool> fileExists = null)
        {
            string cleanRelative = ValidateRelativeSubpath(relativeSubpath);
            PathResolutionResult baseRes = Resolve(kind, env, baseHomeDir, directoryExists, fileExists);

            Func<string, bool> dirCheck = directoryExists ?? Directory.Exists;
            Func<string, bool> fileCheck = fileExists ?? File.Exists;
            Func<string, bool> exists = p => fileCheck(p) || dirCheck(p);

            string canonicalTarget = Path.GetFullPath(Path.Combine(baseRes.CanonicalPath, cleanRelative));
            if (!HasPathWithinRoot(canonicalTarget, baseRes.CanonicalPath))
                throw new ArgumentException("Resolved canonical subpath escaped its root directory.", nameof(relativeSubpath));

            string legacyTarget = Path.GetFullPath(Path.Combine(baseRes.LegacyPath, cleanRelative));
            if (!HasPathWithinRoot(legacyTarget, baseRes.LegacyPath))
                throw new ArgumentException("Resolved legacy subpath escaped its root directory.", nameof(relativeSubpath));

            if (baseRes.Source == PathResolutionSource.EnvArcane) {
                string envTarget = Path.GetFullPath(Path.Combine(baseRes.ResolvedPath, cleanRelative));
                if (!HasPathWithinRoot(envTarget, baseRes.ResolvedPath))
                    throw new ArgumentException("Resolved subpath escaped its configured ARCANE_* directory.", nameof(relativeSubpath));
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = baseRes.CanonicalEnvName,
                    LegacyEnvName = baseRes.LegacyEnvName,
                    ResolvedPath = envTarget,
                    CanonicalPath = canonicalTarget,
                    LegacyPath = legacyTarget,
                    Source = PathResolutionSource.EnvArcane,
                    UsedLegacyFallback = false,
                    DeprecationWarning = baseRes.DeprecationWarning,
                    NeedsMigration = false
                };
            }

            if (baseRes.Source == PathResolutionSource.EnvLegacyB70) {
                string envTarget = Path.GetFullPath(Path.Combine(baseRes.ResolvedPath, cleanRelative));
                if (!HasPathWithinRoot(envTarget, baseRes.ResolvedPath))
                    throw new ArgumentException("Resolved subpath escaped its configured B70_* directory.", nameof(relativeSubpath));
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = baseRes.CanonicalEnvName,
                    LegacyEnvName = baseRes.LegacyEnvName,
                    ResolvedPath = envTarget,
                    CanonicalPath = canonicalTarget,
                    LegacyPath = legacyTarget,
                    Source = PathResolutionSource.EnvLegacyB70,
                    UsedLegacyFallback = true,
                    DeprecationWarning = baseRes.DeprecationWarning,
                    NeedsMigration = true
                };
            }

            if (exists(canonicalTarget)) {
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = baseRes.CanonicalEnvName,
                    LegacyEnvName = baseRes.LegacyEnvName,
                    ResolvedPath = canonicalTarget,
                    CanonicalPath = canonicalTarget,
                    LegacyPath = legacyTarget,
                    Source = PathResolutionSource.CanonicalExisting,
                    UsedLegacyFallback = false,
                    DeprecationWarning = null,
                    NeedsMigration = false
                };
            }

            if (exists(legacyTarget)) {
                return new PathResolutionResult {
                    Kind = kind,
                    CanonicalEnvName = baseRes.CanonicalEnvName,
                    LegacyEnvName = baseRes.LegacyEnvName,
                    ResolvedPath = legacyTarget,
                    CanonicalPath = canonicalTarget,
                    LegacyPath = legacyTarget,
                    Source = PathResolutionSource.LegacyFallbackExisting,
                    UsedLegacyFallback = true,
                    DeprecationWarning = "Legacy path '" + legacyTarget + "' is deprecated; migrate to '" + canonicalTarget + "'.",
                    NeedsMigration = true
                };
            }

            return new PathResolutionResult {
                Kind = kind,
                CanonicalEnvName = baseRes.CanonicalEnvName,
                LegacyEnvName = baseRes.LegacyEnvName,
                ResolvedPath = canonicalTarget,
                CanonicalPath = canonicalTarget,
                LegacyPath = legacyTarget,
                Source = PathResolutionSource.DefaultCanonical,
                UsedLegacyFallback = false,
                DeprecationWarning = null,
                NeedsMigration = false
            };
        }
    }
}
