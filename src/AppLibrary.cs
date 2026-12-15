using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Suggestions only. Never start a process, connect to a server or import
    // permissions when looking for apps. A saved setup always takes precedence.
    internal static class AppDiscovery
    {
        static void AddManifest(Dictionary<string,string> found,string name,FileInfo file)
        {
            try {
                if (!file.Exists || file.Length>16384 || (file.Attributes&FileAttributes.ReparsePoint)!=0 ||
                    found.ContainsKey(name) || AppGuide.Mentions(name,AppGuide.Social) ||
                    name.Equals("Microsoft Learn",StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("OpenAI Docs",StringComparison.OrdinalIgnoreCase)) return;
                var app=AppProfile.Parse(name,File.ReadAllText(file.FullName));
                if (app.Setup.StartsWith("{")) found.Add(app.Name,app.Setup);
            } catch (Exception) { } // Ignore invalid or unavailable suggestions.
        }

        internal static Dictionary<string,string> Find(IEnumerable<string> roots,string folder)
        {
            var found=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots) {
                if (string.IsNullOrEmpty(root)) continue;
                string exe=Path.Combine(root,"socialstream","socialstream.exe");
                if (File.Exists(exe) && !found.ContainsKey(AppGuide.Social))
                    found[AppGuide.Social]=Json.Write(new {mcpServers=new {social=new {
                        command=exe,args=new[]{"--ssapp-mcp"},env=new {SSAPP_CONTROL_URL="http://127.0.0.1:17777"}
                    }}});
                if (!Directory.Exists(root)) continue;
                try {
                    foreach (var dir in new DirectoryInfo(root).EnumerateDirectories().Take(256))
                        if ((dir.Attributes&FileAttributes.ReparsePoint)==0)
                            AddManifest(found,dir.Name,new FileInfo(Path.Combine(dir.FullName,"arcane-mcp.json")));
                } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            if (!Directory.Exists(folder)) return found;
            try {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.json").Take(40)) {
                    AddManifest(found,Path.GetFileNameWithoutExtension(file.Name),file);
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return found;
        }

        internal static Dictionary<string,string> Installed() => Find(new[]{
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        },Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Arcane Apps"));
    }

    internal sealed class AppStep
    {
        internal AppProfile App;
        internal string Request;

        // Only the user's words can add steps. Results are never fed to a picker.
        internal static List<AppStep> Parse(string prompt,IEnumerable<AppProfile> apps)
        {
            var steps=new List<AppStep>();
            foreach (string part in Regex.Split(prompt,@"(?i)(?:\b(?:and\s+)?then\b|;|\band\b(?=\s+(?:check|ask|use|list|show|get)\b))\s*")) {
                var matches=apps.Where(a=>AppGuide.Mentions(part,a.Name)).ToArray();
                if (matches.Length>1) throw new ArgumentException("Separate the apps with “then”, one request per app.");
                if (matches.Length==1) steps.Add(new AppStep {App=matches[0],Request=part});
                else if (steps.Count!=0) {
                    var previous=steps.Last();
                    if (previous.App.Name==AppGuide.Social && AppGuide.Quick(part)!=null &&
                        Regex.IsMatch(part,@"(?i)^(?:check|list|show|get)\b"))
                        steps.Add(new AppStep {App=previous.App,Request=part});
                    else previous.Request+=" "+part;
                }
                if (steps.Count>3) throw new ArgumentException("Ask for up to three app actions at once.");
            }
            return steps;
        }

        internal static bool ReadAloud(string text) =>
            Regex.IsMatch(text,@"(?i)(?:^|[,;.]\s*|\b(?:and|then)\s+)(?:please\s+)?read\s+(?:(?:it|them|this|that|the (?:answer|reply|summary|questions|results))\s+)?(?:aloud|out loud)[.!?]?\s*$");

        internal static string SearchTool(AppProfile app)
        {
            if (app.Name=="Microsoft Learn" && app.Url?.AbsoluteUri=="https://learn.microsoft.com/api/mcp") return "microsoft_docs_search";
            if (app.Name=="OpenAI Docs" && app.Url?.AbsoluteUri=="https://developers.openai.com/mcp") return "search_openai_docs";
            return null;
        }

        internal string SearchQuery()
        {
            if (SearchTool(App)==null) return null;
            var match=Regex.Match(Request,@"(?i)^(?:please\s+)?(?:ask|search|check|use)\s+"+Regex.Escape(App.Name)+
                @"\s+(?:(?:about|for|to find)\s+)?([^\r\n]{1,240})$");
            return match.Success && match.Groups[1].Value.Trim().Length>0 ? match.Groups[1].Value.Trim() : null;
        }

        internal bool Trusted(string quick,object tool,bool local)
        {
            // No model-proposed action or argument can take this path.
            if (!local || !App.TrustedReads || quick==null) return false;
            if (quick==SearchTool(App) && SearchQuery()!=null) return ReadOnly(tool,true);
            return App.Name==AppGuide.Social && App.Program!=null && quick==AppGuide.Quick(Request) && ReadOnly(tool);
        }

        internal static bool ReadOnly(object tool,bool search=false)
        {
            var hints=Json.Get(tool,"annotations");
            var schema=Json.Get(tool,"inputSchema");
            if (search && Json.Get(Json.Get(schema,"properties"),"query")==null) return false;
            return Equals(Json.Get(hints,"readOnlyHint"),true) && !Json.Flag(hints,"destructiveHint") &&
                !Json.Flag(hints,"openWorldHint") && !(Json.Get(schema,"required") is object[] required &&
                required.Any(r=>!search || !Equals(r,"query")));
        }
    }

    internal sealed partial class ChatWindow
    {
        void LoadApps()
        {
            if (!File.Exists(AppPath)) return;
            try {
                foreach (var pair in PrivateFile.Read(AppPath)) {
                    // The original format was a map of name to setup string.
                    string setup=pair.Value as string ?? Json.Str(pair.Value,"setup");
                    if (setup==null) continue;
                    profiles[pair.Key]=setup;
                    if (!Json.Flag(pair.Value,"remember")) continue;
                    try {
                        var app=AppProfile.Parse(pair.Key,setup);
                        app.Remember=true;
                        app.TrustedReads=Json.Flag(pair.Value,"reads");
                        EnableApp(app);
                    } catch (Exception) { Notice("Check the saved setup for "+pair.Key+" in Apps."); }
                }
            } catch (Exception) { Notice("Couldn’t load saved app settings. Set up Apps again."); }
        }

        internal void SaveApp(string name,AppProfile app,bool forget=false)
        {
            var next=new Dictionary<string,string>(profiles,StringComparer.OrdinalIgnoreCase);
            if (forget) next.Remove(name);
            else if (app!=null) next[name]=app.Setup;
            var records=next.ToDictionary(p=>p.Key,p=>{
                var active=name.Equals(p.Key,StringComparison.OrdinalIgnoreCase) ? app : enabledApps.Find(a=>a.Name==p.Key);
                bool remember=active?.Remember==true && active.Setup==p.Value;
                return new {setup=p.Value,remember,reads=remember && active.TrustedReads};
            });
            PrivateFile.Write(AppPath,records);
            if (name==AppGuide.Social) StopQuestions();
            enabledApps.RemoveAll(a=>a.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if (forget) profiles.Remove(name);
            else if (app!=null) {
                profiles[name]=app.Setup;
                EnableApp(app);
            }
            AppCount();
        }

        void AppCount() => Button("Apps").Content=enabledApps.Count==0 ? "Apps" : "Apps · "+enabledApps.Count;
    }
}
