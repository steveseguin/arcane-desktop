using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ArcaneDesktop
{
    // Extract snapshots only. Neither the prompt nor the project needs a path
    // from which a model could request another read in a later conversation.
    internal static class ProjectDocuments
    {
        internal sealed class Document
        {
            internal readonly string Name, Text;
            internal Document(string name,string text) { Name=name; Text=text; }
        }

        internal sealed class Result
        {
            internal readonly List<Document> Files=new List<Document>();
            internal readonly List<string> Warnings=new List<string>();
        }

        // Only fixed explanations from the readers may be shown to the user.
        // Native, ZIP and XML exceptions can contain absolute paths or content.
        internal sealed class ReadFailure : Exception
        {
            internal ReadFailure(string reason) : base(reason) { }
        }

        internal const int MaxFiles=32, MaxChars=128*1024, TotalChars=512*1024;
        const int MaxBytes=16*1024*1024, TotalBytes=64*1024*1024;
        const int Depth=8, Visited=512;
        const FileAttributes Excluded=FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReparsePoint|FileAttributes.Offline;
        static readonly HashSet<string> Ignored=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "node_modules","vendor","__pycache__","bin","obj","build","dist","target","venv"
        };
        static readonly HashSet<string> Formats=new HashSet<string>((
            "txt md markdown csv tsv json jsonl yaml yml toml xml html htm css scss sql log rst tex " +
            "c h cpp cc cxx hpp cs csx fs vb java go rs kt kts swift js jsx mjs cjs ts tsx vue rb " +
            "py pyw php sh bash ps1 bat cmd r lua dart scala ini xaml csproj fsproj vbproj cmake graphql " +
            "svelte m mm pl asm scad pdf docx xlsx pptx"
        ).Split(' '),StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Extensionless=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Makefile","Dockerfile","README","LICENSE","NOTICE","CHANGELOG"
        };

        static Regex Pattern(string pattern) => new Regex(pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
        static readonly Regex SensitiveName=Pattern(
            @"(?:^|[-._ ])(?:secret[s]?|credential[s]?|pass(?:wd|word)[s]?|api[-_ ]?keys?|private[-_ ]?keys?|tokens?|id_rsa|id_ed25519|env|kubeconfig)(?:$|[-._ ])");
        static readonly Regex SensitiveText=Pattern(
            @"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY-----|\b(?:sk-[a-z0-9_-]{24,}|gh[pousr]_[a-z0-9]{20,}|github_pat_[a-z0-9_]{20,})|"+
            @"\b(?:bearer|basic)\s+[a-z0-9+/._=-]{24,}|(?<![a-z0-9])(?:api[-_]?key|private[-_]?key|secret|password|passwd|"+
            @"access[-_]?key(?:[-_]?id)?|access[-_]?token|refresh[-_]?token)\b[""']?\s*[:=]\s*\S");
        static readonly Regex UnsafeName=Pattern(@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]");
        static readonly Regex ReservedDeviceName=Pattern(@"^(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|$)");

        internal static Result Read(string[] paths)
        {
            var scan=new Scan();
            foreach (var path in paths ?? Array.Empty<string>()) {
                if (scan.Full) break;
                scan.Start(path);
            }
            return scan.Finish();
        }

        sealed class Scan
        {
            readonly Result result=new Result();
            readonly HashSet<string> visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<string> labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int entries, bytes, chars, suppressed;
            int expanded=TotalBytes;
            internal bool Full => entries>=Visited || result.Files.Count>=MaxFiles || bytes>=TotalBytes || chars>=TotalChars;

            internal Result Finish()
            {
                if (suppressed>0) result.Warnings.Add(suppressed+" more items skipped.");
                if (Full) result.Warnings.Add("Reached the import limit. Choose a smaller selection for any remaining files.");
                return result;
            }

            void Warn(string name,string reason)
            {
                if (result.Warnings.Count<24) result.Warnings.Add(name+" \u2014 "+reason);
                else suppressed++;
            }

            static bool Expected(Exception e) => e is IOException || e is UnauthorizedAccessException || e is SecurityException ||
                e is ArgumentException || e is NotSupportedException;

            internal void Start(string path)
            {
                try {
                    // Reject devices, UNC paths and alternate streams before any I/O.
                    if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
                        throw new ArgumentException();
                    string file=Path.GetFullPath(path).TrimEnd('\\','/');
                    if (file.Length<4 || file.StartsWith(@"\\") || file[1]!=':' || file.IndexOf(':',2)>=0 ||
                        ReservedDeviceName.IsMatch(Path.GetFileName(file)) ||
                        new DriveInfo(file.Substring(0,1)).DriveType==DriveType.Network)
                        throw new ArgumentException();
                    var parents=new Stack<DirectoryInfo>();
                    for (var d=Directory.GetParent(file);d!=null && d.Parent!=null;d=d.Parent) parents.Push(d);
                    foreach (var d in parents)
                        if (!d.Exists || (d.Attributes&FileAttributes.ReparsePoint)!=0) throw new ArgumentException();
                    Visit(file,Path.GetFileName(file),0);
                } catch (Exception e) when (Expected(e)) {
                    entries++;
                    Warn("Skipped selection","Choose a readable local file or folder without links.");
                }
            }

            void Visit(string file,string name,int depth)
            {
                entries++;
                try {
                    if (!visited.Add(file)) { Warn(name,"Already selected."); return; }
                    string leaf=Path.GetFileName(file);
                    if (UnsafeName.IsMatch(leaf)) { Warn("Skipped item","Unusual formatting in the name."); return; }
                    if (ReservedDeviceName.IsMatch(leaf)) { Warn(name,"Unsupported device name."); return; }
                    var attrs=File.GetAttributes(file);
                    if ((attrs&Excluded)!=0 || leaf.StartsWith(".") || leaf.StartsWith("~$")) {
                        Warn(name,"Hidden, temporary, offline, system file or link.");
                        return;
                    }
                    if (SensitiveName.IsMatch(leaf)) { Warn(name,"Possible credentials in the file or folder."); return; }
                    if ((attrs&FileAttributes.Directory)!=0) {
                        if (Ignored.Contains(leaf) || depth>=Depth) { Warn(name,"Build, dependency or deeply nested folder."); return; }
                        foreach (string child in Directory.EnumerateFileSystemEntries(file)) {
                            if (Full) break;
                            Visit(child,name+"/"+Path.GetFileName(child),depth+1);
                        }
                        return;
                    }

                    string ext=Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
                    if (!Formats.Contains(ext) && !Extensionless.Contains(leaf)) { Warn(name,"Unsupported file type."); return; }
                    bool office=ext=="docx" || ext=="pptx" || ext=="xlsx", pdf=ext=="pdf";
                    byte[] data;
                    using (var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                        long length=stream.Length;
                        if (length<=0) { Warn(name,"Empty file."); return; }
                        if (length>(office || pdf ? MaxBytes : MaxChars*4L+4) || bytes+length>TotalBytes) {
                            Warn(name,"File exceeds the import size limit.");
                            return;
                        }
                        bytes+=(int)length;
                        data=new byte[(int)length];
                        for (int offset=0;offset<data.Length;) {
                            int n=stream.Read(data,offset,data.Length-offset);
                            if (n==0) throw new EndOfStreamException();
                            offset+=n;
                        }
                    }
                    var value=office ? ProjectOffice.Extract(data,ext,MaxChars,ref expanded) :
                        pdf ? ProjectPdf.Extract(data,MaxChars) : Decode(data);
                    if (string.IsNullOrWhiteSpace(value)) { Warn(name,"No readable text."); return; }
                    if (value.Length>MaxChars || chars+value.Length>TotalChars) {
                        Warn(name,"Too much text. Select fewer documents or split this one.");
                        return;
                    }
                    if (value.Any(c=>char.IsControl(c) && c!='\t' && c!='\r' && c!='\n' && c!='\f')) {
                        Warn(name,"Binary or unsupported text format.");
                        return;
                    }
                    if (SensitiveText.IsMatch(value)) { Warn(name,"Possible credentials in the text."); return; }
                    string label=name;
                    for (int n=2;!labels.Add(label);n++) label=n+"/"+name;
                    result.Files.Add(new Document(label,value));
                    chars+=value.Length;
                } catch (DecoderFallbackException) {
                    Warn(name,"Choose UTF-8 text or Unicode text with a byte order mark.");
                } catch (RegexMatchTimeoutException) {
                    Warn(name,"Could not check for sensitive text.");
                } catch (ReadFailure reason) {
                    Warn(name,reason.Message);
                } catch (InvalidDataException) {
                    Warn(name,"Unreadable or oversized Office document.");
                } catch (Exception e) when (Expected(e) || e is XmlException || e is FormatException ||
                    e is OverflowException || e is InvalidOperationException) {
                    Warn(name,"Could not read this file or folder.");
                }
            }
        }

        static string Decode(byte[] data)
        {
            if (data.Length>=4 && data[0]==0xff && data[1]==0xfe && data[2]==0 && data[3]==0)
                return new UTF32Encoding(false,true,true).GetString(data,4,data.Length-4);
            if (data.Length>=4 && data[0]==0 && data[1]==0 && data[2]==0xfe && data[3]==0xff)
                return new UTF32Encoding(true,true,true).GetString(data,4,data.Length-4);
            if (data.Length>=2 && (data[0]==0xff && data[1]==0xfe || data[0]==0xfe && data[1]==0xff))
                return new UnicodeEncoding(data[0]==0xfe,true,true).GetString(data,2,data.Length-2);
            int offset=data.Length>=3 && data[0]==0xef && data[1]==0xbb && data[2]==0xbf ? 3 : 0;
            return new UTF8Encoding(false,true).GetString(data,offset,data.Length-offset);
        }
    }
}
