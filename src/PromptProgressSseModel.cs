using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    internal enum PromptProgressParseStatus
    {
        Ignored,
        Parsed,
        Error
    }

    // U2 model for llama.cpp and Arcane `return_progress: true` SSE `prompt_progress` payloads.
    internal sealed class PromptProgressEvent
    {
        internal long Total { get; }
        internal long Cache { get; }
        internal long Processed { get; }
        internal double TimeMs { get; }

        internal long CompletedTokens
        {
            get
            {
                if (Cache > long.MaxValue - Processed) return long.MaxValue;
                return Processed + Cache;
            }
        }

        internal long RemainingTokens
        {
            get
            {
                if (Total <= 0) return 0;
                long done = CompletedTokens;
                return done >= Total ? 0 : Total - done;
            }
        }

        internal bool IsComplete => Total > 0 && CompletedTokens >= Total;

        internal bool IsCacheOnlyComplete => IsComplete && Processed == 0 && Cache > 0;

        internal double ProgressFraction
        {
            get
            {
                if (Total <= 0) return 0.0;
                double fraction = (double)CompletedTokens / (double)Total;
                if (double.IsNaN(fraction) || fraction <= 0.0) return 0.0;
                if (double.IsInfinity(fraction) || fraction >= 1.0) return 1.0;
                return fraction;
            }
        }

        internal double Percent => ProgressFraction * 100.0;

        internal double PrefillTokensPerSecond
        {
            get
            {
                if (Processed <= 0 || TimeMs <= 0.0 || double.IsNaN(TimeMs) || double.IsInfinity(TimeMs))
                    return 0.0;
                double rate = ((double)Processed * 1000.0) / TimeMs;
                return double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0.0 ? 0.0 : rate;
            }
        }

        internal double? EstimatedRemainingMs
        {
            get
            {
                if (Total <= 0) return null;
                if (IsComplete) return 0.0;
                double tps = PrefillTokensPerSecond;
                if (tps <= 0.0) return null;
                double eta = ((double)RemainingTokens * 1000.0) / tps;
                if (double.IsNaN(eta) || double.IsInfinity(eta) || eta < 0.0) return null;
                return eta;
            }
        }

        internal PromptProgressEvent(long total, long cache, long processed, double timeMs)
        {
            if (total < 0) throw new ArgumentOutOfRangeException(nameof(total), "total must be non-negative.");
            if (cache < 0) throw new ArgumentOutOfRangeException(nameof(cache), "cache must be non-negative.");
            if (processed < 0) throw new ArgumentOutOfRangeException(nameof(processed), "processed must be non-negative.");
            if (double.IsNaN(timeMs) || double.IsInfinity(timeMs) || timeMs < 0.0)
                throw new ArgumentOutOfRangeException(nameof(timeMs), "time_ms must be a finite non-negative number.");

            Total = total;
            Cache = cache;
            Processed = processed;
            TimeMs = timeMs;
        }
    }

    // Strict fail-closed parser for raw SSE lines and JSON payloads carrying `prompt_progress`.
    internal static class PromptProgressSseParser
    {
        internal const int MaxLineBytes = 1024 * 1024;

        static JavaScriptSerializer CreateSerializer() =>
            new JavaScriptSerializer { MaxJsonLength = MaxLineBytes, RecursionLimit = 32 };

        static bool TryReadNonNegInt64(IDictionary<string, object> map, string key, bool required, out long value, out string error)
        {
            value = 0;
            error = null;
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) {
                if (required) {
                    error = "Missing required prompt_progress integer field '" + key + "'.";
                    return false;
                }
                return true;
            }

            if (raw is int i) {
                if (i < 0) {
                    error = "prompt_progress field '" + key + "' must be non-negative.";
                    return false;
                }
                value = i;
                return true;
            }
            if (raw is long l) {
                if (l < 0) {
                    error = "prompt_progress field '" + key + "' must be non-negative.";
                    return false;
                }
                value = l;
                return true;
            }
            if (raw is decimal dec) {
                if (dec < 0m || decimal.Truncate(dec) != dec || dec > long.MaxValue) {
                    error = "prompt_progress field '" + key + "' must be a non-negative whole integer.";
                    return false;
                }
                value = (long)dec;
                return true;
            }
            if (raw is double d) {
                if (double.IsNaN(d) || double.IsInfinity(d) || d < 0.0 || Math.Floor(d) != d || d >= 9223372036854775808.0) {
                    error = "prompt_progress field '" + key + "' must be a finite non-negative whole integer.";
                    return false;
                }
                value = (long)d;
                return true;
            }

            error = "prompt_progress field '" + key + "' must be a non-negative integer.";
            return false;
        }

        static bool TryReadNonNegFiniteDouble(IDictionary<string, object> map, string key, bool required, out double value, out string error)
        {
            value = 0.0;
            error = null;
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) {
                if (required) {
                    error = "Missing required prompt_progress numeric field '" + key + "'.";
                    return false;
                }
                return true;
            }

            double d;
            if (raw is int i) d = i;
            else if (raw is long l) d = l;
            else if (raw is decimal dec) d = (double)dec;
            else if (raw is double dbl) d = dbl;
            else {
                error = "prompt_progress field '" + key + "' must be a finite non-negative number.";
                return false;
            }

            if (double.IsNaN(d) || double.IsInfinity(d) || d < 0.0) {
                error = "prompt_progress field '" + key + "' must be a finite non-negative number.";
                return false;
            }
            value = d;
            return true;
        }

        internal static bool TryParseProgressMap(IDictionary<string, object> map, out PromptProgressEvent progressEvent, out string error)
        {
            progressEvent = null;
            error = null;
            if (map == null) {
                error = "prompt_progress payload must be a JSON object.";
                return false;
            }

            long total, cache, processed;
            double timeMs;
            if (!TryReadNonNegInt64(map, "total", required: true, out total, out error)) return false;
            if (!TryReadNonNegInt64(map, "cache", required: false, out cache, out error)) return false;
            if (!TryReadNonNegInt64(map, "processed", required: true, out processed, out error)) return false;
            if (!TryReadNonNegFiniteDouble(map, "time_ms", required: false, out timeMs, out error)) return false;

            progressEvent = new PromptProgressEvent(total, cache, processed, timeMs);
            return true;
        }

        internal static bool TryExtractFromObject(
            object payloadObj,
            out bool hasProgressField,
            out PromptProgressEvent progressEvent,
            out string error)
        {
            hasProgressField = false;
            progressEvent = null;
            error = null;

            var root = payloadObj as IDictionary<string, object>;
            if (root == null) return true;

            object nested;
            if (root.TryGetValue("prompt_progress", out nested)) {
                if (nested == null) return true;
                hasProgressField = true;
                var nestedMap = nested as IDictionary<string, object>;
                if (nestedMap == null) {
                    error = "Field 'prompt_progress' must be a JSON object.";
                    return false;
                }
                return TryParseProgressMap(nestedMap, out progressEvent, out error);
            }

            object rawType;
            if (root.TryGetValue("type", out rawType) && rawType is string typeStr &&
                string.Equals(typeStr, "prompt_progress", StringComparison.Ordinal)) {
                hasProgressField = true;
                return TryParseProgressMap(root, out progressEvent, out error);
            }

            // Support bare standalone llama.cpp progress frames lacking a `choices` envelope.
            if (!root.ContainsKey("choices") && root.ContainsKey("total") && root.ContainsKey("processed") &&
                (root.ContainsKey("cache") || root.ContainsKey("time_ms"))) {
                hasProgressField = true;
                return TryParseProgressMap(root, out progressEvent, out error);
            }

            return true;
        }

        internal static PromptProgressParseStatus ParseJsonPayload(
            string json,
            out PromptProgressEvent progressEvent,
            out string error)
        {
            progressEvent = null;
            error = null;

            if (string.IsNullOrWhiteSpace(json)) return PromptProgressParseStatus.Ignored;
            string trimmed = json.Trim();
            if (trimmed == "[DONE]") return PromptProgressParseStatus.Ignored;
            if (Encoding.UTF8.GetByteCount(trimmed) > MaxLineBytes) {
                error = "SSE JSON payload exceeded " + MaxLineBytes + " byte limit.";
                return PromptProgressParseStatus.Error;
            }
            if (ArcaneP2PBridgeClient.HasInvalidBareJsonToken(trimmed)) {
                error = "SSE JSON payload contains an invalid bare token (such as NaN, Infinity, or undefined).";
                return PromptProgressParseStatus.Error;
            }
            string dupPath;
            if (CatalogV2Validator.TryFindDuplicateJsonKey(trimmed, out dupPath)) {
                error = "SSE JSON payload contains duplicate key '" + dupPath + "'.";
                return PromptProgressParseStatus.Error;
            }

            object parsed;
            try {
                parsed = CreateSerializer().DeserializeObject(trimmed);
            } catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException) {
                error = "Malformed SSE JSON payload: " + ex.Message;
                return PromptProgressParseStatus.Error;
            }

            bool hasProgress;
            if (!TryExtractFromObject(parsed, out hasProgress, out progressEvent, out error))
                return PromptProgressParseStatus.Error;
            return hasProgress ? PromptProgressParseStatus.Parsed : PromptProgressParseStatus.Ignored;
        }

        internal static PromptProgressParseStatus ParseSseLine(
            string rawLine,
            out PromptProgressEvent progressEvent,
            out string error)
        {
            progressEvent = null;
            error = null;

            if (rawLine == null) return PromptProgressParseStatus.Ignored;
            if (Encoding.UTF8.GetByteCount(rawLine) > MaxLineBytes) {
                error = "SSE line exceeded " + MaxLineBytes + " byte limit.";
                return PromptProgressParseStatus.Error;
            }

            string line = rawLine.TrimEnd('\r', '\n');
            if (line.Length == 0 || string.IsNullOrWhiteSpace(line))
                return PromptProgressParseStatus.Ignored;
            // SSE comment / keepalive frame (": keep-alive", ": ping", ":").
            if (line[0] == ':')
                return PromptProgressParseStatus.Ignored;
            // Ignore non-data SSE control fields (event:, id:, retry:).
            if (line.StartsWith("event:", StringComparison.Ordinal) ||
                line.StartsWith("id:", StringComparison.Ordinal) ||
                line.StartsWith("retry:", StringComparison.Ordinal))
                return PromptProgressParseStatus.Ignored;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) {
                error = "Unexpected SSE line without 'data:' prefix.";
                return PromptProgressParseStatus.Error;
            }

            string payload = line.Substring(5).Trim();
            if (payload.Length == 0 || payload == "[DONE]")
                return PromptProgressParseStatus.Ignored;

            return ParseJsonPayload(payload, out progressEvent, out error);
        }

        internal static bool TryParseSseLine(string rawLine, out PromptProgressEvent progressEvent, out string error) =>
            ParseSseLine(rawLine, out progressEvent, out error) == PromptProgressParseStatus.Parsed;
    }

    // Tracks monotonic prefill progress across multi-chunk SSE streams.
    // Rejects backwards regression in `processed + cache`, shrinking `total`, or backwards `time_ms` unless Reset() is called.
    internal sealed class PromptProgressTracker
    {
        internal PromptProgressEvent Latest { get; private set; }
        internal int UpdateCount { get; private set; }
        internal bool HasProgress => Latest != null;

        internal void Reset()
        {
            Latest = null;
            UpdateCount = 0;
        }

        internal bool TryUpdate(PromptProgressEvent candidate, out string error)
        {
            error = null;
            if (candidate == null) {
                error = "Progress event must not be null.";
                return false;
            }
            if (candidate.Total < 0 || candidate.Cache < 0 || candidate.Processed < 0 ||
                double.IsNaN(candidate.TimeMs) || double.IsInfinity(candidate.TimeMs) || candidate.TimeMs < 0.0) {
                error = "Progress event contains negative or non-finite values.";
                return false;
            }

            PromptProgressEvent prev = Latest;
            if (prev != null) {
                if (candidate.Total < prev.Total) {
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "prompt_progress total regressed from {0} to {1}.",
                        prev.Total, candidate.Total);
                    return false;
                }
                if (candidate.CompletedTokens < prev.CompletedTokens) {
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "prompt_progress completed tokens (processed + cache) regressed from {0} to {1}.",
                        prev.CompletedTokens, candidate.CompletedTokens);
                    return false;
                }
                if (candidate.TimeMs < prev.TimeMs) {
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "prompt_progress time_ms regressed from {0:R} to {1:R}.",
                        prev.TimeMs, candidate.TimeMs);
                    return false;
                }
            }

            Latest = candidate;
            UpdateCount++;
            return true;
        }

        internal bool TryProcessSseLine(
            string rawLine,
            out PromptProgressParseStatus status,
            out PromptProgressEvent progressEvent,
            out string error)
        {
            status = PromptProgressSseParser.ParseSseLine(rawLine, out progressEvent, out error);
            if (status != PromptProgressParseStatus.Parsed) return false;
            if (!TryUpdate(progressEvent, out error)) {
                status = PromptProgressParseStatus.Error;
                return false;
            }
            return true;
        }
    }
}
