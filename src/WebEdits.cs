using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Line numbers are specific to a single reply. Never address a file by a
    // model-supplied path or edit the page on disk. Preserve untouched bytes,
    // including indentation and mixed CRLF/LF endings.
    internal static class WebEdits
    {
        internal const int MaxPage=128*1024;
        const int MaxEdits=12;
        internal const string Guide="\n\nReturn only a JSON object like {\"edits\":[{\"line\":12,\"text\":\"corrected line here\"}]}. "+
            "Use the original line numbers printed above. Replace at most 12 lines. Give each changed line once, "+
            "including indentation but without its number or a newline. Omit unchanged lines. "+
            "Keep existing features, IDs and storage keys. Match the exact spelling and case of declared variables. "+
            "Correct every use of a misspelled variable. No Markdown, commentary or extra fields.";

        internal static Generation Options(Generation options,bool schema)
        {
            var result=options.Copy();
            result.Resume=false;
            if (!schema || options.Thinking=="On") return result;
            result.Format="JSON schema";
            result.LineSchema=true;
            result.Schema=new {
                type="object", additionalProperties=false, required=new[]{"edits"},
                properties=new {
                    edits=new { type="array", minItems=1, maxItems=MaxEdits, items=new {
                        type="object", additionalProperties=false, required=new[]{"line","text"},
                        properties=new { line=new { type="integer" }, text=new { type="string" } }
                    }}
                }
            };
            result.SchemaText=Json.Write(result.Schema);
            return result;
        }

        static string[] Lines(string source) => Regex.Split(source,@"(?<=\n)|(?<=\r)(?!\n)");
        static string Body(string line) => line.TrimEnd('\r','\n');

        // Browser diagnostics use the page's original line numbers. If every
        // reported script error points inside one standalone block, omit the
        // surrounding markup and reject changes outside that block.
        internal sealed class Scope
        {
            internal readonly int First,Last;
            internal Scope(int first,int last) { First=first; Last=last; }
            internal bool Contains(int n) => n>=First && n<=Last;
        }

        static readonly TimeSpan PatternTimeout=TimeSpan.FromMilliseconds(40);
        static readonly Regex LineRefPattern=new Regex(@"(?i)\bline\s+([1-9][0-9]{0,5})\b",RegexOptions.CultureInvariant|RegexOptions.Compiled,PatternTimeout);
        static readonly Regex ScriptOpenPattern=new Regex(@"(?i)^<script(?:\s+type=['""]?(?:module|text/javascript)['""]?)?\s*>$",RegexOptions.CultureInvariant|RegexOptions.Compiled,PatternTimeout);

        internal static Scope ScriptScope(string source,string request)
        {
            if (source==null || request==null || source.Length>MaxPage || request.Length>MaxPage) return null;
            MatchCollection references;
            try {
                references=LineRefPattern.Matches(request);
                if (references.Count==0 || references.Count>16) return null;
                var lines=Lines(source);
                int start=0;
                for (int i=0;i<lines.Length;i++) {
                    string line=lines[i].Trim();
                    if (ScriptOpenPattern.IsMatch(line))
                        start=i+2;
                    else if (start>0 && line.Equals("</script>",StringComparison.OrdinalIgnoreCase)) {
                        var block=new Scope(start,i);
                        bool inside=true;
                        foreach (Match match in references)
                            if (!int.TryParse(match.Groups[1].Value,out int n) || !block.Contains(n)) inside=false;
                        if (inside) return block;
                        start=0;
                    }
                }
            } catch (RegexMatchTimeoutException) { return null; }
            return null;
        }

        internal static string Numbered(string source,Scope scope=null)
        {
            if (source==null) return "";
            var lines=Lines(source);
            var text=new StringBuilder();
            for (int i=0;i<lines.Length;i++)
                if (scope==null || scope.Contains(i+1)) text.Append(i+1).Append(": ").Append(lines[i]);
            return text.ToString();
        }

        static bool Unexpected(string text) => text.IndexOfAny(new[]{'\n','\r','\0','\u2028','\u2029'})>=0 ||
            text.Contains("<|") || text.Contains("\"edits\":") || text.Contains("```");

        static object[] Read(string answer)
        {
            if (answer.Length>64*1024) return null;
            var text=answer.Trim();
            if (text.StartsWith("```",StringComparison.Ordinal)) {
                int start=text.IndexOf('\n');
                if (start<0 || !text.EndsWith("```",StringComparison.Ordinal) || text.Length<=start+4) return null;
                var lang=text.Substring(3,start-3).Trim();
                if (lang.Length!=0 && !lang.Equals("json",StringComparison.OrdinalIgnoreCase)) return null;
                text=text.Substring(start+1,text.Length-start-4).Trim();
            }
            try {
                var data=Json.Map(Json.Read(text));
                if (data.Count==1 && Json.Get(data,"edits") is object[] edits && edits.Length<=MaxEdits)
                    return edits;
            } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException ||
                e is InvalidDataException || e is FormatException || e is OverflowException) { }
            return null;
        }

        internal static string Apply(string source,string answer,out string error,Scope scope=null)
        {
            error="The model didn\u2019t return a usable list of line edits.";
            if (source==null || source.Length>MaxPage || answer==null) return null;
            var edits=Read(answer);
            if (edits==null) return null;
            var lines=Lines(source);
            var changes=new Dictionary<int,string>();
            foreach (var item in edits) {
                if (!(item is IDictionary<string,object> edit) || edit.Count!=2 ||
                    !(Json.Get(edit,"line") is int number) || number<1 || number>lines.Length ||
                    !(Json.Get(edit,"text") is string text) || text.Length>4096 || Unexpected(text)) return null;
                if (scope!=null && (!scope.Contains(number) || text.IndexOf("</script",StringComparison.OrdinalIgnoreCase)>=0)) {
                    error="The model tried to edit outside the script with the reported error.";
                    return null;
                }
                int i=number-1;
                string old=Body(lines[i]);
                // Small models often repeat an unchanged line alongside a fix.
                if (text.Trim()==old.Trim()) continue;
                if (changes.TryGetValue(i,out var prior) && prior!=text) {
                    error="The model gave conflicting edits for line "+number+".";
                    return null;
                }
                changes[i]=text;
            }
            if (changes.Count==0) {
                error="The model didn\u2019t change any lines.";
                return null;
            }
            foreach (var pair in changes) {
                var old=lines[pair.Key];
                lines[pair.Key]=pair.Value+old.Substring(Body(old).Length);
            }
            var result=string.Concat(lines);
            if (result.Length>MaxPage || Creations.Source(result,".html")!=result || BrokenScript(source,result)) {
                error="The proposed edits may break the page. Try asking for the complete page.";
                return null;
            }
            error=null;
            return result;
        }

        // Reject obvious delimiter regressions. A single-statement replacement
        // must not close and reopen an enclosing scope. The browser still
        // checks the actual syntax when the user previews the page.
        static bool BrokenScript(string before,string after)
        {
            try {
                var script=new Regex(@"(?is)<(?<tag>script|style)\b[^>]*>(?<body>.*?)</\k<tag>\s*>",RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(40));
                var a=script.Matches(before);
                var b=script.Matches(after);
                if (a.Count!=b.Count) return true;
                for (int i=0;i<a.Count;i++) {
                    if (a[i].Groups["tag"].Value!=b[i].Groups["tag"].Value) return true;
                    var original=a[i].Groups["body"].Value;
                    var edited=b[i].Groups["body"].Value;
                    if (original==edited) continue;
                    string oldCode=WebAppCheck.Mask(original),newCode=WebAppCheck.Mask(edited);
                    if (oldCode==null) continue;
                    if (newCode==null || (Balanced(oldCode) && !Balanced(newCode))) return true;
                    var oldLines=Lines(oldCode);
                    var newLines=Lines(newCode);
                    if (oldLines.Length!=newLines.Length) return true;
                    for (int j=0;j<oldLines.Length;j++)
                        if (oldLines[j]!=newLines[j] && Balanced(oldLines[j]) && !Balanced(newLines[j])) return true;
                }
                return false;
            } catch (RegexMatchTimeoutException) { return true; }
        }

        static bool Balanced(string code)
        {
            var expected=new Stack<char>();
            foreach (char c in code) {
                if (c=='(') expected.Push(')');
                else if (c=='[') expected.Push(']');
                else if (c=='{') expected.Push('}');
                else if ((c==')' || c==']' || c=='}') && (expected.Count==0 || expected.Pop()!=c)) return false;
            }
            return expected.Count==0;
        }

        internal static string Diff(string before,string after)
        {
            if (before==null || after==null) return null;
            var original=Lines(before);
            var updated=Lines(after);
            if (original.Length!=updated.Length) return null;
            var text=new StringBuilder();
            for (int i=0;i<original.Length;i++) {
                string a=Body(original[i]),b=Body(updated[i]);
                if (a==b) continue;
                text.Append("Line ").Append(i+1).AppendLine().Append("\u2212 ").AppendLine(a).Append("+ ").AppendLine(b);
            }
            return text.ToString().TrimEnd();
        }
    }
}
