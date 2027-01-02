using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    internal sealed class Turn
    {
        internal readonly string Role;
        internal string Text, Reasoning = "", Notice, ToolId, Metrics, Creation, Measurement;
        internal string CreationFormat, FileStatus, RepairMode, Sources;
        internal string WebSources;
        internal bool FreshBrowserData;
        internal int ReplyBudget, OutputTokens, HitReplyLimit, FileRetryLimit;
        internal int ShortenedExchanges;
        internal bool Raw, Building, Spoken, ReadOnce;
        internal readonly List<Attachment> Files = new List<Attachment>();
        internal readonly List<ToolCall> Calls = new List<ToolCall>();
        internal Turn(string role, string text) { Role = role; Text = text; }
    }

    internal sealed class ToolCall
    {
        internal string Id = "", Name = "", Arguments = "";
        internal object Message() => new { id = Id, type = "function", function = new { name = Name, arguments = Arguments } };
    }

    internal sealed class Features
    {
        internal bool Sampling, Json, Thinking, Images, Video, Audio, Tools;
        internal int Context, PromptTokens;
        internal int SuggestedLimit => Thinking && Context >= 2048 ? 1024 : Context > 0 && Context <= 1024 ? 256 : 512;
        internal string Metrics(int count, double seconds, double? decodeRate=null, double? promptMs=null)
        {
            var values = new List<string>();
            if (decodeRate.HasValue) values.Add(decodeRate.Value.ToString("0.0")+" tok/s decode");
            else if (count > 0 && seconds > 0) values.Add((count / seconds).ToString("0.0") + " tok/s overall");
            if (promptMs.HasValue) values.Add((promptMs.Value<1000 ? promptMs.Value.ToString("0")+" ms" :
                (promptMs.Value/1000).ToString("0.0")+" s")+" prompt");
            if (PromptTokens > 0 && Context > 0 && count > 0)
                values.Add(((long)PromptTokens + count).ToString("N0") + " / " + Context.ToString("N0") + " context");
            return string.Join("   ·   ", values);
        }
        internal string Inputs => "Text" + (Images ? " · Images" : "") + (Video ? " · Video" : "") + (Audio ? " · Audio" : "");
    }

    internal static class Json
    {
        static JavaScriptSerializer Codec() => new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 48 };
        internal static string Write(object data) => Codec().Serialize(data);
        internal static object Read(string data) => Codec().DeserializeObject(data);
        internal static IDictionary<string, object> Map(object value) =>
            value as IDictionary<string, object> ?? throw new InvalidDataException("Expected a JSON object.");
        internal static object Get(object obj, string key) =>
            obj is IDictionary<string, object> map && map.TryGetValue(key, out object v) ? v : null;
        internal static string Str(object obj, string key) => Get(obj, key) as string;
        internal static bool Flag(object obj, string key) => Equals(Get(obj, key), true) || Str(obj, key) == "1";
    }

    // Per-session controls. Prompts, schemas, server addresses and tool definitions stay out of preferences.
    internal sealed class Generation
    {
        internal string SystemPrompt = "", SchemaText = "", ToolText = "";
        internal string Thinking = "Auto", Format = "Text";
        internal string ReasoningEffort;
        internal string Input = "Chat";
        internal bool Resume, LineSchema;
        internal bool ReturnProgress { get; set; }
        internal bool Raw => Input != "Chat";
        internal double Temperature, TopP = 1, MinP, Penalty = 1;
        internal int TopK;
        internal long? Seed;
        internal bool Structured => Format != "Text";
        internal bool Sampling => Temperature != 0 || TopP != 1 || MinP != 0 || TopK != 0 || Penalty != 1 || Seed.HasValue;
        internal object Schema;
        internal object[] Tools;
        internal object ToolChoice;
        internal sealed class InvalidSampling : ArgumentException
        {
            internal readonly string Field;
            internal InvalidSampling(string field,string message) : base(message) { Field=field; }
        }
        internal Generation Copy() => (Generation)MemberwiseClone();
        internal Turn ForLocalChat(Turn request)
        {
            // The constraint limits token choices, but the model can still emit only whitespace.
            if (!Structured || Raw || request.Role!="user" ||
                SystemPrompt.IndexOf("json",StringComparison.OrdinalIgnoreCase)>=0 ||
                request.Text.IndexOf("json",StringComparison.OrdinalIgnoreCase)>=0) return request;
            var hint = new Turn("user",request.Text+"\n\nReturn a JSON object.");
            hint.Files.AddRange(request.Files);
            return hint;
        }

        internal Generation ForVoice(Features caps,bool concise=false)
        {
            var opt=(Generation)MemberwiseClone();
            if (caps.Thinking && Thinking=="Auto") opt.Thinking="Off";
            if (SystemPrompt.Length==0) opt.SystemPrompt=concise ?
                "Answer briefly in plain speech unless asked for detail." :
                "Speak naturally. Start with a short direct answer. Keep it brief unless asked for detail.";
            return opt;
        }
        internal void Validate(Features caps,bool compatible=false)
        {
            if (Raw && (SystemPrompt.Length > 0 || Thinking != "Auto" || ReasoningEffort != null || ToolText.Length > 0))
                throw new ArgumentException("Raw input uses one prompt. Clear the system prompt and tools, and choose Auto thinking.");
            if (Sampling && !caps.Sampling) throw new ArgumentException("This worker does not support sampling. Reset Chat options.");
            // Compatible servers do not advertise capabilities. An explicit
            // request for line edits uses the standard response_format field.
            if (Structured && !caps.Json && !(compatible && LineSchema))
                throw new ArgumentException("This worker does not support JSON mode.");
            if ((Thinking != "Auto" || ReasoningEffort != null) && !caps.Thinking) throw new ArgumentException("Use Auto thinking with this model.");
            if (Structured && Thinking == "On") throw new ArgumentException("Choose Auto or Off for JSON output.");
            if (!(Temperature>=0 && Temperature<=100)) throw new InvalidSampling(nameof(Temperature),"Enter a temperature from 0 to 100.");
            if (!(TopP>0 && TopP<=1)) throw new InvalidSampling(nameof(TopP),"Top P must be greater than 0 and at most 1.");
            if (TopK<0) throw new InvalidSampling(nameof(TopK),"Top K must be zero or a positive whole number.");
            if (!(MinP>=0 && MinP<1)) throw new InvalidSampling(nameof(MinP),"Min P must be at least 0 and less than 1.");
            if (!(Penalty>0) || double.IsInfinity(Penalty)) throw new InvalidSampling(nameof(Penalty),"Repeat penalty must be greater than 0.");
            if (Seed<0 || Seed>9007199254740991) throw new InvalidSampling(nameof(Seed),"Enter a seed from 0 to 9007199254740991 or leave it blank.");
            object schema=null;
            object[] tools=null;
            if (Format == "JSON schema") {
                try { schema = Json.Read(SchemaText); }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException) {
                    throw new ArgumentException("Enter a valid JSON schema. Check the quotes, commas and braces.");
                }
                if (Json.Str(schema, "type") != "object") throw new ArgumentException("The schema must describe an object.");
            }
            if (ToolText.Length > 0) {
                if (!caps.Tools || Structured) throw new ArgumentException("Tools require a compatible Arcane server and Text output.");
                try { tools = Json.Read(ToolText) as object[]; }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException) {
                    throw new ArgumentException("Provide a JSON array of function tool definitions.");
                }
                if (tools == null || tools.Length == 0 || tools.Any(t => Json.Str(t,"type") != "function" ||
                    string.IsNullOrWhiteSpace(Json.Str(Json.Get(t,"function"),"name"))))
                    throw new ArgumentException("Provide a JSON array of function tool definitions.");
            }
            if (ToolChoice != null) {
                if (!caps.Tools || Structured)
                    throw new ArgumentException("tool_choice requires a compatible Arcane server and Text output.");
                ToolChoiceValidationResult choiceCheck = ToolChoiceValidator.Validate(ToolChoice, tools);
                if (!choiceCheck.IsValid) throw new ArgumentException(choiceCheck.ErrorMessage);
                ToolChoice = choiceCheck.NormalizedToolChoice;
            }
            Schema = schema;
            Tools = tools;
        }
        internal string SamplingCommand => string.Format(CultureInfo.InvariantCulture,
            "S temp={0:R} top_p={1:R} top_k={2} min_p={3:R} rep={4:R}{5}", Temperature, TopP, TopK,
            MinP, Penalty, Seed.HasValue ? " seed=" + Seed.Value.ToString(CultureInfo.InvariantCulture) : "");
    }

    // Only leading reasoning blocks are special. Literal tags in an answer or code sample survive.
    // Buffer incomplete delimiters across token boundaries instead of briefly showing them as an answer.
    internal sealed class ReplyStream
    {
        readonly Turn turn;
        readonly Action updated;
        string pending = "", closing;
        bool answer;
        internal ReplyStream(Turn turn, Action updated)
        {
            this.turn = turn;
            this.updated = updated;
        }

        internal void Push(string part, bool reasoning = false)
        {
            if (reasoning) turn.Reasoning += part;
            else if (answer) turn.Text += part;
            else {
                pending += part;
                while (pending.Length > 0) {
                    if (closing != null) {
                        int pos = pending.IndexOf(closing, StringComparison.OrdinalIgnoreCase);
                        if (pos < 0) {
                            int keep = pending.LastIndexOf('<');
                            if (keep < 0 || !closing.StartsWith(pending.Substring(keep), StringComparison.OrdinalIgnoreCase))
                                keep = pending.Length;
                            turn.Reasoning += pending.Substring(0, keep);
                            pending = pending.Substring(keep);
                            break;
                        }
                        turn.Reasoning += pending.Substring(0, pos);
                        pending = pending.Substring(pos + closing.Length);
                        closing = null;
                    } else {
                        string text = pending.TrimStart();
                        if (text.Length == 0) break;
                        string opener = text.StartsWith("<thinking>", StringComparison.OrdinalIgnoreCase) ? "<thinking>" : "<think>";
                        if (text.StartsWith(opener, StringComparison.OrdinalIgnoreCase)) {
                            closing = "</" + opener.Substring(1);
                            pending = text.Substring(opener.Length);
                        } else if ("<think>".StartsWith(text, StringComparison.OrdinalIgnoreCase) ||
                                   "<thinking>".StartsWith(text, StringComparison.OrdinalIgnoreCase)) break;
                        else {
                            answer = true;
                            turn.Text = turn.Raw && turn.Reasoning.Length == 0 ? pending : text;
                            pending = "";
                        }
                    }
                }
            }
            updated();
        }

        internal void Finish()
        {
            if (closing != null) turn.Reasoning += pending;
            else if (pending.Length > 0 && !string.IsNullOrWhiteSpace(pending)) turn.Text += pending;
            pending = "";
            turn.Reasoning = turn.Reasoning.Trim();
            if (string.IsNullOrWhiteSpace(turn.Text) && turn.Calls.Count == 0 && turn.Reasoning.Length > 0)
                turn.Notice = "No final answer. Increase the reply limit or turn thinking off, then retry.";
            updated();
        }
    }
}
