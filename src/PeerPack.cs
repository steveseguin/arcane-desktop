using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Opt-in, per-user Windows dependencies. The app carries only a list of
    // exact package versions and hashes. No package manager or install scripts.
    internal sealed class PeerPack
    {
        const string Runtime="node-v22.24.0-win-x64";
        const string Digest="4263B6F719B291CEEC663D4416100E745429F3981E76EB97D362409E635E3366";
        readonly string root;
        internal PeerPack(string directory) {
            root=Path.Combine(directory,"Connections","tools-1");
        }
        internal string Node => Path.Combine(root,"node.exe");
        internal string Adapter => Path.Combine(root,@"node_modules\@vdoninja\mcp\scripts\vdo-mcp-p2p.js");
        internal string Cli => Path.Combine(root,@"node_modules\@vdoninja\ninja-p2p\dist\cli.js");
        internal bool Ready => File.Exists(Node) && File.Exists(Adapter) && File.Exists(Cli) &&
            File.Exists(Path.Combine(root,@"node_modules\@roamhq\wrtc-win32-x64\wrtc.node"));

        internal static void Verify(byte[] bytes,string digest,bool runtime) {
            using (HashAlgorithm algorithm=runtime ? (HashAlgorithm)SHA256.Create() : SHA512.Create()) {
                var hash=algorithm.ComputeHash(bytes);
                if ((runtime ? BitConverter.ToString(hash).Replace("-","") : Convert.ToBase64String(hash))!=digest)
                    throw new InvalidDataException("The connection download failed its integrity check.");
            }
        }

        internal async Task Install(IProgress<string> progress,CancellationToken token) {
            if (Ready) return;
            var tar=Path.Combine(Environment.SystemDirectory,"tar.exe");
            if (!File.Exists(tar)) throw new FileNotFoundException("Windows archive support is missing.");
            string staging=root+"-"+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try {
                using (var http=new HttpClient {MaxResponseContentBufferSize=64*1024*1024}) {
                    async Task Get(string url,string hash,string target,bool node=false) {
                        token.ThrowIfCancellationRequested();
                        byte[] data;
                        using (var response=await http.GetAsync(url,token)) {
                            response.EnsureSuccessStatusCode();
                            data=await response.Content.ReadAsByteArrayAsync();
                        }
                        Verify(data,hash,node);
                        var archive=Path.Combine(staging,node ? "runtime.zip":"package.tgz");
                        File.WriteAllBytes(archive,data);
                        Directory.CreateDirectory(target);
                        var start=new ProcessStartInfo {
                            FileName=tar,WorkingDirectory=staging,UseShellExecute=false,CreateNoWindow=true,
                            Arguments="-xf "+AppConnection.Quote(archive)+" -C "+AppConnection.Quote(target)+
                                " --strip-components=1"+(node ? " "+Runtime+"/node.exe "+Runtime+"/LICENSE":"")
                        };
                        using (var extract=Process.Start(start)) {
                            if (!extract.WaitForExit(30000)) {
                                extract.Kill();
                                extract.WaitForExit();
                                throw new IOException("Unpack timed out.");
                            }
                            if (extract.ExitCode!=0) throw new IOException("Could not unpack the connection tools.");
                        }
                        File.Delete(archive);
                    }
                    progress.Report("Downloading Node.js…");
                    await Get("https://nodejs.org/dist/v22.24.0/"+Runtime+".zip",Digest,staging,true);
                    var packages=Encoding.UTF8.GetString(SpeechPack.Resource("connection-pack.txt"))
                        .Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                    int index=0;
                    foreach (var line in packages) {
                        progress.Report("Installing connection tools… "+(++index)+" of "+packages.Length);
                        var fields=line.Split(' ');
                        string name=fields[0], shortName=name.Substring(name.LastIndexOf('/')+1);
                        await Get("https://registry.npmjs.org/"+name+"/-/"+shortName+"-"+fields[1]+".tgz",
                            fields[2],Path.Combine(staging,"node_modules",name));
                    }
                }
                token.ThrowIfCancellationRequested();
                if (!Ready) Directory.Move(staging,root);
                if (!Ready) throw new IOException("Incomplete connection tools.");
            } finally {
                if (Directory.Exists(staging)) Directory.Delete(staging,true);
            }
        }
    }
}
