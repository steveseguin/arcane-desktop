using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ArcaneDesktop;

internal static partial class Smoke
{
    static void RemoveMcpFixture(string file, string servicePath)
    {
        File.Delete(file);
        File.Delete(servicePath);
        // Use the original per-test path even if the chat changed its settings.
        string root=Path.ChangeExtension(file,"files");
        if (Directory.Exists(root)) Directory.Delete(root,true);
    }

    static async Task McpHost(string[] args)
    {
        string file=Path.GetFullPath(Path.Combine("build","mcp-"+Guid.NewGuid()+".txt"));
        var settings=new Preferences(file,@"Software\ArcaneNoInstallTest"){CreationsRoot=Path.ChangeExtension(file,"files")};
        if (args.Length>1) settings.Engine=args[1];
        new ServiceOptions {Mcp=true,McpControl=true,McpWorkspace=true}.Save(settings.ServicePath);
        var chat=new ChatWindow(settings);
        try {
            chat.StartServices(false);
            if (args.Length>2) await chat.OpenModel(args[2]);
            if (((TextBlock)chat.Window.FindName("McpState")).Text.StartsWith("Off")) throw new Exception("MCP already active or unavailable");
            Console.WriteLine("READY");
            await Task.Run(()=>Console.ReadLine());
        } finally {
            chat.Window.Close();
            RemoveMcpFixture(file,settings.ServicePath);
        }
    }

    static async Task CheckMcp()
    {
        string file=Path.GetFullPath(Path.Combine("build","mcp-"+Guid.NewGuid()+".txt"));
        var settings=new Preferences(file,@"Software\ArcaneNoInstallTest"){CreationsRoot=Path.ChangeExtension(file,"files")};
        string pipe="Arcane.Test."+Guid.NewGuid().ToString("N");
        var chat=new ChatWindow(settings) {AutomationPipe=pipe};
        var token=CancellationToken.None;
        object Args(object o) => Json.Read(Json.Write(o ?? new {}));
        async Task<object> Call(string name,object args=null) =>
            await McpPipe.Call(pipe,new {name="arcane_"+name,arguments=args ?? new {}},token);
        object Data(object response) => Json.Get(response,"structuredContent");
        bool Failed(object response) => Json.Flag(response,"isError");
        async Task<object> Run(string name,object args=null) {
            var response=await Call(name,args);
            if (Failed(response)) throw new Exception(name+" "+Json.Write(Data(response)));
            return Data(response);
        }
        void Enable(bool on,bool workspace=false,bool control=false,bool remote=false) {
            chat.ServicesPanel(true);
            void Toggle(string key,bool value) => ((CheckBox)chat.Window.FindName(key)).IsChecked=value;
            Toggle("Mcp",on);Toggle("McpWorkspace",workspace);Toggle("McpControl",control);Toggle("McpServer",remote);
            ((Button)chat.Window.FindName("SaveServices")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ServicesPanel(false);
        }
        try {
            var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var finish=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var probe=new McpPipe(pipe,(_,args,ct)=>{entered.TrySetResult(true); return finish.Task;})) {
                var firstCall=Call("list_chats");
                await entered.Task;
                try {
                    Check(Json.Str(Data(await Call("list_chats")),"code")=="busy","MCP blocks overlapping work");
                } finally { finish.SetResult(new {ready=true}); }
                Check(Json.Flag(await firstCall,"ready"),"original MCP call finished");
                for (int i=0;i<64;i++)
                    if (!Json.Flag(await Call("list_chats"),"ready")) throw new Exception("Sequential MCP call reported busy");
                Check(true,"MCP accepts 64 immediate sequential calls");
            }
            Check(Failed(Args(await chat.McpCall("arcane_get_status",Args(null),token))),"MCP starts disabled");
            var setup=Json.Get(Json.Get(Json.Read(ChatWindow.McpSetup()),"mcpServers"),"arcane");
            Check(Json.Str(setup,"command")==typeof(Smoke).Assembly.Location && ((object[])Json.Get(setup,"args")).Single().Equals("--arcane-mcp"),
                "setup uses the packaged binary and no secret");
            var app=AppProfile.Parse("Desktop",Json.Write(new {mcpServers=new {test=new {command=typeof(Smoke).Assembly.Location,args=new[]{"--mcp-test-adapter",pipe}}}}));
            using (var client=new AppConnection(app)) {
                await Task.Run(()=>client.Discover(token));
                Check(client.Tools.Count==McpTools.Catalog.Count && client.Tools.Count>=30,"stdio lists the full catalog while Desktop is offline");
                Enable(true);
                var caps=Json.Read(await Task.Run(()=>client.Call("arcane_get_capabilities",Args(null),token)));
                Check(!Json.Flag(caps,"workspace") && !Json.Flag(caps,"control") && chat.api==null,"same adapter connects later without the browser API");
            }
            Check(Failed(await Call("list_chats")) && Failed(await Call("new_chat")) && Failed(await Call("list_creations")),
                "base MCP access cannot read or change the workspace");
            Enable(true,false,true);
            Check(Failed(await Call("get_draft")) && Failed(await Call("save_creation",new {title="note",format="txt",text="test"})),
                "control alone grants no private file access");
            await Run("set_draft",new {text="my café"});
            Check(Failed(await Call("set_draft",new {text="replacement"})) && chat.Prompt.Text=="my café","never replace a live draft");
            Enable(true,true,true);
            Check(Failed(await Call("agent_list")) && Failed(await Call("agent_jobs")) &&
                Failed(await Call("agent_assign",new {pair="desk",text="hello"})),
                "workspace and control cannot enable paired tasks");
            var first=Json.Str(await Run("get_status"),"chat");
            await Run("new_chat");
            await Run("select_chat",new {id=first});
            Check(Json.Str(await Run("get_draft"),"text")=="my café","chat IDs restore the correct draft");
            chat.Prompt.Clear();
            chat.History.Add(new Turn("user","hi"));
            chat.History.Add(new Turn("assistant","visible"){Reasoning="hidden"});
            var copy=await Run("branch_chat");
            var history=Json.Write(await Run("get_chat"));
            Check(Json.Str(copy,"id")!=first && history.Contains("visible") && !history.Contains("hidden"),"branch and read visible chat only");
            var calendar=Json.Str(await Run("create_project",new {request="Make a calendar for May 2027"}),"file");
            var changed=Json.Str(await Run("create_project",new {request="Add recital on the 12th",previous=calendar}),"file");
            Check(calendar!=changed && Json.Str(await Run("read_creation",new {file=changed}),"text").Contains("recital"),
                "project revision creates a separate visible version");
            Check(Failed(await Call("read_creation",new {file=@"..\settings.txt"})),"reject paths outside recent Creations");
            var doc=Json.Str(await Run("save_creation",new {title="Notes",format="md",text="Hello"}),"file");
            Check(Json.Str(await Run("read_creation",new {file=doc}),"text")=="Hello","write and read a document within Creations");
            var fork=await Run("continue_creation",new {file=doc});
            Check(Json.Str(fork,"file")!=doc && chat.History.Last().Text=="Hello","continue a document in a new conversation");
            var files=new Creations(settings.CreationsRoot);
            string script=files.SaveScript(Path.GetDirectoryName(doc),"```python\nprint(1)\n```",".py","Write a Python script");
            chat.History.Add(new Turn("user","Save a script"));
            chat.History.Add(new Turn("assistant","Saved"){Creation=script});
            var before=files.Recent(true).Count();
            Check(Failed(await Call("copy_creation",new {file=script})) && Failed(await Call("branch_chat")) &&
                files.Recent(true).Count()==before,"MCP cannot duplicate a script through a file or chat copy");
            Check(Json.Get(await Run("branch_chat",new {through=1}),"turns") is int n && n==2,
                "MCP can copy earlier turns without a linked script");
            var pixel=Convert.ToBase64String(TestImage(new Features{Images=true},160).Data);
            var savedImage=Json.Str(await Run("save_image",new {title="red",image=pixel,beside=doc}),"file");
            var parts=Json.Get(await Call("read_creation",new {file=savedImage}),"content") as object[];
            Check(Json.Str(parts.Last(),"type")=="image" && Json.Str(parts.Last(),"data")==pixel,"MCP image content round trip");
            var fixture=new Fixture();
            var server=new ArcaneServer("http://127.0.0.1:8001",fixture);
            await server.Connect(token);
            chat.SwitchServer(server);
            Check(Failed(await Call("generate",new {prompt="Hello"})) && fixture.Request==null,"server inference requires separate access");
            Enable(true,true,true,true);
            chat.Prompt.Text="draft";
            Check(Json.Str(await Run("generate",new {prompt="hello"}),"text")=="Ready" && chat.History.Count==0 && chat.Prompt.Text=="draft",
                "isolated server call leaves draft and history intact");
            Check(Failed(await Call("send_message",new {prompt="hi"})),"sending refuses a nonempty composer");
            chat.Prompt.Clear();
            Check(Json.Str(await Run("send_message",new {prompt="hello"}),"text")=="Ready" && chat.History.Count==2,
                "visible chat receives an explicitly requested turn");
            fixture.LengthLimit=true;
            await Run("set_chat_options",new {limit=128});
            var limited=await Call("send_message",new {prompt="Name a color."});
            Check(Failed(limited) && Json.Str(Data(limited),"message").Contains("128 tokens") && chat.History.Last().Text=="Ready",
                "MCP explains a reply cutoff without discarding the partial answer");
            Snapshot(chat.Window,"reply-limit",844,580);
            var messages=(StackPanel)chat.Window.FindName("Messages");
            var last=(StackPanel)((Border)messages.Children[messages.Children.Count-1]).Child;
            var change=last.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<Button>())
                .Single(b=>Equals(b.Content,"Change limit"));
            change.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Grid)chat.Window.FindName("OptionsOverlay")).Visibility==Visibility.Visible &&
                (int)((ComboBox)chat.Window.FindName("Budget")).SelectedItem==128,"cutoff offers the current reply limit in chat options");
            ((Button)chat.Window.FindName("CloseOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Enable(false);
            Check(!ServiceOptions.Read(settings.ServicePath).Mcp,"disable persists immediately");
            try { await Call("get_status");throw new Exception("MCP still listening"); }
            catch (TimeoutException) {Check(true,"disabling closes the local pipe");}
        } finally {
            chat.Window.Close();
            RemoveMcpFixture(file,settings.ServicePath);
        }
    }
}
