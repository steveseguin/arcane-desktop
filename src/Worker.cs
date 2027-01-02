using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArcaneDesktop
{
    // One caller owns the pipe for the entire load or reply. Only Abort can interrupt a read.
    internal sealed partial class Worker : IDisposable
    {
        readonly string exePath;
        readonly Process child;
        readonly StreamReader output;
        readonly StreamWriter input;
        readonly Queue<string> log = new Queue<string>();
        int disposed;
        byte[][] pieces;
        bool native, g2, smol, sampled, constrained, startsThinking, rawOnly;
        readonly bool allowRaw;
        internal readonly Features Caps = new Features();
        string chatStart, chatEnd;
        string arch;
        int context, eos;
        internal string Device { get; private set; }
        internal string Architecture => arch;
        internal readonly string ModelFile;
        internal readonly long ModelBytes;
        internal bool Baseline { get; private set; }
        internal bool SupportsChat => !rawOnly;
        internal string Memory { get; private set; }
        internal string LimitReason { get; private set; }
        internal int? Restored { get; private set; }
        internal double? PromptMs { get; private set; }
        internal double? DecodeRate { get; private set; }

        // Ask has already removed @@FED. Old workers may omit the timing fields.
        internal static double? PromptTime(string fed)
        {
            var fields=fed.Split(' ');
            if (fields.Length>=3 && double.TryParse(fields[2],NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out var ms) && ms>=0 && !double.IsInfinity(ms)) return ms;
            return null;
        }

        internal static double? DecodeSpeed(string done,int count,bool stopped)
        {
            // Prefill predicts token one. An explicit end-of-turn costs one
            // additional step, whereas a token limit leaves the last token pending.
            var fields=done.Split(' ');
            int steps=count-(stopped ? 0 : 1);
            if (steps<=0 || fields.Length<3 || fields[0]!="@@DONE" ||
                !int.TryParse(fields[1],out int reported) || reported!=count ||
                !double.TryParse(fields[2],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double ms) ||
                !(ms>0) || double.IsInfinity(ms)) return null;
            return steps*1000.0/ms;
        }

        internal static int? RestoredCount(string response,int total)
        {
            if (int.TryParse(Field(response,"restored"),out int reused) && reused >= 0 && reused <= total &&
                int.TryParse(Field(response,"eval"),out int evaluated) && evaluated == total-reused) return reused;
            return null;
        }
        internal int ProcessId => child.Id;
        internal bool Alive { get { try { return !child.HasExited; } catch { return false; } } }

        internal Worker(string exe, string model, int card, int ctx, string projector = null, bool allowRaw = false)
        {
            this.allowRaw = allowRaw;
            if (!File.Exists(exe)) throw new FileNotFoundException("Select arcane.exe in Engine settings.");
            exePath = Path.GetFullPath(exe);
            if (!File.Exists(model)) throw new FileNotFoundException("Choose a local GGUF file.");
            ModelFile=Path.GetFileName(model);
            ModelBytes=new FileInfo(model).Length;
            if (!string.IsNullOrEmpty(projector) && !File.Exists(projector)) throw new FileNotFoundException("Choose a matching vision projector in Engine settings.");
            var info = new ProcessStartInfo {
                FileName = Path.GetFullPath(exe), WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe)),
                Arguments = "--model " + AppConnection.Quote(Path.GetFullPath(model)) + " --card " + card +
                    " --ctx " + ctx + " --kv f16 --temp 0" +
                    (string.IsNullOrEmpty(projector) ? "" : " --vision " + AppConnection.Quote(Path.GetFullPath(projector))) + " --serve",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            child = new Process { StartInfo = info };
            child.ErrorDataReceived += (_, e) => {
                if (string.IsNullOrEmpty(e.Data)) return;
                var match = Regex.Match(e.Data, @"\bname=(.+?) arch=([^ ]+)");
                if (match.Success) Device = match.Groups[1].Value + " \u00B7 " + match.Groups[2].Value;
                var size = Regex.Match(e.Data, @"\bVRAM=(\d+(?:\.\d+)? GiB)\b");
                if (size.Success) Memory = size.Groups[1].Value;
                lock (log) {
                    if (log.Count == 6) log.Dequeue();
                    log.Enqueue(e.Data);
                }
            };
            Device = "Intel GPU " + card;
            try {
                AppConnection.PlainInput();
                if (!child.Start()) throw new IOException("Could not start the Arcane engine process.");
                child.BeginErrorReadLine();
                output = child.StandardOutput;
                input = child.StandardInput;
                input.NewLine = "\n";
                input.AutoFlush = true;
            } catch {
                Abort();
                child.Dispose();
                throw;
            }
        }

        string Read()
        {
            string line = output.ReadLine();
            if (line == null) {
                if (child.WaitForExit(500)) child.WaitForExit();
                string last;
                lock (log) last = log.LastOrDefault();
                int exitCode = 0;
                bool hasExit = false;
                try {
                    if (!Alive) {
                        exitCode = child.ExitCode;
                        hasExit = true;
                    }
                } catch (InvalidOperationException) { }
                if (hasExit && exitCode == unchecked((int)0xc0000135)) {
                    var check = WindowsEngineRuntime.ValidateEngineDirectory(Path.GetDirectoryName(exePath));
                    last = check.MissingDlls.Length > 0
                        ? "Missing engine runtime DLL(s): " + string.Join(", ", check.MissingDlls) +
                          ". Reinstall Arcane or rebuild with -StageRuntime."
                        : "An engine DLL is missing. Reinstall Arcane or build with -StageRuntime.";
                }
                throw new IOException(last ?? "Arcane closed unexpectedly. Check your engine, driver and model.");
            }
            if (line == "@@ERR failed F: launch_embed_lookup unsupported type: 6")
                throw new NotSupportedException("This engine cannot read the model's Q5_0 token embeddings. Try a Q8_0 GGUF of the same model.");
            if (line.StartsWith("@@ERR ")) throw new InvalidDataException(line.Substring(6));
            return line;
        }

        static string Field(string line, string key)
        {
            string prefix = key + "=";
            return line.Split(' ').FirstOrDefault(t => t.StartsWith(prefix, StringComparison.Ordinal))?.Substring(prefix.Length);
        }

        string Ask(string command, string expected)
        {
            input.WriteLine(command);
            var line = Read();
            if (line == expected) return "";
            if (!line.StartsWith(expected + " ", StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected reply to " + command.Split(' ')[0] + ".");
            return line.Substring(expected.Length + 1);
        }

        static byte[] Bytes(string hex)
        {
            if (hex == null || (hex.Length & 1) != 0 || hex.Length > 1024 * 1024)
                throw new InvalidDataException("Invalid tokenizer data.");
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; ++i)
                bytes[i] = byte.Parse(hex.Substring(2*i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return bytes;
        }

        static string Hex(string s) => BitConverter.ToString(Encoding.UTF8.GetBytes(s)).Replace("-", "");

        internal void Load()
        {
            string line;
            do {
                line = Read();
                if (line.StartsWith("@@CAP ")) {
                    g2 = Field(line, "g2") == "1";
                    Caps.Sampling = Field(line, "sampling") == "1";
                    Caps.Images = Field(line, "vision") == "1";
                    Caps.Json = Field(line, "json_schema") == "1";
                }
            } while (!line.StartsWith("@@READY "));
            arch = Field(line, "arch") ?? "";
            Baseline = Field(line,"kv")=="f16" && Field(line,"spec")=="none" && Field(line,"mode")=="lossless" &&
                Field(line,"tp")=="1" && Field(line,"slots")=="1" && Field(line,"mtp")=="0";
            native = !string.IsNullOrEmpty(Field(line, "native_text_chat"));
            Caps.Images &= arch == "qwen35" || arch == "qwen35moe" || arch == "qwen4exp" || arch == "gemma4" ||
                (arch == "muse-glimmer" && native) || arch.StartsWith("lfm", StringComparison.Ordinal);
            Caps.Thinking = arch == "qwen3" || arch == "qwen35" || arch == "qwen35moe" || arch == "qwen4exp" || native && Field(line, "native_text_chat") != "smollm";
            if (Field(line, "tok") != "1") throw new InvalidDataException("This GGUF has no embedded tokenizer.");
            if (!int.TryParse(Field(line, "ctx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out context) || context <= 0)
                throw new InvalidDataException("Invalid context size.");
            Caps.Context = context;
            if (!int.TryParse(Field(line, "eos"), NumberStyles.Integer, CultureInfo.InvariantCulture, out eos))
                throw new InvalidDataException("Invalid EOS token ID.");
            if (!native && arch != "gemma4" && arch != "phi3") {
                chatStart = Encode("<|im_start|>", true);
                chatEnd = Encode("<|im_end|>", true);
                // SmolLM2 Instruct uses Llama layers with the SmolLM ChatML vocabulary.
                // Do not apply this template to arbitrary Llama GGUFs or trust the filename.
                smol = arch == "llama" && Field(line, "vocab") == "49152" && eos == 2
                    && chatStart == "1" && chatEnd == "2" && Encode("<|endoftext|>", true) == "0";
                rawOnly = (!smol && !ChatML(arch)) || !int.TryParse(chatStart, out _) ||
                    !int.TryParse(chatEnd, out _) || chatStart == chatEnd;
                if (rawOnly && !allowRaw) throw new NotSupportedException("No verified chat template for " + arch +
                    ". Select Raw prompt in Chat options or connect to an Arcane server.");
            }
            if (!int.TryParse(Ask("V", "@@VOCAB"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int size) ||
                !int.TryParse(Field(line, "vocab"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int expectedVocab) ||
                size < 1 || size > 2000000 || size != expectedVocab)
                throw new InvalidDataException("Unexpected vocabulary size.");
            // One vocabulary read allows output to stream without interleaving D with G.
            pieces = new byte[size][];
            for (int i = 0; i < size; i++) pieces[i] = Bytes(Read());
        }

        internal static bool ChatML(string family) => new[] {"qwen2","qwen3","qwen3moe","qwen35","qwen35moe","qwen4exp"}.Contains(family);

        string Special(string text)
        {
            var id = Encode(text, true);
            if (int.TryParse(id, out _)) return id;
            // Some E4B files mark <turn|> as EOS. E then splits the literal
            // <eos> into ordinary pieces, but V still contains its exact token.
            if (arch == "gemma4" && text == "<eos>") {
                int index = GemmaEndToken(pieces);
                if (index >= 0) return index.ToString(CultureInfo.InvariantCulture);
            }
            throw new NotSupportedException("Missing template token " + text);
        }

        internal static int GemmaEndToken(byte[][] vocabulary)
        {
            var marker = Encoding.UTF8.GetBytes("<eos>");
            return Array.FindIndex(vocabulary, piece => piece.SequenceEqual(marker));
        }

        string Encode(string s, bool special) => Ask((special ? "E " : "E0 ") + Hex(s), "@@IDS");

        internal string Format(IList<Turn> history, out string stops, Generation options = null)
        {
            var opt = options ?? new Generation();
            startsThinking = false;
            if (opt.Raw) {
                if (history.Count == 0) throw new ArgumentException("Enter a prompt before sending.");
                var prompt = history.Last().Text;
                stops = eos >= 0 ? eos.ToString() : "";
                if (opt.Input == "Raw prompt") {
                    string encoded = Encode(prompt,true);
                    if (string.IsNullOrWhiteSpace(encoded)) throw new ArgumentException("Prompt produced no tokens.");
                    return encoded;
                }
                var ids = prompt.Split(new[] {',',' ','\t','\n','\r'},StringSplitOptions.RemoveEmptyEntries);
                if (ids.Length == 0 || ids.Any(x => !int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture,
                    out int id) || id < 0 || id >= pieces.Length))
                    throw new ArgumentException("Use token IDs from 0 through " + (pieces.Length-1) + ".");
                return string.Join(" ",ids);
            }
            if (rawOnly) throw new ArgumentException("This model needs Raw prompt or Token IDs mode.");
            var turns = new List<Turn>();
            if (opt.SystemPrompt.Length > 0) turns.Add(new Turn("system", opt.SystemPrompt));
            // Incomplete reasoning-only turns must not become empty assistant prompts.
            for (int i = 0; i < history.Count; i++) {
                if (history[i].Role == "user" && i + 1 < history.Count && history[i+1].Role == "assistant"
                    && string.IsNullOrWhiteSpace(history[i+1].Text)) { i++; continue; }
                turns.Add(history[i]);
            }
            if (!Caps.Images && turns.Any(t => t.Files.Count > 0))
                throw new ArgumentException("This conversation has images. Load the matching vision model or start a new chat.");
            if (native) {
                var markers = new List<KeyValuePair<string,Attachment>>();
                string FormatTurn(Turn t) {
                    var content = new StringBuilder();
                    foreach (var file in t.Files) {
                        string marker = "ARCANE" + Guid.NewGuid().ToString("N") + "IMAGE";
                        markers.Add(new KeyValuePair<string,Attachment>(marker,file));
                        content.Append(marker).Append('\n');
                    }
                    return t.Role + ":" + Hex(content.Append(t.Text).ToString());
                }
                // Muse has no disabled reasoning mode. TC 0 selects the template's
                // highest effort, so use its lowest setting for ordinary local chats.
                string effort;
                if (arch == "muse-glimmer") {
                    if (opt.Thinking != "On") effort = "low ";
                    else if (opt.ReasoningEffort == "low" || opt.ReasoningEffort == "medium" ||
                             opt.ReasoningEffort == "high" || opt.ReasoningEffort == "xhigh")
                        effort = opt.ReasoningEffort + " ";
                    else if (opt.ReasoningEffort == "minimal") effort = "low ";
                    else if (opt.ReasoningEffort == "max" || opt.ReasoningEffort == "ultra") effort = "xhigh ";
                    else effort = "high ";
                } else effort = opt.Thinking == "On" ? "1 " : "0 ";
                var result = Ask("TC " + effort +
                    string.Join(" ", turns.Select(FormatTurn)), "@@CHAT");
                int split = result.IndexOf(' ');
                if (split < 1) throw new InvalidDataException("Invalid native chat template.");
                stops = result.Substring(0, split).Replace(',', ' ');
                if (stops == "-") stops = "";
                string ids = result.Substring(split + 1);
                if (Caps.Thinking && arch != "muse-glimmer") {
                    var opening = Encode("<think>", true);
                    startsThinking = opening.Length > 0 && ids.EndsWith(" " + opening, StringComparison.Ordinal);
                    if (startsThinking && (opt.Thinking == "Off" || opt.Structured)) {
                        var close = Encode("</think>", true);
                        var nl = Encode("\n", false);
                        if (close.Length > 0) ids += " " + close;
                        if (nl.Length > 0) ids += " " + nl;
                        startsThinking = false;
                    }
                }
                return SpliceImages(ids,markers);
            }
            if (arch == "phi3" || arch == "gemma4") {
                var tokens = new List<string>();
                bool gemma = arch == "gemma4";
                if (gemma) tokens.Add(Special("<bos>"));
                string system = "";
                foreach (var t in turns) {
                    if (gemma && t.Role == "system") { system = t.Text + "\n\n"; continue; }
                    if (gemma) {
                        tokens.Add(Special("<|turn>"));
                        tokens.Add(Encode((t.Role == "assistant" ? "model" : "user") + "\n" + system, false));
                        system = "";
                    } else tokens.Add(Special("<|" + t.Role + "|>"));
                    tokens.AddRange(t.Files.Select(Picture));
                    tokens.Add(Encode(t.Text,false));
                    tokens.Add(Special(gemma ? "<turn|>" : "<|end|>"));
                    if (gemma) tokens.Add(Encode("\n",false));
                }
                tokens.Add(Special(gemma ? "<|turn>" : "<|assistant|>"));
                if (gemma) tokens.Add(Encode("model\n",false));
                stops = Special(gemma ? "<turn|>" : "<|end|>") + " " + Special(gemma ? "<eos>" : "<|endoftext|>");
                return string.Join(" ", tokens.Where(x=>x.Length>0));
            }
            // Never parse user text as controls.
            var user = Encode("user\n", false);
            var assistant = Encode("assistant\n", false);
            var newline = Encode("\n", false);
            var fields = new List<string>();
            bool q4 = arch == "qwen4exp";
            if (q4) {
                string q4Effort = opt.Thinking != "On" ? "off"
                    : (opt.ReasoningEffort == "low" || opt.ReasoningEffort == "minimal") ? "low"
                    : (opt.ReasoningEffort == "xhigh" || opt.ReasoningEffort == "max" || opt.ReasoningEffort == "ultra") ? "xhigh"
                    : "high";
                fields.Add(chatStart);
                fields.Add(Encode("system\nReasoning effort is set to " + q4Effort + ".", false));
                fields.Add(chatEnd);
                fields.Add(newline);
            }
            if (smol && opt.SystemPrompt.Length == 0) {
                fields.Add(chatStart);
                fields.Add(Encode("system\nYou are a helpful AI assistant named SmolLM, trained by Hugging Face", false));
                fields.Add(chatEnd);
                fields.Add(newline);
            }
            foreach (var turn in turns) {
                fields.Add(chatStart);
                fields.Add(turn.Role == "system" ? Encode("system\n", false) : turn.Role == "user" ? user : assistant);
                if (q4 && turn.Role == "assistant") fields.Add(Encode("<think></think>", true));
                fields.AddRange(turn.Files.Select(Picture));
                fields.Add(Encode(turn.Text, false));
                fields.Add(chatEnd);
                fields.Add(newline);
            }
            fields.Add(chatStart);
            fields.Add(assistant);
            if (q4) {
                startsThinking = opt.Thinking == "On";
                fields.Add(Encode(startsThinking ? "<think>" : "<think></think>",true));
            } else if (arch == "qwen35" || arch == "qwen35moe" || (arch == "qwen3" && (opt.Structured || opt.Thinking != "Auto"))) {
                startsThinking = !opt.Structured && opt.Thinking == "On";
                fields.Add(Encode(startsThinking ? "<think>\n" : "<think>\n\n</think>\n\n", true));
            }
            stops = chatEnd;
            if (q4 || arch == "qwen35" || arch == "qwen35moe") stops += " " + Special("<|endoftext|>");
            return string.Join(" ", fields.Where(s => s.Length > 0));
        }

        // V exposes each channel delimiter as a single token. Keep hidden channels
        // out of both streamed text and history, even if generation ends mid-header.
        internal static Action<string> ChatOutput(string family, Action<string> append)
        {
            if (family == "gemma4") {
                bool hidden = false;
                return piece => {
                    if (piece == "<|channel>") hidden = true;
                    else if (piece == "<channel|>") hidden = false;
                    else if (!hidden) append(piece);
                };
            }
            if (family != "muse-glimmer") return append;
            // ATEM starts after "assistant". Only the user and commentary
            // recipients are public, as in GGUFTokenizer::muse_reply_text.
            var header = new StringBuilder();
            bool readingHeader = true, visible = false;
            return piece => {
                if (piece == "<|eom|>" || piece == "<|start|>" || piece == "<|eot|>") {
                    header.Clear();
                    readingHeader = true;
                    visible = false;
                } else if (readingHeader && piece == "<|message|>") {
                    string name = header.ToString();
                    if (name.StartsWith("assistant", StringComparison.Ordinal)) name = name.Substring(9);
                    visible = name == "" || name == " to=user" || name == " to=commentary";
                    readingHeader = false;
                } else if (readingHeader) {
                    if (header.Length < 64) header.Append(piece);
                } else if (visible) append(piece);
            };
        }

        internal int Generate(IList<Turn> history, int limit, Action<string> append, Generation options = null,
            Action openThought = null, Action beforePrefill = null, ChatContext compact = null)
        {
            LimitReason = null;
            Restored = null;
            PromptMs = DecodeRate = null;
            var opt = options ?? new Generation();
            opt.Validate(Caps);
            Ask("R", "@@OK");
            // R clears sequence state, but the worker retains both controls.
            if (sampled || opt.Sampling) {
                Ask(opt.Sampling ? opt.SamplingCommand : "S reset", "@@OK");
                sampled = opt.Sampling;
            }
            if (constrained || opt.Structured) {
                Ask(!opt.Structured ? "J reset" : opt.Format == "JSON object" ? "J json_object"
                    : "J schema_hex " + Hex(Json.Write(opt.Schema)), "@@OK");
                constrained = opt.Structured;
            }
            string ids=null, stops=null;
            int count=0;
            int Measure(IList<Turn> view) {
                ids=Format(view,out stops,opt);
                var parts=ids.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length==0) throw new ArgumentException("Prompt produced no tokens.");
                ids=string.Join(" ",parts);
                count=parts.Length;
                return count;
            }
            if (compact==null) Measure(history);
            // Image registration changes worker state. Format those turns only once.
            else if (history.Any(t=>t.Files.Count!=0)) Measure(compact.Prepare(history,limit,opt,imageTokens:PictureTokens));
            else compact.Prepare(history,limit,opt,Measure);
            Caps.PromptTokens = count;
            int room = context - count;
            if (room < 1) throw new ContextFullException();
            if (startsThinking) openThought?.Invoke();
            beforePrefill?.Invoke();
            var fed = Ask("F " + ids, "@@FED");
            PromptMs = PromptTime(fed);
            Restored = RestoredCount(fed,count);
            if (int.Parse(fed.Split(' ')[0]) != count) throw new InvalidDataException("Incomplete prompt.");
            int budget = Math.Min(room, limit);
            input.WriteLine(((g2 ? "G2 " : "G ") + budget + " " + stops).TrimEnd());
            if (!opt.Raw && !opt.Structured) append = ChatOutput(arch, append);
            var decoder = Encoding.UTF8.GetDecoder();
            var tokenCount = 0;
            bool stopped=false;
            char[] chars = new char[128];
            while (true) {
                string line = Read();
                if (line.StartsWith("@@DONE ")) {
                    int tail = decoder.GetChars(Array.Empty<byte>(), 0, 0, chars, 0, true);
                    if (tail > 0) append(new string(chars, 0, tail));
                    DecodeRate=DecodeSpeed(line,tokenCount,stopped);
                    if (Field(line, "reason") == "context" || (room <= limit && tokenCount == budget))
                        LimitReason = "Context full";
                    else if (tokenCount == limit) LimitReason = "Reply limit reached";
                    break;
                }
                if (line.StartsWith("@@EOS ")) { stopped=true; continue; }
                if (!line.StartsWith("@@TOK ")) throw new InvalidDataException("Unexpected generation response.");
                int id = int.Parse(line.Substring(6));
                if (id == eos) continue;
                if (id < 0 || id >= pieces.Length) throw new InvalidDataException("Token outside model vocabulary.");
                var bytes = pieces[id];
                tokenCount++;
                int needed = Math.Max(bytes.Length + 2, decoder.GetCharCount(bytes, 0, bytes.Length, false));
                if (chars.Length < needed) chars = new char[needed];
                int n = decoder.GetChars(bytes, 0, bytes.Length, chars, 0, false);
                if (n > 0) append(new string(chars, 0, n));
            }
            return tokenCount;
        }

        internal void Abort()
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try {
                if (Alive) {
                    try { input?.WriteLine("Q"); }
                    catch (IOException) { }
                    catch (InvalidOperationException) { }
                    if (!child.WaitForExit(2500)) {
                        Abort();
                        try { child.WaitForExit(3000); }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                }
            } finally { child.Dispose(); }
        }
    }

    internal sealed class ContextFullException : ArgumentException
    {
        internal ContextFullException() : base("The request is too large for this context. Shorten the message or project, or increase context in Engine settings.") { }
    }
}
