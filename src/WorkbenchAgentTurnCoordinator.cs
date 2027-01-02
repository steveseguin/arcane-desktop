using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class AgentTurnProgressSnapshot
    {
        internal bool HasProgress { get; set; }
        internal int UpdateCount { get; set; }
        internal long Total { get; set; }
        internal long Cache { get; set; }
        internal long Processed { get; set; }
        internal long CompletedTokens { get; set; }
        internal long RemainingTokens { get; set; }
        internal double Percent { get; set; }
        internal double TimeMs { get; set; }
        internal double PrefillTokensPerSecond { get; set; }
        internal double? EstimatedRemainingMs { get; set; }
        internal bool IsComplete { get; set; }
        internal bool IsCacheOnlyComplete { get; set; }
        internal PromptProgressEvent Latest { get; set; }

        internal static AgentTurnProgressSnapshot FromTracker(PromptProgressTracker tracker)
        {
            if (tracker == null || !tracker.HasProgress) {
                return new AgentTurnProgressSnapshot {
                    HasProgress = false,
                    UpdateCount = 0
                };
            }
            PromptProgressEvent ev = tracker.Latest;
            return new AgentTurnProgressSnapshot {
                HasProgress = true,
                UpdateCount = tracker.UpdateCount,
                Total = ev.Total,
                Cache = ev.Cache,
                Processed = ev.Processed,
                CompletedTokens = ev.CompletedTokens,
                RemainingTokens = ev.RemainingTokens,
                Percent = ev.Percent,
                TimeMs = ev.TimeMs,
                PrefillTokensPerSecond = ev.PrefillTokensPerSecond,
                EstimatedRemainingMs = ev.EstimatedRemainingMs,
                IsComplete = ev.IsComplete,
                IsCacheOnlyComplete = ev.IsCacheOnlyComplete,
                Latest = ev
            };
        }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["has_progress"] = HasProgress,
                ["update_count"] = UpdateCount,
                ["total"] = Total,
                ["cache"] = Cache,
                ["processed"] = Processed,
                ["completed_tokens"] = CompletedTokens,
                ["remaining_tokens"] = RemainingTokens,
                ["percent"] = Percent,
                ["time_ms"] = TimeMs,
                ["prefill_tok_per_s"] = PrefillTokensPerSecond,
                ["estimated_remaining_ms"] = EstimatedRemainingMs,
                ["is_complete"] = IsComplete,
                ["is_cache_only_complete"] = IsCacheOnlyComplete
            };
        }
    }

    internal sealed class AgentTurnTimings
    {
        internal double TotalMs { get; set; }
        internal double ConnectMs { get; set; }
        internal double InferenceMs { get; set; }
        internal double ToolSpeculateMs { get; set; }
        internal double? PromptMs { get; set; }
        internal int PromptTokens { get; set; }
        internal int CompletionTokens { get; set; }
        internal double? PrefillTokensPerSecond { get; set; }
        internal double? DecodeTokensPerSecond { get; set; }
        internal int? PrefixRestoredTokens { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["total_ms"] = TotalMs,
                ["connect_ms"] = ConnectMs,
                ["inference_ms"] = InferenceMs,
                ["tool_speculate_ms"] = ToolSpeculateMs,
                ["prompt_ms"] = PromptMs,
                ["prompt_tokens"] = PromptTokens,
                ["completion_tokens"] = CompletionTokens,
                ["prefill_tok_per_s"] = PrefillTokensPerSecond,
                ["decode_tok_per_s"] = DecodeTokensPerSecond,
                ["prefix_restored_tokens"] = PrefixRestoredTokens
            };
        }
    }

    internal sealed class AgentTurnRequest
    {
        internal string EndpointUrl { get; set; }
        internal ArcaneServer ConnectedServer { get; set; }
        internal string Model { get; set; }
        internal string SessionId { get; set; }
        internal IList<Turn> Messages { get; set; }
        internal string SystemPrompt { get; set; } = "";
        internal int MaxTokens { get; set; } = 256;
        internal bool Stream { get; set; } = true;
        internal bool ReturnProgress { get; set; } = true;
        internal object Tools { get; set; }
        internal string ToolsJson { get; set; }
        internal object ToolChoice { get; set; }
        internal string ToolChoiceJson { get; set; }
        internal string DraftId { get; set; }
        internal string DraftToolName { get; set; }
        internal IDictionary<string, object> DraftArgs { get; set; }
        internal string DraftRawStream { get; set; }
        internal string FinalRawStream { get; set; }
        internal TimeSpan? ToolTimeout { get; set; }
        internal TimeSpan? RequestTimeout { get; set; }
        internal Action<PromptProgressEvent> OnProgress { get; set; }
        internal Action<string> OnTextDelta { get; set; }
    }

    internal sealed class AgentTurnReceipt
    {
        internal bool Succeeded { get; set; }
        internal string AssistantText { get; set; } = "";
        internal string ReasoningText { get; set; } = "";
        internal string FinishReason { get; set; } = "";
        internal string Model { get; set; } = "";
        internal bool Streamed { get; set; }
        internal bool ReturnProgressEnabled { get; set; }
        internal AgentTurnProgressSnapshot ProgressSnapshot { get; set; } = new AgentTurnProgressSnapshot();
        internal ToolCall[] ToolCalls { get; set; } = Array.Empty<ToolCall>();
        internal WorkbenchToolTurnResult ToolTurnResult { get; set; }
        internal AgentTurnTimings Timings { get; set; } = new AgentTurnTimings();
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string RedactedDiagnostic { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["assistant_text"] = AssistantText ?? "",
                ["model"] = Model ?? "",
                ["streamed"] = Streamed,
                ["return_progress_enabled"] = ReturnProgressEnabled,
                ["finish_reason"] = FinishReason ?? "",
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["progress"] = (ProgressSnapshot ?? new AgentTurnProgressSnapshot()).ToPublicJsonObject(),
                ["timings"] = (Timings ?? new AgentTurnTimings()).ToPublicJsonObject(),
                ["tool_committed"] = ToolTurnResult != null && ToolTurnResult.Committed,
                ["tool_stage"] = ToolTurnResult?.Stage,
                ["tool_error_code"] = ToolTurnResult?.ErrorCode,
                ["redacted_diagnostic"] = RedactedDiagnostic ?? ""
            };
        }
    }

    // End-to-end bounded agentic turn pipeline coordinator wiring ArcaneWorkbenchServices,
    // ArcaneServer, PromptProgressTracker, ToolChoiceValidator, and SwanSpeculativeSession
    // with strict loopback-only SSRF enforcement and fail-closed secret redaction.
    internal sealed class WorkbenchAgentTurnCoordinator
    {
        internal const int DefaultMaxTokens = 256;
        internal const int HardMaxTokens = 32768;
        internal const int MaxNonStreamResponseBytes = 4 * 1024 * 1024;
        static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);

        readonly ArcaneWorkbenchServices workbench;
        readonly Func<HttpMessageHandler> handlerFactory;

        internal WorkbenchAgentTurnCoordinator(
            ArcaneWorkbenchServices workbench,
            Func<HttpMessageHandler> handlerFactory = null)
        {
            this.workbench = workbench ?? throw new ArgumentNullException(nameof(workbench));
            this.handlerFactory = handlerFactory;
        }

        internal static bool TryValidateLoopbackEndpoint(
            string endpointUrl,
            out Uri rootUri,
            out string errorCode,
            out string errorMessage)
        {
            rootUri = null;
            errorCode = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(endpointUrl)) {
                errorCode = "invalid_endpoint_uri";
                errorMessage = "Loopback inference endpoint URL is required.";
                return false;
            }
            if (endpointUrl.Any(char.IsControl)) {
                errorCode = "invalid_endpoint_uri";
                errorMessage = "Endpoint URL must not contain control characters.";
                return false;
            }

            Uri parsed;
            if (!ArcaneCapV1PeerListService.TryValidateEndpointUri(
                endpointUrl,
                allowRemoteEndpoint: false,
                out parsed,
                out errorCode,
                out errorMessage)) {
                return false;
            }

            if (!string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment)) {
                errorCode = "invalid_endpoint_uri";
                errorMessage = "Inference server root URL must not contain a query string or fragment.";
                return false;
            }
            if (parsed.AbsolutePath != "/") {
                errorCode = "invalid_endpoint_uri";
                errorMessage = "Inference server URL must be a root URL such as http://127.0.0.1:8001.";
                return false;
            }

            rootUri = new Uri(parsed.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
            return true;
        }

        sealed class BorrowedHandler : DelegatingHandler
        {
            internal BorrowedHandler(HttpMessageHandler inner) : base(inner) { }
            protected override void Dispose(bool disposing) { }
        }

        HttpMessageHandler CreateHandler()
        {
            if (handlerFactory != null) return new BorrowedHandler(handlerFactory());
            return new HttpClientHandler {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            };
        }

        static string Redact(string text)
        {
            return text == null ? "" : SwanSpeculativeToolGuard.RedactSecrets(text);
        }

        static string RedactObjectPayload(object output)
        {
            if (output == null) return null;
            if (output is string s) return Redact(s);
            try { return Redact(SwanSpeculativeToolGuard.CanonicalJson(output)); }
            catch { return Redact(output.ToString()); }
        }

        static string BuildDiagnostic(AgentTurnReceipt receipt)
        {
            var sb = new StringBuilder();
            sb.Append("turn=").Append(receipt.Succeeded ? "ok" : "failed")
              .Append(" streamed=").Append(receipt.Streamed ? "true" : "false")
              .Append(" return_progress=").Append(receipt.ReturnProgressEnabled ? "true" : "false");
            if (!string.IsNullOrEmpty(receipt.Model))
                sb.Append(" model=").Append(receipt.Model);
            if (!string.IsNullOrEmpty(receipt.ErrorCode))
                sb.Append(" error_code=").Append(receipt.ErrorCode);
            if (!string.IsNullOrEmpty(receipt.ErrorMessage))
                sb.Append(" error=").Append(receipt.ErrorMessage);
            if (receipt.ProgressSnapshot != null && receipt.ProgressSnapshot.HasProgress) {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    " progress={0}/{1}({2:0.#}%,updates={3})",
                    receipt.ProgressSnapshot.CompletedTokens,
                    receipt.ProgressSnapshot.Total,
                    receipt.ProgressSnapshot.Percent,
                    receipt.ProgressSnapshot.UpdateCount));
            }
            if (receipt.ToolTurnResult != null) {
                sb.Append(" tool_stage=").Append(receipt.ToolTurnResult.Stage ?? "")
                  .Append(" tool_committed=").Append(receipt.ToolTurnResult.Committed ? "true" : "false");
                if (!string.IsNullOrEmpty(receipt.ToolTurnResult.ErrorCode))
                    sb.Append(" tool_error=").Append(receipt.ToolTurnResult.ErrorCode);
            }
            if (receipt.Timings != null) {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    " total_ms={0:0.##} inference_ms={1:0.##} tool_ms={2:0.##}",
                    receipt.Timings.TotalMs,
                    receipt.Timings.InferenceMs,
                    receipt.Timings.ToolSpeculateMs));
            }
            return Redact(sb.ToString());
        }

        AgentTurnReceipt FinalizeReceipt(AgentTurnReceipt receipt, Stopwatch totalSw, PromptProgressTracker tracker)
        {
            receipt.Timings.TotalMs = totalSw.Elapsed.TotalMilliseconds;
            receipt.ProgressSnapshot = AgentTurnProgressSnapshot.FromTracker(tracker);
            receipt.AssistantText = Redact(receipt.AssistantText);
            receipt.ReasoningText = Redact(receipt.ReasoningText);
            if (receipt.ErrorMessage != null)
                receipt.ErrorMessage = Redact(receipt.ErrorMessage);
            if (receipt.ToolTurnResult != null) {
                if (receipt.ToolTurnResult.ErrorMessage != null)
                    receipt.ToolTurnResult.ErrorMessage = Redact(receipt.ToolTurnResult.ErrorMessage);
                if (receipt.ToolTurnResult.RedactedOutput != null)
                    receipt.ToolTurnResult.RedactedOutput = Redact(receipt.ToolTurnResult.RedactedOutput);
            }
            receipt.RedactedDiagnostic = BuildDiagnostic(receipt);
            return receipt;
        }

        static double? ReadFiniteDouble(IDictionary<string, object> map, string key)
        {
            object raw;
            if (map == null || !map.TryGetValue(key, out raw) || raw == null) return null;
            double d;
            if (raw is int i) d = i;
            else if (raw is long l) d = l;
            else if (raw is decimal dec) d = (double)dec;
            else if (raw is double dbl) d = dbl;
            else return null;
            return double.IsNaN(d) || double.IsInfinity(d) || d < 0.0 ? (double?)null : d;
        }

        static int ReadNonNegInt(IDictionary<string, object> map, string key)
        {
            object raw;
            if (map == null || !map.TryGetValue(key, out raw) || raw == null) return 0;
            if (raw is int i && i >= 0) return i;
            if (raw is long l && l >= 0 && l <= int.MaxValue) return (int)l;
            return 0;
        }

        static bool TryExtractToolsAndChoice(
            AgentTurnRequest request,
            out object toolsObj,
            out ToolChoiceValidationResult choiceValidation,
            out string errorCode,
            out string errorMessage)
        {
            toolsObj = null;
            choiceValidation = null;
            errorCode = null;
            errorMessage = null;

            if (request.ToolsJson != null) {
                if (!ToolChoiceValidator.TryParseStrictJson(request.ToolsJson, out toolsObj, out errorCode, out errorMessage))
                    return false;
            } else {
                toolsObj = request.Tools;
            }

            object choiceObj = null;
            if (request.ToolChoiceJson != null) {
                if (!ToolChoiceValidator.TryParseStrictJson(request.ToolChoiceJson, out choiceObj, out errorCode, out errorMessage))
                    return false;
            } else {
                choiceObj = request.ToolChoice;
            }

            choiceValidation = ToolChoiceValidator.Validate(choiceObj, toolsObj);
            if (!choiceValidation.IsValid) {
                errorCode = choiceValidation.ErrorCode;
                errorMessage = choiceValidation.ErrorMessage;
                return false;
            }
            return true;
        }

        static bool TryNormalizeToolsArray(object toolsObj, out object[] toolsArray, out string errorMessage)
        {
            toolsArray = null;
            errorMessage = null;
            if (toolsObj == null) return true;
            if (toolsObj is object[] arr) {
                toolsArray = arr;
                return true;
            }
            var seq = toolsObj as System.Collections.IEnumerable;
            if (seq != null && !(toolsObj is string) && !(toolsObj is System.Collections.IDictionary)) {
                var list = new List<object>();
                foreach (object item in seq) list.Add(item);
                toolsArray = list.ToArray();
                return true;
            }
            errorMessage = "Field 'tools' must be a JSON array of function tool definitions.";
            return false;
        }

        static bool TryParseStrictToolArgs(
            string rawArgsJson,
            out IDictionary<string, object> parsedArgs,
            out string errorCode,
            out string errorMessage)
        {
            parsedArgs = null;
            object parsed;
            if (!ToolChoiceValidator.TryParseStrictJson(rawArgsJson, out parsed, out errorCode, out errorMessage))
                return false;
            var map = parsed as IDictionary<string, object>;
            if (map == null) {
                errorCode = "invalid_tool_arguments";
                errorMessage = "Tool call arguments must be a JSON object.";
                return false;
            }
            parsedArgs = map;
            return true;
        }

        internal async Task<AgentTurnReceipt> ExecuteTurnAsync(
            AgentTurnRequest request,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var totalSw = Stopwatch.StartNew();
            var tracker = workbench.CreateProgressTracker();
            var receipt = new AgentTurnReceipt {
                Streamed = request != null && request.Stream,
                ReturnProgressEnabled = request != null && request.ReturnProgress,
                Model = request?.Model ?? ""
            };

            if (request == null) {
                receipt.ErrorCode = "invalid_request";
                receipt.ErrorMessage = "AgentTurnRequest is required.";
                return FinalizeReceipt(receipt, totalSw, tracker);
            }

            if (request.Messages == null || request.Messages.Count == 0) {
                receipt.ErrorCode = "invalid_messages";
                receipt.ErrorMessage = "At least one message turn is required.";
                return FinalizeReceipt(receipt, totalSw, tracker);
            }

            int maxTokens = request.MaxTokens <= 0 ? DefaultMaxTokens : request.MaxTokens;
            if (maxTokens > HardMaxTokens) {
                receipt.ErrorCode = "invalid_max_tokens";
                receipt.ErrorMessage = "max_tokens exceeds hard limit (" + HardMaxTokens + ").";
                return FinalizeReceipt(receipt, totalSw, tracker);
            }

            // 1. Strict loopback-only endpoint URI validation (fail-closed SSRF guard).
            string endpointToCheck = request.ConnectedServer != null
                ? request.ConnectedServer.Address
                : request.EndpointUrl;
            Uri rootUri;
            string epCode;
            string epErr;
            if (!TryValidateLoopbackEndpoint(endpointToCheck, out rootUri, out epCode, out epErr)) {
                receipt.ErrorCode = epCode;
                receipt.ErrorMessage = epErr;
                return FinalizeReceipt(receipt, totalSw, tracker);
            }

            // 2. Strict preflight tool_choice & declared tools validation BEFORE any network traffic.
            object toolsObj;
            ToolChoiceValidationResult tc;
            string tcErrCode;
            string tcErrMsg;
            if (!TryExtractToolsAndChoice(request, out toolsObj, out tc, out tcErrCode, out tcErrMsg)) {
                receipt.ErrorCode = tcErrCode ?? "invalid_tool_choice";
                receipt.ErrorMessage = tcErrMsg ?? "Invalid tool_choice.";
                receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_validation",
                    ErrorCode = receipt.ErrorCode,
                    ErrorMessage = Redact(receipt.ErrorMessage),
                    ToolChoiceResult = tc
                };
                return FinalizeReceipt(receipt, totalSw, tracker);
            }

            object[] toolsArray;
            string toolsArrErr;
            if (!TryNormalizeToolsArray(toolsObj, out toolsArray, out toolsArrErr)) {
                receipt.ErrorCode = "invalid_tools";
                receipt.ErrorMessage = toolsArrErr;
                return FinalizeReceipt(receipt, totalSw, tracker);
            }

            string draftId = string.IsNullOrWhiteSpace(request.DraftId)
                ? "turn-" + Guid.NewGuid().ToString("N")
                : request.DraftId;

            // 3. Optional early read-only speculative draft staging via SWAN before sending the request.
            SwanSpeculativeHandle stagedHandle = null;
            bool draftFinalized = false;
            var toolSw = new Stopwatch();
            if (!string.IsNullOrEmpty(request.DraftToolName)) {
                string[] available = tc.AvailableTools ?? Array.Empty<string>();
                if (tc.Kind == ToolChoiceKind.None) {
                    receipt.ErrorCode = "tool_choice_none_blocks_call";
                    receipt.ErrorMessage = "tool_choice='none' prohibits speculative tool execution.";
                    receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                        Accepted = false,
                        Committed = false,
                        Stage = "tool_choice_policy",
                        ErrorCode = receipt.ErrorCode,
                        ErrorMessage = receipt.ErrorMessage,
                        ToolChoiceResult = tc
                    };
                    return FinalizeReceipt(receipt, totalSw, tracker);
                }
                if (Array.BinarySearch(available, request.DraftToolName, StringComparer.Ordinal) < 0) {
                    receipt.ErrorCode = "undeclared_draft_tool";
                    receipt.ErrorMessage = "Draft tool '" + Redact(request.DraftToolName) + "' is not declared in tools.";
                    receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                        Accepted = false,
                        Committed = false,
                        Stage = "tool_choice_policy",
                        ErrorCode = receipt.ErrorCode,
                        ErrorMessage = receipt.ErrorMessage,
                        ToolChoiceResult = tc
                    };
                    return FinalizeReceipt(receipt, totalSw, tracker);
                }
                if (tc.Kind == ToolChoiceKind.NamedFunction &&
                    !string.Equals(request.DraftToolName, tc.FunctionName, StringComparison.Ordinal)) {
                    receipt.ErrorCode = "tool_choice_name_mismatch";
                    receipt.ErrorMessage = "Draft tool '" + Redact(request.DraftToolName) +
                        "' does not match required tool_choice '" + Redact(tc.FunctionName) + "'.";
                    receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                        Accepted = false,
                        Committed = false,
                        Stage = "tool_choice_policy",
                        ErrorCode = receipt.ErrorCode,
                        ErrorMessage = receipt.ErrorMessage,
                        ToolChoiceResult = tc
                    };
                    return FinalizeReceipt(receipt, totalSw, tracker);
                }

                toolSw.Start();
                stagedHandle = workbench.SpeculativeSession.SubmitDraft(
                    draftId,
                    request.DraftToolName,
                    request.DraftArgs,
                    request.DraftRawStream);
                toolSw.Stop();

                if (!stagedHandle.Accepted) {
                    receipt.Timings.ToolSpeculateMs = toolSw.Elapsed.TotalMilliseconds;
                    receipt.ErrorCode = stagedHandle.ReasonCode ?? "policy_blocked";
                    receipt.ErrorMessage = Redact(stagedHandle.RejectedReason ?? "Speculative draft blocked by SWAN policy.");
                    receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                        Accepted = false,
                        Committed = false,
                        Stage = "swan_stage",
                        ErrorCode = receipt.ErrorCode,
                        ErrorMessage = receipt.ErrorMessage,
                        ToolChoiceResult = tc,
                        SpeculativeHandle = stagedHandle
                    };
                    return FinalizeReceipt(receipt, totalSw, tracker);
                }
            }

            TimeSpan reqTimeout = request.RequestTimeout.HasValue && request.RequestTimeout.Value > TimeSpan.Zero
                ? request.RequestTimeout.Value
                : DefaultRequestTimeout;

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                timeoutCts.CancelAfter(reqTimeout);
                CancellationToken ct = timeoutCts.Token;

                var returnedCalls = new List<ToolCall>();
                ArcaneServer ownedServer = null;
                ArcaneServer server = request.ConnectedServer;
                Action<PromptProgressEvent> previousProgressHook = null;
                bool hookInstalled = false;
                bool fetchSucceeded = false;

                try {
                    if (request.Stream) {
                        if (server == null) {
                            ownedServer = new ArcaneServer(rootUri.AbsoluteUri, CreateHandler());
                            server = ownedServer;
                        }
                        if (string.IsNullOrEmpty(server.Model)) {
                            var connectSw = Stopwatch.StartNew();
                            await server.Connect(ct, string.IsNullOrWhiteSpace(request.Model) ? null : request.Model).ConfigureAwait(false);
                            connectSw.Stop();
                            receipt.Timings.ConnectMs = connectSw.Elapsed.TotalMilliseconds;
                        }
                        if (!string.IsNullOrEmpty(request.SessionId) && ArcaneServer.IsValidSessionId(request.SessionId))
                            server.Session = request.SessionId;
                        receipt.Model = server.Model ?? receipt.Model;

                        previousProgressHook = server.OnPromptProgress;
                        server.OnPromptProgress = ev => {
                            string trackErr;
                            if (tracker.TryUpdate(ev, out trackErr))
                                request.OnProgress?.Invoke(ev);
                            previousProgressHook?.Invoke(ev);
                        };
                        hookInstalled = true;

                        var gen = new Generation {
                            SystemPrompt = request.SystemPrompt ?? "",
                            ReturnProgress = request.ReturnProgress,
                            ToolText = toolsArray != null ? Json.Write(toolsArray) : "",
                            ToolChoice = tc.NormalizedToolChoice
                        };
                        var reply = new Turn("assistant", "");
                        var textSb = new StringBuilder();
                        var thinkSb = new StringBuilder();

                        var infSw = Stopwatch.StartNew();
                        int compTokens = await server.Generate(
                            request.Messages,
                            maxTokens,
                            gen,
                            reply,
                            (chunk, isReasoning) => {
                                if (isReasoning) {
                                    thinkSb.Append(chunk);
                                } else {
                                    textSb.Append(chunk);
                                    request.OnTextDelta?.Invoke(chunk);
                                }
                            },
                            ct).ConfigureAwait(false);
                        infSw.Stop();

                        receipt.Timings.InferenceMs = infSw.Elapsed.TotalMilliseconds;
                        receipt.Timings.CompletionTokens = compTokens;
                        receipt.Timings.PromptTokens = server.Caps.PromptTokens;
                        receipt.Timings.PrefixRestoredTokens = server.Restored;
                        if (tracker.HasProgress && tracker.Latest.PrefillTokensPerSecond > 0.0)
                            receipt.Timings.PrefillTokensPerSecond = tracker.Latest.PrefillTokensPerSecond;
                        if (compTokens > 0 && infSw.Elapsed.TotalSeconds > 0.0)
                            receipt.Timings.DecodeTokensPerSecond = compTokens / infSw.Elapsed.TotalSeconds;

                        receipt.AssistantText = textSb.ToString();
                        receipt.ReasoningText = thinkSb.ToString();
                        receipt.FinishReason = !string.IsNullOrEmpty(server.Status)
                            ? server.Status
                            : (reply.Calls.Count > 0 ? "tool_calls" : "stop");
                        returnedCalls.AddRange(reply.Calls);
                    } else {
                        await ExecuteNonStreamAsync(
                            rootUri,
                            request,
                            maxTokens,
                            toolsArray,
                            tc,
                            tracker,
                            receipt,
                            returnedCalls,
                            ct).ConfigureAwait(false);
                    }
                    fetchSucceeded = true;
                } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                    receipt.ErrorCode = "cancelled";
                    receipt.ErrorMessage = "Agent turn cancelled by caller.";
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } catch (OperationCanceledException) {
                    receipt.ErrorCode = "timeout";
                    receipt.ErrorMessage = "Agent turn timed out after " + reqTimeout.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture) + "s.";
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } catch (ServerAdvice adv) {
                    receipt.ErrorCode = "server_advice";
                    receipt.ErrorMessage = Redact(adv.Message);
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } catch (TimeoutException tex) {
                    receipt.ErrorCode = "timeout";
                    receipt.ErrorMessage = Redact(tex.Message);
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } catch (IOException ioex) {
                    string msg = ioex.Message ?? "I/O error during inference turn.";
                    if (msg.IndexOf("Non-monotonic prompt_progress", StringComparison.OrdinalIgnoreCase) >= 0)
                        receipt.ErrorCode = "non_monotonic_progress";
                    else if (msg.IndexOf("Malformed prompt_progress", StringComparison.OrdinalIgnoreCase) >= 0)
                        receipt.ErrorCode = "malformed_progress";
                    else if (msg.IndexOf("Incomplete or unknown tool request", StringComparison.OrdinalIgnoreCase) >= 0)
                        receipt.ErrorCode = "undeclared_final_tool";
                    else
                        receipt.ErrorCode = "transport_error";
                    receipt.ErrorMessage = Redact(msg);
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } catch (ArgumentException aex) {
                    receipt.ErrorCode = "invalid_argument";
                    receipt.ErrorMessage = Redact(aex.Message);
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } catch (Exception ex) {
                    receipt.ErrorCode = "unexpected_error";
                    receipt.ErrorMessage = Redact(ex.GetType().Name + ": " + ex.Message);
                    return FinalizeReceipt(receipt, totalSw, tracker);
                } finally {
                    if (hookInstalled && server != null)
                        server.OnPromptProgress = previousProgressHook;
                    if (ownedServer != null)
                        ownedServer.Dispose();
                    if (stagedHandle != null && !draftFinalized && !fetchSucceeded)
                        workbench.SpeculativeSession.AbortStream(draftId);
                }

                receipt.ToolCalls = returnedCalls.ToArray();

                // 4. Finalized tool_calls verification & SWAN commit / rollback.
                if (returnedCalls.Count > 0) {
                    if (tc.Kind == ToolChoiceKind.None) {
                        if (stagedHandle != null) {
                            workbench.SpeculativeSession.AbortStream(draftId);
                            draftFinalized = true;
                        }
                        receipt.ErrorCode = "tool_choice_none_blocks_call";
                        receipt.ErrorMessage = "Server returned tool_calls despite tool_choice='none'.";
                        receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                            Accepted = false,
                            Committed = false,
                            Stage = "tool_choice_policy",
                            ErrorCode = receipt.ErrorCode,
                            ErrorMessage = receipt.ErrorMessage,
                            ToolChoiceResult = tc,
                            SpeculativeHandle = stagedHandle
                        };
                        return FinalizeReceipt(receipt, totalSw, tracker);
                    }

                    // Validate every returned call strictly (no duplicate keys / NaN / undeclared tools).
                    string[] available = tc.AvailableTools ?? Array.Empty<string>();
                    IDictionary<string, object> primaryArgs = null;
                    ToolCall primaryCall = returnedCalls[0];

                    for (int i = 0; i < returnedCalls.Count; i++) {
                        ToolCall c = returnedCalls[i];
                        if (string.IsNullOrWhiteSpace(c.Name) || Array.BinarySearch(available, c.Name, StringComparer.Ordinal) < 0) {
                            if (stagedHandle != null) {
                                workbench.SpeculativeSession.AbortStream(draftId);
                                draftFinalized = true;
                            }
                            receipt.ErrorCode = "undeclared_final_tool";
                            receipt.ErrorMessage = "Final tool '" + Redact(c.Name ?? "") + "' is not declared in tools.";
                            receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                                Accepted = false,
                                Committed = false,
                                Stage = "tool_choice_policy",
                                ErrorCode = receipt.ErrorCode,
                                ErrorMessage = receipt.ErrorMessage,
                                ToolChoiceResult = tc,
                                SpeculativeHandle = stagedHandle
                            };
                            return FinalizeReceipt(receipt, totalSw, tracker);
                        }
                        if (tc.Kind == ToolChoiceKind.NamedFunction &&
                            !string.Equals(c.Name, tc.FunctionName, StringComparison.Ordinal)) {
                            if (stagedHandle != null) {
                                workbench.SpeculativeSession.AbortStream(draftId);
                                draftFinalized = true;
                            }
                            receipt.ErrorCode = "tool_choice_name_mismatch";
                            receipt.ErrorMessage = "Final tool '" + Redact(c.Name) +
                                "' does not match required tool_choice '" + Redact(tc.FunctionName) + "'.";
                            receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                                Accepted = false,
                                Committed = false,
                                Stage = "tool_choice_policy",
                                ErrorCode = receipt.ErrorCode,
                                ErrorMessage = receipt.ErrorMessage,
                                ToolChoiceResult = tc,
                                SpeculativeHandle = stagedHandle
                            };
                            return FinalizeReceipt(receipt, totalSw, tracker);
                        }
                        IDictionary<string, object> parsedArgs;
                        string argErrCode;
                        string argErrMsg;
                        if (!TryParseStrictToolArgs(c.Arguments, out parsedArgs, out argErrCode, out argErrMsg)) {
                            if (stagedHandle != null) {
                                workbench.SpeculativeSession.AbortStream(draftId);
                                draftFinalized = true;
                            }
                            receipt.ErrorCode = argErrCode ?? "invalid_tool_arguments";
                            receipt.ErrorMessage = Redact(argErrMsg ?? "Invalid tool call arguments.");
                            receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                                Accepted = false,
                                Committed = false,
                                Stage = "tool_choice_policy",
                                ErrorCode = receipt.ErrorCode,
                                ErrorMessage = receipt.ErrorMessage,
                                ToolChoiceResult = tc,
                                SpeculativeHandle = stagedHandle
                            };
                            return FinalizeReceipt(receipt, totalSw, tracker);
                        }
                        if (i == 0) primaryArgs = parsedArgs;
                    }

                    toolSw.Start();
                    if (stagedHandle != null) {
                        draftFinalized = true;
                        SwanCommitDecision decision = workbench.SpeculativeSession.Finalize(
                            draftId,
                            primaryCall.Name,
                            primaryArgs,
                            request.ToolTimeout,
                            request.FinalRawStream);
                        toolSw.Stop();
                        receipt.Timings.ToolSpeculateMs = toolSw.Elapsed.TotalMilliseconds;
                        receipt.ToolTurnResult = new WorkbenchToolTurnResult {
                            Accepted = true,
                            Committed = decision.Committed,
                            Stage = "swan_finalize",
                            ErrorCode = decision.Committed ? null : decision.Status.ToString(),
                            ErrorMessage = decision.Committed ? null : Redact(decision.DiscardedReason),
                            ToolChoiceResult = tc,
                            SpeculativeHandle = stagedHandle,
                            CommitDecision = decision,
                            RedactedOutput = decision.Committed ? RedactObjectPayload(decision.Output) : null
                        };
                        if (!decision.Committed) {
                            receipt.ErrorCode = decision.Status.ToString();
                            receipt.ErrorMessage = Redact(decision.DiscardedReason ?? decision.Status.ToString());
                            return FinalizeReceipt(receipt, totalSw, tracker);
                        }
                    } else {
                        WorkbenchToolTurnResult toolRes = workbench.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                            DraftId = draftId,
                            Tools = toolsArray,
                            ToolChoice = tc.NormalizedToolChoice,
                            DraftToolName = primaryCall.Name,
                            DraftArgs = primaryArgs,
                            DraftRawStream = request.DraftRawStream,
                            FinalToolName = primaryCall.Name,
                            FinalArgs = primaryArgs,
                            FinalRawStream = request.FinalRawStream,
                            Timeout = request.ToolTimeout
                        });
                        toolSw.Stop();
                        receipt.Timings.ToolSpeculateMs = toolSw.Elapsed.TotalMilliseconds;
                        if (toolRes.Committed && toolRes.RedactedOutput == null && toolRes.CommitDecision?.Output != null)
                            toolRes.RedactedOutput = RedactObjectPayload(toolRes.CommitDecision.Output);
                        receipt.ToolTurnResult = toolRes;
                        if (!toolRes.Accepted || !toolRes.Committed) {
                            receipt.ErrorCode = toolRes.ErrorCode ?? "tool_turn_rejected";
                            receipt.ErrorMessage = Redact(toolRes.ErrorMessage ?? "Tool execution rejected by policy.");
                            return FinalizeReceipt(receipt, totalSw, tracker);
                        }
                    }
                    receipt.Succeeded = true;
                    return FinalizeReceipt(receipt, totalSw, tracker);
                }

                // Zero tool calls returned
                if (stagedHandle != null) {
                    workbench.SpeculativeSession.AbortStream(draftId);
                    draftFinalized = true;
                }
                if (tc.Kind == ToolChoiceKind.Required || tc.Kind == ToolChoiceKind.NamedFunction) {
                    receipt.ErrorCode = "missing_required_tool_call";
                    receipt.ErrorMessage = "Model returned no tool call despite required tool_choice.";
                    return FinalizeReceipt(receipt, totalSw, tracker);
                }

                receipt.Succeeded = true;
                return FinalizeReceipt(receipt, totalSw, tracker);
            }
        }

        async Task ExecuteNonStreamAsync(
            Uri rootUri,
            AgentTurnRequest request,
            int maxTokens,
            object[] toolsArray,
            ToolChoiceValidationResult tc,
            PromptProgressTracker tracker,
            AgentTurnReceipt receipt,
            List<ToolCall> returnedCalls,
            CancellationToken ct)
        {
            string modelName = request.Model;
            if (string.IsNullOrWhiteSpace(modelName)) {
                using (var probeServer = new ArcaneServer(rootUri.AbsoluteUri, CreateHandler())) {
                    var connectSw = Stopwatch.StartNew();
                    await probeServer.Connect(ct).ConfigureAwait(false);
                    connectSw.Stop();
                    receipt.Timings.ConnectMs = connectSw.Elapsed.TotalMilliseconds;
                    modelName = probeServer.Model;
                }
            }
            receipt.Model = modelName ?? "";

            var messages = new List<object>();
            if (!string.IsNullOrEmpty(request.SystemPrompt))
                messages.Add(new { role = "system", content = request.SystemPrompt });
            foreach (Turn t in request.Messages) {
                var msg = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["role"] = t.Role,
                    ["content"] = t.Text
                };
                if (t.Calls.Count > 0) msg["tool_calls"] = t.Calls.Select(c => c.Message()).ToArray();
                if (t.ToolId != null) msg["tool_call_id"] = t.ToolId;
                messages.Add(msg);
            }

            var reqMap = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["model"] = modelName ?? "",
                ["messages"] = messages,
                ["stream"] = false,
                ["max_tokens"] = maxTokens
            };
            if (request.ReturnProgress) reqMap["return_progress"] = true;
            if (toolsArray != null) reqMap["tools"] = toolsArray;
            if (tc.NormalizedToolChoice != null) reqMap["tool_choice"] = tc.NormalizedToolChoice;

            string reqJson = Json.Write(reqMap);
            HttpMessageHandler handler = CreateHandler();
            bool disposeHandler = true;

            using (var httpClient = new HttpClient(handler, disposeHandler) {
                BaseAddress = rootUri,
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = MaxNonStreamResponseBytes
            })
            using (var reqMsg = new HttpRequestMessage(HttpMethod.Post, "v1/chat/completions")) {
                reqMsg.Content = new StringContent(reqJson, Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(request.SessionId) && ArcaneServer.IsValidSessionId(request.SessionId))
                    reqMsg.Headers.TryAddWithoutValidation("X-Arcane-Session-Id", request.SessionId);

                var infSw = Stopwatch.StartNew();
                using (var resp = await httpClient.SendAsync(reqMsg, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false)) {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    infSw.Stop();
                    receipt.Timings.InferenceMs = infSw.Elapsed.TotalMilliseconds;

                    if (resp.Headers.TryGetValues("X-Arcane-Prefix-Restored", out var restoredVals) &&
                        int.TryParse(restoredVals.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int restored) &&
                        restored >= 0) {
                        receipt.Timings.PrefixRestoredTokens = restored;
                    }

                    if (!resp.IsSuccessStatusCode) {
                        string errDetail = resp.ReasonPhrase ?? ("HTTP " + (int)resp.StatusCode);
                        object errParsed;
                        string dummyCode, dummyMsg;
                        if (ToolChoiceValidator.TryParseStrictJson(body, out errParsed, out dummyCode, out dummyMsg) &&
                            errParsed is IDictionary<string, object> errMap) {
                            var innerErr = Json.Get(errMap, "error");
                            string msg = Json.Str(innerErr, "message") ?? Json.Str(errMap, "error");
                            if (!string.IsNullOrEmpty(msg)) errDetail = msg;
                        }
                        throw new IOException("HTTP " + (int)resp.StatusCode + ": " + Redact(errDetail));
                    }

                    object parsed;
                    string parseCode, parseErr;
                    if (!ToolChoiceValidator.TryParseStrictJson(body, out parsed, out parseCode, out parseErr))
                        throw new IOException("Malformed non-stream JSON response (" + parseCode + "): " + parseErr);

                    var root = parsed as IDictionary<string, object>;
                    if (root == null)
                        throw new IOException("Non-stream JSON response must be an object.");

                    // Optional prompt_progress snapshot in non-stream reply
                    bool hasProgress;
                    PromptProgressEvent progEvent;
                    string progErr;
                    if (!PromptProgressSseParser.TryExtractFromObject(root, out hasProgress, out progEvent, out progErr))
                        throw new IOException("Malformed prompt_progress event: " + progErr);
                    if (hasProgress) {
                        string trackErr;
                        if (!tracker.TryUpdate(progEvent, out trackErr))
                            throw new IOException("Non-monotonic prompt_progress event: " + trackErr);
                        request.OnProgress?.Invoke(progEvent);
                    }

                    var usage = Json.Get(root, "usage") as IDictionary<string, object>;
                    if (usage != null) {
                        receipt.Timings.PromptTokens = ReadNonNegInt(usage, "prompt_tokens");
                        receipt.Timings.CompletionTokens = ReadNonNegInt(usage, "completion_tokens");
                    }

                    var timings = Json.Get(root, "timings") as IDictionary<string, object>;
                    if (timings != null) {
                        receipt.Timings.PromptMs = ReadFiniteDouble(timings, "prompt_ms");
                        receipt.Timings.PrefillTokensPerSecond = ReadFiniteDouble(timings, "prompt_per_second");
                        receipt.Timings.DecodeTokensPerSecond = ReadFiniteDouble(timings, "predicted_per_second");
                    }

                    var choices = Json.Get(root, "choices") as object[];
                    if (choices == null || choices.Length == 0)
                        throw new IOException("Non-stream JSON response missing choices array.");

                    var choice0 = choices[0] as IDictionary<string, object>;
                    if (choice0 == null)
                        throw new IOException("Non-stream JSON response choice[0] must be an object.");

                    receipt.FinishReason = Json.Str(choice0, "finish_reason") ?? "stop";
                    var message = Json.Get(choice0, "message") as IDictionary<string, object>;
                    if (message == null)
                        throw new IOException("Non-stream JSON response choice[0] missing message object.");

                    string content = Json.Str(message, "content") ?? "";
                    string reasoning = Json.Str(message, "reasoning_content") ?? "";
                    receipt.AssistantText = content;
                    receipt.ReasoningText = reasoning;
                    if (!string.IsNullOrEmpty(content))
                        request.OnTextDelta?.Invoke(content);

                    if (Json.Get(message, "tool_calls") is object[] rawCalls) {
                        for (int i = 0; i < rawCalls.Length; i++) {
                            var rc = rawCalls[i] as IDictionary<string, object>;
                            if (rc == null) throw new IOException("Malformed tool_calls entry.");
                            var fn = Json.Get(rc, "function") as IDictionary<string, object>;
                            if (fn == null) throw new IOException("Malformed tool_calls function object.");
                            string id = Json.Str(rc, "id") ?? ("call_" + i);
                            string name = Json.Str(fn, "name") ?? "";
                            string argsStr = Json.Str(fn, "arguments") ?? "";
                            returnedCalls.Add(new ToolCall {
                                Id = id,
                                Name = name,
                                Arguments = argsStr
                            });
                        }
                    }
                }
            }
        }
    }
}
