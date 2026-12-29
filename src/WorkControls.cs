using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal static string WorkStatus(string state,bool incoming,bool worker)
        {
            switch (state) {
                case "waiting": return worker ? "Waiting for worker" : "Awaiting review";
                case "review": return worker ? "Received by worker" : incoming ? "Needs your review" : "Awaiting acceptance";
                case "accepted": return "Accepted";
                case "running": return "In progress";
                case "finished": return "Finished";
                case "failed": return "Failed";
                case "stopped": return "Stopped";
                case "stopping": return "Stop requested";
                default: return "No longer paired";
            }
        }

        Func<Task> PairedWork(AppPages ui,IPairedInbox inbox,StackPanel stack,Dictionary<string,string> drafts,
            Action openTab,Func<bool> hasMessage,ProjectRequest request=null,TimeSpan? interval=null)
        {
            var dialog=ui.Dialog;
            var notice=AppHint(stack,"");
            notice.Name="WorkNotice";
            var content=new StackPanel {Name="WorkContent"};
            var unclaimed=new HashSet<string>();
            string selected=null,reviewer=null,mode="send";
            int formatIndex=0,generation=0;
            var invitations=new Dictionary<string,int>();
            var chats=new Dictionary<string,WorkerChat>();
            var sessions=new StackPanel();
            stack.Children.Add(sessions);
            var check=new System.Windows.Threading.DispatcherTimer {Interval=interval ?? TimeSpan.FromSeconds(2)};
            var pickers=new List<ComboBox>();
            ComboBox Picker(string name,int inset=7,int top=0) {
                var picker=new ComboBox {Name=name,Padding=new Thickness(inset),Margin=new Thickness(0,top,0,0)};
                pickers.Add(picker);
                return picker;
            }
            DateTime lastMail=DateTime.MinValue;
            bool waiting=false;
            long expiry=0;
            DateTime watchUntil=DateTime.UtcNow.AddMinutes(10);
            stack.Unloaded+=(_,e)=>check.Stop();
            stack.Loaded+=(_,e)=>{ if (waiting) check.Start(); };
            void Back() {
                ui.Dialog.SizeToContent=SizeToContent.Height;
                openTab();
            }
            ui.LeaveAgents=()=>{
                bool live=chats.Values.Any(c=>c.HasWork);
                if (dialog.IsLoaded && (live || hasMessage() || drafts.Values.Any(t=>!string.IsNullOrWhiteSpace(t))) &&
                    MessageBox.Show(dialog,live ? "Stop live replies and discard unsent drafts?" : "Discard your unsent text?","Leave Agents",
                        MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return false;
                foreach (var chat in chats.Values.ToArray()) chat.Close();
                check.Stop();
                ui.LeaveAgents=null;
                return true;
            };
            bool manage=false,composeOpen=false,olderOpen=false;
            bool staged=false;
            void WatchForChanges(long by) {
                expiry=waiting ? Math.Min(expiry,by) : by;
                waiting=true;
            }
            string S(object obj,string name) => Json.Str(obj,name);
            string Date(object obj,string name) => DateTimeOffset.FromUnixTimeMilliseconds(
                Convert.ToInt64(Json.Get(obj,name))).LocalDateTime.ToString("g");
            string Name(object pair) => string.IsNullOrEmpty(S(pair,"label")) ? S(pair,"peer") :
                S(pair,"label")+" ("+S(pair,"peer")+")";
            string Options(object pair) => (Json.Flag(pair,"vision") ? " · Live chat with photos" : Json.Flag(pair,"live") ? " · Live chat" : "")+
                (Json.Flag(pair,"team") ? " · Draft and review" : "");
            void Heading(StackPanel panel,string title) => panel.Children.Add(new TextBlock {
                Text=title,TextWrapping=TextWrapping.Wrap,FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,9,0,4)});
            StackPanel Row(StackPanel panel) {
                var row=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
                    Margin=new Thickness(0,6,0,4)};
                panel.Children.Add(row);
                return row;
            }
            TextBox Draft(StackPanel panel,string id,string name,string hint) {
                unclaimed.Remove(id);
                var box=AppField(panel,66);
                box.MaxLength=2000;
                box.Name=name;
                AutomationProperties.SetName(box,hint);
                if (drafts.TryGetValue(id,out var previous)) box.Text=previous;
                box.TextChanged+=(_,e)=>{ if (box.Text.Length==0) drafts.Remove(id); else drafts[id]=box.Text; };
                return box;
            }
            Expander Section(string title,StackPanel body,bool open,Action<bool> remember) {
                var section=new Expander {Header=title,Content=body,IsExpanded=open,Margin=new Thickness(0,6,0,6)};
                section.Expanded+=(_,e)=>{ if (e.OriginalSource==section) remember(true); };
                section.Collapsed+=(_,e)=>{ if (e.OriginalSource==section) remember(false); };
                content.Children.Add(section);
                return section;
            }
            async Task Run(object action,string clear=null,bool reading=false) {
                if (ui.Busy) return;
                ui.Busy=true;
                ui.Sending=!reading;
                notice.Text="Checking paired work…";
                check.Stop();
                waiting=false;
                try {
                    var token=ui.Closed;
                    lastMail=inbox.MailChanged;
                    if (reading && Connections?.Running==true && Connections.Folder==inbox.Folder)
                        action=new {type="refresh",reconnected=Connections.Reconnected};
                    var view=await Task.Run(()=>inbox.Work(action,token));
                    if (token.IsCancellationRequested) return;
                    if (reading && Connections?.Running==true && Connections.Folder==inbox.Folder &&
                        Connections.Target is string peer && DateTime.UtcNow<watchUntil &&
                        ((object[])Json.Get(view,"available")).Contains(peer)) {
                        // Join requested a comparison with this exact sender.
                        // It never confirms the match or accepts a job.
                        Connections.Target=null;
                        view=await Task.Run(()=>inbox.Work(new {type="invite",peer},token));
                        if (token.IsCancellationRequested) return;
                    }
                    string warning=S(view,"warning");
                    // A save can succeed just before its acknowledgement is
                    // lost. Reconcile the local receipt on the next read.
                    if (request!=null && ((object[])Json.Get(view,"jobs")).Any(j=>S(j,"localRequest")==request.Nonce)) {
                        request=null;
                        drafts.Remove("send");
                        composeOpen=false;
                        mode="send";
                        selected=reviewer=null;
                    } else if (clear!=null && Json.Flag(view,"applied")) {
                        drafts.Remove(clear);
                        if (clear=="send") composeOpen=false;
                    }
                    Render(view);
                    notice.Text=string.IsNullOrEmpty(warning) ? waiting ? "Checking for updates while this page is open." :
                        "Refresh to check for invitations and replies." : warning;
                    notice.Foreground=string.IsNullOrEmpty(warning) ? Brush("Muted") : System.Windows.Media.Brushes.Firebrick;
                    if (!string.IsNullOrEmpty(warning)) notice.BringIntoView();
                    else if (waiting && stack.IsLoaded) check.Start();
                } catch (Exception) {
                    if (!ui.Closed.IsCancellationRequested) {
                        notice.Text="Can’t check paired work. Reconnect to the same Ninja session and refresh before trying again.";
                        notice.BringIntoView();
                        content.IsEnabled=false;
                    }
                } finally { ui.Busy=ui.Sending=false; }
            }
            check.Tick+=async (_,e)=>{
                if (ui.Closed.IsCancellationRequested || ui.Body.Content!=stack) { check.Stop(); return; }
                if (ui.Busy || lastMail==inbox.MailChanged && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()<expiry) return;
                var focus=System.Windows.Input.Keyboard.FocusedElement;
                // A parked thread (including its draft) lives outside content.
                // Re-rendering the cards won't touch it. Active streams and
                // editors on the current page still take precedence.
                if (chats.Values.Any(c=>c.Running) || drafts.Count!=0 || focus is TextBox box && !box.IsReadOnly ||
                    pickers.Any(p=>p.IsDropDownOpen)) {
                    notice.Text="Updates waiting. Finish editing or choose Refresh to check now.";
                    return;
                }
                await Run(new {type="refresh"},reading:true);
            };
            void OpenChat(object target) {
                string pair=S(target,"id");
                if (!chats.TryGetValue(pair,out var chat))
                    chats[pair]=chat=LiveChat(ui,inbox,pair,Name(target),S(target,"model"),Json.Flag(target,"vision"),
                        sessions,Back,()=>chats.Remove(pair));
                chat.Open();
            }
            void PairCard(StackPanel panel,object item) {
                string pair=S(item,"id"),phase=S(item,"phase");
                Heading(panel,Name(item));
                if (phase=="paired") {
                    unclaimed.Remove(pair);
                    AppHint(panel,(Json.Flag(item,"online") ? "Ninja connected" : "Ninja offline")+
                        "  ·  "+(S(item,"model") ?? "Human review")+Options(item)+"  ·  Until "+Date(item,"expires"));
                    var fields=new StackPanel();
                    var edit=new Expander {Header="Name on this PC",Content=fields,IsExpanded=drafts.ContainsKey(pair)};
                    panel.Children.Add(edit);
                    var label=AppField(fields);
                    string original=S(item,"label") ?? "";
                    label.Text=drafts.TryGetValue(pair,out var changed) ? changed : original;
                    label.MaxLength=32;
                    AutomationProperties.SetName(label,"Name on this PC");
                    var rename=AppAction(Row(fields),"Rename",async ()=>await Run(new {type="rename",pair,label=label.Text},pair),true);
                    rename.IsEnabled=label.Text!=original;
                    label.TextChanged+=(_,e)=>{
                        rename.IsEnabled=label.Text!=original;
                        if (rename.IsEnabled) drafts[pair]=label.Text; else drafts.Remove(pair);
                    };
                    AppAction(Row(panel),"Unpair",async ()=>{
                        if (MessageBox.Show(dialog,"Remove this pairing and close its live chat? Work on the other device can continue until it hears from you.",
                            "Unpair computer",MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK)
                        {
                            if (chats.TryGetValue(pair,out var chat)) chat.Close();
                            await Run(new {type="remove",pair},pair);
                        }
                    });
                    return;
                }
                WatchForChanges(Convert.ToInt64(Json.Get(item,"expires")));
                string code=S(item,"code");
                if (code!=null) {
                    AppHint(panel,"Compare all four groups in person or on a trusted call. Confirm on both computers only if they match.");
                    panel.Children.Add(new Border {Background=Brush("Pale"),CornerRadius=new CornerRadius(10),Padding=new Thickness(8,13,8,13),
                        Child=new TextBlock {Text=code,FontSize=22,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,
                            Foreground=Brush("Violet"),Name="WorkCode"}});
                    AppHint(panel,S(item,"model") is string model ?
                        "Automatic text replies from "+model+" for 30 days."+
                        (Json.Flag(item,"vision") ? " Live chat and one photo per question allowed." :
                            Json.Flag(item,"live") ? " Live chat allowed." : "")+
                        (Json.Flag(item,"team") ? " You can share drafts and feedback with a second worker you choose." : "") :
                        "Pairing allows text requests for 30 days. You choose which to accept. Files and computer controls stay private.");
                }
                if (phase=="pending" && Connections?.Running!=true) {
                    var guide=new StackPanel();
                    var help=new Expander {Name="WorkPairHelp",Header="Pairing a worker?",Content=guide,
                        IsExpanded=invitations.ContainsKey(pair)};
                    panel.Children.Add(help);
                    AppHint(guide,"Choose what to request. Paste the invite into the worker, then compare codes.");
                    var modes=Picker("WorkAccess",6);
                    AutomationProperties.SetName(modes,"Worker permissions");
                    foreach (var option in new[]{("Saved requests only",""),("Also allow live chat"," live"),
                        ("Also allow draft and review"," team"),("Also allow live chat and draft review"," both"),
                        ("Also allow live chat with photos"," vision")})
                        modes.Items.Add(new ComboBoxItem {Content=option.Item1,Tag=option.Item2});
                    guide.Children.Add(modes);
                    var link=AppResult("");
                    link.Name="WorkInviteLink";
                    guide.Children.Add(link);
                    AppAction(Row(guide),"Copy invite",()=>CopyText(link.Text),true);
                    var legacy=new StackPanel();
                    guide.Children.Add(new Expander {Header="Use a pairing command",Content=legacy});
                    var line=AppResult("");
                    line.Name="WorkPairCommand";
                    legacy.Children.Add(line);
                    modes.SelectionChanged+=(_,e)=>{
                        if (help.IsExpanded) invitations[pair]=modes.SelectedIndex;
                        var suffix=(string)((ComboBoxItem)modes.SelectedItem).Tag;
                        line.Text="pair "+inbox.Sender+suffix;
                        link.Text="arcane:pair/"+pair.Substring(0,12)+suffix.Replace(' ','/');
                    };
                    modes.SelectedIndex=invitations.TryGetValue(pair,out int choice) ? choice : 0;
                    help.Expanded+=(_,e)=>{ if (e.OriginalSource==help) invitations[pair]=modes.SelectedIndex; };
                    help.Collapsed+=(_,e)=>{ if (e.OriginalSource==help) invitations.Remove(pair); };
                    AppAction(Row(legacy),"Copy command",()=>CopyText(line.Text));
                }
                AppHint(panel,(phase=="pending" ? "Waiting for "+S(item,"peer")+". " :
                    phase=="confirming" ? "Waiting for their confirmation. " :
                    phase=="invite" ? "Wants to pair with you. " : "")+"Invitation expires "+Date(item,"expires")+".");
                var buttons=Row(panel);
                AppAction(buttons,phase=="invite" ? "Decline" : "Cancel",async ()=>await Run(new {type="remove",pair}));
                if (phase=="invite") AppAction(buttons,"Compare codes",async ()=>await Run(new {type="compare",pair}),true).Name="WorkCompare";
                if (phase=="compare") AppAction(buttons,"Codes match",async ()=>await Run(new {type="confirm",pair,code}),true).Name="WorkConfirm";
            }
            void JobCard(StackPanel panel,object j,object[] paired,object review) {
                string pair=S(j,"pair"),job=S(j,"job"),project=S(j,"project"),digest=S(j,"digest"),status=S(j,"status");
                string draftKey=pair+"/"+job;
                var seq=Json.Get(j,"seq");
                bool incoming=Json.Flag(j,"incoming"),ended=Json.Flag(j,"ended");
                var other=paired.FirstOrDefault(p=>S(p,"id")==pair);
                var model=other==null ? null : S(other,"model");
                if (review!=null) {
                    string reviewState=S(review,"status");
                    bool accepted=new[]{"accepted","running","finished"}.Contains(reviewState) &&
                        (status=="accepted" || status=="running");
                    Heading(panel,"Draft and review  ·  "+(accepted ? "In progress" : WorkStatus(status,false,true)));
                    AppHint(panel,S(j,"peer")+" writes  ·  "+S(review,"peer")+" reviews");
                    if (!ended && status!="stopping")
                        AppHint(panel,accepted ? "Both accepted. You can close Desktop and check back later." :
                            "Wait for both workers to accept before disconnecting.");
                } else Heading(panel,(incoming ? "From " : "To ")+(other==null ? S(j,"peer") : Name(other))+"  ·  "+WorkStatus(status,incoming,model!=null));
                var date=AppHint(panel,(ended ? "Saved until " : "Due ")+Date(j,ended ? "retainUntil" : "deadline"));
                date.Margin=new Thickness(0,0,0,8);
                date.FontSize=13;
                var prompt=S(j,"prompt");
                string localProject=incoming ? null : S(j,"localProject");
                string name=localProject==null ? null : ProjectName(localProject);
                if (localProject!=null) AppHint(panel,name==null ? "The original project is unavailable." : "Project · "+name);
                if (localProject==null && !incoming && model!=null) {
                    foreach (var ext in new[]{".txt",".html",".scad"}) {
                        var guide=Creations.Guide(ext);
                        if (!prompt.EndsWith(guide,StringComparison.Ordinal)) continue;
                        prompt=prompt.Substring(0,prompt.Length-guide.Length);
                        AppHint(panel,"Requested file · "+ext);
                        break;
                    }
                }
                panel.Children.Add(AppResult(prompt));
                if (status=="finished") {
                    AppHint(panel,review!=null ? "Revised answer" : model==null ? "Reply" : "Reply from "+model);
                    panel.Children.Add(AppResult(S(j,"result")));
                    if (!incoming) {
                        string result=S(j,"result");
                        var ext=Creations.Source(result,".html")!=null ? ".html" :
                            Creations.Source(result,".scad")!=null ? ".scad" : ".txt";
                        var saved=AppHint(panel,"");
                        saved.Visibility=Visibility.Collapsed;
                        if (name!=null) {
                            var import=AppAction(Row(panel),"Import into project",null,true);
                            import.Name="WorkImport";
                            AutomationProperties.SetName(import,"Import reply into "+name);
                            import.Click+=(_,e)=>{
                                if (!import.IsEnabled || ui.Busy) return;
                                try {
                                    saved.Text=ImportProjectResult(localProject,job,prompt,result);
                                    import.IsEnabled=false;
                                } catch (Exception) {
                                    saved.Text="Couldn’t import this reply. Reopen the project or save a copy in Creations.";
                                }
                                saved.Visibility=Visibility.Visible;
                            };
                        }
                        string file=null;
                        var save=AppAction(Row(panel),"Save "+ext+" in Creations");
                        save.Name="WorkSave";
                        save.Click+=(_,e)=>{
                            if (file!=null) { Reveal(file); return; }
                            try {
                                file=creations.SaveAnswer(null,result,ext);
                                saved.Text="Saved in Arcane Creations · "+file;
                                save.Content="Show folder";
                            } catch (Exception) { saved.Text="Couldn’t save this reply. Check your Creations folder."; }
                            saved.Visibility=Visibility.Visible;
                        };
                    }
                }
                if (review!=null && S(review,"status")=="finished")
                    panel.Children.Add(new Expander {Header="Feedback from "+S(review,"peer"),
                        Content=AppResult(S(review,"result")),Margin=new Thickness(0,6,0,0)});
                if (status=="failed" && model!=null)
                    AppHint(panel,"No complete reply. Check the model on the other computer or try a shorter question.");
                if (ended || status=="stopping") return;
                TextBox response=null;
                if (incoming && status!="review") {
                    AppHint(panel,"Your reply");
                    response=Draft(panel,draftKey,"WorkReply","Your reply");
                }
                var row=Row(panel);
                async Task Act(string type) {
                    if ((type=="stop" || type=="fail") && !string.IsNullOrWhiteSpace(response?.Text) &&
                        MessageBox.Show(dialog,"End this request and discard your unsent reply?","End request",
                            MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                    await Run(new {type,pair,job,project,digest,seq,text=type=="finish" ? response.Text : null},type=="start" ? null : draftKey);
                }
                if (response==null) {
                    AppAction(row,incoming ? "Decline" : "Request stop",async ()=>await Act("stop")).Name="WorkStop";
                    if (incoming) AppAction(row,"Accept",async ()=>await Act("accept"),true).Name="WorkAccept";
                } else {
                    var menu=new ContextMenu {Placement=PlacementMode.Bottom};
                    Choice(menu,"Stop this request",async ()=>await Act("stop"));
                    Choice(menu,"Report that I can’t finish",async ()=>await Act("fail"));
                    var more=AppAction(row,"•••",()=>menu.IsOpen=true);
                    AutomationProperties.SetName(more,"More request actions");
                    menu.PlacementTarget=more;
                    if (status=="accepted") AppAction(row,"Mark in progress",async ()=>await Act("start")).Name="WorkStart";
                    var finish=AppAction(row,"Send reply",async ()=>await Act("finish"),true);
                    finish.Name="WorkFinish";
                    finish.IsEnabled=!string.IsNullOrWhiteSpace(response.Text);
                    response.TextChanged+=(_,e)=>finish.IsEnabled=!string.IsNullOrWhiteSpace(response.Text);
                }
            }
            void Render(object view) {
                int current=++generation;
                content.Children.Clear();
                pickers.Clear();
                content.IsEnabled=true;
                unclaimed.Clear();
                unclaimed.UnionWith(drafts.Keys);
                var pairs=(object[])Json.Get(view,"pairs");
                var jobs=(object[])Json.Get(view,"jobs");
                var paired=pairs.Where(p=>S(p,"phase")=="paired").ToArray();
                foreach (var id in chats.Keys.Where(id=>!paired.Any(p=>S(p,"id")==id && Json.Flag(p,"live"))).ToArray()) {
                    string previous=chats[id].Draft();
                    if (!string.IsNullOrWhiteSpace(previous)) {
                        string key="live/"+id;
                        drafts[key]=previous;
                        unclaimed.Add(key);
                    }
                    chats[id].Close();
                }
                foreach (var pending in pairs.Except(paired)) PairCard(content,pending);
                if (request!=null && paired.Length==0)
                    AppHint(content,"Pair a computer to review your task for "+request.Name+". Your text stays on this PC until you send.");
                if (paired.Length>0) {
                    if (request!=null && !staged) {
                        staged=true;
                        if (request.Text.Length>0) drafts["send"]=request.Text;
                    }
                    var compose=new StackPanel();
                    if (jobs.Length==0) {
                        Heading(content,"New request");
                        content.Children.Add(compose);
                    } else {
                        Section("New request",compose,request!=null || composeOpen || drafts.ContainsKey("send"),open=>composeOpen=open);
                    }
                    var to=Picker("WorkTo");
                    AutomationProperties.SetName(to,"Paired computer");
                    foreach (var p in paired) to.Items.Add(new ComboBoxItem {Content=Name(p)+(S(p,"model")==null ? "" : "  ·  AI worker"),Tag=S(p,"id")});
                    to.SelectedItem=to.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==selected);
                    if (request==null && paired.Length==1 && selected==null && !drafts.ContainsKey("send")) to.SelectedIndex=0;
                    compose.Children.Add(to);
                    var choices=Picker("WorkMode",7,5);
                    var second=Picker("WorkReviewer",7,5);
                    AutomationProperties.SetName(choices,"Answer mode");
                    AutomationProperties.SetName(second,"Reviewer");
                    compose.Children.Add(choices);
                    compose.Children.Add(second);
                    var destination=AppHint(compose,"");
                    destination.Name="WorkDestination";
                    if (request!=null)
                        AppHint(compose,"Review the exact text to share. You can import the reply into "+request.Name+" when it arrives.");
                    var draft=Draft(compose,"send","WorkText","Text request");
                    if (request!=null) {
                        draft.MaxLength=0;
                        draft.Height=120;
                    }
                    var project=new StackPanel();
                    compose.Children.Add(project);
                    var format=Picker("WorkFormat",6,5);
                    AutomationProperties.SetName(format,"Creation type");
                    foreach (var item in new[]{("Document",".txt"),("Web page",".html"),("3D design",".scad")})
                        format.Items.Add(new ComboBoxItem {Content=item.Item1,Tag=item.Item2});
                    format.SelectedIndex=formatIndex;
                    project.Children.Add(format);
                    string ProjectText() => draft.Text+Creations.Guide((string)((ComboBoxItem)format.SelectedItem).Tag);
                    var source=AppAction(project,"Add text from a creation…");
                    source.Click+=(_,e)=>{
                        var menu=new ContextMenu {PlacementTarget=source,Placement=PlacementMode.Bottom};
                        try {
                            foreach (string file in creations.Recent().Where(f=>new[]{".txt",".md",".html",".scad"}.Contains(Path.GetExtension(f).ToLowerInvariant())).Take(12)) {
                                Choice(menu,file,()=>{
                                    try {
                                        var text=Encoding.UTF8.GetString(creations.Read(file,32768));
                                        if (file.EndsWith(".html",StringComparison.OrdinalIgnoreCase)) text=Creations.Original(text);
                                        if (ProjectText().Length+text.Length+2>2000) throw new IOException();
                                        draft.Text+="\n\n"+text;
                                        draft.Focus();
                                    } catch (Exception) { destination.Text="This file won’t fit. Paste a short section to share."; }
                                });
                            }
                        } catch (Exception) { destination.Text="Couldn’t read your Creations folder."; return; }
                        if (menu.Items.Count>0) menu.IsOpen=true;
                        else destination.Text="No text creations yet. Describe the file you want above.";
                    };
                    object Target(string id) => paired.FirstOrDefault(p=>S(p,"id")==id);
                    var send=AppAction(Row(compose),"Send request",null,true);
                    send.Click+=async (_,e)=>{
                        if (generation!=current || ui.Busy || !send.IsEnabled || ui.Closed.IsCancellationRequested) return;
                        if (request!=null) {
                            if (mode!="send" && mode!="team" || selected==null || draft.Text.Length>2000 ||
                                string.IsNullOrWhiteSpace(draft.Text) || draft.Text.Contains('\0')) return;
                            if (ProjectName(request.Id)==null) {
                                destination.Text="This project is no longer available.";
                                return;
                            }
                            await Run(new {type=mode,pair=selected,reviewer,text=draft.Text,
                                localProject=request.Id,localRequest=request.Nonce},"send");
                        }
                        else if (mode=="live") OpenChat(Target(selected));
                        else if (mode=="project") await Run(new {type="send",pair=selected,text=ProjectText()},"send");
                        else await Run(new {type=mode,pair=selected,reviewer,text=draft.Text},"send");
                    };
                    send.Name="WorkSend";
                    void Update() {
                        var target=Target(selected);
                        string model=S(target,"model");
                        bool team=mode=="team",stream=mode=="live",online=Json.Flag(target,"online");
                        draft.Visibility=stream ? Visibility.Collapsed : Visibility.Visible;
                        project.Visibility=mode=="project" ? Visibility.Visible : Visibility.Collapsed;
                        second.Visibility=team ? Visibility.Visible : Visibility.Collapsed;
                        var other=Target(reviewer);
                        string offline=online && (!team || other==null || Json.Flag(other,"online")) ? "" : "Ninja offline. Delivery may wait. ";
                        string roles=other==null ? "Choose a reviewer." : model==S(other,"model") ?
                            "Both use "+model+"." : model+" writes. "+S(other,"model")+" reviews.";
                        destination.Text=target==null ? "Choose a computer to see who will answer." :
                            stream ? (online ? "Temporary chat with "+model+". Your other chats stay private." :
                                "Ninja is offline. Reconnect and refresh to chat.") :
                            mode=="project" ? offline+"Share the text below and a format instruction. Save the reply in Creations when you return. "+
                                ProjectText().Length+" / 2,000 characters." :
                            team ? (second.Items.Count<2 ? "Pair another worker with Draft and review enabled." :
                                offline+roles+
                                " They share your question, a draft and feedback for one revision.") :
                            offline+(model==null ? "A person reviews the request." : "Automatic reply from "+model+".")+
                            " Only this text is shared. Requests last up to 24 hours. Copies stay for seven more days.";
                        send.Content=team ? "Send to both" : stream ? "Open chat" : mode=="project" ? "Request file" : model==null ? "Send request" : "Ask worker";
                        send.IsEnabled=target!=null && (stream || !string.IsNullOrWhiteSpace(draft.Text)) &&
                            (mode!="project" || ProjectText().Length<=2000) &&
                            (!team || other!=null && reviewer!=selected) && (!stream || online);
                        if (request!=null) {
                            destination.Text+=" "+draft.Text.Length.ToString("N0")+" / 2,000 characters.";
                            if (draft.Text.Length>2000 || draft.Text.Contains('\0')) {
                                destination.Text+=" Shorten the text or remove unsupported characters.";
                                send.IsEnabled=false;
                            }
                        }
                    }
                    bool changing=false;
                    void Choose() {
                        changing=true;
                        selected=(string)(to.SelectedItem as ComboBoxItem)?.Tag;
                        var target=Target(selected);
                        choices.Items.Clear();
                        choices.Items.Add(new ComboBoxItem {Content="Ask and come back later",Tag="send"});
                        if (request==null && Json.Flag(target,"live")) choices.Items.Add(new ComboBoxItem {Content="Live chat",Tag="live"});
                        if (Json.Flag(target,"team")) choices.Items.Add(new ComboBoxItem {Content="Draft and review",Tag="team"});
                        if (request==null && S(target,"model")!=null) choices.Items.Add(new ComboBoxItem {Content="Make a file",Tag="project"});
                        choices.Visibility=choices.Items.Count>1 ? Visibility.Visible : Visibility.Collapsed;
                        choices.SelectedItem=choices.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==mode) ?? choices.Items[0];
                        mode=(string)((ComboBoxItem)choices.SelectedItem).Tag;
                        second.Items.Clear();
                        second.Items.Add(new ComboBoxItem {Content="Choose a reviewer…"});
                        foreach (var p in paired.Where(p=>Json.Flag(p,"team") && S(p,"id")!=selected))
                            second.Items.Add(new ComboBoxItem {Content=Name(p)+"  ·  Reviewer",Tag=S(p,"id")});
                        second.SelectedItem=second.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==reviewer) ?? second.Items[0];
                        reviewer=(string)((ComboBoxItem)second.SelectedItem).Tag;
                        changing=false;
                        Update();
                    }
                    to.SelectionChanged+=(_,e)=>{ mode="send"; reviewer=null; Choose(); };
                    choices.SelectionChanged+=(_,e)=>{
                        if (changing) return;
                        mode=(string)(choices.SelectedItem as ComboBoxItem)?.Tag;
                        Update();
                    };
                    second.SelectionChanged+=(_,e)=>{
                        if (changing) return;
                        reviewer=(string)(second.SelectedItem as ComboBoxItem)?.Tag;
                        Update();
                    };
                    draft.TextChanged+=(_,e)=>Update();
                    format.SelectionChanged+=(_,e)=>{
                        formatIndex=format.SelectedIndex;
                        Update();
                    };
                    Choose();
                }
                var computers=new StackPanel();
                if (paired.Length>0)
                    Section("Manage computers",computers,manage,open=>manage=open);
                else content.Children.Add(computers);
                var available=(object[])Json.Get(view,"available");
                bool own=Connections?.Running==true && Connections.Folder==inbox.Folder;
                if (own && pairs.Length==paired.Length) {
                    void Watch() {
                        waiting=true;
                        // Hosts only need to re-read when a message arrives.
                        expiry=new DateTimeOffset(Connections.Target==null ? watchUntil : DateTime.UtcNow.AddSeconds(2)).ToUnixTimeMilliseconds();
                    }
                    if (DateTime.UtcNow>=watchUntil) Connections.Target=null;
                    if (pairs.Length==0 && DateTime.UtcNow<watchUntil) Watch();
                    if (Connections.Target!=null) {
                        Heading(computers,"Looking for "+Connections.Target);
                        AppHint(computers,"Keep both PCs online with Paired work open. To use a different invite, go back and choose Forget this room.");
                        AppAction(computers,"Stop looking",async ()=>{
                            Connections.Target=null;
                            await Run(new {type="refresh"},reading:true);
                        });
                    } else {
                        Heading(computers,"This computer · "+inbox.Sender);
                        var info=AppHint(computers,"Send this private invite to someone you trust. On their PC, open Apps → Agents → Join with an invite.");
                        AppAction(computers,"Copy private invite",()=>{
                            if (!TryCopyText(() => Connections?.Running==true ? Connections.Invite : null)) { info.Text=CopyFailed; return; }
                            info.Text="Invite copied. Anyone with it can join this room. Compare codes privately before pairing.";
                            watchUntil=DateTime.UtcNow.AddMinutes(10);
                            Watch();
                            check.Start();
                        },true).Name="QuickCopy";
                    }
                }
                if (available.Length>0 && (!own || (pairs.Length==paired.Length && Connections.Target==null))) {
                    var existing=new StackPanel();
                    if (own) computers.Children.Add(new Expander {Header="Already in the room?",Content=existing,Margin=new Thickness(0,12,0,0)});
                    else {
                        Heading(computers,"Pair a computer");
                        AppHint(computers,"Invite a computer in your room. Open Paired work there or paste the invite into its worker.");
                        computers.Children.Add(existing);
                    }
                    var pick=Picker("WorkPeer");
                    pick.ItemsSource=available;
                    AutomationProperties.SetName(pick,"Computer to invite");
                    existing.Children.Add(pick);
                    var invite=AppAction(Row(existing),"Invite",async ()=>await Run(new {type="invite",peer=pick.SelectedItem}),true);
                    invite.Name="WorkInvite";
                    invite.IsEnabled=false;
                    pick.SelectionChanged+=(_,e)=>invite.IsEnabled=pick.SelectedItem!=null;
                } else if (!own && pairs.Length==0) AppHint(computers,"No other computers available. Connect both to the same private Ninja room.");
                foreach (var p in paired) PairCard(computers,p);
                var visible=jobs.Where(j=>S(j,"role")!="reviewer").ToArray();
                object Review(object j) => S(j,"role")=="writer" ? jobs.FirstOrDefault(r=>
                    S(r,"role")=="reviewer" && S(r,"project")==S(j,"project") && S(r,"job")==S(j,"job")) : null;
                var active=visible.Where(j=>!Json.Flag(j,"ended")).OrderByDescending(j=>Json.Flag(j,"incoming")).ToArray();
                // Peer discovery can finish after the first read. Check briefly
                // while reconnecting, leaving drafts and open editors alone.
                if (active.Any(j=>!Json.Flag(j,"incoming"))) {
                    bool reconnecting=own && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-Connections.Reconnected<30000;
                    WatchForChanges(DateTimeOffset.UtcNow.AddSeconds(reconnecting ? 3 : 60).ToUnixTimeMilliseconds());
                }
                foreach (var job in active) JobCard(content,job,paired,Review(job));
                // A refresh can retire a request or remove a pairing while someone
                // is typing. Keep the text accessible, outside any send action.
                foreach (var key in unclaimed.ToArray()) {
                    var job=jobs.FirstOrDefault(j=>S(j,"pair")+"/"+S(j,"job")==key);
                    var recovery=new StackPanel();
                    content.Children.Insert(0,recovery);
                    Heading(recovery,job==null ? "Unsent text" : "Unsent reply to "+S(job,"peer"));
                    AppHint(recovery,(job==null ? "The connection is no longer available." : "This request has ended.")+
                        " Copy the text you want to keep before leaving.");
                    Draft(recovery,key,"WorkUnsent","Unsent text on this PC");
                }
                var past=visible.Where(j=>Json.Flag(j,"ended")).ToArray();
                int show=active.Length==0 && past.Length>0 ? 1 : 0;
                if (show==1) JobCard(content,past[0],paired,Review(past[0]));
                if (past.Length>show) {
                    var history=new StackPanel();
                    Section("Past requests ("+(past.Length-show)+")",history,olderOpen,open=>olderOpen=open);
                    foreach (var job in past.Skip(show)) JobCard(history,job,paired,Review(job));
                }
            }
            stack.Children.Add(content);
            return ()=>Run(new {type="refresh"},reading:true);
        }
    }
}
