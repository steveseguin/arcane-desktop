using ArcaneDesktop;

internal static partial class Smoke
{
    static void CreationHints()
    {
        const string events="<html>\r\n<script type=\"module\">\rbutton.addEventListener(' click', increment);\n"+
            "form.addEventListener( \"submit\t\" , save);\r\n</script></html>";
        string fixedEvents=events.Replace("' click'","'click'").Replace("\"submit\t\"","\"submit\"");
        Check(WebAppCheck.Review(events)?.StartsWith("Line 3.")==true &&
            WebAppCheck.Fix(events)==fixedEvents && WebAppCheck.Fix(fixedEvents)==null && WebAppCheck.Review(fixedEvents)==null,
            "literal event repairs retain spacing, quotes and mixed line endings across multiple registrations");
        const string bad="b.addEventListener(' click',go)";
        const string example="<script>"+bad+"</script>";
        const string examples="<!--"+example+"--><textarea>"+example+"</textarea><style>"+example+"</style>"+
            "<p data-demo=\""+example+"\">example</p><script type='application/json'>\""+bad+"\"</script>"+
            "<script src='other.js'>"+bad+"</script><script>// "+bad+"\n/* "+bad+" */"+
            "let t=`"+bad+"`,s=\""+bad+"\",pattern=/"+bad+"/;</script>";
        Check(WebAppCheck.Fix(examples)==null && WebAppCheck.Fix(examples+example)==examples+example.Replace("' click'","'click'"),
            "event repairs ignore comments, quoted examples, templates, regex literals, attributes and inert blocks");
        Check(WebAppCheck.Fix("<script>"+bad+";b.dispatchEvent(new CustomEvent(' click'))</script>")==null &&
            WebAppCheck.Fix(example+"<script>b.dispatchEvent(new CustomEvent(' click'))</script>")==null &&
            WebAppCheck.Fix("<script>const x=n / 2; // "+bad+"\n</script>")==null &&
            WebAppCheck.Fix("<script>const percent=count / goal * 100;\n"+bad+"</script>")!=null,
            "repair skips intentionally padded events and never mistakes a division followed by a comment for code");
        Check(WebAppCheck.Fix("<script>b.addEventListener(' my-custom',go);b.addEventListener(' click'+suffix,go);"+
            "b.addEventListener(' click\\t',go);b.addEventListener(` click`,go)</script>")==null &&
            WebAppCheck.Fix("<script>let s=`${`"+bad+"`}`</script>")==null &&
            WebAppCheck.Fix(new string(' ',140000)+example)==null && WebAppCheck.Fix(null)==null,
            "repair skips dynamic names, custom events, ambiguous templates and oversized sources");

        const string table="const keys={count:'crates',name:\"who\"};let saved={};\r\n";
        const string lookup="for(const [key,\n  field] of Object.entries(keys))saved[field]=localStorage.getItem(key)";
        const string uses="show(saved.count,saved.name);localStorage.setItem(keys.count,n);localStorage.setItem(keys.name,v);";
        const string page="<script>"+table+"try{"+lookup+"}catch(e){}"+uses+"</script>";
        string corrected=page.Replace("[key,\n  field]","[field,\n  key]");
        Check(WebAppCheck.Fix(page)==corrected && WebAppCheck.Fix(corrected)==null &&
            WebAppCheck.Review(corrected)==null,"reversed storage repair swaps only the two bindings after verifying every table field");
        Check(WebAppCheck.Fix(page.Replace(table,""))==null &&
            WebAppCheck.Fix(page.Replace("saved.name","saved.other"))==null &&
            WebAppCheck.Fix(page.Replace("keys.count","other.count"))==null &&
            WebAppCheck.Fix(page.Replace("show(","keys.name='changed';show("))==null &&
            WebAppCheck.Fix(page.Replace("saved[field]","{log(key);saved[field]").Replace("}catch","}}catch"))==null &&
            WebAppCheck.Fix(page.Replace("localStorage.getItem(key)","localStorage.getItem(key)+field"))==null,
            "storage repairs decline missing or mutated maps, mismatched keys and loops with other effects");

        const string percent="<progress id='done'></progress>\n<script>const bar=document.getElementById('done');\n"+
            "const ratio = (total / limit) * 100;\nbar.max = limit;\nbar.value = Math.min(ratio, 100);</script>";
        string scaled=percent.Replace("max = limit","max = 100");
        Check(WebAppCheck.Review(percent)?.StartsWith("Line 4.")==true && WebAppCheck.Fix(percent)==scaled &&
            WebAppCheck.Review(scaled)==null && WebAppCheck.Fix(percent.Replace("Math.min(ratio, 100)","ratio"))==scaled.Replace("Math.min(ratio, 100)","ratio"),
            "a percentage and progress bar use the same scale after review");
        Check(WebAppCheck.Fix(percent.Replace("progress","input"))==null &&
            WebAppCheck.Fix(percent.Replace("id='done'","id='other'"))==null &&
            WebAppCheck.Fix(percent.Replace("bar.max","other.max"))==null &&
            WebAppCheck.Fix(percent.Replace("max = limit","max = another"))==null &&
            WebAppCheck.Fix(percent.Replace("Math.min(ratio, 100)","total"))==null &&
            WebAppCheck.Fix(percent.Replace("const ratio","//const ratio"))==null,
            "progress checks skip different targets, non-progress fields, raw counts and comments");
    }
}
