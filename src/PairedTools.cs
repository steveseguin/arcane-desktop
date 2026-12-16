using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Only named, already verified peers. The model cannot choose an
        // adapter, a room, a path, the local model, or grant a permission.
        async Task<object> PairedTool(string name,object args,CancellationToken token)
        {
            var path=Path.ChangeExtension(settings.ServicePath,".agents");
            if (!File.Exists(path)) return McpTools.Failure("not_connected","Open Apps → Agents and pair a computer first.");
            var inbox=new AgentInbox(path);
            inbox.Configure(inbox.Node,inbox.Adapter,inbox.Folder);
            await inbox.Sync(Array.Empty<string>(),null,token);
            object view=await inbox.Work(new {type="refresh"},token);
            string Get(object item,string key) => Json.Str(item,key);
            string Arg(string key) => Get(args,key);
            object[] Jobs() => (object[])Json.Get(view,"jobs");
            object[] pairs=((object[])Json.Get(view,"pairs")).Where(p=>Get(p,"phase")=="paired").ToArray();
            bool Known(string id) => pairs.Any(p=>Get(p,"id")==id);
            if (name=="arcane_agent_list")
                return McpTools.Success(new {pairs=pairs.Select(p=>new {
                    pair=Get(p,"id"),peer=Get(p,"peer"),label=Get(p,"label"),model=Get(p,"model"),
                    online=Json.Flag(p,"online"),review=Json.Flag(p,"team")
                }).ToArray()});
            string job=Arg("job");
            object action=null;
            if (name=="arcane_agent_assign") {
                string pair=Arg("pair"),reviewer=Arg("reviewer");
                if (!Known(pair) || (reviewer!=null && (!Known(reviewer) || reviewer==pair)))
                    return McpTools.Failure("unknown_pair","Check agent_list for the current pair IDs.");
                action=new {type=reviewer==null ? "send":"team",pair,reviewer,text=Arg("text")};
            }
            if (name=="arcane_agent_reply") {
                var j=Jobs().FirstOrDefault(x=>Get(x,"job")==job && Json.Flag(x,"incoming") && !Json.Flag(x,"ended") &&
                    (Get(x,"status")=="accepted" || Get(x,"status")=="running") && Known(Get(x,"pair")));
                if (j==null) return McpTools.Failure("not_accepted","A person must accept this request in Paired work.");
                action=new {type="finish",job,pair=Get(j,"pair"),seq=Json.Get(j,"seq"),
                    project=Get(j,"project"),digest=Get(j,"digest"),text=Arg("text")};
            }
            if (action!=null) {
                view=await inbox.Work(action,token);
                if (!Json.Flag(view,"applied")) return McpTools.Failure("changed","Refresh jobs and check the pairing before trying again.");
                if (job==null) job=Get(Jobs().First(),"job");
            }
            // A pending or declined request is private until a person approves it.
            var jobs=Jobs().Where(j=>(job==null || Get(j,"job")==job) && Known(Get(j,"pair")) &&
                (!Json.Flag(j,"incoming") || new[]{"accepted","running","finished"}.Contains(Get(j,"status"))));
            return McpTools.Success(new {warning=Get(view,"warning"),jobs=jobs.Select(j=>new {
                job=Get(j,"job"),pair=Get(j,"pair"),incoming=Json.Flag(j,"incoming"),peer=Get(j,"peer"),
                status=Get(j,"status"),role=Get(j,"role"),text=Get(j,"prompt"),result=Get(j,"result")
            }).ToArray()});
        }
    }
}
