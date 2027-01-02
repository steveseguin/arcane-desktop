using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class ZipDownloadMockHandler : HttpMessageHandler
    {
        internal byte[] Payload;
        internal HttpStatusCode Status = HttpStatusCode.OK;
        internal Uri LastUri;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            var resp = new HttpResponseMessage(Status);
            if (Status == HttpStatusCode.OK && Payload != null) {
                resp.Content = new ByteArrayContent(Payload);
                resp.Content.Headers.ContentLength = Payload.Length;
            } else {
                resp.Content = new StringContent("error");
            }
            return Task.FromResult(resp);
        }
    }

    static string CreateSyntheticWin11BundleZip(
        string zipPath,
        string releaseTag = "arcane-v2.11-universal",
        string gpuTargetName = "bmg_g31",
        string enginePayload = "MZ-ARCANE-V211-GOOD",
        bool tamperEngineSha = false,
        bool addMixedLegacyUr = false,
        bool zeroByteUmf = false,
        bool omitTokenizer = false,
        bool addUnlistedRogueFile = false,
        string injectZipSlipEntry = null,
        string omitServeModule = null,
        string zeroByteServeModule = null,
        bool omitServerManifest = false,
        string provenanceAotTargetOverride = null,
        string manifestGpuTargetOverride = null,
        bool omitManifestTarget = false)
    {
        string top = releaseTag + "-" + gpuTargetName + "-win64-x86_64";
        string provTarget = provenanceAotTargetOverride ??
            (gpuTargetName == "xelpg" || gpuTargetName == "xe_lpg" || gpuTargetName == "spir64"
                ? "spir64"
                : "intel_gpu_" + gpuTargetName);
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal) {
            ["bin/arcane.exe"] = Encoding.UTF8.GetBytes(enginePayload),
            ["bin/libmmd.dll"] = Encoding.UTF8.GetBytes("LIBMMD"),
            ["bin/sycl9.dll"] = Encoding.UTF8.GetBytes("SYCL9"),
            ["bin/ur_win_proxy_loader.dll"] = Encoding.UTF8.GetBytes("UR_PROXY"),
            ["bin/ur_loader_shared.dll"] = Encoding.UTF8.GetBytes("UR_SHARED_2026_3"),
            ["bin/umf.dll"] = zeroByteUmf ? Array.Empty<byte>() : Encoding.UTF8.GetBytes("UMF"),
            ["bin/libhwloc-15.dll"] = Encoding.UTF8.GetBytes("HWLOC"),
            ["bin/arcane-build-provenance.json"] = Encoding.UTF8.GetBytes(
                omitManifestTarget && provenanceAotTargetOverride == null
                    ? "{}"
                    : "{\"aot_target\":\"" + provTarget + "\"}"),
            ["README.md"] = Encoding.UTF8.GetBytes("# Arcane Test Bundle\n")
        };
        foreach (var mod in WindowsEngineInstaller.RequiredServerModuleEntries) {
            if (!string.IsNullOrEmpty(omitServeModule) &&
                string.Equals(mod.Value, omitServeModule, StringComparison.OrdinalIgnoreCase))
                continue;
            bool makeZero = !string.IsNullOrEmpty(zeroByteServeModule) &&
                string.Equals(mod.Value, zeroByteServeModule, StringComparison.OrdinalIgnoreCase);
            files[mod.Value] = makeZero ? Array.Empty<byte>() : Encoding.UTF8.GetBytes("# " + mod.Value + " stub\n");
        }
        if (!omitTokenizer)
            files["bin/arcane_tokenizer.exe"] = Encoding.UTF8.GetBytes("MZ-TOK");
        if (addMixedLegacyUr)
            files["bin/ur_adapter_level_zero.dll"] = Encoding.UTF8.GetBytes("STALE_LEGACY_UR");

        Func<byte[], string> shaOf = bytes => {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        };

        var binaries = new Dictionary<string, object> {
            ["engine"] = new Dictionary<string, object> {
                ["path"] = "bin/arcane.exe",
                ["bytes"] = files["bin/arcane.exe"].Length,
                ["sha256"] = shaOf(files["bin/arcane.exe"])
            }
        };
        if (!omitTokenizer) {
            binaries["native_tokenizer"] = new Dictionary<string, object> {
                ["path"] = "bin/arcane_tokenizer.exe",
                ["bytes"] = files["bin/arcane_tokenizer.exe"].Length,
                ["sha256"] = shaOf(files["bin/arcane_tokenizer.exe"])
            };
        }

        var manifestDict = new Dictionary<string, object> {
            ["format"] = "b70-runtime-release-v1",
            ["release"] = releaseTag,
            ["tag"] = releaseTag,
            ["binaries"] = binaries
        };
        if (!omitManifestTarget) {
            manifestDict["gpu_target_name"] = gpuTargetName;
            manifestDict["gpu_target"] = manifestGpuTargetOverride ??
                (gpuTargetName == "xelpg" || gpuTargetName == "xe_lpg" || gpuTargetName == "spir64"
                    ? "spir64"
                    : "intel_gpu_" + gpuTargetName);
        }
        if (!omitServerManifest) {
            var serverMap = new Dictionary<string, object>();
            foreach (var mod in WindowsEngineInstaller.RequiredServerModuleEntries) {
                if (!files.TryGetValue(mod.Value, out byte[] modBytes)) continue;
                serverMap[mod.Key] = new Dictionary<string, object> {
                    ["path"] = mod.Value,
                    ["bytes"] = modBytes.Length,
                    ["sha256"] = shaOf(modBytes)
                };
            }
            manifestDict["server"] = serverMap;
        }
        string manifestJson = Json.Write(manifestDict);
        files["manifest.json"] = Encoding.UTF8.GetBytes(manifestJson);

        var sumSb = new StringBuilder();
        foreach (var kv in files) {
            string digest = shaOf(kv.Value);
            if (tamperEngineSha && kv.Key == "bin/arcane.exe")
                digest = new string('0', 64);
            sumSb.Append(digest).Append("  ").Append(kv.Key).Append('\n');
        }

        using (var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var z = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false)) {
            foreach (var kv in files) {
                var e = z.CreateEntry(top + "/" + kv.Key, CompressionLevel.Fastest);
                using (var s = e.Open()) s.Write(kv.Value, 0, kv.Value.Length);
            }
            var sumEntry = z.CreateEntry(top + "/SHA256SUMS.txt", CompressionLevel.Fastest);
            using (var s = sumEntry.Open()) {
                var b = Encoding.UTF8.GetBytes(sumSb.ToString());
                s.Write(b, 0, b.Length);
            }
            if (addUnlistedRogueFile) {
                var rogue = z.CreateEntry(top + "/bin/rogue_inject.dll", CompressionLevel.Fastest);
                using (var s = rogue.Open()) {
                    var b = Encoding.UTF8.GetBytes("ROGUE");
                    s.Write(b, 0, b.Length);
                }
            }
            if (!string.IsNullOrEmpty(injectZipSlipEntry)) {
                var evil = z.CreateEntry(injectZipSlipEntry, CompressionLevel.Fastest);
                using (var s = evil.Open()) {
                    var b = Encoding.UTF8.GetBytes("PWNED");
                    s.Write(b, 0, b.Length);
                }
            }
        }
        return WindowsEngineInstaller.ComputeFileSha256(zipPath);
    }

    static async Task CheckWaveHJWin11InstallerAndAgents()
    {
        // 1. IntelArcGpuClassifier: PCI ID classification (bmg_g31, bmg_g21, xe1, xe_lpg, fallback, unsupported) + safe WMI probe.
        var b70 = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_E223&SUBSYS_12348086&REV_00\4&1A2B3C&0&0008", "Intel Arc Pro B70");
        Check(b70.Arch == "bmg_g31" && b70.SyclTarget == "intel_gpu_bmg_g31" && b70.Supported && !b70.IsExperimental && b70.DeviceId == "E223",
            "IntelArcGpuClassifier maps Arc Pro B70 PCI ID 8086:E223 to bmg_g31");

        foreach (string g21Id in new[] { "8086:E20B", "8086:E20C", "8086:E212", "8086:E211", "8086:E210" }) {
            var g21 = IntelArcGpuClassifier.Classify(g21Id);
            Check(g21.Arch == "bmg_g21" && g21.SyclTarget == "intel_gpu_bmg_g21" && g21.Supported && !g21.IsExperimental,
                "IntelArcGpuClassifier maps BMG-G21 SKU " + g21Id + " to bmg_g21");
        }

        foreach (string xe1Id in new[] { "0x56A0", "56A1", "8086:56A5", @"PCI\VEN_8086&DEV_56B1&SUBSYS_00008086" }) {
            var xe1 = IntelArcGpuClassifier.Classify(xe1Id);
            Check(xe1.Arch == "xe1" && xe1.SyclTarget == "spir64" && xe1.Supported && !xe1.IsExperimental,
                "IntelArcGpuClassifier maps Alchemist A-series " + xe1Id + " to xe1");
        }

        var arl = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_7D67&SUBSYS_00008086", "Intel(R) Graphics");
        Check(arl.Arch == "xe_lpg" && arl.Supported && arl.IsExperimental,
            "IntelArcGpuClassifier classifies Arrow Lake 8086:7D67 as experimental xe_lpg");

        var nv = IntelArcGpuClassifier.Classify(@"PCI\VEN_10DE&DEV_1E02&SUBSYS_129E10DE", "NVIDIA TITAN RTX");
        var amd = IntelArcGpuClassifier.Classify(@"PCI\VEN_1002&DEV_7590&SUBSYS_00001002", "AMD Radeon RX 9060 XT");
        var unkIntel = IntelArcGpuClassifier.Classify("8086:1234", "Unknown Intel");
        var badInput = IntelArcGpuClassifier.Classify("not-a-pci-id");
        Check(nv.Arch == "unsupported" && !nv.Supported && nv.SyclTarget == null &&
            amd.Arch == "unsupported" && !amd.Supported &&
            unkIntel.Arch == "fallback" && !unkIntel.Supported && unkIntel.SyclTarget == "spir64" &&
            badInput.Arch == "unsupported" && !badInput.Supported,
            "IntelArcGpuClassifier cleanly reports unsupported non-Intel and fallback unknown-Intel PCI IDs");

        var best = IntelArcGpuClassifier.SelectBestTarget(new[] { nv, arl, b70, amd });
        Check(best != null && best.Arch == "bmg_g31",
            "IntelArcGpuClassifier.SelectBestTarget prioritizes discrete bmg_g31 over iGPU and non-Intel adapters");

        var localProbe = IntelArcGpuClassifier.ProbeLocalGpus();
        Check(localProbe != null && localProbe.Adapters != null,
            "IntelArcGpuClassifier.ProbeLocalGpus never throws on any Windows host");

        // 2. WindowsEngineInstaller: atomic install, fail-closed tamper/zip-slip/mixed-UR/bad-SHA, existing install untouched, HTTP download.
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-wave-hj-inst-" + Guid.NewGuid().ToString("N"));
        string zipDir = Path.Combine(tmpRoot, "zips");
        string installRoot = Path.Combine(tmpRoot, "installed");
        Directory.CreateDirectory(zipDir);
        Directory.CreateDirectory(installRoot);
        try {
            string goodZip = Path.Combine(zipDir, "good-v1.zip");
            string goodSha = CreateSyntheticWin11BundleZip(goodZip, enginePayload: "MZ-ARCANE-V1-ORIGINAL");

            // Bad expected archive SHA-256 fails closed
            var badZipShaRes = await WindowsEngineInstaller.InstallFromZipAsync(goodZip, installRoot, expectedZipSha256: new string('f', 64));
            Check(!badZipShaRes.Success && badZipShaRes.Error.Contains("SHA-256 mismatch"),
                "WindowsEngineInstaller rejects mismatched archive SHA-256 before extraction");

            // Good install succeeds and promotes to <installRoot>\<tag>-<arch>
            var ok1 = await WindowsEngineInstaller.InstallFromZipAsync(goodZip, installRoot, expectedZipSha256: goodSha);
            string expectedFinal = Path.Combine(installRoot, "arcane-v2.11-universal-bmg_g31");
            Check(ok1.Success &&
                string.Equals(ok1.InstallDirectory, expectedFinal, StringComparison.OrdinalIgnoreCase) &&
                ok1.ReleaseTag == "arcane-v2.11-universal" &&
                ok1.TargetArch == "bmg_g31" &&
                ok1.OneApiLayout == "2026.3+" &&
                ok1.VerifiedFileCount == 20 &&
                File.Exists(ok1.EngineExecutable) &&
                File.Exists(ok1.TokenizerExecutable) &&
                File.Exists(ok1.UniversalServerScript) &&
                Directory.GetDirectories(installRoot, ".staging-*").Length == 0,
                "WindowsEngineInstaller atomically installs verified Win11 bundle into <installRoot>\\<tag>-<arch> with 0 staging leftovers");

            // Write a marker in existing install to prove EVERY failing reinstall leaves it untouched.
            string markerPath = Path.Combine(expectedFinal, "existing-working-marker.txt");
            File.WriteAllText(markerPath, "KEEP-ME-INTACT");

            // Fail-closed test matrix: zip-slip, bad SHA256SUMS, unlisted rogue DLL, mixed UR DLLs, 0-byte UMF, missing tokenizer, old release
            string slipZip1 = Path.Combine(zipDir, "slip1.zip");
            CreateSyntheticWin11BundleZip(slipZip1, injectZipSlipEntry: "../escaped_hj.txt");
            var rSlip1 = await WindowsEngineInstaller.InstallFromZipAsync(slipZip1, installRoot);
            Check(!rSlip1.Success && !File.Exists(Path.Combine(installRoot, "escaped_hj.txt")),
                "WindowsEngineInstaller blocks ../ zip-slip path traversal fail-closed");

            string slipZip2 = Path.Combine(zipDir, "slip2.zip");
            CreateSyntheticWin11BundleZip(slipZip2, injectZipSlipEntry: "pkg/../../escaped_hj2.txt");
            var rSlip2 = await WindowsEngineInstaller.InstallFromZipAsync(slipZip2, installRoot);
            Check(!rSlip2.Success && !File.Exists(Path.Combine(installRoot, "escaped_hj2.txt")),
                "WindowsEngineInstaller blocks nested dot-dot zip-slip path traversal fail-closed");

            string badShaZip = Path.Combine(zipDir, "badsha.zip");
            CreateSyntheticWin11BundleZip(badShaZip, tamperEngineSha: true);
            var rBadSha = await WindowsEngineInstaller.InstallFromZipAsync(badShaZip, installRoot);
            Check(!rBadSha.Success && rBadSha.Error.Contains("SHA-256 mismatch"),
                "WindowsEngineInstaller rejects tampered SHA256SUMS.txt entry");

            string rogueZip = Path.Combine(zipDir, "rogue.zip");
            CreateSyntheticWin11BundleZip(rogueZip, addUnlistedRogueFile: true);
            var rRogue = await WindowsEngineInstaller.InstallFromZipAsync(rogueZip, installRoot);
            Check(!rRogue.Success && rRogue.Error.Contains("Unverified file"),
                "WindowsEngineInstaller rejects unlisted rogue files absent from SHA256SUMS.txt");

            string mixedUrZip = Path.Combine(zipDir, "mixedur.zip");
            CreateSyntheticWin11BundleZip(mixedUrZip, addMixedLegacyUr: true);
            var rMixedUr = await WindowsEngineInstaller.InstallFromZipAsync(mixedUrZip, installRoot);
            Check(!rMixedUr.Success && rMixedUr.Error.Contains("mixed or stale runtime DLLs"),
                "WindowsEngineInstaller fails closed on mixed legacy + 2026.3+ UR adapter DLLs");

            string zeroUmfZip = Path.Combine(zipDir, "zeroumf.zip");
            CreateSyntheticWin11BundleZip(zeroUmfZip, zeroByteUmf: true);
            var rZeroUmf = await WindowsEngineInstaller.InstallFromZipAsync(zeroUmfZip, installRoot);
            Check(!rZeroUmf.Success && rZeroUmf.Error.Contains("umf.dll"),
                "WindowsEngineInstaller fails closed on zero-byte broken umf.dll");

            string noTokZip = Path.Combine(zipDir, "notok.zip");
            CreateSyntheticWin11BundleZip(noTokZip, omitTokenizer: true);
            var rNoTok = await WindowsEngineInstaller.InstallFromZipAsync(noTokZip, installRoot);
            Check(!rNoTok.Success && rNoTok.Error.Contains("arcane_tokenizer.exe"),
                "WindowsEngineInstaller fails closed when arcane_tokenizer.exe is missing");

            string oldRelZip = Path.Combine(zipDir, "oldrel.zip");
            CreateSyntheticWin11BundleZip(oldRelZip, releaseTag: "arcane-v2.9-universal");
            var rOldRel = await WindowsEngineInstaller.InstallFromZipAsync(oldRelZip, installRoot);
            Check(!rOldRel.Success && rOldRel.Error.Contains("older than required minimum"),
                "WindowsEngineInstaller rejects releases older than RecommendedEngineRelease");

            // Verify existing working install was 100% untouched after all 8 failure modes!
            Check(File.Exists(markerPath) &&
                File.ReadAllText(markerPath) == "KEEP-ME-INTACT" &&
                File.ReadAllText(Path.Combine(expectedFinal, "bin", "arcane.exe")) == "MZ-ARCANE-V1-ORIGINAL" &&
                Directory.GetDirectories(installRoot, ".staging-*").Length == 0 &&
                Directory.GetDirectories(installRoot, ".backup-*").Length == 0,
                "All failed installs leave existing working Arcane engine install completely untouched with zero staging/backup debris");

            // Atomic upgrade replaces existing install cleanly
            string upgradeZip = Path.Combine(zipDir, "good-v2.zip");
            CreateSyntheticWin11BundleZip(upgradeZip, enginePayload: "MZ-ARCANE-V2-UPGRADED");
            var ok2 = await WindowsEngineInstaller.InstallFromZipAsync(upgradeZip, installRoot);
            Check(ok2.Success &&
                File.ReadAllText(Path.Combine(expectedFinal, "bin", "arcane.exe")) == "MZ-ARCANE-V2-UPGRADED" &&
                !File.Exists(markerPath) &&
                Directory.GetDirectories(installRoot, ".backup-*").Length == 0,
                "WindowsEngineInstaller atomically upgrades existing install and prunes backup directory");

            // HTTP download path: reject insecure remote http://, succeed on https:// & loopback http://, fail closed on HTTP 500
            var mockHttp = new ZipDownloadMockHandler { Payload = File.ReadAllBytes(upgradeZip), Status = HttpStatusCode.OK };
            var insecureUrl = await WindowsEngineInstaller.InstallFromUrlAsync("http://untrusted.example.com/arcane.zip", installRoot, handler: mockHttp);
            Check(!insecureUrl.Success && insecureUrl.Error.Contains("insecure non-HTTPS"),
                "WindowsEngineInstaller.InstallFromUrlAsync refuses non-loopback plaintext http:// URLs");

            double lastProgress = 0;
            var httpsOk = await WindowsEngineInstaller.InstallFromUrlAsync(
                "https://releases.arcane.local/arcane-v2.11-universal-bmg_g31-win64-x86_64.zip",
                installRoot,
                expectedZipSha256: WindowsEngineInstaller.ComputeFileSha256(upgradeZip),
                handler: mockHttp,
                progress: new SyncProgress<double>(p => lastProgress = p));
            Check(httpsOk.Success && lastProgress == 1.0 &&
                Directory.GetFiles(installRoot, ".download-*.zip").Length == 0,
                "WindowsEngineInstaller.InstallFromUrlAsync downloads, verifies, installs atomically over HTTPS, and cleans temp ZIP");

            mockHttp.Status = HttpStatusCode.InternalServerError;
            var http500 = await WindowsEngineInstaller.InstallFromUrlAsync(
                "http://127.0.0.1:18080/arcane.zip", installRoot, handler: mockHttp);
            Check(!http500.Success && http500.Error.Contains("HTTP 500") &&
                Directory.GetFiles(installRoot, ".download-*.zip").Length == 0,
                "WindowsEngineInstaller.InstallFromUrlAsync fails closed on HTTP 500 with zero leftover temp ZIPs");
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }

        // 3. CodingAgentConfigGenerator: Claude Code (/v1/messages), Codex CLI (/v1/responses), OpenCode, Cursor.
        var all = CodingAgentConfigGenerator.GenerateAll(8011, "qwen4-35b-a3b");
        Check(all.Length == 4, "CodingAgentConfigGenerator.GenerateAll emits all 4 coding agent configs");

        var claude = all.First(c => c.AgentId == CodingAgentConfigGenerator.ClaudeCode);
        var claudeJson = Json.Read(claude.ConfigFileContent);
        var claudeEnv = Json.Get(claudeJson, "env");
        Check(claude.EndpointPath == "/v1/messages" &&
            claude.BaseUrl == "http://127.0.0.1:8011" &&
            claude.EnvironmentVariables["ANTHROPIC_BASE_URL"] == "http://127.0.0.1:8011" &&
            claude.EnvironmentVariables["ANTHROPIC_AUTH_TOKEN"] == "arcane-local" &&
            claude.BashSnippet.Contains("export ANTHROPIC_BASE_URL=\"http://127.0.0.1:8011\"") &&
            claude.BashSnippet.Contains("claude --model qwen4-35b-a3b") &&
            claude.PowerShellSnippet.Contains("$env:ANTHROPIC_BASE_URL = \"http://127.0.0.1:8011\"") &&
            Json.Str(claudeEnv, "ANTHROPIC_MODEL") == "qwen4-35b-a3b",
            "CodingAgentConfigGenerator generates valid Claude Code (/v1/messages) bash, PowerShell, and JSON config");

        var codex = all.First(c => c.AgentId == CodingAgentConfigGenerator.CodexCli);
        Check(codex.EndpointPath == "/v1/responses" &&
            codex.BaseUrl == "http://127.0.0.1:8011/v1" &&
            codex.EnvironmentVariables["OPENAI_BASE_URL"] == "http://127.0.0.1:8011/v1" &&
            codex.BashSnippet.Contains("codex -m qwen4-35b-a3b") &&
            codex.PowerShellSnippet.Contains("$env:OPENAI_BASE_URL = \"http://127.0.0.1:8011/v1\"") &&
            codex.ConfigFileContent.Contains("wire_api = \"responses\"") &&
            codex.ConfigFileContent.Contains("base_url = \"http://127.0.0.1:8011/v1\"") &&
            codex.ConfigFileContent.Contains("env_key = \"OPENAI_API_KEY\""),
            "CodingAgentConfigGenerator generates valid Codex CLI (/v1/responses) config.toml and shell snippets");

        var opencode = all.First(c => c.AgentId == CodingAgentConfigGenerator.OpenCode);
        var ocJson = Json.Read(opencode.ConfigFileContent);
        var ocArcane = Json.Get(Json.Get(ocJson, "provider"), "arcane");
        var ocOpts = Json.Get(ocArcane, "options");
        Check(opencode.EndpointPath == "/v1/chat/completions" &&
            opencode.BaseUrl == "http://127.0.0.1:8011/v1" &&
            Json.Str(ocJson, "model") == "arcane/qwen4-35b-a3b" &&
            Json.Str(ocOpts, "baseURL") == "http://127.0.0.1:8011/v1" &&
            Json.Str(ocOpts, "apiKey") == "{env:OPENAI_API_KEY}",
            "CodingAgentConfigGenerator generates valid OpenCode opencode.json using {env:OPENAI_API_KEY}");

        var cursor = all.First(c => c.AgentId == CodingAgentConfigGenerator.Cursor);
        var curJson = Json.Read(cursor.ConfigFileContent);
        Check(cursor.EndpointPath == "/v1/chat/completions" &&
            cursor.BaseUrl == "http://127.0.0.1:8011/v1" &&
            Json.Str(curJson, "openaiBaseUrl") == "http://127.0.0.1:8011/v1" &&
            Json.Str(curJson, "model") == "qwen4-35b-a3b" &&
            Json.Str(curJson, "apiKeyPlaceholder") == "arcane-local",
            "CodingAgentConfigGenerator generates valid Cursor endpoint config with local placeholder key");

        // Zero hardcoded real secret prefixes anywhere across all 4 bundles
        string[] forbiddenSecretPrefixes = { "sk-proj-", "sk-ant-", "AIza", "ghp_", "gho_" };
        foreach (var cfg in all) {
            string combined = (cfg.BashSnippet ?? "") + "\n" + (cfg.PowerShellSnippet ?? "") + "\n" + (cfg.ConfigFileContent ?? "");
            Check(!forbiddenSecretPrefixes.Any(p => combined.IndexOf(p, StringComparison.Ordinal) >= 0),
                "CodingAgentConfigGenerator emits zero hardcoded real secret tokens for " + cfg.AgentId);
        }

        // IPv6 host bracket formatting
        var ipv6Codex = CodingAgentConfigGenerator.Generate("codex", 8001, "inkling-2-mini", "::1");
        Check(ipv6Codex.BaseUrl == "http://[::1]:8001/v1",
            "CodingAgentConfigGenerator formats IPv6 loopback hosts with brackets");

        // Fail-closed validation against injection / invalid ports / unknown agent
        bool badPort = false, badModel = false, badHost = false, badAgent = false;
        try { CodingAgentConfigGenerator.Generate("claude-code", 0, "qwen4-35b-a3b"); } catch (ArgumentOutOfRangeException) { badPort = true; }
        try { CodingAgentConfigGenerator.Generate("claude-code", 8001, "qwen4;rm -rf /"); } catch (ArgumentException) { badModel = true; }
        try { CodingAgentConfigGenerator.Generate("codex-cli", 8001, "qwen4-35b-a3b", "http://127.0.0.1"); } catch (ArgumentException) { badHost = true; }
        try { CodingAgentConfigGenerator.Generate("unknown-agent", 8001, "qwen4-35b-a3b"); } catch (ArgumentException) { badAgent = true; }
        Check(badPort && badModel && badHost && badAgent,
            "CodingAgentConfigGenerator fails closed on invalid port, shell-injected model ID, scheme-in-host, and unknown target");
    }
}
