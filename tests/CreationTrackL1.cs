using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

internal static partial class Smoke
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateSymbolicLinkW(string lpSymlinkFileName, string lpTargetFileName, uint dwFlags);

    static byte[] BuildTestGgufBytes(string arch, string generalName = null, int paddingBytes = 64, uint version = 3u)
    {
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true)) {
            void WriteStr(string s)
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                bw.Write((ulong)b.Length);
                bw.Write(b);
            }
            bw.Write(Encoding.ASCII.GetBytes("GGUF"));
            bw.Write(version);
            bw.Write(1UL); // tensor_count
            ulong kvCount = string.IsNullOrEmpty(generalName) ? 1UL : 2UL;
            bw.Write(kvCount);
            WriteStr("general.architecture");
            bw.Write(8u); // STRING
            WriteStr(arch);
            if (!string.IsNullOrEmpty(generalName)) {
                WriteStr("general.name");
                bw.Write(8u); // STRING
                WriteStr(generalName);
            }
            if (paddingBytes > 0)
                bw.Write(new byte[paddingBytes]);
            return ms.ToArray();
        }
    }

    static string ComputeSha256Hex(byte[] data)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
    }

    static bool CreateDirectoryJunction(string linkPath, string targetPath)
    {
        var psi = new ProcessStartInfo {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/c mklink /J \"" + linkPath + "\" \"" + targetPath + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (var proc = Process.Start(psi)) {
            if (proc == null) return false;
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
    }

    static void SafeDeleteJunctionOrDir(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try {
            if (Directory.Exists(path)) {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) {
                    Directory.Delete(path, false);
                    return;
                }
                foreach (string sub in Directory.GetDirectories(path))
                    SafeDeleteJunctionOrDir(sub);
                foreach (string f in Directory.GetFiles(path)) {
                    try { File.Delete(f); } catch { }
                }
                Directory.Delete(path, false);
            } else if (File.Exists(path)) {
                File.Delete(path);
            }
        } catch { }
    }

    static Task CheckTrackL1Backend()
    {
        // ===================================================================
        // 1. FitCheckerService: Dell T2 R9D system-managed pagefile auto-grow
        // ===================================================================
        Check(FitCheckerService.ParsePagingFilesSystemManaged(new[] { @"?:\pagefile.sys" }) == true &&
            FitCheckerService.ParsePagingFilesSystemManaged(new[] { @"C:\pagefile.sys 0 0" }) == true &&
            FitCheckerService.ParsePagingFilesSystemManaged(new[] { @"C:\pagefile.sys 16384 32768" }) == false &&
            FitCheckerService.ParsePagingFilesSystemManaged(Array.Empty<string>()) == false &&
            FitCheckerService.ParsePagingFilesSystemManaged(null) == null,
            "L1 FitChecker R9D: ParsePagingFilesSystemManaged classifies ?: and 0 0 as system-managed, fixed/empty as false, null as unknown");

        var fitSvc = new FitCheckerService();
        // Required commit for 20000 MiB VRAM = ceil(1.011*20000 + 1024 + 1000) = 22244 MiB > 18000 MiB commit limit.
        var autoGrowFit = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 20000,
            GpuVramMb = 32768,
            CommitLimitMb = 18000,
            CommitAvailMb = 16000,
            PhysTotalMb = 16384,
            PagefileSystemManaged = true
        });
        var fixedFit = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 20000,
            GpuVramMb = 32768,
            CommitLimitMb = 18000,
            CommitAvailMb = 16000,
            PhysTotalMb = 16384,
            PagefileSystemManaged = false
        });
        var unknownPfFit = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 20000,
            GpuVramMb = 32768,
            CommitLimitMb = 18000,
            CommitAvailMb = 16000,
            PhysTotalMb = 16384
        });
        var vramOomWithAutoGrow = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 36000,
            GpuVramMb = 32768,
            CommitLimitMb = 18000,
            CommitAvailMb = 16000,
            PhysTotalMb = 16384,
            PagefileSystemManaged = true
        });
        var injectedProbeFit = new FitCheckerService(pagefileSystemManagedProbe: () => true).EvaluateLocal(new FitCheckRequest {
            VramMb = 20000,
            GpuVramMb = 32768,
            CommitLimitMb = 18000,
            CommitAvailMb = 16000,
            PhysTotalMb = 16384
        });
        var parsedServerAutoGrow = fitSvc.ParseFitResponseJson(Json.Write(new {
            @object = "hardware_fit",
            fit = "warn",
            gpu_vram_mb = 32768,
            required_vram_mb = 20000,
            vmm_reserved_va_mb = 0,
            hpc_budget_mb = 1024,
            required_commit_mb = 22244,
            commit_limit_mb = 18000,
            commit_avail_mb = 16000,
            pagefile_system_managed = true,
            formula = FitCheckerService.DellT2CommitFormula,
            slots = 1,
            ctx = 4096,
            kv = "q8_0",
            warnings = new[] { "system-managed pagefile can auto-grow" },
            remediation = new string[0]
        }));

        Check(autoGrowFit.Fit == "warn" && autoGrowFit.Fits &&
            autoGrowFit.PagefileSystemManaged == true &&
            autoGrowFit.HasAdvisory("WDDM_COMMIT_PAGEFILE_AUTOGROW") &&
            !autoGrowFit.HasAdvisory("WDDM_COMMIT_EXCEEDS_LIMIT") &&
            autoGrowFit.Warnings.Any(w => w.IndexOf("auto-grow", StringComparison.OrdinalIgnoreCase) >= 0) &&
            autoGrowFit.Remediation.Any(r => r.IndexOf("auto-grow", StringComparison.OrdinalIgnoreCase) >= 0) &&
            fixedFit.Fit == "no_fit" && !fixedFit.Fits && fixedFit.HasAdvisory("WDDM_COMMIT_EXCEEDS_LIMIT") &&
            unknownPfFit.Fit == "no_fit" && !unknownPfFit.Fits && unknownPfFit.HasAdvisory("WDDM_COMMIT_EXCEEDS_LIMIT") &&
            vramOomWithAutoGrow.Fit == "no_fit" && !vramOomWithAutoGrow.Fits && vramOomWithAutoGrow.HasAdvisory("VRAM_NO_FIT") &&
            injectedProbeFit.Fit == "warn" && injectedProbeFit.HasAdvisory("WDDM_COMMIT_PAGEFILE_AUTOGROW") &&
            parsedServerAutoGrow.Fit == "warn" && parsedServerAutoGrow.PagefileSystemManaged == true &&
            parsedServerAutoGrow.HasAdvisory("WDDM_COMMIT_PAGEFILE_AUTOGROW") &&
            !parsedServerAutoGrow.HasAdvisory("WDDM_COMMIT_EXCEEDS_LIMIT"),
            "L1 FitChecker R9D: system-managed pagefile downgrades commit deficit to warn with auto-grow message while keeping fixed/null/VRAM-OOM as hard no_fit");

        // ===================================================================
        // 2. LocalModelCacheScanner: Ollama + LM Studio + HF Hub, GGUF magic,
        //    symlink/junction escape & loop guards, dedup & read-only plan
        // ===================================================================
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-l1-scan-" + Guid.NewGuid().ToString("N"));
        string outsideDir = Path.Combine(Path.GetTempPath(), "arcane-l1-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpRoot);
        Directory.CreateDirectory(outsideDir);
        try {
            string ollamaRoot = Path.Combine(tmpRoot, "ollama_home");
            string ollamaManifests = Path.Combine(ollamaRoot, "models", "manifests", "registry.ollama.ai", "library", "qwen3");
            string ollamaBlobs = Path.Combine(ollamaRoot, "models", "blobs");
            Directory.CreateDirectory(ollamaManifests);
            Directory.CreateDirectory(ollamaBlobs);

            string lmsRoot = Path.Combine(tmpRoot, "lmstudio", "models", "org", "qwen3");
            Directory.CreateDirectory(lmsRoot);

            string hfRoot = Path.Combine(tmpRoot, "hf_cache");
            string hfRepo = Path.Combine(hfRoot, "hub", "models--org--qwen3-gguf");
            string hfSnap = Path.Combine(hfRepo, "snapshots", "abc123");
            string hfBlobs = Path.Combine(hfRepo, "blobs");
            Directory.CreateDirectory(hfSnap);
            Directory.CreateDirectory(hfBlobs);

            string refDir = Path.Combine(tmpRoot, "never-created-refs");

            byte[] sharedModelBytes = BuildTestGgufBytes("qwen3", "Qwen3-Shared-Test", paddingBytes: 4096);
            string sharedSha = ComputeSha256Hex(sharedModelBytes);
            byte[] uniqueModelBytes = BuildTestGgufBytes("llama", "Unique-Llama-Test", paddingBytes: 2048);
            byte[] badMagicBytes = Encoding.ASCII.GetBytes("NOT_A_GGUF_FILE_PAYLOAD_0123456789");

            // Ollama copy #1 (nested under .ollama/models/manifests + blobs)
            string ollamaBlobPath = Path.Combine(ollamaBlobs, "sha256-" + sharedSha);
            File.WriteAllBytes(ollamaBlobPath, sharedModelBytes);
            File.WriteAllText(Path.Combine(ollamaManifests, "latest"), Json.Write(new {
                schemaVersion = 2,
                layers = new[] {
                    new {
                        mediaType = "application/vnd.ollama.image.model",
                        digest = "sha256:" + sharedSha,
                        size = sharedModelBytes.Length
                    }
                }
            }));

            // Ollama bad manifest (invalid traversal digest)
            File.WriteAllText(Path.Combine(ollamaManifests, "bad"), Json.Write(new {
                schemaVersion = 2,
                layers = new[] {
                    new {
                        mediaType = "application/vnd.ollama.image.model",
                        digest = "../../etc/passwd",
                        size = 10
                    }
                }
            }));

            // LM Studio copy #2 (separate physical copy -> reclaimable!) + invalid magic file + unique model
            string lmsModelPath = Path.Combine(lmsRoot, "qwen3-shared.gguf");
            File.WriteAllBytes(lmsModelPath, sharedModelBytes);
            File.WriteAllBytes(Path.Combine(lmsRoot, "unique-llama.gguf"), uniqueModelBytes);
            File.WriteAllBytes(Path.Combine(lmsRoot, "not-gguf.gguf"), badMagicBytes);

            // LM Studio hardlink copy #3 (same NTFS file ID -> NOT double-counted as reclaimable!)
            string lmsHardlinkPath = Path.Combine(lmsRoot, "qwen3-hardlinked.gguf");
            bool hardlinkCreated = CreateHardLinkW(lmsHardlinkPath, lmsModelPath, IntPtr.Zero);

            // HF Hub copy #4 (nested hub/models--*/snapshots/* -> inside root) + outside secret target
            string hfModelPath = Path.Combine(hfSnap, "qwen3-shared.gguf");
            File.WriteAllBytes(hfModelPath, sharedModelBytes);

            // Outside secret GGUF + reparse-point escape junction inside LM Studio cache
            byte[] secretBytes = BuildTestGgufBytes("gemma4", "Secret-Outside", paddingBytes: 512);
            File.WriteAllBytes(Path.Combine(outsideDir, "secret.gguf"), secretBytes);
            string escapeJunction = Path.Combine(lmsRoot, "escape-link");
            bool junctionCreated = CreateDirectoryJunction(escapeJunction, outsideDir);

            // Optional file symlink escape (succeeds on Developer Mode / admin; junction above always tests escape).
            string escapeFileLink = Path.Combine(lmsRoot, "escape-file.gguf");
            bool fileSymlinkCreated = CreateSymbolicLinkW(escapeFileLink, Path.Combine(outsideDir, "secret.gguf"), 2u /* ALLOW_UNPRIVILEGED_CREATE */);

            // Mutual junction loop inside LM Studio root: loopA -> loopB -> loopA (plus self-loop inside folder)
            string loopDir = Path.Combine(lmsRoot, "loop-target");
            Directory.CreateDirectory(loopDir);
            string loopJunction = Path.Combine(loopDir, "self-loop");
            bool loopCreated = CreateDirectoryJunction(loopJunction, loopDir);
            string loopA = Path.Combine(lmsRoot, "loop-a");
            string loopB = Path.Combine(lmsRoot, "loop-b");
            string loopPlaceholder = Path.Combine(lmsRoot, "loop-placeholder");
            Directory.CreateDirectory(loopPlaceholder);
            bool cycleCreated = CreateDirectoryJunction(loopA, loopPlaceholder) &&
                CreateDirectoryJunction(loopB, loopA);
            if (cycleCreated) {
                try {
                    Directory.Delete(loopPlaceholder, false);
                    cycleCreated = CreateDirectoryJunction(loopPlaceholder, loopB);
                } catch { cycleCreated = false; }
            }

            ILocalModelCacheScanner scanner = new LocalModelCacheScanner();
            var report = scanner.Scan(new LocalModelCacheScanOptions {
                Roots = new[] {
                    new LocalModelCacheRoot { Source = "ollama", Path = ollamaRoot },
                    new LocalModelCacheRoot { Source = "lmstudio", Path = Path.Combine(tmpRoot, "lmstudio") },
                    new LocalModelCacheRoot { Source = "huggingface", Path = hfRoot }
                },
                ReferenceDirectory = refDir,
                HashMode = "full"
            });

            string serializedReport = Json.Write(report.ToPublicJsonObject());
            int expectedSharedEntries = hardlinkCreated ? 4 : 3;
            int expectedTotalEntries = expectedSharedEntries + 1; // + unique-llama
            long expectedReclaimable = (long)sharedModelBytes.Length * 2L; // 3 distinct physical copies -> 2 copies reclaimable!

            Check(report.ReadOnly && !report.ModifiedFiles &&
                !Directory.Exists(refDir) &&
                serializedReport.Contains("\"read_only\":true") &&
                serializedReport.Contains("\"modified_files\":false") &&
                report.RootsScanned.Length == 3 &&
                report.RootsScanned.All(r => r.Status == "ok") &&
                report.Summary.TotalModelEntries == expectedTotalEntries &&
                report.Summary.UniqueModelCount == 2 &&
                report.Summary.TotalReclaimableBytesIfLinked == expectedReclaimable &&
                Math.Abs(report.TotalReclaimableGiBIfLinked - Math.Round(expectedReclaimable / 1073741824.0, 9)) < 1e-9 &&
                report.DuplicateGroups.Length == 1 &&
                report.DuplicateGroups[0].DistinctPhysicalCopies == 3 &&
                report.DuplicateGroups[0].CopyCount == expectedSharedEntries &&
                report.ReferencePlan.Length == expectedTotalEntries &&
                report.ReferencePlan.All(p => p.Action == "read_only_plan") &&
                report.Models.Any(m => m.Source == "ollama" && m.DigestVerified == true) &&
                report.Models.Any(m => m.Source == "huggingface" && m.DisplayName == "Qwen3-Shared-Test") &&
                report.Models.Any(m => m.Source == "lmstudio" && m.DisplayName == "Unique-Llama-Test") &&
                !report.Models.Any(m => m.DisplayName == "Secret-Outside") &&
                report.Rejected.Any(r => r.ReasonCode == "INVALID_GGUF_MAGIC") &&
                report.Rejected.Any(r => r.ReasonCode == "INVALID_DIGEST") &&
                (!junctionCreated || report.Rejected.Any(r => r.ReasonCode == "SYMLINK_ESCAPE")) &&
                (!fileSymlinkCreated || report.Rejected.Any(r => r.ReasonCode == "SYMLINK_ESCAPE" && r.Path.EndsWith("escape-file.gguf", StringComparison.OrdinalIgnoreCase))) &&
                (!cycleCreated || report.Rejected.Any(r => r.ReasonCode == "SYMLINK_LOOP")) &&
                (!loopCreated || !report.Models.Any(m => m.EntryPath.IndexOf("self-loop", StringComparison.OrdinalIgnoreCase) >= 0)),
                "L1 LocalModelCacheScanner: scans Ollama/LM Studio/HF read-only, validates GGUF magic & digests, rejects escapes/loops, deduplicates by size+SHA256+FileId without double-counting hardlinks");
        } finally {
            SafeDeleteJunctionOrDir(tmpRoot);
            SafeDeleteJunctionOrDir(outsideDir);
        }

        // ===================================================================
        // 3. DoctorProbeService: B65 Super disambiguation & OpenVINO #194267
        // ===================================================================
        var b70Id = DoctorProbeService.IdentifyBattlemageSku("0x8086", "0xe223", xeCoreCount: 32);
        var b65Stock = DoctorProbeService.IdentifyBattlemageSku("0x8086", "0xe222", xeCoreCount: 20, maxBoostMhz: 2400, powerLimitDefaultW: 190);
        var b65SuperClock = DoctorProbeService.IdentifyBattlemageSku("0x8086", "0xe222", xeCoreCount: 20, maxBoostMhz: 2700, powerLimitDefaultW: 240, sustainedClockMhz: 2400, cardCount: 2);
        var b65NoXe = DoctorProbeService.IdentifyBattlemageSku("0x8086", "0xe222", xeCoreCount: null);
        var b65Candidate = DoctorProbeService.IdentifyBattlemageSku("0x8086", "0xe220", xeCoreCount: 20);
        var b65SuperSsid = DoctorProbeService.IdentifyBattlemageSku("0x8086", "0xe222", xeCoreCount: 20, subsystemId: "1234:5678", knownB65SuperSsids: new[] { "1234-5678" });

        Check(b70Id.SkuKey == "bmg_g31_b70" && b70Id.PciIdVerified && b70Id.EstimateSource == "measured" &&
            b65Stock.SkuKey == "bmg_g31_b65" && b65Stock.PciIdVerified && b65Stock.EstimateSource == "heuristic" &&
            b65SuperClock.SkuKey == "bmg_g31_b65_super" && !b65SuperClock.PciIdVerified && b65SuperClock.EstimateSource == "heuristic" &&
            b65SuperClock.FindingCodes.Contains("B65_SUPER_PCI_ID_UNVERIFIED") &&
            b65SuperClock.FindingCodes.Contains("SKU_DISAMBIGUATED_BY_POWER_CLOCK") &&
            b65SuperClock.FindingCodes.Contains("B65_SUPER_CLOCK_THROTTLE") &&
            b65NoXe.SkuKey == "bmg_g31_b65_unverified" && !b65NoXe.PciIdVerified && b65NoXe.FindingCodes.Contains("XE_CORE_COUNT_UNAVAILABLE") &&
            b65Candidate.SkuKey == "bmg_g31_b65_unverified" && b65Candidate.FindingCodes.Contains("UNKNOWN_G31_CANDIDATE_ID") &&
            b65SuperSsid.SkuKey == "bmg_g31_b65_super" && !b65SuperSsid.PciIdVerified && b65SuperSsid.DisambiguatedBy.Contains("subsystem_id_allowlist"),
            "L1 DoctorProbe B65 Super: keeps 0xe223 B70 verified/measured and disambiguates colliding 0xe222/0xe220 B65 vs B65 Super honestly (PCI ID unverified)");

        string ovRoot = Path.Combine(Path.GetTempPath(), "arcane-l1-ov-" + Guid.NewGuid().ToString("N"));
        string ovBin = Path.Combine(ovRoot, "openvino_2026.5", "runtime", "bin");
        Directory.CreateDirectory(ovBin);
        string ovZePath = Path.Combine(ovBin, "ze_loader.dll");
        File.WriteAllBytes(ovZePath, new byte[] { 0x4D, 0x5A });
        try {
            var docSvc = new DoctorProbeService();
            var ovWarnChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true,
                HasZeLoaderProbe = true,
                ZeLoaderSystem32 = new DoctorDllInfo { Path = @"C:\Windows\System32\ze_loader.dll", Exists = true, Version = "1.37.0.0", Exports = DoctorProbeService.RequiredL0Exports },
                Environ = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["PATH"] = ovBin },
                Gpus = new[] {
                    new DoctorGpuSummary { Index = 0, Vendor = "0x8086", Device = "0xe222", Name = "Intel Arc Pro B65", XeCoreCount = 20, MaxBoostMhz = 2700, PowerLimitDefaultW = 260, SustainedClockMhz = 2400 },
                    new DoctorGpuSummary { Index = 1, Vendor = "0x8086", Device = "0xe222", Name = "Intel Arc Pro B65", XeCoreCount = 20, MaxBoostMhz = 2700, PowerLimitDefaultW = 260, SustainedClockMhz = 2400 }
                }
            }).ToDictionary(c => c.Id, StringComparer.Ordinal);

            var ovFailChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true,
                HasZeLoaderProbe = true,
                ZeLoaderSystem32 = new DoctorDllInfo { Path = @"C:\Windows\System32\ze_loader.dll", Exists = true, Version = "1.32.0.0", Exports = DoctorProbeService.RequiredL0Exports },
                Environ = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    ["PATH"] = ovBin,
                    ["ZE_ENABLE_TRACING_LAYER"] = "1"
                }
            }).ToDictionary(c => c.Id, StringComparer.Ordinal);

            var ovCleanChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true,
                HasZeLoaderProbe = true,
                ZeLoaderSystem32 = new DoctorDllInfo { Path = @"C:\Windows\System32\ze_loader.dll", Exists = true, Version = "1.37.0.0", Exports = DoctorProbeService.RequiredL0Exports },
                Environ = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["PATH"] = @"C:\Windows\System32" },
                Gpus = new[] { new DoctorGpuSummary { Index = 0, Vendor = "0x8086", Device = "0xe223", IsB70 = true, Name = "Intel Arc Pro B70" } }
            }).ToDictionary(c => c.Id, StringComparer.Ordinal);

            Check(ovWarnChecks["ze_loader_conflict"].Status == "warn" &&
                Equals(ovWarnChecks["ze_loader_conflict"].Details["openvino_conflict_194267"], true) &&
                ovWarnChecks["ze_loader_conflict"].Summary.Contains("#194267") &&
                ovWarnChecks["b65_super_disambiguation"].Status == "warn" &&
                ovFailChecks["ze_loader_conflict"].Status == "fail" &&
                Equals(ovFailChecks["ze_loader_conflict"].Details["tracing_layer_enabled"], true) &&
                Equals(ovFailChecks["ze_loader_conflict"].Details["stale_lte_1_32"], true) &&
                ovCleanChecks["ze_loader_conflict"].Status == "pass" &&
                Equals(ovCleanChecks["ze_loader_conflict"].Details["openvino_conflict_194267"], false) &&
                ovCleanChecks["b65_super_disambiguation"].Status == "pass",
                "L1 DoctorProbe OpenVINO #194267 + B65 check: warns on OpenVINO PATH collision, fails when ZE_ENABLE_TRACING_LAYER=1, passes clean System32 1.37.0 + B70");
        } finally {
            SafeDeleteJunctionOrDir(ovRoot);
        }

        return Task.CompletedTask;
    }
}
