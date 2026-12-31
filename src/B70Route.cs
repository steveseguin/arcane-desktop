using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // These errors contain local guidance only. Safe to surface in the control
    // planner as well as chat, without copying an untrusted error body.
    internal sealed class ServerAdvice : IOException
    {
        internal const int MaxRetryAfterSeconds = 3600;

        internal readonly bool RefreshModels;
        internal readonly int StatusCode;
        internal readonly string ErrorCode;
        internal readonly bool IsTransient;
        internal readonly bool IsModelSwap;
        internal readonly int? RetryAfterSeconds;

        internal ServerAdvice(
            string text,
            bool refresh = false,
            int statusCode = 0,
            string errorCode = null,
            bool isTransient = false,
            bool isModelSwap = false,
            int? retryAfterSeconds = null) : base(text)
        {
            RefreshModels = refresh;
            StatusCode = statusCode;
            ErrorCode = errorCode;
            IsTransient = isTransient;
            IsModelSwap = isModelSwap;
            RetryAfterSeconds = retryAfterSeconds;
        }

        internal static ServerAdvice Changed() => new ServerAdvice(
            "The server switched models or slots. Reconnect and check the model before continuing.",
            refresh: true, statusCode: 409, errorCode: "slot_changed");
        internal static ServerAdvice Idle() => new ServerAdvice(
            "The server is idle. Load a chat model on the server, then reconnect.",
            refresh: true, statusCode: 503, errorCode: "model_not_found");

        internal static int? ParseRetryAfterHeaderValue(string raw, DateTimeOffset? nowUtc = null)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string trimmed = raw.Trim();
            if (long.TryParse(trimmed, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long delta)) {
                if (delta <= 0) return null;
                return delta > MaxRetryAfterSeconds ? MaxRetryAfterSeconds : (int)delta;
            }
            if (DateTimeOffset.TryParse(trimmed, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var date)) {
                var span = date - (nowUtc ?? DateTimeOffset.UtcNow);
                if (span <= TimeSpan.Zero) return null;
                double secs = Math.Ceiling(span.TotalSeconds);
                if (double.IsNaN(secs) || double.IsInfinity(secs) || secs <= 0) return null;
                return secs > MaxRetryAfterSeconds ? MaxRetryAfterSeconds : (int)secs;
            }
            return null;
        }

        internal static int? ParseRetryAfterSeconds(HttpResponseMessage response, DateTimeOffset? nowUtc = null)
        {
            if (response == null) return null;
            var header = response.Headers.RetryAfter;
            if (header != null) {
                var delay = header.Delta ?? (header.Date - (nowUtc ?? DateTimeOffset.UtcNow));
                if (!delay.HasValue || delay.Value <= TimeSpan.Zero) return null;
                double secs = Math.Ceiling(delay.Value.TotalSeconds);
                if (double.IsNaN(secs) || double.IsInfinity(secs) || secs <= 0) return null;
                return secs > MaxRetryAfterSeconds ? MaxRetryAfterSeconds : (int)secs;
            }
            if (response.Headers.TryGetValues("Retry-After", out var values)) {
                foreach (var v in values) {
                    var parsed = ParseRetryAfterHeaderValue(v, nowUtc);
                    if (parsed.HasValue) return parsed;
                }
            }
            return null;
        }

        internal static bool IsModelSwapCode(string code) =>
            code == "model_loading" || code == "model_reloading" || code == "model_unloading";

        internal static ServerAdvice Failure(int status,string code,HttpResponseMessage response=null)
        {
            if (code=="slot_changed") return Changed();
            if (code=="voice_server_required") return new ServerAdvice(
                "This Arcane server requires --voice-server for standalone speech or transcription.",
                refresh: false, statusCode: status != 0 ? status : 501, errorCode: "voice_server_required");
            if (IsModelSwapCode(code)) {
                int? retry = ParseRetryAfterSeconds(response);
                string phase = code == "model_loading" ? "loading"
                    : code == "model_reloading" ? "reloading"
                    : "unloading";
                string suffix = retry.HasValue
                    ? " Try again in " + retry.Value + (retry.Value == 1 ? " second." : " seconds.")
                    : " Try again shortly.";
                return new ServerAdvice(
                    "The requested model is currently " + phase + "." + suffix,
                    refresh: code == "model_unloading",
                    statusCode: status != 0 ? status : 503,
                    errorCode: code,
                    isTransient: true,
                    isModelSwap: true,
                    retryAfterSeconds: retry);
            }
            if (code=="model_not_found") return status==503 ? Idle() : new ServerAdvice(
                "The selected model is no longer available. Reconnect to see the current models.",
                refresh: true, statusCode: status != 0 ? status : 404, errorCode: "model_not_found");
            if (status==401 || status==403) return new ServerAdvice(
                "Server access denied. Check the address, API key and model permissions.",
                refresh: false, statusCode: status, errorCode: code ?? "access_denied");
            bool rejected=status==503 && response!=null &&
                response.Headers.TryGetValues("X-Arcane-Admission",out var flags) && flags.Contains("rejected");
            if (status==429 || rejected || code=="server_busy" || code=="worker_busy" || code=="overloaded_error") {
                string why=rejected ? "The server is full. This request was not queued." :
                    code=="worker_busy" ? "The server is busy and cannot switch models." :
                    status==429 ? "The server is limiting requests." : "The server is busy.";
                int? retry = ParseRetryAfterSeconds(response);
                string resolvedCode = rejected ? "admission_rejected" : (code ?? (status == 429 ? "rate_limited" : "server_busy"));
                if (retry.HasValue) {
                    return new ServerAdvice(
                        why+" Try again in "+retry.Value+(retry.Value==1 ? " second." : " seconds."),
                        refresh: false, statusCode: status, errorCode: resolvedCode,
                        isTransient: true, isModelSwap: false, retryAfterSeconds: retry);
                }
                return new ServerAdvice(
                    why+" Wait for capacity, then try again.",
                    refresh: false, statusCode: status, errorCode: resolvedCode,
                    isTransient: true, isModelSwap: false, retryAfterSeconds: null);
            }
            return null;
        }
    }

    // The daemon can route a model ID to several replicas. A named slot, by
    // contrast, must still resolve to that slot and the original model.
    internal sealed class B70Route
    {
        readonly string model,slot;
        internal readonly string HealthPath;

        static string Header(HttpResponseMessage response,string name)
        {
            if (!response.Headers.TryGetValues(name,out var values)) return null;
            string[] items=values.Take(2).ToArray();
            if (items.Length!=1 || string.IsNullOrWhiteSpace(items[0]) || items[0].Length>512 ||
                items[0].Any(char.IsControl)) throw ServerAdvice.Changed();
            return items[0];
        }

        B70Route(string selected,string id,string name)
        {
            HealthPath="health?model="+Uri.EscapeDataString(selected);
            string key=selected.EndsWith("+ctx",StringComparison.Ordinal) ?
                selected.Substring(0,selected.Length-4) : selected;
            model=id;
            if (key==name) slot=name;
            else if (key!=id && key!=id+"-chat") throw ServerAdvice.Changed();
        }

        internal static B70Route Read(string selected,HttpResponseMessage response,object health)
        {
            string id=Header(response,"X-B70-Model"), name=Header(response,"X-B70-Slot");
            if (name==null) throw ServerAdvice.Changed();
            if (id==null) return null; // Legacy servers advertised only the slot.
            if (id!=Json.Str(health,"model")) throw ServerAdvice.Changed();
            return new B70Route(selected,id,name);
        }

        internal void Verify(HttpResponseMessage response,object health=null)
        {
            string name=Header(response,"X-B70-Slot");
            if (name==null || (slot!=null && name!=slot) || Header(response,"X-B70-Model")!=model)
                throw ServerAdvice.Changed();
            if (health!=null && (model!=Json.Str(health,"model") ||
                Equals(Json.Get(Json.Get(health,"client_capabilities"),"chat"),false)))
                throw ServerAdvice.Changed();
        }

        // Report what the worker actually exposed, never a guessed queue
        // position. Counts refer to this health snapshot, not the next request.
        internal static string Snapshot(HttpResponseMessage response,object health)
        {
            var lines=new List<string>();
            string name=Header(response,"X-B70-Slot"), id=Header(response,"X-B70-Model");
            if (name!=null) lines.Add("Slot "+name+(id!=null && id!=name ? " · Model "+id : ""));
            if (Json.Get(health,"max_concurrent_generations") is int max && max>0)
                lines.Add("Parallel generations: "+max);
            if (Json.Get(health,"replica_status") is object[] replicas && replicas.Length>0 &&
                replicas.All(r=>Json.Get(r,"waiting_requests") is int n && n>=0))
                lines.Add("Waiting requests: "+replicas.Sum(r=>(long)(int)Json.Get(r,"waiting_requests")));
            if (Json.Get(health,"in_flight_admitted") is int admitted && Json.Get(health,"max_in_flight") is int limit &&
                admitted>=0 && admitted<=limit && limit>0) lines.Add($"Requests admitted: {admitted} of {limit}");
            if (Json.Get(health,"ready_replicas") is int ready && Json.Get(health,"replicas") is int total &&
                ready>=0 && ready<total) lines.Add($"Workers ready: {ready} of {total}");
            if (Json.Flag(health,"native_omni")) lines.Add("Native omni active");
            var budget=Json.Get(health,"host_cache_budget");
            string cacheStatus=Json.Str(budget,"status");
            string cacheWarn=Json.Str(budget,"warning");
            if (!string.IsNullOrWhiteSpace(cacheWarn)) {
                string cleanWarn=Regex.Replace(cacheWarn,"[\\p{Cc}\\s]+"," ").Trim();
                if (cleanWarn.Length>280) cleanWarn=cleanWarn.Substring(0,277)+"...";
                if (cleanWarn.Length>0) {
                    string prefix=string.Equals(cacheStatus,"unsafe",StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cacheStatus,"invalid_config",StringComparison.OrdinalIgnoreCase)
                        ? "Host RAM warning: " : "Host RAM note: ";
                    lines.Add(prefix+cleanWarn);
                }
            }
            return lines.Count==0 ? "" : "\nLast checked "+DateTime.Now.ToString("T")+"\n"+string.Join("\n",lines);
        }
    }
}
