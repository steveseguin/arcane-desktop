using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal sealed partial class Creations
    {
        // Inspect the requested object, not every noun in the prompt. A story about a game is a document.
        const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        const string Ask = @"^(?:(?:can|could|would) you )?(?:please )?";
        const string Create = Ask + @"(?:(?:(?:help me (?:to )?|i(?: want| need| would like|['’]d like) to )?" +
            @"(?:build|create|make|design|draw|write|generate|code) (?:me )?)|i(?: want| need| would like|['’]d like) (?=an? |my |the ))";
        const string Languages = @"python3?|py|powershell|pwsh|ps1|javascript|js|batch|bat|cmd";

        static string Opening(string request)
        {
            request = request ?? "";
            return Regex.Replace(request.Substring(0,Math.Min(240,request.Length)),@"\s+"," ").Trim();
        }

        internal static string Intent(string request,string current)
        {
            string first = Opening(request).ToLowerInvariant();
            var start = Regex.Match(first,Create);
            if (start.Success) {
                string body = first.Substring(start.Length);
                string subject = Regex.Split(body.Replace("to do list","to-do list"),
                    @"[,;!?]|\s+(?:about|for|with|that|where|which|using|to|in|on|of|from|so|and)\s+")[0];
                if (Regex.IsMatch(subject,@"\b(?:explain|instructions?|advice|help|tutorial|ideas?|comparison|recommendations?|tips|questions?|suggestions?|how|why|whether|sure|sense)\b"))
                    return null;
                if (Regex.IsMatch(subject,@"\b(?:scripts?|program|code|file)\b")) {
                    // A repeated name or synonym (JavaScript and Node.js, batch and
                    // cmd) still describes one format. Leave real choices to Make.
                    var formats = Regex.Matches(body,@"\b(?:" + Languages + @")\b")
                        .Cast<Match>().Select(tag=>ScriptType(tag.Value)).Distinct().ToArray();
                    if (formats.Length==1) return formats[0];
                    if (formats.Length>1 || subject.Contains("script")) return null;
                }
                if (Regex.IsMatch(subject,@"\b(?:desktop|windows|native|android|ios) (?:app|application|tool)\b")) return null;
                if (Regex.IsMatch(subject,@"\b(?:3d|openscad|scad)\b")) return ".scad";
                if (Regex.IsMatch(subject,@"\b(?:web ?app|website|web site|site|(?:web|landing|home) ?page|html|svg|app|application|tool|calculator|timer|stopwatch|tracker|quiz|game|calendar|illustration|poster|invitation|drawing|picture|chart)\b") ||
                    (Regex.IsMatch(subject,@"\bto[- ]?do list\b") && Regex.IsMatch(body,@"\b(?:interactive|remembers?|saves?|persist(?:s|ent)?)\b")))
                    return ".html";
                if (Regex.IsMatch(subject,@"\b(?:document|letter|poem|story|checklist|recipe|shopping list|packing list|note|to[- ]?do list)\b"))
                    return ".txt";
            }
            if (current != null && Regex.IsMatch(first,Ask + @"(?:add|remove|change|update|revise|edit|replace|rewrite|make it|make the|give it|turn it)\b")) {
                string ext = Path.GetExtension(current).ToLowerInvariant();
                if (ext == ".html" || ext == ".scad" || ext == ".txt" || IsScript(ext)) return ext;
            }
            return null;
        }

        static string ScriptType(string tag)
        {
            switch (tag.ToLowerInvariant()) {
                case "py": case "python": case "python3": return ".py";
                case "powershell": case "pwsh": case "ps1": return ".ps1";
                case "js": case "javascript": return ".js";
                case "batch": case "bat": case "cmd": return ".bat";
                default: return null;
            }
        }

        internal static string ScriptLanguage(string ext)
        {
            switch (ext?.ToLowerInvariant()) {
                case ".py": return "Python";
                case ".ps1": return "PowerShell";
                case ".js": return "JavaScript";
                case ".bat": return "Batch";
                default: return null;
            }
        }

        internal static bool IsScript(string ext) => ScriptLanguage(ext)!=null;

        internal static string Guide(string ext)
        {
            if (IsScript(ext)) return "\n\nReturn one complete " + ScriptLanguage(ext) +
                " script in a single fenced code block. Begin with ```"+ScriptLanguage(ext).ToLowerInvariant()+
                " on its own line and end with ``` on its own line. Include no other text.";
            string instruction = ext == ".html" ? "Return only one short complete standalone HTML page, from <!doctype html> through </html>. " +
                "Inline all styles and scripts. Bind each action once. Use localStorage for saved data and inline messages for feedback. " +
                "This page must work offline without external resources or form submissions." :
                ext == ".scad" ? "Return just a complete printable 3D design as a single OpenSCAD code block. Use millimeters, no imports." :
                "Return just the finished document in plain text, without commentary.";
            return "\n\n" + instruction;
        }

        // A script needs exactly one closed, language-tagged block. Keep Python indentation intact.
        static string ScriptBlock(string answer,out string source)
        {
            source = null;
            if (string.IsNullOrEmpty(answer) || answer.IndexOf('\0')>=0) return null;
            var fences = Regex.Matches(answer,@"(?m)^[ \t]*(```|~~~)([^\r\n]*)\r?$");
            if (fences.Count!=2 || fences[0].Groups[1].Value!=fences[1].Groups[1].Value ||
                fences[1].Groups[2].Value.Trim().Length!=0) return null;
            var ext = ScriptType(fences[0].Groups[2].Value.Trim());
            if (ext==null) return null;
            int start = fences[0].Index+fences[0].Length+1;
            string code = answer.Substring(start,fences[1].Index-start).TrimEnd('\r','\n');
            if (string.IsNullOrWhiteSpace(code)) return null;
            source = code;
            return ext;
        }

        internal static string ScriptExtension(string answer) => ScriptBlock(answer,out _);

        internal static string Source(string answer,string extension)
        {
            if (IsScript(extension)) return string.Equals(ScriptBlock(answer,out var code),extension,
                StringComparison.OrdinalIgnoreCase) ? code : null;
            if (extension == ".txt") return answer.Trim();
            var text = answer.Trim();
            var block = Regex.Match(text,@"```(?:html|svg|scad|openscad)?[ \t]*\r?\n([\s\S]*?)\r?\n[ \t]*```",IgnoreCase);
            if (block.Success) text = block.Groups[1].Value.Trim();
            if (extension == ".html" && Regex.IsMatch(text,@"^(?:<!doctype\s+html\s*>\s*)?<html\b[\s\S]*</html>$|^<svg\b[\s\S]*</svg>$",IgnoreCase))
                return text;
            if (extension == ".scad" && !text.Contains("```") && Regex.IsMatch(text,@"\b(?:cube|sphere|cylinder|polyhedron|linear_extrude|rotate_extrude)\s*\("))
                return text;
            return null;
        }

        static string AnswerTitle(string source,string ext,string request)
        {
            if (ext==".html") {
                var title = Regex.Match(source,@"<title>\s*([^<>]{1,80})\s*</title>",IgnoreCase);
                if (!title.Success) title = Regex.Match(source,@"<h1\b[^>]*>\s*([^<>]{1,80})\s*</h1>",IgnoreCase);
                if (title.Success) return WebUtility.HtmlDecode(title.Groups[1].Value);
            }
            if (ext==".scad") return "3D design";
            if (ext==".txt") {
                string line = source.Split(new[]{'\r','\n'},2)[0].Trim();
                var heading = Regex.Match(line,@"^(?:#{1,6} |title:\s*|\*\*)(.+)",IgnoreCase);
                if (heading.Success) return heading.Groups[1].Value;
                if (line.Length<=60 && !Regex.IsMatch(line,@"^(?:sure|certainly|here['’]s|here is|of course)\b|[.!?:]$",IgnoreCase))
                    return line;
            }
            string prompt = Opening(request);
            var start = Regex.Match(prompt,Create,IgnoreCase);
            if (start.Success) {
                string topic = Regex.Replace(prompt.Substring(start.Length),@"^(?:an?|the|my) ","",IgnoreCase);
                if (IsScript(ext)) topic = Regex.Replace(topic,@"^(?:(?:simple|short|small) )?(?:(?:" + Languages +
                    @") )?(?:script|program|code|file)(?: in (?:" + Languages + @"))? (?:to |for |that |called )?","",IgnoreCase);
                else if (ext==".txt") topic = Regex.Replace(topic,@"^.*?\b(?:about|on|for) ","",IgnoreCase);
                if (topic.Length>0) return char.ToUpperInvariant(topic[0])+topic.Substring(1);
            }
            return IsScript(ext) ? ScriptLanguage(ext)+" script" : ext==".txt" ? "My document" : "My creation";
        }
    }
}
