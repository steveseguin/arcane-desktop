using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Lightweight hints for complete chat answers. Never evaluate a script or
    // include arbitrary text from the page in the proposed repair request.
    internal static class WebAppCheck
    {
        static Regex Pattern(string pattern)
        {
            return new Regex(pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(40));
        }

        // Consume quoted attributes and raw text as units. A script example
        // inside an attribute, style, textarea or data block isn't executable.
        const string Attributes=@"(?:[^<>""']|""[^""]*""|'[^']*')*";
        static readonly Regex Tags=Pattern(
            @"(?is)<!--.*?-->|<(?<tag>script|style|textarea|title|iframe|noembed|noframes|noscript|xmp)\b(?<attrs>"+
            Attributes+@")>(?<code>.*?)</\k<tag>\s*>|(?<ambiguous><!--|<(?:script|template|plaintext)\b)|<[a-z]"+Attributes+@">");
        static readonly Regex Inline=Pattern(
            @"(?i)^\s*(?:type\s*=\s*(?<quote>['""]?)(?:module|(?:text|application)/javascript)\k<quote>\s*)?\z");

        // Mask non-code without changing offsets. Only retain the delimiters
        // of ordinary JS strings, so a literal operand can be checked exactly.
        // Skip ambiguous syntax such as nested template expressions.
        static readonly Regex Literals=Pattern(
            @"//[^\r\n\u2028\u2029]*|/\*[\s\S]*?\*/|(?<str>""(?:\\[\s\S]|[^""\\\r\n])*""|'(?:\\[\s\S]|[^'\\\r\n])*')|"+
            @"\x60(?:\\[\s\S]|[^\x60\\$]|\$(?!\{)|\$\{[\w. ]+\})*\x60|"+
            @"(?<regex>/(?![*/])(?:\\.|[^/\\\[\r\n]|\[(?:\\.|[^\]\\\r\n])*\])+/[a-z]*)|(?<bad>['""\x60\\]|/\*|<!--|-->)");

        internal static string Mask(string code)
        {
            var text=code.ToCharArray();
            foreach (Match token in Literals.Matches(code)) {
                if (token.Groups["bad"].Success) return null;
                if (token.Groups["regex"].Success) {
                    // A division followed by a comment can resemble /.../.
                    // Only mask regex literals after clear expression openers.
                    int at=token.Index-1;
                    while (at>=0 && char.IsWhiteSpace(code[at])) at--;
                    if (at>=0 && "=(:,[!;{?".IndexOf(code[at])<0) return null;
                }
                int inset=token.Groups["str"].Success ? 1 : 0;
                for (int i=token.Index+inset;i<token.Index+token.Length-inset;i++)
                    if (text[i]!='\n' && text[i]!='\r') text[i]='~';
            }
            return new string(text);
        }

        static readonly Regex Listener=Pattern(
            @"(?<![\w$])addEventListener\s*\(\s*['""](?<event>~{1,128})['""]\s*,");
        static readonly Regex OtherEvent=Pattern(
            @"(?<![\w$])(?:removeEventListener|CustomEvent|Event)\s*\(\s*['""](?<event>~{1,128})['""]");
        static readonly Regex KnownEvent=Pattern(
            @"^[ \t]*(?:click|change|input|submit|keydown|keyup|load|DOMContentLoaded)[ \t]*\z");

        // Object.entries yields [field, storage key]. Only recognize a loop
        // whose entire body is the single reversed lookup. In particular,
        // changing the order must not affect other uses of the bindings.
        const string Id=@"[a-zA-Z_$][\w$]*";
        static readonly Regex Reversed=Pattern(
            @"(?<![\w$])for\s*\(\s*(?<binding>const|let|var)\s*\[\s*(?<field>"+Id+@")\s*,\s*(?<key>"+Id+@")\s*\]\s*of\s*"+
            @"Object\.entries\(\s*(?<map>"+Id+@")\s*\)\s*\)\s*(?<block>\{)?\s*"+
            @"(?<records>"+Id+@")\s*\[\s*\k<key>\s*\]\s*=\s*localStorage\.getItem\(\s*\k<field>\s*\)"+
            @"(?=(?(block)\s*;?\s*\}|[ \t]*(?:[;}]|\z)))");
        static readonly Regex Write=Pattern(
            @"(?<![\w$.])localStorage\.setItem\(\s*(?<map>"+Id+@")\.(?<field>"+Id+@")\s*,");
        static readonly Regex Table=Pattern(
            @"(?<![\w$])const\s+(?<map>"+Id+@")\s*=\s*\{\s*(?:(?<field>"+Id+@")\s*:\s*['""](?<literal>~+)['""]\s*(?:,\s*|(?=\})))+\}(?=\s*(?:[,;]|\z))");
        static readonly Regex Access=Pattern(@"(?<![\w$.])(?<records>"+Id+@")\.(?<field>"+Id+@")(?![\w$]|\s*=(?!=))");
        static readonly Regex Identifier=Pattern(Id);

        // A percentage and its maximum must use the same scale. Require a
        // progress element, its literal binding and three adjacent statements
        // using the same denominator. Leave raw counts and custom meters alone.
        static readonly Regex ProgressTag=Pattern(
            @"(?i)^<progress\s+id\s*=\s*(?<quote>['""])(?<id>[\w-]+)\k<quote>(?=\s|>)");
        static readonly Regex Element=Pattern(
            @"(?<![\w$])const\s+(?<bar>"+Id+@")\s*=\s*document\.getElementById\(\s*['""](?<id>~+)['""]\s*\)\s*;");
        static readonly Regex PercentScale=Pattern(
            @"(?<![\w$])const\s+(?<pct>"+Id+@")\s*=\s*(?<paren>\()?\s*"+Id+@"\s*/\s*(?<goal>"+Id+@")\s*(?(paren)\))\s*\*\s*100\s*;\s*"+
            @"(?<bar>"+Id+@")\.max\s*=\s*(?<scale>\k<goal>)\s*;\s*\k<bar>\.value\s*=\s*"+
            @"(?:\k<pct>|Math\.min\(\s*\k<pct>\s*,\s*100\s*\))\s*;");

        // A hint may be useful on its own. Editing needs stronger evidence:
        // a constant literal table, no other uses of it, and matching reads
        // and writes for every field in the same script.
        static bool Proven(string code,string masked,Match loop,Match[] writes)
        {
            string map=loop.Groups["map"].Value,records=loop.Groups["records"].Value;
            if (loop.Groups["binding"].Value=="var" ||
                new[]{map,records,loop.Groups["field"].Value,loop.Groups["key"].Value}.Distinct().Count()!=4) return false;
            var table=Table.Matches(masked).Cast<Match>().FirstOrDefault(m=>m.Groups["map"].Value==map);
            if (table==null || table.Index>loop.Index ||
                Identifier.Matches(masked).Cast<Match>().Count(m=>m.Value==map)!=writes.Length+2) return false;
            var fields=table.Groups["field"].Captures.Cast<Capture>().Select(c=>c.Value).ToArray();
            var keys=table.Groups["literal"].Captures.Cast<Capture>().Select(c=>code.Substring(c.Index,c.Length)).ToArray();
            if (fields.Distinct().Count()!=fields.Length || keys.Distinct().Count()!=fields.Length ||
                keys.Any(k=>k.Contains("\\")) || keys.Intersect(fields).Any()) return false;
            var reads=Access.Matches(masked,loop.Index+loop.Length).Cast<Match>()
                .Where(m=>m.Groups["records"].Value==records).Select(m=>m.Groups["field"].Value);
            return new HashSet<string>(fields).SetEquals(writes.Select(m=>m.Groups["field"].Value)) &&
                new HashSet<string>(fields).SetEquals(reads);
        }

        internal static string Review(string source) => Analyze(source,false);
        internal static string Fix(string source) => Analyze(source,true);

        static string Analyze(string source,bool fix)
        {
            if (string.IsNullOrEmpty(source) || source.Length>128*1024 ||
                (!source.Contains("addEventListener") && !source.Contains("Object.entries") && !source.Contains(".max"))) return null;
            var edits=new List<(int start,int count,string replacement)>();
            var scripts=new List<(Group script,string masked)>();
            var otherNames=new HashSet<string>();
            var bars=new HashSet<string>();
            try {
                foreach (Match tag in Tags.Matches(source)) {
                    if (tag.Groups["ambiguous"].Success) return null;
                    var bar=ProgressTag.Match(tag.Value);
                    if (bar.Success) bars.Add(bar.Groups["id"].Value);
                    if (!string.Equals(tag.Groups["tag"].Value,"script",StringComparison.OrdinalIgnoreCase) ||
                        !Inline.IsMatch(tag.Groups["attrs"].Value)) continue;
                    if (scripts.Count>=32) return null;
                    var script=tag.Groups["code"];
                    string code=script.Value,masked=Mask(code);
                    if (masked==null) continue;
                    scripts.Add((script,masked));
                    // The custom event may be dispatched from a later script.
                    otherNames.UnionWith(OtherEvent.Matches(masked).Cast<Match>()
                        .Select(m=>m.Groups["event"]).Select(g=>code.Substring(g.Index,g.Length)));
                }
                foreach (var (script,masked) in scripts) {
                    string code=script.Value;
                    foreach (Match call in Listener.Matches(masked)) {
                        var arg=call.Groups["event"];
                        string name=code.Substring(arg.Index,arg.Length);
                        if (!KnownEvent.IsMatch(name) || name.Trim()==name || otherNames.Contains(name)) continue;
                        if (!fix) return Line(source,script.Index+call.Index)+"Remove the extra space in the event name so the handler runs.";
                        edits.Add((script.Index+arg.Index,arg.Length,name.Trim()));
                        if (edits.Count>32) return null;
                    }
                    if (bars.Count>0 && masked.Contains(".max")) {
                        var nodes=Element.Matches(masked).Cast<Match>().ToArray();
                        foreach (Match scale in PercentScale.Matches(masked)) {
                            var bindings=nodes.Where(n=>n.Groups["bar"].Value==scale.Groups["bar"].Value).ToArray();
                            if (bindings.Length!=1 || bindings[0].Index>=scale.Index) continue;
                            var id=bindings[0].Groups["id"];
                            if (!bars.Contains(code.Substring(id.Index,id.Length))) continue;
                            var max=scale.Groups["scale"];
                            if (!fix) return Line(source,script.Index+max.Index)+"The progress value is a percentage. Use 100 as its maximum.";
                            edits.Add((script.Index+max.Index,max.Length,"100"));
                            if (edits.Count>32) return null;
                        }
                    }
                    if (!masked.Contains("Object.entries")) continue;
                    var loops=Reversed.Matches(masked);
                    if (loops.Count!=1) continue;
                    var loop=loops[0];
                    var writes=Write.Matches(masked).Cast<Match>().Where(m=>m.Groups["map"].Value==loop.Groups["map"].Value).ToArray();
                    if (writes.Length==0) continue;
                    if (!fix) return Line(source,script.Index+loop.Index)+"Check the order of the Object.entries pair. Read the same localStorage keys that the app writes.";
                    if (!Proven(code,masked,loop,writes)) continue;
                    var field=loop.Groups["field"];
                    var key=loop.Groups["key"];
                    edits.Add((script.Index+field.Index,field.Length,key.Value));
                    edits.Add((script.Index+key.Index,key.Length,field.Value));
                    if (edits.Count>32) return null;
                }
            } catch (RegexMatchTimeoutException) { return null; }
            if (edits.Count==0) return null;
            var result=new StringBuilder(source);
            foreach (var edit in edits.OrderByDescending(e=>e.start))
                result.Remove(edit.start,edit.count).Insert(edit.start,edit.replacement);
            return result.ToString();
        }

        static string Line(string source,int end)
        {
            int line=1;
            for (int i=0;i<end;i++)
                if (source[i]=='\r' || (source[i]=='\n' && (i==0 || source[i-1]!='\r'))) line++;
            return "Line "+line+". ";
        }
    }
}
