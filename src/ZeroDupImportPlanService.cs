using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ArcaneDesktop
{
    internal interface IZeroDupImportPlanService
    {
        ZeroDupImportPlan BuildImportPlan(
            LocalModelCacheScanOptions scanOptions = null,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null);

        ZeroDupImportPlan BuildImportPlanFromReport(
            LocalModelCacheScanReport scanReport,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null);
    }

    internal sealed class ZeroDupImportPlanOptions
    {
        internal bool IncludeUnmatchedModels { get; set; } = true;
        internal bool IncludeCompanions { get; set; } = true;
        internal bool AllowFilenameOnlyMatch { get; set; } = true;
        internal bool AllowSizeOnlyMatch { get; set; } = true;
        internal IReadOnlyList<Catalog> CatalogEntries { get; set; }
    }

    internal sealed class ZeroDupCatalogMatch
    {
        internal string MatchedSource { get; set; } = "unmatched"; // "catalog" | "catalog_v2" | "unmatched"
        internal string MatchedId { get; set; }
        internal string MatchedName { get; set; }
        internal string MatchedRole { get; set; } = "model"; // "model" | "shard" | "vision" | "audio" | "tts" | "lora" | "drafter" | "dflash" | "engram" | "token2wav"
        internal string MatchedArtifactName { get; set; }
        internal long? ExpectedSizeBytes { get; set; }
        internal string ExpectedSha256 { get; set; }
        internal string MatchMethod { get; set; } = "none"; // "sha256" | "filename_and_size" | "filename" | "size" | "none"
        internal bool Sha256Verified { get; set; }
        internal string MatchNote { get; set; } = "";

        internal bool IsMatched => !string.Equals(MatchedSource, "unmatched", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(MatchedId);
    }

    internal sealed class ZeroDupImportPlanItem
    {
        internal string CacheModelId { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string Role { get; set; } = "model"; // "model" | companion role
        internal string CacheSource { get; set; } = ""; // "ollama" | "lmstudio" | "huggingface"
        internal string SourceRef { get; set; } = "";
        internal string Architecture { get; set; }
        internal string SourcePath { get; set; } = "";
        internal string CanonicalPath { get; set; } = "";
        internal string TargetRefPath { get; set; } = "";
        internal string Action { get; set; } = "read_only_plan";
        internal string SuggestedLinkType { get; set; } = ""; // "hardlink" | "symlink" | "already_linked"
        internal bool? SameFilesystem { get; set; }
        internal bool AlreadyLinked { get; set; }
        internal bool IsDuplicate { get; set; }
        internal long SizeBytes { get; set; }
        internal double SizeGiB { get; set; }
        internal long DownloadBytesSavedIfReused { get; set; }
        internal double DownloadGiBSavedIfReused { get; set; }
        internal long DuplicateReclaimableBytesIfLinked { get; set; }
        internal double DuplicateReclaimableGiBIfLinked { get; set; }
        internal string Fingerprint { get; set; } = "";
        internal string HashMethod { get; set; } = "";
        internal string DeclaredSha256 { get; set; }
        internal bool? DigestVerified { get; set; }
        internal ZeroDupCatalogMatch Match { get; set; } = new ZeroDupCatalogMatch();
        internal string Reason { get; set; } = "";
        internal CacheReuseShardPlan[] Shards { get; set; } = Array.Empty<CacheReuseShardPlan>();

        internal object ToPublicJsonObject()
        {
            return new {
                cache_model_id = CacheModelId,
                display_name = DisplayName,
                role = Role,
                cache_source = CacheSource,
                source_ref = SourceRef,
                architecture = Architecture,
                source_path = SourcePath,
                canonical_path = CanonicalPath,
                target_ref_path = TargetRefPath,
                action = Action,
                suggested_link_type = SuggestedLinkType,
                same_filesystem = SameFilesystem,
                already_linked = AlreadyLinked,
                is_duplicate = IsDuplicate,
                size_bytes = SizeBytes,
                size_gib = SizeGiB,
                download_bytes_saved_if_reused = DownloadBytesSavedIfReused,
                download_gib_saved_if_reused = DownloadGiBSavedIfReused,
                duplicate_reclaimable_bytes_if_linked = DuplicateReclaimableBytesIfLinked,
                duplicate_reclaimable_gib_if_linked = DuplicateReclaimableGiBIfLinked,
                fingerprint = Fingerprint,
                hash_method = HashMethod,
                declared_sha256 = DeclaredSha256,
                digest_verified = DigestVerified,
                match = Match == null ? null : new {
                    matched = Match.IsMatched,
                    matched_source = Match.MatchedSource,
                    matched_id = Match.MatchedId,
                    matched_name = Match.MatchedName,
                    matched_role = Match.MatchedRole,
                    matched_artifact_name = Match.MatchedArtifactName,
                    expected_size_bytes = Match.ExpectedSizeBytes,
                    expected_sha256 = Match.ExpectedSha256,
                    match_method = Match.MatchMethod,
                    sha256_verified = Match.Sha256Verified,
                    match_note = Match.MatchNote
                },
                reason = Reason,
                shards = (Shards ?? Array.Empty<CacheReuseShardPlan>()).Select(s => s.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class ZeroDupImportPlanSummary
    {
        internal int TotalScannedModels { get; set; }
        internal int TotalPlannedItems { get; set; }
        internal int MatchedModelCount { get; set; }
        internal int MatchedUniqueCatalogEntries { get; set; }
        internal int MatchedCompanionCount { get; set; }
        internal int UnmatchedModelCount { get; set; }
        internal int DuplicateEntryCount { get; set; }
        internal int RejectedCount { get; set; }
        internal long DownloadBytesSaved { get; set; }
        internal double DownloadGiBSaved { get; set; }
        internal long DuplicateReclaimableBytes { get; set; }
        internal double DuplicateReclaimableGiB { get; set; }
        internal long CombinedBytesSaved { get; set; }
        internal double CombinedGiBSaved { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                total_scanned_models = TotalScannedModels,
                total_planned_items = TotalPlannedItems,
                matched_model_count = MatchedModelCount,
                matched_unique_catalog_entries = MatchedUniqueCatalogEntries,
                matched_companion_count = MatchedCompanionCount,
                unmatched_model_count = UnmatchedModelCount,
                duplicate_entry_count = DuplicateEntryCount,
                rejected_count = RejectedCount,
                download_bytes_saved = DownloadBytesSaved,
                download_gib_saved = DownloadGiBSaved,
                duplicate_reclaimable_bytes = DuplicateReclaimableBytes,
                duplicate_reclaimable_gib = DuplicateReclaimableGiB,
                combined_bytes_saved = CombinedBytesSaved,
                combined_gib_saved = CombinedGiBSaved
            };
        }
    }

    internal sealed class ZeroDupImportPlan
    {
        internal const string Schema = "arcane.desktop.zerodup_import_plan.v1";

        internal string SchemaVersion { get; set; } = Schema;
        internal bool ReadOnly { get; set; } = true;
        internal bool ModifiedFiles { get; set; } = false;
        internal bool RequiresExplicitUserApproval { get; set; } = true;
        internal string ReferenceDirectory { get; set; } = "";
        internal CacheRootScanStatus[] RootsScanned { get; set; } = Array.Empty<CacheRootScanStatus>();
        internal ZeroDupImportPlanSummary Summary { get; set; } = new ZeroDupImportPlanSummary();
        internal ZeroDupImportPlanItem[] Items { get; set; } = Array.Empty<ZeroDupImportPlanItem>();
        internal CacheDuplicateGroup[] DuplicateGroups { get; set; } = Array.Empty<CacheDuplicateGroup>();
        internal CacheScanRejection[] Rejected { get; set; } = Array.Empty<CacheScanRejection>();

        internal object ToPublicJsonObject()
        {
            return new {
                schema_version = SchemaVersion,
                read_only = ReadOnly,
                modified_files = ModifiedFiles,
                requires_explicit_user_approval = RequiresExplicitUserApproval,
                reference_directory = ReferenceDirectory,
                size_unit = "binary_gib_1024_3",
                roots_scanned = (RootsScanned ?? Array.Empty<CacheRootScanStatus>()).Select(r => new {
                    source = r.Source,
                    configured_path = r.ConfiguredPath,
                    resolved_path = r.ResolvedPath,
                    exists = r.Exists,
                    status = r.Status
                }).ToArray(),
                summary = (Summary ?? new ZeroDupImportPlanSummary()).ToPublicJsonObject(),
                items = (Items ?? Array.Empty<ZeroDupImportPlanItem>()).Select(i => i.ToPublicJsonObject()).ToArray(),
                duplicate_groups = (DuplicateGroups ?? Array.Empty<CacheDuplicateGroup>()).Select(g => g.ToPublicJsonObject()).ToArray(),
                rejected = (Rejected ?? Array.Empty<CacheScanRejection>()).Select(x => x.ToPublicJsonObject()).ToArray()
            };
        }
    }

    // Read-only zero-duplication import plan service combining LocalModelCacheScanner
    // (.ollama, .lmstudio, Hugging Face Hub) with Desktop Catalog.cs and CatalogV2LoaderService entries.
    // Strictly read-only: never copies, links, moves, creates, or deletes files on disk.
    internal sealed class ZeroDupImportPlanService : IZeroDupImportPlanService
    {
        const double BinaryGiB = 1073741824.0;
        readonly ILocalModelCacheScanner scanner;

        sealed class MatchTarget
        {
            internal string Source; // "catalog" | "catalog_v2"
            internal string Id;
            internal string Name;
            internal string Arch;
            internal string Role;
            internal string ArtifactName;
            internal string[] Names;
            internal long ExpectedSizeBytes;
            internal string Sha256;
            internal bool IsCompanion;
            internal bool IsWholeModel;
            internal bool IsPrimaryCatalogRow;
        }

        internal ZeroDupImportPlanService(ILocalModelCacheScanner scanner = null)
        {
            this.scanner = scanner ?? new LocalModelCacheScanner();
        }

        static double BytesToGiB(long bytes) => Math.Round(Math.Max(0L, bytes) / BinaryGiB, 4);

        static long SaturatingAdd(long a, long b)
        {
            if (a < 0) a = 0;
            if (b < 0) b = 0;
            return a > long.MaxValue - b ? long.MaxValue : a + b;
        }

        static string SafeRefFileName(string rawPath, string fallback)
        {
            string name = "";
            if (!string.IsNullOrWhiteSpace(rawPath)) {
                try { name = Path.GetFileName(rawPath.Trim()); }
                catch (ArgumentException) { name = ""; }
            }
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == ".." ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Any(char.IsControl)) {
                name = fallback;
            }
            if (SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(name))
                name = "_" + name;
            return name;
        }

        static string NormalizeSha256(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("sha256:", StringComparison.Ordinal))
                s = s.Substring(7);
            if (s.Length != 64) return null;
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!hex) return null;
            }
            // Reject all-zero [VERIFY_LIVE] placeholder digests.
            if (s.All(ch => ch == '0')) return null;
            return s;
        }

        static string NormalizeArch(string arch)
        {
            return string.IsNullOrWhiteSpace(arch) ? null : arch.Trim().ToLowerInvariant();
        }

        static string SafeUrlFileName(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return null;
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri uri)) {
                string seg = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
                return string.IsNullOrWhiteSpace(seg) ? null : seg;
            }
            string fallback = Path.GetFileName(rawUrl.Replace('/', Path.DirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
        }

        static string[] DistinctFileNames(IEnumerable<string> rawNames)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (string raw in rawNames) {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string cleaned;
                try { cleaned = Path.GetFileName(raw.Trim().Replace('/', Path.DirectorySeparatorChar)); }
                catch (ArgumentException) { continue; }
                if (string.IsNullOrWhiteSpace(cleaned) || cleaned == "." || cleaned == ".." ||
                    cleaned.IndexOfAny(invalid) >= 0 || cleaned.Any(char.IsControl)) continue;
                if (seen.Add(cleaned))
                    list.Add(cleaned);
            }
            return list.ToArray();
        }

        static bool IsCompanionRole(string role)
        {
            if (string.IsNullOrWhiteSpace(role)) return false;
            string r = role.Trim().ToLowerInvariant();
            return r == "vision" || r == "mmproj" || r == "projector" || r == "audio" ||
                r == "tts" || r == "lora" || r == "adapter" || r == "drafter" ||
                r == "dflash" || r == "token2wav";
        }

        static List<MatchTarget> BuildMatchTargets(
            IReadOnlyList<Catalog> catalogEntries,
            CatalogV2Document catalogV2Document)
        {
            var targets = new List<MatchTarget>();
            var catalogs = catalogEntries ?? Catalog.Choices;

            // Prefer concrete CatalogV2 entries when both share identical SHA-256 or filename+size,
            // while still checking both sources transparently.
            if (catalogV2Document?.Entries != null) {
                foreach (var status in catalogV2Document.Entries) {
                    var entry = status?.Entry;
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Id)) continue;

                    string urlName = SafeUrlFileName(status.HasConcreteHttpsUrl ? entry.Url : null);
                    var modelNames = new List<string>();
                    if (!string.IsNullOrWhiteSpace(urlName)) modelNames.Add(urlName);
                    if (entry.Aliases != null) modelNames.AddRange(entry.Aliases);
                    string v2Sha = status.HasConcreteSha256 ? NormalizeSha256(entry.Sha256) : null;
                    long v2Size = entry.SizeBytes.HasValue && entry.SizeBytes.Value > 0 ? entry.SizeBytes.Value : 0L;

                    targets.Add(new MatchTarget {
                        Source = "catalog_v2",
                        Id = entry.Id,
                        Name = string.IsNullOrWhiteSpace(entry.Name) ? entry.Id : entry.Name,
                        Arch = NormalizeArch(entry.Architecture),
                        Role = "model",
                        ArtifactName = urlName ?? entry.Id,
                        Names = DistinctFileNames(modelNames),
                        ExpectedSizeBytes = v2Size,
                        Sha256 = v2Sha,
                        IsCompanion = false,
                        IsWholeModel = true,
                        IsPrimaryCatalogRow = true
                    });

                    if (entry.Files != null) {
                        foreach (var file in entry.Files) {
                            if (file == null) continue;
                            string fRole = string.IsNullOrWhiteSpace(file.Role) ? "companion" : file.Role.Trim().ToLowerInvariant();
                            string fPathName = SafeUrlFileName(file.Path);
                            string fUrlName = SafeUrlFileName(file.Url);
                            targets.Add(new MatchTarget {
                                Source = "catalog_v2",
                                Id = entry.Id,
                                Name = string.IsNullOrWhiteSpace(entry.Name) ? entry.Id : entry.Name,
                                Arch = NormalizeArch(entry.Architecture),
                                Role = fRole,
                                ArtifactName = fPathName ?? fUrlName ?? fRole,
                                Names = DistinctFileNames(new[] { fPathName, fUrlName }),
                                ExpectedSizeBytes = file.SizeBytes.HasValue && file.SizeBytes.Value > 0 ? file.SizeBytes.Value : 0L,
                                Sha256 = NormalizeSha256(file.Sha256),
                                IsCompanion = IsCompanionRole(fRole),
                                IsWholeModel = false,
                                IsPrimaryCatalogRow = false
                            });
                        }
                    }
                }
            }

            foreach (var cat in catalogs) {
                if (cat == null || string.IsNullOrWhiteSpace(cat.Id)) continue;
                var primaryNames = new List<string> { cat.FileName };
                if (cat.BundleFiles != null) {
                    foreach (var art in cat.BundleFiles) {
                        if (art == null) continue;
                        if (string.Equals(art.Role, "main", StringComparison.OrdinalIgnoreCase)) {
                            primaryNames.Add(art.FileName);
                            if (art.LocalAliases != null) primaryNames.AddRange(art.LocalAliases);
                        }
                    }
                }
                targets.Add(new MatchTarget {
                    Source = "catalog",
                    Id = cat.Id,
                    Name = cat.Name,
                    Arch = NormalizeArch(cat.Arch),
                    Role = "model",
                    ArtifactName = cat.FileName,
                    Names = DistinctFileNames(primaryNames),
                    ExpectedSizeBytes = cat.Size > 0 ? cat.Size : 0L,
                    Sha256 = NormalizeSha256(cat.Hash),
                    IsCompanion = false,
                    IsWholeModel = true,
                    IsPrimaryCatalogRow = true
                });

                if (cat.BundleFiles != null) {
                    foreach (var art in cat.BundleFiles) {
                        if (art == null) continue;
                        string role = string.IsNullOrWhiteSpace(art.Role) ? "main" : art.Role.Trim().ToLowerInvariant();
                        var artNames = new List<string> { art.FileName };
                        if (art.LocalAliases != null) artNames.AddRange(art.LocalAliases);
                        targets.Add(new MatchTarget {
                            Source = "catalog",
                            Id = cat.Id,
                            Name = cat.Name,
                            Arch = NormalizeArch(cat.Arch),
                            Role = role,
                            ArtifactName = art.FileName,
                            Names = DistinctFileNames(artNames),
                            ExpectedSizeBytes = art.SizeBytes > 0 ? art.SizeBytes : 0L,
                            Sha256 = NormalizeSha256(art.Sha256),
                            IsCompanion = IsCompanionRole(role),
                            IsWholeModel = false,
                            IsPrimaryCatalogRow = string.Equals(role, "main", StringComparison.OrdinalIgnoreCase)
                        });
                    }
                }
            }

            return targets;
        }

        static HashSet<string> CollectCandidateSha256s(CacheModelRecord rec)
        {
            var digests = new HashSet<string>(StringComparer.Ordinal);
            void AddIfFullSha(string raw)
            {
                string norm = NormalizeSha256(raw);
                if (norm != null) digests.Add(norm);
            }

            // Use verified declared SHA-256 or full SHA-256 content fingerprint (never sampled-sha256).
            if (rec.DigestVerified != false)
                AddIfFullSha(rec.DeclaredSha256);
            if (!string.IsNullOrEmpty(rec.Fingerprint) &&
                !rec.Fingerprint.StartsWith("sampled-sha256:", StringComparison.OrdinalIgnoreCase) &&
                !rec.Fingerprint.StartsWith("split-sha256:", StringComparison.OrdinalIgnoreCase)) {
                AddIfFullSha(rec.Fingerprint);
            }
            if (rec.Shards != null && rec.Shards.Length > 0) {
                if (rec.Shards[0].DigestVerified != false)
                    AddIfFullSha(rec.Shards[0].DeclaredSha256);
                if (!string.IsNullOrEmpty(rec.Shards[0].Fingerprint) &&
                    !rec.Shards[0].Fingerprint.StartsWith("sampled-sha256:", StringComparison.OrdinalIgnoreCase)) {
                    AddIfFullSha(rec.Shards[0].Fingerprint);
                }
            }
            return digests;
        }

        static HashSet<string> CollectCandidateSha256s(CacheModelFileInfo file)
        {
            var digests = new HashSet<string>(StringComparer.Ordinal);
            if (file.DigestVerified != false) {
                string d = NormalizeSha256(file.DeclaredSha256);
                if (d != null) digests.Add(d);
            }
            if (!string.IsNullOrEmpty(file.Fingerprint) &&
                !file.Fingerprint.StartsWith("sampled-sha256:", StringComparison.OrdinalIgnoreCase)) {
                string f = NormalizeSha256(file.Fingerprint);
                if (f != null) digests.Add(f);
            }
            return digests;
        }

        static HashSet<string> CollectCandidateNames(CacheModelRecord rec)
        {
            var names = new List<string> {
                rec.EntryPath,
                rec.ResolvedPath,
                rec.DisplayName,
                rec.SourceRef
            };
            if (rec.Shards != null) {
                foreach (var s in rec.Shards) {
                    if (s == null) continue;
                    names.Add(s.EntryPath);
                    names.Add(s.ResolvedPath);
                }
            }
            return new HashSet<string>(DistinctFileNames(names), StringComparer.OrdinalIgnoreCase);
        }

        static HashSet<string> CollectCandidateNames(CacheModelFileInfo file)
        {
            return new HashSet<string>(
                DistinctFileNames(new[] { file.EntryPath, file.ResolvedPath, file.SourceRef }),
                StringComparer.OrdinalIgnoreCase);
        }

        static bool ArchCompatible(string candidateArch, string targetArch)
        {
            string c = NormalizeArch(candidateArch);
            string t = NormalizeArch(targetArch);
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(t) || c == "unknown")
                return true;
            return string.Equals(c, t, StringComparison.Ordinal);
        }

        static ZeroDupCatalogMatch MatchCandidate(
            HashSet<string> sha256s,
            HashSet<string> fileNames,
            long sizeBytes,
            long primaryShardSizeBytes,
            string arch,
            bool isCompanion,
            List<MatchTarget> targets,
            ZeroDupImportPlanOptions options)
        {
            // Scope match candidates appropriately (model rows for models, companion rows for companions).
            var pool = targets.Where(t => isCompanion ? t.IsCompanion : !t.IsCompanion).ToList();
            ZeroDupCatalogMatch SearchPool(List<MatchTarget> searchPool, bool allowSizeOnly)
            {
                // 1. Exact SHA-256 match (highest confidence).
                if (sha256s.Count > 0) {
                    var hit = searchPool
                        .Where(t => t.Sha256 != null && sha256s.Contains(t.Sha256))
                        .OrderByDescending(t => t.Source == "catalog_v2")
                        .ThenByDescending(t => t.IsPrimaryCatalogRow)
                        .FirstOrDefault();
                    if (hit != null) {
                        return new ZeroDupCatalogMatch {
                            MatchedSource = hit.Source,
                            MatchedId = hit.Id,
                            MatchedName = hit.Name,
                            MatchedRole = hit.Role,
                            MatchedArtifactName = hit.ArtifactName,
                            ExpectedSizeBytes = hit.ExpectedSizeBytes > 0 ? (long?)hit.ExpectedSizeBytes : null,
                            ExpectedSha256 = hit.Sha256,
                            MatchMethod = "sha256",
                            Sha256Verified = true,
                            MatchNote = "Exact SHA-256 digest matches " + hit.Source + " entry '" + hit.Id + "'."
                        };
                    }
                }

                // 2. Exact filename/alias + exact byte size match.
                if (fileNames.Count > 0 && sizeBytes > 0) {
                    var hit = searchPool
                        .Where(t =>
                            t.ExpectedSizeBytes > 0 &&
                            (t.ExpectedSizeBytes == sizeBytes || (primaryShardSizeBytes > 0 && t.ExpectedSizeBytes == primaryShardSizeBytes)) &&
                            t.Names.Any(n => fileNames.Contains(n)))
                        .OrderByDescending(t => t.Source == "catalog_v2")
                        .ThenByDescending(t => t.IsPrimaryCatalogRow)
                        .FirstOrDefault();
                    if (hit != null) {
                        return new ZeroDupCatalogMatch {
                            MatchedSource = hit.Source,
                            MatchedId = hit.Id,
                            MatchedName = hit.Name,
                            MatchedRole = hit.Role,
                            MatchedArtifactName = hit.ArtifactName,
                            ExpectedSizeBytes = hit.ExpectedSizeBytes,
                            ExpectedSha256 = hit.Sha256,
                            MatchMethod = "filename_and_size",
                            Sha256Verified = false,
                            MatchNote = "Filename and exact byte size match " + hit.Source + " entry '" + hit.Id + "'. Verify SHA-256 before launch if required."
                        };
                    }
                }

                // 3. Exact filename/alias match.
                if (options.AllowFilenameOnlyMatch && fileNames.Count > 0) {
                    var hit = searchPool
                        .Where(t => ArchCompatible(arch, t.Arch) && t.Names.Any(n => fileNames.Contains(n)))
                        .OrderByDescending(t => t.Source == "catalog_v2")
                        .ThenByDescending(t => t.IsPrimaryCatalogRow)
                        .FirstOrDefault();
                    if (hit != null) {
                        return new ZeroDupCatalogMatch {
                            MatchedSource = hit.Source,
                            MatchedId = hit.Id,
                            MatchedName = hit.Name,
                            MatchedRole = hit.Role,
                            MatchedArtifactName = hit.ArtifactName,
                            ExpectedSizeBytes = hit.ExpectedSizeBytes > 0 ? (long?)hit.ExpectedSizeBytes : null,
                            ExpectedSha256 = hit.Sha256,
                            MatchMethod = "filename",
                            Sha256Verified = false,
                            MatchNote = "Filename matches " + hit.Source + " entry '" + hit.Id + "'; size or SHA-256 not yet verified."
                        };
                    }
                }

                // 4. Exact byte size match (only when arch is compatible and size > 0).
                if (allowSizeOnly && options.AllowSizeOnlyMatch && sizeBytes > 0) {
                    var sizeHits = searchPool
                        .Where(t =>
                            t.ExpectedSizeBytes > 0 &&
                            (t.ExpectedSizeBytes == sizeBytes || (primaryShardSizeBytes > 0 && t.ExpectedSizeBytes == primaryShardSizeBytes)) &&
                            ArchCompatible(arch, t.Arch))
                        .OrderByDescending(t => t.Source == "catalog_v2")
                        .ThenByDescending(t => t.IsPrimaryCatalogRow)
                        .ToList();
                    if (sizeHits.Count == 1 || (sizeHits.Count > 1 && sizeHits.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)) {
                        var hit = sizeHits[0];
                        return new ZeroDupCatalogMatch {
                            MatchedSource = hit.Source,
                            MatchedId = hit.Id,
                            MatchedName = hit.Name,
                            MatchedRole = hit.Role,
                            MatchedArtifactName = hit.ArtifactName,
                            ExpectedSizeBytes = hit.ExpectedSizeBytes,
                            ExpectedSha256 = hit.Sha256,
                            MatchMethod = "size",
                            Sha256Verified = false,
                            MatchNote = "Exact byte size matches " + hit.Source + " entry '" + hit.Id + "'; verify SHA-256 before treating as identical."
                        };
                    }
                }

                return null;
            }

            var matched = SearchPool(pool, allowSizeOnly: true);
            if (matched != null) return matched;

            // LM Studio / HF directory scans report non-mmproj companion GGUFs (e.g., LoRA adapters
            // like ajax-adapter-f32.gguf) as model records; check companion catalog targets by
            // SHA-256 or filename (never size-only) before marking unmatched.
            if (!isCompanion) {
                var compPool = targets.Where(t => t.IsCompanion).ToList();
                var compMatched = SearchPool(compPool, allowSizeOnly: false);
                if (compMatched != null) return compMatched;
            }

            return new ZeroDupCatalogMatch {
                MatchedSource = "unmatched",
                MatchMethod = "none",
                Sha256Verified = false,
                MatchNote = "Not listed in built-in Catalog or supplied Catalog v2 document."
            };
        }

        public ZeroDupImportPlan BuildImportPlan(
            LocalModelCacheScanOptions scanOptions = null,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null)
        {
            var report = scanner.Scan(scanOptions);
            return BuildImportPlanFromReport(report, catalogV2Document, planOptions);
        }

        public ZeroDupImportPlan BuildImportPlanFromReport(
            LocalModelCacheScanReport scanReport,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null)
        {
            if (scanReport == null) throw new ArgumentNullException(nameof(scanReport));
            var opts = planOptions ?? new ZeroDupImportPlanOptions();
            var targets = BuildMatchTargets(opts.CatalogEntries, catalogV2Document);

            var planByModelId = new Dictionary<string, CacheReusePlanItem>(StringComparer.Ordinal);
            if (scanReport.ReferencePlan != null) {
                foreach (var p in scanReport.ReferencePlan) {
                    if (p != null && !string.IsNullOrEmpty(p.ModelId))
                        planByModelId[p.ModelId] = p;
                }
            }

            string refDir = LocalModelCacheScanner.GetDefaultReferenceDirectory();
            var firstPlan = scanReport.ReferencePlan?.FirstOrDefault(p => p != null && !string.IsNullOrEmpty(p.RefPath));
            if (firstPlan != null) {
                string parent = Path.GetDirectoryName(firstPlan.RefPath);
                if (!string.IsNullOrWhiteSpace(parent)) refDir = parent;
            }

            var items = new List<ZeroDupImportPlanItem>();
            var countedDownloadMatchKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalDownloadBytesSaved = 0;
            int matchedModelCount = 0;
            int matchedCompanionCount = 0;
            int unmatchedModelCount = 0;
            int duplicateEntryCount = 0;

            var allModels = (scanReport.Models ?? Array.Empty<CacheModelRecord>()).Where(r => r != null).ToList();
            var directMatches = new Dictionary<string, ZeroDupCatalogMatch>(StringComparer.Ordinal);
            foreach (var rec in allModels) {
                long primaryShardSize = (rec.Shards != null && rec.Shards.Length > 0) ? rec.Shards[0].SizeBytes : rec.SizeBytes;
                directMatches[rec.Id] = MatchCandidate(
                    CollectCandidateSha256s(rec),
                    CollectCandidateNames(rec),
                    rec.SizeBytes,
                    primaryShardSize,
                    rec.Architecture,
                    isCompanion: false,
                    targets: targets,
                    options: opts);
            }

            // Propagate catalog matches across duplicate groups (identical size + content fingerprint),
            // e.g. when an Ollama sha256-* blob duplicates a named LM Studio/HF GGUF file.
            int MatchRank(ZeroDupCatalogMatch m)
            {
                if (m == null || !m.IsMatched) return 0;
                int methodScore = m.MatchMethod == "sha256" ? 40
                    : m.MatchMethod == "filename_and_size" ? 30
                    : m.MatchMethod == "filename" ? 20
                    : 10;
                int srcScore = m.MatchedSource == "catalog_v2" ? 5 : 0;
                return methodScore + srcScore;
            }

            var groupBestMatch = new Dictionary<string, Tuple<string, ZeroDupCatalogMatch>>(StringComparer.Ordinal);
            foreach (var rec in allModels) {
                if (string.IsNullOrEmpty(rec.DuplicateGroupId)) continue;
                var m = directMatches[rec.Id];
                if (!m.IsMatched) continue;
                if (!groupBestMatch.TryGetValue(rec.DuplicateGroupId, out var current) || MatchRank(m) > MatchRank(current.Item2))
                    groupBestMatch[rec.DuplicateGroupId] = Tuple.Create(rec.Id, m);
            }

            foreach (var rec in allModels) {
                if (directMatches[rec.Id].IsMatched || string.IsNullOrEmpty(rec.DuplicateGroupId)) continue;
                if (!groupBestMatch.TryGetValue(rec.DuplicateGroupId, out var best)) continue;
                var peerMatch = best.Item2;
                directMatches[rec.Id] = new ZeroDupCatalogMatch {
                    MatchedSource = peerMatch.MatchedSource,
                    MatchedId = peerMatch.MatchedId,
                    MatchedName = peerMatch.MatchedName,
                    MatchedRole = peerMatch.MatchedRole,
                    MatchedArtifactName = peerMatch.MatchedArtifactName,
                    ExpectedSizeBytes = peerMatch.ExpectedSizeBytes,
                    ExpectedSha256 = peerMatch.ExpectedSha256,
                    MatchMethod = "duplicate_group",
                    Sha256Verified = peerMatch.Sha256Verified &&
                        !string.IsNullOrEmpty(rec.Fingerprint) &&
                        !rec.Fingerprint.StartsWith("sampled-sha256:", StringComparison.OrdinalIgnoreCase),
                    MatchNote = "Identical content fingerprint & size to matched copy '" + best.Item1 +
                        "' in duplicate group " + rec.DuplicateGroupId + "."
                };
            }

            foreach (var rec in allModels) {
                planByModelId.TryGetValue(rec.Id, out var reuse);
                var match = directMatches[rec.Id];

                bool isCompanionMatch = match.IsMatched && IsCompanionRole(match.MatchedRole);
                string itemRole = isCompanionMatch ? match.MatchedRole : "model";
                if (rec.IsDuplicate) duplicateEntryCount++;
                if (match.IsMatched) {
                    if (isCompanionMatch) matchedCompanionCount++;
                    else matchedModelCount++;
                } else {
                    unmatchedModelCount++;
                }

                // Count each matched catalog/catalog_v2 artifact ONCE for download savings so duplicate
                // copies across .ollama/.lmstudio/HF are tracked under DuplicateReclaimableBytes instead.
                long downloadSaved = 0;
                if (match.IsMatched) {
                    string uniqueMatchKey = match.MatchedSource + ":" + match.MatchedId + ":" + match.MatchedRole +
                        (isCompanionMatch ? ":" + (match.MatchedArtifactName ?? "") : "");
                    if (countedDownloadMatchKeys.Add(uniqueMatchKey))
                        downloadSaved = Math.Max(0L, rec.SizeBytes);
                }
                totalDownloadBytesSaved = SaturatingAdd(totalDownloadBytesSaved, downloadSaved);

                if (match.IsMatched || opts.IncludeUnmatchedModels) {
                    string reason = match.IsMatched
                        ? (downloadSaved > 0
                            ? "Reusing existing local cache (" + rec.Source + ") avoids downloading " + BytesToGiB(downloadSaved).ToString("0.00", CultureInfo.InvariantCulture) + " GiB."
                            : "Duplicate local copy of already-matched " + match.MatchedId + "; link to canonical copy to avoid wasted space.")
                        : "Local GGUF found in " + rec.Source + " cache (no built-in catalog match). Zero-copy link plan only.";

                    items.Add(new ZeroDupImportPlanItem {
                        CacheModelId = rec.Id,
                        DisplayName = rec.DisplayName,
                        Role = itemRole,
                        CacheSource = rec.Source,
                        SourceRef = rec.SourceRef,
                        Architecture = rec.Architecture,
                        SourcePath = reuse?.SourcePath ?? rec.ResolvedPath,
                        CanonicalPath = reuse?.CanonicalPath ?? rec.ResolvedPath,
                        TargetRefPath = reuse?.RefPath ?? Path.Combine(refDir, SafeRefFileName(rec.EntryPath, SafeRefFileName(rec.Id, "model") + ".gguf")),
                        Action = "read_only_plan",
                        SuggestedLinkType = reuse?.SuggestedLinkType ?? (rec.AlreadyLinkedToCanonical ? "already_linked" : "symlink"),
                        SameFilesystem = reuse?.SameFilesystem,
                        AlreadyLinked = reuse?.AlreadyLinked ?? rec.AlreadyLinkedToCanonical,
                        IsDuplicate = rec.IsDuplicate,
                        SizeBytes = rec.SizeBytes,
                        SizeGiB = BytesToGiB(rec.SizeBytes),
                        DownloadBytesSavedIfReused = downloadSaved,
                        DownloadGiBSavedIfReused = BytesToGiB(downloadSaved),
                        DuplicateReclaimableBytesIfLinked = rec.ReclaimableBytesIfLinked,
                        DuplicateReclaimableGiBIfLinked = BytesToGiB(rec.ReclaimableBytesIfLinked),
                        Fingerprint = rec.Fingerprint,
                        HashMethod = rec.HashMethod,
                        DeclaredSha256 = rec.DeclaredSha256,
                        DigestVerified = rec.DigestVerified,
                        Match = match,
                        Reason = reason,
                        Shards = reuse?.Shards ?? Array.Empty<CacheReuseShardPlan>()
                    });
                }

                if (opts.IncludeCompanions && rec.Companions != null) {
                    var compPlanList = reuse?.Companions ?? Array.Empty<CacheReuseCompanionPlan>();
                    for (int ci = 0; ci < rec.Companions.Length; ci++) {
                        var comp = rec.Companions[ci];
                        if (comp == null) continue;
                        var cPlan = compPlanList.FirstOrDefault(cp =>
                            string.Equals(cp.SourcePath, comp.ResolvedPath, StringComparison.OrdinalIgnoreCase));
                        var cMatch = MatchCandidate(
                            CollectCandidateSha256s(comp),
                            CollectCandidateNames(comp),
                            comp.SizeBytes,
                            comp.SizeBytes,
                            comp.Architecture,
                            isCompanion: true,
                            targets: targets,
                            options: opts);

                        if (!cMatch.IsMatched) continue;
                        matchedCompanionCount++;
                        long compDownloadSaved = 0;
                        string cKey = cMatch.MatchedSource + ":" + cMatch.MatchedId + ":" + cMatch.MatchedRole + ":" + (cMatch.MatchedArtifactName ?? "");
                        if (countedDownloadMatchKeys.Add(cKey))
                            compDownloadSaved = Math.Max(0L, comp.SizeBytes);
                        totalDownloadBytesSaved = SaturatingAdd(totalDownloadBytesSaved, compDownloadSaved);

                        items.Add(new ZeroDupImportPlanItem {
                            CacheModelId = rec.Id + ":companion:" + comp.Role,
                            DisplayName = SafeRefFileName(comp.EntryPath ?? comp.ResolvedPath, comp.Role),
                            Role = comp.Role,
                            CacheSource = comp.Source,
                            SourceRef = comp.SourceRef,
                            Architecture = comp.Architecture,
                            SourcePath = cPlan?.SourcePath ?? comp.ResolvedPath,
                            CanonicalPath = cPlan?.CanonicalPath ?? comp.ResolvedPath,
                            TargetRefPath = cPlan?.RefPath ?? Path.Combine(refDir, SafeRefFileName(comp.EntryPath, SafeRefFileName(comp.Role, "companion") + ".gguf")),
                            Action = "read_only_plan",
                            SuggestedLinkType = cPlan?.SuggestedLinkType ?? (comp.AlreadyLinkedToCanonical ? "already_linked" : "symlink"),
                            SameFilesystem = cPlan?.SameFilesystem,
                            AlreadyLinked = cPlan?.AlreadyLinked ?? comp.AlreadyLinkedToCanonical,
                            IsDuplicate = comp.IsDuplicate,
                            SizeBytes = comp.SizeBytes,
                            SizeGiB = BytesToGiB(comp.SizeBytes),
                            DownloadBytesSavedIfReused = compDownloadSaved,
                            DownloadGiBSavedIfReused = BytesToGiB(compDownloadSaved),
                            DuplicateReclaimableBytesIfLinked = comp.ReclaimableBytesIfLinked,
                            DuplicateReclaimableGiBIfLinked = BytesToGiB(comp.ReclaimableBytesIfLinked),
                            Fingerprint = comp.Fingerprint,
                            HashMethod = comp.HashMethod,
                            DeclaredSha256 = comp.DeclaredSha256,
                            DigestVerified = comp.DigestVerified,
                            Match = cMatch,
                            Reason = compDownloadSaved > 0
                                ? "Reusing cached companion (" + comp.Role + ") avoids downloading " + BytesToGiB(compDownloadSaved).ToString("0.00", CultureInfo.InvariantCulture) + " GiB."
                                : "Duplicate cached companion (" + comp.Role + "); link to canonical copy to save space."
                        });
                    }
                }
            }

            if (opts.IncludeCompanions && scanReport.UnattachedCompanions != null) {
                for (int ui = 0; ui < scanReport.UnattachedCompanions.Length; ui++) {
                    var comp = scanReport.UnattachedCompanions[ui];
                    if (comp == null) continue;
                    var cMatch = MatchCandidate(
                        CollectCandidateSha256s(comp),
                        CollectCandidateNames(comp),
                        comp.SizeBytes,
                        comp.SizeBytes,
                        comp.Architecture,
                        isCompanion: true,
                        targets: targets,
                        options: opts);
                    if (!cMatch.IsMatched) continue;
                    matchedCompanionCount++;
                    long compDownloadSaved = 0;
                    string cKey = cMatch.MatchedSource + ":" + cMatch.MatchedId + ":" + cMatch.MatchedRole + ":" + (cMatch.MatchedArtifactName ?? "");
                    if (countedDownloadMatchKeys.Add(cKey))
                        compDownloadSaved = Math.Max(0L, comp.SizeBytes);
                    totalDownloadBytesSaved = SaturatingAdd(totalDownloadBytesSaved, compDownloadSaved);

                    items.Add(new ZeroDupImportPlanItem {
                        CacheModelId = "unattached-companion-" + (ui + 1).ToString(CultureInfo.InvariantCulture),
                        DisplayName = SafeRefFileName(comp.EntryPath ?? comp.ResolvedPath, comp.Role),
                        Role = comp.Role,
                        CacheSource = comp.Source,
                        SourceRef = comp.SourceRef,
                        Architecture = comp.Architecture,
                        SourcePath = comp.ResolvedPath,
                        CanonicalPath = comp.ResolvedPath,
                        TargetRefPath = Path.Combine(refDir, SafeRefFileName(comp.EntryPath, SafeRefFileName(comp.Role, "companion") + ".gguf")),
                        Action = "read_only_plan",
                        SuggestedLinkType = comp.AlreadyLinkedToCanonical ? "already_linked" : "symlink",
                        AlreadyLinked = comp.AlreadyLinkedToCanonical,
                        IsDuplicate = comp.IsDuplicate,
                        SizeBytes = comp.SizeBytes,
                        SizeGiB = BytesToGiB(comp.SizeBytes),
                        DownloadBytesSavedIfReused = compDownloadSaved,
                        DownloadGiBSavedIfReused = BytesToGiB(compDownloadSaved),
                        DuplicateReclaimableBytesIfLinked = comp.ReclaimableBytesIfLinked,
                        DuplicateReclaimableGiBIfLinked = BytesToGiB(comp.ReclaimableBytesIfLinked),
                        Fingerprint = comp.Fingerprint,
                        HashMethod = comp.HashMethod,
                        DeclaredSha256 = comp.DeclaredSha256,
                        DigestVerified = comp.DigestVerified,
                        Match = cMatch,
                        Reason = compDownloadSaved > 0
                            ? "Reusing unattached cached companion (" + comp.Role + ") avoids downloading " + BytesToGiB(compDownloadSaved).ToString("0.00", CultureInfo.InvariantCulture) + " GiB."
                            : "Duplicate unattached companion (" + comp.Role + "); link to canonical copy to save space."
                    });
                }
            }

            long dupReclaimBytes = Math.Max(0L, scanReport.Summary?.TotalReclaimableBytesIfLinked ?? 0L);
            long combinedBytes = SaturatingAdd(totalDownloadBytesSaved, dupReclaimBytes);
            int uniqueMatchedEntries = countedDownloadMatchKeys.Count;

            return new ZeroDupImportPlan {
                SchemaVersion = ZeroDupImportPlan.Schema,
                ReadOnly = true,
                ModifiedFiles = false,
                RequiresExplicitUserApproval = true,
                ReferenceDirectory = refDir,
                RootsScanned = scanReport.RootsScanned ?? Array.Empty<CacheRootScanStatus>(),
                Summary = new ZeroDupImportPlanSummary {
                    TotalScannedModels = scanReport.Models?.Length ?? 0,
                    TotalPlannedItems = items.Count,
                    MatchedModelCount = matchedModelCount,
                    MatchedUniqueCatalogEntries = uniqueMatchedEntries,
                    MatchedCompanionCount = matchedCompanionCount,
                    UnmatchedModelCount = unmatchedModelCount,
                    DuplicateEntryCount = duplicateEntryCount,
                    RejectedCount = scanReport.Rejected?.Length ?? 0,
                    DownloadBytesSaved = totalDownloadBytesSaved,
                    DownloadGiBSaved = BytesToGiB(totalDownloadBytesSaved),
                    DuplicateReclaimableBytes = dupReclaimBytes,
                    DuplicateReclaimableGiB = BytesToGiB(dupReclaimBytes),
                    CombinedBytesSaved = combinedBytes,
                    CombinedGiBSaved = BytesToGiB(combinedBytes)
                },
                Items = items.ToArray(),
                DuplicateGroups = scanReport.DuplicateGroups ?? Array.Empty<CacheDuplicateGroup>(),
                Rejected = scanReport.Rejected ?? Array.Empty<CacheScanRejection>()
            };
        }
    }
}
