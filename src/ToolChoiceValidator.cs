using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    internal enum ToolChoiceKind
    {
        Unspecified,
        Auto,
        None,
        Required,
        NamedFunction
    }

    internal sealed class ToolChoiceValidationResult
    {
        internal bool IsValid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal ToolChoiceKind Kind { get; set; }
        internal string FunctionName { get; set; }
        internal string[] AvailableTools { get; set; } = Array.Empty<string>();
        internal object NormalizedToolChoice { get; set; }
        internal string NormalizedToolChoiceJson { get; set; }
        internal IDictionary<string, object> NormalizedRequest { get; set; }
        internal string NormalizedRequestJson { get; set; }

        internal string ToOpenAiErrorJson()
        {
            return Json.Write(new Dictionary<string, object>(StringComparer.Ordinal) {
                ["error"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "invalid_request_error",
                    ["code"] = ErrorCode ?? "invalid_tool_choice",
                    ["param"] = "tool_choice",
                    ["message"] = ErrorMessage ?? "Invalid tool_choice."
                }
            });
        }
    }

    // U1 strict OpenAI-compatible named tool_choice validator and normalizer.
    // Validates string modes ("auto", "none", "required") and structured named function objects
    // ({"type":"function","function":{"name":"<name>"}}) against declared tools, failing closed
    // without throwing unhandled exceptions on malformed JSON, wrong types, or missing fields.
    internal static class ToolChoiceValidator
    {
        internal const int MaxToolNameLength = 64;
        internal const int MaxToolsCount = 256;
        internal const int MaxRawJsonBytes = 4 * 1024 * 1024;

        static readonly Regex ToolNameRegex = new Regex(
            @"^[A-Za-z0-9_-]{1,64}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly HashSet<string> AllowedModes = new HashSet<string>(StringComparer.Ordinal) {
            "auto", "none", "required"
        };

        static readonly HashSet<string> AllowedRootKeys = new HashSet<string>(StringComparer.Ordinal) {
            "type", "function"
        };

        static readonly HashSet<string> AllowedFunctionKeys = new HashSet<string>(StringComparer.Ordinal) {
            "name"
        };

        static JavaScriptSerializer CreateSerializer() =>
            new JavaScriptSerializer { MaxJsonLength = MaxRawJsonBytes, RecursionLimit = 48 };

        internal static bool IsValidToolName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.Length > MaxToolNameLength) return false;
            return ToolNameRegex.IsMatch(name);
        }

        internal static IDictionary<string, object> BuildNamedFunctionChoice(string functionName)
        {
            if (!IsValidToolName(functionName)) {
                throw new ArgumentException(
                    "Function name must match ^[A-Za-z0-9_-]{1,64}$ (got '" + (functionName ?? "") + "').",
                    nameof(functionName));
            }
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["type"] = "function",
                ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["name"] = functionName
                }
            };
        }

        internal static bool TryParseStrictJson(string rawJson, out object parsed, out string errorCode, out string errorMessage)
        {
            parsed = null;
            errorCode = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(rawJson)) {
                errorCode = "invalid_json";
                errorMessage = "JSON payload must not be empty.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(rawJson) > MaxRawJsonBytes) {
                errorCode = "payload_too_large";
                errorMessage = "JSON payload exceeded " + MaxRawJsonBytes + " byte limit.";
                return false;
            }
            if (ArcaneP2PBridgeClient.HasInvalidBareJsonToken(rawJson)) {
                errorCode = "invalid_json";
                errorMessage = "JSON payload contains an invalid bare token (such as NaN, Infinity, or undefined).";
                return false;
            }
            string dupPath;
            if (CatalogV2Validator.TryFindDuplicateJsonKey(rawJson, out dupPath)) {
                errorCode = "duplicate_json_key";
                errorMessage = "JSON payload contains duplicate key '" + dupPath + "'.";
                return false;
            }
            try {
                parsed = CreateSerializer().DeserializeObject(rawJson);
                return true;
            } catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException) {
                errorCode = "invalid_json";
                errorMessage = "Malformed JSON payload: " + ex.Message;
                return false;
            }
        }

        internal static bool ValidateDeclaredTools(
            object toolsObj,
            out string[] declaredNames,
            out string errorCode,
            out string errorMessage)
        {
            declaredNames = Array.Empty<string>();
            errorCode = null;
            errorMessage = null;

            if (toolsObj == null) return true;

            object[] toolArray = toolsObj as object[];
            if (toolArray == null) {
                errorCode = "invalid_tools";
                errorMessage = "Field 'tools' must be a JSON array of function tool definitions.";
                return false;
            }
            if (toolArray.Length > MaxToolsCount) {
                errorCode = "invalid_tools";
                errorMessage = "Field 'tools' exceeded maximum count (" + MaxToolsCount + ").";
                return false;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<string>(toolArray.Length);

            for (int i = 0; i < toolArray.Length; i++) {
                var entry = toolArray[i] as IDictionary<string, object>;
                if (entry == null) {
                    errorCode = "invalid_tools";
                    errorMessage = "Tool entry at index " + i + " must be a JSON object.";
                    return false;
                }
                object rawType;
                if (!entry.TryGetValue("type", out rawType) || !(rawType is string typeStr) ||
                    !string.Equals(typeStr, "function", StringComparison.Ordinal)) {
                    errorCode = "invalid_tools";
                    errorMessage = "Tool entry at index " + i + " must have type 'function'.";
                    return false;
                }
                object rawFn;
                var fnObj = entry.TryGetValue("function", out rawFn) ? rawFn as IDictionary<string, object> : null;
                if (fnObj == null) {
                    errorCode = "invalid_tools";
                    errorMessage = "Tool entry at index " + i + " is missing a 'function' object.";
                    return false;
                }
                object rawName;
                if (!fnObj.TryGetValue("name", out rawName) || !(rawName is string nameStr)) {
                    errorCode = "invalid_tools";
                    errorMessage = "Tool entry at index " + i + " is missing string 'function.name'.";
                    return false;
                }
                if (!IsValidToolName(nameStr)) {
                    errorCode = "tool_choice_invalid_function_name";
                    errorMessage = "Tool entry at index " + i + " has invalid function.name '" + nameStr +
                        "'; names must match ^[A-Za-z0-9_-]{1,64}$.";
                    return false;
                }
                if (!seen.Add(nameStr)) {
                    errorCode = "duplicate_tool_name";
                    errorMessage = "Duplicate tool declaration for function '" + nameStr + "'; tool names must be unique.";
                    return false;
                }
                names.Add(nameStr);
            }

            names.Sort(StringComparer.Ordinal);
            declaredNames = names.ToArray();
            return true;
        }

        static ToolChoiceValidationResult Fail(string code, string message, string[] availableTools)
        {
            return new ToolChoiceValidationResult {
                IsValid = false,
                ErrorCode = code,
                ErrorMessage = message,
                AvailableTools = availableTools ?? Array.Empty<string>()
            };
        }

        internal static ToolChoiceValidationResult Validate(object toolChoice, object tools)
        {
            string[] available;
            string toolsErrCode;
            string toolsErrMsg;
            if (!ValidateDeclaredTools(tools, out available, out toolsErrCode, out toolsErrMsg))
                return Fail(toolsErrCode, toolsErrMsg, Array.Empty<string>());

            if (toolChoice == null) {
                return new ToolChoiceValidationResult {
                    IsValid = true,
                    Kind = ToolChoiceKind.Unspecified,
                    AvailableTools = available,
                    NormalizedToolChoice = null,
                    NormalizedToolChoiceJson = null
                };
            }

            if (toolChoice is string mode) {
                if (!AllowedModes.Contains(mode)) {
                    return Fail(
                        "unknown_tool_choice_mode",
                        "Unsupported tool_choice string '" + mode + "'; expected 'auto', 'none', 'required', or {\"type\":\"function\",\"function\":{\"name\":\"...\"}}.",
                        available);
                }
                if (mode == "required" && available.Length == 0) {
                    return Fail(
                        "tool_choice_required_without_tools",
                        "tool_choice 'required' cannot be used when no tools are declared.",
                        available);
                }
                ToolChoiceKind kind = mode == "auto"
                    ? ToolChoiceKind.Auto
                    : mode == "none"
                        ? ToolChoiceKind.None
                        : ToolChoiceKind.Required;
                return new ToolChoiceValidationResult {
                    IsValid = true,
                    Kind = kind,
                    AvailableTools = available,
                    NormalizedToolChoice = mode,
                    NormalizedToolChoiceJson = Json.Write(mode)
                };
            }

            var choiceObj = toolChoice as IDictionary<string, object>;
            if (choiceObj == null) {
                return Fail(
                    "invalid_tool_choice_type",
                    "tool_choice must be a string mode ('auto', 'none', 'required') or an object {\"type\":\"function\",\"function\":{\"name\":\"...\"}}.",
                    available);
            }

            foreach (string key in choiceObj.Keys.OrderBy(k => k, StringComparer.Ordinal)) {
                if (!AllowedRootKeys.Contains(key)) {
                    return Fail(
                        "tool_choice_extra_field",
                        "Unexpected field '" + key + "' in tool_choice object; only 'type' and 'function' are allowed.",
                        available);
                }
            }

            object rawChoiceType;
            if (!choiceObj.TryGetValue("type", out rawChoiceType) || rawChoiceType == null) {
                return Fail(
                    "tool_choice_missing_type",
                    "Named tool_choice object must include \"type\": \"function\".",
                    available);
            }
            string choiceType = rawChoiceType as string;
            if (choiceType == null || !string.Equals(choiceType, "function", StringComparison.Ordinal)) {
                return Fail(
                    "tool_choice_invalid_type",
                    "Named tool_choice 'type' must be exactly 'function' (got '" + rawChoiceType.ToString() + "').",
                    available);
            }

            object rawFn;
            if (!choiceObj.TryGetValue("function", out rawFn) || rawFn == null) {
                return Fail(
                    "tool_choice_missing_function",
                    "Named tool_choice object must include a 'function' object with 'name'.",
                    available);
            }
            var fnObj = rawFn as IDictionary<string, object>;
            if (fnObj == null) {
                return Fail(
                    "tool_choice_missing_function",
                    "Named tool_choice 'function' field must be a JSON object.",
                    available);
            }

            foreach (string key in fnObj.Keys.OrderBy(k => k, StringComparer.Ordinal)) {
                if (!AllowedFunctionKeys.Contains(key)) {
                    return Fail(
                        "tool_choice_extra_field",
                        "Unexpected field 'function." + key + "' in tool_choice object; only 'function.name' is allowed.",
                        available);
                }
            }

            object rawFnName;
            if (!fnObj.TryGetValue("name", out rawFnName) || rawFnName == null) {
                return Fail(
                    "tool_choice_missing_function_name",
                    "Named tool_choice object must include non-empty string 'function.name'.",
                    available);
            }
            string fnName = rawFnName as string;
            if (fnName == null || !IsValidToolName(fnName)) {
                return Fail(
                    "tool_choice_invalid_function_name",
                    "Invalid tool_choice function.name '" + rawFnName.ToString() + "'; names must match ^[A-Za-z0-9_-]{1,64}$.",
                    available);
            }

            if (available.Length == 0) {
                return Fail(
                    "tool_choice_no_declared_tools",
                    "Named tool_choice function '" + fnName + "' cannot be used because no tools are declared.",
                    available);
            }

            if (Array.BinarySearch(available, fnName, StringComparer.Ordinal) < 0) {
                return Fail(
                    "tool_choice_undeclared_function",
                    "tool_choice function '" + fnName + "' is not declared in tools. Available tools: " +
                        string.Join(", ", available) + ".",
                    available);
            }

            var normalized = BuildNamedFunctionChoice(fnName);
            return new ToolChoiceValidationResult {
                IsValid = true,
                Kind = ToolChoiceKind.NamedFunction,
                FunctionName = fnName,
                AvailableTools = available,
                NormalizedToolChoice = normalized,
                NormalizedToolChoiceJson = Json.Write(normalized)
            };
        }

        internal static ToolChoiceValidationResult ValidateJson(string toolChoiceJson, string toolsJson = null)
        {
            object toolsObj = null;
            if (toolsJson != null) {
                string errCode;
                string errMsg;
                if (!TryParseStrictJson(toolsJson, out toolsObj, out errCode, out errMsg))
                    return Fail(errCode, errMsg, Array.Empty<string>());
            }

            object choiceObj = null;
            if (toolChoiceJson != null) {
                string errCode;
                string errMsg;
                if (!TryParseStrictJson(toolChoiceJson, out choiceObj, out errCode, out errMsg))
                    return Fail(errCode, errMsg, Array.Empty<string>());
            }

            return Validate(choiceObj, toolsObj);
        }

        internal static ToolChoiceValidationResult ValidateAndNormalizeRequestJson(string requestJson)
        {
            object parsed;
            string errCode;
            string errMsg;
            if (!TryParseStrictJson(requestJson, out parsed, out errCode, out errMsg))
                return Fail(errCode, errMsg, Array.Empty<string>());

            var req = parsed as IDictionary<string, object>;
            if (req == null)
                return Fail("invalid_json", "Chat request payload must be a JSON object.", Array.Empty<string>());

            object toolsObj = null;
            req.TryGetValue("tools", out toolsObj);
            object choiceObj = null;
            bool hasChoiceKey = req.TryGetValue("tool_choice", out choiceObj);

            ToolChoiceValidationResult result = Validate(choiceObj, toolsObj);
            if (!result.IsValid) return result;

            var normalizedReq = new Dictionary<string, object>(req, StringComparer.Ordinal);
            if (result.NormalizedToolChoice != null)
                normalizedReq["tool_choice"] = result.NormalizedToolChoice;
            else if (hasChoiceKey && choiceObj == null)
                normalizedReq.Remove("tool_choice");

            result.NormalizedRequest = normalizedReq;
            result.NormalizedRequestJson = Json.Write(normalizedReq);
            return result;
        }
    }
}
