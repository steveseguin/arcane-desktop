using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW9Backend()
    {
        CheckTrackW9U2TelemetrySseAndOversight();
        CheckTrackW9U5FitCardCommitGpuAndStorage();
        CheckTrackW9U6LanPinAndPauseGovernor();
        CheckTrackW9M11RegistryCollisionsAndPolicy();
        CheckTrackW9M11CohereTyposWavAndConformance();
        CheckTrackW9WorkbenchFacadeAndDispose();
    }

    static bool W9Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static TEx W9Catch<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return null;
        } catch (TEx ex) {
            return ex;
        }
    }

    static string W9HashOf(M11Registry reg, string repoId, string rfilename)
    {
        M11RepoEntry entry = reg.FindRepo(repoId);
        return entry.Files.First(f => f.Rfilename == rfilename).Sha256;
    }

    // =========================================================================
    // Part 1A — U2 Real JSON >= 1 Hz SSE & Engine /ui Oversight Snapshot
    // =========================================================================

    static void CheckTrackW9U2TelemetrySseAndOversight()
    {
        double now = 100.0;
        var emitter = new U2ProgressSseEmitter(
            requestId: "req_w9_sse",
            intervalS: 0.5,
            qualityMode: "Lossless",
            clockS: () => now,
            wallMs: () => 1798863687000L + (long)((now - 100.0) * 1000.0));

        var sb = new StringBuilder();
        string f0 = emitter.EmitIfDue("prefill", promptTokensProcessed: 512, promptTokensTotal: 4096, activeModel: "Qwen3.8-27B");
        Check(f0 != null && f0.Contains("event: progress") && f0.Contains("\"return_progress\":true"), "W9 U2: first SSE progress frame emits immediately");
        sb.Append(f0);

        now = 100.2;
        Check(emitter.EmitIfDue("prefill", 1024, 4096) == null, "W9 U2: emitter throttles before 0.5s interval elapses");

        bool allStepFrames = true;
        for (int i = 1; i <= 6; i++) {
            now = 100.0 + i * 0.5;
            string fi = emitter.EmitIfDue(
                phase: i >= 3 ? "decode" : "prefill",
                promptTokensProcessed: Math.Min(4096, (i + 1) * 1024),
                promptTokensTotal: 4096,
                generatedTokens: Math.Max(0, (i - 2) * 20),
                decodeTokS: i >= 3 ? (object)44.0 : null,
                ttftMs: i >= 3 ? (object)118.5 : null,
                kvHitPct: 55.0,
                contextFullnessPct: 21.5,
                activeModel: "Qwen3.8-27B");
            if (fi == null) allStepFrames = false;
            sb.Append(fi);
        }
        sb.Append("data: [DONE]\n\n");
        Check(allStepFrames && emitter.Seq == 7, "W9 U2: 2 Hz emission across 3.0s yields 7 sequential frames");

        U2ProgressStreamReport rep = U2TelemetrySse.ValidateProgressStream(sb.ToString(), minHz: 1.0);
        Check(rep.Ok && rep.EventCount == 7 && rep.EffectiveHz >= 2.0 && rep.MaxGapMs <= 500 && rep.DoneMarkerSeen,
            "W9 U2: ValidateProgressStream accepts real >=2 Hz JSON stream with [DONE]");

        // Codex timer-trap guard: reject ': ping'-only streams
        var pingOnly = new StringBuilder();
        for (int i = 0; i < 10; i++) pingOnly.Append(U2TelemetrySse.FormatSseComment("ping"));
        var pingErr = W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateProgressStream(pingOnly.ToString(), 1.0, 5.0));
        Check(pingErr != null && pingErr.Code == "SSE_COMMENT_ONLY_KEEPALIVE", "W9 U2: rejects ': ping'-only SSE stream");

        var emptyErr = W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateProgressStream("", 1.0));
        Check(emptyErr != null && emptyErr.Code == "SSE_NO_PROGRESS_EVENTS", "W9 U2: rejects empty SSE stream");

        // ': ping' cannot mask large silence gap
        now = 0.0;
        var gapEmitter = new U2ProgressSseEmitter("req_gap", 0.5, "Balanced", () => now, () => 1798863687000L + (long)(now * 1000.0));
        string g0 = gapEmitter.ForceEmit("prefill");
        string pings = string.Concat(Enumerable.Repeat(U2TelemetrySse.FormatSseComment("ping"), 4));
        now = 2.5;
        string g1 = gapEmitter.ForceEmit("decode", decodeTokS: 30.0);
        var gapErr = W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateProgressStream(g0 + pings + g1, 1.0));
        Check(gapErr != null && gapErr.Code == "SSE_GAP_TOO_LARGE", "W9 U2: rejects ': ping' masking 2.5s progress gap");

        // Low overall rate rejected
        var rateErr = W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateProgressStream(g0, 1.0, totalDurationS: 5.0));
        Check(rateErr != null && rateErr.Code == "SSE_RATE_TOO_LOW", "W9 U2: rejects stream rate below minHz");

        // Emitter parameter guards
        Check(W9Catch<TelemetryErrorException>(() => new U2ProgressSseEmitter("r", 1.5))?.Code == "INVALID_INTERVAL", "W9 U2: rejects interval > 1.0s");
        Check(W9Catch<TelemetryErrorException>(() => new U2ProgressSseEmitter("r", 0.0))?.Code == "INVALID_INTERVAL", "W9 U2: rejects interval <= 0");
        Check(W9Catch<TelemetryErrorException>(() => new U2ProgressSseEmitter("r", double.NaN))?.Code == "INVALID_INTERVAL", "W9 U2: rejects NaN interval");
        Check(W9Catch<TelemetryErrorException>(() => new U2ProgressSseEmitter("r\nbad", 0.5))?.Code == "INVALID_REQUEST_ID", "W9 U2: rejects multiline request_id");
        Check(W9Catch<TelemetryErrorException>(() => new U2ProgressSseEmitter("r", 0.5, "Turbo"))?.Code == "INVALID_QUALITY_PILL", "W9 U2: rejects unknown quality_mode");
        Check(W9Catch<TelemetryErrorException>(() => gapEmitter.ForceEmit("bogus"))?.Code == "INVALID_PHASE", "W9 U2: rejects unknown phase");
        Check(W9Catch<TelemetryErrorException>(() => gapEmitter.ForceEmit("prefill", -1))?.Code == "INVALID_COUNTER", "W9 U2: rejects negative token counter");

        // CRLF / NUL injection guards
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.FormatSseProgressFrame(new Dictionary<string, object>(), "progress\ndata: evil"))?.Code == "SSE_CRLF_INJECTION",
            "W9 U2: blocks CRLF injection in SSE event name");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.FormatSseProgressFrame(new Dictionary<string, object>(), "progress", "1\r\n2"))?.Code == "SSE_CRLF_INJECTION",
            "W9 U2: blocks CRLF injection in SSE event id");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.FormatSseComment("ok\0bad"))?.Code == "SSE_CRLF_INJECTION",
            "W9 U2: blocks NUL injection in SSE comment");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.FormatSseProgressFrame(new Dictionary<string, object>(), ""))?.Code == "SSE_INVALID_EVENT",
            "W9 U2: blocks empty SSE event name");

        // Real JSON validation errors
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ParseSseStream("data: not-json\n\n"))?.Code == "SSE_INVALID_JSON", "W9 U2: rejects non-JSON SSE data");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ParseSseStream("data: [1,2,3]\n\n"))?.Code == "SSE_INVALID_PAYLOAD", "W9 U2: rejects non-object JSON SSE data");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateProgressStream("event: progress\ndata: {\"schema\":\"arcane.progress.v1\",\"type\":\"progress\"}\n\n"))?.Code == "SSE_MISSING_FIELDS",
            "W9 U2: rejects progress event missing required fields");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ParseSseStream("event: progress\ndata: {\"schema\":\"arcane.progress.v1\",\"type\":\"progress\",\"transcript\":\"nope\"}\n\n"))?.Code == "UI_BOUNDARY_CHAT_CREEP",
            "W9 U2: rejects chat transcript creep inside SSE payload");

        // Parse real llama.cpp/Arcane prompt_progress JSON event
        string ppSse = "data: {\"choices\":[{\"delta\":{}}],\"prompt_progress\":{\"total\":1024,\"cache\":256,\"processed\":512,\"time_ms\":250.0}}\n\ndata: [DONE]\n\n";
        U2ParsedSseStream ppParsed = U2TelemetrySse.ParseSseStream(ppSse);
        Check(ppParsed.PromptProgressEvents.Count == 1 &&
            ppParsed.PromptProgressEvents[0].Total == 1024 &&
            ppParsed.PromptProgressEvents[0].Cache == 256 &&
            ppParsed.PromptProgressEvents[0].Processed == 512 &&
            ppParsed.DoneMarkerSeen,
            "W9 U2: ParseSseStream decodes real prompt_progress JSON events");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ParseSseStream("data: {\"prompt_progress\":{\"total\":-5,\"cache\":0,\"processed\":0,\"time_ms\":1}}\n\n"))?.Code == "SSE_INVALID_PROMPT_PROGRESS",
            "W9 U2: ParseSseStream rejects malformed negative prompt_progress");

        // Oversight snapshot: strict N/A when unmeasured
        Dictionary<string, object> snap = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest {
            ActiveModel = "Ajax-9B",
            Lora = "ajax-adapter-f32.gguf",
            QualityPill = "Balanced",
            KvDtype = "q8_0",
            Sampling = "T>0",
            Gpus = new[] {
                new U2OversightGpuInput { Index = 0, Name = "Arc Pro B70", Vendor = "intel", Arch = "bmg_g31", IsDisplay = false }
            }
        });
        var tp = (Dictionary<string, object>)snap["throughput"];
        var gpu0 = (Dictionary<string, object>)((List<object>)snap["gpus"])[0];
        Check(Equals(snap["console_role"], "oversight_management_config") && Equals(snap["zero_cdn"], true), "W9 U2: oversight sets strict console_role and zero_cdn");
        Check(Equals(tp["tok_s"], "N/A") && Equals(tp["words_per_sec_approx"], "N/A") && Equals(tp["ttft_ms"], "N/A") && Equals(tp["kv_hit_pct"], "N/A"),
            "W9 U2: oversight keeps unmeasured throughput strictly 'N/A'");
        Check(Equals(snap["fault_delta"], "N/A") && Equals(snap["fault_status"], "N/A"), "W9 U2: oversight keeps unmeasured fault_delta/status strictly 'N/A'");
        Check(Equals(gpu0["vram_used_mib"], "N/A") && Equals(gpu0["util_pct"], "N/A"), "W9 U2: oversight keeps unmeasured GPU fields strictly 'N/A'");

        // Measured snapshot + fault_delta consistency
        var okSnap = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest {
            ActiveModel = "Qwen3.8-27B", QualityPill = "Lossless", KvDtype = "fp16",
            TokS = 40.0, TtftMs = 112.4, KvHitPct = 62.5, ContextUsedTokens = 16384, ContextMaxTokens = 65536, FaultDelta = 0
        });
        Check(Equals(okSnap["fault_status"], "OK") && Equals(((Dictionary<string, object>)okSnap["throughput"])["words_per_sec_approx"], 30.0) &&
            Equals(((Dictionary<string, object>)okSnap["throughput"])["context_fullness_pct"], 25.0),
            "W9 U2: measured snapshot computes words/sec approx, context fullness, and fault_status=OK");
        var faultSnap = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest {
            ActiveModel = "Qwen3.8-27B", QualityPill = "Lossless", KvDtype = "bf16", FaultDelta = 2
        });
        Check(Equals(faultSnap["fault_status"], "FAULT"), "W9 U2: fault_delta > 0 sets fault_status='FAULT'");
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest { FaultDelta = -1 }))?.Code == "INVALID_FAULT_DELTA",
            "W9 U2: negative fault_delta rejected");

        var mismatch = new Dictionary<string, object>(okSnap, StringComparer.Ordinal);
        mismatch["fault_status"] = "N/A";
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateOversightSnapshot(mismatch))?.Code == "FAULT_MISMATCH",
            "W9 U2: mismatched fault_delta=0 / fault_status='N/A' rejected");

        // Anti mode-mix: Lossless + lossy KV dtypes rejected
        foreach (string lossyKv in new[] { "q8_0", "k8v4", "int4", "q4_0", "fp4" }) {
            var mmErr = W9Catch<TelemetryErrorException>(() => U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest {
                ActiveModel = "MiniCPM-o 5.5", QualityPill = "Lossless", KvDtype = lossyKv
            }));
            Check(mmErr != null && mmErr.Code == "QUALITY_MODE_MISMATCH", "W9 U2: Lossless + " + lossyKv + " rejected");
        }

        // Chat UI creep rejected across forbidden keys
        foreach (string fk in new[] { "messages", "chat_history", "transcript", "conversation", "prompt_text", "assistant_reply", "composer" }) {
            var creep = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest { ActiveModel = "M", FaultDelta = 0 });
            ((Dictionary<string, object>)creep["p2p"])[fk] = "leak";
            Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateOversightSnapshot(creep))?.Code == "UI_BOUNDARY_CHAT_CREEP",
                "W9 U2: UI boundary rejects chat creep key '" + fk + "'");
        }

        // Drawer open / out-of-range / CDN flag guards
        var openDrawer = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest { ActiveModel = "M", FaultDelta = 0 });
        ((Dictionary<string, object>)openDrawer["smoke_test_drawer"])["collapsed_by_default"] = false;
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateOversightSnapshot(openDrawer))?.Code == "UI_BOUNDARY_DRAWER_OPEN",
            "W9 U2: rejects open smoke_test_drawer");
        var badDrawerTok = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest { ActiveModel = "M", FaultDelta = 0 });
        ((Dictionary<string, object>)badDrawerTok["smoke_test_drawer"])["max_tokens"] = 512;
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateOversightSnapshot(badDrawerTok))?.Code == "UI_BOUNDARY_DRAWER_SCOPE",
            "W9 U2: rejects smoke_test_drawer max_tokens > 256");
        var badCdn = new Dictionary<string, object>(okSnap, StringComparer.Ordinal);
        badCdn["zero_cdn"] = false;
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateOversightSnapshot(badCdn))?.Code == "CDN_NOT_DISABLED",
            "W9 U2: rejects zero_cdn=false");

        // Secret redaction preserves token counters and pswd=true
        var secretDoc = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["api_key"] = "sk-supersecret1234567890",
            ["auth_token"] = "tok_abc123",
            ["room_secret"] = "0123456789abcdef0123456789abcdef",
            ["pairing_pin"] = "654321",
            ["generated_tokens"] = 256,
            ["context_used_tokens"] = 4096,
            ["context_max_tokens"] = 65536,
            ["note"] = "Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig hf_AbCdEfGhIjKlMnOpQrStUv " +
                "https://arcane.local/pair?room=myroom&pswd=true&token=leakme123 " +
                "https://user:pass@arcane.local/x?password=pwsecret " +
                "/pair?room=r2&pswd=actualsecretvalue"
        };
        var red = (Dictionary<string, object>)U2TelemetrySse.RedactSecrets(secretDoc);
        string note = (string)red["note"];
        Check(Equals(red["api_key"], "[REDACTED]") && Equals(red["auth_token"], "[REDACTED]") &&
            Equals(red["room_secret"], "[REDACTED]") && Equals(red["pairing_pin"], "[REDACTED]"),
            "W9 U2: sensitive dict keys redacted");
        Check(Equals(red["generated_tokens"], 256) && Equals(red["context_used_tokens"], 4096) && Equals(red["context_max_tokens"], 65536),
            "W9 U2: benign token counters preserved during redaction");
        Check(!note.Contains("eyJhbGciOi") && !note.Contains("hf_AbCdEf") && !note.Contains("leakme123") &&
            !note.Contains("pwsecret") && !note.Contains("actualsecretvalue") && !note.Contains("user:pass") &&
            note.Contains("pswd=true"),
            "W9 U2: note redacts bearer/hf_/URL/query/pswd secrets while preserving pswd=true");

        // External CDN check
        Check(U2TelemetrySse.CheckNoExternalCdn("<a href=\"http://127.0.0.1:8080/health\">ok</a>").Count == 0, "W9 U2: allows loopback HTTP /ui URL");
        Check(U2TelemetrySse.CheckNoExternalCdn("<script src=\"https://cdn.example.com/a.js\"></script>").Count > 0, "W9 U2: flags external https CDN script");
        Check(U2TelemetrySse.CheckNoExternalCdn("<link href=\"//unpkg.com/pkg\">").Count > 0, "W9 U2: flags protocol-relative unpkg");
        Check(U2TelemetrySse.CheckNoExternalCdn("@import url('http://evil.example/x.css');").Count > 0, "W9 U2: flags CSS @import external");

        // Pure ASCII JSON encoding
        string unicodeModel = "Arc Pro B70 \u2014 \u65e5\u672c\u8a9e caf\u00e9 \u00d7 \u2605";
        string asciiJson = W9Compat.DumpsAsciiJson(new Dictionary<string, object> { ["m"] = unicodeModel });
        Check(W9Compat.IsAllAscii(asciiJson) && asciiJson.Contains("\\u65e5"), "W9 U2: DumpsAsciiJson emits strictly ASCII JSON");
        Check(W9Throws<ArgumentException>(() => W9Compat.DumpsAsciiJson(double.NaN)), "W9 U2: DumpsAsciiJson rejects NaN");
    }

    // =========================================================================
    // Part 1B — U5 Fit-Card Badges, Exact Integer Win11 Commit, GPU Picker & Safe Trash
    // =========================================================================

    static void CheckTrackW9U5FitCardCommitGpuAndStorage()
    {
        // Exact integer Win11 commit formula (zero float ceil drift!)
        Check(U5FitAndStorage.PredictWin11CommitMiB(1000, 0, 0) == 2011L, "W9 U5: PredictWin11CommitMiB(1000,0,0) == 2011 exact");
        Check(U5FitAndStorage.PredictWin11CommitMiB(10770, 2048, 0) == 13959L, "W9 U5: PredictWin11CommitMiB(10770,2048,0) == 13959 exact");
        Check(U5FitAndStorage.PredictWin11CommitMiB(16000, 4096, 512) == 21830L, "W9 U5: PredictWin11CommitMiB(16000,4096,512) == 21830 exact");
        Check(U5FitAndStorage.PredictWin11CommitMiB(0, 0, 0) == 1000L, "W9 U5: PredictWin11CommitMiB(0,0,0) == 1000 exact");
        Check(W9Catch<FitStorageErrorException>(() => U5FitAndStorage.PredictWin11CommitMiB(-1))?.Code == "INVALID_INT", "W9 U5: rejects negative commit input");

        // HostPinBudget scaling (safe on 16 GiB CI rigs)
        Check(U5FitAndStorage.HostPinBudgetMiB(16384) == 3072L, "W9 U5: 16 GiB HostPinBudget == 3072 MiB");
        Check(U5FitAndStorage.HostPinBudgetMiB(24576) == 4096L, "W9 U5: 24 GiB HostPinBudget == 4096 MiB");
        Check(U5FitAndStorage.HostPinBudgetMiB(32768) == 8192L, "W9 U5: 32 GiB HostPinBudget == 8192 MiB");

        // All 6 Fit-Card tiers & badges (synthetic hardware values, never probes live RAM > 16 GiB)
        var cases = new[] {
            Tuple.Create("full_vram", "green", new U5FitCardRequest {
                UsableVramMiB = 30000, RamTotalMiB = 16384, OsName = "linux",
                WeightsDenseMiB = 16000, KvAtCtxMiB = 4096, PleHostMappedMiB = 1500, MmprojMiB = 1400, Vision = false, EstimatedTokS = 40.0
            }),
            Tuple.Create("full_vram_ctx_capped", "amber", new U5FitCardRequest {
                Model = "qwen3.5-9b", Kv = "q8_0", QualityMode = "lossless",
                UsableVramMiB = 11718, RamTotalMiB = 15872, OsName = "windows",
                WeightsDenseMiB = 9346, KvAtCtxMiB = 4096, KvAtCappedCtxMiB = 1024,
                VmmReservedVaMiB = 2048, Win11PagefileStepMiB = 2086, EstimatedTokS = 40.0
            }),
            Tuple.Create("p2p_pool", "cyan", new U5FitCardRequest {
                UsableVramMiB = 11718, RamTotalMiB = 16384, OsName = "linux",
                WeightsDenseMiB = 16000, KvAtCtxMiB = 2048, P2pPoolAvailableVramMiB = 24000, EstimatedTokS = 40.0
            }),
            Tuple.Create("ram_stream", "orange", new U5FitCardRequest {
                UsableVramMiB = 11718, RamTotalMiB = 32768, OsName = "linux",
                WeightsDenseMiB = 6000, WeightsExpertsMiB = 16000, KvAtCtxMiB = 4096, KvAtCappedCtxMiB = 1024, EstimatedTokS = 40.0
            }),
            Tuple.Create("nvme_3tier", "orange", new U5FitCardRequest {
                UsableVramMiB = 11718, RamTotalMiB = 16384, OsName = "linux",
                WeightsDenseMiB = 6000, WeightsExpertsMiB = 40000, KvAtCtxMiB = 4096, KvAtCappedCtxMiB = 1024,
                DiskRequiredMiB = 50000, DiskFreeMiB = 200000, EstimatedTokS = 40.0
            }),
            Tuple.Create("no_fit", "red", new U5FitCardRequest {
                UsableVramMiB = 11718, RamTotalMiB = 15872, OsName = "windows",
                WeightsDenseMiB = 18000, WeightsExpertsMiB = 204500, KvAtCtxMiB = 1024,
                DiskRequiredMiB = 240000, DiskFreeMiB = 120000, EstimatedTokS = 40.0
            })
        };

        foreach (var tc in cases) {
            U5FitCardBundle bundle = U5FitAndStorage.BuildFitCard(tc.Item3);
            string tier = (string)bundle.FitV1["fit_tier"];
            string badge = (string)bundle.FitV1["badge"];
            Check(tier == tc.Item1 && badge == tc.Item2 && Equals(bundle.UiCard["badge"], tc.Item2),
                "W9 U5: FitCard tier '" + tc.Item1 + "' -> badge '" + tc.Item2 + "'");

            var mem = (Dictionary<string, object>)bundle.FitV1["memory_mib"];
            long sum = Convert.ToInt64(mem["weights_dense_mib"]) + Convert.ToInt64(mem["weights_experts_mib"]) +
                Convert.ToInt64(mem["ple_vram_mib"]) + Convert.ToInt64(mem["kv_at_ctx_mib"]) +
                Convert.ToInt64(mem["drafter_mib"]) + Convert.ToInt64(mem["mmproj_mib"]) +
                Convert.ToInt64(mem["scratch_and_slice_mib"]);
            Check(Convert.ToInt64(mem["total_vram_mib"]) == sum, "W9 U5: VRAM component sum exact for " + tc.Item1);

            if (tc.Item1 == "full_vram") {
                var warns = ((List<object>)bundle.FitV1["warnings"]).Cast<Dictionary<string, object>>().Select(w => (string)w["code"]).ToList();
                Check(Convert.ToInt64(mem["ple_vram_mib"]) == 0L && Convert.ToInt64(bundle.UiCard["ple_host_mapped_mib"]) == 1500L && warns.Contains("LAZY_MMPROJ_SAVINGS"),
                    "W9 U5: host-mapped PLE excluded from VRAM and lazy mmproj saving warned");
            }
            if (tc.Item1 == "full_vram_ctx_capped") {
                var warns = ((List<object>)bundle.FitV1["warnings"]).Cast<Dictionary<string, object>>().Select(w => (string)w["code"]).ToList();
                Check(warns.Contains("QWEN35_9B_BALANCED_MODE_WARNING") && warns.Contains("WIN11_PAGEFILE_WARNING") &&
                    Equals(bundle.FitV1["win11_pagefile_warning"], true) &&
                    Convert.ToInt64(mem["wddm_predicted_commit_mib"]) == 13959L,
                    "W9 U5: qwen3.5-9b amber card emits exact 13959 MiB commit, balanced promotion, and pagefile warning");
            }
            if (tc.Item1 == "no_fit") {
                Check(bundle.FitV1["speed_estimate"] == null && Equals(bundle.UiCard["human_speed"], "N/A"),
                    "W9 U5: no_fit clears speed_estimate and sets human_speed='N/A'");
            }
        }

        // Qwen3.8-27B GDN mixed-prec warning + ValidateFitV1 rejection checks
        var q38 = U5FitAndStorage.BuildFitCard(new U5FitCardRequest {
            Model = "qwen3.8-27b", Quant = "Q4_K_M", UsableVramMiB = 30720, RamTotalMiB = 16384, OsName = "linux", WeightsDenseMiB = 16000
        });
        Check(((List<object>)q38.FitV1["warnings"]).Cast<Dictionary<string, object>>().Any(w => Equals(w["code"], "QWEN38_GDN_MIXED_PREC_REQUIRED")),
            "W9 U5: warns QWEN38_GDN_MIXED_PREC_REQUIRED on Q4_K_M");
        var badFit = new Dictionary<string, object>(q38.FitV1, StringComparer.Ordinal);
        badFit["badge"] = "red";
        Check(W9Catch<FitStorageErrorException>(() => U5FitAndStorage.ValidateFitV1(badFit))?.Code == "FIT_BADGE_MISMATCH",
            "W9 U5: ValidateFitV1 rejects mismatched badge");

        // Human reading speed translation
        var spd60 = U5FitAndStorage.TokensPerSecToWordsSec(60.0);
        Check(Equals(spd60["approx_words_per_sec"], 45.0) && Equals(spd60["is_approx"], true) &&
            ((string)spd60["display_label"]).Contains("approx") && ((string)spd60["reading_feel"]).Contains("faster than you can read"),
            "W9 U5: 60 tok/s -> ~45.0 words/sec approx");
        Check(((string)U5FitAndStorage.TokensPerSecToWordsSec(25.0)["reading_feel"]).Contains("comfortable brisk"), "W9 U5: 25 tok/s reading feel");
        Check(((string)U5FitAndStorage.TokensPerSecToWordsSec(10.0)["reading_feel"]).Contains("steady typing"), "W9 U5: 10 tok/s reading feel");
        Check(((string)U5FitAndStorage.TokensPerSecToWordsSec(2.0)["reading_feel"]).Contains("slow"), "W9 U5: 2 tok/s reading feel");
        Check(W9Catch<FitStorageErrorException>(() => U5FitAndStorage.TokensPerSecToWordsSec(-5.0))?.Code == "INVALID_SPEED", "W9 U5: negative tok/s rejected");

        // Headless GPU picker
        var gpus = new[] {
            new U5GpuCandidate { Index = 0, Name = "Arc Pro B70 Primary", Vendor = "intel", Arch = "bmg_g31", VramTotalMiB = 32768, VramFreeMiB = 30000, IsDisplay = true, BwGbps = 608 },
            new U5GpuCandidate { Index = 1, Name = "Intel iGPU", Vendor = "intel", Arch = "xe2_igpu", VramTotalMiB = 16384, VramFreeMiB = 14000, IsDisplay = false, IsIntegrated = true, BwGbps = 90 },
            new U5GpuCandidate { Index = 2, Name = "Arc Pro B70 Headless", Vendor = "intel", Arch = "bmg_g31", VramTotalMiB = 32768, VramFreeMiB = 24000, IsDisplay = false, BwGbps = 608 }
        };
        U5GpuPickResult picked = U5FitAndStorage.PickPreferredGpu(gpus, minVramFreeMiB: 10000);
        Check(picked != null && picked.Index == 2 && picked.Reason == "headless_preferred" && picked.CompositorReserveMiB == 512 && picked.Warning == null,
            "W9 U5: GPU picker selects headless discrete GPU over larger display GPU");
        Check(U5FitAndStorage.PickPreferredGpu(new[] { gpus[0] }, allowDisplayFallback: false) == null,
            "W9 U5: GPU picker returns null when only display GPU and fallback disabled");
        U5GpuPickResult fallback = U5FitAndStorage.PickPreferredGpu(new[] { gpus[0] }, allowDisplayFallback: true);
        Check(fallback != null && fallback.Reason == "display_gpu_fallback" && fallback.CompositorReserveMiB == 1024 && fallback.Warning != null,
            "W9 U5: display GPU fallback reserves 1024 MiB with warning");

        // Path syntax refusals
        string[] badPaths = {
            "", "a\0b", "https://evil.example/m.gguf", @"\\server\share\m.gguf", "//server/share/m.gguf",
            "C:relative.gguf", @"C:\models\m.gguf:Zone.Identifier", @"C:\models\..\outside\secret.txt",
            @"C:\models\./m.gguf", @"C:\models\CON", @"C:\models\NUL.gguf", @"C:\models\LPT1.bin",
            "C:\\models\\COM\u00b9", @"C:\models\badtrailing.", @"C:\models\badspace "
        };
        foreach (string bp in badPaths) {
            Check(W9Throws<FitStorageErrorException>(() => U5FitAndStorage.ValidatePathSyntax(bp)),
                "W9 U5: ValidatePathSyntax rejects unsafe path '" + bp.Replace("\0", "\\0") + "'");
        }

        // Safe-Trash Storage Manager
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w9-u5-" + Guid.NewGuid().ToString("N"));
        try {
            string root = Path.Combine(tmp, "models");
            string outside = Path.Combine(tmp, "outside");
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(outside);
            string modelFile = Path.Combine(root, "ajax-9b.gguf");
            File.WriteAllBytes(modelFile, Encoding.UTF8.GetBytes("GGUF_DEMO_DATA"));
            string partialFile = Path.Combine(root, "dl.part");
            File.WriteAllBytes(partialFile, new byte[] { 1, 2, 3 });
            string outsideFile = Path.Combine(outside, "secret.txt");
            File.WriteAllBytes(outsideFile, Encoding.UTF8.GetBytes("DO_NOT_DELETE"));

            Check(W9Catch<FitStorageErrorException>(() => new U5SafeStorageManager(Array.Empty<string>()))?.Code == "NO_MODEL_ROOTS", "W9 U5: refuses empty allowed roots");
            Check(W9Catch<FitStorageErrorException>(() => new U5SafeStorageManager(new[] { Path.Combine(tmp, "missing") }))?.Code == "MISSING_ROOT", "W9 U5: refuses missing root");
            Check(W9Catch<FitStorageErrorException>(() => new U5SafeStorageManager(new[] { Path.GetPathRoot(tmp) }))?.Code == "UNSAFE_ROOT", "W9 U5: refuses filesystem root");
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
                Check(W9Catch<FitStorageErrorException>(() => new U5SafeStorageManager(new[] { home }))?.Code == "UNSAFE_ROOT", "W9 U5: refuses home dir directly as root");

            var mgr = new U5SafeStorageManager(new[] { root });
            U5StorageInventory inv = mgr.ScanStorage();
            Check(inv.ItemCount == 2 && inv.TotalBytes == 17L && inv.Items.Any(it => it.Name == "dl.part" && it.IsPartial),
                "W9 U5: ScanStorage inventories files and marks .part partial");

            U5StorageActionResult dry = mgr.TrashItem(modelFile);
            Check(dry.DryRun && !dry.Executed && File.Exists(modelFile), "W9 U5: TrashItem defaults to dry-run without moving file");

            U5StorageActionResult trashed = mgr.TrashItem(modelFile, dryRun: false);
            Check(trashed.Executed && !File.Exists(modelFile) && File.Exists(trashed.Destination), "W9 U5: TrashItem moves model into .arcane_trash staging");
            Check(File.Exists(Path.Combine(Path.GetDirectoryName(trashed.Destination), "metadata.json")), "W9 U5: TrashItem writes metadata.json");

            U5StorageActionResult restoredDry = mgr.RestoreFromTrash(trashed.EntryId, dryRun: true);
            Check(restoredDry.DryRun && !restoredDry.Executed && !File.Exists(modelFile), "W9 U5: RestoreFromTrash respects dry-run");
            U5StorageActionResult restored = mgr.RestoreFromTrash(trashed.EntryId, dryRun: false);
            Check(restored.Executed && Encoding.UTF8.GetString(File.ReadAllBytes(modelFile)) == "GGUF_DEMO_DATA",
                "W9 U5: RestoreFromTrash round-trips exact file bytes");

            Check(W9Catch<FitStorageErrorException>(() => mgr.TrashItem(outsideFile, dryRun: false))?.Code == "OUTSIDE_MODEL_ROOTS", "W9 U5: refuses outside root");
            Check(W9Catch<FitStorageErrorException>(() => mgr.TrashItem(root, dryRun: false))?.Code == "REFUSE_ROOT_DELETE", "W9 U5: refuses deleting root itself");
            string trashDir = Path.Combine(root, U5FitAndStorage.TrashDirName);
            Directory.CreateDirectory(trashDir);
            Check(W9Catch<FitStorageErrorException>(() => mgr.TrashItem(trashDir, dryRun: false))?.Code == "PROTECTED_TRASH_DIR", "W9 U5: refuses deleting .arcane_trash directly");
            Check(W9Catch<FitStorageErrorException>(() => mgr.RestoreFromTrash("../bad"))?.Code == "INVALID_TRASH_ID", "W9 U5: refuses malformed trash entry_id");

            // Mocked symlink/junction/reparse refusals
            string fakeLink = Path.Combine(root, "junction_model");
            Directory.CreateDirectory(fakeLink);
            var symMgr = new U5SafeStorageManager(new[] { root }, p => string.Equals(p, fakeLink, StringComparison.OrdinalIgnoreCase));
            Check(W9Catch<FitStorageErrorException>(() => symMgr.TrashItem(fakeLink, dryRun: false))?.Code == "SYMLINK_REJECTED",
                "W9 U5: refuses symlink/junction/reparse point delete");
            U5StorageInventory symInv = symMgr.ScanStorage();
            Check(symInv.SkippedSymlinks.Length == 1, "W9 U5: ScanStorage skips symlink/junction entry");
            Check(W9Catch<FitStorageErrorException>(() => new U5SafeStorageManager(new[] { root }, p => string.Equals(p, root, StringComparison.OrdinalIgnoreCase)))?.Code == "SYMLINK_ROOT",
                "W9 U5: refuses symlink/junction root");

            // Permanent delete requires confirmPermanent=true
            Check(W9Catch<FitStorageErrorException>(() => mgr.PermanentDelete(modelFile, dryRun: false, confirmPermanent: false))?.Code == "CONFIRM_REQUIRED",
                "W9 U5: PermanentDelete requires confirmPermanent=true");
            Check(File.Exists(modelFile), "W9 U5: unconfirmed PermanentDelete keeps file intact");
            U5StorageActionResult pd = mgr.PermanentDelete(modelFile, dryRun: false, confirmPermanent: true);
            Check(pd.Executed && !File.Exists(modelFile), "W9 U5: confirmed PermanentDelete removes file cleanly");

            string subDir = Path.Combine(root, "nested");
            Directory.CreateDirectory(Path.Combine(subDir, "inner"));
            File.WriteAllBytes(Path.Combine(subDir, "inner", "w.bin"), new byte[] { 9, 8, 7 });
            U5StorageActionResult pdDir = mgr.PermanentDelete(subDir, dryRun: false, confirmPermanent: true);
            Check(pdDir.Executed && !Directory.Exists(subDir), "W9 U5: confirmed PermanentDelete removes nested directory bottom-up");
        } finally {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }

    // =========================================================================
    // Part 1C — U6 6-Digit LAN PIN (?room=&pswd=true, 5-Try Lockout) & PauseWhenBusyGovernor
    // =========================================================================

    static void CheckTrackW9U6LanPinAndPauseGovernor()
    {
        string secret = U6LanPinAndPause.GenerateRoomSecretHex();
        string randPin = U6LanPinAndPause.GenerateLanPin();
        Check(secret.Length == 32 && U6LanPinAndPause.IsValidRoomSecretHex(secret), "W9 U6: generates 128-bit hex room secret");
        Check(U6LanPinAndPause.IsValidPin(randPin), "W9 U6: generates valid 6-digit numeric PIN");
        Check(U6LanPinAndPause.FormatPinDisplay("042719") == "042 719", "W9 U6: formats PIN display cleanly");
        Check(W9Catch<PairingErrorException>(() => U6LanPinAndPause.FormatPinDisplay("12345a"))?.Code == "INVALID_PIN", "W9 U6: rejects non-digit PIN");

        string url = U6LanPinAndPause.BuildInviteUrl("room_alpha_1", "https", "192.168.1.50", 8080, true);
        Check(url.Contains("room=room_alpha_1") && url.Contains("pswd=true") && !url.Contains(secret),
            "W9 U6: BuildInviteUrl enforces ?room=&pswd=true with zero secret");
        var qr = U6LanPinAndPause.GenerateQrPayload(url, "Home Rig", new[] { secret });
        Check(!W9Compat.DumpsAsciiJson(qr).Contains(secret) && Equals(qr["pswd_required"], true),
            "W9 U6: GenerateQrPayload excludes room secret");

        string[] badUrls = {
            "https://arcane.local/pair?room=room_alpha_1&pswd=" + secret,
            "https://arcane.local/pair?room=room_alpha_1&pswd=true&password=abc",
            "https://arcane.local/pair?room=room_alpha_1&pswd=true&secret=abc",
            "https://arcane.local/pair?room=room_alpha_1&pswd=true&pin=123456",
            "https://arcane.local/pair?room=room_alpha_1&pswd=true&token=xyz",
            "https://arcane.local/pair/" + secret + "?room=room_alpha_1&pswd=true",
            "https://user:pass@arcane.local/pair?room=room_alpha_1&pswd=true",
            "javascript:alert(1)",
            @"https://arcane.local\@evil.example/pair?room=room_alpha_1&pswd=true",
            "https://arcane.local/pair?room=room_alpha_1&pswd=maybe",
            "https://arcane.local/pair?room=room_alpha_1&pswd=true#frag",
            "https://arcane.local/pair?room=room_alpha_1&pswd=true&extra=1",
            "https://arcane.local/pair?room=room_alpha_1&room=other&pswd=true"
        };
        foreach (string bu in badUrls) {
            Check(W9Throws<PairingErrorException>(() => U6LanPinAndPause.ValidateInviteUrl(bu, new[] { secret })),
                "W9 U6: ValidateInviteUrl rejects '" + bu + "'");
        }

        // Happy path + constant-time + sealed room secret + no secret leaks
        double now = 100.0;
        string fp = "sha256:" + string.Concat(Enumerable.Repeat("ab", 32));
        var mgr = new U6PairingSessionManager("lan_room_01", secret, "042719", clockS: () => now);
        Check(!mgr.ToString().Contains("042719") && !mgr.ToString().Contains(secret), "W9 U6: ToString never leaks PIN or secret");
        string pubJson = W9Compat.DumpsAsciiJson(mgr.StatusPublic());
        Check(!pubJson.Contains("042719") && !pubJson.Contains(secret), "W9 U6: StatusPublic never leaks PIN or secret");
        Check(mgr.LocalPinDisplayForHostUi() == "042 719", "W9 U6: host UI PIN display formatted");

        string cNonce = "client_nonce_0001_abcd";
        U6PairingChallenge ch = mgr.IssueChallenge("lan_room_01", "laptop", cNonce, fp);
        string proof = U6LanPinAndPause.ComputeClientProof("042719", "lan_room_01", ch.ChallengeId, ch.ServerNonce, cNonce, "laptop", fp);
        U6VerifyProofResult okRes = mgr.VerifyProof(ch.ChallengeId, "laptop", cNonce, proof, fp);
        Check(okRes.Paired && okRes.TrustTier == "tier1_trusted_room", "W9 U6: valid HMAC proof pairs peer");
        string recovered = U6LanPinAndPause.OpenSealedRoomSecret("042719", okRes.SealedRoomSecret, ch.ChallengeId, ch.ServerNonce, cNonce);
        Check(recovered == secret, "W9 U6: sealed room secret opens cleanly with exact match");

        var tamperedEnv = new U6SealedEnvelope { CiphertextHex = okRes.SealedRoomSecret.CiphertextHex, MacHex = new string('0', 64) };
        Check(W9Catch<PairingErrorException>(() => U6LanPinAndPause.OpenSealedRoomSecret("042719", tamperedEnv, ch.ChallengeId, ch.ServerNonce, cNonce))?.Code == "ENVELOPE_MAC_INVALID",
            "W9 U6: tampered sealed room secret MAC rejected");

        // Strict 5-attempt lockout
        now = 0.0;
        var rlMgr = new U6PairingSessionManager("room_rl", pin: "123456", pinTtlS: 60.0, challengeTtlS: 20.0, clockS: () => now);
        for (int i = 0; i < 5; i++) {
            string cn = "nonce_attempt_" + i.ToString("D4") + "_xyz";
            var rc = rlMgr.IssueChallenge("room_rl", "peer1", cn);
            string badProof = U6LanPinAndPause.ComputeClientProof("000000", "room_rl", rc.ChallengeId, rc.ServerNonce, cn, "peer1");
            var ex = W9Catch<PairingErrorException>(() => rlMgr.VerifyProof(rc.ChallengeId, "peer1", cn, badProof));
            string expectedCode = i == 4 ? "PIN_LOCKED_OUT" : "PIN_INVALID";
            Check(ex != null && ex.Code == expectedCode, "W9 U6: wrong PIN attempt " + (i + 1) + " -> " + expectedCode);
        }
        Check(rlMgr.LockedOut && rlMgr.FailedAttempts == 5, "W9 U6: session locked after 5 failed attempts");
        Check(W9Catch<PairingErrorException>(() => rlMgr.IssueChallenge("room_rl", "peer1", "nonce_after_lock_0001"))?.Code == "PIN_LOCKED_OUT",
            "W9 U6: IssueChallenge blocked after 5-try lockout");

        // Replay, binding, cert fp, expiry
        now = 0.0;
        var rpMgr = new U6PairingSessionManager("room_rp", pin: "987654", pinTtlS: 60.0, challengeTtlS: 20.0, clockS: () => now);
        string ucn = "unique_client_nonce_01";
        var rch = rpMgr.IssueChallenge("room_rp", "peer2", ucn);
        Check(W9Catch<PairingErrorException>(() => rpMgr.IssueChallenge("room_rp", "peer2", ucn))?.Code == "REPLAY_NONCE", "W9 U6: rejects replayed client_nonce");
        string goodP = U6LanPinAndPause.ComputeClientProof("987654", "room_rp", rch.ChallengeId, rch.ServerNonce, ucn, "peer2");
        rpMgr.VerifyProof(rch.ChallengeId, "peer2", ucn, goodP);
        Check(W9Catch<PairingErrorException>(() => rpMgr.VerifyProof(rch.ChallengeId, "peer2", ucn, goodP))?.Code == "CHALLENGE_REPLAYED",
            "W9 U6: rejects replayed valid challenge");
        Check(W9Catch<PairingErrorException>(() => rpMgr.VerifyProof("missing_id", "peer2", ucn, goodP))?.Code == "UNKNOWN_CHALLENGE",
            "W9 U6: rejects unknown challenge_id");

        var rch2 = rpMgr.IssueChallenge("room_rp", "peer2", "unique_client_nonce_02");
        now = 25.0;
        string p2 = U6LanPinAndPause.ComputeClientProof("987654", "room_rp", rch2.ChallengeId, rch2.ServerNonce, "unique_client_nonce_02", "peer2");
        Check(W9Catch<PairingErrorException>(() => rpMgr.VerifyProof(rch2.ChallengeId, "peer2", "unique_client_nonce_02", p2))?.Code == "CHALLENGE_EXPIRED",
            "W9 U6: rejects expired challenge");
        now = 61.0;
        Check(W9Catch<PairingErrorException>(() => rpMgr.IssueChallenge("room_rp", "peer2", "unique_client_nonce_03"))?.Code == "PIN_EXPIRED",
            "W9 U6: rejects expired PIN");

        now = 0.0;
        var fpMgr = new U6PairingSessionManager("room_fp", pin: "246810", clockS: () => now);
        string fpA = "sha256:" + string.Concat(Enumerable.Repeat("11", 32));
        string fpB = "sha256:" + string.Concat(Enumerable.Repeat("22", 32));
        var ch3 = fpMgr.IssueChallenge("room_fp", "p3", "nonce_cert_binding_01", fpA);
        string pf3 = U6LanPinAndPause.ComputeClientProof("246810", "room_fp", ch3.ChallengeId, ch3.ServerNonce, "nonce_cert_binding_01", "p3", fpB);
        Check(W9Catch<PairingErrorException>(() => fpMgr.VerifyProof(ch3.ChallengeId, "p3", "nonce_cert_binding_01", pf3, fpB))?.Code == "CERT_FP_MISMATCH",
            "W9 U6: rejects TLS/DTLS cert fingerprint mismatch");
        Check(W9Catch<PairingErrorException>(() => fpMgr.IssueChallenge("wrong_rm", "p3", "nonce_room_mismatch01"))?.Code == "ROOM_MISMATCH",
            "W9 U6: rejects mismatched room_id");

        // PauseWhenBusyGovernor hysteresis
        Check(W9Catch<PairingErrorException>(() => new U6PauseWhenBusyGovernor(new U6GovernorConfig { VramResumePct = 90, VramPausePct = 85 }))?.Code == "INVALID_HYSTERESIS",
            "W9 U6: rejects invalid VRAM hysteresis");
        var gov = new U6PauseWhenBusyGovernor();
        string why; int retry;
        Check(gov.CanAcceptInboundJob(out why, out retry) && why == null && retry == 0, "W9 U6: governor accepts inbound jobs when idle");

        gov.Update(new U6SystemLoadSample { TimestampS = 0.0, FullscreenAppActive = true, FullscreenAppName = "Game.exe" });
        Check(!gov.Paused, "W9 U6: fullscreen hold 1.0s avoids instant blip pause");
        gov.Update(new U6SystemLoadSample { TimestampS = 1.0, FullscreenAppActive = true, FullscreenAppName = "Game.exe" });
        Check(gov.Paused && gov.PausedReason == "gaming" && !gov.CanAcceptInboundJob(out why, out retry) && why == "gaming" && retry == 15,
            "W9 U6: pauses with reason='gaming' after 1.0s fullscreen hold");

        gov.Update(new U6SystemLoadSample { TimestampS = 2.0, FullscreenAppActive = false });
        gov.Update(new U6SystemLoadSample { TimestampS = 16.5, FullscreenAppActive = false });
        Check(gov.Paused, "W9 U6: stays paused at 14.5s post-gaming idle hold");
        gov.Update(new U6SystemLoadSample { TimestampS = 17.0, FullscreenAppActive = false });
        Check(!gov.Paused, "W9 U6: resumes cleanly after full 15.0s idle hold");

        // Busy deadband hysteresis (75% pause, 35% resume)
        gov.Update(new U6SystemLoadSample { TimestampS = 20.0, GpuUtilPct = 82.0 });
        Check(!gov.Paused, "W9 U6: busy GPU waits 2.0s hold before pausing");
        gov.Update(new U6SystemLoadSample { TimestampS = 22.0, GpuUtilPct = 82.0 });
        Check(gov.Paused && gov.PausedReason == "local_priority", "W9 U6: pauses with local_priority at 82% GPU util");
        bool stayedPaused = true;
        foreach (var pair in new[] { Tuple.Create(24.0, 60.0), Tuple.Create(30.0, 45.0), Tuple.Create(40.0, 50.0), Tuple.Create(50.0, 36.0) }) {
            gov.Update(new U6SystemLoadSample { TimestampS = pair.Item1, GpuUtilPct = pair.Item2 });
            if (!gov.Paused) stayedPaused = false;
        }
        Check(stayedPaused, "W9 U6: stays paused across hysteresis deadband (36%-60%)");
        gov.Update(new U6SystemLoadSample { TimestampS = 60.0, GpuUtilPct = 20.0 });
        gov.Update(new U6SystemLoadSample { TimestampS = 70.0, GpuUtilPct = 40.0 });
        gov.Update(new U6SystemLoadSample { TimestampS = 75.0, GpuUtilPct = 20.0 });
        gov.Update(new U6SystemLoadSample { TimestampS = 89.0, GpuUtilPct = 20.0 });
        Check(gov.Paused, "W9 U6: interrupted idle hold resets resume timer");
        gov.Update(new U6SystemLoadSample { TimestampS = 90.0, GpuUtilPct = 20.0 });
        Check(!gov.Paused, "W9 U6: resumes after uninterrupted 15s below resume watermark");

        // Thermal, battery, manual override, non-monotonic clock
        gov.Update(new U6SystemLoadSample { TimestampS = 100.0, BatteryLow = true });
        Check(gov.Paused && gov.PausedReason == "battery", "W9 U6: battery_low pauses immediately");
        gov.Update(new U6SystemLoadSample { TimestampS = 101.0, BatteryLow = false });
        gov.Update(new U6SystemLoadSample { TimestampS = 116.0, BatteryLow = false });
        Check(!gov.Paused, "W9 U6: battery recovery resumes after hold");
        gov.Update(new U6SystemLoadSample { TimestampS = 120.0, TempC = 90.0 });
        gov.Update(new U6SystemLoadSample { TimestampS = 122.0, TempC = 90.0 });
        Check(gov.Paused && gov.PausedReason == "thermal", "W9 U6: thermal spike >=88C pauses");
        gov.Update(new U6SystemLoadSample { TimestampS = 130.0, ManualPause = true });
        Check(gov.Paused && gov.DetailReason == "manual_tray_pause", "W9 U6: manual tray pause engages immediately");
        gov.Update(new U6SystemLoadSample { TimestampS = 131.0, ManualPause = false });
        Check(!gov.Paused, "W9 U6: manual tray pause releases cleanly when idle");
        Check(W9Catch<PairingErrorException>(() => gov.Update(new U6SystemLoadSample { TimestampS = 129.0 }))?.Code == "NON_MONOTONIC_CLOCK",
            "W9 U6: rejects backwards clock sample");

        // Mesh UI status
        var mesh = U6LanPinAndPause.BuildMeshStatus("share_and_borrow", U6LanPinAndPause.BuildInviteUrl("home_mesh_1"), gov,
            new[] { new Dictionary<string, object> { ["peer_id"] = "node_b70", ["rtt_ms"] = 1.2, ["vram_free_mb"] = 20480, ["trust_tier"] = "tier0_pinned_lan" } });
        Check(Equals(mesh["mode"], "share_and_borrow") && ((string)mesh["invite_url"]).Contains("pswd=true"),
            "W9 U6: BuildMeshStatus preserves secret-free invite URL");
        Check(W9Catch<PairingErrorException>(() => U6LanPinAndPause.BuildMeshStatus("bad_mode"))?.Code == "INVALID_MESH_MODE",
            "W9 U6: BuildMeshStatus rejects invalid mode");
    }

    // =========================================================================
    // Part 2A — M11 v1.1 Registry, All 3 Exact-Size SHA-256 Collisions & Policies
    // =========================================================================

    static void CheckTrackW9M11RegistryCollisionsAndPolicy()
    {
        M11Registry reg = M11AudioOmniCompatService.BuildDefaultRegistry();
        int fileCount = reg.Repos.Sum(r => r.Files.Length);
        Check(reg.Repos.Length == 36 && fileCount == 63 && reg.CollisionPairs.Length == 3 &&
            reg.RepoTypoGuards.Length == 4 && reg.UnverifiedEndpoints.Length == 4,
            "W9 M11: embedded registry matches exact v1.1 counts (36 repos, 63 files, 3 collisions, 4 typos, 4 unverified)");

        List<string> offErrs = M11AudioOmniCompatService.VerifyOffline(reg);
        Check(offErrs.Count == 0, "W9 M11: VerifyOffline passes with 0 errors (" + string.Join("; ", offErrs) + ")");
        Check(reg.Repos.All(r => !r.IsSiliconVerified && r.ArcaneB580Speed == "N/A" && r.ArcaneB60Speed == "N/A" && r.ArcaneB70Speed == "N/A"),
            "W9 M11: all unmeasured Arcane silicon speeds strictly 'N/A'");

        // Collision 1: Parakeet-Air NC vs CC-BY-4.0 parakeet-tdt-0.6b-v3-gguf (485,425,504 B)
        string airSha = W9HashOf(reg, "webAI-Official/Parakeet-Air", "Parakeet-Air-Q4_K_M.gguf");
        string tdtSha = W9HashOf(reg, "handy-computer/parakeet-tdt-0.6b-v3-gguf", "parakeet-tdt-0.6b-v3-Q4_K_M.gguf");
        var airRes = M11AudioOmniCompatService.VerifyFileIdentity(485425504L, airSha, reg);
        Check(!airRes.Allowed && airRes.Status == "BLOCK_NC" && airRes.CollisionIds.Contains("parakeet_air_vs_tdt_v3_q4_k_m"),
            "W9 M11: Parakeet-Air NC blocked by exact SHA-256 at 485,425,504 B");
        var tdtRes = M11AudioOmniCompatService.VerifyFileIdentity(485425504L, tdtSha, reg);
        Check(tdtRes.Allowed && tdtRes.Status == "ALLOW_WITH_CONDITIONS" &&
            tdtRes.CollisionIds.Contains("parakeet_air_vs_tdt_v3_q4_k_m") &&
            tdtRes.Conditions.Any(c => c.Contains("attribution_required")),
            "W9 M11: parakeet-tdt-0.6b-v3 Q4_K_M allowed by exact SHA-256 at 485,425,504 B");

        // Collision 2: LTX-2.5 distilled vs dev (21,504,034,224 B)
        string ltxDistSha = W9HashOf(reg, "Lightricks/LTX-2.5", "diffusion_models/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors");
        string ltxDevSha = W9HashOf(reg, "Lightricks/LTX-2.5", "diffusion_models/ltx-2.5-22b-dev-transformer-comfy-int8-convrot.safetensors");
        var ltxDistRes = M11AudioOmniCompatService.VerifyFileIdentity(21504034224L, ltxDistSha, reg);
        var ltxDevRes = M11AudioOmniCompatService.VerifyFileIdentity(21504034224L, ltxDevSha, reg);
        Check(ltxDistSha != ltxDevSha && ltxDistRes.CollisionIds.Contains("ltx25_distilled_vs_dev_int8_convrot") &&
            ltxDevRes.CollisionIds.Contains("ltx25_distilled_vs_dev_int8_convrot") &&
            ltxDistRes.Rfilename.Contains("distilled") && ltxDevRes.Rfilename.Contains("dev"),
            "W9 M11: LTX-2.5 distilled vs dev disambiguated by SHA-256 at 21,504,034,224 B");

        // Collision 3: F5-TTS v1 Base vs no_zero_init (1,348,435,761 B)
        string f5BaseSha = W9HashOf(reg, "SWivid/F5-TTS", "F5TTS_v1_Base/model_1250000.safetensors");
        string f5NziSha = W9HashOf(reg, "SWivid/F5-TTS", "F5TTS_v1_Base_no_zero_init/model_1250000.safetensors");
        var f5BaseRes = M11AudioOmniCompatService.VerifyFileIdentity(1348435761L, f5BaseSha, reg);
        var f5NziRes = M11AudioOmniCompatService.VerifyFileIdentity(1348435761L, f5NziSha, reg);
        Check(f5BaseSha != f5NziSha && !f5BaseRes.Allowed && !f5NziRes.Allowed &&
            f5BaseRes.Status == "BLOCK_NC" && f5NziRes.Status == "BLOCK_NC" &&
            f5BaseRes.CollisionIds.Contains("f5_tts_v1_base_vs_no_zero_init") &&
            f5NziRes.CollisionIds.Contains("f5_tts_v1_base_vs_no_zero_init"),
            "W9 M11: F5-TTS v1 Base vs no_zero_init both blocked & tagged at 1,348,435,761 B");

        // Size-only & malformed & tampered rejections
        Check(M11AudioOmniCompatService.VerifyFileIdentity(485425504L, null, reg).Status == "REJECT_SIZE_ONLY", "W9 M11: rejects null SHA size-only lookup");
        Check(M11AudioOmniCompatService.VerifyFileIdentity(485425504L, "   ", reg).Status == "REJECT_SIZE_ONLY", "W9 M11: rejects blank SHA size-only lookup");
        Check(M11AudioOmniCompatService.VerifyFileIdentity(485425504L, "deadbeef", reg).Status == "REJECT_INVALID_SHA256", "W9 M11: rejects malformed SHA");
        Check(M11AudioOmniCompatService.VerifyFileIdentity(485425504L, new string('0', 64), reg).Status == "REJECT_COLLISION_UNVERIFIED_SHA",
            "W9 M11: rejects unknown SHA at collision byte size");
        Check(M11AudioOmniCompatService.VerifyFileIdentity(12345L, new string('0', 64), reg).Status == "REJECT_UNKNOWN_SHA",
            "W9 M11: rejects unknown SHA at non-collision byte size");
        Check(M11AudioOmniCompatService.VerifyFileIdentity(485425505L, tdtSha, reg).Status == "REJECT_SIZE_MISMATCH",
            "W9 M11: rejects tampered byte size with valid SHA");

        // License / Territory / Revenue policies
        var tiny = M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("TelegramMessenger/TinyASR"), true, "US", 500000000L);
        Check(tiny.Allowed && tiny.Decision == "ALLOW", "W9 M11: TinyASR Apache-2.0 commercial safe");
        var f5Pol = M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("SWivid/F5-TTS"), true, "CA");
        Check(!f5Pol.Allowed && f5Pol.Decision == "BLOCK_NC", "W9 M11: F5-TTS NC blocked commercially");
        var f5Nc = M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("SWivid/F5-TTS"), false, "CA");
        Check(f5Nc.Allowed && f5Nc.Decision == "ALLOW_NON_COMMERCIAL_ONLY", "W9 M11: F5-TTS allowed non-commercially only");

        var ltx = reg.FindRepo("Lightricks/LTX-2.5");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(ltx, true, "US", 9999999L).Allowed, "W9 M11: LTX-2.5 allows < $10M ARR");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(ltx, true, "US", 10000000L).Decision == "BLOCK_REVENUE_CAP", "W9 M11: LTX-2.5 blocks == $10M ARR (strict <)");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(ltx, true, "OFAC_SANCTIONED", 100000L).Decision == "BLOCK_TERRITORY", "W9 M11: LTX-2.5 blocks OFAC_SANCTIONED");

        var h3 = reg.FindRepo("MiniMaxAI/MiniMax-H3");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(h3, true, null, 500000L).Decision == "REGIONAL_GATE_CHECK_REQUIRED", "W9 M11: H3 requires territory declaration");
        foreach (string t in new[] { "US", "EU", "UK", "KR" })
            Check(M11AudioOmniCompatService.EvaluateLicensePolicy(h3, true, t, 500000L).Decision == "BLOCK_TERRITORY", "W9 M11: H3 blocks " + t);
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(h3, true, "JP", 20000000L).Allowed, "W9 M11: H3 allows JP <= $20M");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(h3, true, "JP", 20000001L).Decision == "BLOCK_REVENUE_CAP", "W9 M11: H3 blocks JP > $20M");

        var h3i = reg.FindRepo("MiniMaxAI/MiniMax-H3-Image");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(h3i, true, "JP", 100000L, true).Decision == "BLOCK_HOSTED_SERVICE", "W9 M11: H3-Image blocks hosted service");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(h3i, true, "JP", 1000001L).Decision == "BLOCK_REVENUE_CAP", "W9 M11: H3-Image blocks > $1M");

        var m31 = reg.FindRepo("MiniMaxAI/MiniMax-M3.1-Flash");
        foreach (string t in new[] { "US", "EU", "UK", "KR" }) {
            var mp = M11AudioOmniCompatService.EvaluateLicensePolicy(m31, true, t, 1000000L);
            Check(mp.Allowed && mp.Conditions.Contains("branding_required"), "W9 M11: M3.1-Flash allows " + t + " with branding notice");
        }

        var hy = reg.FindRepo("tencent/HunyuanVideo-1.5");
        foreach (string t in new[] { "EU", "UK", "KR" })
            Check(M11AudioOmniCompatService.EvaluateLicensePolicy(hy, true, t).Decision == "BLOCK_TERRITORY", "W9 M11: HunyuanVideo-1.5 blocks " + t);
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(hy, true, "US").Allowed, "W9 M11: HunyuanVideo-1.5 allows US");

        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("ResembleAI/chatterbox")).Conditions.Contains("retired_unmaintained"),
            "W9 M11: Chatterbox flags retired_unmaintained");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("canopylabs/orpheus-3b-0.1-ft")).Decision == "REVIEW_REQUIRED",
            "W9 M11: canopylabs/orpheus-3b-0.1-ft requires review");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("sesame/csm-1b")).Decision == "REVIEW_REQUIRED",
            "W9 M11: sesame/csm-1b requires review");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("hexgrad/Kokoro-82M")).Decision == "ALLOW", "W9 M11: Kokoro-82M ALLOW");
        Check(M11AudioOmniCompatService.EvaluateLicensePolicy(reg.FindRepo("Qwen/Qwen3-TTS-12Hz-1.7B-Base")).Decision == "ALLOW", "W9 M11: Qwen3-TTS ALLOW");

        // Offline drift mutation checks
        Func<Action<M11Registry>, bool> mutationCaught = mutate => {
            var copy = M11AudioOmniCompatService.BuildDefaultRegistry();
            mutate(copy);
            return M11AudioOmniCompatService.VerifyOffline(copy).Count > 0;
        };
        Check(mutationCaught(r => r.SchemaVersion = "bad"), "W9 M11: drift catches bad schema_version");
        Check(mutationCaught(r => r.Repos[0].Files[0].Sha256 = "xyz"), "W9 M11: drift catches bad sha256");
        Check(mutationCaught(r => r.Repos[0].Files[0].Gib = 1.2345), "W9 M11: drift catches GiB mismatch");
        Check(mutationCaught(r => r.Repos[0].CommitSha = "abc"), "W9 M11: drift catches invalid commit SHA");
        Check(mutationCaught(r => r.Repos[0].CommercialVerdict = "ALLOW"), "W9 M11: drift catches NC repo marked ALLOW");
        Check(mutationCaught(r => r.Repos[0].ArcaneB70Speed = "123 tok/s"), "W9 M11: drift catches fabricated B70 speed");
        Check(mutationCaught(r => r.Repos[0].Files[0].Rfilename = "LCO-bad.gguf"), "W9 M11: drift catches pinned opaque LCO-* file");
        Check(mutationCaught(r => r.FindRepo("MiniMaxAI/MiniMax-M3.1-Flash").ExcludedTerritories = new[] { "EU" }), "W9 M11: drift catches M3.1 wrongly EU-blocked");
        Check(mutationCaught(r => r.CollisionPairs[0].SideASha256 = r.CollisionPairs[0].SideBSha256), "W9 M11: drift catches identical collision SHAs");
        Check(mutationCaught(r => r.UnverifiedEndpoints[0].FabricatedSha256 = new string('a', 64)), "W9 M11: drift catches fabricated unverified hash");
    }

    // =========================================================================
    // Part 2B — M11 Cohere 3-Key Matrix, Typo Guards, LCO, WAV & Conformance
    // =========================================================================

    static void CheckTrackW9M11CohereTyposWavAndConformance()
    {
        M11Registry reg = M11AudioOmniCompatService.BuildDefaultRegistry();

        // Cohere Transcribe 2.0 3-key matrix
        var cOk = M11AudioOmniCompatService.CheckCohereCompatibility(
            new[] { "handy-computer/cohere-transcribe-2.0-gguf", "handy-computer/cohere-transcribe-2.0-nano-gguf" },
            reg, "transcribe.cpp");
        Check(cOk.Compatible && cOk.DistinctArches.SequenceEqual(new[] { "cohere_v2" }), "W9 M11: Cohere handy-computer cohere_v2 compatible on transcribe.cpp");

        var cMix1 = M11AudioOmniCompatService.CheckCohereCompatibility(
            new[] { "handy-computer/cohere-transcribe-2.0-gguf", "ggml-org/cohere-transcribe-2.0-GGUF" },
            reg, "transcribe.cpp");
        Check(!cMix1.Compatible && cMix1.DistinctArches.SequenceEqual(new[] { "cohere_asr_v2", "cohere_v2" }),
            "W9 M11: rejects mixing cohere_v2 and cohere_asr_v2");

        var cMix2 = M11AudioOmniCompatService.CheckCohereCompatibility(
            new[] { "cohere_v2", "cohere-transcribe-v2" }, reg, "transcribe.cpp");
        Check(!cMix2.Compatible, "W9 M11: rejects mixing cohere_v2 and cohere-transcribe-v2");

        var cWrongRt = M11AudioOmniCompatService.CheckCohereCompatibility(
            new[] { "ggml-org/cohere-transcribe-2.0-nano-GGUF" }, reg, "transcribe.cpp");
        Check(!cWrongRt.Compatible, "W9 M11: rejects ggml-org cohere_asr_v2 on transcribe.cpp");

        var cCstr = M11AudioOmniCompatService.CheckCohereCompatibility(
            new[] { "cstr/cohere-transcribe-2.0-nano-GGUF" }, reg, "alt-cohere-transcribe-v2");
        Check(cCstr.Compatible && cCstr.DistinctArches.SequenceEqual(new[] { "cohere-transcribe-v2" }),
            "W9 M11: cstr cohere-transcribe-v2 compatible on alt-cohere-transcribe-v2");

        // Repo typo guards
        var lladaBad = M11AudioOmniCompatService.CheckRepoTypo("inclusionAI/LLaDA3.0-Live-GGUF", reg);
        Check(lladaBad.IsTypo && lladaBad.VerificationStatus == "[UNVERIFIED]" && lladaBad.SuggestedRepoId == "inclusionAI/LLaDA3.0-Live-GUFF",
            "W9 M11: flags LLaDA3.0-Live-GGUF typo and suggests -GUFF");
        var lladaLive = M11AudioOmniCompatService.CheckRepoTypo("inclusionAI/LLaDA3.0-Live-GUFF", reg);
        Check(!lladaLive.IsTypo && lladaLive.IsUpstreamTypoLive, "W9 M11: recognizes live -GUFF upstream typo repo");

        var cbV3 = M11AudioOmniCompatService.CheckRepoTypo("ResembleAI/chatterbox-v3", reg);
        Check(cbV3.IsTypo && cbV3.SuggestedRepoId == "ResembleAI/chatterbox", "W9 M11: redirects retired chatterbox-v3 to ResembleAI/chatterbox");
        var cbMulti = M11AudioOmniCompatService.CheckRepoTypo("ResembleAI/chatterbox-multilingual", reg);
        Check(cbMulti.IsTypo && cbMulti.SuggestedRepoId == "ResembleAI/chatterbox", "W9 M11: redirects chatterbox-multilingual to ResembleAI/chatterbox");
        var orpTypo = M11AudioOmniCompatService.CheckRepoTypo("canopyai/orpheus-3b-0.1-ft", reg);
        Check(orpTypo.IsTypo && orpTypo.SuggestedRepoId == "canopylabs/orpheus-3b-0.1-ft", "W9 M11: redirects canopyai org typo to canopylabs");

        // MiniCPM-o opaque LCO-* sibling guard
        Check(M11AudioOmniCompatService.IsOpaqueLcoFilename("LCO-MiniCPM-o-5_5-Q4_K_M.gguf") &&
            !M11AudioOmniCompatService.IsOpaqueLcoFilename("MiniCPM-o-5_5-Q4_K_M.gguf"),
            "W9 M11: IsOpaqueLcoFilename distinguishes LCO-* siblings");
        var minicpmOk = M11AudioOmniCompatService.ValidateArtifact(new M11ArtifactValidationRequest {
            RepoId = "openbmb/MiniCPM-o-5_5-gguf", Rfilename = "MiniCPM-o-5_5-Q4_K_M.gguf"
        }, reg);
        Check(minicpmOk.Allowed && minicpmOk.Warnings.Any(w => w.Contains("LCO-")),
            "W9 M11: MiniCPM-o non-LCO file allowed with opaque LCO-* sibling warning");
        var minicpmLco = M11AudioOmniCompatService.ValidateArtifact(new M11ArtifactValidationRequest {
            RepoId = "openbmb/MiniCPM-o-5_5-gguf", Rfilename = "LCO-MiniCPM-o-5_5-Q4_K_M.gguf"
        }, reg);
        Check(!minicpmLco.Allowed && minicpmLco.Status == "REJECT_OPAQUE_LCO", "W9 M11: blocks opaque LCO-* artifact");

        // HF URL & repo_id guards
        Check(M11AudioOmniCompatService.ValidateHfUrl("https://huggingface.co/api/models/a/b?blobs=true").StartsWith("https://huggingface.co/", StringComparison.Ordinal),
            "W9 M11: allows valid HF HTTPS URL");
        foreach (string badHf in new[] {
            "http://huggingface.co/api/models/a/b", "https://evil.example/api/models/a/b",
            "https://huggingface.co.evil.example/api/models/a/b", "https://user:pass@huggingface.co/api/models/a/b",
            "https://huggingface.co:8443/api/models/a/b", "https://huggingface.co/api/models/a/b#frag",
            "https://127.0.0.1/api/models/a/b"
        }) {
            Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ValidateHfUrl(badHf)),
                "W9 M11: ValidateHfUrl rejects '" + badHf + "'");
        }
        Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ValidateRepoId("../evil")), "W9 M11: ValidateRepoId blocks traversal");
        Check(M11AudioOmniCompatService.SanitizeUntrusted("hi\x1b[31m\n") == "hi\\x1b[31m\\x0a", "W9 M11: SanitizeUntrusted escapes control chars");

        // Loopback URL guard
        Check(M11AudioOmniCompatService.ValidateLoopbackBaseUrl("http://127.0.0.1:8080/") == "http://127.0.0.1:8080", "W9 M11: allows 127.0.0.1 loopback");
        Check(M11AudioOmniCompatService.ValidateLoopbackBaseUrl("http://[::1]:8080") == "http://[::1]:8080", "W9 M11: allows ::1 loopback");
        foreach (string badLb in new[] {
            "http://0.0.0.0:8080", "http://[::]:8080", "https://example.com",
            "http://192.168.1.5:8080", "http://169.254.169.254", "http://user:pass@127.0.0.1:8080",
            "ftp://127.0.0.1:8080", "http://127.0.0.1:8080?x=1", "http://127.0.0.1:8080#f"
        }) {
            Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ValidateLoopbackBaseUrl(badLb)),
                "W9 M11: ValidateLoopbackBaseUrl rejects '" + badLb + "'");
        }

        // Pure C# WAV generator & parser bounds
        byte[] wav24 = M11AudioOmniCompatService.MakeWavBytes(sampleRate: 24000, channels: 1, sampwidth: 2, durationSec: 0.25);
        M11WavInfo wi = M11AudioOmniCompatService.ParseAndValidateWav(wav24);
        Check(wi.SampleRate == 24000 && wi.Channels == 1 && wi.BitsPerSample == 16 && Math.Abs(wi.DurationSec - 0.25) < 0.002,
            "W9 M11: MakeWavBytes + ParseAndValidateWav round-trips 24 kHz mono PCM");
        byte[] wavStereo = M11AudioOmniCompatService.MakeWavBytes(sampleRate: 16000, channels: 2, sampwidth: 2, durationSec: 0.2);
        M11WavInfo wiSt = M11AudioOmniCompatService.ParseAndValidateWav(wavStereo);
        Check(wiSt.SampleRate == 16000 && wiSt.Channels == 2 && wiSt.BlockAlign == 4, "W9 M11: parses 16 kHz stereo WAV");

        Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ParseAndValidateWav(new byte[10])), "W9 M11: rejects short WAV < 44 bytes");
        byte[] badMagic = (byte[])wav24.Clone(); badMagic[0] = (byte)'N';
        Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ParseAndValidateWav(badMagic)), "W9 M11: rejects bad RIFF magic");
        byte[] badSr = (byte[])wav24.Clone();
        badSr[24] = 100; badSr[25] = 0; badSr[26] = 0; badSr[27] = 0;
        Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ParseAndValidateWav(badSr)), "W9 M11: rejects sample_rate < 8000");
        byte[] trunc = new byte[wav24.Length - 10]; Array.Copy(wav24, trunc, trunc.Length);
        Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ParseAndValidateWav(trunc)), "W9 M11: rejects truncated WAV payload");
        byte[] badAlign = (byte[])wav24.Clone(); badAlign[32] = 7;
        Check(W9Throws<ArgumentException>(() => M11AudioOmniCompatService.ParseAndValidateWav(badAlign)), "W9 M11: rejects invalid block_align");

        // Conformance evaluator (zero auth echo on 401, redirect block, WAV validation)
        string tok = "sk-m11-secret-token-123456";
        string wrongTok = "sk-wrong-probe-token-0000";
        var okReport = M11AudioOmniCompatService.EvaluateConformanceExchanges(new M11ConformanceEvaluationRequest {
            BaseUrl = "http://127.0.0.1:8000",
            AuthToken = tok,
            WrongProbeToken = wrongTok,
            Exchanges = new[] {
                new M11ConformanceExchange { Name = "transcriptions_json", HttpStatus = 200, ResponseBody = "{\"text\":\"hello\"}" },
                new M11ConformanceExchange { Name = "transcriptions_empty_rejected", HttpStatus = 400 },
                new M11ConformanceExchange { Name = "transcriptions_non_wav_rejected", HttpStatus = 415 },
                new M11ConformanceExchange { Name = "transcriptions_oversize_rejected", HttpStatus = 413 },
                new M11ConformanceExchange { Name = "transcriptions_bad_format_rejected", HttpStatus = 400 },
                new M11ConformanceExchange { Name = "transcriptions_missing_auth_401", HttpStatus = 401, ResponseBody = "{\"error\":\"Unauthorized\"}" },
                new M11ConformanceExchange { Name = "transcriptions_wrong_auth_401_redacted", HttpStatus = 401, RequestAuthToken = wrongTok, ResponseBody = "{\"error\":\"Unauthorized\"}" },
                new M11ConformanceExchange { Name = "speech_wav_valid", HttpStatus = 200, ResponseBytes = wav24 },
                new M11ConformanceExchange { Name = "speech_invalid_voice_rejected", HttpStatus = 404 },
                new M11ConformanceExchange { Name = "speech_missing_auth_401", HttpStatus = 401, ResponseBody = "{\"error\":\"Unauthorized\"}" }
            }
        });
        Check(okReport.Ok && okReport.Passed == 10 && okReport.Failed == 0, "W9 M11: conformance evaluator passes clean 10-check set");

        var leakReport = M11AudioOmniCompatService.EvaluateConformanceExchanges(new M11ConformanceEvaluationRequest {
            BaseUrl = "http://127.0.0.1:8000",
            AuthToken = tok,
            WrongProbeToken = wrongTok,
            Exchanges = new[] {
                new M11ConformanceExchange { Name = "transcriptions_wrong_auth_401_redacted", HttpStatus = 401, RequestAuthToken = wrongTok, ResponseBody = "bad token=" + wrongTok },
                new M11ConformanceExchange { Name = "transcriptions_missing_auth_401", HttpStatus = 401, ResponseBody = "echo " + tok },
                new M11ConformanceExchange { Name = "transcriptions_json", HttpStatus = 302, ResponseBody = "" },
                new M11ConformanceExchange { Name = "speech_wav_valid", HttpStatus = 200, ResponseBytes = badMagic }
            }
        });
        Check(!leakReport.Ok && leakReport.Failed == 4 &&
            leakReport.Checks.All(c => !c.Detail.Contains(tok) && !c.Detail.Contains(wrongTok)),
            "W9 M11: conformance evaluator catches 401 token echo, 302 redirect, and corrupt WAV without leaking secrets");
    }

    // =========================================================================
    // Part 3 — ArcaneWorkbenchServices Facade & Dispose Guards
    // =========================================================================

    static void CheckTrackW9WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w9-facade-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            var svc = new ArcaneWorkbenchServices(tmp);
            M11Registry reg = M11AudioOmniCompatService.BuildDefaultRegistry();

            // BuildOversightSnapshot
            var snap = svc.BuildOversightSnapshot(new U2OversightSnapshotRequest {
                ActiveModel = "Qwen3.8-27B",
                QualityPill = "Balanced",
                KvDtype = "q8_0",
                TokS = 48.0,
                FaultDelta = 0,
                Lora = "sk-shouldredactsecret123456"
            });
            Check(Equals(snap["fault_status"], "OK") && !W9Compat.DumpsAsciiJson(snap).Contains("sk-shouldredactsecret123456"),
                "W9 facade: BuildOversightSnapshot validates and redacts secrets");

            // EvaluateFitCardAndCommit
            var fit = svc.EvaluateFitCardAndCommit(new U5FitCardRequest {
                Model = "qwen3.5-9b", Kv = "q8_0", QualityMode = "lossless",
                UsableVramMiB = 11718, RamTotalMiB = 15872, OsName = "windows",
                WeightsDenseMiB = 9346, KvAtCtxMiB = 4096, KvAtCappedCtxMiB = 1024,
                VmmReservedVaMiB = 2048, Win11PagefileStepMiB = 2086, EstimatedTokS = 40.0
            });
            Check(Equals(fit.FitV1["badge"], "amber") &&
                Convert.ToInt64(((Dictionary<string, object>)fit.FitV1["memory_mib"])["wddm_predicted_commit_mib"]) == 13959L,
                "W9 facade: EvaluateFitCardAndCommit returns exact 13959 MiB amber card");

            // VerifyLanPinAttempt (valid + wrong lockout)
            double now = 0.0;
            var sess = new U6PairingSessionManager("facade_room", pin: "551234", clockS: () => now);
            var ch = sess.IssueChallenge("facade_room", "cli1", "facade_nonce_00001");
            string goodProof = U6LanPinAndPause.ComputeClientProof("551234", "facade_room", ch.ChallengeId, ch.ServerNonce, "facade_nonce_00001", "cli1");
            var pinOk = svc.VerifyLanPinAttempt(sess, ch.ChallengeId, "cli1", "facade_nonce_00001", goodProof);
            Check(pinOk.Paired && pinOk.SealedRoomSecret != null, "W9 facade: VerifyLanPinAttempt pairs with valid HMAC proof");

            var lockSess = new U6PairingSessionManager("lock_room", pin: "551234", clockS: () => now);
            U6VerifyProofResult lastFail = null;
            for (int i = 0; i < 5; i++) {
                string cn = "facade_bad_nonce_" + i.ToString("D2");
                var lch = lockSess.IssueChallenge("lock_room", "cli2", cn);
                lastFail = svc.VerifyLanPinAttempt(lockSess, lch.ChallengeId, "cli2", cn, new string('f', 64));
            }
            Check(lastFail != null && !lastFail.Paired && lastFail.LockedOut && lastFail.ErrorCode == "PIN_LOCKED_OUT",
                "W9 facade: VerifyLanPinAttempt triggers 5-try lockout cleanly");

            // EvaluatePauseWhenBusy
            var p1 = svc.EvaluatePauseWhenBusy(new U6SystemLoadSample { TimestampS = 1.0, FullscreenAppActive = true, FullscreenAppName = "Cyber.exe" });
            var p2 = svc.EvaluatePauseWhenBusy(new U6SystemLoadSample { TimestampS = 2.0, FullscreenAppActive = true, FullscreenAppName = "Cyber.exe" });
            Check(!p1.Paused && p2.Paused && p2.PausedReason == "gaming", "W9 facade: EvaluatePauseWhenBusy enforces gaming hold");
            var pManual = svc.EvaluatePauseWhenBusy(new U6SystemLoadSample { TimestampS = 0.0, ManualPause = true }, new U6GovernorConfig());
            Check(pManual.Paused && pManual.DetailReason == "manual_tray_pause", "W9 facade: EvaluatePauseWhenBusy supports configOverride");

            // ValidateAudioOmniArtifact
            var artAir = svc.ValidateAudioOmniArtifact(new M11ArtifactValidationRequest {
                SizeBytes = 485425504L, Sha256 = W9HashOf(reg, "webAI-Official/Parakeet-Air", "Parakeet-Air-Q4_K_M.gguf")
            });
            Check(!artAir.Allowed && artAir.Status == "BLOCK_NC", "W9 facade: ValidateAudioOmniArtifact blocks Parakeet-Air collision");

            var artTdt = svc.ValidateAudioOmniArtifact(new M11ArtifactValidationRequest {
                SizeBytes = 485425504L, Sha256 = W9HashOf(reg, "handy-computer/parakeet-tdt-0.6b-v3-gguf", "parakeet-tdt-0.6b-v3-Q4_K_M.gguf")
            });
            Check(artTdt.Allowed && artTdt.Status == "ALLOW_WITH_CONDITIONS", "W9 facade: ValidateAudioOmniArtifact allows Parakeet TDT v3 collision");

            var artTypo = svc.ValidateAudioOmniArtifact(new M11ArtifactValidationRequest { RepoId = "inclusionAI/LLaDA3.0-Live-GGUF" });
            Check(!artTypo.Allowed && artTypo.Status == "REPO_TYPO_BLOCKED", "W9 facade: ValidateAudioOmniArtifact blocks LLaDA -GGUF typo");

            // ValidateWavPayload
            byte[] wav = M11AudioOmniCompatService.MakeWavBytes(16000, 1, 2, 0.25);
            M11WavInfo wi = svc.ValidateWavPayload(wav);
            Check(wi.SampleRate == 16000 && wi.DataBytes == 8000, "W9 facade: ValidateWavPayload validates clean WAV bytes");

            // Dispose guards on all 6 W9 facade methods
            svc.Dispose();
            Check(W9Throws<ObjectDisposedException>(() => svc.BuildOversightSnapshot(new U2OversightSnapshotRequest())),
                "W9 facade: BuildOversightSnapshot throws after Dispose");
            Check(W9Throws<ObjectDisposedException>(() => svc.EvaluateFitCardAndCommit(new U5FitCardRequest())),
                "W9 facade: EvaluateFitCardAndCommit throws after Dispose");
            Check(W9Throws<ObjectDisposedException>(() => svc.VerifyLanPinAttempt(sess, "c", "u", "n", "p")),
                "W9 facade: VerifyLanPinAttempt throws after Dispose");
            Check(W9Throws<ObjectDisposedException>(() => svc.EvaluatePauseWhenBusy(new U6SystemLoadSample())),
                "W9 facade: EvaluatePauseWhenBusy throws after Dispose");
            Check(W9Throws<ObjectDisposedException>(() => svc.ValidateAudioOmniArtifact(new M11ArtifactValidationRequest())),
                "W9 facade: ValidateAudioOmniArtifact throws after Dispose");
            Check(W9Throws<ObjectDisposedException>(() => svc.ValidateWavPayload(wav)),
                "W9 facade: ValidateWavPayload throws after Dispose");
        } finally {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }
}
