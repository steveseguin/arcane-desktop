using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class MockFitChecker : IFitCheckerService
    {
        internal Func<FitCheckRequest, WindowsMemoryCommitSnapshot, FitCheckResult> OnEvaluateLocal;
        internal Func<Uri, FitCheckRequest, WindowsMemoryCommitSnapshot, CancellationToken, Task<FitCheckResult>> OnCheckWithFallback;
        internal int EvaluateLocalCalls;
        internal int CheckWithFallbackCalls;

        public FitCheckResult EvaluateLocal(FitCheckRequest request, WindowsMemoryCommitSnapshot commitOverride = null)
        {
            EvaluateLocalCalls++;
            if (OnEvaluateLocal != null) return OnEvaluateLocal(request, commitOverride);
            return new FitCheckResult { Fit = "ok", Model = request?.Model, GpuVramMb = 32768, RequiredVramMb = 8192, RequiredCommitMb = 9283, Source = "mock" };
        }

        public FitCheckResult ParseFitResponseJson(string json, FitCheckRequest request = null) =>
            new FitCheckerService().ParseFitResponseJson(json, request);

        public Task<FitCheckResult> CheckFitAsync(Uri serverBaseUri, FitCheckRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(EvaluateLocal(request, null));

        public Task<FitCheckResult> CheckFitWithFallbackAsync(Uri serverBaseUri, FitCheckRequest request, WindowsMemoryCommitSnapshot commitOverride = null, CancellationToken cancellationToken = default)
        {
            CheckWithFallbackCalls++;
            if (OnCheckWithFallback != null) return OnCheckWithFallback(serverBaseUri, request, commitOverride, cancellationToken);
            return Task.FromResult(EvaluateLocal(request, commitOverride));
        }
    }

    sealed class MockDoctorProbe : IDoctorProbeService
    {
        internal Func<DoctorProbeInputs, DoctorCheckV2[]> OnEvaluateLocal;
        internal Func<string, TimeSpan?, CancellationToken, Task<DoctorReportV2>> OnRunProbeAsync;
        internal int EvaluateLocalCalls;
        internal int RunProbeCalls;

        public DoctorReportV2 ParseDoctorJsonV2(string json) =>
            new DoctorProbeService().ParseDoctorJsonV2(json);

        public DoctorCheckV2[] EvaluateLocalChecks(DoctorProbeInputs inputs)
        {
            EvaluateLocalCalls++;
            if (OnEvaluateLocal != null) return OnEvaluateLocal(inputs);
            return Array.Empty<DoctorCheckV2>();
        }

        public Task<DoctorReportV2> RunDoctorProbeAsync(string b70Executable = "b70", TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            RunProbeCalls++;
            if (OnRunProbeAsync != null) return OnRunProbeAsync(b70Executable, timeout, cancellationToken);
            return Task.FromResult(new DoctorReportV2 { SchemaVersion = 2, Os = "windows", ChecksV2 = Array.Empty<DoctorCheckV2>() });
        }
    }

    sealed class SpyCatalogValidator : ICatalogV2Validator
    {
        readonly CatalogV2Validator inner = new CatalogV2Validator();
        internal int ValidateCalls;

        public CatalogV2ValidationResult Validate(string catalogV2Json)
        {
            ValidateCalls++;
            return inner.Validate(catalogV2Json);
        }
    }

    static DoctorReportV2 BuildDoctorReport(params DoctorCheckV2[] checks)
    {
        return new DoctorReportV2 {
            SchemaVersion = 2,
            Os = "windows",
            B70Count = 1,
            ChecksV2 = checks
        };
    }

    static DoctorCheckV2 DocCheck(string id, string status, string summary, string remediation = "")
    {
        return new DoctorCheckV2 {
            Id = id,
            Status = status,
            Summary = summary,
            Remediation = remediation
        };
    }

    static async Task CheckTrackG2Backend()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "arcane-g2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try {
            string validSha = new string('b', 64);
            string validSha2 = new string('c', 64);

            // ===================================================================
            // 1. CatalogV2LoaderService: load, schema validation, file & URI bounds
            // ===================================================================
            var spyValidator = new SpyCatalogValidator();
            ICatalogV2LoaderService loader = new CatalogV2LoaderService(spyValidator);
            var defaultLoader = new CatalogV2LoaderService(); // backwards-compatible default ctor

            string fullCatalogJson = Json.Write(new {
                schema = "arcane.catalog.v2",
                schema_version = 2,
                catalog_id = "arcane-win11-prod",
                generated_at = "2027-01-02T00:00:00Z",
                models = new object[] {
                    new {
                        id = "z-qwen35-9b",
                        name = "Qwen3.5 9B",
                        architecture = "qwen35",
                        url = "https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/main/Qwen3.5-9B-Q4_K_M.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 6144,
                        context_length = 32768,
                        license = "Apache-2.0",
                        commercial_use_allowed = true,
                        allowed_regions = new[] { "us", "ca", "gb", "eu" },
                        blocked_regions = new[] { "cn" },
                        verification_state = "verified"
                    },
                    new {
                        id = "a-gemma4-12b",
                        name = "Gemma 4 12B",
                        architecture = "gemma4",
                        url = "https://huggingface.co/google/gemma-4-12b-gguf/resolve/main/gemma-4-12b-q4_k_m.gguf",
                        sha256 = validSha2,
                        quantization = "Q4_K_M",
                        vram_mb = 9216,
                        context_length = 32768,
                        license = "gemma",
                        commercial_use_allowed = true
                    },
                    new {
                        id = "m-research-only",
                        name = "Research Only Model",
                        architecture = "llama",
                        url = "https://example.org/models/research.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 8192,
                        context_length = 8192,
                        license = "cc-by-nc-4.0",
                        commercial_use_allowed = false
                    }
                }
            });

            var loaded = loader.LoadFromJson(fullCatalogJson, "unit-test");
            Check(loaded.Success &&
                spyValidator.ValidateCalls == 1 &&
                loaded.Document != null &&
                loaded.Document.Schema == "arcane.catalog.v2" &&
                loaded.Document.SchemaVersion == 2 &&
                loaded.Document.CatalogId == "arcane-win11-prod" &&
                loaded.Document.Entries.Length == 3 &&
                loaded.Document.VerifiedEntryCount == 3 &&
                loaded.Document.VerifyLivePendingCount == 0 &&
                loaded.Document.Entries[0].Id == "a-gemma4-12b" &&
                loaded.Document.Entries[2].Id == "z-qwen35-9b" &&
                loaded.Document.Entries[2].HasConcreteHttpsUrl &&
                loaded.Document.Entries[2].HasConcreteSha256 &&
                loaded.Document.Entries[2].AllowedRegions.SequenceEqual(new[] { "CA", "EU", "GB", "US" }) &&
                loaded.Document.Entries[2].BlockedRegions.SequenceEqual(new[] { "CN" }),
                "G2 CatalogV2Loader: loads valid arcane.catalog.v2, delegates to ICatalogV2Validator, normalizes regions, and sorts deterministically");

            // Invalid schema/version/duplicate-key/traversal/bad policy field rejections
            var badV1 = loader.LoadFromJson("{\"schema_version\":1,\"models\":[]}");
            var badSchemaName = loader.LoadFromJson("{\"schema\":\"arcane.catalog.v1\",\"schema_version\":2,\"models\":[]}");
            var dupKey = loader.LoadFromJson("{\"schema_version\":2,\"schema_version\":2,\"models\":[]}");
            var emptyRes = loader.LoadFromJson("   ");
            var badToken = loader.LoadFromJson("{\"schema_version\":2,\"models\":[{\"vram_mb\":NaN}]}");
            var badUrl = loader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new { id = "bad-http", name = "Bad", url = "http://example.org/m.gguf", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 2048, context_length = 4096, license = "mit" }
                }
            }));
            var badSha = loader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new { id = "bad-sha", name = "Bad", url = "https://example.org/m.gguf", sha256 = "not-a-sha", quantization = "Q4_K_M", vram_mb = 2048, context_length = 4096, license = "mit" }
                }
            }));
            var badRegionField = loader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new { id = "bad-reg", name = "Bad", url = "https://example.org/m.gguf", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 2048, context_length = 4096, license = "mit", allowed_regions = new[] { "USA" } }
                }
            }));
            var badBoolField = loader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new { id = "bad-bool", name = "Bad", url = "https://example.org/m.gguf", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 2048, context_length = 4096, license = "mit", commercial_use_allowed = "yes" }
                }
            }));
            Check(!badV1.Success && badV1.ErrorCode == "SCHEMA_VERSION_INVALID" &&
                !badSchemaName.Success && badSchemaName.ErrorCode == "SCHEMA_IDENTIFIER_INVALID" &&
                !dupKey.Success && dupKey.ErrorCode == "DUPLICATE_JSON_KEY" &&
                !emptyRes.Success && emptyRes.ErrorCode == "CATALOG_EMPTY" &&
                !badToken.Success && badToken.ErrorCode == "CATALOG_INVALID_JSON" &&
                !badUrl.Success && badUrl.ErrorCode == "MODEL_URL_INVALID" &&
                !badSha.Success && badSha.ErrorCode == "MODEL_SHA256_INVALID" &&
                !badRegionField.Success && badRegionField.ErrorCode == "REGION_CODE_INVALID" &&
                !badBoolField.Success && badBoolField.ErrorCode == "POLICY_FIELD_INVALID",
                "G2 CatalogV2Loader: rejects v1 schema, wrong schema name, duplicate keys, empty/NaN JSON, non-HTTPS URL, bad SHA, invalid region, and non-bool policy fields");

            // File loading & bounded size enforcement
            string catFile = Path.Combine(tmpDir, "catalog.v2.json");
            File.WriteAllText(catFile, fullCatalogJson, Encoding.UTF8);
            var fileOk = defaultLoader.LoadFromFile(catFile);
            var fileTooLarge = defaultLoader.LoadFromFile(catFile, maxBytes: 32);
            var fileMissing = defaultLoader.LoadFromFile(Path.Combine(tmpDir, "nope.json"));
            Check(fileOk.Success && fileOk.Document.Entries.Length == 3 &&
                !fileTooLarge.Success && fileTooLarge.ErrorCode == "CATALOG_TOO_LARGE" &&
                !fileMissing.Success && fileMissing.ErrorCode == "CATALOG_FILE_NOT_FOUND",
                "G2 CatalogV2Loader: LoadFromFile loads valid catalog and enforces missing-file and maxBytes bounds");

            // URI loading (HTTPS + loopback HTTP allowed; remote HTTP, file://, userinfo, redirects, oversized rejected)
            var uriLoader = new CatalogV2LoaderService(handler: new MockHttpHandler((req, ct) => {
                if (req.RequestUri.AbsolutePath == "/ok.json")
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(fullCatalogJson, Encoding.UTF8, "application/json") });
                if (req.RequestUri.AbsolutePath == "/redir") {
                    var r = new HttpResponseMessage(HttpStatusCode.Redirect);
                    r.Headers.Location = new Uri("https://example.org/ok.json");
                    return Task.FromResult(r);
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 512), Encoding.UTF8, "application/json") });
            }));
            var httpsOk = await uriLoader.LoadFromUriAsync(new Uri("https://catalog.arcane.local/ok.json"));
            var loopbackOk = await uriLoader.LoadFromUriAsync(new Uri("http://127.0.0.1:8080/ok.json"));
            var remoteHttpBlocked = await uriLoader.LoadFromUriAsync(new Uri("http://example.org/ok.json"));
            var fileUriBlocked = await uriLoader.LoadFromUriAsync(new Uri("file:///C:/temp/ok.json"));
            var userInfoBlocked = await uriLoader.LoadFromUriAsync(new Uri("https://user:pass@example.org/ok.json"));
            var redirBlocked = await uriLoader.LoadFromUriAsync(new Uri("https://example.org/redir"));
            var uriTooBig = await uriLoader.LoadFromUriAsync(new Uri("https://example.org/big"), maxBytes: 128);
            Check(httpsOk.Success && loopbackOk.Success &&
                !remoteHttpBlocked.Success && remoteHttpBlocked.ErrorCode == "CATALOG_URI_DISALLOWED" &&
                !fileUriBlocked.Success && fileUriBlocked.ErrorCode == "CATALOG_URI_DISALLOWED" &&
                !userInfoBlocked.Success && userInfoBlocked.ErrorCode == "CATALOG_URI_DISALLOWED" &&
                !redirBlocked.Success && redirBlocked.ErrorCode == "CATALOG_REDIRECT_DISALLOWED" &&
                !uriTooBig.Success && uriTooBig.ErrorCode == "CATALOG_TOO_LARGE",
                "G2 CatalogV2Loader: LoadFromUriAsync allows HTTPS/loopback and rejects remote HTTP, file://, userinfo, redirects, and oversized bodies");

            // ===================================================================
            // 2. [VERIFY_LIVE] marker detection & strict vs preview gating
            // ===================================================================
            string verifyLiveJson = Json.Write(new {
                schema = "arcane.catalog.v2",
                schema_version = 2,
                models = new object[] {
                    new {
                        id = "vl-sha",
                        name = "Pending SHA",
                        url = "https://example.org/a.gguf",
                        sha256 = "[VERIFY_LIVE]",
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "mit"
                    },
                    new {
                        id = "vl-url",
                        name = "Pending URL",
                        url = "[VERIFY_LIVE]",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "apache-2.0"
                    },
                    new {
                        id = "vl-notes",
                        name = "Pending Notes",
                        url = "https://example.org/c.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "apache-2.0",
                        verification_state = "verified",
                        notes = "Release hash pinned after launch [VERIFY_LIVE]"
                    },
                    new {
                        id = "vl-status",
                        name = "Pending Status",
                        url = "https://example.org/d.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "apache-2.0",
                        status = "preview [VERIFY_LIVE]"
                    },
                    new {
                        id = "vl-state",
                        name = "Explicit State VerifyLive",
                        url = "https://example.org/e.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "mit",
                        verification_state = "verify_live"
                    },
                    new {
                        id = "vl-unverified",
                        name = "Explicit Unverified",
                        url = "https://example.org/f.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "mit",
                        verification_state = "unverified"
                    },
                    new {
                        id = "vl-companion",
                        name = "Companion Pending",
                        url = "https://example.org/g.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "mit",
                        files = new[] {
                            new { path = "mmproj.gguf", url = "https://example.org/mmproj.gguf", sha256 = "[VERIFY_LIVE]", role = "vision" }
                        }
                    },
                    new {
                        id = "vl-unknown-state",
                        name = "Unknown State FailClosed",
                        url = "https://example.org/h.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "mit",
                        verification_state = "pending-mystery"
                    },
                    new {
                        id = "live-ok",
                        name = "Live Verified",
                        url = "https://example.org/ok.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 4096,
                        context_length = 8192,
                        license = "mit",
                        verification_state = "verified"
                    }
                }
            });

            var vlLoaded = defaultLoader.LoadFromJson(verifyLiveJson);
            Check(vlLoaded.Success &&
                vlLoaded.Document.VerifyLivePendingCount == 8 &&
                vlLoaded.Document.VerifiedEntryCount == 1 &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-sha").VerifyLiveMarkers.Contains("sha256") &&
                !vlLoaded.Document.Entries.First(e => e.Id == "vl-sha").HasConcreteSha256 &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-url").VerifyLiveMarkers.Contains("url") &&
                !vlLoaded.Document.Entries.First(e => e.Id == "vl-url").HasConcreteHttpsUrl &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-notes").RequiresLiveVerification &&
                !vlLoaded.Document.Entries.First(e => e.Id == "vl-notes").IsLiveVerified &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-status").VerifyLiveMarkers.Contains("status") &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-state").VerificationState == "verify_live" &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-unverified").VerificationState == "unverified" &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-companion").VerifyLiveMarkers.Contains("files[0].sha256") &&
                vlLoaded.Document.Entries.First(e => e.Id == "vl-unknown-state").RequiresLiveVerification &&
                vlLoaded.Validation.HasIssueCode("VERIFY_LIVE_PENDING") &&
                vlLoaded.Validation.HasIssueCode("VERIFICATION_STATE_UNKNOWN"),
                "G2 CatalogV2Loader: detects [VERIFY_LIVE] in sha256/url/notes/status/verification_state/files, overrides verified, and fails closed on unknown state");

            // [VERIFY_LIVE] must NOT bypass http:// or traversal validation
            var insecureVerifyLive = defaultLoader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new { id = "bad-vl-url", name = "Bad", url = "http://evil.example/m.gguf [VERIFY_LIVE]", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 4096, context_length = 8192, license = "mit" }
                }
            }));
            var travVerifyLive = defaultLoader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new { id = "bad-vl-trav", name = "Bad", url = "https://evil.example/a/../m.gguf [VERIFY_LIVE]", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 4096, context_length = 8192, license = "mit" }
                }
            }));
            Check(!insecureVerifyLive.Success && !travVerifyLive.Success,
                "G2 CatalogV2Loader: [VERIFY_LIVE] tag never bypasses HTTPS or path traversal validation");

            // Strict mode blocks all 8 pending entries; preview opt-in allows them with warnings
            var strictEligible = defaultLoader.FilterEligibleEntries(vlLoaded.Document);
            var previewEligible = defaultLoader.FilterEligibleEntries(vlLoaded.Document, new CatalogPolicyOptions { RequireLiveVerified = false });
            var vlDecisionStrict = defaultLoader.EvaluateEntryPolicy(vlLoaded.Document.Entries.First(e => e.Id == "vl-sha"));
            var vlDecisionPreview = defaultLoader.EvaluateEntryPolicy(vlLoaded.Document.Entries.First(e => e.Id == "vl-sha"), new CatalogPolicyOptions { RequireLiveVerified = false });
            Check(strictEligible.Length == 1 && strictEligible[0].Id == "live-ok" &&
                previewEligible.Length == 9 &&
                !vlDecisionStrict.Allowed && vlDecisionStrict.BlockedReasonCode == "VERIFY_LIVE_REQUIRED" &&
                vlDecisionPreview.Allowed && vlDecisionPreview.Warnings.Length == 1,
                "G2 CatalogV2Loader: blocks [VERIFY_LIVE] by default (RequireLiveVerified=true) and permits preview opt-in with warning");

            // ===================================================================
            // 3. License & regional policy gates
            // ===================================================================
            var gemmaEntry = loaded.Document.Entries.First(e => e.Id == "a-gemma4-12b");
            var qwenEntry = loaded.Document.Entries.First(e => e.Id == "z-qwen35-9b");
            var resEntry = loaded.Document.Entries.First(e => e.Id == "m-research-only");

            var gemmaNeedsConsent = defaultLoader.EvaluateEntryPolicy(gemmaEntry, new CatalogPolicyOptions { RegionCode = "US" });
            var gemmaAccepted = defaultLoader.EvaluateEntryPolicy(gemmaEntry, new CatalogPolicyOptions { RegionCode = "US", AcceptedLicenses = new[] { "GEMMA" } });
            var licDisallowed = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = "US", DisallowedLicenses = new[] { "apache-2.0" } });
            var licNotAllowed = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = "US", AllowedLicenses = new[] { "mit" } });
            var commBlocked = defaultLoader.EvaluateEntryPolicy(resEntry, new CatalogPolicyOptions { CommercialOnly = true });
            var commAllowed = defaultLoader.EvaluateEntryPolicy(resEntry, new CatalogPolicyOptions { CommercialOnly = false });
            var regionOkLower = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = "us" });
            var regionBlocked = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = "cn" });
            var regionOutOfAllow = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = "jp" });
            var regionMissingStrict = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = null });
            var regionMissingRelaxed = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = null, RequireRegionWhenAllowlistPresent = false });
            var regionInvalidCaller = defaultLoader.EvaluateEntryPolicy(qwenEntry, new CatalogPolicyOptions { RegionCode = "USA" });

            var unknownLicDoc = defaultLoader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new object[] {
                    new { id = "no-lic", name = "No License", url = "https://example.org/n.gguf", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 4096, context_length = 8192 },
                    new { id = "prop-lic", name = "Proprietary", url = "https://example.org/p.gguf", sha256 = validSha, quantization = "Q4_K_M", vram_mb = 4096, context_length = 8192, license = "proprietary" }
                }
            }));
            var missingLicBlocked = defaultLoader.EvaluateEntryPolicy(unknownLicDoc.Document.Entries.First(e => e.Id == "no-lic"));
            var missingLicOverride = defaultLoader.EvaluateEntryPolicy(unknownLicDoc.Document.Entries.First(e => e.Id == "no-lic"), new CatalogPolicyOptions { AllowUnknownLicense = true });
            var propCommBlocked = defaultLoader.EvaluateEntryPolicy(unknownLicDoc.Document.Entries.First(e => e.Id == "prop-lic"), new CatalogPolicyOptions { CommercialOnly = true });

            Check(!gemmaNeedsConsent.Allowed && gemmaNeedsConsent.BlockedReasonCode == "LICENSE_ACCEPTANCE_REQUIRED" &&
                gemmaNeedsConsent.RequiresUserConsent && gemmaNeedsConsent.RequiredLicenseAcceptance == "gemma" &&
                gemmaAccepted.Allowed && !gemmaAccepted.RequiresUserConsent &&
                !licDisallowed.Allowed && licDisallowed.BlockedReasonCode == "LICENSE_DISALLOWED" &&
                !licNotAllowed.Allowed && licNotAllowed.BlockedReasonCode == "LICENSE_NOT_ALLOWED" &&
                !commBlocked.Allowed && commBlocked.BlockedReasonCode == "COMMERCIAL_USE_DISALLOWED" &&
                commAllowed.Allowed &&
                regionOkLower.Allowed &&
                !regionBlocked.Allowed && regionBlocked.BlockedReasonCode == "REGION_BLOCKED" &&
                !regionOutOfAllow.Allowed && regionOutOfAllow.BlockedReasonCode == "REGION_NOT_ALLOWED" &&
                !regionMissingStrict.Allowed && regionMissingStrict.BlockedReasonCode == "REGION_REQUIRED" &&
                regionMissingRelaxed.Allowed &&
                !regionInvalidCaller.Allowed && regionInvalidCaller.BlockedReasonCode == "REGION_CODE_INVALID" &&
                !missingLicBlocked.Allowed && missingLicBlocked.BlockedReasonCode == "LICENSE_MISSING_OR_UNKNOWN" &&
                missingLicOverride.Allowed &&
                !propCommBlocked.Allowed && propCommBlocked.BlockedReasonCode == "COMMERCIAL_USE_DISALLOWED",
                "G2 PolicyGates: enforces clickthrough gemma consent, license allow/deny/unknown, commercial-only, and case-insensitive regional allow/block gates");

            // Deterministic ordering of EvaluateAllEntries and FilterEligibleEntries
            var allEval = defaultLoader.EvaluateAllEntries(loaded.Document, new CatalogPolicyOptions { RegionCode = "US", CommercialOnly = true });
            var filteredUs = defaultLoader.FilterEligibleEntries(loaded.Document, new CatalogPolicyOptions { RegionCode = "US", CommercialOnly = true });
            Check(allEval.Select(d => d.EntryId).SequenceEqual(new[] { "a-gemma4-12b", "m-research-only", "z-qwen35-9b" }) &&
                filteredUs.Select(e => e.Id).SequenceEqual(new[] { "z-qwen35-9b" }),
                "G2 PolicyGates: EvaluateAllEntries and FilterEligibleEntries return deterministic sorted results");

            // Preview opt-in must NOT bypass region/license gates
            var vlRestrictedDoc = defaultLoader.LoadFromJson(Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new {
                        id = "vl-cn-blocked", name = "VL Blocked Region",
                        url = "https://example.org/x.gguf", sha256 = "[VERIFY_LIVE]",
                        quantization = "Q4_K_M", vram_mb = 4096, context_length = 8192,
                        license = "gemma", blocked_regions = new[] { "CN" }
                    }
                }
            }));
            var vlPreviewRegionBlock = defaultLoader.EvaluateEntryPolicy(vlRestrictedDoc.Document.Entries[0], new CatalogPolicyOptions { RequireLiveVerified = false, RegionCode = "CN" });
            var vlPreviewConsent = defaultLoader.EvaluateEntryPolicy(vlRestrictedDoc.Document.Entries[0], new CatalogPolicyOptions { RequireLiveVerified = false, RegionCode = "US" });
            Check(!vlPreviewRegionBlock.Allowed && vlPreviewRegionBlock.BlockedReasonCode == "REGION_BLOCKED" &&
                !vlPreviewConsent.Allowed && vlPreviewConsent.BlockedReasonCode == "LICENSE_ACCEPTANCE_REQUIRED" && vlPreviewConsent.RequiresUserConsent,
                "G2 PolicyGates: preview opt-in (RequireLiveVerified=false) still enforces regional and clickthrough consent gates");

            // ===================================================================
            // 4. Desktop readiness wiring (IFitCheckerService + IDoctorProbeService)
            // ===================================================================
            var b70Gpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_E223&SUBSYS_00008086", "Intel Arc Pro B70");
            var b70Probe = new ArcGpuProbeResult { Adapters = new[] { b70Gpu }, Recommended = b70Gpu };
            var healthyMem = new WindowsMemoryCommitSnapshot {
                TotalPhysicalGiB = 64.0, AvailablePhysicalGiB = 50.0,
                CommitLimitGiB = 96.0, CommitAvailableGiB = 82.0, Measured = true
            };

            // Backwards-compatible default constructor
            IDesktopReadinessService defaultReadiness = new DesktopReadinessService();
            var defaultSnap = defaultReadiness.BuildProductionReadinessSnapshot(
                configuredEngineExe: null, installedEngineExe: null,
                selectedLocalModelPath: null, libraryRoots: null,
                localPort: 8001, activeModelId: "qwen3-0.6b-compact",
                gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem);
            Check(defaultSnap != null && defaultSnap.Diagnostics != null &&
                defaultSnap.Diagnostics.FitEvaluationState == "evaluated" &&
                defaultSnap.Diagnostics.DoctorEvaluationState == "not_evaluated" &&
                defaultSnap.ReadinessStatus == "ready",
                "G2 Readiness: default DesktopReadinessService evaluates local fit cleanly with backwards-compatible ctor");

            // 4a. Healthy ready state via async pipeline with mocked IFitCheckerService + IDoctorProbeService
            var healthyDoctor = BuildDoctorReport(
                DocCheck("win11_b70_driver", "pass", "Driver 32.0.101.9261 OK"),
                DocCheck("ze_loader_conflict", "pass", "System32 ze_loader.dll OK"),
                DocCheck("win11_pcie_aspm_ac", "pass", "ASPM AC 0x0"),
                DocCheck("whea_17_cold_ramp", "pass", "0 WHEA-17 events"),
                DocCheck("win11_wddm_commit_budget", "pass", "Commit limit 96 GiB OK"),
                DocCheck("amd_opencl_pal_subgroup_canary", "skip", "No AMD OpenCL PAL platform"));
            var mockFitOk = new MockFitChecker();
            var mockDocOk = new MockDoctorProbe { OnRunProbeAsync = (exe, to, ct) => Task.FromResult(healthyDoctor) };
            var readySvc = new DesktopReadinessService(mockFitOk, mockDocOk);
            var readySnap = await readySvc.EvaluateAsync(
                activeModelId: "qwen4-35b-a3b", gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem);
            var readyJson = Json.Read(Json.Write(readySnap.ToPublicJsonObject()));
            var readyDiagJson = Json.Get(readyJson, "diagnostics");
            var readyKeyChecks = Json.Get(Json.Get(readyDiagJson, "doctor"), "key_checks");
            Check(mockFitOk.CheckWithFallbackCalls == 1 && mockDocOk.RunProbeCalls == 1 &&
                readySnap.ReadinessStatus == "ready" &&
                readySnap.Diagnostics.Status == "ready" &&
                !readySnap.Diagnostics.IsBlocked &&
                !readySnap.Diagnostics.HasWarnings &&
                readySnap.Diagnostics.DoctorFindings.Win11B70Driver.Status == "pass" &&
                readySnap.Diagnostics.DoctorFindings.ZeLoaderConflict.Status == "pass" &&
                readySnap.Diagnostics.DoctorFindings.Win11PcieAspmAc.Status == "pass" &&
                readySnap.Diagnostics.DoctorFindings.Whea17.Status == "pass" &&
                readySnap.Diagnostics.DoctorFindings.Win11WddmCommitBudget.Status == "pass" &&
                readySnap.Diagnostics.DoctorFindings.AmdOpenClPalSubgroupCanary.Status == "skip" &&
                Json.Str(readyJson, "readiness_status") == "ready" &&
                Json.Str(Json.Get(readyKeyChecks, "win11_b70_driver"), "status") == "pass" &&
                Json.Str(Json.Get(readyKeyChecks, "amd_opencl_pal_subgroup_canary"), "status") == "skip",
                "G2 Readiness: healthy doctor v2 + fit yields ready status and projects all 6 key checks in public JSON");

            // 4b. Warning-only state (ASPM 0x2 + AMD PAL + Qwen3.5 balanced + MULTISLOT_LONG_CTX) stays usable (ready_with_warnings)
            var warnDoctor = BuildDoctorReport(
                DocCheck("win11_b70_driver", "pass", "Driver 32.0.101.9261 OK"),
                DocCheck("ze_loader_conflict", "pass", "System32 ze_loader.dll OK"),
                DocCheck("win11_pcie_aspm_ac", "warn", "Win11 PCIe ASPM AC setting is 0x2 (Maximum power savings)", "powercfg /setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0"),
                DocCheck("whea_17_cold_ramp", "warn", "2 recent WHEA-17 errors", "Disable PCIe ASPM"),
                DocCheck("win11_wddm_commit_budget", "pass", "Commit budget OK"),
                DocCheck("amd_opencl_pal_subgroup_canary", "warn", "PAL 3661.0 canary mismatch", "Use pure OpenCL 1.2 wave32 LDS reduction"));
            var warnFit = new MockFitChecker {
                OnEvaluateLocal = (req, mem) => new FitCheckResult {
                    Fit = "warn",
                    Model = "qwen3.5-9b",
                    Mode = "balanced",
                    Kv = "q8_0",
                    Slots = 4,
                    Ctx = 8192,
                    GpuVramMb = 32768,
                    RequiredVramMb = 12000,
                    RequiredCommitMb = 14156,
                    CommitLimitMb = 98304,
                    CommitAvailMb = 83968,
                    Advisories = new[] {
                        new FitAdvisory { Severity = "warn", Code = "QWEN35_BALANCED_SLOWDOWN", Message = "qwen35 balanced slowdown", Remediation = "Use --mode lossless --kv f16" },
                        new FitAdvisory { Severity = "warn", Code = "MULTISLOT_LONG_CTX", Message = "4x8K multi-slot slowdown", Remediation = "Reduce slots or ctx" }
                    },
                    Source = "mock"
                }
            };
            var warnDoc = new MockDoctorProbe { OnRunProbeAsync = (exe, to, ct) => Task.FromResult(warnDoctor) };
            var warnSvc = new DesktopReadinessService(warnFit, warnDoc);
            var warnSnap = await warnSvc.EvaluateAsync(
                activeModelId: "ajax-9b", gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem,
                fitCheckRequest: new FitCheckRequest { Model = "qwen3.5-9b", Mode = "balanced", Kv = "q8_0", Slots = 4, Ctx = 8192 });
            Check(warnSnap.ExecutionMode == "local_bmg_gpu" &&
                warnSnap.ReadinessStatus == "ready_with_warnings" &&
                warnSnap.Diagnostics.Status == "ready_with_warnings" &&
                !warnSnap.Diagnostics.IsBlocked &&
                warnSnap.Diagnostics.HasWarnings &&
                warnSnap.Diagnostics.BlockingIssues.Length == 0 &&
                warnSnap.Diagnostics.Warnings.Any(w => w.Code == "win11_pcie_aspm_ac") &&
                warnSnap.Diagnostics.Warnings.Any(w => w.Code == "amd_opencl_pal_subgroup_canary") &&
                warnSnap.Diagnostics.Warnings.Any(w => w.Code == "QWEN35_BALANCED_SLOWDOWN") &&
                warnSnap.Diagnostics.Warnings.Any(w => w.Code == "MULTISLOT_LONG_CTX") &&
                warnSnap.Diagnostics.Remediations.Any(r => r.Contains("powercfg")) &&
                warnSnap.Diagnostics.Remediations.Any(r => r.Contains("lossless")),
                "G2 Readiness: ASPM 0x2, AMD PAL, Qwen3.5 balanced, and MULTISLOT_LONG_CTX warnings keep readiness usable as ready_with_warnings");

            // 4c. Hard-blocked doctor state (ze_loader_conflict + win11_b70_driver fail)
            var failDoctor = BuildDoctorReport(
                DocCheck("win11_b70_driver", "fail", "Driver 32.0.101.8100 unsupported", "Install WHQL driver 32.0.101.9261"),
                DocCheck("ze_loader_conflict", "fail", "Bundled ze_loader.dll shadows System32", "Remove bundled ze_loader.dll"),
                DocCheck("win11_pcie_aspm_ac", "pass", "ASPM 0x0"),
                DocCheck("whea_17_cold_ramp", "pass", "0 WHEA-17"),
                DocCheck("win11_wddm_commit_budget", "pass", "Commit OK"),
                DocCheck("amd_opencl_pal_subgroup_canary", "skip", "No AMD"));
            var failDocSvc = new DesktopReadinessService(new MockFitChecker(), new MockDoctorProbe { OnRunProbeAsync = (exe, to, ct) => Task.FromResult(failDoctor) });
            var failDocSnap = await failDocSvc.EvaluateAsync(
                activeModelId: "qwen4-35b-a3b", gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem);
            Check(failDocSnap.ReadinessStatus == "blocked" &&
                failDocSnap.Diagnostics.IsBlocked &&
                failDocSnap.Diagnostics.BlockingIssues.Any(b => b.Code == "win11_b70_driver") &&
                failDocSnap.Diagnostics.BlockingIssues.Any(b => b.Code == "ze_loader_conflict") &&
                failDocSnap.Diagnostics.Remediations.Any(r => r.Contains("32.0.101.9261")) &&
                failDocSnap.Diagnostics.Remediations.Any(r => r.Contains("Remove bundled ze_loader.dll")) &&
                !failDocSnap.NextActions.Any(a => a.StartsWith("System ready:", StringComparison.Ordinal)),
                "G2 Readiness: doctor failures (ze_loader_conflict / driver fail) hard-block readiness with actionable remediation hints");

            // 4d. Hard-blocked fit state (fits == false / WDDM commit exceeded)
            var noFitMock = new MockFitChecker {
                OnEvaluateLocal = (req, mem) => new FitCheckResult {
                    Fit = "no_fit",
                    Model = req?.Model,
                    GpuVramMb = 32768,
                    RequiredVramMb = 30000,
                    RequiredCommitMb = 34000,
                    CommitLimitMb = 24576,
                    CommitAvailMb = 18000,
                    Advisories = new[] {
                        new FitAdvisory { Severity = "critical", Code = "WDDM_COMMIT_EXCEEDS_LIMIT", Message = "Required OS commit 34000 MiB exceeds limit 24576 MiB.", Remediation = "Increase the Windows NVMe pagefile." }
                    },
                    Source = "mock"
                }
            };
            var failFitSvc = new DesktopReadinessService(noFitMock, new MockDoctorProbe { OnRunProbeAsync = (exe, to, ct) => Task.FromResult(healthyDoctor) });
            var failFitSnap = await failFitSvc.EvaluateAsync(
                activeModelId: "qwen4-35b-a3b", gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem);
            var noFitFallbackMock = new MockFitChecker {
                OnEvaluateLocal = (req, mem) => new FitCheckResult { Fit = "no_fit", Warnings = new[] { "Server rejected fit" }, Remediation = new[] { "Shrink ctx" }, Source = "server" }
            };
            var failFitFallbackSnap = await new DesktopReadinessService(noFitFallbackMock, new MockDoctorProbe { OnRunProbeAsync = (exe, to, ct) => Task.FromResult(healthyDoctor) })
                .EvaluateAsync(activeModelId: "qwen4-35b-a3b", gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem);
            Check(failFitSnap.ReadinessStatus == "blocked" &&
                failFitSnap.Diagnostics.IsBlocked &&
                failFitSnap.Diagnostics.BlockingIssues.Any(b => b.Code == "WDDM_COMMIT_EXCEEDS_LIMIT") &&
                failFitSnap.Diagnostics.Remediations.Any(r => r.Contains("pagefile")) &&
                failFitFallbackSnap.ReadinessStatus == "blocked" &&
                failFitFallbackSnap.Diagnostics.BlockingIssues.Any(b => b.Code == "FIT_NO_FIT"),
                "G2 Readiness: fit rejections (WDDM_COMMIT_EXCEEDS_LIMIT and advisory-less no_fit) hard-block readiness with remediation");

            // 4e. Probe error resilience + real FitCheckerService / DoctorProbeService end-to-end via local inputs
            var errSvc = new DesktopReadinessService(
                new MockFitChecker { OnCheckWithFallback = (u, r, m, ct) => { throw new InvalidOperationException("fit boom"); } },
                new MockDoctorProbe { OnRunProbeAsync = (e, t, ct) => { throw new FileNotFoundException("b70 not found"); } });
            var errSnap = await errSvc.EvaluateAsync(
                activeModelId: "qwen4-35b-a3b", gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem);
            Check(errSnap.ReadinessStatus == "ready_with_warnings" &&
                !errSnap.Diagnostics.IsBlocked &&
                errSnap.Diagnostics.DoctorEvaluationState == "error" &&
                errSnap.Diagnostics.FitEvaluationState == "error" &&
                errSnap.Diagnostics.Warnings.Any(w => w.Code == "DOCTOR_PROBE_ERROR") &&
                errSnap.Diagnostics.Warnings.Any(w => w.Code == "FIT_CHECK_ERROR"),
                "G2 Readiness: missing b70 / fit exception degrades gracefully to ready_with_warnings without crashing");

            var realLocalInputs = new DoctorProbeInputs {
                IsWindows = true,
                HasAspmProbe = true,
                AspmAcIndex = 2,
                HasOpenClPalProbe = true,
                OpenClPalEntries = new[] { new DoctorOpenClPalEntry { Platform = "AMD Accelerated Parallel Processing", DriverVersion = "3661.0 (PAL)", Os = "Windows", Pal = true, ObservedSum = 136, ExpectedSum = 528, SubgroupSize = 32 } },
                HasCommitProbe = true,
                CommitLimitMb = 98304,
                CommitAvailMb = 83968,
                PhysTotalMb = 65536,
                VramMb = 32768
            };
            var realCombinedSnap = ArcaneOnboardingService.ProbeSystem(
                installRoot: null, modelDirs: null, localPort: 8001, activeModelId: "qwen3.5-9b",
                gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem,
                fitCheckerService: new FitCheckerService(),
                doctorProbeService: new DoctorProbeService(),
                fitCheckRequest: new FitCheckRequest { Model = "qwen3.5-9b", VramMb = 9000, Slots = 4, Ctx = 8192, Kv = "q8_0", Mode = "balanced", GpuVramMb = 32768 },
                doctorInputsOverride: realLocalInputs);
            Check(realCombinedSnap.ReadinessStatus == "ready_with_warnings" &&
                !realCombinedSnap.Diagnostics.IsBlocked &&
                realCombinedSnap.Diagnostics.Warnings.Any(w => w.Code == "win11_pcie_aspm_ac") &&
                realCombinedSnap.Diagnostics.Warnings.Any(w => w.Code == "amd_opencl_pal_subgroup_canary") &&
                realCombinedSnap.Diagnostics.Warnings.Any(w => w.Code == "QWEN35_BALANCED_SLOWDOWN") &&
                realCombinedSnap.Diagnostics.Warnings.Any(w => w.Code == "MULTISLOT_LONG_CTX"),
                "G2 Readiness: real FitCheckerService + DoctorProbeService combine cleanly in ProbeSystem as ready_with_warnings");

            var mockDocLocal = new MockDoctorProbe {
                OnEvaluateLocal = inputs => new[] {
                    DocCheck("win11_wddm_commit_budget", "fail", "Mock WDDM commit budget exceeded", "Expand pagefile")
                }
            };
            var mockFitLocal = new MockFitChecker();
            var syncInjectedSnap = new DesktopReadinessService(mockFitLocal, mockDocLocal).BuildProductionReadinessSnapshot(
                configuredEngineExe: null, installedEngineExe: null,
                selectedLocalModelPath: null, libraryRoots: null,
                localPort: 8001, activeModelId: "qwen3-0.6b-compact",
                gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0, memoryCommitOverride: healthyMem,
                doctorInputsOverride: realLocalInputs);
            Check(mockDocLocal.EvaluateLocalCalls == 1 && mockFitLocal.EvaluateLocalCalls == 1 &&
                syncInjectedSnap.ReadinessStatus == "blocked" &&
                syncInjectedSnap.Diagnostics.BlockingIssues.Any(b => b.Code == "win11_wddm_commit_budget"),
                "G2 Readiness: sync BuildProductionReadinessSnapshot invokes injected IFitCheckerService + IDoctorProbeService.EvaluateLocalChecks");

            // 5. Ajax-9B first-class catalog pin verification (HF LFS + SHA256SUMS, mandatory LoRA, lossless f16 KV, CatalogV2Validator & Store())
            const string ajaxRev = "9b5d7f1e836ebf8c3d1061264aedfb482ced73ed";
            const string ajaxBaseSha = "0484bdb9ce47c5ffc3f2bdee86c1a7a6a91ae3b31a1563baf73d707160b63723";
            const string ajaxLoraSha = "9829109f27c7cd01a9ab11e3e9a1a4d8ed1b000d776d373aad05aec43428184f";
            const string ajaxVisionSha = "c8cdf77cfff9640da21570a7cd9a520eba6385d38f4fd825a3b1a9c6dde16ec9";
            const long ajaxBaseBytes = 5780098720L;
            const long ajaxLoraBytes = 346260896L;
            const long ajaxVisionBytes = 918165440L;
            var hex64 = new System.Text.RegularExpressions.Regex("^[0-9a-f]{64}$");

            var ajaxEntry = Catalog.FindById("ajax-9b");
            var ajaxMain = ajaxEntry?.BundleFiles?.FirstOrDefault(f => f.Role == "main");
            var ajaxLora = ajaxEntry?.BundleFiles?.FirstOrDefault(f => f.Role == "lora");
            var ajaxVision = ajaxEntry?.BundleFiles?.FirstOrDefault(f => f.Role == "vision");
            Check(ajaxEntry != null &&
                ajaxEntry.Size == ajaxBaseBytes &&
                ajaxEntry.HasVerifiedHash &&
                hex64.IsMatch(ajaxEntry.Hash) &&
                ajaxEntry.Hash == ajaxBaseSha &&
                ajaxEntry.RecommendedKv == "f16" &&
                ajaxEntry.SupportsLora &&
                ajaxEntry.SupportsVision &&
                ajaxEntry.BundleFiles.Length == 3 &&
                ajaxEntry.BundleFiles.All(f => f.Revision == ajaxRev && f.SizeBytes > 0 && f.HasPinnedSha256 && hex64.IsMatch(f.Sha256) &&
                    f.ResolveDownloadUrl().Contains("/resolve/" + ajaxRev + "/")) &&
                ajaxMain != null && ajaxMain.FileName == "ajax-base-Q4_K_M.gguf" && ajaxMain.Required &&
                    ajaxMain.SizeBytes == ajaxBaseBytes && ajaxMain.Sha256 == ajaxBaseSha &&
                ajaxLora != null && ajaxLora.FileName == "ajax-adapter-f32.gguf" && ajaxLora.Required &&
                    ajaxLora.SizeBytes == ajaxLoraBytes && ajaxLora.Sha256 == ajaxLoraSha &&
                ajaxVision != null && ajaxVision.FileName == "mmproj-ajax-f16.gguf" && !ajaxVision.Required &&
                    ajaxVision.SizeBytes == ajaxVisionBytes && ajaxVision.Sha256 == ajaxVisionSha &&
                ajaxEntry.RequiredBundleBytes == ajaxBaseBytes + ajaxLoraBytes,
                "G2 Catalog ajax-9b: exact HF byte sizes, pinned revision, 64-hex SHA-256 on all 3 artifacts, mandatory LoRA, and lossless f16 KV");

            string ajaxV2Json = Json.Write(new {
                schema_version = 2,
                models = new object[] {
                    new {
                        id = ajaxEntry.Id,
                        name = ajaxEntry.Name,
                        architecture = ajaxEntry.Arch,
                        url = ajaxMain.ResolveDownloadUrl(),
                        sha256 = ajaxEntry.Hash,
                        quantization = ajaxEntry.Quant,
                        vram_mb = ajaxEntry.FullVramGiB * 1024,
                        context_length = ajaxEntry.RecommendedContext,
                        size_bytes = ajaxEntry.Size,
                        lora_compatible = ajaxEntry.SupportsLora,
                        files = ajaxEntry.BundleFiles.Select(f => new {
                            path = f.RelativeLocalPath,
                            url = f.ResolveDownloadUrl(),
                            sha256 = f.Sha256,
                            size_bytes = f.SizeBytes,
                            role = f.Role
                        }).ToArray()
                    }
                }
            });
            var ajaxV2Result = new CatalogV2Validator().Validate(ajaxV2Json);
            Check(ajaxV2Result.Valid &&
                ajaxV2Result.ModelCount == 1 &&
                ajaxV2Result.Issues.All(i => i.Severity != "ERROR") &&
                ajaxV2Result.Models[0].Files.Length == 3 &&
                ajaxV2Result.Models[0].SizeBytes == ajaxBaseBytes,
                "G2 Catalog ajax-9b: projected arcane.catalog.v2 entry passes CatalogV2Validator with zero errors");

            string ajaxStoreDir = Path.Combine(tmpDir, "ajax_store");
            Directory.CreateDirectory(ajaxStoreDir);
            bool ajaxStoreRejectedMismatch = false;
            try {
                await ajaxEntry.Store(new MemoryStream(new byte[] { 0x47 }), ajaxStoreDir, null, CancellationToken.None);
            } catch (InvalidDataException ex) {
                ajaxStoreRejectedMismatch = ex.Message.Contains("Model verification failed");
            }
            bool ajaxSingleFetchBlocked = false;
            try {
                await ajaxEntry.Fetch(ajaxStoreDir, null, CancellationToken.None);
            } catch (InvalidOperationException ex) {
                ajaxSingleFetchBlocked = ex.Message.Contains("ajax-adapter-f32.gguf");
            }
            string ajaxBaseOnlyDir = Path.Combine(tmpDir, "ajax_base_only");
            Directory.CreateDirectory(ajaxBaseOnlyDir);
            File.WriteAllBytes(Path.Combine(ajaxBaseOnlyDir, "ajax-base-Q4_K_M.gguf"), new byte[] { 0x47 });
            var ajaxReadiness = ModelBundleFetcher.InspectBundleReadiness(ajaxEntry, ajaxBaseOnlyDir);
            Check(ajaxStoreRejectedMismatch &&
                !Directory.EnumerateFiles(ajaxStoreDir).Any() &&
                ajaxSingleFetchBlocked &&
                ajaxReadiness.MissingRequiredFiles.Contains("ajax-adapter-f32.gguf"),
                "G2 Catalog ajax-9b: Store() verifies pinned digest, single-file Fetch() blocks missing LoRA, and readiness flags missing mandatory adapter");
        } finally {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
