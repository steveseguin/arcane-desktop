using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        McpPipe mcp;
        internal string AutomationPipe {get;set;}
        CancellationTokenSource mcpWork;
        readonly ConditionalWeakTable<List<Turn>,string> mcpChats=new ConditionalWeakTable<List<Turn>,string>();
        readonly Dictionary<string,string> mcpModels=new Dictionary<string,string>();
        string McpId(List<Turn> chat) => mcpChats.GetValue(chat,_=>Guid.NewGuid().ToString("N"));
        string McpPanel => PanelOpen("VoiceOverlay") ? "voice" : PanelOpen("CameraOverlay") ? "camera" :
            PanelOpen("ServicesPanel") ? "services" : PanelOpen("OptionsOverlay") ? "options" :
            PanelOpen("Overlay") ? "settings" : PanelOpen("ServerOverlay") ? "server" :
            Editing ? "dialog" : InLibrary ? "models" : InGallery ? "creations" : "chat";

        internal static string McpSetup() => Json.Write(new {mcpServers=new {arcane=new {
            command=Assembly.GetExecutingAssembly().Location,args=new[]{"--arcane-mcp"}
        }}});

        void ConfigureMcp(bool start)
        {
            if (!start) {
                mcp?.Dispose();
                mcp=null;
                mcpModels.Clear();
                return;
            }
            if (mcp==null) mcp=new McpPipe(AutomationPipe ?? McpPipe.Name,(name,args,token)=>
                Window.Dispatcher.InvokeAsync(()=>McpCall(name,args,token)).Task.Unwrap());
        }

        bool Permitted(McpTools.Tool tool) =>
            (!tool.Paired || services.McpAgents) &&
            services.Mcp && (!tool.Read || services.McpWorkspace) && (!tool.Control || services.McpControl) &&
            (server==null || services.McpServer || (tool.Name!="arcane_generate" && tool.Name!="arcane_send_message"));

        internal async Task<object> McpCall(string name,object args,CancellationToken token)
        {
            CancellationTokenSource operation=null;
            try {
                token.ThrowIfCancellationRequested();
                var tool=McpTools.Validate(name,args);
                if (closing || !Permitted(tool))
                    return McpTools.Failure("permission_denied","Check the permissions in Arcane Desktop under Advanced \u2192 Local services \u2192 MCP.");
                if (name=="arcane_get_capabilities") return McpTools.Success(new {
                    version=McpTools.Version,workspace=services.McpWorkspace,control=services.McpControl,paired_tasks=services.McpAgents,
                    connected_server_allowed=services.McpServer,images=Caps.Images,audio=Caps.Audio,video=Caps.Video,
                    thinking=Caps.Thinking,sampling=Caps.Sampling,json=Caps.Json,context=Caps.Context,
                    permitted_tools=McpTools.Catalog.Values.Where(Permitted).Select(t=>t.Name).ToArray()
                });
                if (name=="arcane_get_status") return McpTools.Success(new {
                    model=server?.Model ?? Path.GetFileName(model),source=server==null ? "local" : server.Compatible ? "compatible" : "arcane-server",
                    loaded=server!=null || Engine?.Alive==true,busy=Busy,mcp_busy=mcpWork!=null,
                    companion,panel=McpPanel,visible=Window.IsVisible,browser_api=api!=null,voice_chat=voiceStop!=null,sharing=Guiding,
                    microphone_available=Microphone.HasInput,speakers_available=Microphone.HasOutput,
                    chat=services.McpWorkspace && workspace==null ? McpId(History) : null
                });
                if (name=="arcane_cancel") {
                    var active=mcpWork;
                    bool requested=active!=null;
                    try { active?.Cancel(); } catch (ObjectDisposedException) { }
                    return McpTools.Success(new {requested});
                }
                if (workspace!=null && (tool.Control || tool.Read))
                    return McpTools.Failure("busy","Leave the named project in Desktop before using workspace tools.");
                if (mcpWork!=null || Busy || installing || Window.OwnedWindows.Count>0 ||
                    (Editing && !(PanelOpen("ServicesPanel") && !tool.Control)))
                    return McpTools.Failure("busy","Desktop is busy. Finish the current action or close the open dialog.");
                operation=mcpWork=CancellationTokenSource.CreateLinkedTokenSource(token);
                var result=await ExecuteMcp(name,args,operation.Token);
                operation.Token.ThrowIfCancellationRequested();
                if (!Permitted(tool)) return McpTools.Failure("permission_denied","Access changed before the request completed.");
                return result;
            } catch (Exception) when (token.IsCancellationRequested || operation?.IsCancellationRequested==true) {
                return McpTools.Failure("cancelled","Request cancelled. Check current state before repeating an action.");
            } catch (ContextFullException) { return McpTools.Failure("context_full","Shorten the input or increase the context."); }
            catch (ArgumentException ex) { return McpTools.Failure("invalid_input",ex.Message); }
            catch (ServiceError ex) { return McpTools.Failure(ex.Code,ex.Message); }
            catch (Exception) { return McpTools.Failure("unavailable","Action unavailable. Check the model, file or device in Arcane Desktop."); }
            finally {
                if (operation!=null) { mcpWork=null; operation.Dispose(); }
            }
        }

        async Task<object> ExecuteMcp(string name,object args,CancellationToken token)
        {
            string Text(string key) => Json.Str(args,key);
            int Number(string key,int fallback) => (int)(Json.Get(args,key) ?? fallback);
            object Ok(object value) => McpTools.Success(value);
            string id=Text("id");
            IEnumerable<List<Turn>> OpenChats() => new[]{History}.Concat(chats.Where(c=>c!=History));
            List<Turn> Chat() => id==null ? History : OpenChats().FirstOrDefault(c=>McpId(c)==id)
                ?? throw new ArgumentException("List chats again. That chat is no longer open.");
            string FileId(string key) {
                string requested=Text(key);
                if (requested==null) return null;
                if (!creations.Recent().Contains(requested)) throw new ArgumentException("Choose a recent file listed by Arcane.");
                return requested;
            }
            switch (name) {
                case "arcane_get_hardware":
                    var devices=await Task.Run(Hardware.Discover,token);
                    return Ok(new {adapters=devices.Select(d=>new {name=d.Name,driver=d.Driver,b70=d.B70}).ToArray(),
                        edition=settings.Edition,active=Engine?.Device,advice=Hardware.Guide(devices,settings.Edition)});
                case "arcane_list_models":
                    if (server!=null) return Ok(new {selected=server.Model,models=server.Models.Length>0 ? server.Models : new[]{server.Model}});
                    var target=settings.ModelTarget;
                    var local=await Task.Run(()=>Gguf.Find(Gguf.Roots()).Select(p=>new Local(p,target)).ToList(),token);
                    token.ThrowIfCancellationRequested();
                    if (model!=null && !local.Any(i=>i.Path==model)) local.Insert(0,new Local(model,target));
                    var models=new List<object>();
                    foreach (var entry in local.Take(100)) {
                        var key=mcpModels.FirstOrDefault(p=>p.Value==entry.Path).Key ?? Guid.NewGuid().ToString("N");
                        mcpModels[key]=entry.Path;
                        models.Add(new {id=key,name=Path.GetFileName(entry.Path),bytes=entry.Length,review=entry.Warning,selected=entry.Path==model});
                    }
                    return Ok(new {models});
                case "arcane_load_model":
                    if (server!=null || !Preferences.IsEngine(settings.Engine)) throw new ArgumentException("Select a local Arcane engine first.");
                    if (!mcpModels.TryGetValue(id,out var path) || !File.Exists(path)) throw new ArgumentException("List models and choose a current ID.");
                    await OpenModel(path,token);
                    if (model!=path || Engine?.Alive!=true) return McpTools.Failure("load_failed","Review this model in Desktop.");
                    return Ok(new {loaded=Path.GetFileName(model),device=Engine.Device,context=Caps.Context});
                case "arcane_unload_model":
                    if (server!=null) throw new ArgumentException("This is a server connection.");
                    Unload(); browserModel=null; model=null; Refresh();
                    return Ok(new {unloaded=true});
                case "arcane_generate":
                    return await McpGenerate(args,token);
                case "arcane_get_chat_options":
                    return Ok(new {limit=sessionLimit,thinking=Options.Thinking,temperature=Options.Temperature,
                        input=Options.Input,format=Options.Format,top_p=Options.TopP,top_k=Options.TopK,resume=Options.Resume});
                case "arcane_set_chat_options":
                    var next=Options.Copy();
                    int budget=Number("limit",sessionLimit);
                    if (!Preferences.Limits.Contains(budget)) throw new ArgumentException("Choose a supported reply limit from 128, 256, 512, 1024, 2048, 4096 or 8192.");
                    if (Text("thinking")!=null) next.Thinking=Text("thinking");
                    if (Json.Get(args,"temperature") is object temp) next.Temperature=Convert.ToDouble(temp);
                    next.Validate(Caps);
                    Options=next;sessionLimit=budget;Refresh();
                    return Ok(new {limit=budget,thinking=next.Thinking,temperature=next.Temperature});
                case "arcane_list_chats":
                    return Ok(new {chats=OpenChats().Take(100).Select(c=>new {id=McpId(c),active=c==History,
                        title=SafePrefix(ChatName(c),100),turns=c.Count}).ToArray()});
                case "arcane_get_chat":
                    var chat=Chat();
                    int offset=Number("offset",0);
                    return Ok(new {id=McpId(chat),total=chat.Count,turns=chat.Skip(offset).Take(Number("limit",20))
                        .Select((t,i)=>new {index=offset+i,role=t.Role,text=SafePrefix(t.Text,8192),
                            truncated=t.Text.Length>8192,creation=t.Creation,attachments=t.Files.Count}).ToArray()});
                case "arcane_new_chat":
                    SelectChat(new List<Turn>());
                    return Ok(new {id=McpId(History)});
                case "arcane_select_chat":
                    var selected=Chat();
                    if (selected!=History) SelectChat(selected);
                    return Ok(new {id=McpId(History)});
                case "arcane_branch_chat":
                    int through=Number("through",History.Count-1);
                    if (server!=null || through<0 || through>=History.Count || History.Take(through+1).Any(t=>t.Calls.Count!=0 || t.Role=="tool"))
                        throw new ArgumentException("Choose a local conversation and a valid turn without pending tools.");
                    // A branch copies every linked file. Check the whole range before creating a folder.
                    if (History.Take(through+1).Any(t=>Creations.IsScript(Path.GetExtension(t.Creation))))
                        throw new ArgumentException("Copy chats containing saved scripts in Desktop, or choose an earlier turn.");
                    var original=History;
                    Branch(History[through]);
                    if (History==original) throw new IOException();
                    return Ok(new {id=McpId(History),turns=History.Count});
                case "arcane_get_draft":
                    return Ok(new {text=Prompt.Text,attachments=pending.Select(f=>f.Name).ToArray()});
                case "arcane_set_draft":
                    if (Prompt.Text.Length!=0 && !Json.Flag(args,"append")) throw new ArgumentException("A draft is already open. Append or start a new chat.");
                    var draft=Prompt.Text+Text("text");
                    if (draft.Length>Prompt.MaxLength) throw new ArgumentException("Draft too long.");
                    ShowLibrary(false);Draft(draft);
                    return Ok(new {inserted=true});
                case "arcane_attach_image":
                    AddFiles(new[]{McpImage(Text("image"))});
                    return Ok(new {attached=true});
                case "arcane_send_message":
                    if (!AppsAllowed || pending.Count!=0 || Prompt.Text.Length>0 || History.LastOrDefault()?.Calls.Count>0)
                        throw new ArgumentException("Use regular chat with an empty draft and no pending tools.");
                    if (model==null && server==null) throw new ArgumentException("Load a chat model first.");
                    int count=History.Count;
                    ShowLibrary(false);
                    await Run(Text("prompt"),allowApps:false,external:token);
                    if (History.Count==count+2 && History.Last().HitReplyLimit>0)
                        return McpTools.Failure("incomplete","Reply limit reached ("+History.Last().HitReplyLimit+
                            " tokens). Check arcane_get_chat for partial output. Ask for a shorter answer or increase the reply limit.");
                    if (History.Count!=count+2 || History.Last().Notice!=null || History.Last().Calls.Count!=0)
                        return McpTools.Failure("incomplete","Review the last response in Desktop before trying again.");
                    return Ok(new {id=McpId(History),text=History.Last().Text});
                case "arcane_list_creations":
                    return Ok(new {files=creations.Recent().ToArray()});
                case "arcane_read_creation":
                    string file=FileId("file");
                    string ext=Path.GetExtension(file).ToLowerInvariant();
                    if (new[]{".html",".md",".txt",".obj",".scad"}.Contains(ext)) {
                        byte[] textBytes=creations.Read(file,524288);
                        return Ok(new {file,text=new UTF8Encoding(false,true).GetString(textBytes)});
                    }
                    byte[] bytes=creations.Read(file,3*1024*1024);
                    if (ext==".wav") return McpAudio(bytes);
                    if (!new[]{".jpeg",".jpg",".png",".webp"}.Contains(ext)) throw new ArgumentException("Choose a text document, picture or WAV.");
                    return McpTools.Success(new {file,bytes=bytes.Length},new {type="image",mimeType="image/"+(ext==".jpg" ? "jpeg" : ext.Substring(1)),data=Convert.ToBase64String(bytes)});
                case "arcane_save_creation":
                    return Ok(new {file=creations.Save(Path.GetDirectoryName(FileId("beside")),Text("title"),"."+Text("format"),Encoding.UTF8.GetBytes(Text("text")))});
                case "arcane_copy_creation": return Ok(new {file=creations.Copy(FileId("file"))});
                case "arcane_continue_creation":
                    var project=FileId("file");
                    if (server!=null || !new[]{".html",".md",".txt",".obj",".scad"}.Contains(Path.GetExtension(project).ToLowerInvariant()))
                        throw new ArgumentException("Choose a text project in local mode.");
                    var before=History;
                    ContinueFile(project);
                    if (History==before) throw new IOException();
                    return Ok(new {id=McpId(History),file=CurrentFile(History)});
                case "arcane_save_image":
                    var picture=McpImage(Text("image"),true);
                    return Ok(new {file=creations.Save(Path.GetDirectoryName(FileId("beside")),Text("title"),Path.GetExtension(picture.Name),picture.Data)});
                case "arcane_create_project":
                    var previous=FileId("previous");
                    var item=Starter.Match(Text("request"),()=>Starter.Read(creations,previous));
                    if (item==null) throw new ArgumentException("Try make a game, make a calendar, or make a printable tray.");
                    return Ok(new {file=item.Save(creations,Path.GetDirectoryName(previous)),kind=item.kind});
                case "arcane_attach_creation":
                    if (server!=null) throw new ArgumentException("Switch to local chat before attaching a creation.");
                    string media=FileId("file");
                    AddFiles(new[]{new Attachment(media,creations.Read(media,Attachment.MaxBytes),Caps)});
                    return Ok(new {attached=true});
                case "arcane_list_voices":
                    return Ok(new {voices=speech.Voices(services.Native).ToArray(),selected=services.Voice,
                        transcription=speech.Whisper.Ready,transcription_models=speech.TranscriptionModels,cohere_languages=Speech.Languages});
                case "arcane_speak":
                case "arcane_save_speech":
                case "arcane_synthesize":
                    var endpoint=services.Native;
                    string voice=Text("voice") ?? services.Voice;
                    if (name!="arcane_speak") {
                        var folder=Path.GetDirectoryName(FileId("beside"));
                        var wav=await Task.Run(()=>speech.Wave(Text("text"),voice,endpoint,token),token);
                        token.ThrowIfCancellationRequested();
                        if (name=="arcane_synthesize") return McpAudio(wav);
                        return Ok(new {file=creations.Save(folder,Text("title"),".wav",wav),bytes=wav.Length});
                    }
                    if (playback!=null) throw new ArgumentException("Audio is already playing.");
                    await Task.Run(()=>SpeakNow(Text("text"),voice,endpoint,token),token);
                    return Ok(new {played=true});
                case "arcane_transcribe":
                    return Ok(new {text=await Task.Run(()=>speech.Transcribe(Convert.FromBase64String(Text("audio")),token,
                        Text("model"),Text("language")),token)});
                case "arcane_list_apps":
                    return Ok(new {apps=profiles.Keys.Select(k=>new {name=k,enabled=enabledApps.Any(a=>a.Name==k)}).ToArray()});
                case "arcane_agent_list":
                case "arcane_agent_assign":
                case "arcane_agent_jobs":
                case "arcane_agent_reply":
                    return await Task.Run(()=>PairedTool(name,args,token),token);
                case "arcane_show_panel":
                    var panel=Text("panel");
                    if (server!=null && (panel=="models" || panel=="creations" || panel=="settings"))
                        throw new ArgumentException("That panel is available in local mode.");
                    Window.Show();Window.WindowState=WindowState.Normal;Window.Activate();
                    FullWindow();ShowLibrary(panel=="models");
                    switch (panel) {
                        case "creations": Gallery();break;
                        case "voice": OpenVoice();break;
                        case "settings": Settings(true);break;
                        case "options": EditOptions(Options,sessionLimit);break;
                        case "speech": case "services":
                            ServicesPanel(true);
                            Get<TabControl>("ServiceTabs").SelectedIndex=panel=="speech" ? 1 : 0;
                            break;
                    }
                    return Ok(new {panel});
                case "arcane_set_companion":
                    if (companion!=Json.Flag(args,"enabled")) { ShowLibrary(false); ToggleCompanion(); }
                    return Ok(new {companion});
                default: throw new ArgumentException("Unsupported tool.");
            }
        }

        static object McpAudio(byte[] wav)
        {
            if (wav.Length>5*1024*1024) throw new ArgumentException("Audio is too large. Use a shorter request.");
            return McpTools.Success(new {bytes=wav.Length},new {type="audio",mimeType="audio/wav",data=Convert.ToBase64String(wav)});
        }

        Attachment McpImage(string value,bool save=false)
        {
            byte[] bytes=Convert.FromBase64String(value);
            bool png=bytes.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10});
            if (!png && !(bytes.Length>2 && bytes[0]==255 && bytes[1]==216 && bytes[2]==255))
                throw new ArgumentException("Use JPEG or PNG image data.");
            return new Attachment(png ? "image.png" : "image.jpg",bytes,save ? new Features{Images=true} : Caps);
        }

        internal static string SafePrefix(string value,int max)
        {
            if (string.IsNullOrEmpty(value) || max<=0) return "";
            if (value.Length<=max) return value;
            int len=max;
            if (char.IsHighSurrogate(value[len-1])) len--;
            return value.Substring(0,len);
        }

        // Isolated calls share the selected engine but never the conversation,
        // draft, system prompt, server session, shortcuts or external tools.
        async Task<object> McpGenerate(object args,CancellationToken token)
        {
            var activeServer=server;
            if (activeServer==null && model==null) throw new ArgumentException("Load a model in Arcane Desktop first.");
            cancel=CancellationTokenSource.CreateLinkedTokenSource(token);
            var ct=cancel.Token;
            var previous=activeServer?.Session;
            try {
                Refresh("MCP request\u2026");
                if (activeServer==null && Engine?.Alive!=true) {
                    Unload();
                    Engine=new Worker(settings.Engine,model,settings.Card,settings.Context,projector);
                    using (ct.Register(Engine.Abort)) await Task.Run(Engine.Load,ct);
                    ct.ThrowIfCancellationRequested();
                    RememberBrowserModel();
                }
                var input=new Turn("user",Json.Str(args,"prompt"));
                if (Json.Str(args,"image") is string picture) input.Files.Add(McpImage(picture));
                var opt=new Generation {SystemPrompt=Json.Str(args,"system") ?? "",Thinking=Json.Str(args,"thinking") ?? (Caps.Thinking ? "Off" : "Auto"),
                    Format=Json.Str(args,"format") ?? "Text"};
                opt.Validate(Caps);
                int limit=(int)(Json.Get(args,"max_tokens") ?? 512);
                var output=new Turn("assistant","");
                var stream=new ReplyStream(output,()=>{});
                int count;
                if (activeServer!=null) {
                    activeServer.Session=null;
                    count=await activeServer.Generate(new[]{input},limit,opt,output,stream.Push,ct);
                } else {
                    using (ct.Register(Engine.Abort))
                        count=await Task.Run(()=>Engine.Generate(new[]{input},limit,s=>stream.Push(s),opt,()=>stream.Push("<think>")),ct);
                }
                ct.ThrowIfCancellationRequested();
                stream.Finish();
                if (string.IsNullOrWhiteSpace(output.Text)) return McpTools.Failure("empty","No visible reply. Check the model and token limit.");
                return McpTools.Success(new {text=output.Text,tokens=count,finish=activeServer==null ? Engine.LimitReason : activeServer.Status});
            } catch (ArgumentException) {throw;}
            catch { if (activeServer==null) Unload(); throw; }
            finally { if (activeServer!=null) activeServer.Session=previous; EndOperation(); }
        }
    }
}
