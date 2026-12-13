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
    internal sealed class Creations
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

        static bool Supported(string name) => Safe(name) && Extensions.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase);

        internal string Resolve(string relative)
        {
            var parts = relative.Split('\\');
            if (parts.Length != 2 || !Supported(parts[1])) throw new IOException("Invalid creation name.");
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

        internal string Save(string folder,string title,string extension,byte[] bytes)
        {
            if (!Extensions.Contains(extension) || bytes.Length == 0 || bytes.Length > Attachment.MaxBytes)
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

        internal string Copy(string relative)
        {
            string title = Path.GetFileNameWithoutExtension(relative);
            var bytes = Read(relative,Attachment.MaxBytes);
            return Save(NewFolder(Title(title) + " copy"),title,Path.GetExtension(relative).ToLowerInvariant(),bytes);
        }

        internal IEnumerable<string> Recent()
        {
            if (!Directory.Exists(Root)) return Enumerable.Empty<string>();
            var dirs = new DirectoryInfo(DirectoryFor()).EnumerateDirectories()
                .Where(d => Safe(d.Name) && !d.Name.Equals(Removed,StringComparison.OrdinalIgnoreCase) &&
                    (d.Attributes & FileAttributes.ReparsePoint) == 0);
            return dirs.SelectMany(d => d.EnumerateFiles().Where(f => Supported(f.Name) &&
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

        // Only explicit creation requests get a format hint. Ordinary discussion,
        // pasted code and incomplete responses must not silently become files.
        internal static string Intent(string request,string current)
        {
            var match = Regex.Match(request,@"^(?:(?:can|could|would) you )?(?:please )?(?:build|create|make|design|draw|write|generate)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            string first = request.Substring(0,Math.Min(160,request.Length)).ToLowerInvariant();
            if (match.Success) {
                if (Regex.IsMatch(first,@"\b(?:3d|openscad|scad)\b")) return ".scad";
                if (Regex.IsMatch(first,@"\b(?:game|html|web ?page|website|calendar|svg|illustration|poster|invitation|drawing|picture|chart)\b")) return ".html";
                if (Regex.IsMatch(first,@"\b(?:document|letter|poem|story|checklist|recipe|shopping list|packing list|note|to-do list)\b")) return ".txt";
            }
            if (current != null && Regex.IsMatch(first,@"^(?:please )?(?:add|remove|change|update|revise|edit|replace|rewrite|make it|make the|give it|turn it)\b")) {
                var ext = Path.GetExtension(current).ToLowerInvariant();
                if (ext == ".html" || ext == ".scad" || ext == ".txt") return ext;
            }
            return null;
        }

        internal static string Guide(string ext)
        {
            string instruction = ext == ".html" ? "Return only one short complete standalone HTML page, from <!doctype html> through </html>. Inline all styles and scripts. Use no external resources." :
                ext == ".scad" ? "Return just a complete printable 3D design as a single OpenSCAD code block. Use millimeters, no imports." :
                "Return just the finished document in plain text, without commentary.";
            return "\n\n" + instruction;
        }

        internal static string Source(string answer,string extension)
        {
            if (extension == ".txt") return answer.Trim();
            var text = answer.Trim();
            var block = Regex.Match(text,@"```(?:html|svg|scad|openscad)?[ \t]*\r?\n([\s\S]*?)\r?\n[ \t]*```",RegexOptions.IgnoreCase);
            if (block.Success) text = block.Groups[1].Value.Trim();
            if (extension == ".html" && Regex.IsMatch(text,@"^(?:<!doctype\s+html\s*>\s*)?<html\b[\s\S]*</html>$|^<svg\b[\s\S]*</svg>$",RegexOptions.IgnoreCase))
                return text;
            if (extension == ".scad" && !text.Contains("```") && Regex.IsMatch(text,@"\b(?:cube|sphere|cylinder|polyhedron|linear_extrude|rotate_extrude)\s*\("))
                return text;
            return null;
        }

        // The generated document is inert in the outer page. It only runs when
        // the user opens the file, inside an opaque, restricted browser frame.
        const string Policy = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; media-src data:; base-uri 'none'; form-action 'none'";
        const string FrameHeader = "<!doctype html><meta http-equiv=\"Content-Security-Policy\" content=\"" + Policy + "\">";
        internal static string Preview(string source)
        {
            return "<!doctype html><meta charset=utf-8><title>My creation</title>" +
                "<meta name=viewport content=\"width=device-width,initial-scale=1\">" +
                "<style>body{margin:0}iframe{width:100%;height:100vh;display:block;border:0}</style>" +
                "<iframe title=\"My creation\" sandbox=\"allow-scripts\" referrerpolicy=\"no-referrer\" srcdoc=\"" +
                WebUtility.HtmlEncode(FrameHeader + source) + "\"></iframe>";
        }

        internal static string Original(string page)
        {
            const string marker = "srcdoc=\"";
            int index = page.IndexOf(marker,StringComparison.Ordinal);
            if (index >= 0) {
                var source = WebUtility.HtmlDecode(page.Substring(index+marker.Length).Split('"')[0]);
                if (source.StartsWith(FrameHeader,StringComparison.Ordinal)) return source.Substring(FrameHeader.Length);
            }
            throw new IOException("Open this page in your browser to work on it.");
        }

        internal string SaveAnswer(string folder,string answer,string ext)
        {
            var source = Source(answer,ext);
            if (string.IsNullOrWhiteSpace(source)) throw new IOException("I couldn't find a complete file in that reply. Try asking for a shorter version.");
            string title = ext == ".txt" ? "My document" : ext == ".scad" ? "3D design" : "My creation";
            if (ext == ".html") {
                var match = Regex.Match(source,@"<title>\s*([^<>]{1,80})\s*</title>",RegexOptions.IgnoreCase);
                if (match.Success) title = WebUtility.HtmlDecode(match.Groups[1].Value);
                source = Preview(source);
            } else if (ext == ".txt") title = source.Split('\n')[0];
            return Save(folder,title,ext,Encoding.UTF8.GetBytes(source));
        }
    }
}
