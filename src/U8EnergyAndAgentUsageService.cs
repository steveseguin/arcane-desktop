// Pure C# 7.3 / .NET Framework 4.x port of u8_energy_and_agent_usage_ref/u8_usage_telemetry.py (MIT-0)
// Backlog U8: Per-Agent Token & Energy (J/tok) Telemetry
//
// Guarantees:
//   - Zero-secret HMAC-SHA256 agent attribution (ephemeral 32-byte CSPRNG salt by default;
//     raw API keys/tokens are never stored, logged, or exported).
//   - Defense-in-depth label scrubbing for accidental secrets in client/model/gpu_id.
//   - Linux hwmon energy*_input (uJ) wraparound math + power*_average (uW) trapezoidal fallback
//     + pluggable NVML / Windows JSON sample ingestion.
//   - Strict NOT_MEASURED sentinel when telemetry is missing, stale, future-skewed, NaN/Inf,
//     negative, ambiguous, corrupt, or implausible (never fabricates 0).
//   - Strict T=0 (t0_greedy) vs T>0 (t_gt_0) and quality bucket separation (lossless/balanced/speed).
//   - Bounded ring buffer + capped lifetime bucket map with per-mode overflow collapse +
//     deterministic JSON, /ui strip JSON, Prometheus 0.0.4, and b70 top text exporters.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal static class U8Constants
    {
        internal const string SchemaVersion = "arcane.usage.v1";
        internal const string UiStripSchemaVersion = "arcane.ui_telemetry_strip.v1";

        internal const string EnergyStatusMeasured = "MEASURED";
        internal const string EnergyStatusNotMeasured = "NOT_MEASURED";

        internal const string SensorSourceHwmonEnergy = "hwmon_energy_uj";
        internal const string SensorSourceHwmonPower = "hwmon_power_uw_trapezoid";
        internal const string SensorSourceNvmlJson = "nvml_json";
        internal const string SensorSourceWindowsJson = "windows_json";
        internal const string SensorSourceNone = "none";

        internal const string EnergyMethodCounterDelta = "counter_delta";
        internal const string EnergyMethodCounterWrap = "counter_delta_wraparound";
        internal const string EnergyMethodPowerTrapezoid = "power_trapezoid";

        internal static readonly string[] QualityModes = { "lossless", "balanced", "speed" };
        internal static readonly string[] SamplingBuckets = { "t0_greedy", "t_gt_0" };

        internal static readonly Dictionary<string, string> QualityDisplay =
            new Dictionary<string, string>(StringComparer.Ordinal) {
                ["lossless"] = "Lossless",
                ["balanced"] = "Balanced",
                ["speed"] = "Speed"
            };

        internal static readonly Dictionary<string, string> SamplingDisplay =
            new Dictionary<string, string>(StringComparer.Ordinal) {
                ["t0_greedy"] = "T=0",
                ["t_gt_0"] = "T>0"
            };

        internal const int DefaultMaxEvents = 4096;
        internal const int DefaultMaxBuckets = 512;
        internal const double DefaultStaleAfterS = 5.0;
        internal const double DefaultMaxPlausibleWatts = 2000.0;
        internal const int DefaultKeyPrefixHex = 12;
        internal const int MaxLabelLen = 64;
        internal const int MaxSysfsBytes = 256;
        internal const int MaxJsonSampleBytes = 65536;

        internal static readonly double[] TtftHistBoundsMs = {
            1.0, 2.0, 5.0, 10.0, 15.0, 20.0, 30.0, 40.0, 50.0, 75.0,
            100.0, 125.0, 150.0, 200.0, 250.0, 350.0, 500.0, 750.0, 1000.0, 1500.0,
            2000.0, 3000.0, 5000.0, 7500.0, 10000.0, 15000.0, 30000.0, 60000.0, 120000.0,
            double.PositiveInfinity
        };

        internal static readonly HashSet<string> AllowedJsonSources =
            new HashSet<string>(StringComparer.Ordinal) {
                SensorSourceNvmlJson,
                SensorSourceWindowsJson
            };

        internal static readonly HashSet<string> AllowedJsonKeys =
            new HashSet<string>(StringComparer.Ordinal) {
                "timestamp_s",
                "gpu_id",
                "source",
                "energy_uj",
                "energy_mj",
                "counter_max_uj",
                "counter_max_mj",
                "power_uw",
                "power_mw",
                "power_w",
                "vram_used_mib"
            };
    }

    // Strict RFC 8259 recursive-descent JSON parser distinguishing integers, floats,
    // booleans, strings, null, arrays, and objects. Rejects duplicate keys, NaN/Infinity,
    // trailing commas, comments, unescaped control characters, invalid UTF-8, and oversized inputs.
    internal static class U8StrictJsonParser
    {
        const int MaxDepth = 64;
        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        internal static object ParseBytes(byte[] rawBytes, int maxBytes = U8Constants.MaxJsonSampleBytes)
        {
            if (rawBytes == null) throw new FormatException("json_invalid_type");
            if (rawBytes.Length > maxBytes) throw new FormatException("json_too_large");
            string text;
            try {
                text = StrictUtf8.GetString(rawBytes);
            } catch (DecoderFallbackException) {
                throw new FormatException("json_invalid_utf8");
            }
            return ParseCore(text);
        }

        internal static object ParseString(string rawText, int maxBytes = U8Constants.MaxJsonSampleBytes)
        {
            if (rawText == null) throw new FormatException("json_invalid_type");
            int byteCount;
            try {
                byteCount = StrictUtf8.GetByteCount(rawText);
            } catch (EncoderFallbackException) {
                throw new FormatException("json_invalid_utf8");
            }
            if (byteCount > maxBytes) throw new FormatException("json_too_large");
            return ParseCore(rawText);
        }

        static object ParseCore(string text)
        {
            var reader = new Reader(text);
            reader.SkipWs();
            object value = reader.ReadValue(0);
            reader.SkipWs();
            if (!reader.AtEnd)
                throw new FormatException("json_trailing_data");
            return value;
        }

        struct Reader
        {
            readonly string s;
            int pos;

            internal Reader(string s)
            {
                this.s = s;
                this.pos = 0;
            }

            internal bool AtEnd => pos >= s.Length;

            internal void SkipWs()
            {
                while (pos < s.Length) {
                    char c = s[pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
                    else break;
                }
            }

            internal object ReadValue(int depth)
            {
                if (depth > MaxDepth) throw new FormatException("json_max_depth");
                SkipWs();
                if (AtEnd) throw new FormatException("json_unexpected_eof");
                char c = s[pos];
                if (c == '{') return ReadObject(depth + 1);
                if (c == '[') return ReadArray(depth + 1);
                if (c == '"') return ReadString();
                if (c == 't') return ReadLiteral("true", true);
                if (c == 'f') return ReadLiteral("false", false);
                if (c == 'n') {
                    if (MatchWord("null")) return null;
                    throw new FormatException("json_invalid_token");
                }
                if (c == 'N' && MatchWord("NaN")) throw new FormatException("json_nonfinite_NaN");
                if (c == 'I' && MatchWord("Infinity")) throw new FormatException("json_nonfinite_Infinity");
                if (c == '-' && pos + 1 < s.Length && s[pos + 1] == 'I') {
                    pos++;
                    if (MatchWord("Infinity")) throw new FormatException("json_nonfinite_-Infinity");
                    throw new FormatException("json_invalid_token");
                }
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                throw new FormatException("json_invalid_token");
            }

            bool MatchWord(string word)
            {
                if (pos + word.Length > s.Length) return false;
                if (string.CompareOrdinal(s, pos, word, 0, word.Length) != 0) return false;
                pos += word.Length;
                return true;
            }

            object ReadLiteral(string word, object result)
            {
                if (!MatchWord(word)) throw new FormatException("json_invalid_token");
                return result;
            }

            Dictionary<string, object> ReadObject(int depth)
            {
                pos++; // '{'
                var obj = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWs();
                if (AtEnd) throw new FormatException("json_unexpected_eof");
                if (s[pos] == '}') {
                    pos++;
                    return obj;
                }
                while (true) {
                    SkipWs();
                    if (AtEnd || s[pos] != '"') throw new FormatException("json_expected_key");
                    string key = ReadString();
                    if (obj.ContainsKey(key)) throw new FormatException("json_duplicate_key");
                    SkipWs();
                    if (AtEnd || s[pos] != ':') throw new FormatException("json_expected_colon");
                    pos++;
                    object val = ReadValue(depth);
                    obj[key] = val;
                    SkipWs();
                    if (AtEnd) throw new FormatException("json_unexpected_eof");
                    if (s[pos] == '}') {
                        pos++;
                        return obj;
                    }
                    if (s[pos] != ',') throw new FormatException("json_expected_comma");
                    pos++;
                }
            }

            List<object> ReadArray(int depth)
            {
                pos++; // '['
                var arr = new List<object>();
                SkipWs();
                if (AtEnd) throw new FormatException("json_unexpected_eof");
                if (s[pos] == ']') {
                    pos++;
                    return arr;
                }
                while (true) {
                    arr.Add(ReadValue(depth));
                    SkipWs();
                    if (AtEnd) throw new FormatException("json_unexpected_eof");
                    if (s[pos] == ']') {
                        pos++;
                        return arr;
                    }
                    if (s[pos] != ',') throw new FormatException("json_expected_comma");
                    pos++;
                }
            }

            string ReadString()
            {
                pos++; // '"'
                var sb = new StringBuilder();
                while (pos < s.Length) {
                    char c = s[pos++];
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) throw new FormatException("json_control_char");
                    if (c == '\\') {
                        if (AtEnd) throw new FormatException("json_unexpected_eof");
                        char esc = s[pos++];
                        switch (esc) {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                ushort u1 = ReadHex4();
                                if (char.IsHighSurrogate((char)u1)) {
                                    if (pos + 6 > s.Length || s[pos] != '\\' || s[pos + 1] != 'u')
                                        throw new FormatException("json_invalid_surrogate");
                                    pos += 2;
                                    ushort u2 = ReadHex4();
                                    if (!char.IsLowSurrogate((char)u2))
                                        throw new FormatException("json_invalid_surrogate");
                                    sb.Append((char)u1);
                                    sb.Append((char)u2);
                                } else if (char.IsLowSurrogate((char)u1)) {
                                    throw new FormatException("json_invalid_surrogate");
                                } else {
                                    sb.Append((char)u1);
                                }
                                break;
                            default:
                                throw new FormatException("json_invalid_escape");
                        }
                    } else {
                        sb.Append(c);
                    }
                }
                throw new FormatException("json_unterminated_string");
            }

            ushort ReadHex4()
            {
                if (pos + 4 > s.Length) throw new FormatException("json_invalid_unicode");
                int val = 0;
                for (int i = 0; i < 4; i++) {
                    char h = s[pos++];
                    int d;
                    if (h >= '0' && h <= '9') d = h - '0';
                    else if (h >= 'a' && h <= 'f') d = 10 + (h - 'a');
                    else if (h >= 'A' && h <= 'F') d = 10 + (h - 'A');
                    else throw new FormatException("json_invalid_unicode");
                    val = (val << 4) | d;
                }
                return (ushort)val;
            }

            object ReadNumber()
            {
                int start = pos;
                bool neg = false;
                if (s[pos] == '-') {
                    neg = true;
                    pos++;
                    if (AtEnd) throw new FormatException("json_invalid_number");
                }
                if (s[pos] == '0') {
                    pos++;
                    if (pos < s.Length && s[pos] >= '0' && s[pos] <= '9')
                        throw new FormatException("json_leading_zero");
                } else if (s[pos] >= '1' && s[pos] <= '9') {
                    while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
                } else {
                    throw new FormatException("json_invalid_number");
                }

                bool isFloat = false;
                if (pos < s.Length && s[pos] == '.') {
                    isFloat = true;
                    pos++;
                    if (AtEnd || s[pos] < '0' || s[pos] > '9')
                        throw new FormatException("json_invalid_number");
                    while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
                }
                if (pos < s.Length && (s[pos] == 'e' || s[pos] == 'E')) {
                    isFloat = true;
                    pos++;
                    if (pos < s.Length && (s[pos] == '+' || s[pos] == '-')) pos++;
                    if (AtEnd || s[pos] < '0' || s[pos] > '9')
                        throw new FormatException("json_invalid_number");
                    while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
                }

                string token = s.Substring(start, pos - start);
                if (!isFloat) {
                    if (!neg) {
                        ulong uv;
                        if (ulong.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out uv))
                            return uv;
                    } else {
                        long lv;
                        if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out lv))
                            return lv;
                    }
                    // Integer larger than 64 bits: fail closed via special double marker if used as int.
                    double ov;
                    if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out ov) ||
                        double.IsNaN(ov) || double.IsInfinity(ov)) {
                        throw new FormatException("json_number_overflow");
                    }
                    return ov;
                }

                double dv;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out dv) ||
                    double.IsNaN(dv) || double.IsInfinity(dv)) {
                    throw new FormatException("json_nonfinite_number");
                }
                return dv == 0.0 ? 0.0 : dv;
            }
        }
    }

    // Deterministic sorted-key JSON writer rejecting NaN/Infinity (allow_nan=False).
    internal static class U8JsonWriter
    {
        internal static string Serialize(object value, int indent = 0)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        static void WriteIndent(StringBuilder sb, int indent, int level)
        {
            if (indent <= 0) return;
            sb.Append('\n');
            sb.Append(' ', indent * level);
        }

        static void WriteValue(StringBuilder sb, object value, int indent, int level)
        {
            if (value == null) {
                sb.Append("null");
                return;
            }
            if (value is bool b) {
                sb.Append(b ? "true" : "false");
                return;
            }
            if (value is string str) {
                WriteString(sb, str);
                return;
            }
            if (value is int iv) {
                sb.Append(iv.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long lv) {
                sb.Append(lv.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is ulong ulv) {
                sb.Append(ulv.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double dv) {
                if (double.IsNaN(dv) || double.IsInfinity(dv))
                    throw new ArgumentException("Out of range float values are not JSON compliant.");
                if (dv == 0.0) dv = 0.0;
                string f = dv.ToString("G15", CultureInfo.InvariantCulture);
                if (f.IndexOf('.') < 0 && f.IndexOf('E') < 0 && f.IndexOf('e') < 0)
                    f += ".0";
                sb.Append(f);
                return;
            }
            if (value is float fv) {
                double fd = fv;
                if (double.IsNaN(fd) || double.IsInfinity(fd))
                    throw new ArgumentException("Out of range float values are not JSON compliant.");
                if (fd == 0.0) fd = 0.0;
                string f = fd.ToString("G9", CultureInfo.InvariantCulture);
                if (f.IndexOf('.') < 0 && f.IndexOf('E') < 0 && f.IndexOf('e') < 0)
                    f += ".0";
                sb.Append(f);
                return;
            }
            if (value is IDictionary dict) {
                var pairs = new List<KeyValuePair<string, object>>();
                foreach (DictionaryEntry entry in dict)
                    pairs.Add(new KeyValuePair<string, object>(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "", entry.Value));
                pairs.Sort((a, bPair) => string.CompareOrdinal(a.Key, bPair.Key));
                if (pairs.Count == 0) {
                    sb.Append("{}");
                    return;
                }
                sb.Append('{');
                for (int i = 0; i < pairs.Count; i++) {
                    if (i > 0) sb.Append(',');
                    WriteIndent(sb, indent, level + 1);
                    WriteString(sb, pairs[i].Key);
                    sb.Append(indent > 0 ? ": " : ":");
                    WriteValue(sb, pairs[i].Value, indent, level + 1);
                }
                WriteIndent(sb, indent, level);
                sb.Append('}');
                return;
            }
            if (value is IEnumerable seq) {
                var items = new List<object>();
                foreach (object item in seq) items.Add(item);
                if (items.Count == 0) {
                    sb.Append("[]");
                    return;
                }
                sb.Append('[');
                for (int i = 0; i < items.Count; i++) {
                    if (i > 0) sb.Append(',');
                    WriteIndent(sb, indent, level + 1);
                    WriteValue(sb, items[i], indent, level + 1);
                }
                WriteIndent(sb, indent, level);
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
        }

        static void WriteString(StringBuilder sb, string text)
        {
            sb.Append('"');
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    internal static class U8Sanitizer
    {
        static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

        static readonly Regex SafeSlugRegex = new Regex(
            @"[^a-zA-Z0-9._:/-]+",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        static readonly Regex BearerPrefixRegex = new Regex(
            @"^\s*bearer\s+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        static readonly Regex PromMetricNameRegex = new Regex(
            @"^[a-zA-Z_:][a-zA-Z0-9_:]*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        static readonly Regex AsciiIntRegex = new Regex(
            @"^[0-9]+$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        static readonly Regex[] SecretPatterns = {
            new Regex(@"\bbearer\s+\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bsk[-_][A-Za-z0-9._-]{10,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bhf_[A-Za-z0-9]{10,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bgh[pousr]_[A-Za-z0-9]{10,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:nvapi|xai|gsk)[-_][A-Za-z0-9._-]{10,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:b70|arcane)[-_](?:key|tok|token|secret|live|sk)[-_][A-Za-z0-9._-]{6,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:api[-_]?key|token|secret|password)\s*[=:]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"[A-Za-z0-9+/=]{32,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)
        };

        static readonly KeyValuePair<string, string>[] ClientAliases = {
            new KeyValuePair<string, string>("claude code", "claude-code"),
            new KeyValuePair<string, string>("claude-code", "claude-code"),
            new KeyValuePair<string, string>("claudecode", "claude-code"),
            new KeyValuePair<string, string>("anthropic", "claude-code"),
            new KeyValuePair<string, string>("codex", "codex"),
            new KeyValuePair<string, string>("odysseus", "odysseus"),
            new KeyValuePair<string, string>("opencode", "opencode"),
            new KeyValuePair<string, string>("open-code", "opencode"),
            new KeyValuePair<string, string>("open webui", "open-webui"),
            new KeyValuePair<string, string>("open-webui", "open-webui"),
            new KeyValuePair<string, string>("openwebui", "open-webui"),
            new KeyValuePair<string, string>("arcane desktop", "arcane-desktop"),
            new KeyValuePair<string, string>("arcane-desktop", "arcane-desktop"),
            new KeyValuePair<string, string>("arcane", "arcane-client"),
            new KeyValuePair<string, string>("curl", "curl")
        };

        internal static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        internal static bool IsAsciiDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try { return AsciiIntRegex.IsMatch(text); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        internal static bool IsValidPromMetricPrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return false;
            try { return PromMetricNameRegex.IsMatch(prefix); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        internal static string StripBearerPrefix(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            try { return BearerPrefixRegex.Replace(raw, "").Trim(); }
            catch (RegexMatchTimeoutException) { return raw.Trim(); }
        }

        internal static string StripUnsafeChars(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++) {
                char ch = text[i];
                int code = ch;
                if (code == 0x0A) {
                    sb.Append(ch);
                    continue;
                }
                if (code < 0x20 || code == 0x7F || (code >= 0x80 && code <= 0x9F))
                    continue;
                if (char.IsSurrogatePair(text, i)) {
                    UnicodeCategory catPair = CharUnicodeInfo.GetUnicodeCategory(text, i);
                    if (catPair != UnicodeCategory.Control && catPair != UnicodeCategory.Format) {
                        sb.Append(text[i]);
                        sb.Append(text[i + 1]);
                    }
                    i++;
                    continue;
                }
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (cat == UnicodeCategory.Control || cat == UnicodeCategory.Format)
                    continue;
                sb.Append(ch);
            }
            return sb.ToString();
        }

        internal static bool LooksLikeSecret(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < SecretPatterns.Length; i++) {
                try {
                    if (SecretPatterns[i].IsMatch(text)) return true;
                } catch (RegexMatchTimeoutException) {
                    return true;
                }
            }
            return false;
        }

        internal static string SanitizeLabel(string raw, string defaultValue, out bool wasRedacted, int maxLen = U8Constants.MaxLabelLen)
        {
            wasRedacted = false;
            if (raw == null) return defaultValue;
            string cleaned = StripUnsafeChars(raw).Replace("\n", " ").Trim();
            if (cleaned.Length == 0) return defaultValue;
            if (LooksLikeSecret(cleaned)) {
                wasRedacted = true;
                return "redacted";
            }
            try {
                cleaned = SafeSlugRegex.Replace(cleaned, "-").Trim('-');
            } catch (RegexMatchTimeoutException) {
                wasRedacted = true;
                return "redacted";
            }
            if (cleaned.Length == 0) return defaultValue;
            return cleaned.Length > maxLen ? cleaned.Substring(0, maxLen) : cleaned;
        }

        internal static string InferClientLabel(string hint, out bool wasRedacted)
        {
            wasRedacted = false;
            if (hint == null) return "unknown";
            string cleaned = StripUnsafeChars(hint).Replace("\n", " ").Trim();
            if (cleaned.Length == 0) return "unknown";
            if (LooksLikeSecret(cleaned)) {
                wasRedacted = true;
                return "redacted";
            }
            string low = cleaned.ToLowerInvariant();
            for (int i = 0; i < ClientAliases.Length; i++) {
                if (low.IndexOf(ClientAliases[i].Key, StringComparison.Ordinal) >= 0)
                    return ClientAliases[i].Value;
            }
            return SanitizeLabel(low, "unknown", out wasRedacted, 32);
        }

        internal static string EscapePrometheusLabel(string value)
        {
            string text = StripUnsafeChars(value ?? "");
            return text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
        }

        internal static double? NormRound(double? value, int digits)
        {
            if (!value.HasValue || !IsFinite(value.Value)) return null;
            double r = Math.Round(value.Value, digits, MidpointRounding.ToEven);
            return r == 0.0 ? 0.0 : r;
        }

        internal static string FormatPromFloat(double value)
        {
            if (!IsFinite(value))
                throw new ArgumentException("Cannot format non-finite Prometheus value.");
            if (value == 0.0) return "0";
            string s = value.ToString("0.######", CultureInfo.InvariantCulture);
            return s == "-0" ? "0" : s;
        }

        internal static double? PercentileSorted(IList<double> sortedVals, double pct)
        {
            int n = sortedVals.Count;
            if (n == 0) return null;
            if (n == 1) return sortedVals[0];
            double rank = (pct / 100.0) * (n - 1);
            int lo = (int)Math.Floor(rank);
            int hi = (int)Math.Ceiling(rank);
            if (lo == hi) return sortedVals[lo];
            double frac = rank - lo;
            return sortedVals[lo] + frac * (sortedVals[hi] - sortedVals[lo]);
        }
    }

    internal sealed class U8AgentAttributor
    {
        readonly byte[] salt;
        readonly int prefixHexLen;

        internal int PrefixHexLen => prefixHexLen;

        internal U8AgentAttributor(byte[] salt = null, int prefixHexLen = U8Constants.DefaultKeyPrefixHex)
        {
            if (prefixHexLen < 8 || prefixHexLen > 64)
                throw new ArgumentOutOfRangeException(nameof(prefixHexLen), "prefixHexLen must be in [8, 64].");

            if (salt == null) {
                this.salt = new byte[32];
                using (var rng = new RNGCryptoServiceProvider()) {
                    rng.GetBytes(this.salt);
                }
            } else {
                if (salt.Length == 0)
                    throw new ArgumentException("salt must be non-empty.", nameof(salt));
                this.salt = (byte[])salt.Clone();
            }
            this.prefixHexLen = prefixHexLen;
        }

        internal U8AgentAttributor(string saltText, int prefixHexLen = U8Constants.DefaultKeyPrefixHex)
            : this(ParseSaltString(saltText), prefixHexLen)
        {
        }

        static byte[] ParseSaltString(string saltText)
        {
            if (saltText == null) return null;
            if (saltText.Length == 0)
                throw new ArgumentException("salt must be non-empty.", nameof(saltText));
            return Encoding.UTF8.GetBytes(saltText);
        }

        public override string ToString()
        {
            return "AgentAttributor(prefix_hex_len=" + prefixHexLen.ToString(CultureInfo.InvariantCulture) + ", salt=<redacted>)";
        }

        internal string KeyIdFor(string apiKey)
        {
            if (apiKey == null) return "anonymous";
            string stripped = U8Sanitizer.StripBearerPrefix(apiKey);
            if (stripped.Length == 0) return "anonymous";
            using (var hmac = new HMACSHA256(salt)) {
                byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(stripped));
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return "k_" + sb.ToString(0, prefixHexLen);
            }
        }

        internal void Attribute(
            string clientHint,
            string apiKey,
            out string agentId,
            out string clientSlug,
            out string keyId,
            out bool wasRedacted)
        {
            clientSlug = U8Sanitizer.InferClientLabel(clientHint, out wasRedacted);
            keyId = KeyIdFor(apiKey);
            agentId = clientSlug + ":" + keyId;
        }
    }

    internal sealed class U8EnergySample
    {
        internal double TimestampS { get; set; }
        internal string Source { get; set; } = U8Constants.SensorSourceNone;
        internal string GpuId { get; set; } = "gpu0";
        internal ulong? EnergyUj { get; set; }
        internal ulong? CounterMaxUj { get; set; }
        internal ulong? PowerUw { get; set; }
        internal double? VramUsedMib { get; set; }
        internal bool Valid { get; set; } = true;
        internal string Error { get; set; }

        internal Dictionary<string, object> ToJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["timestamp_s"] = U8Sanitizer.NormRound(TimestampS, 6),
                ["source"] = Source,
                ["gpu_id"] = GpuId,
                ["energy_uj"] = EnergyUj.HasValue ? (object)EnergyUj.Value : null,
                ["counter_max_uj"] = CounterMaxUj.HasValue ? (object)CounterMaxUj.Value : null,
                ["power_uw"] = PowerUw.HasValue ? (object)PowerUw.Value : null,
                ["vram_used_mib"] = U8Sanitizer.NormRound(VramUsedMib, 3),
                ["valid"] = Valid,
                ["error"] = Error,
                ["status"] = Valid ? U8Constants.EnergyStatusMeasured : U8Constants.EnergyStatusNotMeasured
            };
        }
    }

    internal sealed class U8EnergyDeltaResult
    {
        internal string Status { get; set; } = U8Constants.EnergyStatusNotMeasured;
        internal double? EnergyJoules { get; set; }
        internal double? AvgWatts { get; set; }
        internal string Source { get; set; } = U8Constants.SensorSourceNone;
        internal string Method { get; set; }
        internal double? DtS { get; set; }
        internal string Reason { get; set; }

        internal bool Measured =>
            string.Equals(Status, U8Constants.EnergyStatusMeasured, StringComparison.Ordinal) &&
            EnergyJoules.HasValue;

        internal static U8EnergyDeltaResult NotMeasured(string source, string reason, double? dtS = null)
        {
            return new U8EnergyDeltaResult {
                Status = U8Constants.EnergyStatusNotMeasured,
                EnergyJoules = null,
                AvgWatts = null,
                Source = source ?? U8Constants.SensorSourceNone,
                Method = null,
                DtS = dtS,
                Reason = reason
            };
        }
    }

    internal static class U8EnergyMath
    {
        static string SourceFamily(string source)
        {
            if (source == U8Constants.SensorSourceHwmonEnergy || source == U8Constants.SensorSourceHwmonPower)
                return "hwmon";
            return source ?? U8Constants.SensorSourceNone;
        }

        static string ValidateSampleBasic(U8EnergySample sample)
        {
            if (sample == null) return "missing_sample";
            if (!sample.Valid || sample.Error != null)
                return sample.Error ?? "corrupt_sample";
            if (!U8Sanitizer.IsFinite(sample.TimestampS) || sample.TimestampS < 0.0)
                return "corrupt_timestamp";
            if (sample.CounterMaxUj.HasValue && sample.CounterMaxUj.Value == 0UL)
                return "corrupt_counter_max";
            if (sample.VramUsedMib.HasValue && (!U8Sanitizer.IsFinite(sample.VramUsedMib.Value) || sample.VramUsedMib.Value < 0.0))
                return "corrupt_vram";
            return null;
        }

        internal static U8EnergyDeltaResult ComputeEnergyDelta(
            U8EnergySample start,
            U8EnergySample end,
            IList<U8EnergySample> intermediate = null,
            double staleAfterS = U8Constants.DefaultStaleAfterS,
            double? referenceTimeS = null,
            double? reqStartTs = null,
            double? reqEndTs = null,
            double maxPlausibleWatts = U8Constants.DefaultMaxPlausibleWatts,
            double? maxPowerGapS = null)
        {
            if (!U8Sanitizer.IsFinite(staleAfterS) || staleAfterS < 0.0)
                throw new ArgumentException("staleAfterS must be finite and >= 0.", nameof(staleAfterS));
            if (!U8Sanitizer.IsFinite(maxPlausibleWatts) || maxPlausibleWatts <= 0.0)
                throw new ArgumentException("maxPlausibleWatts must be finite and > 0.", nameof(maxPlausibleWatts));
            double gapLimit = maxPowerGapS.HasValue ? maxPowerGapS.Value : staleAfterS;
            if (!U8Sanitizer.IsFinite(gapLimit) || gapLimit < 0.0)
                throw new ArgumentException("maxPowerGapS must be finite and >= 0.", nameof(maxPowerGapS));

            string fallbackSource = end != null
                ? end.Source
                : (start != null ? start.Source : U8Constants.SensorSourceNone);
            if (start == null || end == null)
                return U8EnergyDeltaResult.NotMeasured(fallbackSource, "missing_start_or_end");

            string errS = ValidateSampleBasic(start);
            if (errS != null)
                return U8EnergyDeltaResult.NotMeasured(start.Source, "start_" + errS);
            string errE = ValidateSampleBasic(end);
            if (errE != null)
                return U8EnergyDeltaResult.NotMeasured(end.Source, "end_" + errE);

            if (!string.Equals(start.GpuId, end.GpuId, StringComparison.Ordinal) ||
                !string.Equals(SourceFamily(start.Source), SourceFamily(end.Source), StringComparison.Ordinal)) {
                return U8EnergyDeltaResult.NotMeasured(end.Source, "sensor_mismatch");
            }

            if (referenceTimeS.HasValue) {
                if (!U8Sanitizer.IsFinite(referenceTimeS.Value) || referenceTimeS.Value < 0.0)
                    throw new ArgumentException("referenceTimeS must be finite and >= 0.", nameof(referenceTimeS));
                if (referenceTimeS.Value - end.TimestampS > staleAfterS)
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "stale_end_sample");
                if (end.TimestampS - referenceTimeS.Value > staleAfterS)
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "future_end_sample");
            }

            if (reqStartTs.HasValue) {
                if (!U8Sanitizer.IsFinite(reqStartTs.Value) || reqStartTs.Value < 0.0)
                    throw new ArgumentException("reqStartTs must be finite and >= 0.", nameof(reqStartTs));
                if (Math.Abs(reqStartTs.Value - start.TimestampS) > staleAfterS)
                    return U8EnergyDeltaResult.NotMeasured(start.Source, "stale_start_sample");
            }

            if (reqEndTs.HasValue) {
                if (!U8Sanitizer.IsFinite(reqEndTs.Value) || reqEndTs.Value < 0.0)
                    throw new ArgumentException("reqEndTs must be finite and >= 0.", nameof(reqEndTs));
                if (Math.Abs(reqEndTs.Value - end.TimestampS) > staleAfterS)
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "stale_end_sample");
            }

            double dtS = end.TimestampS - start.TimestampS;
            if (!U8Sanitizer.IsFinite(dtS) || dtS <= 0.0)
                return U8EnergyDeltaResult.NotMeasured(end.Source, "non_positive_dt");

            // Path A: Cumulative energy counter delta (uJ).
            if (start.EnergyUj.HasValue && end.EnergyUj.HasValue) {
                ulong? maxUj;
                if (start.CounterMaxUj.HasValue && end.CounterMaxUj.HasValue) {
                    if (start.CounterMaxUj.Value != end.CounterMaxUj.Value)
                        return U8EnergyDeltaResult.NotMeasured(end.Source, "counter_max_mismatch", dtS);
                    maxUj = start.CounterMaxUj.Value;
                } else {
                    maxUj = start.CounterMaxUj.HasValue ? start.CounterMaxUj : end.CounterMaxUj;
                }

                if (maxUj.HasValue && (start.EnergyUj.Value >= maxUj.Value || end.EnergyUj.Value >= maxUj.Value))
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "counter_exceeds_max", dtS);

                ulong deltaUj;
                string method;
                if (end.EnergyUj.Value >= start.EnergyUj.Value) {
                    deltaUj = end.EnergyUj.Value - start.EnergyUj.Value;
                    method = U8Constants.EnergyMethodCounterDelta;
                } else {
                    if (!maxUj.HasValue)
                        return U8EnergyDeltaResult.NotMeasured(end.Source, "negative_energy_delta", dtS);
                    deltaUj = (maxUj.Value - start.EnergyUj.Value) + end.EnergyUj.Value;
                    method = U8Constants.EnergyMethodCounterWrap;
                }

                double energyJ = deltaUj / 1000000.0;
                double avgWatts = energyJ / dtS;
                if (!U8Sanitizer.IsFinite(energyJ) || !U8Sanitizer.IsFinite(avgWatts))
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "delta_nonfinite", dtS);
                if (avgWatts > maxPlausibleWatts) {
                    string reason = method == U8Constants.EnergyMethodCounterWrap
                        ? "wrap_delta_implausible"
                        : "delta_implausible";
                    return U8EnergyDeltaResult.NotMeasured(end.Source, reason, dtS);
                }

                return new U8EnergyDeltaResult {
                    Status = U8Constants.EnergyStatusMeasured,
                    EnergyJoules = energyJ,
                    AvgWatts = avgWatts,
                    Source = end.Source,
                    Method = method,
                    DtS = dtS,
                    Reason = null
                };
            }

            // Path B: Trapezoidal integration over power_uw samples.
            var series = new List<U8EnergySample>(2 + (intermediate != null ? intermediate.Count : 0));
            series.Add(start);
            if (intermediate != null) {
                for (int i = 0; i < intermediate.Count; i++)
                    series.Add(intermediate[i]);
            }
            series.Add(end);

            bool allHavePower = true;
            for (int i = 0; i < series.Count; i++) {
                if (series[i] == null || !series[i].PowerUw.HasValue) {
                    allHavePower = false;
                    break;
                }
            }
            if (allHavePower) {
                double totalUj = 0.0;
                for (int i = 0; i < series.Count; i++) {
                    U8EnergySample sample = series[i];
                    string errI = ValidateSampleBasic(sample);
                    if (errI != null)
                        return U8EnergyDeltaResult.NotMeasured(end.Source, "power_" + errI, dtS);
                    if (!string.Equals(sample.GpuId, end.GpuId, StringComparison.Ordinal) ||
                        !string.Equals(SourceFamily(sample.Source), SourceFamily(end.Source), StringComparison.Ordinal)) {
                        return U8EnergyDeltaResult.NotMeasured(end.Source, "sensor_mismatch", dtS);
                    }
                    if (!sample.PowerUw.HasValue)
                        return U8EnergyDeltaResult.NotMeasured(end.Source, "missing_power", dtS);
                    if (i > 0) {
                        U8EnergySample prev = series[i - 1];
                        double segDt = sample.TimestampS - prev.TimestampS;
                        if (!U8Sanitizer.IsFinite(segDt) || segDt <= 0.0)
                            return U8EnergyDeltaResult.NotMeasured(end.Source, "non_monotonic_power_ts", dtS);
                        if (segDt > gapLimit)
                            return U8EnergyDeltaResult.NotMeasured(end.Source, "power_gap_too_large", dtS);
                        totalUj += 0.5 * ((double)prev.PowerUw.Value + (double)sample.PowerUw.Value) * segDt;
                    }
                }

                double energyJ = totalUj / 1000000.0;
                double avgWatts = energyJ / dtS;
                if (!U8Sanitizer.IsFinite(energyJ) || !U8Sanitizer.IsFinite(avgWatts))
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "power_integral_nonfinite", dtS);
                if (avgWatts > maxPlausibleWatts)
                    return U8EnergyDeltaResult.NotMeasured(end.Source, "power_implausible", dtS);

                return new U8EnergyDeltaResult {
                    Status = U8Constants.EnergyStatusMeasured,
                    EnergyJoules = energyJ,
                    AvgWatts = avgWatts,
                    Source = SourceFamily(end.Source) == "hwmon" ? U8Constants.SensorSourceHwmonPower : end.Source,
                    Method = U8Constants.EnergyMethodPowerTrapezoid,
                    DtS = dtS,
                    Reason = null
                };
            }

            return U8EnergyDeltaResult.NotMeasured(end.Source, "missing_energy_and_power", dtS);
        }
    }

    internal interface IU8SensorReader
    {
        string GpuId { get; }
        U8EnergySample Read();
    }

    internal sealed class U8NullSensorReader : IU8SensorReader
    {
        readonly Func<double> clock;
        internal string GpuIdValue { get; }
        public string GpuId => GpuIdValue;

        internal U8NullSensorReader(string gpuId = "gpu0", Func<double> clock = null)
        {
            bool _;
            GpuIdValue = U8Sanitizer.SanitizeLabel(gpuId, "gpu0", out _);
            this.clock = clock ?? DefaultMonotonicClock;
        }

        static double DefaultMonotonicClock()
        {
            return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        public U8EnergySample Read()
        {
            return new U8EnergySample {
                TimestampS = clock(),
                Source = U8Constants.SensorSourceNone,
                GpuId = GpuIdValue,
                Valid = false,
                Error = "missing_sensor"
            };
        }
    }

    internal sealed class U8HwmonSensorReader : IU8SensorReader
    {
        static readonly ASCIIEncoding StrictAscii = new ASCIIEncoding();
        static readonly string[] DefaultPreferredDrivers = { "xe", "i915", "amdgpu" };

        readonly string hwmonDir;
        readonly int energyChannel;
        readonly int powerChannel;
        readonly ulong? counterMaxUj;
        readonly Func<double> clock;

        internal string GpuIdValue { get; }
        public string GpuId => GpuIdValue;

        internal U8HwmonSensorReader(
            string hwmonDir = null,
            int energyChannel = 1,
            int powerChannel = 1,
            ulong? counterMaxUj = null,
            string gpuId = null,
            Func<double> clock = null)
        {
            if (energyChannel <= 0) throw new ArgumentOutOfRangeException(nameof(energyChannel), "energyChannel must be > 0.");
            if (powerChannel <= 0) throw new ArgumentOutOfRangeException(nameof(powerChannel), "powerChannel must be > 0.");
            if (counterMaxUj.HasValue && counterMaxUj.Value == 0UL)
                throw new ArgumentOutOfRangeException(nameof(counterMaxUj), "counterMaxUj must be > 0.");

            this.energyChannel = energyChannel;
            this.powerChannel = powerChannel;
            this.counterMaxUj = counterMaxUj;
            this.clock = clock ?? DefaultClock;
            this.hwmonDir = hwmonDir ?? DiscoverHwmonDir("/sys/class/hwmon", DefaultPreferredDrivers);
            string rawGpuId = gpuId ?? (!string.IsNullOrEmpty(this.hwmonDir) ? Path.GetFileName(this.hwmonDir.TrimEnd('\\', '/')) : "hwmon");
            bool _;
            GpuIdValue = U8Sanitizer.SanitizeLabel(rawGpuId, "hwmon", out _);
        }

        static double DefaultClock()
        {
            return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        static bool ReadSmallAsciiFile(string path, out string text, out string error, int maxBytes = U8Constants.MaxSysfsBytes)
        {
            text = null;
            error = null;
            byte[] buf = new byte[maxBytes + 1];
            int total = 0;
            try {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                    while (total < buf.Length) {
                        int n = fs.Read(buf, total, buf.Length - total);
                        if (n == 0) break;
                        total += n;
                    }
                }
            } catch (FileNotFoundException) {
                error = "missing_sensor";
                return false;
            } catch (DirectoryNotFoundException) {
                error = "missing_sensor";
                return false;
            } catch (IOException) {
                error = "sensor_read_error";
                return false;
            } catch (UnauthorizedAccessException) {
                error = "sensor_read_error";
                return false;
            }
            if (total > maxBytes) {
                error = "corrupt_value";
                return false;
            }
            for (int i = 0; i < total; i++) {
                if (buf[i] > 0x7F) {
                    error = "corrupt_value";
                    return false;
                }
            }
            text = StrictAscii.GetString(buf, 0, total).Trim();
            return true;
        }

        static bool ParseStrictNonNegUlongFile(string path, out ulong value, out string error)
        {
            value = 0UL;
            string text;
            if (!ReadSmallAsciiFile(path, out text, out error))
                return false;
            if (text.Length == 0 || text.Length > 32 || !U8Sanitizer.IsAsciiDigits(text)) {
                error = "corrupt_value";
                return false;
            }
            if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)) {
                error = "corrupt_value";
                return false;
            }
            return true;
        }

        internal static string DiscoverHwmonDir(string baseDir = "/sys/class/hwmon", IList<string> preferredNames = null)
        {
            if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) return null;
            string[] entries;
            try {
                entries = Directory.GetDirectories(baseDir);
            } catch {
                return null;
            }
            Array.Sort(entries, (a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));
            var prefs = preferredNames ?? DefaultPreferredDrivers;
            for (int p = 0; p < prefs.Count; p++) {
                string wanted = (prefs[p] ?? "").Trim().ToLowerInvariant();
                for (int i = 0; i < entries.Length; i++) {
                    string name = Path.GetFileName(entries[i]);
                    if (name == null || !name.StartsWith("hwmon", StringComparison.Ordinal)) continue;
                    string driverName;
                    string err;
                    if (ReadSmallAsciiFile(Path.Combine(entries[i], "name"), out driverName, out err) &&
                        string.Equals(driverName.ToLowerInvariant(), wanted, StringComparison.Ordinal)) {
                        return entries[i];
                    }
                }
            }
            return null;
        }

        ulong? DiscoverCounterMaxUj()
        {
            if (counterMaxUj.HasValue) return counterMaxUj.Value;
            if (string.IsNullOrEmpty(hwmonDir)) return null;
            string[] names = { "energy" + energyChannel.ToString(CultureInfo.InvariantCulture) + "_max", "max_energy_range_uj" };
            for (int i = 0; i < names.Length; i++) {
                ulong val;
                string err;
                if (ParseStrictNonNegUlongFile(Path.Combine(hwmonDir, names[i]), out val, out err) && val > 0UL)
                    return val;
            }
            return null;
        }

        public U8EnergySample Read()
        {
            double ts = clock();
            if (!U8Sanitizer.IsFinite(ts) || ts < 0.0) {
                return new U8EnergySample {
                    TimestampS = 0.0,
                    Source = U8Constants.SensorSourceHwmonEnergy,
                    GpuId = GpuIdValue,
                    Valid = false,
                    Error = "corrupt_timestamp"
                };
            }
            if (string.IsNullOrEmpty(hwmonDir) || !Directory.Exists(hwmonDir)) {
                return new U8EnergySample {
                    TimestampS = ts,
                    Source = U8Constants.SensorSourceHwmonEnergy,
                    GpuId = GpuIdValue,
                    Valid = false,
                    Error = "missing_sensor"
                };
            }

            ulong energyUj;
            string energyErr;
            bool hasEnergy = ParseStrictNonNegUlongFile(
                Path.Combine(hwmonDir, "energy" + energyChannel.ToString(CultureInfo.InvariantCulture) + "_input"),
                out energyUj,
                out energyErr);

            ulong powerUw;
            string powerErr;
            bool hasPower = ParseStrictNonNegUlongFile(
                Path.Combine(hwmonDir, "power" + powerChannel.ToString(CultureInfo.InvariantCulture) + "_average"),
                out powerUw,
                out powerErr);

            if (hasEnergy) {
                return new U8EnergySample {
                    TimestampS = ts,
                    Source = U8Constants.SensorSourceHwmonEnergy,
                    GpuId = GpuIdValue,
                    EnergyUj = energyUj,
                    CounterMaxUj = DiscoverCounterMaxUj(),
                    PowerUw = hasPower ? (ulong?)powerUw : null,
                    Valid = true,
                    Error = null
                };
            }

            if (hasPower) {
                return new U8EnergySample {
                    TimestampS = ts,
                    Source = U8Constants.SensorSourceHwmonPower,
                    GpuId = GpuIdValue,
                    EnergyUj = null,
                    PowerUw = powerUw,
                    Valid = true,
                    Error = null
                };
            }

            string err = energyErr == "corrupt_value"
                ? "corrupt_value"
                : (powerErr ?? energyErr ?? "missing_sensor");
            return new U8EnergySample {
                TimestampS = ts,
                Source = U8Constants.SensorSourceHwmonEnergy,
                GpuId = GpuIdValue,
                Valid = false,
                Error = err
            };
        }
    }

    internal static class U8JsonSampleParser
    {
        static bool TryGetNonNegUlong(object raw, out ulong val)
        {
            val = 0UL;
            if (raw is ulong u) {
                val = u;
                return true;
            }
            if (raw is long l && l >= 0L) {
                val = (ulong)l;
                return true;
            }
            return false;
        }

        static bool TryGetFiniteNonNegDouble(object raw, out double val)
        {
            val = 0.0;
            if (raw is bool || raw == null) return false;
            if (raw is ulong u) val = u;
            else if (raw is long l) val = l;
            else if (raw is double d) val = d;
            else return false;
            if (!U8Sanitizer.IsFinite(val) || val < 0.0) return false;
            if (val == 0.0) val = 0.0;
            return true;
        }

        internal static U8EnergySample Parse(
            string rawJson,
            string defaultSource = U8Constants.SensorSourceNvmlJson,
            string defaultGpuId = "gpu0",
            int maxBytes = U8Constants.MaxJsonSampleBytes)
        {
            ValidateDefaultSource(defaultSource);
            bool _;
            string safeDefaultGpu = U8Sanitizer.SanitizeLabel(defaultGpuId, "gpu0", out _);
            object parsed;
            try {
                parsed = U8StrictJsonParser.ParseString(rawJson, maxBytes);
            } catch (FormatException ex) {
                string code = ex.Message != null && ex.Message.StartsWith("json_", StringComparison.Ordinal)
                    ? ex.Message
                    : "invalid_json";
                return Fail(defaultSource, safeDefaultGpu, 0.0, code);
            }
            return ParseObject(parsed, defaultSource, safeDefaultGpu);
        }

        internal static U8EnergySample ParseBytes(
            byte[] rawBytes,
            string defaultSource = U8Constants.SensorSourceNvmlJson,
            string defaultGpuId = "gpu0",
            int maxBytes = U8Constants.MaxJsonSampleBytes)
        {
            ValidateDefaultSource(defaultSource);
            bool _;
            string safeDefaultGpu = U8Sanitizer.SanitizeLabel(defaultGpuId, "gpu0", out _);
            object parsed;
            try {
                parsed = U8StrictJsonParser.ParseBytes(rawBytes, maxBytes);
            } catch (FormatException ex) {
                string code = ex.Message != null && ex.Message.StartsWith("json_", StringComparison.Ordinal)
                    ? ex.Message
                    : "invalid_json";
                return Fail(defaultSource, safeDefaultGpu, 0.0, code);
            }
            return ParseObject(parsed, defaultSource, safeDefaultGpu);
        }

        static void ValidateDefaultSource(string defaultSource)
        {
            if (defaultSource == null || !U8Constants.AllowedJsonSources.Contains(defaultSource))
                throw new ArgumentException("defaultSource must be nvml_json or windows_json.", nameof(defaultSource));
        }

        static U8EnergySample Fail(string source, string gpuId, double ts, string error)
        {
            return new U8EnergySample {
                TimestampS = ts,
                Source = source,
                GpuId = gpuId,
                Valid = false,
                Error = error
            };
        }

        static U8EnergySample ParseObject(object parsed, string defaultSource, string safeDefaultGpu)
        {
            var data = parsed as Dictionary<string, object>;
            if (data == null)
                return Fail(defaultSource, safeDefaultGpu, 0.0, "json_not_object");

            foreach (string key in data.Keys) {
                if (!U8Constants.AllowedJsonKeys.Contains(key))
                    return Fail(defaultSource, safeDefaultGpu, 0.0, "json_unknown_keys");
            }

            string source = defaultSource;
            object rawSource;
            if (data.TryGetValue("source", out rawSource)) {
                var sStr = rawSource as string;
                if (sStr == null || !U8Constants.AllowedJsonSources.Contains(sStr))
                    return Fail(defaultSource, safeDefaultGpu, 0.0, "invalid_source");
                source = sStr;
            }

            object rawTs;
            double ts;
            if (!data.TryGetValue("timestamp_s", out rawTs) || !TryGetFiniteNonNegDouble(rawTs, out ts))
                return Fail(source, safeDefaultGpu, 0.0, "corrupt_metadata");

            string gpuId = safeDefaultGpu;
            object rawGpu;
            if (data.TryGetValue("gpu_id", out rawGpu)) {
                if (rawGpu != null) {
                    var gStr = rawGpu as string;
                    if (gStr == null) return Fail(source, safeDefaultGpu, 0.0, "corrupt_metadata");
                    bool _;
                    gpuId = U8Sanitizer.SanitizeLabel(gStr, safeDefaultGpu, out _);
                }
            }

            if (data.ContainsKey("energy_uj") && data.ContainsKey("energy_mj"))
                return Fail(source, gpuId, ts, "ambiguous_energy_units");
            if (data.ContainsKey("counter_max_uj") && data.ContainsKey("counter_max_mj"))
                return Fail(source, gpuId, ts, "ambiguous_max_units");

            int powerKeyCount = 0;
            if (data.ContainsKey("power_uw")) powerKeyCount++;
            if (data.ContainsKey("power_mw")) powerKeyCount++;
            if (data.ContainsKey("power_w")) powerKeyCount++;
            if (powerKeyCount > 1)
                return Fail(source, gpuId, ts, "ambiguous_power_units");

            try {
                ulong? energyUj = null;
                object rawObj;
                if (data.TryGetValue("energy_uj", out rawObj) && rawObj != null) {
                    ulong v;
                    if (!TryGetNonNegUlong(rawObj, out v)) return Fail(source, gpuId, ts, "corrupt_value");
                    energyUj = v;
                } else if (data.TryGetValue("energy_mj", out rawObj) && rawObj != null) {
                    ulong v;
                    if (!TryGetNonNegUlong(rawObj, out v)) return Fail(source, gpuId, ts, "corrupt_value");
                    energyUj = checked(v * 1000UL);
                }

                ulong? counterMaxUj = null;
                if (data.TryGetValue("counter_max_uj", out rawObj) && rawObj != null) {
                    ulong v;
                    if (!TryGetNonNegUlong(rawObj, out v) || v == 0UL) return Fail(source, gpuId, ts, "corrupt_value");
                    counterMaxUj = v;
                } else if (data.TryGetValue("counter_max_mj", out rawObj) && rawObj != null) {
                    ulong v;
                    if (!TryGetNonNegUlong(rawObj, out v) || v == 0UL) return Fail(source, gpuId, ts, "corrupt_value");
                    counterMaxUj = checked(v * 1000UL);
                }

                ulong? powerUw = null;
                if (data.TryGetValue("power_uw", out rawObj) && rawObj != null) {
                    ulong v;
                    if (!TryGetNonNegUlong(rawObj, out v)) return Fail(source, gpuId, ts, "corrupt_value");
                    powerUw = v;
                } else if (data.TryGetValue("power_mw", out rawObj) && rawObj != null) {
                    ulong v;
                    if (!TryGetNonNegUlong(rawObj, out v)) return Fail(source, gpuId, ts, "corrupt_value");
                    powerUw = checked(v * 1000UL);
                } else if (data.TryGetValue("power_w", out rawObj) && rawObj != null) {
                    double pw;
                    if (!TryGetFiniteNonNegDouble(rawObj, out pw)) return Fail(source, gpuId, ts, "corrupt_value");
                    double pwUwF = pw * 1000000.0;
                    if (!U8Sanitizer.IsFinite(pwUwF) || pwUwF > ulong.MaxValue)
                        return Fail(source, gpuId, ts, "corrupt_value");
                    double rounded = Math.Round(pwUwF, 0, MidpointRounding.ToEven);
                    if (!U8Sanitizer.IsFinite(rounded) || rounded < 0.0 || rounded > ulong.MaxValue)
                        return Fail(source, gpuId, ts, "corrupt_value");
                    powerUw = (ulong)rounded;
                }

                double? vramUsedMib = null;
                if (data.TryGetValue("vram_used_mib", out rawObj) && rawObj != null) {
                    double v;
                    if (!TryGetFiniteNonNegDouble(rawObj, out v)) return Fail(source, gpuId, ts, "corrupt_value");
                    vramUsedMib = v;
                }

                if (!energyUj.HasValue && !powerUw.HasValue) {
                    return new U8EnergySample {
                        TimestampS = ts,
                        Source = source,
                        GpuId = gpuId,
                        VramUsedMib = vramUsedMib,
                        Valid = false,
                        Error = "missing_energy_and_power"
                    };
                }

                return new U8EnergySample {
                    TimestampS = ts,
                    Source = source,
                    GpuId = gpuId,
                    EnergyUj = energyUj,
                    CounterMaxUj = counterMaxUj,
                    PowerUw = powerUw,
                    VramUsedMib = vramUsedMib,
                    Valid = true,
                    Error = null
                };
            } catch (OverflowException) {
                return Fail(source, gpuId, ts, "corrupt_value");
            }
        }
    }

    internal sealed class U8JsonSampleReader : IU8SensorReader
    {
        readonly string path;
        readonly Func<object> provider;
        readonly string source;
        readonly int maxBytes;

        internal string GpuIdValue { get; }
        public string GpuId => GpuIdValue;

        internal U8JsonSampleReader(
            string path = null,
            Func<string> stringProvider = null,
            Func<byte[]> bytesProvider = null,
            string source = U8Constants.SensorSourceNvmlJson,
            string gpuId = "gpu0",
            int maxBytes = U8Constants.MaxJsonSampleBytes)
        {
            int modes = (path != null ? 1 : 0) + (stringProvider != null ? 1 : 0) + (bytesProvider != null ? 1 : 0);
            if (modes != 1)
                throw new ArgumentException("Provide exactly one of path, stringProvider, or bytesProvider.");
            if (source == null || !U8Constants.AllowedJsonSources.Contains(source))
                throw new ArgumentException("source must be nvml_json or windows_json.", nameof(source));
            if (maxBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxBytes), "maxBytes must be > 0.");

            this.path = path;
            if (stringProvider != null) this.provider = () => stringProvider();
            else if (bytesProvider != null) this.provider = () => bytesProvider();
            this.source = source;
            bool _;
            GpuIdValue = U8Sanitizer.SanitizeLabel(gpuId, "gpu0", out _);
            this.maxBytes = maxBytes;
        }

        internal static U8JsonSampleReader CreateNvmlReader(string path = null, Func<string> provider = null, string gpuId = "nvidia0")
        {
            return new U8JsonSampleReader(path, provider, null, U8Constants.SensorSourceNvmlJson, gpuId);
        }

        internal static U8JsonSampleReader CreateWindowsReader(string path = null, Func<string> provider = null, string gpuId = "win_gpu0")
        {
            return new U8JsonSampleReader(path, provider, null, U8Constants.SensorSourceWindowsJson, gpuId);
        }

        public U8EnergySample Read()
        {
            object raw;
            if (path != null) {
                byte[] buf = new byte[maxBytes + 1];
                int total = 0;
                try {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                        while (total < buf.Length) {
                            int n = fs.Read(buf, total, buf.Length - total);
                            if (n == 0) break;
                            total += n;
                        }
                    }
                } catch (FileNotFoundException) {
                    return Fail("missing_sensor");
                } catch (DirectoryNotFoundException) {
                    return Fail("missing_sensor");
                } catch (IOException) {
                    return Fail("sensor_read_error");
                } catch (UnauthorizedAccessException) {
                    return Fail("sensor_read_error");
                }
                var sliced = new byte[total];
                Buffer.BlockCopy(buf, 0, sliced, 0, total);
                raw = sliced;
            } else {
                try {
                    raw = provider();
                } catch {
                    return Fail("provider_error");
                }
            }

            if (raw is string str)
                return U8JsonSampleParser.Parse(str, source, GpuIdValue, maxBytes);
            if (raw is byte[] bytes)
                return U8JsonSampleParser.ParseBytes(bytes, source, GpuIdValue, maxBytes);
            return Fail("json_invalid_type");
        }

        U8EnergySample Fail(string error)
        {
            return new U8EnergySample {
                TimestampS = 0.0,
                Source = source,
                GpuId = GpuIdValue,
                Valid = false,
                Error = error
            };
        }
    }

    internal sealed class U8PowerPoller
    {
        readonly IU8SensorReader reader;
        readonly int maxSamples;
        readonly Queue<U8EnergySample> samples;
        readonly object gate = new object();

        internal U8PowerPoller(IU8SensorReader reader, int maxSamples = 1024)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            if (maxSamples <= 0) throw new ArgumentOutOfRangeException(nameof(maxSamples), "maxSamples must be > 0.");
            this.reader = reader;
            this.maxSamples = maxSamples;
            this.samples = new Queue<U8EnergySample>();
        }

        internal U8EnergySample PollOnce()
        {
            U8EnergySample sample = reader.Read();
            lock (gate) {
                while (samples.Count >= maxSamples) samples.Dequeue();
                samples.Enqueue(sample);
            }
            return sample;
        }

        internal List<U8EnergySample> SliceInterval(double startTs, double endTs)
        {
            lock (gate) {
                var result = new List<U8EnergySample>();
                foreach (U8EnergySample s in samples) {
                    if (s != null && s.TimestampS > startTs && s.TimestampS < endTs)
                        result.Add(s);
                }
                return result;
            }
        }
    }

    internal sealed class U8UsageRecordRequest
    {
        internal string Client { get; set; }
        internal string ApiKey { get; set; }
        internal string Model { get; set; } = "unknown";
        internal string Quality { get; set; } = "lossless";
        internal double Temperature { get; set; } = 0.0;
        internal long PromptTokens { get; set; } = 0;
        internal long CachedPrefixTokens { get; set; } = 0;
        internal long DecodeTokens { get; set; } = 0;
        internal double? TtftMs { get; set; }
        internal double DecodeMs { get; set; } = 0.0;
        internal double? VramDeltaMib { get; set; }
        internal string GpuId { get; set; } = "gpu0";
        internal double? TimestampS { get; set; }
        internal U8EnergyDeltaResult Energy { get; set; }
        internal U8EnergySample EnergyStart { get; set; }
        internal U8EnergySample EnergyEnd { get; set; }
        internal IList<U8EnergySample> EnergyIntermediates { get; set; }
        internal double? ReqStartTs { get; set; }
        internal double? ReqEndTs { get; set; }
    }

    internal sealed class U8UsageEvent
    {
        internal double TimestampS { get; set; }
        internal string AgentId { get; set; } = "";
        internal string Client { get; set; } = "";
        internal string KeyId { get; set; } = "";
        internal string Model { get; set; } = "";
        internal string Quality { get; set; } = "";
        internal string SamplingBucket { get; set; } = "";
        internal string GpuId { get; set; } = "";
        internal long PromptTokens { get; set; }
        internal long CachedPrefixTokens { get; set; }
        internal long DecodeTokens { get; set; }
        internal double? TtftMs { get; set; }
        internal double DecodeMs { get; set; }
        internal double? VramDeltaMib { get; set; }
        internal U8EnergyDeltaResult Energy { get; set; }
    }

    // Thread-safe, bounded-memory per-agent token & energy telemetry tracker.
    // Note: RecordRequest performs zero disk/sysfs/network I/O.
    internal sealed class U8UsageTelemetryTracker
    {
        struct BucketKey : IEquatable<BucketKey>, IComparable<BucketKey>
        {
            internal readonly string AgentId;
            internal readonly string Client;
            internal readonly string KeyId;
            internal readonly string Model;
            internal readonly string Quality;
            internal readonly string SamplingBucket;

            internal BucketKey(string agentId, string client, string keyId, string model, string quality, string samplingBucket)
            {
                AgentId = agentId ?? "";
                Client = client ?? "";
                KeyId = keyId ?? "";
                Model = model ?? "";
                Quality = quality ?? "";
                SamplingBucket = samplingBucket ?? "";
            }

            public bool Equals(BucketKey other)
            {
                return string.Equals(AgentId, other.AgentId, StringComparison.Ordinal) &&
                    string.Equals(Client, other.Client, StringComparison.Ordinal) &&
                    string.Equals(KeyId, other.KeyId, StringComparison.Ordinal) &&
                    string.Equals(Model, other.Model, StringComparison.Ordinal) &&
                    string.Equals(Quality, other.Quality, StringComparison.Ordinal) &&
                    string.Equals(SamplingBucket, other.SamplingBucket, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is BucketKey bk && Equals(bk);
            }

            public override int GetHashCode()
            {
                unchecked {
                    int h = 17;
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(AgentId);
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(Model);
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(Quality);
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(SamplingBucket);
                    return h;
                }
            }

            public int CompareTo(BucketKey other)
            {
                int c = string.CompareOrdinal(AgentId, other.AgentId);
                if (c != 0) return c;
                c = string.CompareOrdinal(Model, other.Model);
                if (c != 0) return c;
                c = string.CompareOrdinal(Quality, other.Quality);
                if (c != 0) return c;
                return string.CompareOrdinal(SamplingBucket, other.SamplingBucket);
            }
        }

        sealed class LifetimeAccumulator
        {
            long requests;
            long promptTokens;
            long cachedPrefixTokens;
            long decodeTokens;
            double decodeMs;
            readonly long[] ttftBins = new long[U8Constants.TtftHistBoundsMs.Length];
            long ttftCount;
            double? vramDeltaLast;
            double? vramDeltaMax;
            double vramDeltaSum;
            long vramDeltaCount;
            long measuredEnergyRequests;
            long unmeasuredEnergyRequests;
            double measuredEnergyJoules;
            long measuredPromptTokens;
            long measuredDecodeTokens;
            double measuredEnergyDtS;
            readonly HashSet<string> sensorSources = new HashSet<string>(StringComparer.Ordinal);

            internal void Add(U8UsageEvent ev)
            {
                requests++;
                promptTokens += ev.PromptTokens;
                cachedPrefixTokens += ev.CachedPrefixTokens;
                decodeTokens += ev.DecodeTokens;
                decodeMs += ev.DecodeMs;
                if (ev.TtftMs.HasValue) {
                    for (int i = 0; i < U8Constants.TtftHistBoundsMs.Length; i++) {
                        if (ev.TtftMs.Value <= U8Constants.TtftHistBoundsMs[i]) {
                            ttftBins[i]++;
                            break;
                        }
                    }
                    ttftCount++;
                }
                if (ev.VramDeltaMib.HasValue) {
                    vramDeltaLast = ev.VramDeltaMib.Value;
                    vramDeltaMax = vramDeltaMax.HasValue
                        ? Math.Max(vramDeltaMax.Value, ev.VramDeltaMib.Value)
                        : ev.VramDeltaMib.Value;
                    vramDeltaSum += ev.VramDeltaMib.Value;
                    vramDeltaCount++;
                }
                if (ev.Energy != null && ev.Energy.Measured && ev.Energy.EnergyJoules.HasValue) {
                    measuredEnergyRequests++;
                    measuredEnergyJoules += ev.Energy.EnergyJoules.Value;
                    measuredPromptTokens += ev.PromptTokens;
                    measuredDecodeTokens += ev.DecodeTokens;
                    if (ev.Energy.DtS.HasValue && ev.Energy.DtS.Value > 0.0)
                        measuredEnergyDtS += ev.Energy.DtS.Value;
                    sensorSources.Add(ev.Energy.Source);
                } else {
                    unmeasuredEnergyRequests++;
                }
            }

            double? HistPercentile(double pct)
            {
                if (ttftCount == 0) return null;
                long target = (long)Math.Ceiling((pct / 100.0) * ttftCount);
                long cum = 0;
                for (int i = 0; i < ttftBins.Length; i++) {
                    cum += ttftBins[i];
                    if (cum >= target) {
                        double upper = U8Constants.TtftHistBoundsMs[i];
                        return double.IsInfinity(upper) ? (double?)null : upper;
                    }
                }
                return null;
            }

            internal Dictionary<string, object> ToDict()
            {
                var sources = sensorSources.ToList();
                sources.Sort(StringComparer.Ordinal);
                return BuildStatsDict(
                    requests,
                    promptTokens,
                    cachedPrefixTokens,
                    decodeTokens,
                    decodeMs,
                    HistPercentile(50.0),
                    HistPercentile(95.0),
                    "bounded_histogram_upper_bound",
                    vramDeltaLast,
                    vramDeltaMax,
                    vramDeltaCount > 0 ? (double?)(vramDeltaSum / vramDeltaCount) : null,
                    measuredEnergyRequests,
                    unmeasuredEnergyRequests,
                    measuredEnergyJoules,
                    measuredPromptTokens,
                    measuredDecodeTokens,
                    measuredEnergyDtS,
                    sources);
            }
        }

        readonly U8AgentAttributor attributor;
        readonly int maxEvents;
        readonly int maxBuckets;
        readonly double staleAfterS;
        readonly double maxPlausibleWatts;
        readonly Func<double> clock;
        readonly object gate = new object();
        readonly Queue<U8UsageEvent> events;
        readonly Dictionary<BucketKey, LifetimeAccumulator> lifetime = new Dictionary<BucketKey, LifetimeAccumulator>();
        long evictedEvents;
        long droppedMalformed;
        long overflowEvents;
        long secretRedactions;

        internal U8UsageTelemetryTracker(
            U8AgentAttributor attributor = null,
            int maxEvents = U8Constants.DefaultMaxEvents,
            int maxBuckets = U8Constants.DefaultMaxBuckets,
            double staleAfterS = U8Constants.DefaultStaleAfterS,
            double maxPlausibleWatts = U8Constants.DefaultMaxPlausibleWatts,
            Func<double> clock = null)
        {
            if (maxEvents <= 0) throw new ArgumentOutOfRangeException(nameof(maxEvents), "maxEvents must be > 0.");
            if (maxBuckets <= 0) throw new ArgumentOutOfRangeException(nameof(maxBuckets), "maxBuckets must be > 0.");
            if (!U8Sanitizer.IsFinite(staleAfterS) || staleAfterS < 0.0)
                throw new ArgumentException("staleAfterS must be finite and >= 0.", nameof(staleAfterS));
            if (!U8Sanitizer.IsFinite(maxPlausibleWatts) || maxPlausibleWatts <= 0.0)
                throw new ArgumentException("maxPlausibleWatts must be finite and > 0.", nameof(maxPlausibleWatts));

            this.attributor = attributor ?? new U8AgentAttributor();
            this.maxEvents = maxEvents;
            this.maxBuckets = maxBuckets;
            this.staleAfterS = staleAfterS;
            this.maxPlausibleWatts = maxPlausibleWatts;
            this.clock = clock ?? DefaultWallClock;
            this.events = new Queue<U8UsageEvent>();
        }

        static double DefaultWallClock()
        {
            return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        public override string ToString()
        {
            lock (gate) {
                return "UsageTelemetryTracker(ring_events=" + events.Count.ToString(CultureInfo.InvariantCulture) +
                    "/" + maxEvents.ToString(CultureInfo.InvariantCulture) +
                    ", buckets=" + lifetime.Count.ToString(CultureInfo.InvariantCulture) +
                    "/" + maxBuckets.ToString(CultureInfo.InvariantCulture) + ")";
            }
        }

        static string NormalizeQuality(string quality)
        {
            if (quality == null) throw new ArgumentException("quality must be a string.");
            string q = quality.Trim().ToLowerInvariant();
            for (int i = 0; i < U8Constants.QualityModes.Length; i++) {
                if (string.Equals(U8Constants.QualityModes[i], q, StringComparison.Ordinal))
                    return q;
            }
            throw new ArgumentException("quality must be one of lossless, balanced, speed.");
        }

        static string ClassifySampling(double temperature)
        {
            if (!U8Sanitizer.IsFinite(temperature) || temperature < 0.0)
                throw new ArgumentException("temperature must be finite and >= 0.");
            return temperature == 0.0 ? "t0_greedy" : "t_gt_0";
        }

        internal U8UsageEvent RecordRequest(U8UsageRecordRequest req)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));

            double ts = req.TimestampS.HasValue ? req.TimestampS.Value : clock();
            if (!U8Sanitizer.IsFinite(ts) || ts < 0.0)
                throw new ArgumentException("timestamp_s must be finite and >= 0.");
            string qNorm = NormalizeQuality(req.Quality);
            string samplingBucket = ClassifySampling(req.Temperature);
            if (req.PromptTokens < 0) throw new ArgumentException("prompt_tokens must be >= 0.");
            if (req.CachedPrefixTokens < 0) throw new ArgumentException("cached_prefix_tokens must be >= 0.");
            if (req.CachedPrefixTokens > req.PromptTokens)
                throw new ArgumentException("cached_prefix_tokens cannot exceed prompt_tokens.");
            if (req.DecodeTokens < 0) throw new ArgumentException("decode_tokens must be >= 0.");
            if (req.TtftMs.HasValue && (!U8Sanitizer.IsFinite(req.TtftMs.Value) || req.TtftMs.Value < 0.0))
                throw new ArgumentException("ttft_ms must be finite and >= 0.");
            if (!U8Sanitizer.IsFinite(req.DecodeMs) || req.DecodeMs < 0.0)
                throw new ArgumentException("decode_ms must be finite and >= 0.");
            if (req.VramDeltaMib.HasValue && !U8Sanitizer.IsFinite(req.VramDeltaMib.Value))
                throw new ArgumentException("vram_delta_mib must be finite.");
            if (req.Energy != null && (req.EnergyStart != null || req.EnergyEnd != null))
                throw new ArgumentException("Provide either Energy or EnergyStart/EnergyEnd, not both.");

            // Immediately hash and drop reference to raw API key.
            string agentId;
            string clientSlug;
            string keyId;
            bool clientRedacted;
            attributor.Attribute(req.Client, req.ApiKey, out agentId, out clientSlug, out keyId, out clientRedacted);

            bool modelRedacted;
            string modelSafe = U8Sanitizer.SanitizeLabel(req.Model ?? "unknown", "unknown", out modelRedacted);
            bool gpuRedacted;
            string gpuSafe = U8Sanitizer.SanitizeLabel(req.GpuId ?? "gpu0", "gpu0", out gpuRedacted);
            long redactions = (clientRedacted ? 1 : 0) + (modelRedacted ? 1 : 0) + (gpuRedacted ? 1 : 0);

            U8EnergyDeltaResult energyRes;
            if (req.Energy != null) {
                if (req.Energy.Measured &&
                    (!req.Energy.EnergyJoules.HasValue ||
                     !U8Sanitizer.IsFinite(req.Energy.EnergyJoules.Value) ||
                     req.Energy.EnergyJoules.Value < 0.0)) {
                    energyRes = U8EnergyDeltaResult.NotMeasured(req.Energy.Source, "corrupt_energy_result");
                } else {
                    energyRes = req.Energy;
                }
            } else if (req.EnergyStart != null || req.EnergyEnd != null) {
                energyRes = U8EnergyMath.ComputeEnergyDelta(
                    req.EnergyStart,
                    req.EnergyEnd,
                    req.EnergyIntermediates,
                    staleAfterS,
                    null,
                    req.ReqStartTs,
                    req.ReqEndTs,
                    maxPlausibleWatts);
            } else {
                energyRes = U8EnergyDeltaResult.NotMeasured(U8Constants.SensorSourceNone, "no_sensor_samples");
            }

            var key = new BucketKey(agentId, clientSlug, keyId, modelSafe, qNorm, samplingBucket);
            lock (gate) {
                if (redactions > 0) secretRedactions += redactions;
                if (!lifetime.ContainsKey(key) && lifetime.Count >= maxBuckets) {
                    key = new BucketKey("overflow:overflow", "overflow", "overflow", "overflow", qNorm, samplingBucket);
                    overflowEvents++;
                }

                var ev = new U8UsageEvent {
                    TimestampS = ts == 0.0 ? 0.0 : ts,
                    AgentId = key.AgentId,
                    Client = key.Client,
                    KeyId = key.KeyId,
                    Model = key.Model,
                    Quality = key.Quality,
                    SamplingBucket = key.SamplingBucket,
                    GpuId = gpuSafe,
                    PromptTokens = req.PromptTokens,
                    CachedPrefixTokens = req.CachedPrefixTokens,
                    DecodeTokens = req.DecodeTokens,
                    TtftMs = req.TtftMs.HasValue ? (req.TtftMs.Value == 0.0 ? 0.0 : req.TtftMs.Value) : (double?)null,
                    DecodeMs = req.DecodeMs == 0.0 ? 0.0 : req.DecodeMs,
                    VramDeltaMib = req.VramDeltaMib.HasValue ? (req.VramDeltaMib.Value == 0.0 ? 0.0 : req.VramDeltaMib.Value) : (double?)null,
                    Energy = energyRes
                };

                if (events.Count == maxEvents) {
                    events.Dequeue();
                    evictedEvents++;
                }
                events.Enqueue(ev);

                LifetimeAccumulator acc;
                if (!lifetime.TryGetValue(key, out acc)) {
                    acc = new LifetimeAccumulator();
                    lifetime[key] = acc;
                }
                acc.Add(ev);
                return ev;
            }
        }

        internal U8UsageEvent RecordRequestSafe(U8UsageRecordRequest req)
        {
            try {
                return RecordRequest(req);
            } catch (ArgumentException) {
                lock (gate) {
                    droppedMalformed++;
                }
                return null;
            }
        }

        static Dictionary<string, object> BuildStatsDict(
            long requests,
            long promptTokens,
            long cachedPrefixTokens,
            long decodeTokens,
            double decodeMs,
            double? ttftP50,
            double? ttftP95,
            string ttftMethod,
            double? vramLast,
            double? vramMax,
            double? vramAvg,
            long measuredReqs,
            long unmeasuredReqs,
            double measuredJ,
            long measuredPromptTok,
            long measuredDecodeTok,
            double measuredDtS,
            List<string> sources)
        {
            double? prefixHitPct = promptTokens > 0 ? (double?)(100.0 * cachedPrefixTokens / promptTokens) : null;
            double? decodeTokS = decodeMs > 0.0 ? (double?)(decodeTokens / (decodeMs / 1000.0)) : null;
            double energyCoveragePct = requests > 0 ? (100.0 * measuredReqs / requests) : 0.0;
            long measuredTotalTok = measuredPromptTok + measuredDecodeTok;

            string energyStatus;
            double? energyJOut;
            double? jPerTok;
            double? jPerTotalTok;
            double? avgWatts;
            if (measuredReqs > 0) {
                energyStatus = U8Constants.EnergyStatusMeasured;
                energyJOut = U8Sanitizer.NormRound(measuredJ, 6);
                jPerTok = measuredDecodeTok > 0 ? U8Sanitizer.NormRound(measuredJ / measuredDecodeTok, 6) : null;
                jPerTotalTok = measuredTotalTok > 0 ? U8Sanitizer.NormRound(measuredJ / measuredTotalTok, 6) : null;
                avgWatts = measuredDtS > 0.0 ? U8Sanitizer.NormRound(measuredJ / measuredDtS, 3) : null;
            } else {
                energyStatus = U8Constants.EnergyStatusNotMeasured;
                energyJOut = null;
                jPerTok = null;
                jPerTotalTok = null;
                avgWatts = null;
            }

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["requests"] = requests,
                ["prompt_tokens"] = promptTokens,
                ["cached_prefix_tokens"] = cachedPrefixTokens,
                ["decode_tokens"] = decodeTokens,
                ["prefix_hit_pct"] = U8Sanitizer.NormRound(prefixHitPct, 3),
                ["ttft_ms_p50"] = U8Sanitizer.NormRound(ttftP50, 3),
                ["ttft_ms_p95"] = U8Sanitizer.NormRound(ttftP95, 3),
                ["ttft_method"] = ttftMethod,
                ["decode_tok_s"] = U8Sanitizer.NormRound(decodeTokS, 3),
                ["vram_delta_mib"] = U8Sanitizer.NormRound(vramLast, 3),
                ["vram_delta_mib_max"] = U8Sanitizer.NormRound(vramMax, 3),
                ["vram_delta_mib_avg"] = U8Sanitizer.NormRound(vramAvg, 3),
                ["energy_status"] = energyStatus,
                ["energy_joules"] = energyJOut,
                ["joules_per_token"] = jPerTok,
                ["joules_per_total_token"] = jPerTotalTok,
                ["avg_watts"] = avgWatts,
                ["measured_energy_requests"] = measuredReqs,
                ["unmeasured_energy_requests"] = unmeasuredReqs,
                ["energy_coverage_pct"] = U8Sanitizer.NormRound(energyCoveragePct, 3),
                ["sensor_sources"] = sources
            };
        }

        static Dictionary<string, object> AggregateEvents(IList<U8UsageEvent> evList)
        {
            long promptTokens = 0;
            long cachedPrefixTokens = 0;
            long decodeTokens = 0;
            double decodeMs = 0.0;
            var ttfts = new List<double>();
            double? vramLast = null;
            double? vramMax = null;
            double vramSum = 0.0;
            long vramCount = 0;
            long measuredReqs = 0;
            long unmeasuredReqs = 0;
            double measuredJ = 0.0;
            long measuredPromptTok = 0;
            long measuredDecodeTok = 0;
            double measuredDtS = 0.0;
            var sources = new HashSet<string>(StringComparer.Ordinal);

            if (evList != null) {
                for (int i = 0; i < evList.Count; i++) {
                    U8UsageEvent ev = evList[i];
                    promptTokens += ev.PromptTokens;
                    cachedPrefixTokens += ev.CachedPrefixTokens;
                    decodeTokens += ev.DecodeTokens;
                    decodeMs += ev.DecodeMs;
                    if (ev.TtftMs.HasValue) ttfts.Add(ev.TtftMs.Value);
                    if (ev.VramDeltaMib.HasValue) {
                        vramLast = ev.VramDeltaMib.Value;
                        vramMax = vramMax.HasValue ? Math.Max(vramMax.Value, ev.VramDeltaMib.Value) : ev.VramDeltaMib.Value;
                        vramSum += ev.VramDeltaMib.Value;
                        vramCount++;
                    }
                    if (ev.Energy != null && ev.Energy.Measured && ev.Energy.EnergyJoules.HasValue) {
                        measuredReqs++;
                        measuredJ += ev.Energy.EnergyJoules.Value;
                        measuredPromptTok += ev.PromptTokens;
                        measuredDecodeTok += ev.DecodeTokens;
                        if (ev.Energy.DtS.HasValue && ev.Energy.DtS.Value > 0.0)
                            measuredDtS += ev.Energy.DtS.Value;
                        sources.Add(ev.Energy.Source);
                    } else {
                        unmeasuredReqs++;
                    }
                }
            }

            ttfts.Sort();
            var sourceList = sources.ToList();
            sourceList.Sort(StringComparer.Ordinal);
            return BuildStatsDict(
                evList != null ? evList.Count : 0,
                promptTokens,
                cachedPrefixTokens,
                decodeTokens,
                decodeMs,
                U8Sanitizer.PercentileSorted(ttfts, 50.0),
                U8Sanitizer.PercentileSorted(ttfts, 95.0),
                "exact_ring_interpolated",
                vramLast,
                vramMax,
                vramCount > 0 ? (double?)(vramSum / vramCount) : null,
                measuredReqs,
                unmeasuredReqs,
                measuredJ,
                measuredPromptTok,
                measuredDecodeTok,
                measuredDtS,
                sourceList);
        }

        List<U8UsageEvent> WindowEventsLocked(double nowTs, double? windowS)
        {
            var result = new List<U8UsageEvent>();
            if (!windowS.HasValue) {
                result.AddRange(events);
                return result;
            }
            double cutoff = nowTs - windowS.Value;
            foreach (U8UsageEvent ev in events) {
                if (ev.TimestampS >= cutoff && ev.TimestampS <= nowTs)
                    result.Add(ev);
            }
            return result;
        }

        Dictionary<string, object> SnapshotLocked(double nowTs, double? windowS)
        {
            List<U8UsageEvent> winEvents = WindowEventsLocked(nowTs, windowS);
            var byBucket = new Dictionary<BucketKey, List<U8UsageEvent>>();
            var byMode = new Dictionary<string, List<U8UsageEvent>>(StringComparer.Ordinal);
            var modeKeys = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);

            for (int i = 0; i < winEvents.Count; i++) {
                U8UsageEvent ev = winEvents[i];
                var bk = new BucketKey(ev.AgentId, ev.Client, ev.KeyId, ev.Model, ev.Quality, ev.SamplingBucket);
                List<U8UsageEvent> bList;
                if (!byBucket.TryGetValue(bk, out bList)) {
                    bList = new List<U8UsageEvent>();
                    byBucket[bk] = bList;
                }
                bList.Add(ev);

                string mKey = ev.Quality + "|" + ev.SamplingBucket;
                List<U8UsageEvent> mList;
                if (!byMode.TryGetValue(mKey, out mList)) {
                    mList = new List<U8UsageEvent>();
                    byMode[mKey] = mList;
                    modeKeys[mKey] = new KeyValuePair<string, string>(ev.Quality, ev.SamplingBucket);
                }
                mList.Add(ev);
            }

            var allKeys = lifetime.Keys.ToList();
            allKeys.Sort();

            var bucketsOut = new List<object>(allKeys.Count);
            for (int i = 0; i < allKeys.Count; i++) {
                BucketKey bk = allKeys[i];
                List<U8UsageEvent> bEvents;
                byBucket.TryGetValue(bk, out bEvents);
                bucketsOut.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["agent_id"] = bk.AgentId,
                    ["client"] = bk.Client,
                    ["key_id"] = bk.KeyId,
                    ["model"] = bk.Model,
                    ["quality"] = bk.Quality,
                    ["quality_label"] = U8Constants.QualityDisplay[bk.Quality],
                    ["sampling_bucket"] = bk.SamplingBucket,
                    ["sampling_label"] = U8Constants.SamplingDisplay[bk.SamplingBucket],
                    ["rolling"] = AggregateEvents(bEvents),
                    ["lifetime"] = lifetime[bk].ToDict()
                });
            }

            var sortedModeIds = byMode.Keys.ToList();
            sortedModeIds.Sort(StringComparer.Ordinal);
            var totalsByMode = new List<object>(sortedModeIds.Count);
            for (int i = 0; i < sortedModeIds.Count; i++) {
                string mid = sortedModeIds[i];
                var pair = modeKeys[mid];
                totalsByMode.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["quality"] = pair.Key,
                    ["quality_label"] = U8Constants.QualityDisplay[pair.Key],
                    ["sampling_bucket"] = pair.Value,
                    ["sampling_label"] = U8Constants.SamplingDisplay[pair.Value],
                    ["rolling"] = AggregateEvents(byMode[mid])
                });
            }

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = U8Constants.SchemaVersion,
                ["generated_at_s"] = U8Sanitizer.NormRound(nowTs, 6),
                ["max_events"] = maxEvents,
                ["max_buckets"] = maxBuckets,
                ["ring_events"] = events.Count,
                ["window_events"] = winEvents.Count,
                ["window_s"] = windowS.HasValue ? U8Sanitizer.NormRound(windowS.Value, 3) : null,
                ["evicted_events"] = evictedEvents,
                ["dropped_malformed"] = droppedMalformed,
                ["overflow_events"] = overflowEvents,
                ["secret_redactions"] = secretRedactions,
                ["energy_policy"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["unmeasured_value"] = null,
                    ["unmeasured_label"] = U8Constants.EnergyStatusNotMeasured,
                    ["joules_per_token_basis"] = "measured_energy_joules / measured_decode_tokens",
                    ["mixed_mode_aggregation"] = false
                },
                ["buckets"] = bucketsOut,
                ["totals_by_mode"] = totalsByMode
            };
        }

        internal Dictionary<string, object> Snapshot(double? nowTs = null, double? windowS = null)
        {
            double ts = nowTs.HasValue ? nowTs.Value : clock();
            if (!U8Sanitizer.IsFinite(ts) || ts < 0.0)
                throw new ArgumentException("nowTs must be finite and >= 0.", nameof(nowTs));
            if (windowS.HasValue && (!U8Sanitizer.IsFinite(windowS.Value) || windowS.Value < 0.0))
                throw new ArgumentException("windowS must be finite and >= 0.", nameof(windowS));
            lock (gate) {
                return SnapshotLocked(ts, windowS);
            }
        }

        internal string ExportJson(double? nowTs = null, double? windowS = null, int indent = 0)
        {
            return U8JsonWriter.Serialize(Snapshot(nowTs, windowS), indent);
        }

        internal Dictionary<string, object> ExportUiStrip(double? nowTs = null, double? windowS = null, int maxAgents = 8)
        {
            if (maxAgents <= 0) throw new ArgumentOutOfRangeException(nameof(maxAgents), "maxAgents must be > 0.");
            Dictionary<string, object> snap = Snapshot(nowTs, windowS);
            var buckets = (List<object>)snap["buckets"];
            var active = new List<Dictionary<string, object>>();
            for (int i = 0; i < buckets.Count; i++) {
                var b = (Dictionary<string, object>)buckets[i];
                var r = (Dictionary<string, object>)b["rolling"];
                if (Convert.ToInt64(r["requests"], CultureInfo.InvariantCulture) > 0)
                    active.Add(b);
            }
            active.Sort((a, b) => {
                var ra = (Dictionary<string, object>)a["rolling"];
                var rb = (Dictionary<string, object>)b["rolling"];
                int c = Convert.ToInt64(rb["requests"], CultureInfo.InvariantCulture)
                    .CompareTo(Convert.ToInt64(ra["requests"], CultureInfo.InvariantCulture));
                if (c != 0) return c;
                c = string.CompareOrdinal((string)a["agent_id"], (string)b["agent_id"]);
                if (c != 0) return c;
                c = string.CompareOrdinal((string)a["model"], (string)b["model"]);
                if (c != 0) return c;
                c = string.CompareOrdinal((string)a["quality"], (string)b["quality"]);
                if (c != 0) return c;
                return string.CompareOrdinal((string)a["sampling_bucket"], (string)b["sampling_bucket"]);
            });

            var rows = new List<object>();
            bool anyMeasured = false;
            int limit = Math.Min(maxAgents, active.Count);
            for (int i = 0; i < limit; i++) {
                var b = active[i];
                var r = (Dictionary<string, object>)b["rolling"];
                string eStatus = (string)r["energy_status"];
                if (string.Equals(eStatus, U8Constants.EnergyStatusMeasured, StringComparison.Ordinal))
                    anyMeasured = true;
                rows.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["agent_id"] = b["agent_id"],
                    ["client"] = b["client"],
                    ["key_id"] = b["key_id"],
                    ["model"] = b["model"],
                    ["quality_label"] = b["quality_label"],
                    ["sampling_label"] = b["sampling_label"],
                    ["requests"] = r["requests"],
                    ["prompt_tokens"] = r["prompt_tokens"],
                    ["decode_tokens"] = r["decode_tokens"],
                    ["ttft_ms_p50"] = r["ttft_ms_p50"],
                    ["ttft_ms_p95"] = r["ttft_ms_p95"],
                    ["decode_tok_s"] = r["decode_tok_s"],
                    ["prefix_hit_pct"] = r["prefix_hit_pct"],
                    ["vram_delta_mib"] = r["vram_delta_mib"],
                    ["joules_per_token"] = r["joules_per_token"],
                    ["energy_status"] = eStatus,
                    ["energy_coverage_pct"] = r["energy_coverage_pct"]
                });
            }

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = U8Constants.UiStripSchemaVersion,
                ["generated_at_s"] = snap["generated_at_s"],
                ["energy_status"] = anyMeasured ? U8Constants.EnergyStatusMeasured : U8Constants.EnergyStatusNotMeasured,
                ["max_events"] = snap["max_events"],
                ["ring_events"] = snap["ring_events"],
                ["evicted_events"] = snap["evicted_events"],
                ["rows"] = rows
            };
        }

        internal string ExportUiStripJson(double? nowTs = null, double? windowS = null, int maxAgents = 8, int indent = 0)
        {
            return U8JsonWriter.Serialize(ExportUiStrip(nowTs, windowS, maxAgents), indent);
        }

        static string BuildPromLabels(Dictionary<string, object> b)
        {
            return "{" +
                "agent_id=\"" + U8Sanitizer.EscapePrometheusLabel((string)b["agent_id"]) + "\"," +
                "client=\"" + U8Sanitizer.EscapePrometheusLabel((string)b["client"]) + "\"," +
                "key_id=\"" + U8Sanitizer.EscapePrometheusLabel((string)b["key_id"]) + "\"," +
                "model=\"" + U8Sanitizer.EscapePrometheusLabel((string)b["model"]) + "\"," +
                "quality=\"" + U8Sanitizer.EscapePrometheusLabel((string)b["quality"]) + "\"," +
                "sampling=\"" + U8Sanitizer.EscapePrometheusLabel((string)b["sampling_bucket"]) + "\"}";
        }

        static void EmitPromFamily(
            StringBuilder sb,
            string prefix,
            string name,
            string mtype,
            string helpText,
            IList<KeyValuePair<string, object>> samples)
        {
            sb.Append("# HELP ").Append(prefix).Append('_').Append(name).Append(' ').Append(helpText).Append('\n');
            sb.Append("# TYPE ").Append(prefix).Append('_').Append(name).Append(' ').Append(mtype).Append('\n');
            for (int i = 0; i < samples.Count; i++) {
                object val = samples[i].Value;
                string vStr;
                if (val is long lv) vStr = lv.ToString(CultureInfo.InvariantCulture);
                else if (val is int iv) vStr = iv.ToString(CultureInfo.InvariantCulture);
                else vStr = U8Sanitizer.FormatPromFloat(Convert.ToDouble(val, CultureInfo.InvariantCulture));
                sb.Append(prefix).Append('_').Append(name).Append(samples[i].Key).Append(' ').Append(vStr).Append('\n');
            }
        }

        internal string ExportPrometheus(double? nowTs = null, double? windowS = null, string metricPrefix = "arcane_usage")
        {
            if (!U8Sanitizer.IsValidPromMetricPrefix(metricPrefix))
                throw new ArgumentException("Invalid Prometheus metricPrefix.", nameof(metricPrefix));

            Dictionary<string, object> snap = Snapshot(nowTs, windowS);
            var rawBuckets = (List<object>)snap["buckets"];
            var buckets = new List<Dictionary<string, object>>(rawBuckets.Count);
            var labels = new List<string>(rawBuckets.Count);
            for (int i = 0; i < rawBuckets.Count; i++) {
                var b = (Dictionary<string, object>)rawBuckets[i];
                buckets.Add(b);
                labels.Add(BuildPromLabels(b));
            }

            var sb = new StringBuilder(1024);

            EmitPromFamily(sb, metricPrefix, "requests_total", "counter",
                "Lifetime inference requests per agent/model/quality/sampling bucket.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(labels[i], ((Dictionary<string, object>)b["lifetime"])["requests"])).ToList());
            EmitPromFamily(sb, metricPrefix, "prompt_tokens_total", "counter",
                "Lifetime prompt tokens per bucket.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(labels[i], ((Dictionary<string, object>)b["lifetime"])["prompt_tokens"])).ToList());
            EmitPromFamily(sb, metricPrefix, "cached_prefix_tokens_total", "counter",
                "Lifetime cached prefix tokens per bucket.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(labels[i], ((Dictionary<string, object>)b["lifetime"])["cached_prefix_tokens"])).ToList());
            EmitPromFamily(sb, metricPrefix, "decode_tokens_total", "counter",
                "Lifetime decode tokens per bucket.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(labels[i], ((Dictionary<string, object>)b["lifetime"])["decode_tokens"])).ToList());
            EmitPromFamily(sb, metricPrefix, "energy_measured_requests_total", "counter",
                "Lifetime requests with valid measured GPU energy.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(labels[i], ((Dictionary<string, object>)b["lifetime"])["measured_energy_requests"])).ToList());
            EmitPromFamily(sb, metricPrefix, "energy_unmeasured_requests_total", "counter",
                "Lifetime requests with NOT_MEASURED GPU energy.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(labels[i], ((Dictionary<string, object>)b["lifetime"])["unmeasured_energy_requests"])).ToList());

            var lifeEnergySamples = new List<KeyValuePair<string, object>>();
            for (int i = 0; i < buckets.Count; i++) {
                object val = ((Dictionary<string, object>)buckets[i]["lifetime"])["energy_joules"];
                if (val != null) lifeEnergySamples.Add(new KeyValuePair<string, object>(labels[i], val));
            }
            EmitPromFamily(sb, metricPrefix, "energy_joules_total", "counter",
                "Lifetime measured GPU energy in joules (omitted when NOT_MEASURED).", lifeEnergySamples);

            EmitPromFamily(sb, metricPrefix, "energy_measured", "gauge",
                "1 if rolling window has measured GPU energy for this bucket, else 0.",
                buckets.Select((b, i) => new KeyValuePair<string, object>(
                    labels[i],
                    string.Equals((string)((Dictionary<string, object>)b["rolling"])["energy_status"], U8Constants.EnergyStatusMeasured, StringComparison.Ordinal) ? 1L : 0L)).ToList());

            EmitRollingOptionalGauge(sb, metricPrefix, "ttft_ms_p50", "Rolling window TTFT p50 in milliseconds.", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "ttft_ms_p95", "Rolling window TTFT p95 in milliseconds.", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "decode_tok_s", "Rolling window decode throughput in tokens/sec.", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "prefix_hit_pct", "Rolling window KV prefix-cache hit percentage.", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "vram_delta_mib", "Most recent rolling VRAM delta in MiB.", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "joules_per_token", "Rolling GPU joules per measured decode token (omitted when NOT_MEASURED).", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "joules_per_total_token", "Rolling GPU joules per measured prompt+decode token (omitted when NOT_MEASURED).", buckets, labels);
            EmitRollingOptionalGauge(sb, metricPrefix, "avg_watts", "Rolling average GPU watts over measured intervals (omitted when NOT_MEASURED).", buckets, labels);

            EmitPromFamily(sb, metricPrefix, "evicted_events_total", "counter",
                "Total events evicted from the bounded rolling ring buffer.",
                new[] { new KeyValuePair<string, object>("", snap["evicted_events"]) });
            EmitPromFamily(sb, metricPrefix, "dropped_malformed_total", "counter",
                "Total malformed telemetry records rejected fail-closed.",
                new[] { new KeyValuePair<string, object>("", snap["dropped_malformed"]) });

            return sb.ToString();
        }

        static void EmitRollingOptionalGauge(
            StringBuilder sb,
            string prefix,
            string fieldName,
            string helpText,
            List<Dictionary<string, object>> buckets,
            List<string> labels)
        {
            var samples = new List<KeyValuePair<string, object>>();
            for (int i = 0; i < buckets.Count; i++) {
                object val = ((Dictionary<string, object>)buckets[i]["rolling"])[fieldName];
                if (val != null) samples.Add(new KeyValuePair<string, object>(labels[i], val));
            }
            EmitPromFamily(sb, prefix, fieldName, "gauge", helpText, samples);
        }

        internal string FormatB70TopTable(double? nowTs = null, double? windowS = null)
        {
            Dictionary<string, object> snap = Snapshot(nowTs, windowS);
            var buckets = (List<object>)snap["buckets"];
            string header = string.Format(
                CultureInfo.InvariantCulture,
                "{0,-26} {1,-20} {2,-14} {3,4} {4,7} {5,7} {6,7} {7,6} {8,7} {9,12}",
                "AGENT", "MODEL", "MODE", "REQ", "TTFT50", "TTFT95", "TOK/S", "HIT%", "VRAMd", "J/TOK");
            var sb = new StringBuilder();
            sb.Append(header).Append('\n');
            sb.Append('-', header.Length).Append('\n');
            for (int i = 0; i < buckets.Count; i++) {
                var b = (Dictionary<string, object>)buckets[i];
                var r = (Dictionary<string, object>)b["rolling"];
                string mode = (string)b["quality_label"] + "/" + (string)b["sampling_label"];
                string t50 = r["ttft_ms_p50"] == null ? "N/A" : Convert.ToDouble(r["ttft_ms_p50"], CultureInfo.InvariantCulture).ToString("0.0", CultureInfo.InvariantCulture);
                string t95 = r["ttft_ms_p95"] == null ? "N/A" : Convert.ToDouble(r["ttft_ms_p95"], CultureInfo.InvariantCulture).ToString("0.0", CultureInfo.InvariantCulture);
                string tps = r["decode_tok_s"] == null ? "N/A" : Convert.ToDouble(r["decode_tok_s"], CultureInfo.InvariantCulture).ToString("0.0", CultureInfo.InvariantCulture);
                string hit = r["prefix_hit_pct"] == null ? "N/A" : Convert.ToDouble(r["prefix_hit_pct"], CultureInfo.InvariantCulture).ToString("0.0", CultureInfo.InvariantCulture);
                string vram = r["vram_delta_mib"] == null ? "N/A" : Convert.ToDouble(r["vram_delta_mib"], CultureInfo.InvariantCulture).ToString("+0.0;-0.0;+0.0", CultureInfo.InvariantCulture);
                string jpt = r["joules_per_token"] == null
                    ? U8Constants.EnergyStatusNotMeasured
                    : Convert.ToDouble(r["joules_per_token"], CultureInfo.InvariantCulture).ToString("0.0000", CultureInfo.InvariantCulture);
                string agent = Trunc((string)b["agent_id"], 26);
                string model = Trunc((string)b["model"], 20);
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0,-26} {1,-20} {2,-14} {3,4} {4,7} {5,7} {6,7} {7,6} {8,7} {9,12}\n",
                    agent, model, mode,
                    Convert.ToInt64(r["requests"], CultureInfo.InvariantCulture),
                    t50, t95, tps, hit, vram, jpt);
            }
            return sb.ToString();
        }

        static string Trunc(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length > max ? s.Substring(0, max) : s;
        }

        internal static U8UsageTelemetryTracker BuildSyntheticDemoTracker()
        {
            var attr = new U8AgentAttributor("u8-synthetic-demo-salt-not-for-prod");
            var tracker = new U8UsageTelemetryTracker(attr, maxEvents: 64, clock: () => 1000.0);
            tracker.RecordRequest(new U8UsageRecordRequest {
                Client = "Claude Code",
                ApiKey = "demo-placeholder-key-alpha",
                Model = "qwen4-35b-a3b",
                Quality = "lossless",
                Temperature = 0.0,
                PromptTokens = 4000,
                CachedPrefixTokens = 3000,
                DecodeTokens = 200,
                TtftMs = 145.0,
                DecodeMs = 2000.0,
                VramDeltaMib = 128.0,
                TimestampS = 995.0,
                EnergyStart = new U8EnergySample {
                    TimestampS = 993.0,
                    Source = U8Constants.SensorSourceHwmonEnergy,
                    GpuId = "hwmon0",
                    EnergyUj = 10000000UL
                },
                EnergyEnd = new U8EnergySample {
                    TimestampS = 995.0,
                    Source = U8Constants.SensorSourceHwmonEnergy,
                    GpuId = "hwmon0",
                    EnergyUj = 510000000UL
                }
            });
            tracker.RecordRequest(new U8UsageRecordRequest {
                Client = "Codex",
                ApiKey = "demo-placeholder-key-beta",
                Model = "qwen4-35b-a3b",
                Quality = "balanced",
                Temperature = 0.7,
                PromptTokens = 2000,
                CachedPrefixTokens = 500,
                DecodeTokens = 200,
                TtftMs = 92.0,
                DecodeMs = 1000.0,
                VramDeltaMib = 64.0,
                TimestampS = 997.0
            });
            return tracker;
        }
    }

    internal sealed class U8ExportResult
    {
        internal string Format { get; set; } = "json";
        internal string ContentType { get; set; } = "application/json";
        internal string Payload { get; set; } = "";
        internal Dictionary<string, object> UiStripObject { get; set; }
    }
}
