using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Suggestions only. Never start a process, connect to a server or import
    // permissions when looking for apps. A saved setup always takes precedence.
    internal static class AppDiscovery
    {
        internal static Dictionary<string,string> Find(IEnumerable<string> roots,string folder)
        {
            var found=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots) {
                if (string.IsNullOrEmpty(root)) continue;
                string exe=Path.Combine(root,"socialstream","socialstream.exe");
                if (!File.Exists(exe)) continue;
                found[AppGuide.Social]=Json.Write(new {mcpServers=new {social=new {
                    command=exe,args=new[]{"--ssapp-mcp"},env=new {SSAPP_CONTROL_URL="http://127.0.0.1:17777"}
                }}});
                break;
            }
            if (!Directory.Exists(folder)) return found;
            try {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.json").Take(40)) {
                    try {
                        if (file.Length>16384 || (file.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                        string name=Path.GetFileNameWithoutExtension(file.Name);
                        var app=AppProfile.Parse(name,File.ReadAllText(file.FullName));
                        if (app.Setup.StartsWith("{") && !found.ContainsKey(name)) found.Add(name,app.Setup);
                    } catch (Exception) { } // An invalid or unavailable suggestion should not block setup.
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

        internal bool Trusted(string quick,object tool,bool local)
        {
            // No model-proposed action or argument can take this path.
            if (!local || !App.TrustedReads || App.Name!=AppGuide.Social || App.Program==null ||
                quick==null || quick!=AppGuide.Quick(Request)) return false;
            var hints=Json.Get(tool,"annotations");
            return Json.Flag(hints,"readOnlyHint") && !Json.Flag(hints,"destructiveHint") &&
                !Json.Flag(hints,"openWorldHint") && !(Json.Get(Json.Get(tool,"inputSchema"),"required") is object[] required && required.Length>0);
        }
    }

    internal sealed partial class ChatWindow
    {
        void LoadApps()
        {
            if (!File.Exists(AppPath)) return;
            try {
                var data=ProtectedData.Unprotect(File.ReadAllBytes(AppPath),null,DataProtectionScope.CurrentUser);
                foreach (var pair in Json.Map(Json.Read(Encoding.UTF8.GetString(data)))) {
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
            var data=Encoding.UTF8.GetBytes(Json.Write(records));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(AppPath)));
            string temp=AppPath+"."+Guid.NewGuid().ToString("N");
            try {
                File.WriteAllBytes(temp,ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
                if (File.Exists(AppPath)) File.Replace(temp,AppPath,null);
                else File.Move(temp,AppPath);
            } finally { File.Delete(temp); }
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
