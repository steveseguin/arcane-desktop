using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Read only the GGUF metadata and tensor directory. Unknown formats remain available
    // to a newer or portable engine. Bound all lengths before reading or skipping values.
    internal sealed class Gguf
    {
        readonly MemoryMappedViewAccessor data;
        long pos;
        readonly long end;
        string arch, tokenizer;
        bool q5Embedding;
        uint gemmaWidth, gemmaPerLayer;
        static readonly int[] Width = {1,1,2,2,4,4,4,1,0,0,8,8,8};

        Gguf(MemoryMappedViewAccessor data)
        {
            this.data = data;
            end = data.Capacity;
            if (UInt() != 0x46554747) throw new InvalidDataException("Missing GGUF header");
            uint version = UInt();
            if (version != 2 && version != 3) throw new NotSupportedException();
            int tensors = Count(100000);
            int metadata = Count(65536);
            for (int i = 0; i < metadata; i++) {
                string name = Text();
                uint type = UInt();
                if (type == 8 && name == "general.architecture") arch = Text();
                else if (type == 8 && name == "tokenizer.ggml.pre") tokenizer = Text();
                else if (type == 4 && name == "gemma4.embedding_length") gemmaWidth = UInt();
                else if (type == 4 && name == "gemma4.embedding_length_per_layer_input") gemmaPerLayer = UInt();
                else if (type == 9) {
                    uint element = UInt();
                    Skip(element, Count(2000000));
                } else Skip(type, 1);
            }
            for (int i = 0; i < tensors; i++) {
                string name = Text();
                uint dims = UInt();
                if (dims > 4) throw new NotSupportedException();
                Take(8 * dims);
                uint type = UInt();
                Take(8);
                if (name == "token_embd.weight") q5Embedding = type == 6;
            }
            if (tensors == 0 || string.IsNullOrEmpty(arch)) throw new InvalidDataException("Missing model weights or architecture");
        }

        long Take(long length)
        {
            if (length < 0 || length > end - pos) throw new NotSupportedException();
            long start = pos;
            pos += length;
            return start;
        }
        uint UInt() => data.ReadUInt32(Take(4));
        int Count(int max)
        {
            ulong n = data.ReadUInt64(Take(8));
            if (n > (ulong)max) throw new NotSupportedException();
            return (int)n;
        }
        string Text()
        {
            int n = Count(1024);
            var bytes = new byte[n];
            data.ReadArray(Take(n), bytes, 0, n);
            return Encoding.UTF8.GetString(bytes);
        }
        void Skip(uint type, int count)
        {
            if (type == 8) {
                for (int i = 0; i < count; i++) Take(Count(64 * 1024 * 1024));
            } else {
                if (type >= Width.Length || Width[type] == 0) throw new NotSupportedException();
                Take((long)Width[type] * count);
            }
        }

        internal static string Inspect(string path, EngineProfile target, out bool warning) =>
            Inspect(path, target, out warning, out _);

        internal static string Inspect(string path, EngineProfile target, out bool warning, out bool autoProjector)
        {
            autoProjector = false;
            string edition = target.Edition;
            warning = true;
            try {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    if (file.Length < 24) return "Incomplete GGUF file";
                    using (var map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read,
                        HandleInheritability.None, true))
                    using (var view = map.CreateViewAccessor(0, Math.Min(file.Length, 64L * 1024 * 1024), MemoryMappedFileAccess.Read)) {
                        var model = new Gguf(view);
                        string family = model.arch;
                        if (family == "clip" || family == "nomic-bert" || family == "bert")
                            return family + " is not a standalone chat model";
                        if ((edition=="xe-lpg" || edition==Preferences.LegacyLpg) && family != "llama" && family != "qwen2" &&
                            family != "qwen3" && family != "phi3" && family != "minicpm5" &&
                            !(edition=="xe-lpg" && (family=="gemma4" || family=="lfm2" ||
                                (family=="muse-glimmer" && target.Muse))))
                            return family + " is unsupported by this Xe-LPG engine";
                        if (model.q5Embedding && edition!="xe-lpg")
                            return "Q5_0 token embeddings can fail on Arcane 0.1.0. Try Q8_0.";
                        if (family == "llama" && model.tokenizer == "smollm") family = "SmolLM";
                        else if (!Worker.ChatML(family) && family != "gemma4" && family != "phi3" && family != "minicpm5" &&
                            family != "lfm2" && family != "lfm2moe" && family != "lfm3" &&
                            !(family=="muse-glimmer" && target.Muse))
                            return family + " needs native chat support from the engine";
                        // Gemma4UV requires the unified 3840-wide model without per-layer embeddings.
                        autoProjector = family != "gemma4" || edition != "xe-lpg" ||
                            (model.gemmaWidth == 3840 && model.gemmaPerLayer == 0);
                        warning = false;
                        return family;
                    }
                }
            } catch (InvalidDataException e) { return e.Message; }
            catch (IOException) { return "Cannot read this file"; }
            catch (UnauthorizedAccessException) { return "No read access"; }
            catch (NotSupportedException) { return "Unrecognized or unusually large GGUF header"; }
            catch (ArgumentException) { return "Invalid GGUF directory"; }
        }

        internal static string ProjectorFor(string path, EngineProfile target, string family)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (family == "muse-glimmer" && !target.MuseVision) return "";
            if (!target.AllowsProjector(family) ||
                (family != "muse-glimmer" && family != "gemma4" && family != "qwen35" && family != "qwen35moe"
                && family != "qwen4exp" && family != "lfm2" && family != "lfm2moe" && family != "lfm3")) return "";
            // Match model identity, including size and instruction variant. Projector
            // precision can differ. Never guess based on a generic mmproj filename.
            string Stem(string name) => Regex.Replace(name, @"[-_.](?:BF16|F16|F32|I?Q\d(?:_[A-Z0-9]+)*)$", "",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            string model, dirPath;
            try {
                model = Path.GetFileNameWithoutExtension(path);
                dirPath = Path.GetDirectoryName(path);
            } catch (ArgumentException) { return ""; }
            if (string.IsNullOrEmpty(model) || string.IsNullOrEmpty(dirPath)) return "";
            string stem = Stem(model), candidate = "";
            bool ambiguous = false;
            try {
                var dir = new DirectoryInfo(dirPath);
                if (!dir.Exists) return "";
                int visited = 0;
                foreach (var file in dir.EnumerateFiles("mmproj-*.gguf")) {
                    if (++visited > 100) return "";
                    if ((file.Attributes & (FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0 ||
                        !file.Name.StartsWith("mmproj-", StringComparison.OrdinalIgnoreCase) || file.Length < 24) continue;
                    string name = Path.GetFileNameWithoutExtension(file.Name).Substring(7);
                    if (name.Equals(model, StringComparison.OrdinalIgnoreCase)) return file.FullName;
                    if (!Stem(name).Equals(stem, StringComparison.OrdinalIgnoreCase)) continue;
                    if (candidate.Length > 0) ambiguous = true;
                    candidate = file.FullName;
                }
            } catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
            catch (System.Security.SecurityException) { return ""; }
            catch (ArgumentException) { return ""; }
            return ambiguous ? "" : candidate;
        }

        internal static IEnumerable<string> Roots()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Catalog.Folder;
            if (string.IsNullOrWhiteSpace(home)) yield break;
            string driveRoot = null;
            try { driveRoot = Path.GetPathRoot(home); } catch (ArgumentException) { }
            if (!string.IsNullOrWhiteSpace(driveRoot)) yield return Path.Combine(driveRoot, "models");
            yield return Path.Combine(home, "models");
            yield return Path.Combine(home, "Downloads");
            yield return Path.Combine(home, ".lmstudio", "models");
            yield return Path.Combine(home, ".cache", "huggingface", "hub");
        }

        internal static IEnumerable<string> Find(IEnumerable<string> roots)
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<Tuple<string,int>>();
            if (roots != null) {
                foreach (string root in roots) {
                    if (string.IsNullOrWhiteSpace(root)) continue;
                    string leaf = null;
                    try { leaf = Path.GetFileName(root); } catch (ArgumentException) { continue; }
                    queue.Enqueue(Tuple.Create(root, leaf == "Downloads" ? 0 : 4));
                }
            }
            while (queue.Count > 0 && seen.Count < 400 && files.Count < 100) {
                var entry = queue.Dequeue();
                if (!seen.Add(entry.Item1)) continue;
                try {
                    var dir = new DirectoryInfo(entry.Item1);
                    if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    int visited = 0;
                    foreach (var child in dir.EnumerateFileSystemInfos()) {
                        if (++visited > 3000 || files.Count >= 100) break;
                        if ((child.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) continue;
                        if (child is DirectoryInfo) {
                            if (entry.Item2 > 0 && queue.Count < 400) queue.Enqueue(Tuple.Create(child.FullName, entry.Item2 - 1));
                        } else if (child.Extension.Equals(".gguf", StringComparison.OrdinalIgnoreCase) &&
                            !child.Name.StartsWith("mmproj", StringComparison.OrdinalIgnoreCase) &&
                            !child.Name.StartsWith("ggml-vocab", StringComparison.OrdinalIgnoreCase)) files.Add(child.FullName);
                    }
                } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            return files;
        }
    }
}
