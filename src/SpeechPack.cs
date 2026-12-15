using System;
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
        readonly string name, root, python;
        readonly object gate = new object();
        Process process;
        bool disposed;
        DateTime last;

        internal SpeechPack(string name)
        {
            this.name = name;
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Arcane Desktop", "Speech", name);
            var runtime=name=="tiny" ? Path.Combine(Path.GetDirectoryName(root),"whisper") : root;
            python = Path.Combine(runtime, "env", "Scripts", "python.exe");
        }
        internal bool Ready => File.Exists(python) && File.Exists(Path.Combine(root, "ready"));
        internal bool Loaded => process != null;

        internal static byte[] Resource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var buffer = new MemoryStream()) {
                stream.CopyTo(buffer);
                return buffer.ToArray();
            }
        }

        Process Start(bool install)
        {
            var script = Convert.ToBase64String(Resource(install ? "install.py" : "worker.py"));
            // Keep redirected input binary, including in a UTF-8 console.
            if (Console.InputEncoding.CodePage == 65001 && Console.InputEncoding.GetPreamble().Length != 0)
                Console.InputEncoding = new UTF8Encoding(false);
            var info = new ProcessStartInfo {
                FileName = install ? "py.exe" : python,
                Arguments = (install ? "-3 " : "") + "-I -u -c \"import base64;exec(base64.b64decode('" + script + "'))\" " + name,
                WorkingDirectory = install ? Environment.SystemDirectory : root,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            return Process.Start(info);
        }

        internal async Task Install()
        {
            if (Ready) return;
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
        internal void Run(byte[] input, Action<byte[]> output, CancellationToken token)
        {
            if (!Monitor.TryEnter(gate)) throw new ServiceError(429, "Speech model busy. Try again shortly.","worker_busy");
            try {
                if (disposed) throw new OperationCanceledException();
                if (!Ready) throw new ServiceError(503, "Install the " + name + " pack in Local services.","model_not_found");
                token.ThrowIfCancellationRequested();
                if (process == null || process.HasExited) {
                    Close();
                    process = Start(false);
                    process.BeginErrorReadLine();
                }
                var p = process;
                using (token.Register(() => Kill(p))) {
                    var writer = new BinaryWriter(p.StandardInput.BaseStream, Encoding.UTF8, true);
                    var reader = new BinaryReader(p.StandardOutput.BaseStream, Encoding.UTF8, true);
                    writer.Write(input.Length);
                    writer.Write(input);
                    writer.Flush();
                    while (true) {
                        int size = reader.ReadInt32();
                        if (size == 0) break;
                        if (size < 0 || size > 32 * 1024 * 1024) throw new InvalidDataException();
                        byte[] block = reader.ReadBytes(size);
                        if (block.Length != size) throw new EndOfStreamException();
                        output(block);
                    }
                }
                last = DateTime.UtcNow;
            } catch {
                Close();
                token.ThrowIfCancellationRequested();
                throw;
            } finally { Monitor.Exit(gate); }
        }

        void Close()
        {
            if (process == null) return;
            Kill(process);
            process.Dispose();
            process = null;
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
