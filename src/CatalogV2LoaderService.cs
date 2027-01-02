using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal interface ICatalogV2LoaderService
    {
        CatalogLoadResult LoadFromJson(string catalogV2Json, string source = "<memory>");
        CatalogLoadResult LoadFromFile(string filePath, long maxBytes = CatalogV2LoaderService.DefaultMaxCatalogBytes);
        Task<CatalogLoadResult> LoadFromUriAsync(Uri uri, long maxBytes = CatalogV2LoaderService.DefaultMaxCatalogBytes, CancellationToken cancellationToken = default);
        CatalogPolicyDecision EvaluateEntryPolicy(CatalogV2EntryStatus entry, CatalogPolicyOptions options = null);
        CatalogPolicyDecision[] EvaluateAllEntries(CatalogV2Document document, CatalogPolicyOptions options = null);
        CatalogV2EntryStatus[] FilterEligibleEntries(CatalogV2Document document, CatalogPolicyOptions options = null);
    }

    internal sealed class CatalogV2Document
    {
        internal const string ExpectedSchema = "arcane.catalog.v2";

        internal string Schema { get; set; } = ExpectedSchema;
        internal int SchemaVersion { get; set; } = CatalogV2Validator.ExpectedSchemaVersion;
        internal string Source { get; set; } = "<memory>";
        internal string CatalogId { get; set; }
        internal string GeneratedAt { get; set; }
        internal string VerificationState { get; set; }
        internal string Notes { get; set; }
        internal CatalogV2EntryStatus[] Entries { get; set; } = Array.Empty<CatalogV2EntryStatus>();

        internal int VerifiedEntryCount => Entries == null ? 0 : Entries.Count(e => e != null && e.IsLiveVerified);
        internal int VerifyLivePendingCount => Entries == null ? 0 : Entries.Count(e => e != null && e.RequiresLiveVerification);
    }

    internal sealed class CatalogV2EntryStatus
    {
        internal CatalogV2ModelEntry Entry { get; set; }
        internal string Id => Entry?.Id;
        internal string RawUrl { get; set; }
        internal string RawSha256 { get; set; }
        internal bool HasConcreteHttpsUrl { get; set; }
        internal bool HasConcreteSha256 { get; set; }
        internal string Status { get; set; }
        internal string Notes { get; set; }
        internal string VerificationState { get; set; } = "verified"; // "verified" | "verify_live" | "unverified"
        internal bool IsLiveVerified { get; set; }
        internal bool RequiresLiveVerification { get; set; }
        internal string[] VerifyLiveMarkers { get; set; } = Array.Empty<string>();
        internal string License { get; set; }
        internal bool? RequiresLicenseAcceptance { get; set; }
        internal bool? CommercialUseAllowed { get; set; }
        internal string[] AllowedRegions { get; set; } = Array.Empty<string>();
        internal string[] BlockedRegions { get; set; } = Array.Empty<string>();
    }

    internal sealed class CatalogPolicyOptions
    {
        // Default true: blocks unattended pulls of [VERIFY_LIVE] / unverified entries unless opted in for lab/preview.
        internal bool RequireLiveVerified { get; set; } = true;
        // ISO-3166-1 alpha-2 caller region code (case-insensitive normalized, e.g. "US", "CA", "EU", "GB").
        internal string RegionCode { get; set; }
        internal bool CommercialOnly { get; set; }
        internal bool AllowUnknownLicense { get; set; }
        internal bool RequireRegionWhenAllowlistPresent { get; set; } = true;
        internal string[] AllowedLicenses { get; set; } = Array.Empty<string>();
        internal string[] DisallowedLicenses { get; set; } = Array.Empty<string>();
        internal string[] AcceptedLicenses { get; set; } = Array.Empty<string>();
    }

    internal sealed class CatalogPolicyDecision
    {
        internal bool Allowed { get; set; }
        internal string EntryId { get; set; }
        internal string BlockedReasonCode { get; set; }
        internal string BlockedMessage { get; set; }
        internal bool RequiresUserConsent { get; set; }
        internal string RequiredLicenseAcceptance { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
    }

    internal sealed class CatalogLoadResult
    {
        internal bool Success { get; set; }
        internal string Source { get; set; }
        internal string ErrorCode { get; set; }
        internal string Error { get; set; }
        internal CatalogV2ValidationResult Validation { get; set; }
        internal CatalogV2Document Document { get; set; }
    }

    // Loader, [VERIFY_LIVE] verifier gate, and license/regional policy evaluator for arcane.catalog.v2 documents.
    internal sealed class CatalogV2LoaderService : ICatalogV2LoaderService, IDisposable
    {
        internal const string VerifyLiveToken = "[VERIFY_LIVE]";
        internal const long DefaultMaxCatalogBytes = 8L * 1024 * 1024;
        internal const long HardMaxCatalogBytes = 32L * 1024 * 1024;
        const string PlaceholderSha256 = "0000000000000000000000000000000000000000000000000000000000000000";
        const string PlaceholderHttpsUrl = "https://verify-live.invalid/pending.gguf";

        static readonly Regex Hex64Regex = new Regex(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
        static readonly Regex RegionCodeRegex = new Regex(@"^[A-Za-z]{2}$", RegexOptions.Compiled);
        static readonly Regex VerifyLiveTagRegex = new Regex(@"\[VERIFY_LIVE\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly HashSet<string> DefaultClickthroughLicenses =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "gemma",
                "gemma-terms",
                "llama-community",
                "llama-3.1-community",
                "llama-3.2-community",
                "llama-3.3-community"
            };

        static readonly HashSet<string> KnownNonCommercialLicenses =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "proprietary",
                "unknown",
                "non-commercial",
                "noncommercial",
                "research-only"
            };

        readonly ICatalogV2Validator validator;
        readonly HttpClient httpClient;
        readonly bool ownsClient;
        readonly TimeSpan requestTimeout;
        int disposed;

        internal CatalogV2LoaderService(
            ICatalogV2Validator validator = null,
            HttpMessageHandler handler = null,
            TimeSpan? timeout = null)
        {
            this.validator = validator ?? new CatalogV2Validator();
            requestTimeout = timeout.HasValue && timeout.Value > TimeSpan.Zero
                ? timeout.Value
                : TimeSpan.FromSeconds(10);
            ownsClient = handler == null;
            httpClient = new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            }, disposeHandler: ownsClient) {
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = HardMaxCatalogBytes
            };
        }

        static long ClampMaxBytes(long maxBytes)
        {
            if (maxBytes <= 0) return DefaultMaxCatalogBytes;
            return maxBytes > HardMaxCatalogBytes ? HardMaxCatalogBytes : maxBytes;
        }

        static bool ContainsVerifyLive(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                value.IndexOf(VerifyLiveToken, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string NormalizeToken(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
        }

        static string NormalizeRegion(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
        }

        static bool IsValidRegionCode(string value)
        {
            return !string.IsNullOrEmpty(value) && RegionCodeRegex.IsMatch(value);
        }

        static string TrySanitizeVerifyLiveSha256(string raw, out bool hadMarker)
        {
            hadMarker = ContainsVerifyLive(raw);
            if (!hadMarker) return raw;
            string trimmed = raw.Trim();
            if (string.Equals(trimmed, VerifyLiveToken, StringComparison.OrdinalIgnoreCase))
                return PlaceholderSha256;
            string stripped = VerifyLiveTagRegex.Replace(trimmed, "").Trim();
            if (Hex64Regex.IsMatch(stripped))
                return stripped;
            return raw;
        }

        static string TrySanitizeVerifyLiveUrl(string raw, out bool hadMarker)
        {
            hadMarker = ContainsVerifyLive(raw);
            if (!hadMarker) return raw;
            string trimmed = raw.Trim();
            if (string.Equals(trimmed, VerifyLiveToken, StringComparison.OrdinalIgnoreCase))
                return PlaceholderHttpsUrl;
            string stripped = VerifyLiveTagRegex.Replace(trimmed, "").Trim();
            return stripped;
        }

        static IDictionary<string, object> CloneDict(IDictionary<string, object> src)
        {
            var copy = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var kv in src)
                copy[kv.Key] = CloneValue(kv.Value);
            return copy;
        }

        static object CloneValue(object value)
        {
            if (value is IDictionary<string, object> dict) return CloneDict(dict);
            if (value is object[] arr) {
                var copy = new object[arr.Length];
                for (int i = 0; i < arr.Length; i++) copy[i] = CloneValue(arr[i]);
                return copy;
            }
            return value;
        }

        static bool SanitizeModelObjectForValidator(IDictionary<string, object> modelCopy)
        {
            bool changed = false;
            string rawSha = Json.Str(modelCopy, "sha256");
            string cleanSha = TrySanitizeVerifyLiveSha256(rawSha, out bool shaMarker);
            if (shaMarker && !string.Equals(cleanSha, rawSha, StringComparison.Ordinal)) {
                modelCopy["sha256"] = cleanSha;
                changed = true;
            }

            string rawUrl = Json.Str(modelCopy, "url");
            string cleanUrl = TrySanitizeVerifyLiveUrl(rawUrl, out bool urlMarker);
            if (urlMarker && !string.Equals(cleanUrl, rawUrl, StringComparison.Ordinal)) {
                modelCopy["url"] = cleanUrl;
                changed = true;
            }

            if (Json.Get(modelCopy, "files") is object[] files) {
                foreach (object fItem in files) {
                    if (!(fItem is IDictionary<string, object> fObj)) continue;
                    string fSha = Json.Str(fObj, "sha256");
                    string cleanFSha = TrySanitizeVerifyLiveSha256(fSha, out bool fShaMarker);
                    if (fShaMarker && !string.Equals(cleanFSha, fSha, StringComparison.Ordinal)) {
                        fObj["sha256"] = cleanFSha;
                        changed = true;
                    }
                    string fUrl = Json.Str(fObj, "url");
                    string cleanFUrl = TrySanitizeVerifyLiveUrl(fUrl, out bool fUrlMarker);
                    if (fUrlMarker && !string.Equals(cleanFUrl, fUrl, StringComparison.Ordinal)) {
                        fObj["url"] = cleanFUrl;
                        changed = true;
                    }
                }
            }
            return changed;
        }

        static bool IsConcreteHttpsUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || ContainsVerifyLive(raw)) return false;
            if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrEmpty(uri.Host)) return false;
            string unescaped = Uri.UnescapeDataString(uri.AbsolutePath);
            return !ModelSecurityPreflightService.ContainsPathTraversal(raw) &&
                !ModelSecurityPreflightService.ContainsPathTraversal(unescaped);
        }

        static string[] ReadRegionList(
            IDictionary<string, object> entry,
            string key,
            string basePath,
            List<CatalogV2ValidationIssue> issues)
        {
            object raw = Json.Get(entry, key);
            if (raw == null) return Array.Empty<string>();
            if (!(raw is object[] arr)) {
                issues.Add(new CatalogV2ValidationIssue {
                    Severity = "ERROR",
                    Code = "POLICY_FIELD_INVALID",
                    Path = basePath + "." + key,
                    Message = key + " must be an array of ISO-3166-1 alpha-2 region strings."
                });
                return Array.Empty<string>();
            }
            var result = new List<string>(arr.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < arr.Length; i++) {
                if (!(arr[i] is string s)) {
                    issues.Add(new CatalogV2ValidationIssue {
                        Severity = "ERROR",
                        Code = "POLICY_FIELD_INVALID",
                        Path = basePath + "." + key + "[" + i + "]",
                        Message = key + " entries must be strings."
                    });
                    continue;
                }
                string norm = NormalizeRegion(s);
                if (!IsValidRegionCode(norm)) {
                    issues.Add(new CatalogV2ValidationIssue {
                        Severity = "ERROR",
                        Code = "REGION_CODE_INVALID",
                        Path = basePath + "." + key + "[" + i + "]",
                        Message = "Invalid ISO-3166-1 alpha-2 region code '" + s + "'."
                    });
                    continue;
                }
                if (seen.Add(norm)) result.Add(norm);
            }
            result.Sort(StringComparer.Ordinal);
            return result.ToArray();
        }

        static bool? ReadOptionalBool(
            IDictionary<string, object> entry,
            string key,
            string basePath,
            List<CatalogV2ValidationIssue> issues)
        {
            object raw = Json.Get(entry, key);
            if (raw == null) return null;
            if (raw is bool b) return b;
            issues.Add(new CatalogV2ValidationIssue {
                Severity = "ERROR",
                Code = "POLICY_FIELD_INVALID",
                Path = basePath + "." + key,
                Message = key + " must be a JSON boolean."
            });
            return null;
        }

        static string ReadOptionalString(
            IDictionary<string, object> entry,
            string key,
            string basePath,
            List<CatalogV2ValidationIssue> issues)
        {
            object raw = Json.Get(entry, key);
            if (raw == null) return null;
            if (raw is string s) return s;
            issues.Add(new CatalogV2ValidationIssue {
                Severity = "ERROR",
                Code = "POLICY_FIELD_INVALID",
                Path = basePath + "." + key,
                Message = key + " must be a string."
            });
            return null;
        }

        static CatalogLoadResult FailResult(string source, string errorCode, string error, CatalogV2ValidationResult validation = null)
        {
            return new CatalogLoadResult {
                Success = false,
                Source = source ?? "<memory>",
                ErrorCode = errorCode,
                Error = error,
                Validation = validation
            };
        }

        public CatalogLoadResult LoadFromJson(string catalogV2Json, string source = "<memory>")
        {
            string safeSource = string.IsNullOrWhiteSpace(source) ? "<memory>" : source;
            if (!string.IsNullOrEmpty(catalogV2Json) && catalogV2Json[0] == '\uFEFF')
                catalogV2Json = catalogV2Json.Substring(1);
            if (string.IsNullOrWhiteSpace(catalogV2Json)) {
                var emptyVal = new CatalogV2ValidationResult {
                    Valid = false,
                    Issues = new[] {
                        new CatalogV2ValidationIssue {
                            Severity = "ERROR",
                            Code = "CATALOG_EMPTY",
                            Path = "$",
                            Message = "Catalog v2 JSON is empty."
                        }
                    }
                };
                return FailResult(safeSource, "CATALOG_EMPTY", "Catalog v2 JSON is empty.", emptyVal);
            }

            if (FitCheckerService.HasInvalidBareJsonToken(catalogV2Json)) {
                var invalidTok = new CatalogV2ValidationResult {
                    Valid = false,
                    Issues = new[] {
                        new CatalogV2ValidationIssue {
                            Severity = "ERROR",
                            Code = "CATALOG_INVALID_JSON",
                            Path = "$",
                            Message = "Catalog v2 JSON contains invalid bare token (NaN/Infinity)."
                        }
                    }
                };
                return FailResult(safeSource, "CATALOG_INVALID_JSON", "Catalog v2 JSON contains invalid bare token (NaN/Infinity).", invalidTok);
            }

            if (CatalogV2Validator.TryFindDuplicateJsonKey(catalogV2Json, out string dupPath)) {
                var dupVal = new CatalogV2ValidationResult {
                    Valid = false,
                    Issues = new[] {
                        new CatalogV2ValidationIssue {
                            Severity = "ERROR",
                            Code = "DUPLICATE_JSON_KEY",
                            Path = dupPath,
                            Message = "Duplicate JSON key detected at '" + dupPath + "'."
                        }
                    }
                };
                return FailResult(safeSource, "DUPLICATE_JSON_KEY", "Duplicate JSON key detected at '" + dupPath + "'.", dupVal);
            }

            IDictionary<string, object> root;
            try {
                root = Json.Map(Json.Read(catalogV2Json));
            } catch (Exception ex) {
                var parseVal = new CatalogV2ValidationResult {
                    Valid = false,
                    Issues = new[] {
                        new CatalogV2ValidationIssue {
                            Severity = "ERROR",
                            Code = "CATALOG_INVALID_JSON",
                            Path = "$",
                            Message = "Catalog v2 JSON parse failed: " + ex.Message
                        }
                    }
                };
                return FailResult(safeSource, "CATALOG_INVALID_JSON", "Catalog v2 JSON parse failed: " + ex.Message, parseVal);
            }

            // Reject non-v2 explicit schema identifiers (omitted schema is allowed if schema_version == 2).
            object rawSchemaId = Json.Get(root, "schema");
            string schemaId = CatalogV2Document.ExpectedSchema;
            if (rawSchemaId != null) {
                string rawSchemaStr = rawSchemaId as string;
                if (rawSchemaStr == null || !string.Equals(rawSchemaStr.Trim(), CatalogV2Document.ExpectedSchema, StringComparison.Ordinal)) {
                    var schemaVal = new CatalogV2ValidationResult {
                        Valid = false,
                        Issues = new[] {
                            new CatalogV2ValidationIssue {
                                Severity = "ERROR",
                                Code = "SCHEMA_IDENTIFIER_INVALID",
                                Path = "$.schema",
                                Message = "Expected schema '" + CatalogV2Document.ExpectedSchema + "'."
                            }
                        }
                    };
                    return FailResult(safeSource, "SCHEMA_IDENTIFIER_INVALID",
                        "Expected schema '" + CatalogV2Document.ExpectedSchema + "'.", schemaVal);
                }
                schemaId = rawSchemaStr.Trim();
            }

            var validation = validator.Validate(catalogV2Json);
            var rawModels = Json.Get(root, "models") as object[];

            // If validation failed solely because draft entries hold [VERIFY_LIVE] sentinels in sha256/url,
            // substitute placeholder tokens strictly in a cloned copy so CatalogV2Validator still validates
            // every other constraint (schema_version==2, https://, no traversal, valid bounds, unique IDs).
            if (!validation.Valid && rawModels != null) {
                var clonedRoot = CloneDict(root);
                if (Json.Get(clonedRoot, "models") is object[] clonedModels) {
                    bool anySanitized = false;
                    foreach (object item in clonedModels) {
                        if (item is IDictionary<string, object> mDict && SanitizeModelObjectForValidator(mDict))
                            anySanitized = true;
                    }
                    if (anySanitized) {
                        var sanitizedValidation = validator.Validate(Json.Write(clonedRoot));
                        if (sanitizedValidation.Valid)
                            validation = sanitizedValidation;
                    }
                }
            }

            if (!validation.Valid) {
                string firstCode = validation.Issues.FirstOrDefault(i => i.Severity == "ERROR")?.Code ?? "CATALOG_VALIDATION_FAILED";
                string firstMsg = validation.Issues.FirstOrDefault(i => i.Severity == "ERROR")?.Message ?? "Catalog v2 validation failed.";
                return FailResult(safeSource, firstCode, firstMsg, validation);
            }

            var extraIssues = new List<CatalogV2ValidationIssue>(validation.Issues ?? Array.Empty<CatalogV2ValidationIssue>());
            var entries = new List<CatalogV2EntryStatus>();
            if (rawModels != null && validation.Models != null) {
                int count = Math.Min(rawModels.Length, validation.Models.Length);
                for (int i = 0; i < count; i++) {
                    string basePath = "$.models[" + i + "]";
                    var rawObj = rawModels[i] as IDictionary<string, object>;
                    var parsed = validation.Models[i];
                    if (rawObj == null || parsed == null) continue;

                    string rawUrl = Json.Str(rawObj, "url");
                    string rawSha = Json.Str(rawObj, "sha256");
                    string status = ReadOptionalString(rawObj, "status", basePath, extraIssues);
                    string notes = ReadOptionalString(rawObj, "notes", basePath, extraIssues);
                    string verificationStateRaw = ReadOptionalString(rawObj, "verification_state", basePath, extraIssues);
                    string licenseRaw = ReadOptionalString(rawObj, "license", basePath, extraIssues);
                    bool? reqAccept = ReadOptionalBool(rawObj, "requires_license_acceptance", basePath, extraIssues);
                    bool? commAllowed = ReadOptionalBool(rawObj, "commercial_use_allowed", basePath, extraIssues);
                    string[] allowedRegions = ReadRegionList(rawObj, "allowed_regions", basePath, extraIssues);
                    string[] blockedRegions = ReadRegionList(rawObj, "blocked_regions", basePath, extraIssues);

                    var markers = new List<string>();
                    if (ContainsVerifyLive(rawSha)) markers.Add("sha256");
                    if (ContainsVerifyLive(rawUrl)) markers.Add("url");
                    if (ContainsVerifyLive(notes)) markers.Add("notes");
                    if (ContainsVerifyLive(status)) markers.Add("status");
                    if (ContainsVerifyLive(verificationStateRaw)) markers.Add("verification_state");

                    if (Json.Get(rawObj, "files") is object[] rawFiles) {
                        for (int fi = 0; fi < rawFiles.Length; fi++) {
                            if (!(rawFiles[fi] is IDictionary<string, object> fObj)) continue;
                            string fPrefix = "files[" + fi + "].";
                            if (ContainsVerifyLive(Json.Str(fObj, "sha256"))) markers.Add(fPrefix + "sha256");
                            if (ContainsVerifyLive(Json.Str(fObj, "url"))) markers.Add(fPrefix + "url");
                            if (ContainsVerifyLive(Json.Str(fObj, "notes"))) markers.Add(fPrefix + "notes");
                            if (ContainsVerifyLive(Json.Str(fObj, "status"))) markers.Add(fPrefix + "status");
                            if (ContainsVerifyLive(Json.Str(fObj, "verification_state"))) markers.Add(fPrefix + "verification_state");
                        }
                    }

                    string normVerState = NormalizeToken(verificationStateRaw);
                    string normStatus = NormalizeToken(status);
                    string resolvedVerState;
                    bool requiresLiveVerification;
                    bool isLiveVerified;

                    if (markers.Count > 0 || normVerState == "verify_live" || normVerState == "pending_live_verification" || normStatus == "verify_live") {
                        resolvedVerState = "verify_live";
                        requiresLiveVerification = true;
                        isLiveVerified = false;
                    } else if (normVerState == "unverified" || normStatus == "unverified") {
                        resolvedVerState = "unverified";
                        requiresLiveVerification = true;
                        isLiveVerified = false;
                    } else if (string.IsNullOrEmpty(normVerState) || normVerState == "verified") {
                        resolvedVerState = "verified";
                        requiresLiveVerification = false;
                        isLiveVerified = true;
                    } else {
                        resolvedVerState = "unverified";
                        requiresLiveVerification = true;
                        isLiveVerified = false;
                        extraIssues.Add(new CatalogV2ValidationIssue {
                            Severity = "WARN",
                            Code = "VERIFICATION_STATE_UNKNOWN",
                            Path = basePath + ".verification_state",
                            Message = "Unrecognized verification_state '" + verificationStateRaw + "'; treating entry conservatively as unverified."
                        });
                    }

                    if (requiresLiveVerification) {
                        extraIssues.Add(new CatalogV2ValidationIssue {
                            Severity = "WARN",
                            Code = "VERIFY_LIVE_PENDING",
                            Path = basePath,
                            Message = "Entry '" + parsed.Id + "' requires live verification before unattended production download" +
                                (markers.Count > 0 ? " (markers: " + string.Join(", ", markers) + ")." : ".")
                        });
                    }

                    // Preserve raw [VERIFY_LIVE] fields on the parsed entry copy as well so callers cannot confuse a placeholder with a real digest/URL.
                    var entryCopy = new CatalogV2ModelEntry {
                        Id = parsed.Id,
                        Name = parsed.Name,
                        Architecture = parsed.Architecture,
                        Url = rawUrl ?? parsed.Url,
                        Sha256 = rawSha ?? parsed.Sha256,
                        Quantization = parsed.Quantization,
                        VramMb = parsed.VramMb,
                        ContextLength = parsed.ContextLength,
                        SizeBytes = parsed.SizeBytes,
                        DraftModel = parsed.DraftModel,
                        VisionMmproj = parsed.VisionMmproj,
                        PreserveThinking = parsed.PreserveThinking,
                        LoraCompatible = parsed.LoraCompatible,
                        Aliases = parsed.Aliases,
                        Files = parsed.Files
                    };

                    entries.Add(new CatalogV2EntryStatus {
                        Entry = entryCopy,
                        RawUrl = rawUrl ?? parsed.Url,
                        RawSha256 = rawSha ?? parsed.Sha256,
                        HasConcreteHttpsUrl = IsConcreteHttpsUrl(rawUrl ?? parsed.Url),
                        HasConcreteSha256 = !string.IsNullOrWhiteSpace(rawSha ?? parsed.Sha256) &&
                            !ContainsVerifyLive(rawSha ?? parsed.Sha256) &&
                            Hex64Regex.IsMatch((rawSha ?? parsed.Sha256).Trim()),
                        Status = status,
                        Notes = notes,
                        VerificationState = resolvedVerState,
                        IsLiveVerified = isLiveVerified,
                        RequiresLiveVerification = requiresLiveVerification,
                        VerifyLiveMarkers = markers.ToArray(),
                        License = NormalizeToken(licenseRaw),
                        RequiresLicenseAcceptance = reqAccept,
                        CommercialUseAllowed = commAllowed,
                        AllowedRegions = allowedRegions,
                        BlockedRegions = blockedRegions
                    });
                }
            }

            validation.Issues = extraIssues.ToArray();
            validation.Valid = extraIssues.All(i => i.Severity != "ERROR");
            if (!validation.Valid) {
                var firstErr = extraIssues.First(i => i.Severity == "ERROR");
                return FailResult(safeSource, firstErr.Code, firstErr.Message, validation);
            }

            var doc = new CatalogV2Document {
                Schema = schemaId,
                SchemaVersion = validation.SchemaVersion ?? CatalogV2Validator.ExpectedSchemaVersion,
                Source = safeSource,
                CatalogId = Json.Str(root, "catalog_id") ?? Json.Str(root, "name"),
                GeneratedAt = Json.Str(root, "generated_at") ?? Json.Str(root, "updated_at"),
                VerificationState = NormalizeToken(Json.Str(root, "verification_state")),
                Notes = Json.Str(root, "notes"),
                Entries = entries.OrderBy(e => e.Id ?? "", StringComparer.OrdinalIgnoreCase).ToArray()
            };

            return new CatalogLoadResult {
                Success = true,
                Source = safeSource,
                Validation = validation,
                Document = doc
            };
        }

        public CatalogLoadResult LoadFromFile(string filePath, long maxBytes = DefaultMaxCatalogBytes)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return FailResult(filePath, "CATALOG_PATH_INVALID", "Catalog file path is required.");
            long limit = ClampMaxBytes(maxBytes);
            try {
                string full = Path.GetFullPath(filePath);
                if (!File.Exists(full))
                    return FailResult(full, "CATALOG_FILE_NOT_FOUND", "Catalog file not found: " + full);
                var info = new FileInfo(full);
                if (info.Length > limit)
                    return FailResult(full, "CATALOG_TOO_LARGE", "Catalog file exceeds maximum allowed size of " + limit + " bytes.");

                using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var ms = new MemoryStream()) {
                    var buf = new byte[8192];
                    int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0) {
                        if (ms.Length + n > limit)
                            return FailResult(full, "CATALOG_TOO_LARGE", "Catalog file exceeds maximum allowed size of " + limit + " bytes.");
                        ms.Write(buf, 0, n);
                    }
                    string text = Encoding.UTF8.GetString(ms.ToArray());
                    return LoadFromJson(text, full);
                }
            } catch (Exception ex) {
                return FailResult(filePath, "CATALOG_READ_ERROR", "Failed to read catalog file: " + ex.Message);
            }
        }

        static bool IsAllowedCatalogUri(Uri uri, out string error)
        {
            error = null;
            if (uri == null || !uri.IsAbsoluteUri) {
                error = "Catalog URI must be an absolute https:// or loopback http:// URI.";
                return false;
            }
            if (!string.IsNullOrEmpty(uri.UserInfo)) {
                error = "Catalog URI must not embed userinfo credentials.";
                return false;
            }
            bool okScheme = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback);
            if (!okScheme) {
                error = "Only https:// or loopback http:// URIs are allowed for catalog loading (found '" + uri.Scheme + "://').";
                return false;
            }
            return true;
        }

        public async Task<CatalogLoadResult> LoadFromUriAsync(
            Uri uri,
            long maxBytes = DefaultMaxCatalogBytes,
            CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref disposed) != 0)
                throw new ObjectDisposedException(nameof(CatalogV2LoaderService));
            string source = uri != null ? uri.ToString() : "<null>";
            if (!IsAllowedCatalogUri(uri, out string uriErr))
                return FailResult(source, "CATALOG_URI_DISALLOWED", uriErr);

            long limit = ClampMaxBytes(maxBytes);
            try {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                    linked.CancelAfter(requestTimeout);
                    using (var req = new HttpRequestMessage(HttpMethod.Get, uri)) {
                        req.Headers.Accept.ParseAdd("application/json");
                        using (var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false)) {
                            int statusCode = (int)resp.StatusCode;
                            if (statusCode >= 300 && statusCode < 400)
                                return FailResult(source, "CATALOG_REDIRECT_DISALLOWED", "Catalog endpoint redirected (HTTP " + statusCode + "); redirects are disallowed.");
                            if (!resp.IsSuccessStatusCode)
                                return FailResult(source, "CATALOG_HTTP_ERROR", "Catalog endpoint returned HTTP " + statusCode + ".");
                            if (resp.Content == null)
                                return FailResult(source, "CATALOG_EMPTY", "Catalog endpoint returned an empty response body.");
                            if (resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > limit)
                                return FailResult(source, "CATALOG_TOO_LARGE", "Catalog response exceeds maximum allowed size of " + limit + " bytes.");

                            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (var ms = new MemoryStream()) {
                                var buf = new byte[8192];
                                int n;
                                while ((n = await stream.ReadAsync(buf, 0, buf.Length, linked.Token).ConfigureAwait(false)) > 0) {
                                    if (ms.Length + n > limit)
                                        return FailResult(source, "CATALOG_TOO_LARGE", "Catalog response exceeds maximum allowed size of " + limit + " bytes.");
                                    ms.Write(buf, 0, n);
                                }
                                string text = Encoding.UTF8.GetString(ms.ToArray());
                                return LoadFromJson(text, source);
                            }
                        }
                    }
                }
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (OperationCanceledException) {
                return FailResult(source, "CATALOG_TIMEOUT", "Catalog request timed out after " + requestTimeout.TotalSeconds.ToString("0.0") + "s.");
            } catch (Exception ex) {
                return FailResult(source, "CATALOG_FETCH_ERROR", "Failed to fetch catalog from URI: " + ex.Message);
            }
        }

        static HashSet<string> BuildNormalizedSet(string[] values, bool upper)
        {
            var set = new HashSet<string>(upper ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            if (values == null) return set;
            foreach (string v in values) {
                string norm = upper ? NormalizeRegion(v) : NormalizeToken(v);
                if (!string.IsNullOrEmpty(norm)) set.Add(norm);
            }
            return set;
        }

        static bool IsImplicitlyNonCommercial(string normLicense)
        {
            if (string.IsNullOrEmpty(normLicense)) return true;
            if (KnownNonCommercialLicenses.Contains(normLicense)) return true;
            if (normLicense.IndexOf("non-commercial", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (normLicense.IndexOf("noncommercial", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (normLicense.StartsWith("cc-by-nc", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public CatalogPolicyDecision EvaluateEntryPolicy(CatalogV2EntryStatus entry, CatalogPolicyOptions options = null)
        {
            var opts = options ?? new CatalogPolicyOptions();
            string entryId = entry?.Id;
            var warnings = new List<string>();

            CatalogPolicyDecision Block(string code, string msg, bool consent = false, string lic = null) =>
                new CatalogPolicyDecision {
                    Allowed = false,
                    EntryId = entryId,
                    BlockedReasonCode = code,
                    BlockedMessage = msg,
                    RequiresUserConsent = consent,
                    RequiredLicenseAcceptance = lic,
                    Warnings = warnings.ToArray()
                };

            if (entry == null || entry.Entry == null)
                return Block("ENTRY_MISSING", "Catalog entry is missing.");

            // 1. [VERIFY_LIVE] / unverified gate
            if (entry.RequiresLiveVerification) {
                string markerDetail = entry.VerifyLiveMarkers != null && entry.VerifyLiveMarkers.Length > 0
                    ? " (" + string.Join(", ", entry.VerifyLiveMarkers) + ")"
                    : "";
                if (opts.RequireLiveVerified) {
                    return Block("VERIFY_LIVE_REQUIRED",
                        "Model '" + entryId + "' is pending live verification" + markerDetail +
                        " and is blocked from unattended download. Opt in via preview/lab mode (RequireLiveVerified=false) only after manual review.");
                }
                warnings.Add("Preview override: model '" + entryId + "' has unverified / [VERIFY_LIVE] status" + markerDetail + ".");
            }

            // 2. License presence / allowlist / denylist
            string normLic = NormalizeToken(entry.License);
            if (string.IsNullOrEmpty(normLic) || string.Equals(normLic, "unknown", StringComparison.Ordinal)) {
                if (!opts.AllowUnknownLicense) {
                    return Block("LICENSE_MISSING_OR_UNKNOWN",
                        "Model '" + entryId + "' has a missing or unknown license.");
                }
                warnings.Add("Model '" + entryId + "' allowed despite missing/unknown license (AllowUnknownLicense=true).");
            }

            var disallowed = BuildNormalizedSet(opts.DisallowedLicenses, upper: false);
            if (!string.IsNullOrEmpty(normLic) && disallowed.Contains(normLic)) {
                return Block("LICENSE_DISALLOWED",
                    "Model '" + entryId + "' license '" + normLic + "' is disallowed by policy.");
            }

            var allowed = BuildNormalizedSet(opts.AllowedLicenses, upper: false);
            if (allowed.Count > 0 && (string.IsNullOrEmpty(normLic) || !allowed.Contains(normLic))) {
                return Block("LICENSE_NOT_ALLOWED",
                    "Model '" + entryId + "' license '" + (normLic ?? "unknown") + "' is not in the configured AllowedLicenses policy.");
            }

            // 3. Commercial-only gate
            if (opts.CommercialOnly) {
                if (entry.CommercialUseAllowed == false) {
                    return Block("COMMERCIAL_USE_DISALLOWED",
                        "Model '" + entryId + "' does not permit commercial use.");
                }
                if (!entry.CommercialUseAllowed.HasValue && IsImplicitlyNonCommercial(normLic)) {
                    return Block("COMMERCIAL_USE_DISALLOWED",
                        "Model '" + entryId + "' license '" + (normLic ?? "unknown") + "' is not cleared for commercial use.");
                }
            }

            // 4. Regional policy gate (case-insensitive ISO-3166-1 alpha-2)
            string callerRegion = NormalizeRegion(opts.RegionCode);
            if (!string.IsNullOrEmpty(callerRegion) && !IsValidRegionCode(callerRegion)) {
                return Block("REGION_CODE_INVALID",
                    "Caller region code '" + opts.RegionCode + "' is not a valid ISO-3166-1 alpha-2 code.");
            }

            if (entry.BlockedRegions != null && entry.BlockedRegions.Length > 0 && !string.IsNullOrEmpty(callerRegion)) {
                if (entry.BlockedRegions.Contains(callerRegion, StringComparer.OrdinalIgnoreCase)) {
                    return Block("REGION_BLOCKED",
                        "Model '" + entryId + "' is blocked in region '" + callerRegion + "'.");
                }
            }

            if (entry.AllowedRegions != null && entry.AllowedRegions.Length > 0) {
                if (string.IsNullOrEmpty(callerRegion)) {
                    if (opts.RequireRegionWhenAllowlistPresent) {
                        return Block("REGION_REQUIRED",
                            "Model '" + entryId + "' restricts distribution to [" + string.Join(", ", entry.AllowedRegions) +
                            "] and caller region was not provided.");
                    }
                } else if (!entry.AllowedRegions.Contains(callerRegion, StringComparer.OrdinalIgnoreCase)) {
                    return Block("REGION_NOT_ALLOWED",
                        "Model '" + entryId + "' is not permitted in region '" + callerRegion +
                        "' (allowed: [" + string.Join(", ", entry.AllowedRegions) + "]).");
                }
            }

            // 5. Clickthrough license acceptance gate (e.g. gemma / llama-community)
            bool needsConsent = entry.RequiresLicenseAcceptance == true ||
                (!entry.RequiresLicenseAcceptance.HasValue && !string.IsNullOrEmpty(normLic) && DefaultClickthroughLicenses.Contains(normLic));
            if (needsConsent) {
                var accepted = BuildNormalizedSet(opts.AcceptedLicenses, upper: false);
                if (string.IsNullOrEmpty(normLic) || !accepted.Contains(normLic)) {
                    return Block("LICENSE_ACCEPTANCE_REQUIRED",
                        "Model '" + entryId + "' requires explicit acceptance of the '" + (normLic ?? "model") + "' license before download.",
                        consent: true,
                        lic: normLic);
                }
            }

            return new CatalogPolicyDecision {
                Allowed = true,
                EntryId = entryId,
                BlockedReasonCode = null,
                BlockedMessage = null,
                RequiresUserConsent = false,
                Warnings = warnings.ToArray()
            };
        }

        public CatalogPolicyDecision[] EvaluateAllEntries(CatalogV2Document document, CatalogPolicyOptions options = null)
        {
            if (document == null || document.Entries == null || document.Entries.Length == 0)
                return Array.Empty<CatalogPolicyDecision>();
            return document.Entries
                .Where(e => e != null)
                .OrderBy(e => e.Id ?? "", StringComparer.OrdinalIgnoreCase)
                .Select(e => EvaluateEntryPolicy(e, options))
                .ToArray();
        }

        public CatalogV2EntryStatus[] FilterEligibleEntries(CatalogV2Document document, CatalogPolicyOptions options = null)
        {
            if (document == null || document.Entries == null || document.Entries.Length == 0)
                return Array.Empty<CatalogV2EntryStatus>();
            return document.Entries
                .Where(e => e != null && EvaluateEntryPolicy(e, options).Allowed)
                .OrderBy(e => e.Id ?? "", StringComparer.OrdinalIgnoreCase)
                .ToArray();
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
