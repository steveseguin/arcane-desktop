using System;
using System.IO;
using System.Net;
using System.Reflection;

namespace ArcaneDesktop
{
    // All generated content lives in one encoded attribute. Only the browser
    // viewer reads it. Resuming a project never adds its viewer or data to chat.
    internal static class CreationPreview
    {
        const string Header = "<!doctype html><html data-arcane-project=\"";
        const string Marker = "data-arcane-source=\"";
        internal static string ProjectId(string page)
        {
            if (page == null || !page.StartsWith(Header,StringComparison.Ordinal) ||
                page.Length <= Header.Length+32 || page[Header.Length+32] != '"') return null;
            var id = page.Substring(Header.Length,32);
            return Guid.TryParseExact(id,"N",out _) ? id : null;
        }

        internal static string Original(string page)
        {
            if (ProjectId(page) == null) return null;
            int start = page.IndexOf(Marker,StringComparison.Ordinal);
            if (start < 0) return null;
            start += Marker.Length;
            int end = page.IndexOf('"',start);
            return end < 0 ? null : WebUtility.HtmlDecode(page.Substring(start,end-start));
        }

        internal static string Wrap(string source,string projectId) => Viewer(source,projectId,false);
        internal static string Review(string source) => Viewer(source,null,true);

        static string Viewer(string source,string projectId,bool review)
        {
            if (!Guid.TryParseExact(projectId,"N",out _)) projectId = Guid.NewGuid().ToString("N");
            string script;
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("creation-preview.js")))
                script = reader.ReadToEnd();
            var mode = review ? " data-arcane-review=\"true\"" : "";
            return Header + projectId + "\"" + mode + @"><meta charset=utf-8><title>My creation</title>
<meta name=viewport content=""width=device-width,initial-scale=1"">
<meta http-equiv=""Content-Security-Policy"" content=""default-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; media-src data: blob:; font-src data:"">
<style>
body{margin:0;height:100vh;height:100dvh;display:flex;flex-direction:column;background:#f7f6ff;color:#282345;font:14px system-ui}
header,section{display:flex;gap:6px;flex-wrap:wrap;align-items:center;padding:6px 12px;border-bottom:1px solid #ddd9ee}
strong{color:#5640bd}#status{margin-right:auto;font-size:13px}input,summary{font:inherit;cursor:pointer}
input{background:white;border:1px solid #ccc6e3;border-radius:6px;padding:4px 10px;color:#4835a6}
input:hover{background:#edeaff}summary{color:#922f25;padding:5px 12px}textarea{flex:1;min-width:12em}
#checks summary{color:#4835a6}#checks small{flex-basis:100%}
#checks textarea{font:inherit;min-height:3em;max-height:25vh;resize:vertical;field-sizing:content;
border:1px solid #ccc6e3;border-radius:6px;padding:6px 10px;color:inherit;min-width:0}
@media(max-width:560px){#checks textarea{flex-basis:100%;min-height:6em}}
iframe{width:100%;border:0;min-height:0;flex:1;background:white}
@media print{header,details{display:none}}
</style>
<header><strong id=brand>Arcane</strong><span id=status role=status></span>
<input type=button id=download hidden>
<input type=button id=check value=""Check app"" title=""Try buttons and reload with sample data in a separate copy"">
<input type=button id=reload value=""Reload app"" title=""Wait for the latest data before restarting this app"">
<input type=button id=export value=""Export data""><input type=button id=import value=""Import data"">
<input type=file id=file accept="".json,application/json"" hidden><input type=button id=reset value=""Reset data""></header>
<details id=errors hidden><summary>Page error</summary><section>
<textarea id=problem aria-label=""Page error"" readonly></textarea><input type=button id=copy value=""Copy error""></section></details>
<details id=checks hidden><summary><span id=result role=status></span></summary><section>
<small>This check tries up to 12 buttons in a separate copy. Try the important actions yourself, too.</small>
<textarea id=findings aria-label=""App check"" rows=4 readonly hidden></textarea>
<input type=button id=copyFindings value=""Copy findings"" hidden></section></details>
<iframe title=""My creation"" sandbox=""allow-scripts allow-forms"" referrerpolicy=""no-referrer"" " +
                Marker + WebUtility.HtmlEncode(source) + "\"></iframe><script>" + script + "</script></html>";
        }
    }
}
