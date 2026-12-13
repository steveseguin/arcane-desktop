using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class Catalog
    {
        internal static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arcane Desktop", "Models");

        internal readonly string Name, FileName, Hash, Source;
        internal readonly long Size;
        internal Catalog(string name, string file, string source, long size, string hash)
        {
            Name = name;
            FileName = file;
            Source = source;
            Size = size;
            Hash = hash;
        }

        internal static readonly Catalog[] Choices = {
            new Catalog("Qwen2.5 0.5B Instruct · Q8_0", "qwen2.5-0.5b-instruct-q8_0.gguf",
                "Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/9217f5db79a29953eb74d5343926648285ec7e67",
                675710816, "ca59ca7f13d0e15a8cfa77bd17e65d24f6844b554a7b6c12e07a5f89ff76844e"),
            new Catalog("SmolLM2 135M Instruct · Q8_0", "SmolLM2-135M-Instruct-Q8_0.gguf",
                "bartowski/SmolLM2-135M-Instruct-GGUF/resolve/09816acd5d99df7be770d85ea30822623dab342c",
                144811360, "5a1395716f7913741cc51d98581b9b1228d80987a9f7d3664106742eb06bba83"),
            new Catalog("SmolLM2 360M Instruct · Q4_K_M", "SmolLM2-360M-Instruct-Q4_K_M.gguf",
                "bartowski/SmolLM2-360M-Instruct-GGUF/resolve/7be6f65f1db715fe5dc5a4634c0d459b4eed42ec",
                270590880, "2fa3f013dcdd7b99f9b237717fa0b12d75bbb89984cc1274be1471a465bac9c2"),
            new Catalog("Qwen3 0.6B · Q4_K_M", "Qwen3-0.6B-Q4_K_M.gguf",
                "unsloth/Qwen3-0.6B-GGUF/resolve/50968a4468ef4233ed78cd7c3de230dd1d61a56b",
                396705472, "ac2d97712095a558e31573f62f466a3f9d93990898b0ec79d7c974c1780d524a")
        };

        internal async Task<string> Fetch(string directory, IProgress<int> progress, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Directory.CreateDirectory(directory);
            if (new DriveInfo(Path.GetPathRoot(directory)).AvailableFreeSpace < Size)
                throw new IOException("Not enough space for this model.");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var client = new HttpClient()) {
                timeout.CancelAfter(TimeSpan.FromMinutes(30));
                var url = "https://huggingface.co/" + Source + "/" + FileName;
                using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)) {
                    response.EnsureSuccessStatusCode();
                    if (response.RequestMessage.RequestUri.Scheme != "https")
                        throw new IOException("The model host redirected to an insecure connection.");
                    using (var stream = await response.Content.ReadAsStreamAsync())
                    using (timeout.Token.Register(stream.Dispose))
                        return await Store(stream, directory, progress, timeout.Token);
                }
            }
        }

        internal async Task<string> Store(Stream source, string directory, IProgress<int> progress, CancellationToken token)
        {
            var path = Path.Combine(directory, FileName);
            var temp = Path.Combine(directory, Guid.NewGuid() + ".part");
            try {
                long total = 0;
                int last = -1;
                using (var sha = SHA256.Create())
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true)) {
                    var buffer = new byte[131072];
                    int n;
                    while ((n = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0) {
                        total += n;
                        if (total > Size) throw new InvalidDataException("Download larger than expected.");
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        await output.WriteAsync(buffer, 0, n, token).ConfigureAwait(false);
                        int percent = (int)(100 * total / Size);
                        if (percent != last) progress?.Report(last = percent);
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    if (total != Size || !Hash.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Model verification failed. The download was discarded.");
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp, path); // Same directory. Never replace an existing model.
                return path;
            } finally { File.Delete(temp); }
        }
    }
}
