using System;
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

        static readonly Regex Scripts=Pattern(
            @"(?is)<!--.*?-->|<script\s*(?:type\s*=\s*['""]?(?:module|(?:text|application)/javascript)['""]?\s*)?>(?<code>.*?)</script\s*>");
        // Skip comments and strings (including code examples in a template).
        // A common storage bug unpacks [field, key] as [key, field]. Only
        // suggest this if the same map also supplies the keys for writes.
        static readonly Regex Tokens=Pattern(
            @"//[^\r\n]*|/\*[\s\S]*?\*/|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|\x60(?:\\.|[^\x60\\])*\x60|"+
            @"\baddEventListener\s*\(\s*(?<quote>['""])(?<event>[ \t]*(?:click|change|input|submit|keydown|keyup|load|DOMContentLoaded)[ \t]*)\k<quote>\s*,|"+
            @"\bfor\s*\(\s*(?:const|let|var)\s*\[\s*(?<field>\w+)\s*,\s*(?<key>\w+)\s*\]\s*of\s*Object\.entries\(\s*(?<map>\w+)\s*\)\s*\)\s*\{?\s*"+
            @"\w+\s*\[\s*\k<key>\s*\]\s*=\s*localStorage\.getItem\(\s*\k<field>\s*\)|"+
            @"\blocalStorage\.setItem\(\s*(?<write>\w+)\s*\.");

        internal static string Review(string source)
        {
            if (string.IsNullOrEmpty(source) || source.Length>128*1024 ||
                (!source.Contains("addEventListener") && !source.Contains("Object.entries"))) return null;
            try {
                foreach (Match script in Scripts.Matches(source)) {
                    var code=script.Groups["code"];
                    if (!code.Success) continue;
                    var writes=new System.Collections.Generic.HashSet<string>();
                    Match reversed=null;
                    foreach (Match token in Tokens.Matches(code.Value)) {
                        string name=token.Groups["event"].Value;
                        if (name.Length!=name.Trim().Length)
                            return Line(source,code.Index+token.Index)+"Remove the extra space in the event name so the handler runs.";
                        if (token.Groups["map"].Success) reversed=token;
                        if (token.Groups["write"].Success) writes.Add(token.Groups["write"].Value);
                        if (reversed!=null && writes.Contains(reversed.Groups["map"].Value))
                            return Line(source,code.Index+reversed.Index)+"Check the order of the Object.entries pair. Read the same localStorage keys that the app writes.";
                    }
                }
            } catch (RegexMatchTimeoutException) { /* A slow check must never prevent saving. */ }
            return null;
        }

        static string Line(string source,int end)
        {
            int line=1;
            for (int i=0;i<end;i++) if (source[i]=='\n') line++;
            return "Line "+line+". ";
        }
    }
}
