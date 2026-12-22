using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // File references are always "one folder\one file". Keep the user's originals
    // in Documents. No database, absolute paths in history or in-place overwrites.
    internal sealed partial class Creations
    {
        internal readonly string Root;
        internal Creations(string root) { Root = root; }
        internal const string Removed = "Removed creations";
        static readonly string[] Extensions = {".html",".txt",".md",".scad",".obj",".png",".jpg",".jpeg",".webp",".wav",".mp3",".mp4",".webm"};
        static readonly Regex Reserved = new Regex(@"^(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static bool Safe(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 120 &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name == name.TrimEnd(' ','.') &&
            !Reserved.IsMatch(name);

        internal static string Title(string title)
        {
            var words = Regex.Replace(title,@"[^\p{L}\p{Nd} -]+"," ");
            words = Regex.Replace(words,@"\s+"," ").Trim();
            if (words.Length > 40) {
                int cut = words.LastIndexOf(' ',40);
                words = words.Substring(0,cut > 15 ? cut : 40).TrimEnd();
            }
            return Safe(words) && !words.Equals(Removed,StringComparison.OrdinalIgnoreCase) ? words : "My creation";
        }

        static void Check(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Choose a regular folder or file in Creations. Shortcuts and linked folders are skipped.");
        }

        internal string DirectoryFor(string name = null)
        {
            if (string.IsNullOrEmpty(Root) || !Path.IsPathRooted(Root)) throw new IOException("Windows Documents is unavailable.");
            Directory.CreateDirectory(Root);
            Check(Root);
            if (name == null) return Root;
            if (!Safe(name) || name.Equals(Removed,StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid creation folder.");
            string path = Path.Combine(Root,name);
            Check(path);
            return path;
        }

        static bool Supported(string name,bool includeScripts) => Safe(name) &&
            (Extensions.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase) ||
                (includeScripts && IsScript(Path.GetExtension(name))));

        internal string Resolve(string relative)
        {
            var parts = relative.Split('\\');
            if (parts.Length != 2 || !Supported(parts[1],true)) throw new IOException("Invalid creation name.");
            string path = Path.Combine(DirectoryFor(parts[0]),parts[1]);
            Check(path);
            return path;
        }

        static string Number(string name,int i) => i == 1 ? name : name + " (" + i + ")";

        string NewFolder(string title)
        {
            var root = DirectoryFor();
            string temp = Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try {
                for (int i=1; i<=10000; i++) {
                    var name = Number(Title(title),i);
                    var path = Path.Combine(root,name);
                    try { Directory.Move(temp,path); return name; }
                    catch (IOException) when (Directory.Exists(path) || File.Exists(path)) {}
                }
                throw new IOException("Choose a different name.");
            } finally { if (Directory.Exists(temp)) Directory.Delete(temp); }
        }

        internal string Save(string folder,string title,string extension,byte[] bytes) =>
            Write(folder,title,extension,bytes,false);

        // Script export is a separate user action. Imports, MCP and generic saves keep the original allowlist.
        string Write(string folder,string title,string extension,byte[] bytes,bool allowScript)
        {
            if ((!Extensions.Contains(extension) && !(allowScript && IsScript(extension))) ||
                bytes.Length == 0 || bytes.Length > Attachment.MaxBytes)
                throw new IOException("Choose a supported file up to 32 MB.");
            folder = folder ?? NewFolder(title);
            var dir = DirectoryFor(folder);
            string tmp = Path.Combine(dir,Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                try { stream.Write(bytes,0,bytes.Length); }
                catch { stream.Close(); File.Delete(tmp); throw; }
            }
            try {
                for (int i=1; i<=10000; i++) {
                    string file = Number(Title(title),i) + extension;
                    string path = Path.Combine(dir,file);
                    try { File.Move(tmp,path); return Path.Combine(folder,file); }
                    catch (IOException) when (File.Exists(path) || Directory.Exists(path)) {}
                }
                throw new IOException("There are too many copies. Start a new chat.");
            } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        internal byte[] Read(string relative,int limit)
        {
            using (var stream = new FileStream(Resolve(relative),FileMode.Open,FileAccess.Read,FileShare.Read))
            using (var input = new BinaryReader(stream)) {
                if (stream.Length > limit) throw new IOException("This file is too large. Open its folder to work with it.");
                return input.ReadBytes((int)stream.Length);
            }
        }

        internal string Copy(string relative,bool includeScripts=false,string folder=null)
        {
            string ext = Path.GetExtension(relative).ToLowerInvariant();
            if (IsScript(ext) && !includeScripts) throw new IOException("Choose a script in Creations to copy it.");
            string title = Path.GetFileNameWithoutExtension(relative);
            var bytes = Read(relative,Attachment.MaxBytes);
            return Write(folder ?? NewFolder(Title(title) + " copy"),title,ext,bytes,includeScripts);
        }

        internal IEnumerable<string> Recent(bool includeScripts=false)
        {
            if (!Directory.Exists(Root)) return Enumerable.Empty<string>();
            var dirs = new DirectoryInfo(DirectoryFor()).EnumerateDirectories()
                .Where(d => Safe(d.Name) && !d.Name.Equals(Removed,StringComparison.OrdinalIgnoreCase) &&
                    (d.Attributes & FileAttributes.ReparsePoint) == 0);
            return dirs.SelectMany(d => d.EnumerateFiles().Where(f => Supported(f.Name,includeScripts) &&
                    (f.Attributes & FileAttributes.ReparsePoint) == 0))
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(100)
                .Select(f => Path.Combine(f.Directory.Name,f.Name));
        }

        // Even an explicit removal stays reversible from Explorer.
        internal void Retire(string folder)
        {
            var source = DirectoryFor(folder);
            var target = Path.Combine(Root,Removed);
            Directory.CreateDirectory(target);
            Check(target);
            Directory.Move(source,Path.Combine(target,folder + " " + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
        }

        internal static string Preview(string source,string projectId = null) => CreationPreview.Wrap(source,projectId);

        // Keep the original header byte-for-byte so old projects still resume.
        const string Policy = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; media-src data:; base-uri 'none'; form-action 'none'";
        const string FrameHeader = "<!doctype html><meta http-equiv=\"Content-Security-Policy\" content=\"" + Policy + "\">";

        internal static string Original(string page)
        {
            string original = CreationPreview.Original(page);
            if (original != null) return original;
            const string marker = "srcdoc=\"";
            int index = page.IndexOf(marker,StringComparison.Ordinal);
            if (index >= 0) {
                var source = WebUtility.HtmlDecode(page.Substring(index+marker.Length).Split('"')[0]);
                if (source.StartsWith(FrameHeader,StringComparison.Ordinal)) return source.Substring(FrameHeader.Length);
            }
            throw new IOException("Open this page in your browser to work on it.");
        }

        internal string SaveAnswer(string folder,string answer,string ext,string request=null) =>
            SaveAnswer(folder,answer,ext,request,out _);

        internal string SaveAnswer(string folder,string answer,string ext,string request,out bool unchanged,
            bool freshBrowserData=false,string previousPage=null)
        {
            if (ext!=".txt" && ext!=".html" && ext!=".scad") throw new IOException("Choose a document, web page or 3D design.");
            return SaveVersion(folder,answer,ext,request,false,out unchanged,freshBrowserData,previousPage);
        }

        internal string SaveScript(string folder,string answer,string ext,string request) =>
            SaveScript(folder,answer,ext,request,out _);

        internal string SaveScript(string folder,string answer,string ext,string request,out bool unchanged)
        {
            if (!IsScript(ext)) throw new IOException("Choose a supported script language.");
            return SaveVersion(folder,answer,ext.ToLowerInvariant(),request,true,out unchanged);
        }

        string SaveVersion(string folder,string answer,string ext,string request,bool script,out bool unchanged,
            bool freshBrowserData=false,string previousPage=null)
        {
            var source = Source(answer,ext);
            if (string.IsNullOrWhiteSpace(source)) throw new IOException("I couldn't find a complete file in that reply. Try asking for a shorter version.");
            // Compare only the newest sibling of this type. Restoring an older version is a real change.
            string latest = null;
            byte[] previous = null;
            if (folder!=null) {
                var file = new DirectoryInfo(DirectoryFor(folder)).EnumerateFiles()
                    .Where(f=>Safe(f.Name) && f.Extension.Equals(ext,StringComparison.OrdinalIgnoreCase) &&
                        (f.Attributes & FileAttributes.ReparsePoint)==0)
                    .OrderByDescending(f=>f.LastWriteTimeUtc).ThenByDescending(f=>f.CreationTimeUtc).FirstOrDefault();
                if (file!=null && file.Length<=Attachment.MaxBytes) {
                    latest = Path.Combine(folder,file.Name);
                    previous = Read(latest,Attachment.MaxBytes);
                }
            }
            string title = script && latest!=null && Intent(request,null)!=ext ?
                Regex.Replace(Path.GetFileNameWithoutExtension(latest),@" \(\d+\)$","") : AnswerTitle(source,ext,request);
            if (ext==".html") {
                // A project copy can still reference an older version after the
                // original has started a separate set of browser data.
                byte[] basis=freshBrowserData ? null : previous;
                if (!freshBrowserData && previousPage!=null && previousPage!=latest) {
                    basis=null;
                    if (Path.GetDirectoryName(previousPage)==folder) {
                        try { basis=Read(previousPage,Attachment.MaxBytes); }
                        catch (FileNotFoundException) { }
                    }
                }
                source=Preview(source,basis==null ? null : CreationPreview.ProjectId(Encoding.UTF8.GetString(basis)));
            }
            var bytes = Encoding.UTF8.GetBytes(source);
            unchanged = previous!=null && previous.SequenceEqual(bytes);
            return unchanged ? latest : Write(folder,title,ext,bytes,script);
        }
    }
}
