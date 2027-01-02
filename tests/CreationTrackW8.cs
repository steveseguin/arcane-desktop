using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW8Backend()
    {
        // Part 1 — M7 v1.1 Streaming Loop-Breaker & Tier-1 Presets
        CheckTrackW8M7LoopBreakerToolCalls();
        CheckTrackW8M7LoopBreakerStreamingAndReasoning();
        CheckTrackW8M7PreserveThinkingAndConfig();
        CheckTrackW8M7Tier1PresetsAndDrift();
        CheckTrackW8M7SafeRfilenameGuards();

        // Part 2 — K13 Launch Budget, KL Gate & Intel KB 000103639 Disambiguator
        CheckTrackW8K13LaunchBudgetGate();
        CheckTrackW8K13KlDivergenceGate();
        CheckTrackW8K13ContribAndB65Disambiguator();

        // Part 3 — ArcaneWorkbenchServices Facade & Dispose Guards
        CheckTrackW8WorkbenchFacadeAndDispose();
    }

    static bool W8Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static string W8MakeBaseReceiptJson(string overrides = null)
    {
        var baseObj = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["id"] = "rec_base_01",
            ["bucket"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["model"] = "qwen4-35b-a3b",
                ["quant"] = "ud-q4_k_xl",
                ["hardware"] = "1x_b70_linux_native",
                ["ctx_bucket"] = "4k",
                ["temp_mode"] = "T=0",
                ["drafter_class"] = "dflash2",
                ["precision_mode"] = "lossless",
                ["kv_dtype"] = "fp16",
                ["scope"] = "decode_e2e"
            },
            ["silicon_kind"] = "native",
            ["decode_tokens"] = 10L,
            ["prefill_tokens"] = 4L,
            ["decode_launches_per_tok"] = 837L,
            ["prefill_launches_per_tok"] = 412L,
            ["host_sync_calls_per_tok"] = 0L,
            ["gpu_fault_delta"] = 0L,
            ["device_lost_events"] = 0L,
            ["gpu_guard_timed_out"] = false
        };
        if (!string.IsNullOrEmpty(overrides)) {
            var patch = (Dictionary<string, object>)K13StrictJsonParser.Parse(overrides);
            foreach (var kv in patch)
                baseObj[kv.Key] = kv.Value;
        }
        return M7MiniJson.SerializeCanonical(baseObj);
    }

    static string W8MakeBaseManifestJson(
        string tempMode = "T=0",
        string hardware = "1x_b70_linux_native",
        string siliconKind = "native",
        string status = "active",
        long? decodeBudget = 837L,
        long? prefillBudget = 412L,
        long? syncBudget = 0L)
    {
        var entry = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["bucket"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["model"] = "qwen4-35b-a3b",
                ["quant"] = "ud-q4_k_xl",
                ["hardware"] = hardware,
                ["ctx_bucket"] = "4k",
                ["temp_mode"] = tempMode,
                ["drafter_class"] = "dflash2",
                ["precision_mode"] = "lossless",
                ["kv_dtype"] = "fp16",
                ["scope"] = "decode_e2e"
            },
            ["silicon_kind"] = siliconKind,
            ["status"] = status,
            ["decode_launches_per_tok_budget"] = decodeBudget.HasValue ? (object)decodeBudget.Value : null,
            ["prefill_launches_per_tok_budget"] = prefillBudget.HasValue ? (object)prefillBudget.Value : null,
            ["host_sync_calls_per_tok_budget"] = syncBudget.HasValue ? (object)syncBudget.Value : null
        };
        var manifest = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["schema_version"] = K13Constants.LaunchManifestSchemaVersion,
            ["entries"] = new object[] { entry }
        };
        return M7MiniJson.SerializeCanonical(manifest);
    }

    static Dictionary<string, object> W8MakeValidB65SuperObj()
    {
        return new Dictionary<string, object>(StringComparer.Ordinal) {
            ["schema_version"] = K13Constants.ContribTemplateSchemaVersion,
            ["sku"] = "B65 Super",
            ["status"] = "verified",
            ["silicon_kind"] = "native",
            ["is_silicon_verified"] = true,
            ["estimate_source"] = "measured",
            ["os"] = "linux",
            ["driver_version"] = "26.44.40734.8",
            ["commit_sha"] = "b64a87099d",
            ["receipt_sha256"] = new string('a', 64),
            ["gpu_fault_delta"] = 0L,
            ["gpu_guard"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["timeout_s"] = 120L, ["timed_out"] = false },
            ["hardware"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["pci_id"] = "8086:e222",
                ["die"] = "bmg_g31",
                ["xe_core_count"] = 20L,
                ["nominal_vram_gb"] = 32L,
                ["power_limit_w"] = 260L,
                ["subsystem_id"] = "1043:12ab",
                ["firmware_version"] = "20.0.1052",
                ["partner_model"] = "Partner OC 260W"
            },
            ["metrics"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["prefill_tok_s"] = 10000.0,
                ["decode_tok_s"] = 240.0,
                ["fps"] = "N/A"
            }
        };
    }

    static bool W8HasRule(K13Finding[] findings, string ruleId, string level = null)
    {
        if (findings == null) return false;
        return findings.Any(f => f != null && f.RuleId == ruleId && (level == null || f.Level == level));
    }

    // =========================================================================
    // Part 1 — M7 v1.1 Loop-Breaker & Tier-1 Presets
    // =========================================================================

    static void CheckTrackW8M7LoopBreakerToolCalls()
    {
        // A-A-A repeat trips on 3rd consecutive call
        var b1 = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 3 });
        Check(b1.RecordToolCall("read_file", "{\"path\":\"a.py\"}") == null, "W8 M7: 1st identical call allowed");
        Check(b1.RecordToolCall("read_file", "{\"path\":\"a.py\"}") == null, "W8 M7: 2nd identical call allowed");
        var ev1 = b1.RecordToolCall("read_file", "{\"path\":\"a.py\"}");
        Check(ev1 != null && ev1.Triggered, "W8 M7: 3rd identical call triggers");
        Check(ev1 != null && ev1.StopReason == M7StopReason.LoopBreakerToolRepeat, "W8 M7: stop reason is LoopBreakerToolRepeat");
        Check(ev1 != null && ev1.RepeatCount == 3 && ev1.CycleLength == 1 && ev1.StepIndex == 3, "W8 M7: repeat event counters exact");
        Check(ev1 != null && ev1.ToolNameRedacted == "read_file", "W8 M7: safe tool name preserved in telemetry");

        // Volatile key stripping (all 6 keys), key sorting, whitespace collapse, tool case normalization
        var b2 = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 3 });
        Check(b2.RecordToolCall("Read_File", "{\"path\":\"a.py\",\"offset\":0,\"call_id\":\"c1\",\"timestamp\":1,\"ts\":123}") == null,
            "W8 M7: volatile call_id/timestamp/ts call 1");
        Check(b2.RecordToolCall("read_file", "{\"offset\":0,\"path\":\"  a.py  \",\"request_id\":\"r2\",\"nonce\":\"xyz\"}") == null,
            "W8 M7: volatile request_id/nonce + reordered keys + ws call 2");
        var ev2 = b2.RecordToolCall("read_file", "{\"offset\":0,\"path\":\"a.py\",\"trace_id\":\"t3\"}");
        Check(ev2 != null && ev2.StopReason == M7StopReason.LoopBreakerToolRepeat,
            "W8 M7: trace_id stripped and near-identical 3rd call trips repeat");

        // Business "id" key MUST NOT be stripped
        var b3 = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 3 });
        Check(b3.RecordToolCall("get_user", "{\"id\":1}") == null, "W8 M7: get_user id=1 allowed");
        Check(b3.RecordToolCall("get_user", "{\"id\":2}") == null, "W8 M7: get_user id=2 allowed");
        Check(b3.RecordToolCall("get_user", "{\"id\":3}") == null && !b3.Triggered, "W8 M7: business id key preserved (no false repeat)");

        // Muse Glimmer 1.5 preset stops A-B-A-B immediately (max_tool_cycle_repeats=2)
        var museCfg = M7LoopBreakerConfig.ForPresetId("muse-glimmer-1.5-30b");
        Check(museCfg.MaxToolCycleRepeats == 2, "W8 M7: muse-glimmer-1.5-30b pins max_tool_cycle_repeats=2");
        var bMuse = new M7StreamingLoopBreaker(museCfg);
        Check(bMuse.RecordToolCall("search", "{\"q\":\"foo\"}") == null, "W8 M7: muse cycle step 1");
        Check(bMuse.RecordToolCall("open_url", "{\"u\":\"https://example.com\"}") == null, "W8 M7: muse cycle step 2");
        Check(bMuse.RecordToolCall("search", "{\"q\":\"foo\"}") == null, "W8 M7: muse cycle step 3");
        var evMuse = bMuse.RecordToolCall("open_url", "{\"u\":\"https://example.com\"}");
        Check(evMuse != null && evMuse.StopReason == M7StopReason.LoopBreakerToolCycle &&
            evMuse.CycleLength == 2 && evMuse.RepeatCount == 2,
            "W8 M7: muse A-B-A-B stops immediately with cycle_length=2 repeat_count=2");

        // General default allows A-B-A-B and trips 3rd cycle
        var bGen = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolCycleRepeats = 3 });
        Check(bGen.RecordToolCall("read_file", "{\"path\":\"x\"}") == null &&
            bGen.RecordToolCall("grep", "{\"q\":\"y\"}") == null &&
            bGen.RecordToolCall("read_file", "{\"path\":\"x\"}") == null &&
            bGen.RecordToolCall("grep", "{\"q\":\"y\"}") == null,
            "W8 M7: general default allows single A-B-A-B");
        Check(bGen.RecordToolCall("read_file", "{\"path\":\"x\"}") == null, "W8 M7: general default allows 3rd cycle A");
        var evGen = bGen.RecordToolCall("grep", "{\"q\":\"y\"}");
        Check(evGen != null && evGen.StopReason == M7StopReason.LoopBreakerToolCycle &&
            evGen.CycleLength == 2 && evGen.RepeatCount == 3,
            "W8 M7: general default trips on 3rd A-B cycle");

        // 3-step A-B-C-A-B-C cycle
        var bAbc = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolCycleRepeats = 2, MaxCycleLen = 4, ToolWindowSize = 16 });
        bAbc.RecordToolCall("a", "{\"i\":1}");
        bAbc.RecordToolCall("b", "{\"i\":2}");
        bAbc.RecordToolCall("c", "{\"i\":3}");
        bAbc.RecordToolCall("a", "{\"i\":1}");
        bAbc.RecordToolCall("b", "{\"i\":2}");
        var evAbc = bAbc.RecordToolCall("c", "{\"i\":3}");
        Check(evAbc != null && evAbc.StopReason == M7StopReason.LoopBreakerToolCycle && evAbc.CycleLength == 3,
            "W8 M7: 3-step A-B-C-A-B-C cycle detected");

        // Degenerate A-A-A-A reports repeat, NOT cycle
        var bDeg = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 4, MaxToolCycleRepeats = 2 });
        Check(bDeg.RecordToolCall("ping", "{}") == null &&
            bDeg.RecordToolCall("ping", "{}") == null &&
            bDeg.RecordToolCall("ping", "{}") == null,
            "W8 M7: degenerate A-A-A allowed when max_tool_repeats=4");
        var evDeg = bDeg.RecordToolCall("ping", "{}");
        Check(evDeg != null && evDeg.StopReason == M7StopReason.LoopBreakerToolRepeat && evDeg.CycleLength == 1,
            "W8 M7: degenerate A-A-A-A reports LoopBreakerToolRepeat not cycle");

        // Legitimate repeated reads reset by interleave
        var bLeg = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 4 });
        Check(bLeg.RecordToolCall("read_file", "{\"path\":\"status.log\"}") == null &&
            bLeg.RecordToolCall("read_file", "{\"path\":\"status.log\"}") == null &&
            bLeg.RecordToolCall("read_file", "{\"path\":\"status.log\"}") == null &&
            bLeg.RecordToolCall("read_file", "{\"path\":\"other.log\"}") == null &&
            bLeg.RecordToolCall("read_file", "{\"path\":\"status.log\"}") == null &&
            !bLeg.Triggered,
            "W8 M7: legitimate repeated reads with interleave do not trigger");

        // Deeply nested adversarial JSON does not crash or overflow stack
        var bDeep = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2, MaxJsonDepth = 8 });
        string deep = new string('[', 250) + "1" + new string(']', 250);
        Check(bDeep.RecordToolCall("bad_tool", deep) == null, "W8 M7: deep JSON call 1 survives");
        var evDeep = bDeep.RecordToolCall("bad_tool", deep);
        Check(evDeep != null && evDeep.StopReason == M7StopReason.LoopBreakerToolRepeat, "W8 M7: deep JSON call 2 trips cleanly");

        // OpenAI parallel delta slots interleaved 1 byte at a time UTF-8
        var bPar = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 3 });
        byte[] p0 = Encoding.UTF8.GetBytes("{\"q\":\"caf\u00e9 \u4e2d\u6587 \U0001F680\"}");
        byte[] p1 = Encoding.UTF8.GetBytes("{\"q\":\"diff\"}");
        bPar.FeedToolCallDeltaBytes(0, "search_docs", Array.Empty<byte>());
        foreach (byte bb in p0) bPar.FeedToolCallDeltaBytes(0, null, new[] { bb });
        bPar.FeedToolCallDeltaBytes(1, "other_tool", Array.Empty<byte>());
        foreach (byte bb in p1) bPar.FeedToolCallDeltaBytes(1, null, new[] { bb });
        Check(bPar.FinalizeToolCalls() == null, "W8 M7: parallel delta round 1 allowed");

        M7LoopBreakerEvent evPar = null;
        for (int step = 0; step < 3; step++) {
            byte[] raw = Encoding.UTF8.GetBytes("{\"q\": \"caf\u00e9 \u4e2d\u6587 \U0001F680\"}");
            bPar.FeedToolCallDeltaBytes(0, "search_docs", Array.Empty<byte>());
            foreach (byte bb in raw) bPar.FeedToolCallDeltaBytes(0, null, new[] { bb });
            evPar = bPar.FinalizeToolCall(0);
            if (step < 2) Check(evPar == null, "W8 M7: 1-byte UTF-8 delta repeat step " + (step + 1) + " allowed");
        }
        Check(evPar != null && evPar.StopReason == M7StopReason.LoopBreakerToolRepeat,
            "W8 M7: 1-byte UTF-8 parallel delta triggers repeat on 3rd consecutive call");

        // Tool byte overflow hashes deterministically without unbounded memory
        var bOvf = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2, MaxToolBytes = 128 });
        string bigArg = new string('z', 500);
        bOvf.FeedToolCallDelta(0, "big_tool", bigArg);
        Check(bOvf.GetMemoryStats().InflightChars <= 128, "W8 M7: overflowed delta clears buffer within MaxToolBytes");
        Check(bOvf.FinalizeToolCall(0) == null, "W8 M7: overflow call 1 allowed");
        bOvf.FeedToolCallDelta(0, "big_tool", bigArg);
        var evOvf = bOvf.FinalizeToolCall(0);
        Check(evOvf != null && evOvf.StopReason == M7StopReason.LoopBreakerToolRepeat,
            "W8 M7: overflowed identical tool calls trigger repeat");

        // Inflight slot cap evicts oldest LRU
        var bSlots = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxInflightToolCalls = 3 });
        for (int idx = 0; idx < 10; idx++)
            bSlots.FeedToolCallDelta(idx, "t" + idx, "{\"a\":1}");
        Check(bSlots.GetMemoryStats().InflightSlots == 3, "W8 M7: inflight slots capped at MaxInflightToolCalls=3");
    }

    static void CheckTrackW8M7LoopBreakerStreamingAndReasoning()
    {
        // <think> n-gram loop with 1-byte UTF-8 chunking
        var b1 = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { ReasoningNgramSize = 6, ReasoningNgramRepeatThreshold = 4 });
        byte[] raw = Encoding.UTF8.GetBytes("<think>" + string.Concat(Enumerable.Repeat("Let me double check caf\u00e9 \U0001F680 again. ", 8)) + "</think>");
        M7LoopBreakerEvent ev1 = null;
        for (int i = 0; i < raw.Length; i++) {
            ev1 = b1.FeedBytes(new[] { raw[i] });
            if (ev1 != null) break;
        }
        Check(ev1 != null && ev1.StopReason == M7StopReason.LoopBreakerReasoningRepeat && ev1.RepeatCount >= 4,
            "W8 M7: <think> 1-byte UTF-8 n-gram loop detected");

        // CJK no-space loop
        var bCjk = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { ReasoningNgramSize = 6, ReasoningNgramRepeatThreshold = 4 });
        var evCjk = bCjk.FeedBytes(Encoding.UTF8.GetBytes("<think>" + string.Concat(Enumerable.Repeat("\u6211\u60f3\u91cd\u65b0\u68c0\u67e5\u8fd9\u4e2a\u95ee\u9898", 8)) + "</think>"));
        Check(evCjk != null && evCjk.StopReason == M7StopReason.LoopBreakerReasoningRepeat,
            "W8 M7: CJK no-space reasoning loop detected");

        // Unbroken single-char loop
        var bChr = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { ReasoningNgramSize = 4, ReasoningNgramRepeatThreshold = 4, MaxTokenChars = 16 });
        var evChr = bChr.FeedText("<think>" + new string('a', 500) + "</think>");
        Check(evChr != null && evChr.StopReason == M7StopReason.LoopBreakerReasoningRepeat,
            "W8 M7: unbroken single-char reasoning loop detected");

        // Legitimate reasoning does not false-trip
        var bLeg = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { ReasoningNgramSize = 8, ReasoningNgramRepeatThreshold = 5 });
        string legit = "<think>First let us inspect the function signature and argument types. " +
            "Second let us trace boundary conditions when input length is zero or one. " +
            "Third let us verify that UTF-8 multi-byte sequences stay aligned across chunks. " +
            "Wait, let us check the next case. That matches expected output, so we can proceed to respond clearly.</think>Done!";
        Check(bLeg.FeedText(legit) == null && bLeg.Flush() == null, "W8 M7: legitimate reasoning does not false-trip");

        // Explicit FeedReasoningDelta supporting Gemma 4 <|channel|>thought
        var bGem = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { ReasoningNgramSize = 6, ReasoningNgramRepeatThreshold = 4 });
        var evGem = bGem.FeedReasoningDelta("<|channel|>thought\n" + string.Concat(Enumerable.Repeat("rechecking the same hypothesis step now ", 8)) + "<channel|>");
        Check(evGem != null && evGem.StopReason == M7StopReason.LoopBreakerReasoningRepeat,
            "W8 M7: FeedReasoningDelta handles Gemma 4 <|channel|>thought marker");

        // FeedText streaming FSM parses Gemma 4 <|channel|>thought ... <channel|> split 1 char at a time
        var bGemS = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { ReasoningNgramSize = 6, ReasoningNgramRepeatThreshold = 4 });
        string gStream = "prefix <|channel|>thought\n" + string.Concat(Enumerable.Repeat("verify again the exact same token ", 8)) + "<channel|>answer";
        M7LoopBreakerEvent evGemS = null;
        for (int i = 0; i < gStream.Length; i++) {
            evGemS = bGemS.FeedText(gStream[i].ToString());
            if (evGemS != null) break;
        }
        Check(evGemS != null && evGemS.StopReason == M7StopReason.LoopBreakerReasoningRepeat,
            "W8 M7: FeedText FSM parses Gemma 4 <|channel|>thought across 1-char splits");

        // XML <TOOL_CALL> case-insensitive tags + 1-byte UTF-8 splits
        var bXml = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 3 });
        byte[] xmlBytes = Encoding.UTF8.GetBytes(
            "Hello! <TOOL_CALL>{\"name\":\"read_file\",\"arguments\":{\"path\":\"notes.md\"}}</TOOL_CALL>" +
            " mid <tool_call>{\"arguments\":{\"path\":\" notes.md \"},\"name\":\"read_file\"}</tool_call>" +
            "<tool_call>{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\"notes.md\\\"}\"}</tool_call>");
        M7LoopBreakerEvent evXml = null;
        for (int i = 0; i < xmlBytes.Length; i++) {
            evXml = bXml.FeedBytes(new[] { xmlBytes[i] });
            if (evXml != null) break;
        }
        Check(evXml != null && evXml.StopReason == M7StopReason.LoopBreakerToolRepeat,
            "W8 M7: XML case-insensitive <TOOL_CALL> 1-byte stream triggers repeat");

        // <tool_call> inside <think> is ignored
        var bIgn = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2 });
        Check(bIgn.FeedText("<think><tool_call>{\"name\":\"rm\",\"arguments\":{\"p\":\"/\"}}</tool_call><tool_call>{\"name\":\"rm\",\"arguments\":{\"p\":\"/\"}}</tool_call></think>safe") == null &&
            bIgn.Flush() == null,
            "W8 M7: <tool_call> literals inside <think> ignored");

        // Invalid UTF-8 bytes handled safely
        var bBad = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2 });
        byte[] badBytes = new byte[] { (byte)'<', (byte)'t', (byte)'h', (byte)'i', (byte)'n', (byte)'k', (byte)'>', 0xFF, 0xFE, 0xC3, (byte)'<', (byte)'/', (byte)'t', (byte)'h', (byte)'i', (byte)'n', (byte)'k', (byte)'>', 0x80 };
        Check(bBad.FeedBytes(badBytes) == null && bBad.Flush() == null, "W8 M7: invalid UTF-8 bytes replaced safely");

        // False tag prefix <<th<think>
        var bFtp = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2 });
        var evFtp = bFtp.FeedText("<<th<think>" + string.Concat(Enumerable.Repeat("repeat one two three four five six seven eight ", 7)) + "</think>");
        Check(evFtp != null && evFtp.StopReason == M7StopReason.LoopBreakerReasoningRepeat,
            "W8 M7: false tag prefix <<th<think> handled cleanly");

        // Telemetry redaction (no secrets, no raw prompt, no raw request_id)
        const string secretTok = "sk-SUPERSECRET-TOKEN-99999";
        const string secretPrompt = "TOP_SECRET_USER_PROMPT_XYZ";
        string badTool = "evil_tool\n" + secretTok;
        var bRed = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2 }, "req-" + secretTok);
        bRed.FeedText("<think>" + secretPrompt + "</think>");
        bRed.RecordToolCall(badTool, "{\"api_key\":\"" + secretTok + "\",\"prompt\":\"" + secretPrompt + "\"}");
        var evRed = bRed.RecordToolCall(badTool, "{\"api_key\":\"" + secretTok + "\",\"prompt\":\"" + secretPrompt + "\"}");
        string blob = evRed != null ? M7MiniJson.SerializeCanonical(evRed.ToTelemetryDictionary()) : "";
        Check(evRed != null && !blob.Contains(secretTok) && !blob.Contains(secretPrompt) &&
            evRed.ToolNameRedacted == "<redacted_tool>" &&
            evRed.RequestRef.StartsWith("req_", StringComparison.Ordinal) && evRed.RequestRef.Length == 16 &&
            evRed.TelemetrySig.Length == 12,
            "W8 M7: telemetry strictly redacts secrets, prompts, raw request_id, and unsafe tool names");

        // Secret prefixes sanitized
        foreach (string pfx in new[] { "sk-abc", "ghp_abc", "hf_abc", "glpat-abc", "xoxb-abc", "AKIA1234" })
            Check(M7StreamingLoopBreaker.SanitizeToolName(pfx) == "<redacted_tool>", "W8 M7: SanitizeToolName redacts " + pfx);
        Check(M7StreamingLoopBreaker.SanitizeToolName("read_file") == "read_file", "W8 M7: SanitizeToolName preserves read_file");

        // Reset rotates 16-byte CSPRNG HMAC salt & clears state
        var bRst = new M7StreamingLoopBreaker(new M7LoopBreakerConfig { MaxToolRepeats = 2 }, "same-req");
        bRst.RecordToolCall("read_file", "{\"path\":\"a.py\"}");
        var rst1 = bRst.RecordToolCall("read_file", "{\"path\":\"a.py\"}");
        string sig1 = rst1.TelemetrySig;
        string ref1 = rst1.RequestRef;
        bRst.Reset("same-req");
        Check(!bRst.Triggered && bRst.GetMemoryStats().ToolWindowLen == 0, "W8 M7: Reset clears triggered state & window");
        bRst.RecordToolCall("read_file", "{\"path\":\"a.py\"}");
        var rst2 = bRst.RecordToolCall("read_file", "{\"path\":\"a.py\"}");
        Check(rst2.TelemetrySig != sig1 && rst2.RequestRef != ref1,
            "W8 M7: Reset rotates fresh 16-byte CSPRNG HMAC salt (sig and request_ref differ)");

        // Bounded memory proof
        var memCfg = new M7LoopBreakerConfig { ToolWindowSize = 16, ReasoningWindowNgrams = 64, MaxToolBytes = 256, MaxTokenChars = 16 };
        var bMem = new M7StreamingLoopBreaker(memCfg);
        for (int i = 0; i < 500; i++)
            bMem.RecordToolCall("read_file", "{\"path\":\"file_" + i + ".py\"}");
        var tokSb = new StringBuilder();
        for (int i = 0; i < 5000; i++) tokSb.Append("tok").Append(i).Append("x ");
        bMem.FeedReasoningDelta(tokSb.ToString());
        bMem.FeedText("<tool_call>" + new string('x', 204800));
        var st = bMem.GetMemoryStats();
        Check(st.ToolWindowLen <= 16 && st.NgramMapLen <= 64 && st.NgramRingLen <= memCfg.ReasoningNgramSize &&
            st.ToolBufChars <= 256 && st.TokBufChars <= 16 && st.PendingTagChars <= 18,
            "W8 M7: bounded memory holds under 500 calls, 5000 tokens, and 200 KiB unclosed <tool_call>");

        // Wire values
        Check(M7Constants.ToWireValue(M7StopReason.None) == "none" &&
            M7Constants.ToWireValue(M7StopReason.LoopBreakerToolRepeat) == "loop_breaker_tool_repeat" &&
            M7Constants.ToWireValue(M7StopReason.LoopBreakerToolCycle) == "loop_breaker_tool_cycle" &&
            M7Constants.ToWireValue(M7StopReason.LoopBreakerReasoningRepeat) == "loop_breaker_reasoning_repeat",
            "W8 M7: stop reason wire values match M7 v1.1 verbatim");
    }

    static void CheckTrackW8M7PreserveThinkingAndConfig()
    {
        var r1 = M7StreamingLoopBreaker.EnforcePreserveThinking(new Dictionary<string, object>());
        Check(r1.PreserveThinking && r1.Warnings.Any(w => w.Contains("Gemma 4")),
            "W8 M7: missing preserve_thinking defaults true with Gemma 4 warning");

        var r2 = M7StreamingLoopBreaker.EnforcePreserveThinking(new Dictionary<string, object> { ["preserve_thinking"] = null });
        Check(r2.PreserveThinking && r2.Warnings.Length > 0, "W8 M7: null preserve_thinking overridden to true");

        var r3 = M7StreamingLoopBreaker.EnforcePreserveThinking(new Dictionary<string, object> { ["preserve_thinking"] = false });
        Check(r3.PreserveThinking && r3.Warnings.Any(w => w.Contains("overridden")),
            "W8 M7: false preserve_thinking overridden to true by default");

        var r4 = M7StreamingLoopBreaker.EnforcePreserveThinking(
            new Dictionary<string, object> { ["preserve_thinking"] = false }, allowUnsafeSkipThinking: true);
        Check(!r4.PreserveThinking && r4.Warnings.Any(w => w.Contains("WARNING")),
            "W8 M7: allowUnsafeSkipThinking=true permits false with WARNING");

        var r5 = M7StreamingLoopBreaker.EnforcePreserveThinking(new Dictionary<string, object> { ["preserve_thinking"] = true });
        Check(r5.PreserveThinking && r5.Warnings.Length == 0, "W8 M7: explicit true produces zero warnings");

        Check(M7Constants.PreserveThinkingPolicyNote.Contains("preserve_thinking=True"),
            "W8 M7: policy note mentions preserve_thinking=True");

        // Config validation bounds
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { MaxToolRepeats = 1 }.Validate()), "W8 M7: MaxToolRepeats<2 rejected");
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { MaxCycleLen = 9 }.Validate()), "W8 M7: MaxCycleLen>8 rejected");
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { ToolWindowSize = 8, MaxCycleLen = 4, MaxToolCycleRepeats = 3 }.Validate()),
            "W8 M7: undersized ToolWindowSize rejected");
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { ToolWindowSize = 300 }.Validate()), "W8 M7: ToolWindowSize>256 rejected");
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { MaxJsonDepth = 1 }.Validate()), "W8 M7: MaxJsonDepth<2 rejected");
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { MaxInflightToolCalls = 0 }.Validate()), "W8 M7: MaxInflightToolCalls<1 rejected");
        Check(W8Throws<ArgumentOutOfRangeException>(() => new M7LoopBreakerConfig { ReasoningWindowNgrams = 8 }.Validate()), "W8 M7: ReasoningWindowNgrams<16 rejected");
    }

    static void CheckTrackW8M7Tier1PresetsAndDrift()
    {
        var manifest = M7Tier1PresetVerifier.GetBuiltInManifest();
        var ok = M7Tier1PresetVerifier.VerifyManifestOffline(manifest);
        Check(ok.Passed && ok.Errors.Length == 0,
            "W8 M7: built-in manifest passes offline verifier (" + string.Join("; ", ok.Errors) + ")");
        Check(ok.PresetCount == 9 && ok.RepoCount == 21 && ok.FileCount == 68,
            "W8 M7: manifest contains 9 presets / 21 repos / 68 file pins");

        // Gemma 4 audio-in boundary
        foreach (string id in M7Constants.Gemma4AudioAllowedIds) {
            var p = manifest.Presets.First(x => x.Id == id);
            Check(p.Modalities.AudioIn && !p.Modalities.AudioOut && p.Modalities.ConfigHasNonNullAudioConfig,
                "W8 M7: Gemma 4 audio_in=true audio_out=false on " + id);
        }
        foreach (string id in M7Constants.Gemma4AudioForbiddenIds) {
            var p = manifest.Presets.First(x => x.Id == id);
            Check(!p.Modalities.AudioIn && !p.Modalities.AudioOut && !p.Modalities.ConfigHasNonNullAudioConfig,
                "W8 M7: Gemma 4 audio_in=false audio_out=false on " + id);
        }

        // Exact pinned byte sizes & policies
        var g26 = manifest.Presets.First(x => x.Id == "gemma4-26b-a4b-it");
        Check(g26.Repos.First(r => r.Role == "qat_unsloth").Files.First(f => f.Role == "weights").Bytes == 14249047104L &&
            g26.Repos.First(r => r.Role == "qat_google").Files.First(f => f.Role == "weights").Bytes == 14439363584L &&
            g26.Repos.First(r => r.Role == "qat_unsloth").Files.First(f => f.Role == "drafter").Bytes == 251939328L,
            "W8 M7: Gemma 4 26B QAT UD-Q4_K_XL vs google Q4_0 and MTP=251,939,328 B pinned");

        var glm = manifest.Presets.First(x => x.Id == "glm-4.7-flash");
        Check(glm.EngineArch == "deepseek2" && glm.EngineArchAliases.Contains("glm4moelite") &&
            glm.Sampling.Temperature == 1.0 && glm.Sampling.RepeatPenalty == 1.0 &&
            glm.Repos[0].Files[0].Bytes == 17520169312L && glm.License.EffectiveLicense == "MIT",
            "W8 M7: glm-4.7-flash deepseek2 alias, sampling, MIT, and exact byte size pinned");

        var orn = manifest.Presets.First(x => x.Id == "ornith-1.5-35b-a3b");
        Check(orn.EngineArch == "qwen35moe" && orn.Repos[0].Files[0].Rfilename == "Ornith-1.5-35B-Q4_K_M.gguf" &&
            orn.Repos[0].Files[0].Bytes == 21713463040L &&
            manifest.UnverifiedEndpoints.Any(u => u.HttpStatus == 404 && u.AuditLabel == "[UNVERIFIED]" && u.Url == M7Constants.OrnithUnverifiedLicenseUrl),
            "W8 M7: ornith-1.5-35b-a3b qwen35moe, filename, and LICENSE 404 [UNVERIFIED] pinned");

        var muse = manifest.Presets.First(x => x.Id == "muse-glimmer-1.5-30b");
        Check(muse.LoopBreaker.Enabled && muse.LoopBreaker.MaxToolCycleRepeats == 2 &&
            muse.License.UsagePolicyFile == "USAGE_POLICY.md" && muse.Repos[0].Files[0].Bytes == 15686273440L,
            "W8 M7: muse-glimmer-1.5-30b cycle=2, USAGE_POLICY.md, and exact byte size pinned");

        var qfn = manifest.Presets.First(x => x.Id == "qwen3.8-flash-next");
        Check(qfn.License.EffectiveLicense == "qwen-community-1.0" && qfn.License.CardLicenseName == "qwen-community-1.0",
            "W8 M7: qwen3.8-flash-next qwen-community-1.0 license pinned");

        // All unverified SKUs strictly N/A
        bool allNa = manifest.Presets.All(p => p.SkuMeasurements.Count == 11 &&
            p.SkuMeasurements.Values.All(row => !row.IsSiliconVerified &&
                Equals(row.BalancedTokS, "N/A") && Equals(row.LosslessTokS, "N/A") && Equals(row.PrefillTokS, "N/A")));
        Check(allNa, "W8 M7: all 9x11 unverified SKU measurement cells strictly 'N/A'");

        // 19 negative offline drift cases (each mutates a fresh manifest copy)
        var negCases = new KeyValuePair<string, Action<M7PresetManifest>>[] {
            new KeyValuePair<string, Action<M7PresetManifest>>("bad_schema", m => m.SchemaVersion = "bogus.v0"),
            new KeyValuePair<string, Action<M7PresetManifest>>("global_pt_false", m => m.PreserveThinkingDefault = false),
            new KeyValuePair<string, Action<M7PresetManifest>>("gemma26b_audio_true", m => m.Presets.First(p => p.Id == "gemma4-26b-a4b-it").Modalities.AudioIn = true),
            new KeyValuePair<string, Action<M7PresetManifest>>("gemma31b_audio_true", m => m.Presets.First(p => p.Id == "gemma4-31b-it").Modalities.AudioIn = true),
            new KeyValuePair<string, Action<M7PresetManifest>>("gemma26b_audio_cfg_conflict", m => m.Presets.First(p => p.Id == "gemma4-26b-a4b-it").Modalities.ConfigHasNonNullAudioConfig = true),
            new KeyValuePair<string, Action<M7PresetManifest>>("gemma12b_audio_out_true", m => m.Presets.First(p => p.Id == "gemma4-12b-it").Modalities.AudioOut = true),
            new KeyValuePair<string, Action<M7PresetManifest>>("qwen_fake_apache", m => m.Presets.First(p => p.Id == "qwen3.8-flash-next").License.EffectiveLicense = "Apache-2.0"),
            new KeyValuePair<string, Action<M7PresetManifest>>("glm_temp_drift", m => m.Presets.First(p => p.Id == "glm-4.7-flash").Sampling.Temperature = 0.6),
            new KeyValuePair<string, Action<M7PresetManifest>>("glm_rp_drift", m => m.Presets.First(p => p.Id == "glm-4.7-flash").Sampling.RepeatPenalty = 1.1),
            new KeyValuePair<string, Action<M7PresetManifest>>("muse_lb_off", m => m.Presets.First(p => p.Id == "muse-glimmer-1.5-30b").LoopBreaker.Enabled = false),
            new KeyValuePair<string, Action<M7PresetManifest>>("muse_cycle_3", m => m.Presets.First(p => p.Id == "muse-glimmer-1.5-30b").LoopBreaker.MaxToolCycleRepeats = 3),
            new KeyValuePair<string, Action<M7PresetManifest>>("muse_missing_usage", m => m.Presets.First(p => p.Id == "muse-glimmer-1.5-30b").License.UsagePolicyFile = null),
            new KeyValuePair<string, Action<M7PresetManifest>>("fake_unverified_speed", m => m.Presets.First(p => p.Id == "gemma4-26b-a4b-it").SkuMeasurements["b70_32gb"].BalancedTokS = 145.39),
            new KeyValuePair<string, Action<M7PresetManifest>>("verified_no_receipt", m => { var row = m.Presets.First(p => p.Id == "gemma4-26b-a4b-it").SkuMeasurements["b70_32gb"]; row.IsSiliconVerified = true; row.ReceiptRef = null; }),
            new KeyValuePair<string, Action<M7PresetManifest>>("bad_sha256", m => m.Presets.First(p => p.Id == "glm-4.7-flash").Repos[0].Files[0].Sha256 = "deadbeef"),
            new KeyValuePair<string, Action<M7PresetManifest>>("bad_gib_math", m => m.Presets.First(p => p.Id == "glm-4.7-flash").Repos[0].Files[0].Gib = 1.2345),
            new KeyValuePair<string, Action<M7PresetManifest>>("bad_commit_sha", m => m.Presets.First(p => p.Id == "ornith-1.5-35b-a3b").Repos[0].CommitSha = "abc123"),
            new KeyValuePair<string, Action<M7PresetManifest>>("bad_autofetch", m => m.Presets.First(p => p.Id == "ornith-1.5-35b-a3b").AutoFetch[0].Rfilename = "nonexistent.gguf"),
            new KeyValuePair<string, Action<M7PresetManifest>>("gguf_arch_drift", m => m.Presets.First(p => p.Id == "glm-4.7-flash").Repos[0].GgufArchObserved = "llama"),
            new KeyValuePair<string, Action<M7PresetManifest>>("preset_pt_false", m => m.Presets.First(p => p.Id == "gemma4-e2b-it").Sampling.PreserveThinking = false),
            new KeyValuePair<string, Action<M7PresetManifest>>("missing_qwen_flash_next", m => m.Presets = m.Presets.Where(p => p.Id != "qwen3.8-flash-next").ToArray())
        };
        foreach (var nc in negCases) {
            var copy = M7Tier1PresetVerifier.GetBuiltInManifest();
            nc.Value(copy);
            var res = M7Tier1PresetVerifier.VerifyManifestOffline(copy);
            Check(!res.Passed && res.Errors.Length > 0, "W8 M7 drift rejected: " + nc.Key);
        }
    }

    static void CheckTrackW8M7SafeRfilenameGuards()
    {
        string[] badNames = {
            @"..\..\evil.gguf", @"\evil.gguf", @"C:\evil.gguf", "C:evil.gguf", @"sub\..\evil.gguf",
            "NUL", "nul", "CON.gguf", "sub/CON.gguf", "a:b.gguf", "aux", "PRN.txt",
            "COM1.gguf", "com9", "COM1 .gguf", "LPT1.gguf", "lpt9.bin",
            "sub/foo.", "sub/foo ", " lead.gguf", "trail.gguf ", "/abs.gguf", "dir/",
            "a//b.gguf", "a/./b.gguf", "a/../b.gguf", "bad\0name.gguf", "bad\nname.gguf",
            "bad<name>.gguf", "a|b.gguf", ""
        };
        foreach (string bad in badNames) {
            Check(!M7Tier1PresetVerifier.IsSafeRfilename(bad),
                "W8 M7: unsafe rfilename rejected: " + bad.Replace("\0", "\\0").Replace("\n", "\\n"));
        }
        string[] goodNames = {
            "MTP/mtp-gemma-4-26B-A4B-it-Q4_0.gguf",
            "CONFIG.json",
            "auxiliary.gguf",
            "COM10.gguf",
            "caf\u00e9_\u4e2d\u6587_\U0001F680.gguf"
        };
        foreach (string good in goodNames) {
            Check(M7Tier1PresetVerifier.IsSafeRfilename(good), "W8 M7: valid rfilename allowed: " + good);
        }
    }

    // =========================================================================
    // Part 2 — K13 Launch Budget, KL Gate & Intel KB 000103639 Disambiguator
    // =========================================================================

    static void CheckTrackW8K13LaunchBudgetGate()
    {
        string manifest = W8MakeBaseManifestJson();
        var ok = K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson(), manifest);
        Check(ok.Passed && ok.PassedCount == 1 && ok.SarifJson.Contains("\"version\":\"2.1.0\"") && ok.SarifJson.Contains("k13_launch_budget"),
            "W8 K13: valid baseline JSON receipt passes with SARIF v2.1.0");

        // T>0 pass + slug injection rejected
        string manT1 = W8MakeBaseManifestJson(tempMode: "T>0");
        string recT1 = W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T>0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"},\"temperature\":0.7}");
        Check(K13LaunchBudgetEvaluator.EvaluateJson(recT1, manT1).Passed, "W8 K13: T>0 with temperature=0.7 passes");
        string badSlug = W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"bad>model\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"}}");
        Check(!K13LaunchBudgetEvaluator.EvaluateJson(badSlug, manifest).Passed &&
            W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(badSlug, manifest).Findings, "LCH002"),
            "W8 K13: '>' forbidden in non-temp_mode slug");

        // +1 decode & +1 prefill launch regression (LCH001)
        var regDec = K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"decode_launches_per_tok\":838}"), manifest);
        Check(!regDec.Passed && W8HasRule(regDec.Findings, "LCH001"), "W8 K13: +1 decode launch regression blocked (LCH001)");
        var regPre = K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"prefill_launches_per_tok\":413}"), manifest);
        Check(!regPre.Passed && W8HasRule(regPre.Findings, "LCH001"), "W8 K13: +1 prefill launch regression blocked (LCH001)");

        // Event trace JSON + +1 launch + host sync
        string evManifest = W8MakeBaseManifestJson(decodeBudget: 3L, prefillBudget: 2L, syncBudget: 0L);
        string evOkJson = "{\"id\":\"ev_ok\",\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"}," +
            "\"silicon_kind\":\"native\",\"decode_tokens\":1,\"prefill_tokens\":1,\"gpu_fault_delta\":0,\"gpu_guard_timed_out\":false,\"events\":[" +
            "{\"phase\":\"decode\",\"api\":\"zeCommandListAppendLaunchKernel\",\"duration_us\":1.2}," +
            "{\"phase\":\"decode\",\"api\":\"zeCommandListAppendLaunchKernel\",\"duration_us\":1.1}," +
            "{\"phase\":\"decode\",\"api\":\"zeCommandListAppendLaunchKernel\",\"duration_us\":1.0}," +
            "{\"phase\":\"decode\",\"api\":\"zeCommandListImmediateAppendCommandListsExp\",\"duration_us\":0.4}," +
            "{\"phase\":\"prefill\",\"api\":\"sycl_kernel_launch\",\"duration_us\":2.0}," +
            "{\"phase\":\"prefill\",\"api\":\"sycl_kernel_launch\",\"duration_us\":2.0}]}";
        Check(K13LaunchBudgetEvaluator.EvaluateJson(evOkJson, evManifest).Passed, "W8 K13: event trace exact launch counts pass");
        string evBadJson = evOkJson.Replace("]}", ",{\"phase\":\"decode\",\"api\":\"zeCommandListAppendLaunchKernel\",\"duration_us\":0.9},{\"phase\":\"decode\",\"api\":\"zeCommandQueueSynchronize\",\"duration_us\":12.0}]}");
        var evBad = K13LaunchBudgetEvaluator.EvaluateJson(evBadJson, evManifest);
        Check(!evBad.Passed && W8HasRule(evBad.Findings, "LCH001") &&
            evBad.Findings.Any(f => f.Message.Contains("decode_launches_per_tok")) &&
            evBad.Findings.Any(f => f.Message.Contains("host_sync_calls_per_tok")),
            "W8 K13: injected +1 decode launch & blocking host sync caught (LCH001)");

        // CSV event trace & aggregated CSV & ragged/NaN CSV
        string baseCsv = "model,quant,hardware,ctx_bucket,temp_mode,drafter_class,precision_mode,kv_dtype,scope,silicon_kind,decode_launches_per_tok,prefill_launches_per_tok,host_sync_calls_per_tok,gpu_fault_delta,gpu_guard_timed_out\n" +
            "qwen4-35b-a3b,ud-q4_k_xl,1x_b70_linux_native,4k,T=0,dflash2,lossless,fp16,decode_e2e,native,3,2,0,0,false\n";
        string evCsv = "phase,api,kernel,duration_us\n" +
            "decode,zeCommandListAppendLaunchKernel,k1,1.0\n" +
            "decode,zeCommandListAppendLaunchKernel,k2,1.1\n" +
            "decode,zeCommandListAppendLaunchKernel,k3,0.9\n" +
            "prefill,zeCommandListAppendLaunchKernel,p1,2.0\n" +
            "prefill,zeCommandListAppendLaunchKernel,p2,2.1\n";
        string metaJson = "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"},\"silicon_kind\":\"native\",\"decode_tokens\":1,\"prefill_tokens\":1,\"gpu_fault_delta\":0,\"gpu_guard_timed_out\":false}";
        Check(K13LaunchBudgetEvaluator.EvaluateCsv(evCsv, metaJson, baseCsv).Passed, "W8 K13: CSV event trace passes against baseline CSV");
        string badCsv = "model,quant,hardware,ctx_bucket,temp_mode,drafter_class,precision_mode,kv_dtype,scope,silicon_kind,decode_launches_per_tok,prefill_launches_per_tok,host_sync_calls_per_tok,gpu_fault_delta,gpu_guard_timed_out\n" +
            "qwen4-35b-a3b,ud-q4_k_xl,1x_b70_linux_native,4k,T=0,dflash2,lossless,fp16,decode_e2e,native,NaN,2,0,0,false\n";
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateCsv(badCsv, null, baseCsv).Findings, "LCH002"), "W8 K13: NaN CSV fails LCH002");
        string ragCsv = "phase,api,kernel\ndecode,zeCommandListAppendLaunchKernel\n";
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateCsv(ragCsv, metaJson, baseCsv).Findings, "LCH002"), "W8 K13: ragged CSV fails LCH002");

        // Cross-bucket mixing rejections (LCH003)
        var mixes = new[] {
            new KeyValuePair<string, string>("balanced_vs_lossless", "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"balanced\",\"kv_dtype\":\"q8_0\",\"scope\":\"decode_e2e\"}}"),
            new KeyValuePair<string, string>("t_gt0_vs_t0", "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T>0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"}}"),
            new KeyValuePair<string, string>("vit_only_vs_e2e", "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"vit_only\"},\"vit_launches_per_frame\":10}"),
            new KeyValuePair<string, string>("cached_vs_fresh", "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"cached_e2e\"}}"),
            new KeyValuePair<string, string>("other_quant", "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"q8_0\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"}}"),
            new KeyValuePair<string, string>("other_sku", "{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b580_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"}}")
        };
        foreach (var mx in mixes) {
            var r = K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson(mx.Value), manifest);
            Check(!r.Passed && W8HasRule(r.Findings, "LCH003"), "W8 K13 cross-bucket rejected (LCH003): " + mx.Key);
        }

        // Invalid kv_dtype, T_unspec, duplicate keys, NaN JSON, bool-as-number, zero-launch
        string badKv = W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp3_bogus\",\"scope\":\"decode_e2e\"}}");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(badKv, manifest).Findings, "LCH002"), "W8 K13: invalid kv_dtype blocked (LCH002)");
        string tUnspec = W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T_unspec\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"}}");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(tUnspec, manifest).Findings, "LCH002"), "W8 K13: T_unspec blocked (LCH002)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson("{\"decode_launches_per_tok\":NaN}", manifest).Findings, "LCH002"), "W8 K13: JSON NaN literal rejected");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson("{\"decode_launches_per_tok\":837,\"decode_launches_per_tok\":999}", manifest).Findings, "LCH002"), "W8 K13: duplicate JSON key rejected");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"decode_launches_per_tok\":true}"), manifest).Findings, "LCH002"), "W8 K13: bool-as-number rejected");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"decode_launches_per_tok\":0}"), manifest).Findings, "LCH002"), "W8 K13: zero decode launch rejected");

        // Contradictory labels (LCH004), simulation (LCH005), fault/timeout (LCH006)
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"int4\",\"scope\":\"decode_e2e\"}}"), manifest).Findings, "LCH004"), "W8 K13: lossless+int4 blocked (LCH004)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"temperature\":1.0}"), manifest).Findings, "LCH004"), "W8 K13: T=0 with temp=1.0 blocked (LCH004)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b70_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"fresh_1080p_e2e\"},\"cache_mode\":\"cached\"}"), manifest).Findings, "LCH004"), "W8 K13: fresh+cached blocked (LCH004)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"vit_only\":true}"), manifest).Findings, "LCH004"), "W8 K13: vit_only+e2e blocked (LCH004)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"vram_cap_mib\":12288}"), manifest).Findings, "LCH005"), "W8 K13: native+vram_cap_mib blocked (LCH005)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"silicon_kind\":\"vram_cap_sim\",\"is_simulated\":true}"), manifest).Findings, "LCH005"), "W8 K13: sim vs native blocked (LCH005)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"gpu_fault_delta\":1}"), manifest).Findings, "LCH006"), "W8 K13: gpu_fault_delta>0 blocked (LCH006)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"device_lost_events\":1}"), manifest).Findings, "LCH006"), "W8 K13: device_lost_events>0 blocked (LCH006)");
        Check(W8HasRule(K13LaunchBudgetEvaluator.EvaluateJson(W8MakeBaseReceiptJson("{\"gpu_guard_timed_out\":true}"), manifest).Findings, "LCH006"), "W8 K13: gpu_guard_timed_out=true blocked (LCH006)");

        // N/A baseline fail-closed vs AllowNaBaseline skip
        string naManifest = W8MakeBaseManifestJson(hardware: "1x_b65_super_linux_native", siliconKind: "na_unverified", status: "N/A", decodeBudget: null, prefillBudget: null, syncBudget: null);
        string naRec = W8MakeBaseReceiptJson("{\"bucket\":{\"model\":\"qwen4-35b-a3b\",\"quant\":\"ud-q4_k_xl\",\"hardware\":\"1x_b65_super_linux_native\",\"ctx_bucket\":\"4k\",\"temp_mode\":\"T=0\",\"drafter_class\":\"dflash2\",\"precision_mode\":\"lossless\",\"kv_dtype\":\"fp16\",\"scope\":\"decode_e2e\"},\"silicon_kind\":\"na_unverified\"}");
        Check(!K13LaunchBudgetEvaluator.EvaluateJson(naRec, naManifest).Passed, "W8 K13: N/A baseline fails closed by default");
        var naSkip = K13LaunchBudgetEvaluator.EvaluateJson(naRec, naManifest, new K13LaunchBudgetOptions { AllowNaBaseline = true });
        Check(naSkip.Passed && naSkip.PassedCount == 0 && naSkip.NaSkippedCount == 1,
            "W8 K13: AllowNaBaseline=true skips N/A without counting as verified pass");
    }

    static void CheckTrackW8K13KlDivergenceGate()
    {
        // Exact Shewchuk Fsum test
        Check(K13KlGateEvaluator.Fsum(new[] { 1e16, 1.0, -1e16 }) == 1.0, "W8 K13: Shewchuk Fsum preserves exact cancellation");

        // Identical buffers pass gate3
        float[] id = { 2.0f, -0.5f, 0.25f, -1.0f, 0.1f, 3.5f, -2.0f, 0.0f };
        var rId = K13KlGateEvaluator.EvaluateArrays(id, id, 4, new K13KlGateOptions { Profile = "gate3", ExpectedNTokens = 2, TargetTokens = new[] { 0, 1 } });
        Check(rId.Passed && rId.KlMean == 0.0 && rId.Ndiff == 0 && rId.AbsDeltaPpl == 0.0 && rId.PplMode == "target_tokens",
            "W8 K13: identical buffers pass gate3 with KL=0, ndiff=0, target_tokens");

        // Profile separation: KL ~ 0.005 passes k13 (<=0.015), fails gate3 (<=0.002)
        float[] pRef = { 2.0f, 0.8f, 0.0f, -0.5f };
        float[] pCand = { 2.0f, 0.45f, 0.15f, -0.5f };
        var rK13 = K13KlGateEvaluator.EvaluateArrays(pRef, pCand, 4, new K13KlGateOptions { Profile = "k13" });
        var rG3 = K13KlGateEvaluator.EvaluateArrays(pRef, pCand, 4, new K13KlGateOptions { Profile = "gate3" });
        Check(rK13.Passed && !rG3.Passed && W8HasRule(rG3.Findings, "KLG001"),
            "W8 K13: KL ~0.005 passes k13 profile and fails gate3 profile (KLG001)");

        // KL > 0.015 fails k13
        var rHi = K13KlGateEvaluator.EvaluateArrays(new[] { 3.0f, 1.0f, 0.0f, -1.0f }, new[] { 3.0f, 0.0f, 1.0f, -1.0f }, 4);
        Check(!rHi.Passed && W8HasRule(rHi.Findings, "KLG001"), "W8 K13: KL > 0.015 fails k13 (KLG001)");

        // Tiny argmax flip caught by ndiff == 0
        var rFlip = K13KlGateEvaluator.EvaluateArrays(new[] { 1.0001f, 1.0000f, 0.0f, 0.0f }, new[] { 1.0000f, 1.0001f, 0.0f, 0.0f }, 4);
        Check(!rFlip.Passed && rFlip.KlMean < 1e-6 && rFlip.Ndiff == 1 && W8HasRule(rFlip.Findings, "KLG004"),
            "W8 K13: tiny argmax flip caught by ndiff==0 (KLG004)");

        // NaN, Inf, -Inf fail closed (KLG002)
        float[] good = { 1.0f, 2.0f, 3.0f, 4.0f };
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(good, new[] { 1.0f, float.NaN, 3.0f, 4.0f }, 4).Findings, "KLG002"), "W8 K13: NaN cand rejected (KLG002)");
        var nanBuf = new[] { 1.0f, float.NaN, 3.0f, 4.0f };
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(nanBuf, nanBuf, 4).Findings, "KLG002"), "W8 K13: NaN identical rejected (KLG002)");
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(good, new[] { 1.0f, float.PositiveInfinity, 3.0f, 4.0f }, 4).Findings, "KLG002"), "W8 K13: +Inf rejected (KLG002)");
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(good, new[] { 1.0f, float.NegativeInfinity, 3.0f, 4.0f }, 4).Findings, "KLG002"), "W8 K13: -Inf rejected (KLG002)");

        // Shape mismatch, truncated bytes, empty buffer (KLG003)
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(good, new[] { 1.0f, 2.0f }, 4).Findings, "KLG003"), "W8 K13: shape mismatch rejected (KLG003)");
        using (var gs = new MemoryStream(new byte[16]))
        using (var ts = new MemoryStream(new byte[6]))
        using (var es = new MemoryStream(Array.Empty<byte>())) {
            Check(W8HasRule(K13KlGateEvaluator.EvaluateStreams(gs, ts, 4).Findings, "KLG003"), "W8 K13: truncated non-multiple-of-4 bytes rejected (KLG003)");
            gs.Position = 0;
            Check(W8HasRule(K13KlGateEvaluator.EvaluateStreams(gs, es, 4).Findings, "KLG003"), "W8 K13: empty buffer rejected (KLG003)");
        }

        // Shift invariance (+1000 vs -1000), 1e20 precision collapse (KLG002), FP64 PPL overflow (KLG002)
        var rSh = K13KlGateEvaluator.EvaluateArrays(new[] { 1000f, 999f, 998f, 997f }, new[] { -1000f, -1001f, -1002f, -1003f }, 4, new K13KlGateOptions { MaxRelDeltaPplPct = 0.5 });
        Check(rSh.Passed && rSh.KlMean < 1e-12, "W8 K13: FP64 log-softmax shift invariance (+1000 vs -1000)");
        var ext = new[] { 1e20f, 1e20f - 1f, 1e20f - 2f, 1e20f - 3f };
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(ext, ext, 4).Findings, "KLG002"), "W8 K13: 1e20 precision collapse fails closed (KLG002)");
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(new[] { 1000f, 0f, 0f, 0f }, new[] { -1000f, 0f, 0f, 0f }, 4).Findings, "KLG002"), "W8 K13: FP64 PPL overflow fails closed (KLG002)");

        // |delta_PPL%| breach (KLG005)
        var rPpl = K13KlGateEvaluator.EvaluateArrays(new[] { 2f, 1f, 0f, 0f }, new[] { 2f, 0.8f, 0.2f, 0f }, 4, new K13KlGateOptions { TargetTokens = new[] { 1 }, MaxRelDeltaPplPct = 0.5 });
        Check(!rPpl.Passed && W8HasRule(rPpl.Findings, "KLG005"), "W8 K13: |delta_PPL%| breach caught (KLG005)");

        // gate3 relaxed ndiff=1 passes (99% >= 98.5%), ndiff=2 fails (98% < 98.5%)
        float[] baseRow = { 1.0001f, 1.0000f, 0.0f, 0.0f };
        float[] flipRow = { 1.0000f, 1.0001f, 0.0f, 0.0f };
        var ref100 = new float[400];
        var c1 = new float[400];
        var c2 = new float[400];
        for (int i = 0; i < 100; i++) {
            Array.Copy(baseRow, 0, ref100, i * 4, 4);
            Array.Copy(i < 1 ? flipRow : baseRow, 0, c1, i * 4, 4);
            Array.Copy(i < 2 ? flipRow : baseRow, 0, c2, i * 4, 4);
        }
        Check(K13KlGateEvaluator.EvaluateArrays(ref100, c1, 4, new K13KlGateOptions { Profile = "gate3", MaxNdif = 1 }).Passed,
            "W8 K13: gate3 ndiff=1 (99% >= 98.5%) passes");
        var rc2 = K13KlGateEvaluator.EvaluateArrays(ref100, c2, 4, new K13KlGateOptions { Profile = "gate3", MaxNdif = 2 });
        Check(!rc2.Passed && W8HasRule(rc2.Findings, "KLG004"), "W8 K13: gate3 ndiff=2 (98% < 98.5%) fails KLG004");

        // MaxTokenKl override
        var mtRef = new[] { 2f, 0f, 0f, 0f, 2f, 1f, 0f, 0f };
        var mtCand = new[] { 2f, 0f, 0f, 0f, 2f, 0.7f, 0.2f, 0f };
        Check(K13KlGateEvaluator.EvaluateArrays(mtRef, mtCand, 4).Passed, "W8 K13: mean KL < 0.015 passes without max_token_kl");
        Check(W8HasRule(K13KlGateEvaluator.EvaluateArrays(mtRef, mtCand, 4, new K13KlGateOptions { MaxTokenKl = 0.005 }).Findings, "KLG001"),
            "W8 K13: max_token_kl catches single-token spike (KLG001)");
    }

    static void CheckTrackW8K13ContribAndB65Disambiguator()
    {
        // All 7 SKU templates generate cleanly with zero errors
        string[] skus = { "B580", "B50", "B60", "B65", "B65 Super", "A770", "B390" };
        foreach (string sku in skus) {
            var tpl = K13ContribRolloutValidator.BuildTemplate(sku);
            var vr = K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(tpl), "tpl_" + sku + ".json");
            Check(vr.Passed && vr.ErrorCount == 0, "W8 K13: generated template valid for " + sku);
        }

        // B65 Super 8086:e222 with all 3 signals passes strict warnings
        var superOk = W8MakeValidB65SuperObj();
        var vrOk = K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(superOk), "b65s.json", strictWarnings: true);
        Check(vrOk.Passed && vrOk.ErrorCount == 0 && vrOk.WarningCount == 0 && W8HasRule(vrOk.Findings, "CTR003", "note"),
            "W8 K13: verified B65 Super with 3 signals passes strict warnings with CTR003 note");

        // Bare 8086:e222 without >200W, SSID, or firmware fails CTR003 error
        var bare = W8MakeValidB65SuperObj();
        var bareHw = (Dictionary<string, object>)bare["hardware"];
        bareHw["power_limit_w"] = null;
        bareHw["subsystem_id"] = null;
        bareHw["firmware_version"] = null;
        Check(W8HasRule(K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(bare)).Findings, "CTR003", "error"),
            "W8 K13: bare 8086:e222 B65 Super fails CTR003 (Intel KB 000103639)");

        // 32 Xe cores is B70, NOT B65/B65 Super
        var b70Imp = W8MakeValidB65SuperObj();
        ((Dictionary<string, object>)b70Imp["hardware"])["xe_core_count"] = 32L;
        var dB70 = K13ContribRolloutValidator.DisambiguateB65Hardware(new K13B65DisambiguationRequest {
            ClaimedSku = "B65 Super", PciId = "8086:e222", XeCoreCount = 32, PowerLimitW = 260, SubsystemId = "1043:12ab", FirmwareVersion = "20.0.1052"
        });
        Check(!dB70.Disambiguated && dB70.ResolvedClassification == "wrong_sku_b70_32xe" &&
            W8HasRule(K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(b70Imp)).Findings, "CTR003", "error"),
            "W8 K13: 32 Xe cores rejected as Arc Pro B70 8086:e223");

        // Standard B65 reporting >200W without SSID/FW fails CTR003 error
        var b65Hi = W8MakeValidB65SuperObj();
        b65Hi["sku"] = "B65";
        var b65HiHw = (Dictionary<string, object>)b65Hi["hardware"];
        b65HiHw["subsystem_id"] = null;
        b65HiHw["firmware_version"] = null;
        Check(W8HasRule(K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(b65Hi)).Findings, "CTR003", "error"),
            "W8 K13: standard B65 >200W without SSID/FW rejected (CTR003)");

        // Single signal (>200W only) passes non-strict, fails strict
        var oneSig = W8MakeValidB65SuperObj();
        var oneHw = (Dictionary<string, object>)oneSig["hardware"];
        oneHw["subsystem_id"] = null;
        oneHw["firmware_version"] = null;
        string oneJson = M7MiniJson.SerializeCanonical(oneSig);
        Check(K13ContribRolloutValidator.ValidateContribJson(oneJson, strictWarnings: false).Passed &&
            !K13ContribRolloutValidator.ValidateContribJson(oneJson, strictWarnings: true).Passed,
            "W8 K13: single signal passes non-strict with warning and fails strict");

        // Win11 driver version 32.0.101.9261 & NEO 26.44.40734.8 cause zero PII false positives
        var winOk = W8MakeValidB65SuperObj();
        winOk["os"] = "windows11";
        winOk["driver_version"] = "32.0.101.9261";
        Check(K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(winOk), strictWarnings: true).Passed,
            "W8 K13: Win11 driver version 32.0.101.9261 produces zero IPv4 PII false positives");

        // Zero-PII & secret leak rejections (CTR002)
        var leaks = new KeyValuePair<string, Action<Dictionary<string, object>>>[] {
            new KeyValuePair<string, Action<Dictionary<string, object>>>("username_key", d => d["username"] = "alice"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("hostname_key", d => d["hostname"] = "workstation-01"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("linux_home", d => d["notes"] = "loaded from /home/alice/models/qwen.gguf"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("win_home", d => d["notes"] = @"C:\Users\Alice\Desktop\arcane"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("email", d => d["notes"] = "contact alice@example.com"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ipv4_priv", d => d["notes"] = "server at 192.168.1.42:8080"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ipv4_in_ver", d => d["driver_version"] = "10.0.0.1"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ipv6", d => d["notes"] = "bind fe80::1ff:fe23:4567:890a"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("mac", d => d["notes"] = "nic 00:1a:2b:3c:4d:5e"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("local_fqdn", d => d["notes"] = "box.local"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("env_dump", d => d["notes"] = "HOME=/home/bob"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("room_secret", d => d["room_secret"] = "supersecret12345"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ninja_url", d => d["notes"] = "https://example.invalid/ninja-p2p/?room=abc&pwd=mysecretvalue"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ghp_tok", d => d["notes"] = "ghp_" + new string('A', 24)),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("hf_tok", d => d["notes"] = "hf_" + new string('B', 24)),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("sk_tok", d => d["notes"] = "sk-proj-" + new string('C', 20)),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("bearer", d => d["notes"] = "Bearer abcdefghijklmnopqrstuvwxyz"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("pem_key", d => d["notes"] = "-----BEGIN PRIVATE KEY-----")
        };
        foreach (var lk in leaks) {
            var bad = W8MakeValidB65SuperObj();
            lk.Value(bad);
            var vr = K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(bad));
            Check(!vr.Passed && W8HasRule(vr.Findings, "CTR002"), "W8 K13 PII/secret caught (CTR002): " + lk.Key);
        }

        // is_silicon_verified honesty checks (CTR004)
        var honesty = new KeyValuePair<string, Action<Dictionary<string, object>>>[] {
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ver_sim", d => d["silicon_kind"] = "vram_cap_sim"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ver_heur", d => d["estimate_source"] = "heuristic"),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ver_faults", d => d["gpu_fault_delta"] = 2L),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ver_timeout", d => ((Dictionary<string, object>)d["gpu_guard"])["timed_out"] = true),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("ver_no_sha", d => d["receipt_sha256"] = null),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("unver_measured", d => { d["is_silicon_verified"] = false; d["status"] = "pending_silicon"; d["estimate_source"] = "measured"; }),
            new KeyValuePair<string, Action<Dictionary<string, object>>>("unver_numbers", d => { d["is_silicon_verified"] = false; d["status"] = "pending_silicon"; d["estimate_source"] = "none"; })
        };
        foreach (var hc in honesty) {
            var bad = W8MakeValidB65SuperObj();
            hc.Value(bad);
            var vr = K13ContribRolloutValidator.ValidateContribJson(M7MiniJson.SerializeCanonical(bad));
            Check(!vr.Passed && W8HasRule(vr.Findings, "CTR004"), "W8 K13 honesty check caught (CTR004): " + hc.Key);
        }

        // ScrubSensitiveText
        string scrubbed = K13ContribRolloutValidator.ScrubSensitiveText(
            @"Path C:\Users\Alice\foo and /home/bob/bar with Bearer secret_token_123456 and sk-secretkeyvalue12345678");
        Check(!scrubbed.Contains("Alice") && !scrubbed.Contains("bob") &&
            !scrubbed.Contains("secret_token_123456") && !scrubbed.Contains("sk-secretkeyvalue12345678"),
            "W8 K13: ScrubSensitiveText redacts Windows/POSIX user paths, Bearer, and sk-* tokens");
    }

    // =========================================================================
    // Part 3 — ArcaneWorkbenchServices Facade & Dispose Guards
    // =========================================================================

    static void CheckTrackW8WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w8-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            var svc = ArcaneWorkbenchServices.CreateDefault(tmp);

            var lb = svc.CreateStreamingLoopBreaker(presetId: "muse-glimmer-1.5-30b", requestId: "sk-req-secret-999");
            Check(lb != null && lb.Config.MaxToolCycleRepeats == 2, "W8 facade: CreateStreamingLoopBreaker loads Muse preset");

            var pt = svc.EnforcePreserveThinkingPolicy(new Dictionary<string, object> { ["preserve_thinking"] = false });
            Check(pt.PreserveThinking && pt.Warnings.Length > 0, "W8 facade: EnforcePreserveThinkingPolicy overrides false");

            var mv = svc.VerifyTier1PresetPolicy((M7PresetManifest)null);
            Check(mv.Passed && mv.PresetCount == 9 && mv.RepoCount == 21 && mv.FileCount == 68,
                "W8 facade: VerifyTier1PresetPolicy(manifest) validates full built-in manifest");

            var pv = svc.VerifyTier1PresetPolicy(M7Tier1PresetVerifier.FindBuiltInPreset("qwen3.8-flash-next"));
            Check(pv.Passed && pv.PresetCount == 1, "W8 facade: VerifyTier1PresetPolicy(preset) validates single preset");

            var lbg = svc.EvaluateLaunchBudgetGate(W8MakeBaseReceiptJson(), W8MakeBaseManifestJson());
            Check(lbg.Passed && lbg.PassedCount == 1, "W8 facade: EvaluateLaunchBudgetGate passes matching receipt");

            float[] vec = { 2.0f, 1.0f, 0.0f, -1.0f };
            var klg = svc.EvaluateStreamingKlGate(vec, vec, 4, new K13KlGateOptions { Profile = "gate3" });
            Check(klg.Passed && klg.KlMean == 0.0, "W8 facade: EvaluateStreamingKlGate passes identical logits");

            var disClean = svc.DisambiguateB65GpuHardware(new K13B65DisambiguationRequest {
                ClaimedSku = "B65 Super",
                PciId = "8086:e222",
                DeviceName = "Intel Arc Pro B65",
                XeCoreCount = 20,
                PowerLimitW = 260,
                SubsystemId = "1043:12ab",
                FirmwareVersion = "20.0.1052"
            });
            Check(disClean.Disambiguated && disClean.SignalCount == 3 &&
                disClean.ResolvedClassification == "b65_super_verified_multi_signal",
                "W8 facade: DisambiguateB65GpuHardware verifies clean 3-signal B65 Super");

            var disTainted = svc.DisambiguateB65GpuHardware(new K13B65DisambiguationRequest {
                ClaimedSku = "B65 Super",
                PciId = "8086:e222",
                DeviceName = "Intel Arc Pro B65",
                XeCoreCount = 20,
                PowerLimitW = 260,
                SubsystemId = "1043:12ab",
                FirmwareVersion = @"C:\Users\Alice\fw_sk-secretkeyvalue12345678"
            });
            Check(!disTainted.Disambiguated && W8HasRule(disTainted.Findings, "CTR002") &&
                !disTainted.Diagnostic.Contains("Alice") && !disTainted.Diagnostic.Contains("sk-secretkeyvalue12345678") &&
                disTainted.EvidenceSignals.All(s => !s.Contains("Alice") && !s.Contains("sk-secretkeyvalue12345678")),
                "W8 facade: DisambiguateB65GpuHardware fails closed on CTR002 and scrubs PII/underscore-prefixed sk-*");

            var cr = svc.ValidateContribReceiptJson(M7MiniJson.SerializeCanonical(W8MakeValidB65SuperObj()), strictWarnings: true);
            Check(cr.Passed, "W8 facade: ValidateContribReceiptJson passes verified B65 Super");

            svc.Dispose();
            Check(W8Throws<ObjectDisposedException>(() => svc.CreateStreamingLoopBreaker()), "W8 facade: CreateStreamingLoopBreaker throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.EnforcePreserveThinkingPolicy(new Dictionary<string, object>())), "W8 facade: EnforcePreserveThinkingPolicy throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.VerifyTier1PresetPolicy((M7PresetManifest)null)), "W8 facade: VerifyTier1PresetPolicy(manifest) throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.VerifyTier1PresetPolicy((M7Tier1Preset)null)), "W8 facade: VerifyTier1PresetPolicy(preset) throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.EvaluateLaunchBudgetGate("{}", "{}")), "W8 facade: EvaluateLaunchBudgetGate throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.EvaluateLaunchBudgetCsvGate("", "", "")), "W8 facade: EvaluateLaunchBudgetCsvGate throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.EvaluateStreamingKlGate(vec, vec, 4)), "W8 facade: EvaluateStreamingKlGate(arrays) throws after Dispose");
            using (var ms = new MemoryStream(new byte[16]))
                Check(W8Throws<ObjectDisposedException>(() => svc.EvaluateStreamingKlGate(ms, ms, 4)), "W8 facade: EvaluateStreamingKlGate(streams) throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.DisambiguateB65GpuHardware(new K13B65DisambiguationRequest())), "W8 facade: DisambiguateB65GpuHardware throws after Dispose");
            Check(W8Throws<ObjectDisposedException>(() => svc.ValidateContribReceiptJson("{}")), "W8 facade: ValidateContribReceiptJson throws after Dispose");
        } finally {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }
}
