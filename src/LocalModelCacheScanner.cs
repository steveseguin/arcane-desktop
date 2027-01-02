using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace ArcaneDesktop
{
    internal interface ILocalModelCacheScanner
    {
        LocalModelCacheScanReport Scan(LocalModelCacheScanOptions options = null);
    }

    internal sealed class LocalModelCacheRoot
    {
        internal string Source { get; set; } = "lmstudio"; // "ollama" | "lmstudio" | "huggingface"
        internal string Path { get; set; } = "";
    }

    internal sealed class LocalModelCacheScanOptions
    {
        internal IReadOnlyList<LocalModelCacheRoot> Roots { get; set; }
        internal string ReferenceDirectory { get; set; }
        internal string HashMode { get; set; } = "auto"; // "auto" | "full" | "sampled"
        internal int MaxDepth { get; set; } = 8;
    }

    internal sealed class CacheRootScanStatus
    {
        internal string Source { get; set; } = "";
        internal string ConfiguredPath { get; set; } = "";
        internal string ResolvedPath { get; set; } = "";
        internal bool Exists { get; set; }
        internal string Status { get; set; } = ""; // "ok" | "missing" | "not_a_directory" | "unreadable"
    }

    internal sealed class CacheGgufHeaderInfo
    {
        internal uint Version { get; set; }
        internal ulong TensorCount { get; set; }
        internal ulong KvCount { get; set; }
        internal string Architecture { get; set; }
        internal string GeneralName { get; set; }
        internal int? FileType { get; set; }
        internal bool MetadataTruncated { get; set; }
    }

    internal sealed class CacheModelFileInfo
    {
        internal string Source { get; set; } = "";
        internal string Role { get; set; } = "model"; // "model" | "mmproj" | "projector" | "adapter" | "shard"
        internal string SourceRef { get; set; } = "";
        internal string EntryPath { get; set; } = "";
        internal string ResolvedPath { get; set; } = "";
        internal long SizeBytes { get; set; }
        internal uint GgufVersion { get; set; }
        internal ulong TensorCount { get; set; }
        internal ulong KvCount { get; set; }
        internal string Architecture { get; set; }
        internal string GeneralName { get; set; }
        internal int? FileType { get; set; }
        internal string Fingerprint { get; set; } = "";
        internal string HashMethod { get; set; } = "";
        internal string DeclaredSha256 { get; set; }
        internal bool? DigestVerified { get; set; }
        internal string FileIdKey { get; set; }
        internal uint VolumeSerial { get; set; }
        internal uint NumberOfLinks { get; set; }
        internal int? Part { get; set; }
        internal int? TotalParts { get; set; }
        internal bool IsDuplicate { get; set; }
        internal bool AlreadyLinkedToCanonical { get; set; }
        internal string DuplicateGroupId { get; set; }
        internal long ReclaimableBytesIfLinked { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                role = Role,
                source_ref = SourceRef,
                entry_path = EntryPath,
                resolved_path = ResolvedPath,
                size_bytes = SizeBytes,
                gguf_version = GgufVersion,
                tensor_count = TensorCount,
                kv_count = KvCount,
                architecture = Architecture,
                general_name = GeneralName,
                file_type = FileType,
                fingerprint = Fingerprint,
                hash_method = HashMethod,
                declared_sha256 = DeclaredSha256,
                digest_verified = DigestVerified,
                inode_key = FileIdKey,
                part = Part,
                total_parts = TotalParts,
                is_duplicate = IsDuplicate,
                already_linked_to_canonical = AlreadyLinkedToCanonical,
                duplicate_group_id = DuplicateGroupId,
                reclaimable_bytes_if_linked = ReclaimableBytesIfLinked
            };
        }
    }

    internal sealed class CacheModelRecord
    {
        internal string Id { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string Source { get; set; } = "";
        internal string SourceRef { get; set; } = "";
        internal string Architecture { get; set; }
        internal string GeneralName { get; set; }
        internal uint GgufVersion { get; set; }
        internal ulong TensorCount { get; set; }
        internal ulong KvCount { get; set; }
        internal int? FileType { get; set; }
        internal bool IsSplit { get; set; }
        internal int ShardCount { get; set; } = 1;
        internal string EntryPath { get; set; } = "";
        internal string ResolvedPath { get; set; } = "";
        internal long SizeBytes { get; set; }
        internal long CompanionSizeBytes { get; set; }
        internal long TotalSizeBytes { get; set; }
        internal string Fingerprint { get; set; } = "";
        internal string HashMethod { get; set; } = "";
        internal string DeclaredSha256 { get; set; }
        internal bool? DigestVerified { get; set; }
        internal string FileIdKey { get; set; }
        internal bool IsDuplicate { get; set; }
        internal bool AlreadyLinkedToCanonical { get; set; }
        internal string DuplicateGroupId { get; set; }
        internal string DuplicateOfId { get; set; }
        internal long ReclaimableBytesIfLinked { get; set; }
        internal CacheModelFileInfo[] Companions { get; set; } = Array.Empty<CacheModelFileInfo>();
        internal string[] CompanionWarnings { get; set; } = Array.Empty<string>();
        internal CacheModelFileInfo[] Shards { get; set; } = Array.Empty<CacheModelFileInfo>();

        internal object ToPublicJsonObject()
        {
            return new {
                id = Id,
                display_name = DisplayName,
                source = Source,
                source_ref = SourceRef,
                role = "model",
                architecture = Architecture,
                general_name = GeneralName,
                gguf_version = GgufVersion,
                tensor_count = TensorCount,
                kv_count = KvCount,
                file_type = FileType,
                is_split = IsSplit,
                shard_count = ShardCount,
                entry_path = EntryPath,
                resolved_path = ResolvedPath,
                size_bytes = SizeBytes,
                companion_size_bytes = CompanionSizeBytes,
                total_size_bytes = TotalSizeBytes,
                fingerprint = Fingerprint,
                hash_method = HashMethod,
                declared_sha256 = DeclaredSha256,
                digest_verified = DigestVerified,
                inode_key = FileIdKey,
                is_duplicate = IsDuplicate,
                already_linked_to_canonical = AlreadyLinkedToCanonical,
                duplicate_group_id = DuplicateGroupId,
                duplicate_of_id = DuplicateOfId,
                reclaimable_bytes_if_linked = ReclaimableBytesIfLinked,
                companions = (Companions ?? Array.Empty<CacheModelFileInfo>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                companion_warnings = CompanionWarnings ?? Array.Empty<string>(),
                shards = (Shards ?? Array.Empty<CacheModelFileInfo>()).Select(s => s.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class CacheDuplicateGroup
    {
        internal string GroupId { get; set; } = "";
        internal string Kind { get; set; } = "model"; // "model" | "companion"
        internal string CanonicalId { get; set; } = "";
        internal string Fingerprint { get; set; } = "";
        internal string HashMethod { get; set; } = "";
        internal long SizeBytes { get; set; }
        internal int CopyCount { get; set; }
        internal int DistinctPhysicalCopies { get; set; }
        internal long ReclaimableBytesIfLinked { get; set; }
        internal double ReclaimableGiBIfLinked { get; set; }
        internal double ReclaimableGbIfLinked { get; set; }
        internal string[] Members { get; set; } = Array.Empty<string>();

        internal object ToPublicJsonObject()
        {
            return new {
                group_id = GroupId,
                kind = Kind,
                canonical_id = CanonicalId,
                fingerprint = Fingerprint,
                hash_method = HashMethod,
                size_bytes = SizeBytes,
                copy_count = CopyCount,
                distinct_physical_copies = DistinctPhysicalCopies,
                reclaimable_bytes_if_linked = ReclaimableBytesIfLinked,
                reclaimable_gib_if_linked = ReclaimableGiBIfLinked,
                reclaimable_gb_if_linked = ReclaimableGbIfLinked,
                members = Members ?? Array.Empty<string>()
            };
        }
    }

    internal sealed class CacheReuseCompanionPlan
    {
        internal string Role { get; set; } = "";
        internal string RefPath { get; set; } = "";
        internal string SourcePath { get; set; } = "";
        internal string CanonicalPath { get; set; } = "";
        internal string Action { get; set; } = "read_only_plan";
        internal string SuggestedLinkType { get; set; } = "";
        internal bool? SameFilesystem { get; set; }
        internal bool AlreadyLinked { get; set; }
        internal long ReclaimableBytes { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                role = Role,
                ref_path = RefPath,
                source_path = SourcePath,
                canonical_path = CanonicalPath,
                action = Action,
                suggested_link_type = SuggestedLinkType,
                same_filesystem = SameFilesystem,
                already_linked = AlreadyLinked,
                reclaimable_bytes = ReclaimableBytes
            };
        }
    }

    internal sealed class CacheReuseShardPlan
    {
        internal int Part { get; set; }
        internal int TotalParts { get; set; }
        internal string RefPath { get; set; } = "";
        internal string SourcePath { get; set; } = "";
        internal string CanonicalPath { get; set; } = "";
        internal string SuggestedLinkType { get; set; } = "";
        internal bool? SameFilesystem { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                part = Part,
                total_parts = TotalParts,
                ref_path = RefPath,
                source_path = SourcePath,
                canonical_path = CanonicalPath,
                suggested_link_type = SuggestedLinkType,
                same_filesystem = SameFilesystem
            };
        }
    }

    internal sealed class CacheReusePlanItem
    {
        internal string ModelId { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string Role { get; set; } = "model";
        internal string RefPath { get; set; } = "";
        internal string SourcePath { get; set; } = "";
        internal string CanonicalPath { get; set; } = "";
        internal string Action { get; set; } = "read_only_plan";
        internal string SuggestedLinkType { get; set; } = ""; // "hardlink" | "symlink" | "already_linked"
        internal bool? SameFilesystem { get; set; }
        internal bool AlreadyLinked { get; set; }
        internal long ReclaimableBytes { get; set; }
        internal string Reason { get; set; } = "";
        internal CacheReuseShardPlan[] Shards { get; set; } = Array.Empty<CacheReuseShardPlan>();
        internal CacheReuseCompanionPlan[] Companions { get; set; } = Array.Empty<CacheReuseCompanionPlan>();

        internal object ToPublicJsonObject()
        {
            return new {
                model_id = ModelId,
                display_name = DisplayName,
                role = Role,
                ref_path = RefPath,
                source_path = SourcePath,
                canonical_path = CanonicalPath,
                action = Action,
                suggested_link_type = SuggestedLinkType,
                same_filesystem = SameFilesystem,
                already_linked = AlreadyLinked,
                reclaimable_bytes = ReclaimableBytes,
                reason = Reason,
                shards = (Shards ?? Array.Empty<CacheReuseShardPlan>()).Select(s => s.ToPublicJsonObject()).ToArray(),
                companions = (Companions ?? Array.Empty<CacheReuseCompanionPlan>()).Select(c => c.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class CacheScanRejection
    {
        internal string Source { get; set; } = "unknown";
        internal string Path { get; set; } = "";
        internal string ReasonCode { get; set; } = "";
        internal string Detail { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new {
                source = Source,
                path = Path,
                reason_code = ReasonCode,
                detail = Detail
            };
        }
    }

    internal sealed class LocalModelCacheScanSummary
    {
        internal int TotalModelEntries { get; set; }
        internal int UniqueModelCount { get; set; }
        internal int DuplicateModelEntries { get; set; }
        internal int UnattachedCompanionCount { get; set; }
        internal int RejectedCount { get; set; }
        internal long TotalLogicalBytes { get; set; }
        internal long TotalPhysicalUniqueBytes { get; set; }
        internal long TotalReclaimableBytesIfLinked { get; set; }
        internal double TotalReclaimableGiBIfLinked { get; set; }
        internal double TotalReclaimableGbIfLinked { get; set; }
        internal long TotalBytesAfterLinking { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                total_model_entries = TotalModelEntries,
                unique_model_count = UniqueModelCount,
                duplicate_model_entries = DuplicateModelEntries,
                unattached_companion_count = UnattachedCompanionCount,
                rejected_count = RejectedCount,
                total_logical_bytes = TotalLogicalBytes,
                total_physical_unique_bytes = TotalPhysicalUniqueBytes,
                total_reclaimable_bytes_if_linked = TotalReclaimableBytesIfLinked,
                total_reclaimable_gib_if_linked = TotalReclaimableGiBIfLinked,
                total_reclaimable_gb_if_linked = TotalReclaimableGbIfLinked,
                total_bytes_after_linking = TotalBytesAfterLinking
            };
        }
    }

    internal sealed class LocalModelCacheScanReport
    {
        internal string SchemaVersion { get; set; } = LocalModelCacheScanner.SchemaVersion;
        internal bool ReadOnly { get; set; } = true;
        internal bool ModifiedFiles { get; set; } = false;
        internal string HashMode { get; set; } = "auto";
        internal CacheRootScanStatus[] RootsScanned { get; set; } = Array.Empty<CacheRootScanStatus>();
        internal LocalModelCacheScanSummary Summary { get; set; } = new LocalModelCacheScanSummary();
        internal double TotalReclaimableGiBIfLinked { get; set; }
        internal double TotalReclaimableGbIfLinked { get; set; }
        internal CacheModelRecord[] Models { get; set; } = Array.Empty<CacheModelRecord>();
        internal CacheModelFileInfo[] UnattachedCompanions { get; set; } = Array.Empty<CacheModelFileInfo>();
        internal CacheDuplicateGroup[] DuplicateGroups { get; set; } = Array.Empty<CacheDuplicateGroup>();
        internal CacheReusePlanItem[] ReferencePlan { get; set; } = Array.Empty<CacheReusePlanItem>();
        internal CacheScanRejection[] Rejected { get; set; } = Array.Empty<CacheScanRejection>();

        internal object ToPublicJsonObject()
        {
            return new {
                schema_version = SchemaVersion,
                read_only = ReadOnly,
                modified_files = ModifiedFiles,
                hash_mode = HashMode,
                size_unit = "binary_gib_1024_3",
                roots_scanned = (RootsScanned ?? Array.Empty<CacheRootScanStatus>()).Select(r => new {
                    source = r.Source,
                    configured_path = r.ConfiguredPath,
                    resolved_path = r.ResolvedPath,
                    exists = r.Exists,
                    status = r.Status
                }).ToArray(),
                summary = (Summary ?? new LocalModelCacheScanSummary()).ToPublicJsonObject(),
                total_reclaimable_gib_if_linked = TotalReclaimableGiBIfLinked,
                total_reclaimable_gb_if_linked = TotalReclaimableGbIfLinked,
                models = (Models ?? Array.Empty<CacheModelRecord>()).Select(m => m.ToPublicJsonObject()).ToArray(),
                unattached_companions = (UnattachedCompanions ?? Array.Empty<CacheModelFileInfo>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                duplicate_groups = (DuplicateGroups ?? Array.Empty<CacheDuplicateGroup>()).Select(g => g.ToPublicJsonObject()).ToArray(),
                reference_plan = (ReferencePlan ?? Array.Empty<CacheReusePlanItem>()).Select(p => p.ToPublicJsonObject()).ToArray(),
                rejected = (Rejected ?? Array.Empty<CacheScanRejection>()).Select(x => x.ToPublicJsonObject()).ToArray()
            };
        }
    }

    // Strictly read-only, zero-dependency local GGUF model cache scanner.
    // Mirrors b70-optimization-lab/tools/scan_local_models.py across Ollama, LM Studio,
    // and Hugging Face Hub caches. Never creates, edits, links, moves, or deletes files.
    internal sealed class LocalModelCacheScanner : ILocalModelCacheScanner
    {
        internal const string SchemaVersion = "1.0";
        const double DecimalGb = 1000000000.0;
        const double BinaryGiB = 1073741824.0;

        // Security & DoS bounds
        const long MaxManifestBytes = 4L * 1024L * 1024L;
        const int MaxKvScanEntries = 512;
        const ulong MaxKvCountSanity = 1000000UL;
        const ulong MaxTensorCountSanity = 100000000UL;
        const long MaxMetadataBytes = 16L * 1024L * 1024L;
        const ulong MaxStringSkipBytes = 2UL * 1024UL * 1024UL;
        const int MaxStringCaptureChars = 256;
        const ulong MaxArrayElements = 10000000UL;
        const int MaxArrayDepth = 4;
        const int MaxReparseHops = 32;

        // Hashing bounds
        const long FullHashMaxBytes = 64L * 1024L * 1024L;
        const int SampleChunkBytes = 4 * 1024 * 1024;
        const int HashStreamChunkBytes = 1024 * 1024;

        // GGUF metadata type constants
        static readonly byte[] GgufMagic = { (byte)'G', (byte)'G', (byte)'U', (byte)'F' };
        static readonly int[] GgufScalarSizes = {
            1, // UINT8
            1, // INT8
            2, // UINT16
            2, // INT16
            4, // UINT32
            4, // INT32
            4, // FLOAT32
            1, // BOOL
            0, // STRING (8)
            0, // ARRAY (9)
            8, // UINT64
            8, // INT64
            8  // FLOAT64
        };
        const uint GgufTypeString = 8u;
        const uint GgufTypeArray = 9u;

        // Ollama media types
        const string OllamaModelMediaType = "application/vnd.ollama.image.model";
        static readonly HashSet<string> OllamaProjectorMediaTypes =
            new HashSet<string>(StringComparer.Ordinal) {
                "application/vnd.ollama.image.projector",
                "application/vnd.ollama.image.mmproj"
            };
        static readonly HashSet<string> OllamaAdapterMediaTypes =
            new HashSet<string>(StringComparer.Ordinal) {
                "application/vnd.ollama.image.adapter"
            };

        static readonly Regex DigestRegex = new Regex(
            @"^sha256:([0-9a-fA-F]{64})$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex SplitGgufRegex = new Regex(
            @"^(?<base>.+)-(?<part>\d{5})-of-(?<total>\d{5})\.gguf$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ControlCharRegex = new Regex(
            @"[\x00-\x1f\x7f-\x9f]+",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex UnsafeFileNameRegex = new Regex(
            @"[<>:""/\\|?*\x00-\x1f\x7f]+",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Dictionary<string, int> SourcePriority =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) {
                ["lmstudio"] = 0,
                ["huggingface"] = 1,
                ["ollama"] = 2
            };

        // Win32 interop (metadata-only / read-only handles only)
        const uint GENERIC_READ = 0x80000000u;
        const uint FILE_SHARE_READ = 0x00000001u;
        const uint FILE_SHARE_WRITE = 0x00000002u;
        const uint FILE_SHARE_DELETE = 0x00000004u;
        const uint OPEN_EXISTING = 3u;
        const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000u;
        const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000u;
        const uint FILE_NAME_NORMALIZED = 0x0u;
        const uint VOLUME_NAME_DOS = 0x0u;
        const uint FSCTL_GET_REPARSE_POINT = 0x000900A8u;
        const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003u;
        const uint IO_REPARSE_TAG_SYMLINK = 0xA000000Cu;
        const uint SYMLINK_FLAG_RELATIVE = 0x00000001u;
        const int ERROR_FILE_NOT_FOUND = 2;
        const int ERROR_PATH_NOT_FOUND = 3;
        const int ERROR_CANT_RESOLVE_FILENAME = 1921;
        const int ERROR_TOO_MANY_REPARSE_POINTS = 1920;
        const int ERROR_REPARSE_TAG_INVALID = 4393;

        [StructLayout(LayoutKind.Sequential)]
        struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BY_HANDLE_FILE_INFORMATION
        {
            public uint dwFileAttributes;
            public FILETIME ftCreationTime;
            public FILETIME ftLastAccessTime;
            public FILETIME ftLastWriteTime;
            public uint dwVolumeSerialNumber;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint nNumberOfLinks;
            public uint nFileIndexHigh;
            public uint nFileIndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out BY_HANDLE_FILE_INFORMATION lpFileInformation);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle hFile,
            StringBuilder lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            IntPtr lpInBuffer,
            int nInBufferSize,
            byte[] lpOutBuffer,
            int nOutBufferSize,
            out int lpBytesReturned,
            IntPtr lpOverlapped);

        sealed class ScanRejectException : Exception
        {
            internal string ReasonCode { get; }
            internal string Detail { get; }
            internal string RejectPath { get; }

            internal ScanRejectException(string reasonCode, string detail, string path = null)
                : base(detail)
            {
                ReasonCode = reasonCode;
                Detail = detail;
                RejectPath = path;
            }
        }

        sealed class ValidatedFileEntry
        {
            internal string Source;
            internal string Role;
            internal string SourceRef;
            internal string EntryPath;
            internal string ResolvedPath;
            internal long SizeBytes;
            internal uint VolumeSerial;
            internal uint NumberOfLinks;
            internal string FileIdKey;
            internal CacheGgufHeaderInfo Header;
            internal string Fingerprint;
            internal string HashMethod;
            internal string DeclaredSha256;
            internal bool? DigestVerified;
            internal int? Part;
            internal int? TotalParts;

            internal CacheModelFileInfo ToInfo()
            {
                return new CacheModelFileInfo {
                    Source = Source,
                    Role = Role,
                    SourceRef = SourceRef,
                    EntryPath = EntryPath,
                    ResolvedPath = ResolvedPath,
                    SizeBytes = SizeBytes,
                    GgufVersion = Header.Version,
                    TensorCount = Header.TensorCount,
                    KvCount = Header.KvCount,
                    Architecture = Header.Architecture,
                    GeneralName = Header.GeneralName,
                    FileType = Header.FileType,
                    Fingerprint = Fingerprint,
                    HashMethod = HashMethod,
                    DeclaredSha256 = DeclaredSha256,
                    DigestVerified = DigestVerified,
                    FileIdKey = FileIdKey,
                    VolumeSerial = VolumeSerial,
                    NumberOfLinks = NumberOfLinks,
                    Part = Part,
                    TotalParts = TotalParts
                };
            }
        }

        sealed class ModelCandidate
        {
            internal string Id;
            internal string DisplayName;
            internal string Source;
            internal string SourceRef;
            internal ValidatedFileEntry Primary;
            internal List<ValidatedFileEntry> Shards = new List<ValidatedFileEntry>();
            internal List<ValidatedFileEntry> Companions = new List<ValidatedFileEntry>();
            internal List<string> CompanionWarnings = new List<string>();

            internal bool IsSplit => Shards.Count > 1;
            internal long ModelSizeBytes => Shards.Count > 0 ? Shards.Sum(s => s.SizeBytes) : Primary.SizeBytes;
            internal long CompanionSizeBytes => Companions.Sum(c => c.SizeBytes);
            internal long TotalSizeBytes => ModelSizeBytes + CompanionSizeBytes;

            internal string ComputeFingerprint()
            {
                if (!IsSplit) return Primary.Fingerprint;
                using (var sha = SHA256.Create()) {
                    var sb = new StringBuilder();
                    foreach (var s in Shards) {
                        sb.Append(s.Part.GetValueOrDefault().ToString(CultureInfo.InvariantCulture))
                          .Append('/')
                          .Append(s.TotalParts.GetValueOrDefault().ToString(CultureInfo.InvariantCulture))
                          .Append(':')
                          .Append(s.SizeBytes.ToString(CultureInfo.InvariantCulture))
                          .Append(':')
                          .Append(s.Fingerprint)
                          .Append('\n');
                    }
                    byte[] digest = sha.ComputeHash(Encoding.ASCII.GetBytes(sb.ToString()));
                    return "split-sha256:" + BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
                }
            }

            internal string HashMethod => IsSplit ? "split_composite" : Primary.HashMethod;

            internal string PhysicalKey
            {
                get {
                    if (!IsSplit) return Primary.FileIdKey;
                    if (Shards.Any(s => string.IsNullOrEmpty(s.FileIdKey))) return null;
                    return "split:" + string.Join("|", Shards.Select(s => s.FileIdKey));
                }
            }

            internal string DedupKey => ModelSizeBytes.ToString(CultureInfo.InvariantCulture) + "|" + ComputeFingerprint();
        }

        internal static List<LocalModelCacheRoot> GetDefaultCacheRoots()
        {
            var roots = new List<LocalModelCacheRoot>();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string ollamaEnv = Environment.GetEnvironmentVariable("OLLAMA_MODELS");
            if (!string.IsNullOrWhiteSpace(ollamaEnv))
                roots.Add(new LocalModelCacheRoot { Source = "ollama", Path = ollamaEnv.Trim() });
            if (!string.IsNullOrWhiteSpace(home))
                roots.Add(new LocalModelCacheRoot { Source = "ollama", Path = Path.Combine(home, ".ollama", "models") });

            if (!string.IsNullOrWhiteSpace(home)) {
                roots.Add(new LocalModelCacheRoot { Source = "lmstudio", Path = Path.Combine(home, ".lmstudio", "models") });
                roots.Add(new LocalModelCacheRoot { Source = "lmstudio", Path = Path.Combine(home, ".cache", "lm-studio", "models") });
            }

            string hfHome = Environment.GetEnvironmentVariable("HF_HOME");
            if (!string.IsNullOrWhiteSpace(hfHome))
                roots.Add(new LocalModelCacheRoot { Source = "huggingface", Path = Path.Combine(hfHome.Trim(), "hub") });
            if (!string.IsNullOrWhiteSpace(home))
                roots.Add(new LocalModelCacheRoot { Source = "huggingface", Path = Path.Combine(home, ".cache", "huggingface", "hub") });
            return roots;
        }

        internal static string GetDefaultReferenceDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
                return Path.Combine(localAppData, "Arcane", "model-refs");
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home ?? ".", ".arcane", "model-refs");
        }

        static string SanitizeText(string value, int maxLen = MaxStringCaptureChars)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string cleaned = ControlCharRegex.Replace(value, " ").Trim();
            if (cleaned.Length > maxLen) cleaned = cleaned.Substring(0, maxLen);
            return cleaned;
        }

        static string SanitizeFileName(string name, string fallback = "model.gguf")
        {
            string raw = (name ?? "").Replace('\\', '/');
            int slash = raw.LastIndexOf('/');
            string baseName = slash >= 0 ? raw.Substring(slash + 1) : raw;
            baseName = UnsafeFileNameRegex.Replace(baseName, "_").Trim(' ', '.');
            if (string.IsNullOrEmpty(baseName) || baseName == "." || baseName == "..")
                baseName = fallback;
            if (SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(baseName))
                baseName = "_" + baseName;
            if (baseName.Length > 160) {
                int dot = baseName.LastIndexOf('.');
                if (dot > 0 && baseName.Length - dot - 1 <= 12) {
                    string ext = baseName.Substring(dot);
                    baseName = baseName.Substring(0, 160 - ext.Length) + ext;
                } else {
                    baseName = baseName.Substring(0, 160);
                }
            }
            return baseName;
        }

        static bool HasPathTraversalToken(string rawRef)
        {
            if (string.IsNullOrEmpty(rawRef) || rawRef.IndexOf('\0') >= 0) return true;
            if (rawRef.StartsWith("/", StringComparison.Ordinal) || rawRef.StartsWith("\\", StringComparison.Ordinal)) return true;
            if (rawRef.Length >= 2 && rawRef[1] == ':' && char.IsLetter(rawRef[0])) return true;
            string[] parts = rawRef.Split('/', '\\');
            return parts.Any(p => p == "..");
        }

        static bool PathContainsParentSegment(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string[] parts = path.Split('/', '\\');
            return parts.Any(p => p == "..");
        }

        static string NormalizeWinFinalPath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            if (raw.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                return @"\\" + raw.Substring(8);
            if (raw.StartsWith(@"\\?\", StringComparison.Ordinal))
                return raw.Substring(4);
            return raw;
        }

        static string NormalizeComparePath(string path)
        {
            string full = Path.GetFullPath(NormalizeWinFinalPath(path));
            string root = Path.GetPathRoot(full);
            if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        static bool IsWithinRoot(string candidatePath, string resolvedRoot)
        {
            string normCand = NormalizeComparePath(candidatePath);
            string normRoot = NormalizeComparePath(resolvedRoot);
            if (string.Equals(normCand, normRoot, StringComparison.OrdinalIgnoreCase))
                return true;
            string prefix = normRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? normRoot
                : normRoot + Path.DirectorySeparatorChar;
            return normCand.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        static bool IsReparsePoint(string path, out bool exists, out bool isDirectory)
        {
            exists = false;
            isDirectory = false;
            try {
                FileAttributes attrs = File.GetAttributes(path);
                exists = true;
                isDirectory = (attrs & FileAttributes.Directory) != 0;
                return (attrs & FileAttributes.ReparsePoint) != 0;
            } catch (FileNotFoundException) {
                return false;
            } catch (DirectoryNotFoundException) {
                return false;
            } catch {
                return false;
            }
        }

        static bool TryReadReparseTarget(string linkPath, out string targetPath)
        {
            targetPath = null;
            using (SafeFileHandle handle = CreateFileW(
                linkPath,
                0,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero)) {
                if (handle.IsInvalid) return false;
                byte[] buffer = new byte[16384];
                if (!DeviceIoControl(handle, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buffer, buffer.Length, out int bytesReturned, IntPtr.Zero))
                    return false;
                if (bytesReturned < 16) return false;
                uint tag = BitConverter.ToUInt32(buffer, 0);
                ushort subOffset = BitConverter.ToUInt16(buffer, 8);
                ushort subLength = BitConverter.ToUInt16(buffer, 10);
                string substitute;
                bool isRelative = false;

                if (tag == IO_REPARSE_TAG_SYMLINK) {
                    if (bytesReturned < 20) return false;
                    uint flags = BitConverter.ToUInt32(buffer, 16);
                    isRelative = (flags & SYMLINK_FLAG_RELATIVE) != 0;
                    int baseOff = 20 + subOffset;
                    if (baseOff + subLength > bytesReturned || (subLength & 1) != 0) return false;
                    substitute = Encoding.Unicode.GetString(buffer, baseOff, subLength);
                } else if (tag == IO_REPARSE_TAG_MOUNT_POINT) {
                    int baseOff = 16 + subOffset;
                    if (baseOff + subLength > bytesReturned || (subLength & 1) != 0) return false;
                    substitute = Encoding.Unicode.GetString(buffer, baseOff, subLength);
                } else {
                    return false;
                }

                if (string.IsNullOrEmpty(substitute) || substitute.IndexOf('\0') >= 0) return false;
                try {
                    if (isRelative) {
                        string parent = Path.GetDirectoryName(Path.GetFullPath(linkPath));
                        targetPath = Path.GetFullPath(Path.Combine(parent ?? ".", substitute));
                    } else {
                        if (substitute.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase))
                            targetPath = @"\\" + substitute.Substring(8);
                        else if (substitute.StartsWith(@"\??\", StringComparison.Ordinal))
                            targetPath = substitute.Substring(4);
                        else
                            targetPath = substitute;
                        targetPath = Path.GetFullPath(targetPath);
                    }
                } catch (Exception) {
                    return false;
                }
                return true;
            }
        }

        static bool TryGetFinalPath(string path, out string finalPath, out int winError)
        {
            finalPath = null;
            winError = 0;
            using (SafeFileHandle handle = CreateFileW(
                path,
                0,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS,
                IntPtr.Zero)) {
                if (handle.IsInvalid) {
                    winError = Marshal.GetLastWin32Error();
                    return false;
                }
                var sb = new StringBuilder(512);
                uint len = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
                if (len == 0) {
                    winError = Marshal.GetLastWin32Error();
                    return false;
                }
                if (len >= sb.Capacity) {
                    sb = new StringBuilder((int)len + 4);
                    len = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
                    if (len == 0) {
                        winError = Marshal.GetLastWin32Error();
                        return false;
                    }
                }
                finalPath = NormalizeWinFinalPath(sb.ToString());
                return true;
            }
        }

        static string ResolveRootDirectory(string path)
        {
            if (TryGetFinalPath(path, out string finalPath, out int err))
                return NormalizeComparePath(finalPath);
            throw new IOException("Cannot resolve root directory (Win32 error " + err.ToString(CultureInfo.InvariantCulture) + ").");
        }

        static string ResolveWithinRoot(string path, string resolvedRoot)
        {
            if (PathContainsParentSegment(path)) {
                throw new ScanRejectException(
                    "PATH_TRAVERSAL",
                    "Path contains parent-directory traversal component ('..').",
                    path);
            }

            string current = Path.GetFullPath(path);
            var visitedLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Walk reparse points explicitly first so dangling escapes report SYMLINK_ESCAPE
            // and reparse loops fail closed cleanly with SYMLINK_LOOP.
            for (int hop = 0; hop <= MaxReparseHops; hop++) {
                if (!IsReparsePoint(current, out bool exists, out _)) {
                    if (!exists) {
                        if (hop > 0)
                            throw new ScanRejectException("BROKEN_SYMLINK", "Symlink target does not exist.", path);
                        throw new ScanRejectException("MISSING_BLOB", "Referenced file does not exist.", path);
                    }
                    break;
                }

                if (hop == MaxReparseHops || !visitedLinks.Add(NormalizeComparePath(current)))
                    throw new ScanRejectException("SYMLINK_LOOP", "Symlink or reparse point resolves in a loop.", path);

                if (!TryReadReparseTarget(current, out string nextTarget)) {
                    // Fall back to Win32 final-path resolution when reparse buffer cannot be read directly.
                    if (!TryGetFinalPath(current, out string fbFinal, out int fbErr)) {
                        if (fbErr == ERROR_CANT_RESOLVE_FILENAME || fbErr == ERROR_TOO_MANY_REPARSE_POINTS)
                            throw new ScanRejectException("SYMLINK_LOOP", "Symlink resolves in a loop.", path);
                        if (fbErr == ERROR_FILE_NOT_FOUND || fbErr == ERROR_PATH_NOT_FOUND)
                            throw new ScanRejectException("BROKEN_SYMLINK", "Symlink target does not exist.", path);
                        throw new ScanRejectException("UNREADABLE", "Cannot resolve reparse point (Win32 error " + fbErr.ToString(CultureInfo.InvariantCulture) + ").", path);
                    }
                    if (!IsWithinRoot(fbFinal, resolvedRoot))
                        throw new ScanRejectException("SYMLINK_ESCAPE", "Resolved target lies outside configured cache root.", path);
                    return NormalizeComparePath(fbFinal);
                }

                if (!IsWithinRoot(nextTarget, resolvedRoot)) {
                    throw new ScanRejectException(
                        "SYMLINK_ESCAPE",
                        "Resolved target lies outside configured cache root.",
                        path);
                }
                current = nextTarget;
            }

            // Final OS canonicalization catches any reparse point on ancestor directories.
            if (!TryGetFinalPath(current, out string strictFinal, out int winErr)) {
                if (winErr == ERROR_CANT_RESOLVE_FILENAME || winErr == ERROR_TOO_MANY_REPARSE_POINTS)
                    throw new ScanRejectException("SYMLINK_LOOP", "Symlink resolves in a loop.", path);
                if (winErr == ERROR_FILE_NOT_FOUND || winErr == ERROR_PATH_NOT_FOUND) {
                    if (visitedLinks.Count > 0)
                        throw new ScanRejectException("BROKEN_SYMLINK", "Symlink target does not exist.", path);
                    throw new ScanRejectException("MISSING_BLOB", "Referenced file does not exist.", path);
                }
                throw new ScanRejectException("UNREADABLE", "Cannot access path (Win32 error " + winErr.ToString(CultureInfo.InvariantCulture) + ").", path);
            }

            if (!IsWithinRoot(strictFinal, resolvedRoot)) {
                throw new ScanRejectException(
                    "SYMLINK_ESCAPE",
                    "Resolved target lies outside configured cache root.",
                    path);
            }
            return NormalizeComparePath(strictFinal);
        }

        static FileStream OpenRegularReadOnly(string resolvedPath, string resolvedRoot, string displayPath, out BY_HANDLE_FILE_INFORMATION fileInfo)
        {
            if (!IsWithinRoot(resolvedPath, resolvedRoot))
                throw new ScanRejectException("SYMLINK_ESCAPE", "File target lies outside configured cache root.", displayPath);

            SafeFileHandle handle = CreateFileW(
                resolvedPath,
                GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero);

            if (handle.IsInvalid) {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND)
                    throw new ScanRejectException("MISSING_BLOB", "File disappeared before opening.", displayPath);
                if (err == ERROR_CANT_RESOLVE_FILENAME || err == ERROR_TOO_MANY_REPARSE_POINTS)
                    throw new ScanRejectException("SYMLINK_LOOP", "Symlink resolves in a loop.", displayPath);
                throw new ScanRejectException("UNREADABLE", "Cannot open file (Win32 error " + err.ToString(CultureInfo.InvariantCulture) + ").", displayPath);
            }

            if (!GetFileInformationByHandle(handle, out fileInfo)) {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new ScanRejectException("UNREADABLE", "Cannot inspect file handle (Win32 error " + err.ToString(CultureInfo.InvariantCulture) + ").", displayPath);
            }

            const uint FILE_ATTRIBUTE_DIRECTORY = 0x10u;
            const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400u;
            if ((fileInfo.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) {
                handle.Dispose();
                throw new ScanRejectException("SYMLINK_ESCAPE", "Refused to follow unexpected reparse point at open time.", displayPath);
            }
            if ((fileInfo.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) {
                handle.Dispose();
                throw new ScanRejectException("NOT_REGULAR_FILE", "Target is not a regular file.", displayPath);
            }

            return new FileStream(handle, FileAccess.Read, 4096, isAsync: false);
        }

        static string MakeFileIdKey(BY_HANDLE_FILE_INFORMATION info)
        {
            ulong index = ((ulong)info.nFileIndexHigh << 32) | info.nFileIndexLow;
            if (index == 0UL) return null;
            return info.dwVolumeSerialNumber.ToString("X8", CultureInfo.InvariantCulture) + ":" +
                   index.ToString("X16", CultureInfo.InvariantCulture);
        }

        static byte[] ReadExact(Stream stream, int count, string displayPath)
        {
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count) {
                int n = stream.Read(buf, offset, count - offset);
                if (n <= 0) {
                    throw new ScanRejectException(
                        "TRUNCATED_GGUF",
                        "Unexpected end of file while reading GGUF header (needed " + count.ToString(CultureInfo.InvariantCulture) +
                        " bytes, got " + offset.ToString(CultureInfo.InvariantCulture) + ").",
                        displayPath);
                }
                offset += n;
            }
            return buf;
        }

        static string ReadGgufString(Stream stream, long fileSize, ref long budget, string displayPath, bool capture)
        {
            byte[] rawLen = ReadExact(stream, 8, displayPath);
            budget -= 8;
            ulong length = BitConverter.ToUInt64(rawLen, 0);
            if (length > MaxStringSkipBytes) {
                throw new ScanRejectException(
                    "SUSPICIOUS_GGUF_HEADER",
                    "GGUF metadata string length (" + length.ToString(CultureInfo.InvariantCulture) + ") exceeds safe limit.",
                    displayPath);
            }
            if (stream.Position + (long)length > fileSize) {
                throw new ScanRejectException(
                    "TRUNCATED_GGUF",
                    "GGUF metadata string extends beyond end of file.",
                    displayPath);
            }
            if (budget - (long)length < 0)
                return null;
            budget -= (long)length;
            if (capture) {
                int readLen = (int)Math.Min(length, (ulong)(MaxStringCaptureChars * 4));
                byte[] raw = ReadExact(stream, readLen, displayPath);
                if ((long)length > readLen)
                    stream.Seek((long)length - readLen, SeekOrigin.Current);
                return SanitizeText(Encoding.UTF8.GetString(raw));
            }
            stream.Seek((long)length, SeekOrigin.Current);
            return "";
        }

        static bool SkipGgufValue(Stream stream, uint vtype, long fileSize, ref long budget, string displayPath, int depth = 0)
        {
            if (depth > MaxArrayDepth) {
                throw new ScanRejectException(
                    "SUSPICIOUS_GGUF_HEADER",
                    "GGUF metadata array nesting exceeds safe depth.",
                    displayPath);
            }
            if (vtype < GgufScalarSizes.Length && GgufScalarSizes[vtype] > 0) {
                int size = GgufScalarSizes[vtype];
                if (stream.Position + size > fileSize)
                    throw new ScanRejectException("TRUNCATED_GGUF", "GGUF metadata scalar extends beyond end of file.", displayPath);
                if (budget < size) return false;
                budget -= size;
                stream.Seek(size, SeekOrigin.Current);
                return true;
            }
            if (vtype == GgufTypeString)
                return ReadGgufString(stream, fileSize, ref budget, displayPath, capture: false) != null;

            if (vtype == GgufTypeArray) {
                byte[] rawHdr = ReadExact(stream, 12, displayPath);
                budget -= 12;
                uint elemType = BitConverter.ToUInt32(rawHdr, 0);
                ulong count = BitConverter.ToUInt64(rawHdr, 4);
                if (count > MaxArrayElements) {
                    throw new ScanRejectException(
                        "SUSPICIOUS_GGUF_HEADER",
                        "GGUF metadata array length (" + count.ToString(CultureInfo.InvariantCulture) + ") exceeds safe limit.",
                        displayPath);
                }
                if (elemType < GgufScalarSizes.Length && GgufScalarSizes[elemType] > 0) {
                    ulong total = count * (ulong)GgufScalarSizes[elemType];
                    if (total > (ulong)long.MaxValue || stream.Position + (long)total > fileSize)
                        throw new ScanRejectException("TRUNCATED_GGUF", "GGUF metadata array extends beyond end of file.", displayPath);
                    if ((long)total > budget) return false;
                    budget -= (long)total;
                    stream.Seek((long)total, SeekOrigin.Current);
                    return true;
                }
                if (elemType == GgufTypeString || elemType == GgufTypeArray) {
                    ulong minElem = elemType == GgufTypeString ? 8UL : 12UL;
                    if (count > (ulong)(fileSize / (long)minElem) || stream.Position + (long)(count * minElem) > fileSize)
                        throw new ScanRejectException("TRUNCATED_GGUF", "GGUF metadata array extends beyond end of file.", displayPath);
                    for (ulong i = 0; i < count; i++) {
                        if (budget <= 0) return false;
                        if (!SkipGgufValue(stream, elemType, fileSize, ref budget, displayPath, depth + 1))
                            return false;
                    }
                    return true;
                }
                throw new ScanRejectException(
                    "CORRUPT_GGUF_HEADER",
                    "Unknown GGUF metadata array element type: " + elemType.ToString(CultureInfo.InvariantCulture) + ".",
                    displayPath);
            }

            throw new ScanRejectException(
                "CORRUPT_GGUF_HEADER",
                "Unknown GGUF metadata value type: " + vtype.ToString(CultureInfo.InvariantCulture) + ".",
                displayPath);
        }

        static CacheGgufHeaderInfo ParseGgufHeader(Stream stream, long fileSize, string displayPath)
        {
            stream.Seek(0, SeekOrigin.Begin);
            byte[] prefix = new byte[24];
            int got = 0;
            while (got < 24) {
                int n = stream.Read(prefix, got, 24 - got);
                if (n <= 0) break;
                got += n;
            }
            if (got < 4) {
                for (int i = 0; i < got; i++) {
                    if (prefix[i] != GgufMagic[i])
                        throw new ScanRejectException("INVALID_GGUF_MAGIC", "File does not start with GGUF magic bytes.", displayPath);
                }
                throw new ScanRejectException("TRUNCATED_GGUF", "File is truncated (" + got.ToString(CultureInfo.InvariantCulture) + " bytes).", displayPath);
            }
            for (int i = 0; i < 4; i++) {
                if (prefix[i] != GgufMagic[i])
                    throw new ScanRejectException("INVALID_GGUF_MAGIC", "File does not start with GGUF magic bytes.", displayPath);
            }
            if (got < 24) {
                throw new ScanRejectException("TRUNCATED_GGUF",
                    "GGUF header is truncated (" + got.ToString(CultureInfo.InvariantCulture) + " of 24 required bytes).", displayPath);
            }

            uint version = BitConverter.ToUInt32(prefix, 4);
            ulong tensorCount = BitConverter.ToUInt64(prefix, 8);
            ulong kvCount = BitConverter.ToUInt64(prefix, 16);
            if (version != 2u && version != 3u) {
                throw new ScanRejectException("UNSUPPORTED_GGUF_VERSION",
                    "Unsupported GGUF version " + version.ToString(CultureInfo.InvariantCulture) + " (expected 2 or 3).", displayPath);
            }
            if (tensorCount > MaxTensorCountSanity || kvCount > MaxKvCountSanity)
                throw new ScanRejectException("SUSPICIOUS_GGUF_HEADER", "GGUF header declares implausibly large tensor or metadata counts.", displayPath);

            if (kvCount > 0 && (kvCount > (ulong)((fileSize - 24) / 13L) || 24L + (long)(kvCount * 13UL) > fileSize)) {
                throw new ScanRejectException("TRUNCATED_GGUF",
                    "GGUF header declares " + kvCount.ToString(CultureInfo.InvariantCulture) +
                    " metadata entries, exceeding file size (" + fileSize.ToString(CultureInfo.InvariantCulture) + " bytes).",
                    displayPath);
            }

            var header = new CacheGgufHeaderInfo {
                Version = version,
                TensorCount = tensorCount,
                KvCount = kvCount
            };

            long budget = MaxMetadataBytes;
            int scanLimit = (int)Math.Min(kvCount, (ulong)MaxKvScanEntries);
            for (int i = 0; i < scanLimit; i++) {
                if (budget < 12) {
                    header.MetadataTruncated = true;
                    break;
                }
                string key = ReadGgufString(stream, fileSize, ref budget, displayPath, capture: true);
                if (key == null) {
                    header.MetadataTruncated = true;
                    break;
                }
                byte[] rawType = ReadExact(stream, 4, displayPath);
                budget -= 4;
                uint vtype = BitConverter.ToUInt32(rawType, 0);

                if (key == "general.architecture" && vtype == GgufTypeString) {
                    string val = ReadGgufString(stream, fileSize, ref budget, displayPath, capture: true);
                    if (val == null) { header.MetadataTruncated = true; break; }
                    header.Architecture = string.IsNullOrEmpty(val) ? null : val;
                } else if (key == "general.name" && vtype == GgufTypeString) {
                    string val = ReadGgufString(stream, fileSize, ref budget, displayPath, capture: true);
                    if (val == null) { header.MetadataTruncated = true; break; }
                    header.GeneralName = string.IsNullOrEmpty(val) ? null : val;
                } else if (key == "general.file_type" && (vtype == 4u || vtype == 5u)) {
                    byte[] rawFt = ReadExact(stream, 4, displayPath);
                    budget -= 4;
                    header.FileType = vtype == 4u ? (int)BitConverter.ToUInt32(rawFt, 0) : BitConverter.ToInt32(rawFt, 0);
                } else {
                    if (!SkipGgufValue(stream, vtype, fileSize, ref budget, displayPath)) {
                        header.MetadataTruncated = true;
                        break;
                    }
                }

                if (header.Architecture != null && header.GeneralName != null && header.FileType.HasValue)
                    break;
            }
            if (kvCount > (ulong)scanLimit)
                header.MetadataTruncated = true;
            return header;
        }

        static void ComputeFingerprint(Stream stream, long fileSize, string hashMode, out string fingerprint, out string hashMethod)
        {
            bool useFull = string.Equals(hashMode, "full", StringComparison.OrdinalIgnoreCase) ||
                           (string.Equals(hashMode, "auto", StringComparison.OrdinalIgnoreCase) && fileSize <= FullHashMaxBytes);
            using (var sha = SHA256.Create()) {
                byte[] buf = new byte[HashStreamChunkBytes];
                if (useFull) {
                    stream.Seek(0, SeekOrigin.Begin);
                    int n;
                    while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                        sha.TransformBlock(buf, 0, n, buf, 0);
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    fingerprint = "sha256:" + BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    hashMethod = "sha256_full";
                    return;
                }

                byte[] sizeBytes = BitConverter.GetBytes((ulong)fileSize);
                sha.TransformBlock(sizeBytes, 0, sizeBytes.Length, sizeBytes, 0);
                var offsets = new List<long> { 0L };
                if (fileSize > SampleChunkBytes) {
                    long mid = Math.Max(0L, (fileSize / 2L) - (SampleChunkBytes / 2L));
                    long tail = Math.Max(0L, fileSize - SampleChunkBytes);
                    offsets.Add(mid);
                    offsets.Add(tail);
                }
                foreach (long offset in offsets) {
                    stream.Seek(offset, SeekOrigin.Begin);
                    int remaining = SampleChunkBytes;
                    while (remaining > 0) {
                        int n = stream.Read(buf, 0, Math.Min(buf.Length, remaining));
                        if (n <= 0) break;
                        sha.TransformBlock(buf, 0, n, buf, 0);
                        remaining -= n;
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                fingerprint = "sampled-sha256:" + BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                hashMethod = "sha256_sampled_3x4m";
            }
        }

        static ValidatedFileEntry ValidateGgufFile(
            string source,
            string role,
            string sourceRef,
            string entryPath,
            string resolvedRoot,
            string hashMode,
            string declaredSha256 = null,
            long? expectedSize = null,
            int? part = null,
            int? totalParts = null)
        {
            string resolvedPath = ResolveWithinRoot(entryPath, resolvedRoot);
            BY_HANDLE_FILE_INFORMATION fi;
            CacheGgufHeaderInfo header;
            string fingerprint;
            string hashMethod;
            long fileSize;

            using (FileStream fs = OpenRegularReadOnly(resolvedPath, resolvedRoot, entryPath, out fi)) {
                fileSize = ((long)fi.nFileSizeHigh << 32) | fi.nFileSizeLow;
                if (expectedSize.HasValue) {
                    if (fileSize < expectedSize.Value) {
                        throw new ScanRejectException("TRUNCATED_GGUF",
                            "File size (" + fileSize.ToString(CultureInfo.InvariantCulture) +
                            ") is smaller than manifest declared size (" + expectedSize.Value.ToString(CultureInfo.InvariantCulture) + ").",
                            entryPath);
                    }
                    if (fileSize > expectedSize.Value) {
                        throw new ScanRejectException("SIZE_MISMATCH",
                            "File size (" + fileSize.ToString(CultureInfo.InvariantCulture) +
                            ") does not match manifest declared size (" + expectedSize.Value.ToString(CultureInfo.InvariantCulture) + ").",
                            entryPath);
                    }
                }
                header = ParseGgufHeader(fs, fileSize, entryPath);
                ComputeFingerprint(fs, fileSize, hashMode, out fingerprint, out hashMethod);
            }

            bool? digestVerified = null;
            if (declaredSha256 != null && hashMethod == "sha256_full")
                digestVerified = string.Equals(fingerprint, declaredSha256, StringComparison.OrdinalIgnoreCase);

            return new ValidatedFileEntry {
                Source = source,
                Role = role,
                SourceRef = sourceRef,
                EntryPath = entryPath,
                ResolvedPath = resolvedPath,
                SizeBytes = fileSize,
                VolumeSerial = fi.dwVolumeSerialNumber,
                NumberOfLinks = fi.nNumberOfLinks,
                FileIdKey = MakeFileIdKey(fi),
                Header = header,
                Fingerprint = fingerprint,
                HashMethod = hashMethod,
                DeclaredSha256 = declaredSha256,
                DigestVerified = digestVerified,
                Part = part,
                TotalParts = totalParts
            };
        }

        static bool IsMmprojName(string fileName)
        {
            string lower = (fileName ?? "").ToLowerInvariant();
            return lower.StartsWith("mmproj", StringComparison.Ordinal) ||
                   lower.Contains("-mmproj") ||
                   lower.Contains(".mmproj") ||
                   lower.Contains("_mmproj");
        }

        static bool TryParseSplitName(string fileName, out string baseName, out int part, out int total)
        {
            baseName = null;
            part = 0;
            total = 0;
            Match m = SplitGgufRegex.Match(fileName ?? "");
            if (!m.Success) return false;
            baseName = m.Groups["base"].Value;
            return int.TryParse(m.Groups["part"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out part) &&
                   int.TryParse(m.Groups["total"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out total);
        }

        static List<string> EnumerateFilesSafe(string source, string root, string resolvedRoot, int maxDepth, List<CacheScanRejection> rejected)
        {
            var files = new List<string>();
            var stack = new Stack<Tuple<string, int>>();
            var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            stack.Push(Tuple.Create(root, Math.Max(0, maxDepth)));

            while (stack.Count > 0) {
                var item = stack.Pop();
                string current = item.Item1;
                int depth = item.Item2;
                if (!visitedDirs.Add(NormalizeComparePath(current)))
                    continue;

                string[] entries;
                try {
                    entries = Directory.GetFileSystemEntries(current)
                        .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                        .ToArray();
                } catch (Exception ex) {
                    rejected.Add(new CacheScanRejection {
                        Source = source,
                        Path = current,
                        ReasonCode = "UNREADABLE",
                        Detail = "Cannot list directory: " + ex.Message
                    });
                    continue;
                }

                foreach (string entryPath in entries) {
                    string entryName = Path.GetFileName(entryPath);
                    if (HasPathTraversalToken(entryName)) {
                        rejected.Add(new CacheScanRejection {
                            Source = source,
                            Path = entryPath,
                            ReasonCode = "PATH_TRAVERSAL",
                            Detail = "Directory entry name contains unsafe path characters."
                        });
                        continue;
                    }

                    bool isLink = IsReparsePoint(entryPath, out bool exists, out bool isDir);
                    if (!exists && !isLink) {
                        rejected.Add(new CacheScanRejection {
                            Source = source,
                            Path = entryPath,
                            ReasonCode = "UNREADABLE",
                            Detail = "Cannot stat directory entry."
                        });
                        continue;
                    }

                    if (isLink) {
                        string resolved;
                        try {
                            resolved = ResolveWithinRoot(entryPath, resolvedRoot);
                        } catch (ScanRejectException err) {
                            rejected.Add(new CacheScanRejection {
                                Source = source,
                                Path = entryPath,
                                ReasonCode = err.ReasonCode,
                                Detail = err.Detail
                            });
                            continue;
                        }
                        if (Directory.Exists(resolved)) {
                            // Never recurse into symlinked/junctioned directories (avoids cycles & double walks).
                            continue;
                        }
                        files.Add(entryPath);
                        continue;
                    }

                    if (isDir) {
                        if (depth > 0)
                            stack.Push(Tuple.Create(entryPath, depth - 1));
                        continue;
                    }

                    files.Add(entryPath);
                }
            }
            return files;
        }

        static string GetRelativePosixPath(string baseDir, string fullPath)
        {
            string normBase = NormalizeComparePath(baseDir);
            string normFull = NormalizeComparePath(fullPath);
            if (string.Equals(normBase, normFull, StringComparison.OrdinalIgnoreCase))
                return "";
            string prefix = normBase.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? normBase
                : normBase + Path.DirectorySeparatorChar;
            if (normFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return normFull.Substring(prefix.Length).Replace('\\', '/');
            return Path.GetFileName(normFull);
        }

        static void CollectGgufGroup(
            string source,
            string groupLabelPrefix,
            IEnumerable<string> ggufPaths,
            string resolvedRoot,
            string hashMode,
            List<ModelCandidate> models,
            List<ValidatedFileEntry> unattachedCompanions,
            List<CacheScanRejection> rejected,
            ref int nextId)
        {
            var byDir = ggufPaths
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .GroupBy(p => Path.GetDirectoryName(p), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in byDir) {
                var validMmproj = new List<ValidatedFileEntry>();
                var mmprojWarnings = new List<string>();
                var singles = new List<string>();
                var splitBuckets = new Dictionary<string, List<Tuple<int, int, string>>>(StringComparer.OrdinalIgnoreCase);

                foreach (string p in group) {
                    string name = Path.GetFileName(p);
                    string relRef = string.IsNullOrEmpty(groupLabelPrefix) ? name : groupLabelPrefix + "/" + name;

                    if (IsMmprojName(name)) {
                        try {
                            validMmproj.Add(ValidateGgufFile(source, "mmproj", relRef, p, resolvedRoot, hashMode));
                        } catch (ScanRejectException err) {
                            rejected.Add(new CacheScanRejection { Source = source, Path = p, ReasonCode = err.ReasonCode, Detail = err.Detail });
                            mmprojWarnings.Add("Skipped companion " + SanitizeFileName(name) + ": " + err.ReasonCode);
                        }
                        continue;
                    }

                    if (TryParseSplitName(name, out string baseName, out int part, out int total)) {
                        if (total < 2 || part < 1 || part > total) {
                            rejected.Add(new CacheScanRejection {
                                Source = source,
                                Path = p,
                                ReasonCode = "INVALID_SPLIT_SHARD_INDEX",
                                Detail = "Invalid split shard index " + part.ToString(CultureInfo.InvariantCulture) + "-of-" + total.ToString(CultureInfo.InvariantCulture) + "."
                            });
                            continue;
                        }
                        string bkey = baseName.ToLowerInvariant() + "|" + total.ToString(CultureInfo.InvariantCulture);
                        if (!splitBuckets.TryGetValue(bkey, out var list)) {
                            list = new List<Tuple<int, int, string>>();
                            splitBuckets[bkey] = list;
                        }
                        list.Add(Tuple.Create(part, total, p));
                    } else {
                        singles.Add(p);
                    }
                }

                var dirModels = new List<ModelCandidate>();
                foreach (string p in singles) {
                    string name = Path.GetFileName(p);
                    string relRef = string.IsNullOrEmpty(groupLabelPrefix) ? name : groupLabelPrefix + "/" + name;
                    try {
                        var vf = ValidateGgufFile(source, "model", relRef, p, resolvedRoot, hashMode);
                        string id = "mod-" + (nextId++).ToString(CultureInfo.InvariantCulture);
                        string display = vf.Header.GeneralName ?? Path.GetFileNameWithoutExtension(p);
                        dirModels.Add(new ModelCandidate {
                            Id = id,
                            DisplayName = SanitizeText(display),
                            Source = source,
                            SourceRef = relRef,
                            Primary = vf
                        });
                    } catch (ScanRejectException err) {
                        rejected.Add(new CacheScanRejection { Source = source, Path = p, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    }
                }

                foreach (var kv in splitBuckets.OrderBy(k => k.Key, StringComparer.Ordinal)) {
                    int total = kv.Value[0].Item2;
                    string baseLower = kv.Key.Substring(0, kv.Key.LastIndexOf('|'));
                    var seenParts = new Dictionary<int, string>();
                    bool dupPart = false;
                    foreach (var tup in kv.Value.OrderBy(x => x.Item1).ThenBy(x => x.Item3, StringComparer.OrdinalIgnoreCase)) {
                        if (seenParts.ContainsKey(tup.Item1)) {
                            rejected.Add(new CacheScanRejection {
                                Source = source,
                                Path = tup.Item3,
                                ReasonCode = "DUPLICATE_SPLIT_SHARD",
                                Detail = "Duplicate shard index " + tup.Item1.ToString(CultureInfo.InvariantCulture) + "-of-" +
                                         total.ToString(CultureInfo.InvariantCulture) + " for '" + baseLower + "'."
                            });
                            dupPart = true;
                            break;
                        }
                        seenParts[tup.Item1] = tup.Item3;
                    }
                    if (dupPart) continue;

                    var missing = new List<int>();
                    for (int idx = 1; idx <= total; idx++) {
                        if (!seenParts.ContainsKey(idx)) missing.Add(idx);
                    }
                    if (missing.Count > 0) {
                        rejected.Add(new CacheScanRejection {
                            Source = source,
                            Path = seenParts.Values.First(),
                            ReasonCode = "INCOMPLETE_SPLIT_SHARDS",
                            Detail = "Split model '" + baseLower + "' is missing shard(s) " +
                                     string.Join(", ", missing.Select(m => m.ToString("D5", CultureInfo.InvariantCulture) + "-of-" + total.ToString("D5", CultureInfo.InvariantCulture))) + "."
                        });
                        continue;
                    }

                    var validatedShards = new List<ValidatedFileEntry>(total);
                    bool shardFailed = false;
                    for (int part = 1; part <= total; part++) {
                        string p = seenParts[part];
                        string name = Path.GetFileName(p);
                        string relRef = string.IsNullOrEmpty(groupLabelPrefix) ? name : groupLabelPrefix + "/" + name;
                        try {
                            validatedShards.Add(ValidateGgufFile(source, "shard", relRef, p, resolvedRoot, hashMode, part: part, totalParts: total));
                        } catch (ScanRejectException err) {
                            rejected.Add(new CacheScanRejection { Source = source, Path = p, ReasonCode = err.ReasonCode, Detail = err.Detail });
                            shardFailed = true;
                            break;
                        }
                    }
                    if (shardFailed || validatedShards.Count != total) continue;

                    var primary = validatedShards[0];
                    string id = "mod-" + (nextId++).ToString(CultureInfo.InvariantCulture);
                    string fallbackName = TryParseSplitName(Path.GetFileName(primary.EntryPath), out string splitStem, out _, out _)
                        ? splitStem
                        : Path.GetFileNameWithoutExtension(primary.EntryPath);
                    dirModels.Add(new ModelCandidate {
                        Id = id,
                        DisplayName = SanitizeText(primary.Header.GeneralName ?? fallbackName),
                        Source = source,
                        SourceRef = primary.SourceRef,
                        Primary = primary,
                        Shards = validatedShards
                    });
                }

                if (validMmproj.Count > 0) {
                    if (dirModels.Count > 0) {
                        foreach (var rec in dirModels) {
                            rec.Companions.AddRange(validMmproj);
                            rec.CompanionWarnings.AddRange(mmprojWarnings);
                        }
                    } else {
                        unattachedCompanions.AddRange(validMmproj);
                    }
                } else if (mmprojWarnings.Count > 0 && dirModels.Count > 0) {
                    foreach (var rec in dirModels)
                        rec.CompanionWarnings.AddRange(mmprojWarnings);
                }

                models.AddRange(dirModels);
            }
        }

        static void ResolveOllamaBlob(string digest, string blobsDir, string resolvedRoot, string manifestPath, out string blobPath, out string normDigest)
        {
            Match m = DigestRegex.Match((digest ?? "").Trim());
            if (!m.Success) {
                throw new ScanRejectException("INVALID_DIGEST",
                    "Ollama layer digest is invalid or unsafe: '" + SanitizeText(digest ?? "", 80) + "'.", manifestPath);
            }
            string hex = m.Groups[1].Value.ToLowerInvariant();
            blobPath = Path.Combine(blobsDir, "sha256-" + hex);
            bool isLink = IsReparsePoint(blobPath, out bool exists, out _);
            if (!exists && !isLink)
                throw new ScanRejectException("MISSING_BLOB", "Referenced Ollama blob sha256-" + hex.Substring(0, 12) + "... is missing.", blobPath);
            ResolveWithinRoot(blobPath, resolvedRoot);
            normDigest = "sha256:" + hex;
        }

        static void ScanOllamaRoot(string resolvedRoot, string hashMode, int maxDepth, List<ModelCandidate> models, List<CacheScanRejection> rejected, ref int nextId)
        {
            string baseDir = resolvedRoot;
            string manifestsDir = Path.Combine(baseDir, "manifests");
            string blobsDir = Path.Combine(baseDir, "blobs");
            if (!Directory.Exists(manifestsDir) && !IsReparsePoint(manifestsDir, out _, out _)) {
                string nestedModels = Path.Combine(resolvedRoot, "models");
                string nestedManifests = Path.Combine(nestedModels, "manifests");
                if (Directory.Exists(nestedManifests) || IsReparsePoint(nestedManifests, out _, out _)) {
                    baseDir = nestedModels;
                    manifestsDir = nestedManifests;
                    blobsDir = Path.Combine(nestedModels, "blobs");
                } else {
                    return;
                }
            }

            string resolvedManifests;
            try {
                resolvedManifests = ResolveWithinRoot(manifestsDir, resolvedRoot);
            } catch (ScanRejectException err) {
                rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestsDir, ReasonCode = err.ReasonCode, Detail = err.Detail });
                return;
            }
            if (!Directory.Exists(resolvedManifests)) {
                rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestsDir, ReasonCode = "NOT_A_DIRECTORY", Detail = "Ollama manifests path is not a directory." });
                return;
            }

            var manifestPaths = EnumerateFilesSafe("ollama", resolvedManifests, resolvedRoot, maxDepth, rejected);
            foreach (string manifestPath in manifestPaths) {
                byte[] raw;
                try {
                    string resolvedManifest = ResolveWithinRoot(manifestPath, resolvedRoot);
                    using (FileStream fs = OpenRegularReadOnly(resolvedManifest, resolvedRoot, manifestPath, out BY_HANDLE_FILE_INFORMATION fi)) {
                        long size = ((long)fi.nFileSizeHigh << 32) | fi.nFileSizeLow;
                        if (size > MaxManifestBytes)
                            throw new ScanRejectException("MANIFEST_TOO_LARGE", "Ollama manifest exceeds " + MaxManifestBytes.ToString(CultureInfo.InvariantCulture) + " bytes.", manifestPath);
                        using (var ms = new MemoryStream()) {
                            byte[] buf = new byte[8192];
                            int n;
                            while ((n = fs.Read(buf, 0, buf.Length)) > 0) {
                                if (ms.Length + n > MaxManifestBytes)
                                    throw new ScanRejectException("MANIFEST_TOO_LARGE", "Ollama manifest exceeds " + MaxManifestBytes.ToString(CultureInfo.InvariantCulture) + " bytes.", manifestPath);
                                ms.Write(buf, 0, n);
                            }
                            raw = ms.ToArray();
                        }
                    }
                } catch (ScanRejectException err) {
                    rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestPath, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    continue;
                }

                IDictionary<string, object> data;
                try {
                    string text = new UTF8Encoding(false, true).GetString(raw);
                    data = Json.Read(text) as IDictionary<string, object>;
                } catch (Exception ex) {
                    rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestPath, ReasonCode = "INVALID_MANIFEST_JSON", Detail = "Manifest is not valid UTF-8 JSON: " + SanitizeText(ex.Message, 120) });
                    continue;
                }

                var layers = data != null ? Json.Get(data, "layers") as object[] : null;
                if (layers == null) {
                    rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestPath, ReasonCode = "INVALID_MANIFEST_SCHEMA", Detail = "Manifest JSON must be an object containing a 'layers' list." });
                    continue;
                }

                var modelLayers = new List<IDictionary<string, object>>();
                var companionLayers = new List<Tuple<string, IDictionary<string, object>>>();
                foreach (object lo in layers) {
                    var layer = lo as IDictionary<string, object>;
                    if (layer == null) continue;
                    string mediaType = Json.Str(layer, "mediaType");
                    if (string.Equals(mediaType, OllamaModelMediaType, StringComparison.Ordinal))
                        modelLayers.Add(layer);
                    else if (mediaType != null && OllamaProjectorMediaTypes.Contains(mediaType))
                        companionLayers.Add(Tuple.Create("projector", layer));
                    else if (mediaType != null && OllamaAdapterMediaTypes.Contains(mediaType))
                        companionLayers.Add(Tuple.Create("adapter", layer));
                }

                if (modelLayers.Count == 0) {
                    rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestPath, ReasonCode = "NO_MODEL_LAYER", Detail = "Manifest contains no '" + OllamaModelMediaType + "' layer." });
                    continue;
                }
                if (modelLayers.Count > 1) {
                    rejected.Add(new CacheScanRejection { Source = "ollama", Path = manifestPath, ReasonCode = "INVALID_MANIFEST_SCHEMA", Detail = "Manifest contains " + modelLayers.Count.ToString(CultureInfo.InvariantCulture) + " model layers (expected 1)." });
                    continue;
                }

                string relManifest = GetRelativePosixPath(resolvedManifests, manifestPath);
                string[] relParts = relManifest.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                string sourceRef = relParts.Length >= 2
                    ? string.Join("/", relParts.Take(relParts.Length - 1)) + ":" + relParts[relParts.Length - 1]
                    : string.Join("/", relParts);

                string shortName = sourceRef;
                if (shortName.StartsWith("registry.ollama.ai/library/", StringComparison.Ordinal))
                    shortName = shortName.Substring("registry.ollama.ai/library/".Length);
                else if (shortName.StartsWith("registry.ollama.ai/", StringComparison.Ordinal))
                    shortName = shortName.Substring("registry.ollama.ai/".Length);

                var mLayer = modelLayers[0];
                long? expectedSize = ReadOptionalNonNegLong(mLayer, "size");
                ValidatedFileEntry primary;
                try {
                    ResolveOllamaBlob(Json.Str(mLayer, "digest"), blobsDir, resolvedRoot, manifestPath, out string blobPath, out string normDigest);
                    primary = ValidateGgufFile("ollama", "model", sourceRef, blobPath, resolvedRoot, hashMode, normDigest, expectedSize);
                } catch (ScanRejectException err) {
                    rejected.Add(new CacheScanRejection { Source = "ollama", Path = err.RejectPath ?? manifestPath, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    continue;
                }

                var companions = new List<ValidatedFileEntry>();
                var companionWarnings = new List<string>();
                foreach (var cp in companionLayers) {
                    string cRole = cp.Item1;
                    var cLayer = cp.Item2;
                    long? cExpected = ReadOptionalNonNegLong(cLayer, "size");
                    try {
                        ResolveOllamaBlob(Json.Str(cLayer, "digest"), blobsDir, resolvedRoot, manifestPath, out string cBlob, out string cDigest);
                        companions.Add(ValidateGgufFile("ollama", cRole, cDigest, cBlob, resolvedRoot, hashMode, cDigest, cExpected));
                    } catch (ScanRejectException err) {
                        rejected.Add(new CacheScanRejection { Source = "ollama", Path = err.RejectPath ?? manifestPath, ReasonCode = err.ReasonCode, Detail = err.Detail });
                        companionWarnings.Add("Skipped " + cRole + " layer: " + err.ReasonCode);
                    }
                }

                models.Add(new ModelCandidate {
                    Id = "mod-" + (nextId++).ToString(CultureInfo.InvariantCulture),
                    DisplayName = SanitizeText(string.IsNullOrEmpty(shortName) ? (primary.Header.GeneralName ?? sourceRef) : shortName),
                    Source = "ollama",
                    SourceRef = sourceRef,
                    Primary = primary,
                    Companions = companions,
                    CompanionWarnings = companionWarnings
                });
            }
        }

        static long? ReadOptionalNonNegLong(IDictionary<string, object> map, string key)
        {
            object raw = Json.Get(map, key);
            if (raw is int i && i >= 0) return i;
            if (raw is long l && l >= 0) return l;
            return null;
        }

        static void ScanLmStudioRoot(string resolvedRoot, string hashMode, int maxDepth, List<ModelCandidate> models, List<ValidatedFileEntry> unattachedCompanions, List<CacheScanRejection> rejected, ref int nextId)
        {
            string scanBase = resolvedRoot;
            string nestedModels = Path.Combine(resolvedRoot, "models");
            bool hasTopGguf = false;
            try {
                hasTopGguf = Directory.EnumerateFiles(resolvedRoot, "*.gguf").Any();
            } catch (Exception ex) {
                rejected.Add(new CacheScanRejection { Source = "lmstudio", Path = resolvedRoot, ReasonCode = "ROOT_UNREADABLE", Detail = "Cannot list LM Studio cache root: " + ex.Message });
                return;
            }
            if (!hasTopGguf && (Directory.Exists(nestedModels) || IsReparsePoint(nestedModels, out _, out _))) {
                try {
                    string resolvedNested = ResolveWithinRoot(nestedModels, resolvedRoot);
                    if (Directory.Exists(resolvedNested)) scanBase = resolvedNested;
                } catch (ScanRejectException err) {
                    rejected.Add(new CacheScanRejection { Source = "lmstudio", Path = nestedModels, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    return;
                }
            }

            var entries = EnumerateFilesSafe("lmstudio", scanBase, resolvedRoot, maxDepth, rejected);
            var byFolder = entries
                .Where(p => Path.GetFileName(p).EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                .GroupBy(p => Path.GetDirectoryName(p), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var folderGroup in byFolder) {
                string relPrefix = GetRelativePosixPath(scanBase, folderGroup.Key);
                if (relPrefix == ".") relPrefix = "";
                CollectGgufGroup("lmstudio", relPrefix, folderGroup, resolvedRoot, hashMode, models, unattachedCompanions, rejected, ref nextId);
            }
        }

        static void ScanHuggingFaceRoot(string resolvedRoot, string hashMode, int maxDepth, List<ModelCandidate> models, List<ValidatedFileEntry> unattachedCompanions, List<CacheScanRejection> rejected, ref int nextId)
        {
            string hubDir = resolvedRoot;
            string nestedHub = Path.Combine(resolvedRoot, "hub");
            string[] topEntries;
            try {
                topEntries = Directory.GetFileSystemEntries(hubDir)
                    .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                    .ToArray();
            } catch (Exception ex) {
                rejected.Add(new CacheScanRejection { Source = "huggingface", Path = hubDir, ReasonCode = "ROOT_UNREADABLE", Detail = "Cannot list Hugging Face cache root: " + ex.Message });
                return;
            }

            if (!topEntries.Any(p => Path.GetFileName(p).StartsWith("models--", StringComparison.Ordinal)) &&
                (Directory.Exists(nestedHub) || IsReparsePoint(nestedHub, out _, out _))) {
                try {
                    hubDir = ResolveWithinRoot(nestedHub, resolvedRoot);
                } catch (ScanRejectException err) {
                    rejected.Add(new CacheScanRejection { Source = "huggingface", Path = nestedHub, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    return;
                }
                if (!Directory.Exists(hubDir)) return;
                try {
                    topEntries = Directory.GetFileSystemEntries(hubDir)
                        .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                        .ToArray();
                } catch (Exception ex) {
                    rejected.Add(new CacheScanRejection { Source = "huggingface", Path = hubDir, ReasonCode = "ROOT_UNREADABLE", Detail = "Cannot list Hugging Face hub directory: " + ex.Message });
                    return;
                }
            }

            foreach (string repoPath in topEntries) {
                string repoName = Path.GetFileName(repoPath);
                if (!repoName.StartsWith("models--", StringComparison.Ordinal))
                    continue;
                if (HasPathTraversalToken(repoName)) {
                    rejected.Add(new CacheScanRejection { Source = "huggingface", Path = repoPath, ReasonCode = "PATH_TRAVERSAL", Detail = "Hugging Face repo directory name contains unsafe characters." });
                    continue;
                }
                string resolvedRepo;
                try {
                    resolvedRepo = ResolveWithinRoot(repoPath, resolvedRoot);
                } catch (ScanRejectException err) {
                    rejected.Add(new CacheScanRejection { Source = "huggingface", Path = repoPath, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    continue;
                }
                if (!Directory.Exists(resolvedRepo))
                    continue;

                string snapshotsDir = Path.Combine(resolvedRepo, "snapshots");
                bool snapIsLink = IsReparsePoint(snapshotsDir, out bool snapExists, out _);
                if (!snapExists && !snapIsLink)
                    continue;

                string resolvedSnapshots;
                try {
                    resolvedSnapshots = ResolveWithinRoot(snapshotsDir, resolvedRoot);
                } catch (ScanRejectException err) {
                    rejected.Add(new CacheScanRejection { Source = "huggingface", Path = snapshotsDir, ReasonCode = err.ReasonCode, Detail = err.Detail });
                    continue;
                }
                if (!Directory.Exists(resolvedSnapshots)) {
                    rejected.Add(new CacheScanRejection { Source = "huggingface", Path = snapshotsDir, ReasonCode = "NOT_A_DIRECTORY", Detail = "Hugging Face snapshots path is not a directory." });
                    continue;
                }

                string repoId = repoName.Substring("models--".Length).Replace("--", "/");
                var snapEntries = EnumerateFilesSafe("huggingface", resolvedSnapshots, resolvedRoot, maxDepth, rejected);
                var byFolder = snapEntries
                    .Where(p => Path.GetFileName(p).EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                    .GroupBy(p => Path.GetDirectoryName(p), StringComparer.OrdinalIgnoreCase)
                    .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

                foreach (var folderGroup in byFolder) {
                    string relSnap = GetRelativePosixPath(resolvedSnapshots, folderGroup.Key);
                    string prefix = !string.IsNullOrEmpty(relSnap) && relSnap != "." ? repoId + "@" + relSnap : repoId;
                    CollectGgufGroup("huggingface", prefix, folderGroup, resolvedRoot, hashMode, models, unattachedCompanions, rejected, ref nextId);
                }
            }
        }

        static uint? TryGetNearestExistingVolumeSerial(string path)
        {
            string cur;
            try { cur = Path.GetFullPath(path); } catch { return null; }
            while (!string.IsNullOrEmpty(cur)) {
                if (Directory.Exists(cur) || File.Exists(cur)) {
                    using (SafeFileHandle h = CreateFileW(
                        cur, 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                        IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero)) {
                        if (!h.IsInvalid && GetFileInformationByHandle(h, out BY_HANDLE_FILE_INFORMATION fi))
                            return fi.dwVolumeSerialNumber;
                    }
                    return null;
                }
                string parent = Path.GetDirectoryName(cur);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
                    break;
                cur = parent;
            }
            return null;
        }

        static void SuggestLink(uint srcVol, uint? dstVol, bool alreadyLinked, out string linkType, out bool? sameFs)
        {
            if (alreadyLinked) {
                linkType = "already_linked";
                sameFs = true;
                return;
            }
            if (!dstVol.HasValue) {
                linkType = "symlink";
                sameFs = null;
                return;
            }
            if (srcVol == dstVol.Value) {
                linkType = "hardlink";
                sameFs = true;
                return;
            }
            linkType = "symlink";
            sameFs = false;
        }

        static double BytesToGiB(long bytes) => Math.Round(bytes / BinaryGiB, 9);
        static double BytesToGb(long bytes) => Math.Round(bytes / DecimalGb, 9);

        static string NormalizeHashMode(string raw)
        {
            string norm = string.IsNullOrWhiteSpace(raw) ? "auto" : raw.Trim().ToLowerInvariant();
            if (norm != "auto" && norm != "full" && norm != "sampled")
                throw new ArgumentException("Unsupported hash mode '" + raw + "'; expected auto, full, or sampled.", nameof(raw));
            return norm;
        }

        static int CanonicalSourceOrder(string source) =>
            SourcePriority.TryGetValue(source ?? "", out int rank) ? rank : 99;

        public LocalModelCacheScanReport Scan(LocalModelCacheScanOptions options = null)
        {
            var opts = options ?? new LocalModelCacheScanOptions();
            string hashMode = NormalizeHashMode(opts.HashMode);
            int maxDepth = Math.Max(0, opts.MaxDepth);
            var configured = opts.Roots ?? GetDefaultCacheRoots();
            string targetRefDir = string.IsNullOrWhiteSpace(opts.ReferenceDirectory)
                ? GetDefaultReferenceDirectory()
                : Path.GetFullPath(opts.ReferenceDirectory);
            uint? refVol = TryGetNearestExistingVolumeSerial(targetRefDir);

            var rootsScanned = new List<CacheRootScanStatus>();
            var models = new List<ModelCandidate>();
            var unattachedCompanions = new List<ValidatedFileEntry>();
            var rejected = new List<CacheScanRejection>();
            var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int nextId = 1;

            foreach (var root in configured) {
                if (root == null || string.IsNullOrWhiteSpace(root.Path)) continue;
                string source = string.IsNullOrWhiteSpace(root.Source) ? "lmstudio" : root.Source.Trim().ToLowerInvariant();
                string expanded = Environment.ExpandEnvironmentVariables(root.Path.Trim());
                bool isLink = IsReparsePoint(expanded, out bool exists, out _);
                if (!exists && !isLink) {
                    rootsScanned.Add(new CacheRootScanStatus {
                        Source = source,
                        ConfiguredPath = root.Path,
                        ResolvedPath = expanded,
                        Exists = false,
                        Status = "missing"
                    });
                    continue;
                }

                string resolvedRoot;
                try {
                    resolvedRoot = ResolveRootDirectory(expanded);
                } catch (Exception ex) {
                    rootsScanned.Add(new CacheRootScanStatus {
                        Source = source,
                        ConfiguredPath = root.Path,
                        ResolvedPath = expanded,
                        Exists = false,
                        Status = "unreadable"
                    });
                    rejected.Add(new CacheScanRejection {
                        Source = source,
                        Path = root.Path,
                        ReasonCode = "ROOT_UNREADABLE",
                        Detail = ex.Message
                    });
                    continue;
                }

                if (!Directory.Exists(resolvedRoot)) {
                    rootsScanned.Add(new CacheRootScanStatus {
                        Source = source,
                        ConfiguredPath = root.Path,
                        ResolvedPath = resolvedRoot,
                        Exists = true,
                        Status = "not_a_directory"
                    });
                    rejected.Add(new CacheScanRejection {
                        Source = source,
                        Path = root.Path,
                        ReasonCode = "NOT_A_DIRECTORY",
                        Detail = "Cache root is not a directory."
                    });
                    continue;
                }

                if (!seenRoots.Add(NormalizeComparePath(resolvedRoot)))
                    continue;

                rootsScanned.Add(new CacheRootScanStatus {
                    Source = source,
                    ConfiguredPath = root.Path,
                    ResolvedPath = resolvedRoot,
                    Exists = true,
                    Status = "ok"
                });

                if (source == "ollama")
                    ScanOllamaRoot(resolvedRoot, hashMode, maxDepth, models, rejected, ref nextId);
                else if (source == "huggingface")
                    ScanHuggingFaceRoot(resolvedRoot, hashMode, maxDepth, models, unattachedCompanions, rejected, ref nextId);
                else
                    ScanLmStudioRoot(resolvedRoot, hashMode, maxDepth, models, unattachedCompanions, rejected, ref nextId);
            }

            // Track logical vs unique physical bytes across models, shards, and companions.
            long totalLogicalBytes = 0;
            var seenPhysicalFiles = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            void RegisterPhysical(ValidatedFileEntry vf)
            {
                string key = !string.IsNullOrEmpty(vf.FileIdKey) ? vf.FileIdKey : "path:" + NormalizeComparePath(vf.ResolvedPath);
                if (!seenPhysicalFiles.ContainsKey(key))
                    seenPhysicalFiles[key] = vf.SizeBytes;
            }

            foreach (var rec in models) {
                totalLogicalBytes += rec.TotalSizeBytes;
                if (rec.Shards.Count > 0) {
                    foreach (var s in rec.Shards) RegisterPhysical(s);
                } else {
                    RegisterPhysical(rec.Primary);
                }
                foreach (var c in rec.Companions) RegisterPhysical(c);
            }
            foreach (var c in unattachedCompanions) {
                totalLogicalBytes += c.SizeBytes;
                RegisterPhysical(c);
            }
            long totalUniquePhysicalBytes = seenPhysicalFiles.Values.Sum();

            // Group duplicate models by (size_bytes, content_fingerprint) while tracking NTFS File IDs.
            var modelGroups = models.GroupBy(m => m.DedupKey, StringComparer.Ordinal).OrderBy(g => g.First().Id, StringComparer.Ordinal);
            var duplicateGroups = new List<CacheDuplicateGroup>();
            var modelMeta = new Dictionary<string, Tuple<bool, bool, string, string, long>>(StringComparer.Ordinal);
            var modelCanonicalMap = new Dictionary<string, ModelCandidate>(StringComparer.Ordinal);
            int groupCounter = 1;
            int duplicateModelEntries = 0;
            long totalReclaimableBytes = 0;

            foreach (var grp in modelGroups) {
                var sorted = grp
                    .OrderByDescending(r => r.Shards.Count > 0 ? r.Shards.Min(s => s.NumberOfLinks) : r.Primary.NumberOfLinks)
                    .ThenBy(r => CanonicalSourceOrder(r.Source))
                    .ThenBy(r => r.Primary.ResolvedPath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var canonical = sorted[0];
                string canonicalPhys = canonical.PhysicalKey ?? ("path:" + NormalizeComparePath(canonical.Primary.ResolvedPath));
                var seenPhysInGroup = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { canonicalPhys };
                var seenShardPhysInGroup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (canonical.IsSplit) {
                    foreach (var s in canonical.Shards)
                        seenShardPhysInGroup.Add(!string.IsNullOrEmpty(s.FileIdKey) ? s.FileIdKey : ("path:" + NormalizeComparePath(s.ResolvedPath)));
                }
                long reclaimGroup = 0;
                string gid = sorted.Count > 1 ? "dup-" + (groupCounter++).ToString(CultureInfo.InvariantCulture) : null;

                for (int i = 0; i < sorted.Count; i++) {
                    var rec = sorted[i];
                    modelCanonicalMap[rec.Id] = canonical;
                    if (i == 0) {
                        modelMeta[rec.Id] = Tuple.Create(false, false, gid, (string)null, 0L);
                    } else {
                        duplicateModelEntries++;
                        string phys = rec.PhysicalKey ?? ("path:" + NormalizeComparePath(rec.Primary.ResolvedPath));
                        bool alreadyLinked;
                        long reclaimBytes;
                        if (rec.IsSplit) {
                            reclaimBytes = 0L;
                            foreach (var s in rec.Shards) {
                                string sp = !string.IsNullOrEmpty(s.FileIdKey) ? s.FileIdKey : ("path:" + NormalizeComparePath(s.ResolvedPath));
                                if (seenShardPhysInGroup.Add(sp))
                                    reclaimBytes += s.SizeBytes;
                            }
                            alreadyLinked = reclaimBytes == 0L;
                        } else {
                            alreadyLinked = seenPhysInGroup.Contains(phys);
                            reclaimBytes = alreadyLinked ? 0L : rec.ModelSizeBytes;
                        }
                        seenPhysInGroup.Add(phys);
                        reclaimGroup += reclaimBytes;
                        modelMeta[rec.Id] = Tuple.Create(true, alreadyLinked, gid, canonical.Id, reclaimBytes);
                    }
                }

                if (gid != null) {
                    totalReclaimableBytes += reclaimGroup;
                    duplicateGroups.Add(new CacheDuplicateGroup {
                        GroupId = gid,
                        Kind = "model",
                        CanonicalId = canonical.Id,
                        Fingerprint = canonical.ComputeFingerprint(),
                        HashMethod = canonical.HashMethod,
                        SizeBytes = canonical.ModelSizeBytes,
                        CopyCount = sorted.Count,
                        DistinctPhysicalCopies = seenPhysInGroup.Count,
                        ReclaimableBytesIfLinked = reclaimGroup,
                        ReclaimableGiBIfLinked = BytesToGiB(reclaimGroup),
                        ReclaimableGbIfLinked = BytesToGb(reclaimGroup),
                        Members = sorted.Select(m => m.Id).ToArray()
                    });
                }
            }

            // Deduplicate companion files globally by (size_bytes, fingerprint) + File ID.
            var compOccurrences = new List<Tuple<string, ValidatedFileEntry>>();
            foreach (var rec in models) {
                foreach (var c in rec.Companions)
                    compOccurrences.Add(Tuple.Create(rec.Id, c));
            }
            for (int i = 0; i < unattachedCompanions.Count; i++)
                compOccurrences.Add(Tuple.Create("unattached-" + (i + 1).ToString(CultureInfo.InvariantCulture), unattachedCompanions[i]));

            var compGroups = compOccurrences
                .GroupBy(pair => pair.Item2.SizeBytes.ToString(CultureInfo.InvariantCulture) + "|" + pair.Item2.Fingerprint, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal);
            var compMeta = new Dictionary<string, Tuple<bool, bool, string, long, string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var grp in compGroups) {
                var sorted = grp
                    .OrderByDescending(p => p.Item2.NumberOfLinks)
                    .ThenBy(p => CanonicalSourceOrder(p.Item2.Source))
                    .ThenBy(p => p.Item2.ResolvedPath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var canonical = sorted[0];
                string canonicalPhys = canonical.Item2.FileIdKey ?? ("path:" + NormalizeComparePath(canonical.Item2.ResolvedPath));
                var seenPhysInGroup = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { canonicalPhys };
                long reclaimGroup = 0;
                string gid = sorted.Count > 1 ? "dup-" + (groupCounter++).ToString(CultureInfo.InvariantCulture) : null;

                for (int i = 0; i < sorted.Count; i++) {
                    string ownerId = sorted[i].Item1;
                    var comp = sorted[i].Item2;
                    string metaKey = ownerId + "\0" + comp.EntryPath;
                    if (i == 0) {
                        compMeta[metaKey] = Tuple.Create(false, false, gid, 0L, canonical.Item2.ResolvedPath);
                    } else {
                        string phys = comp.FileIdKey ?? ("path:" + NormalizeComparePath(comp.ResolvedPath));
                        bool alreadyLinked = seenPhysInGroup.Contains(phys);
                        long reclaimBytes = alreadyLinked ? 0L : comp.SizeBytes;
                        seenPhysInGroup.Add(phys);
                        reclaimGroup += reclaimBytes;
                        compMeta[metaKey] = Tuple.Create(true, alreadyLinked, gid, reclaimBytes, canonical.Item2.ResolvedPath);
                    }
                }

                if (gid != null) {
                    totalReclaimableBytes += reclaimGroup;
                    duplicateGroups.Add(new CacheDuplicateGroup {
                        GroupId = gid,
                        Kind = "companion",
                        CanonicalId = canonical.Item1,
                        Fingerprint = canonical.Item2.Fingerprint,
                        HashMethod = canonical.Item2.HashMethod,
                        SizeBytes = canonical.Item2.SizeBytes,
                        CopyCount = sorted.Count,
                        DistinctPhysicalCopies = seenPhysInGroup.Count,
                        ReclaimableBytesIfLinked = reclaimGroup,
                        ReclaimableGiBIfLinked = BytesToGiB(reclaimGroup),
                        ReclaimableGbIfLinked = BytesToGb(reclaimGroup),
                        Members = sorted.Select(p => p.Item1 + ":" + Path.GetFileName(p.Item2.EntryPath)).ToArray()
                    });
                }
            }

            // Build output models & read-only zero-copy reference plan (never modifies disk!).
            var modelsOut = new List<CacheModelRecord>(models.Count);
            var referencePlan = new List<CacheReusePlanItem>(models.Count);

            foreach (var rec in models) {
                var meta = modelMeta[rec.Id];
                var canonical = modelCanonicalMap[rec.Id];

                var compInfos = new List<CacheModelFileInfo>(rec.Companions.Count);
                var compPlans = new List<CacheReuseCompanionPlan>(rec.Companions.Count);
                foreach (var comp in rec.Companions) {
                    var cm = compMeta[rec.Id + "\0" + comp.EntryPath];
                    var info = comp.ToInfo();
                    info.IsDuplicate = cm.Item1;
                    info.AlreadyLinkedToCanonical = cm.Item2;
                    info.DuplicateGroupId = cm.Item3;
                    info.ReclaimableBytesIfLinked = cm.Item4;
                    compInfos.Add(info);

                    string cRefName = SanitizeFileName(Path.GetFileName(comp.EntryPath), rec.Id + "-companion.gguf");
                    if (!cRefName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) cRefName += ".gguf";
                    SuggestLink(comp.VolumeSerial, refVol, cm.Item2, out string cLink, out bool? cSameFs);
                    compPlans.Add(new CacheReuseCompanionPlan {
                        Role = comp.Role,
                        RefPath = Path.Combine(targetRefDir, cRefName),
                        SourcePath = comp.ResolvedPath,
                        CanonicalPath = cm.Item5,
                        Action = "read_only_plan",
                        SuggestedLinkType = cLink,
                        SameFilesystem = cSameFs,
                        AlreadyLinked = cm.Item2,
                        ReclaimableBytes = cm.Item4
                    });
                }

                string fingerprint = rec.ComputeFingerprint();
                modelsOut.Add(new CacheModelRecord {
                    Id = rec.Id,
                    DisplayName = rec.DisplayName,
                    Source = rec.Source,
                    SourceRef = rec.SourceRef,
                    Architecture = rec.Primary.Header.Architecture,
                    GeneralName = rec.Primary.Header.GeneralName,
                    GgufVersion = rec.Primary.Header.Version,
                    TensorCount = rec.Primary.Header.TensorCount,
                    KvCount = rec.Primary.Header.KvCount,
                    FileType = rec.Primary.Header.FileType,
                    IsSplit = rec.IsSplit,
                    ShardCount = rec.IsSplit ? rec.Shards.Count : 1,
                    EntryPath = rec.Primary.EntryPath,
                    ResolvedPath = rec.Primary.ResolvedPath,
                    SizeBytes = rec.ModelSizeBytes,
                    CompanionSizeBytes = rec.CompanionSizeBytes,
                    TotalSizeBytes = rec.TotalSizeBytes,
                    Fingerprint = fingerprint,
                    HashMethod = rec.HashMethod,
                    DeclaredSha256 = rec.Primary.DeclaredSha256,
                    DigestVerified = rec.Primary.DigestVerified,
                    FileIdKey = rec.PhysicalKey,
                    IsDuplicate = meta.Item1,
                    AlreadyLinkedToCanonical = meta.Item2,
                    DuplicateGroupId = meta.Item3,
                    DuplicateOfId = meta.Item4,
                    ReclaimableBytesIfLinked = meta.Item5,
                    Companions = compInfos.ToArray(),
                    CompanionWarnings = rec.CompanionWarnings.ToArray(),
                    Shards = rec.Shards.Select(s => s.ToInfo()).ToArray()
                });

                string baseEntryName = Path.GetFileName(rec.Primary.EntryPath);
                string safeRefName = baseEntryName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
                    ? SanitizeFileName(baseEntryName, rec.Id + ".gguf")
                    : SanitizeFileName(rec.DisplayName, rec.Id) + ".gguf";

                string linkType;
                bool? sameFs;
                string reason;
                if (meta.Item1) {
                    SuggestLink(rec.Primary.VolumeSerial, canonical.Primary.VolumeSerial, meta.Item2, out linkType, out sameFs);
                    if (meta.Item2)
                        reason = "Already shares the exact same file data on disk (0 extra bytes used).";
                    else if (linkType == "hardlink")
                        reason = "Identical copy of " + canonical.Id + " on the same drive; hardlinking saves disk space without copying.";
                    else
                        reason = "Identical copy of " + canonical.Id + " on another drive; a symlink avoids duplicating weights.";
                } else {
                    SuggestLink(rec.Primary.VolumeSerial, refVol, false, out linkType, out sameFs);
                    reason = linkType == "hardlink"
                        ? "Unique model on the same drive; a hardlink creates a zero-copy reference."
                        : "Unique model; a symlink creates a zero-copy reference without copying data.";
                }

                var shardPlans = new List<CacheReuseShardPlan>();
                if (rec.IsSplit) {
                    for (int i = 0; i < rec.Shards.Count; i++) {
                        var shard = rec.Shards[i];
                        var cShard = i < canonical.Shards.Count ? canonical.Shards[i] : shard;
                        bool sAlready = meta.Item1 && !string.IsNullOrEmpty(shard.FileIdKey) &&
                                        string.Equals(shard.FileIdKey, cShard.FileIdKey, StringComparison.OrdinalIgnoreCase);
                        uint? targetVol = meta.Item1 ? (uint?)cShard.VolumeSerial : refVol;
                        SuggestLink(shard.VolumeSerial, targetVol, sAlready, out string sLink, out bool? sSameFs);
                        string sName = SanitizeFileName(Path.GetFileName(shard.EntryPath), rec.Id + "-part" + shard.Part.GetValueOrDefault() + ".gguf");
                        shardPlans.Add(new CacheReuseShardPlan {
                            Part = shard.Part.GetValueOrDefault(),
                            TotalParts = shard.TotalParts.GetValueOrDefault(),
                            RefPath = Path.Combine(targetRefDir, sName),
                            SourcePath = shard.ResolvedPath,
                            CanonicalPath = cShard.ResolvedPath,
                            SuggestedLinkType = sLink,
                            SameFilesystem = sSameFs
                        });
                    }
                }

                referencePlan.Add(new CacheReusePlanItem {
                    ModelId = rec.Id,
                    DisplayName = rec.DisplayName,
                    Role = "model",
                    RefPath = Path.Combine(targetRefDir, safeRefName),
                    SourcePath = rec.Primary.ResolvedPath,
                    CanonicalPath = canonical.Primary.ResolvedPath,
                    Action = "read_only_plan",
                    SuggestedLinkType = linkType,
                    SameFilesystem = sameFs,
                    AlreadyLinked = meta.Item2,
                    ReclaimableBytes = meta.Item5,
                    Reason = reason,
                    Shards = shardPlans.ToArray(),
                    Companions = compPlans.ToArray()
                });
            }

            double reclaimGiB = BytesToGiB(totalReclaimableBytes);
            double reclaimGb = BytesToGb(totalReclaimableBytes);
            int uniqueModelCount = modelGroups.Count();

            return new LocalModelCacheScanReport {
                SchemaVersion = SchemaVersion,
                ReadOnly = true,
                ModifiedFiles = false,
                HashMode = hashMode,
                RootsScanned = rootsScanned.ToArray(),
                Summary = new LocalModelCacheScanSummary {
                    TotalModelEntries = modelsOut.Count,
                    UniqueModelCount = uniqueModelCount,
                    DuplicateModelEntries = duplicateModelEntries,
                    UnattachedCompanionCount = unattachedCompanions.Count,
                    RejectedCount = rejected.Count,
                    TotalLogicalBytes = totalLogicalBytes,
                    TotalPhysicalUniqueBytes = totalUniquePhysicalBytes,
                    TotalReclaimableBytesIfLinked = totalReclaimableBytes,
                    TotalReclaimableGiBIfLinked = reclaimGiB,
                    TotalReclaimableGbIfLinked = reclaimGb,
                    TotalBytesAfterLinking = Math.Max(0L, totalUniquePhysicalBytes - totalReclaimableBytes)
                },
                TotalReclaimableGiBIfLinked = reclaimGiB,
                TotalReclaimableGbIfLinked = reclaimGb,
                Models = modelsOut.ToArray(),
                UnattachedCompanions = unattachedCompanions.Select(c => c.ToInfo()).ToArray(),
                DuplicateGroups = duplicateGroups.ToArray(),
                ReferencePlan = referencePlan.ToArray(),
                Rejected = rejected.ToArray()
            };
        }
    }
}
