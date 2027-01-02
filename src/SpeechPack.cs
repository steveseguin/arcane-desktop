using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class SpeechPack : IDisposable
    {
        readonly string name, root, executable;
        readonly object gate = new object();
        Process process;
        string activeLanguage;
        bool disposed;
        DateTime last;

        internal SpeechPack(string name)
        {
            this.name = name;
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Arcane Desktop", "Speech", name);
            var runtime=(name=="tiny" || name=="whisper-base" || name=="whisper-base.en")
                ? Path.Combine(Path.GetDirectoryName(root),"whisper") : root;
            executable = name=="tinyasr" ? Path.Combine(root,"worker.exe") :
                Path.Combine(runtime, "env", "Scripts", "python.exe");
        }
        internal bool Ready => File.Exists(executable) && File.Exists(Path.Combine(root, "ready")) &&
            (name!="piper-joe" || (ModelFile("en_US-joe-medium.onnx") && ModelFile("en_US-joe-medium.onnx.json"))) &&
            (name!="kokoro" || (ModelFile("kokoro-v1.0.int8.onnx") && ModelFile("voices-v1.0.bin"))) &&
            (!Cohere || (ModelFile("tokens.txt") && ModelFile("encoder.onnx") && ModelFile("decoder.onnx") &&
                ModelFile("encoder.onnx.data") && ModelFile("decoder.onnx.data"))) &&
            (!Streaming || (ModelFile("tokens.txt") && ModelFile("encoder.int8.onnx") && ModelFile("joiner.int8.onnx") &&
                ModelFile(name=="xasr" ? "decoder.onnx" : "decoder.int8.onnx"))) &&
            (name!="tinyasr" || (File.Exists(Path.Combine(root,"models","en-ru-uk.tzf")) &&
                File.Exists(Path.Combine(root,"models","silero_vad.onnx"))));
        internal bool Loaded => process != null;
        internal bool Cohere => name==Speech.Transcribe2 || name==Speech.TranscribeNano;
        internal bool Streaming => name=="xasr" || name=="nemotron" || name=="nemotron35";
        bool ModelFile(string file) => File.Exists(Path.Combine(root,file));

        internal static byte[] Resource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
                if (stream == null) throw new FileNotFoundException("Missing embedded resource: " + name);
                using (var buffer = new MemoryStream()) {
                    stream.CopyTo(buffer);
                    return buffer.ToArray();
                }
            }
        }

        Process Start(bool install,string language=null)
        {
            string args="";
            if (name!="tinyasr") {
                var script = Convert.ToBase64String(Resource(install ? "install.py" : "worker.py"));
                args = (install ? "-3 " : "") + "-I -u -c \"import base64;exec(base64.b64decode('" + script + "'))\" " + name;
                if (Cohere && !install) args+=" "+Speech.Language(language);
            }
            AppConnection.PlainInput();
            var info = new ProcessStartInfo {
                FileName = install ? "py.exe" : executable,
                Arguments = args,
                WorkingDirectory = install ? Environment.SystemDirectory : root,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            var started = Process.Start(info);
            if (started == null) throw new IOException("Could not start speech pack process.");
            return started;
        }

        internal async Task Install()
        {
            if (Ready) return;
            if (name=="tinyasr") throw new InvalidOperationException("Use the separate TinyASR setup guide.");
            using (var p = Start(true)) {
                p.StandardInput.Close();
                var errors = p.StandardError.ReadToEndAsync();
                await p.StandardOutput.ReadToEndAsync();
                await Task.Run(() => p.WaitForExit());
                var detail = (await errors).Trim();
                if (p.ExitCode != 0 || !Ready)
                    throw new IOException("Speech pack setup failed. " + detail.Substring(Math.Max(0, detail.Length - 260)));
            }
        }

        static void Kill(Process p)
        {
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // Only one outstanding command per model. Never reuse a pipe after cancellation
        // or a failed output write, since unread frames belong to the previous caller.
        internal void Run(byte[] input, Action<byte[]> output, CancellationToken token,string language=null) =>
            Run(new[] {input},output,token,language);

        // Hold the same worker and pipe for every frame in a streaming turn.
        internal void Run(IEnumerable<byte[]> frames, Action<byte[]> output, CancellationToken token,string language=null)
        {
            bool invalidAudio=false;
            if (!Monitor.TryEnter(gate)) throw new ServiceError(429, "Speech model busy. Try again shortly.","worker_busy");
            try {
                if (disposed) throw new OperationCanceledException();
                if (!Ready) throw new ServiceError(503, name=="tinyasr" ?
                    "Restore TinyASR or choose Whisper in Speech settings." :
                    "Install the " + name + " pack in Local services.","model_not_found");
                token.ThrowIfCancellationRequested();
                if (Cohere) language=Speech.Language(language);
                if (process == null || process.HasExited || (Cohere && language!=activeLanguage)) {
                    Close();
                    process = Start(false,language);
                    activeLanguage=language;
                    process.BeginErrorReadLine();
                }
                var p = process;
                using (token.Register(() => Kill(p))) {
                    var writer = new BinaryWriter(p.StandardInput.BaseStream, Encoding.UTF8, true);
                    var reader = new BinaryReader(p.StandardOutput.BaseStream, Encoding.UTF8, true);
                    foreach (var input in frames) {
                        token.ThrowIfCancellationRequested();
                        writer.Write(input.Length);
                        writer.Write(input);
                        writer.Flush();
                        while (true) {
                            int size = reader.ReadInt32();
                            if (size == 0) break;
                            if (size < 0 || size > 32 * 1024 * 1024) throw new InvalidDataException();
                            byte[] block = reader.ReadBytes(size);
                            if (block.Length != size) throw new EndOfStreamException();
                            // Finish reading the frame so a bad upload needn't reload the whole model.
                            if (Cohere && block[0]==0) invalidAudio=true;
                            else output(block);
                        }
                    }
                }
                // Cancellation can race a buffered end frame after the last callback.
                token.ThrowIfCancellationRequested();
                last = DateTime.UtcNow;
            } catch {
                Close();
                token.ThrowIfCancellationRequested();
                throw;
            } finally { Monitor.Exit(gate); }
            if (invalidAudio) throw new ServiceError(400,"Choose a readable audio recording up to 30 minutes long.");
        }

        void Close()
        {
            if (process == null) return;
            Kill(process);
            process.Dispose();
            process = null;
            activeLanguage = null;
        }
        internal void Expire(DateTime cutoff)
        {
            if (!Monitor.TryEnter(gate)) return;
            try { if (last < cutoff) Close(); }
            finally { Monitor.Exit(gate); }
        }
        public void Dispose()
        {
            lock (gate) { disposed = true; Close(); }
        }
    }
}
