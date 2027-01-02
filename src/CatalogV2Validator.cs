using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal interface ICatalogV2Validator
    {
        CatalogV2ValidationResult Validate(string catalogV2Json);
    }

    internal sealed class CatalogV2ValidationIssue
    {
        internal string Severity { get; set; } // "ERROR" | "WARN"
        internal string Code { get; set; }
        internal string Path { get; set; }
        internal string Message { get; set; }
    }

    internal sealed class CatalogV2CompanionFile
    {
        internal string Path { get; set; }
        internal string Url { get; set; }
        internal string Sha256 { get; set; }
        internal long? SizeBytes { get; set; }
        internal string Role { get; set; }
    }

    internal sealed class CatalogV2ModelEntry
    {
        internal string Id { get; set; }
        internal string Name { get; set; }
        internal string Architecture { get; set; }
        internal string Url { get; set; }
        internal string Sha256 { get; set; }
        internal string Quantization { get; set; }
        internal double VramMb { get; set; }
        internal int ContextLength { get; set; }
        internal long? SizeBytes { get; set; }
        internal string DraftModel { get; set; }
        internal string VisionMmproj { get; set; }
        internal bool? PreserveThinking { get; set; }
        internal bool? LoraCompatible { get; set; }
        internal string[] Aliases { get; set; } = Array.Empty<string>();
        internal CatalogV2CompanionFile[] Files { get; set; } = Array.Empty<CatalogV2CompanionFile>();
    }

    internal sealed class CatalogV2ValidationResult
    {
        internal bool Valid { get; set; }
        internal int? SchemaVersion { get; set; }
        internal int ModelCount { get; set; }
        internal CatalogV2ValidationIssue[] Issues { get; set; } = Array.Empty<CatalogV2ValidationIssue>();
        internal CatalogV2ModelEntry[] Models { get; set; } = Array.Empty<CatalogV2ModelEntry>();

        internal bool HasIssueCode(string code) =>
            Issues != null && Issues.Any(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    // Strict schema validator for Arcane / b70 Catalog v2 JSON documents.
    internal sealed class CatalogV2Validator : ICatalogV2Validator
    {
        internal const int ExpectedSchemaVersion = 2;
        internal const double MaxVramMb = 1048576.0; // 1 TiB
        internal const int MinContextLength = 128;
        internal const int MaxContextLength = 10485760; // 10M tokens

        static readonly Regex ModelIdRegex = new Regex(@"^[a-z0-9][a-z0-9._-]{1,127}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex Hex64Regex = new Regex(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
        static readonly Regex QuantRegex = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,63}$", RegexOptions.Compiled);
        static readonly HashSet<string> KnownQuants = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "F32", "F16", "FP16", "BF16", "FP8", "FP4", "MXFP4", "MXFP8", "NVFP4",
            "Q2_0", "Q2_K", "Q3_K", "Q4_0", "Q4_1", "Q4_K", "Q4_K_M", "Q4_K_S",
            "Q5_0", "Q5_1", "Q5_K", "Q5_K_M", "Q6_K", "Q8_0", "Q8_1", "Q8_K",
            "IQ1_S", "IQ1_M", "IQ2_XXS", "IQ2_XS", "IQ2_S", "IQ3_XXS", "IQ3_S", "IQ4_NL", "IQ4_XS",
            "UD-IQ2_XXS", "UD-IQ3_XXS", "UD-IQ4_XS", "UD-Q4_K_M", "UD-Q4_K_XL", "UD-Q6_K_XL", "UD-Q8_K_XL",
            "GSQ-RCO-IQ2_XXS", "GSQ-RCO-IQ3_S", "XeBit4", "INT4-Q4_K", "PQ2_0", "PTQ1_0"
        };

        // Raw JSON duplicate-key scanner (JavaScriptSerializer silently overwrites duplicate keys).
        internal static bool TryFindDuplicateJsonKey(string json, out string duplicatePath)
        {
            duplicatePath = null;
            int pos = 0, len = json.Length;

            void SkipWs()
            {
                while (pos < len && (json[pos] == ' ' || json[pos] == '\t' || json[pos] == '\r' || json[pos] == '\n')) pos++;
            }

            string ReadJsonString()
            {
                if (pos >= len || json[pos] != '"') return null;
                pos++;
                var sb = new System.Text.StringBuilder();
                while (pos < len) {
                    char c = json[pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\') {
                        if (pos >= len) return null;
                        char esc = json[pos++];
                        if (esc == 'u' && pos + 4 <= len &&
                            int.TryParse(json.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp)) {
                            sb.Append((char)cp);
                            pos += 4;
                        } else {
                            sb.Append(esc);
                        }
                    } else {
                        sb.Append(c);
                    }
                }
                return null;
            }

            bool ScanValue(string path, int depth, out string dup)
            {
                dup = null;
                if (depth > 48) return true;
                SkipWs();
                if (pos >= len) return true;
                char c = json[pos];
                if (c == '{') {
                    pos++;
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    SkipWs();
                    if (pos < len && json[pos] == '}') { pos++; return true; }
                    while (pos < len) {
                        SkipWs();
                        string k = ReadJsonString();
                        if (k == null) return true;
                        string childPath = string.IsNullOrEmpty(path) ? k : path + "." + k;
                        if (!keys.Add(k)) { dup = childPath; return false; }
                        SkipWs();
                        if (pos >= len || json[pos] != ':') return true;
                        pos++;
                        if (!ScanValue(childPath, depth + 1, out dup)) return false;
                        SkipWs();
                        if (pos >= len) return true;
                        if (json[pos] == ',') { pos++; continue; }
                        if (json[pos] == '}') { pos++; return true; }
                        return true;
                    }
                    return true;
                }
                if (c == '[') {
                    pos++;
                    int idx = 0;
                    SkipWs();
                    if (pos < len && json[pos] == ']') { pos++; return true; }
                    while (pos < len) {
                        if (!ScanValue(path + "[" + idx + "]", depth + 1, out dup)) return false;
                        idx++;
                        SkipWs();
                        if (pos >= len) return true;
                        if (json[pos] == ',') { pos++; continue; }
                        if (json[pos] == ']') { pos++; return true; }
                        return true;
                    }
                    return true;
                }
                if (c == '"') { ReadJsonString(); return true; }
                while (pos < len && json[pos] != ',' && json[pos] != '}' && json[pos] != ']' && !char.IsWhiteSpace(json[pos]))
                    pos++;
                return true;
            }

            return !ScanValue("$", 0, out duplicatePath);
        }

        static bool IsExactSchemaVersion2(object raw, out int? parsed)
        {
            parsed = null;
            if (raw is int i) { parsed = i; return i == ExpectedSchemaVersion; }
            if (raw is long l && l >= int.MinValue && l <= int.MaxValue) { parsed = (int)l; return l == ExpectedSchemaVersion; }
            return false;
        }

        static bool TryValidateHttpsUrl(string url, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(url)) {
                error = "URL is required and must be a non-empty https:// URI.";
                return false;
            }
            if (url.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch))) {
                error = "URL must not contain whitespace or control characters.";
                return false;
            }
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)) {
                error = "URL is not a valid absolute URI.";
                return false;
            }
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) {
                error = "Only https:// URLs are permitted in catalog v2 (found '" + uri.Scheme + "://').";
                return false;
            }
            if (!string.IsNullOrEmpty(uri.UserInfo)) {
                error = "URL must not embed userinfo credentials.";
                return false;
            }
            if (string.IsNullOrEmpty(uri.Host)) {
                error = "URL must include a valid host.";
                return false;
            }
            string rawPath = Uri.UnescapeDataString(uri.AbsolutePath);
            if (ModelSecurityPreflightService.ContainsPathTraversal(url) || ModelSecurityPreflightService.ContainsPathTraversal(rawPath)) {
                error = "URL path contains traversal sequence ('..').";
                return false;
            }
            return true;
        }

        static bool TryReadFiniteDouble(object raw, out double value)
        {
            value = 0;
            if (raw is int i) { value = i; return true; }
            if (raw is long l) { value = l; return true; }
            if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d)) { value = d; return true; }
            if (raw is decimal dec) { value = (double)dec; return true; }
            return false;
        }

        static bool TryReadExactInt(object raw, out int value)
        {
            value = 0;
            if (raw is int i) { value = i; return true; }
            if (raw is long l && l >= int.MinValue && l <= int.MaxValue) { value = (int)l; return true; }
            return false;
        }

        public CatalogV2ValidationResult Validate(string catalogV2Json)
        {
            var issues = new List<CatalogV2ValidationIssue>();
            var parsedModels = new List<CatalogV2ModelEntry>();
            int? schemaVersion = null;

            void Err(string code, string path, string msg) =>
                issues.Add(new CatalogV2ValidationIssue { Severity = "ERROR", Code = code, Path = path, Message = msg });
            void Warn(string code, string path, string msg) =>
                issues.Add(new CatalogV2ValidationIssue { Severity = "WARN", Code = code, Path = path, Message = msg });

            if (string.IsNullOrWhiteSpace(catalogV2Json)) {
                Err("CATALOG_EMPTY", "$", "Catalog v2 JSON is empty.");
                return new CatalogV2ValidationResult { Valid = false, Issues = issues.ToArray() };
            }
            if (FitCheckerService.HasInvalidBareJsonToken(catalogV2Json)) {
                Err("CATALOG_INVALID_JSON", "$", "Catalog v2 JSON contains invalid bare token (NaN/Infinity).");
                return new CatalogV2ValidationResult { Valid = false, Issues = issues.ToArray() };
            }
            if (TryFindDuplicateJsonKey(catalogV2Json, out string dupPath)) {
                Err("DUPLICATE_JSON_KEY", dupPath, "Duplicate JSON key detected at '" + dupPath + "'.");
                return new CatalogV2ValidationResult { Valid = false, Issues = issues.ToArray() };
            }

            IDictionary<string, object> root;
            try {
                root = Json.Map(Json.Read(catalogV2Json));
            } catch (Exception ex) {
                Err("CATALOG_INVALID_JSON", "$", "Catalog v2 JSON parse failed: " + ex.Message);
                return new CatalogV2ValidationResult { Valid = false, Issues = issues.ToArray() };
            }

            object rawSchema = Json.Get(root, "schema_version");
            if (rawSchema == null) {
                Err("SCHEMA_VERSION_MISSING", "$.schema_version", "Catalog v2 requires integer schema_version == 2.");
            } else if (!IsExactSchemaVersion2(rawSchema, out schemaVersion)) {
                Err("SCHEMA_VERSION_INVALID", "$.schema_version", "Expected exact integer schema_version == 2.");
            }

            var rawModels = Json.Get(root, "models") as object[];
            if (rawModels == null) {
                Err("MODELS_MISSING", "$.models", "Catalog v2 requires a 'models' array.");
                return new CatalogV2ValidationResult {
                    Valid = false,
                    SchemaVersion = schemaVersion,
                    Issues = issues.ToArray()
                };
            }
            if (rawModels.Length == 0) {
                Err("MODELS_EMPTY", "$.models", "Catalog v2 'models' array must not be empty.");
            }

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int idx = 0; idx < rawModels.Length; idx++) {
                string basePath = "$.models[" + idx + "]";
                var entry = rawModels[idx] as IDictionary<string, object>;
                if (entry == null) {
                    Err("MODEL_ENTRY_INVALID", basePath, "Model entry must be a JSON object.");
                    continue;
                }

                // id
                string id = Json.Str(entry, "id");
                if (string.IsNullOrWhiteSpace(id)) {
                    Err("MODEL_ID_MISSING", basePath + ".id", "Model entry requires a non-empty 'id'.");
                } else if (ModelSecurityPreflightService.ContainsPathTraversal(id) || id.Contains("/") || id.Contains("\\") || !ModelIdRegex.IsMatch(id)) {
                    Err("MODEL_ID_INVALID", basePath + ".id", "Invalid model id '" + id + "'.");
                } else if (!seenIds.Add(id)) {
                    Err("DUPLICATE_MODEL_ID", basePath + ".id", "Duplicate model id '" + id + "'.");
                }

                // name
                string name = Json.Str(entry, "name");
                if (string.IsNullOrWhiteSpace(name))
                    Err("MODEL_NAME_MISSING", basePath + ".name", "Model entry requires a non-empty 'name'.");

                // url
                string url = Json.Str(entry, "url");
                if (string.IsNullOrWhiteSpace(url)) {
                    Err("MODEL_URL_MISSING", basePath + ".url", "Model entry requires an https:// 'url'.");
                } else if (!TryValidateHttpsUrl(url, out string urlErr)) {
                    string code = urlErr.IndexOf("traversal", StringComparison.OrdinalIgnoreCase) >= 0 ? "PATH_TRAVERSAL" : "MODEL_URL_INVALID";
                    Err(code, basePath + ".url", urlErr);
                }

                // sha256
                string sha256 = Json.Str(entry, "sha256");
                if (string.IsNullOrWhiteSpace(sha256) || !Hex64Regex.IsMatch(sha256))
                    Err("MODEL_SHA256_INVALID", basePath + ".sha256", "Model entry requires a valid 64-character hex 'sha256'.");

                // quantization
                string quant = Json.Str(entry, "quantization");
                if (string.IsNullOrWhiteSpace(quant) || ModelSecurityPreflightService.ContainsPathTraversal(quant) || !QuantRegex.IsMatch(quant)) {
                    Err("MODEL_QUANTIZATION_INVALID", basePath + ".quantization", "Model entry requires a valid 'quantization' identifier.");
                } else if (!KnownQuants.Contains(quant)) {
                    Warn("MODEL_QUANTIZATION_UNRECOGNIZED", basePath + ".quantization", "Unrecognized quantization label '" + quant + "'.");
                }

                // vram_mb
                object rawVram = Json.Get(entry, "vram_mb");
                double vramMb = 0;
                if (rawVram == null || !TryReadFiniteDouble(rawVram, out vramMb)) {
                    Err("MODEL_VRAM_INVALID", basePath + ".vram_mb", "Model entry requires finite numeric 'vram_mb'.");
                } else if (vramMb <= 0.0 || vramMb > MaxVramMb) {
                    Err("MODEL_VRAM_OUT_OF_RANGE", basePath + ".vram_mb", "vram_mb must be in (0, " + MaxVramMb + "].");
                }

                // context_length
                object rawCtx = Json.Get(entry, "context_length");
                int ctxLen = 0;
                if (rawCtx == null || !TryReadExactInt(rawCtx, out ctxLen)) {
                    Err("MODEL_CONTEXT_INVALID", basePath + ".context_length", "Model entry requires integer 'context_length'.");
                } else if (ctxLen < MinContextLength || ctxLen > MaxContextLength) {
                    Err("MODEL_CONTEXT_OUT_OF_RANGE", basePath + ".context_length",
                        "context_length must be between " + MinContextLength + " and " + MaxContextLength + ".");
                }

                // optional size_bytes
                long? sizeBytes = null;
                object rawSize = Json.Get(entry, "size_bytes");
                if (rawSize != null) {
                    if (rawSize is int si && si > 0) sizeBytes = si;
                    else if (rawSize is long sl && sl > 0) sizeBytes = sl;
                    else Err("MODEL_SIZE_INVALID", basePath + ".size_bytes", "size_bytes must be a positive integer.");
                }

                // optional draft_model
                string draftModel = ValidateOptionalCompanion(Json.Get(entry, "draft_model"), basePath + ".draft_model", Err);

                // optional vision_mmproj
                string visionMmproj = ValidateOptionalCompanion(Json.Get(entry, "vision_mmproj"), basePath + ".vision_mmproj", Err);

                // optional preserve_thinking
                bool? preserveThinking = null;
                object rawPt = Json.Get(entry, "preserve_thinking");
                if (rawPt != null) {
                    if (rawPt is bool pt) preserveThinking = pt;
                    else Err("MODEL_BOOL_FIELD_INVALID", basePath + ".preserve_thinking", "preserve_thinking must be a JSON boolean.");
                }

                // optional lora_compatible
                bool? loraCompatible = null;
                object rawLora = Json.Get(entry, "lora_compatible");
                if (rawLora != null) {
                    if (rawLora is bool lc) loraCompatible = lc;
                    else Err("MODEL_BOOL_FIELD_INVALID", basePath + ".lora_compatible", "lora_compatible must be a JSON boolean.");
                }

                // optional aliases
                var aliases = Array.Empty<string>();
                object rawAliases = Json.Get(entry, "aliases");
                if (rawAliases != null) {
                    if (rawAliases is object[] arr && arr.All(a => a is string && !string.IsNullOrWhiteSpace((string)a))) {
                        aliases = arr.Cast<string>().ToArray();
                    } else {
                        Err("MODEL_ALIASES_INVALID", basePath + ".aliases", "aliases must be an array of non-empty strings.");
                    }
                }

                // optional files array
                var filesList = new List<CatalogV2CompanionFile>();
                object rawFiles = Json.Get(entry, "files");
                if (rawFiles != null) {
                    var farr = rawFiles as object[];
                    if (farr == null) {
                        Err("MODEL_FILES_INVALID", basePath + ".files", "files must be an array of file objects.");
                    } else {
                        for (int fi = 0; fi < farr.Length; fi++) {
                            string fpath = basePath + ".files[" + fi + "]";
                            var fobj = farr[fi] as IDictionary<string, object>;
                            if (fobj == null) {
                                Err("MODEL_FILE_ENTRY_INVALID", fpath, "files entry must be an object.");
                                continue;
                            }
                            string rel = Json.Str(fobj, "path") ?? Json.Str(fobj, "filename");
                            if (ModelSecurityPreflightService.IsUnsafeRelativePath(rel))
                                Err("PATH_TRAVERSAL", fpath + ".path", "Companion file path is unsafe or contains traversal: '" + (rel ?? "") + "'.");
                            string furl = Json.Str(fobj, "url");
                            if (!string.IsNullOrWhiteSpace(furl) && !TryValidateHttpsUrl(furl, out string fUrlErr))
                                Err(fUrlErr.IndexOf("traversal", StringComparison.OrdinalIgnoreCase) >= 0 ? "PATH_TRAVERSAL" : "MODEL_URL_INVALID", fpath + ".url", fUrlErr);
                            string fsha = Json.Str(fobj, "sha256");
                            if (fsha != null && !Hex64Regex.IsMatch(fsha))
                                Err("MODEL_SHA256_INVALID", fpath + ".sha256", "Companion file sha256 must be 64 hex characters.");
                            long? fsize = null;
                            object rawFSize = Json.Get(fobj, "size_bytes");
                            if (rawFSize != null) {
                                if (rawFSize is int fsi && fsi > 0) fsize = fsi;
                                else if (rawFSize is long fsl && fsl > 0) fsize = fsl;
                                else Err("MODEL_SIZE_INVALID", fpath + ".size_bytes", "Companion file size_bytes must be positive.");
                            }
                            filesList.Add(new CatalogV2CompanionFile {
                                Path = rel,
                                Url = furl,
                                Sha256 = fsha,
                                SizeBytes = fsize,
                                Role = Json.Str(fobj, "role")
                            });
                        }
                    }
                }

                parsedModels.Add(new CatalogV2ModelEntry {
                    Id = id,
                    Name = name,
                    Architecture = Json.Str(entry, "architecture") ?? Json.Str(entry, "arch"),
                    Url = url,
                    Sha256 = sha256,
                    Quantization = quant,
                    VramMb = vramMb,
                    ContextLength = ctxLen,
                    SizeBytes = sizeBytes,
                    DraftModel = draftModel,
                    VisionMmproj = visionMmproj,
                    PreserveThinking = preserveThinking,
                    LoraCompatible = loraCompatible,
                    Aliases = aliases,
                    Files = filesList.ToArray()
                });
            }

            return new CatalogV2ValidationResult {
                Valid = issues.All(i => i.Severity != "ERROR"),
                SchemaVersion = schemaVersion,
                ModelCount = rawModels.Length,
                Issues = issues.ToArray(),
                Models = parsedModels.ToArray()
            };
        }

        static string ValidateOptionalCompanion(object raw, string fieldPath, Action<string, string, string> err)
        {
            if (raw == null) return null;
            if (raw is string str) {
                if (string.IsNullOrWhiteSpace(str)) {
                    err("COMPANION_INVALID", fieldPath, fieldPath + " must not be blank.");
                    return null;
                }
                if (str.IndexOf("://", StringComparison.Ordinal) >= 0) {
                    if (!TryValidateHttpsUrl(str, out string urlErr))
                        err(urlErr.IndexOf("traversal", StringComparison.OrdinalIgnoreCase) >= 0 ? "PATH_TRAVERSAL" : "MODEL_URL_INVALID", fieldPath, urlErr);
                } else if (ModelSecurityPreflightService.IsUnsafeRelativePath(str)) {
                    err("PATH_TRAVERSAL", fieldPath, fieldPath + " contains unsafe path or traversal: '" + str + "'.");
                }
                return str;
            }
            if (raw is IDictionary<string, object> obj) {
                string cUrl = Json.Str(obj, "url");
                string cPath = Json.Str(obj, "path") ?? Json.Str(obj, "filename");
                string cSha = Json.Str(obj, "sha256");
                if (cUrl != null && !TryValidateHttpsUrl(cUrl, out string urlErr))
                    err(urlErr.IndexOf("traversal", StringComparison.OrdinalIgnoreCase) >= 0 ? "PATH_TRAVERSAL" : "MODEL_URL_INVALID", fieldPath + ".url", urlErr);
                if (cPath != null && ModelSecurityPreflightService.IsUnsafeRelativePath(cPath))
                    err("PATH_TRAVERSAL", fieldPath + ".path", fieldPath + ".path contains unsafe path or traversal.");
                if (cSha != null && !Hex64Regex.IsMatch(cSha))
                    err("MODEL_SHA256_INVALID", fieldPath + ".sha256", fieldPath + ".sha256 must be 64 hex characters.");
                if (cUrl == null && cPath == null)
                    err("COMPANION_INVALID", fieldPath, fieldPath + " object must include 'url' or 'path'.");
                return cUrl ?? cPath;
            }
            err("COMPANION_INVALID", fieldPath, fieldPath + " must be a string or companion object.");
            return null;
        }
    }
}
