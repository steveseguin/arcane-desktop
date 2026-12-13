using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal sealed class Turn
    {
        internal readonly string Role;
        internal string Text;
        internal Turn(string role, string text) { Role = role; Text = text; }
    }

    // One caller owns the pipe for the entire load or reply. Only Abort can interrupt a read.
    internal sealed class Worker : IDisposable
    {
        readonly Process child;
        readonly StreamReader output;
        readonly StreamWriter input;
        readonly Queue<string> log = new Queue<string>();
        byte[][] pieces;
        bool native, g2, smol;
        string chatStart, chatEnd;
        string arch;
        int context, eos;
        internal string Device { get; private set; }
        internal string Architecture => arch;
        internal string LimitReason { get; private set; }
        internal int ProcessId => child.Id;
        internal bool Alive { get { try { return !child.HasExited; } catch { return false; } } }

        internal Worker(string exe, string model, int card, int ctx)
        {
            if (!File.Exists(exe)) throw new FileNotFoundException("Select arcane.exe in Engine settings.");
            if (!File.Exists(model)) throw new FileNotFoundException("Choose a local GGUF file.");
            var info = new ProcessStartInfo {
                FileName = Path.GetFullPath(exe), WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(exe)),
                Arguments = "--model \"" + Path.GetFullPath(model) + "\" --card " + card +
                    " --ctx " + ctx + " --kv f16 --temp 0 --serve",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            child = new Process { StartInfo = info };
            child.ErrorDataReceived += (_, e) => {
                if (string.IsNullOrEmpty(e.Data)) return;
                var match = Regex.Match(e.Data, @"\bname=(.+?) arch=([^ ]+)");
                if (match.Success) Device = match.Groups[1].Value + " · " + match.Groups[2].Value;
                lock (log) {
                    if (log.Count == 6) log.Dequeue();
                    log.Enqueue(e.Data);
                }
            };
            Device = "Intel GPU " + card;
            try {
                child.Start();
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
                if (!Alive && child.ExitCode == unchecked((int)0xc0000135))
                    last = "An engine DLL is missing. Reinstall Arcane or build with -StageRuntime.";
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
            if ((hex.Length & 1) != 0) throw new InvalidDataException("Invalid tokenizer data.");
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
                if (line.StartsWith("@@CAP ")) g2 = Field(line, "g2") == "1";
            } while (!line.StartsWith("@@READY "));
            arch = Field(line, "arch");
            native = !string.IsNullOrEmpty(Field(line, "native_text_chat"));
            if (Field(line, "tok") != "1") throw new InvalidDataException("This GGUF has no embedded tokenizer.");
            context = int.Parse(Field(line, "ctx"));
            eos = int.Parse(Field(line, "eos"));
            if (!native) {
                chatStart = Encode("<|im_start|>", true);
                chatEnd = Encode("<|im_end|>", true);
                // SmolLM2 Instruct uses Llama layers with the SmolLM ChatML vocabulary.
                // Do not apply this template to arbitrary Llama GGUFs or trust the filename.
                smol = arch == "llama" && Field(line, "vocab") == "49152" && eos == 2
                    && chatStart == "1" && chatEnd == "2" && Encode("<|endoftext|>", true) == "0";
                if (!smol && arch != "qwen2" && arch != "qwen3")
                    throw new NotSupportedException("No verified chat template for " + arch + ". Try SmolLM2 Instruct, Qwen2.5 or Qwen3.");
                if (!int.TryParse(chatStart, out _) || !int.TryParse(chatEnd, out _) || chatStart == chatEnd)
                    throw new InvalidDataException("This model does not provide ChatML control tokens.");
            }
            int size = int.Parse(Ask("V", "@@VOCAB"));
            if (size < 1 || size > 2000000 || size != int.Parse(Field(line, "vocab")))
                throw new InvalidDataException("Unexpected vocabulary size.");
            // One vocabulary read allows output to stream without interleaving D with G.
            pieces = new byte[size][];
            for (int i = 0; i < size; i++) pieces[i] = Bytes(Read());
        }

        string Encode(string s, bool special) => Ask((special ? "E " : "E0 ") + Hex(s), "@@IDS");

        internal string Format(IList<Turn> history, out string stops)
        {
            if (native) {
                var result = Ask("TC 0 " + string.Join(" ", history.Select(t => t.Role + ":" + Hex(t.Text))), "@@CHAT");
                int split = result.IndexOf(' ');
                if (split < 1) throw new InvalidDataException("Invalid native chat template.");
                stops = result.Substring(0, split).Replace(',', ' ');
                if (stops == "-") stops = "";
                return result.Substring(split + 1);
            }
            // Never parse user text as controls.
            var user = Encode("user\n", false);
            var assistant = Encode("assistant\n", false);
            var newline = Encode("\n", false);
            var fields = new List<string>();
            if (smol) {
                fields.Add(chatStart);
                fields.Add(Encode("system\nYou are a helpful AI assistant named SmolLM, trained by Hugging Face", false));
                fields.Add(chatEnd);
                fields.Add(newline);
            }
            foreach (var turn in history) {
                fields.Add(chatStart);
                fields.Add(turn.Role == "user" ? user : assistant);
                fields.Add(Encode(turn.Text, false));
                fields.Add(chatEnd);
                fields.Add(newline);
            }
            fields.Add(chatStart);
            fields.Add(assistant);
            stops = chatEnd;
            return string.Join(" ", fields.Where(s => s.Length > 0));
        }

        internal int Generate(IList<Turn> history, int limit, Action<string> append)
        {
            LimitReason = null;
            Ask("R", "@@OK");
            string ids = Format(history, out var stops);
            int count = ids.Split(' ').Length;
            int room = context - count;
            if (room < 1) throw new ArgumentException("Context is full. Start a new chat or increase context in Engine settings.");
            var fed = Ask("F " + ids, "@@FED");
            if (int.Parse(fed.Split(' ')[0]) != count) throw new InvalidDataException("Incomplete prompt.");
            int budget = Math.Min(room, limit);
            input.WriteLine(((g2 ? "G2 " : "G ") + budget + " " + stops).TrimEnd());
            var decoder = Encoding.UTF8.GetDecoder();
            var tokenCount = 0;
            char[] chars = new char[128];
            while (true) {
                string line = Read();
                if (line.StartsWith("@@DONE ")) {
                    if (Field(line, "reason") == "context" || (room <= limit && tokenCount == budget))
                        LimitReason = "Context full";
                    else if (tokenCount == limit) LimitReason = "Reply limit reached";
                    break;
                }
                if (line.StartsWith("@@EOS ")) continue;
                if (!line.StartsWith("@@TOK ")) throw new InvalidDataException("Unexpected generation response.");
                int id = int.Parse(line.Substring(6));
                if (id == eos) continue;
                if (id < 0 || id >= pieces.Length) throw new InvalidDataException("Token outside model vocabulary.");
                var bytes = pieces[id];
                tokenCount++;
                if (chars.Length < bytes.Length + 2) chars = new char[bytes.Length + 2];
                int n = decoder.GetChars(bytes, 0, bytes.Length, chars, 0, false);
                if (n > 0) append(new string(chars, 0, n));
            }
            return tokenCount;
        }

        internal void Abort()
        {
            try { if (!child.HasExited) child.Kill(); } catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public void Dispose()
        {
            try {
                if (Alive) {
                    try { input.WriteLine("Q"); } catch (IOException) { }
                    if (!child.WaitForExit(2500)) Abort();
                }
            } finally { child.Dispose(); }
        }
    }
}
