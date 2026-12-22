using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        Creations creations;
        bool LocalChat => server == null && PlainChat;
        bool InGallery => Get<DockPanel>("GalleryPage").Visibility == Visibility.Visible;
        static string CurrentFile(IEnumerable<Turn> chat) => chat.LastOrDefault(t => t.Creation != null)?.Creation;
        static Turn LastWebPage(IEnumerable<Turn> chat) => chat.LastOrDefault(t =>
            t.Creation?.EndsWith(".html",StringComparison.OrdinalIgnoreCase)==true);
        static string Folder(IEnumerable<Turn> chat) => Path.GetDirectoryName(CurrentFile(chat));
        string ChatName(List<Turn> chat)
        {
            if (chat.Count > 0) return Folder(chat) ?? chat[0].Text.Replace('\n',' ').Replace('\r',' ');
            if (!drafts.TryGetValue(chat,out var draft)) return chat==History && !string.IsNullOrWhiteSpace(Prompt.Text) ?
                Prompt.Text.Replace('\n',' ').Replace('\r',' ') : "New chat";
            return string.IsNullOrWhiteSpace(draft.Text) ? "Attachment" : draft.Text.Replace('\n',' ').Replace('\r',' ');
        }

        void InitializeCreations()
        {
            creations = new Creations(settings.CreationsRoot);
            Button("Make").Click += (_, e) => MakeMenu();
            Button("CreationsButton").Click += (_, e) => Gallery();
            Button("OpenCreations").Click += (_, e) => Reveal();
            Button("LeaveGallery").Click += (_, e) => ShowLibrary(false);
            Button("Explore").Click += (_, e) => ShowLibrary(true);
            Button("Game").Click += (_, e) => StarterDraft(Starter.Game);
            Button("Calendar").Click += (_, e) => StarterDraft(Starter.Calendar);
            Button("Tray").Click += (_, e) => StarterDraft(Starter.Tray);
            Button("ProjectCancel").Click += (_,e)=>CloseProject();
            Button("ProjectSave").Click += (_,e)=>saveProject?.Invoke();
            Button("KeepChat").Click += (_,e) => CloseDelete();
            Button("ConfirmDelete").Click += (_,e) => ConfirmDelete();
            Button("Quick").Click += (_,e) => {
                var menu = new ContextMenu { PlacementTarget=Button("Quick"), Placement=PlacementMode.Top };
                Choice(menu,"Keep a file in Creations…",ImportFile);
                if (speech.Whisper.Ready) Choice(menu,"Transcribe a recording…",async ()=>await LocalTranscript());
                Choice(menu,"Voice settings…",()=>{ServicesPanel(true);Get<TabControl>("ServiceTabs").SelectedIndex=1;});
                if (companion) Choice(menu,"Memory…",()=>MemoryDialog().ShowDialog());
                var shortcuts=new MenuItem { Header="Windows shortcuts" };
                menu.Items.Add(shortcuts);
                foreach (var command in new[]{"Mute speakers","Unmute speakers","Set volume to 30%","Volume up","Volume down",
                    "Play music","Pause music","Next song","Previous song","Stop music","Open neural.download"}) {
                    if (command == "Play music" || command == "Open neural.download") shortcuts.Items.Add(new Separator());
                    Choice(shortcuts,command,()=>StarterDraft(command));
                }
                menu.IsOpen=true;
            };
        }

        void StarterDraft(string prompt)
        {
            if (Prompt.Text.Length != 0 || pending.Count > 0) {
                Notice("Send or clear your draft first.");
                return;
            }
            ChooseFormat(null);
            Draft(prompt);
        }

        void UpdateDestination()
        {
            if (saved == null) return;
            RefreshMake();
            var label = Label("Privacy");
            label.Text = server != null ? "Sending to " + server.Address : saved.Enabled ?
                "Local chat   ·   Recent text chats saved on this PC" : "Chats aren’t saved   ·   Creations stay in Documents";
            if (!Busy && CanMake && (server!=null || makeFormat!=null)) {
                var format=makeFormat ?? Creations.Intent(Prompt.Text,CurrentFile(History));
                if (!string.IsNullOrEmpty(format)) label.Text=FileDestination(format);
            } else if (!Busy && LocalChat && pending.Count == 0) {
                var prompt = Prompt.Text.Trim();
                var command = Computer.Parse(prompt);
                if (command != null) label.Text = "On this PC   ·   " + command.Description;
                else {
                    string current=CurrentFile(History);
                    bool change=StartsEdit(prompt);
                    bool followUp=false;
                    if (Starter.Match(prompt,()=>{followUp=true;return null;})!=null ||
                        (followUp && CalendarBehindFiles(prompt,current)!=null) ||
                        ((change || Starter.IsChange(prompt)) && Design(current)!=null))
                        label.Text="Works offline   ·   Earlier versions stay in Creations";
                    else if (Creations.Intent(prompt,current) is string format)
                        label.Text=FileDestination(format);
                }
            }
            label.ToolTip = label.Text;
            if (workspace!=null && (Busy || !CanMake ||
                string.IsNullOrEmpty(makeFormat ?? Creations.Intent(Prompt.Text,CurrentFile(History))))) {
                label.Text=server!=null ? "Review before sending · "+server.Address :
                    "Project on this PC · "+(model==null ? "Choose a model" : "Local model");
                label.ToolTip=label.Text;
            }
        }

        void Attempt(Action work)
        {
            try { work(); }
            catch (Exception ex) { Notice(ex.Message); }
        }

        void ImportFile()
        {
            if (Busy || !LocalChat) return;
            var pick = new OpenFileDialog { Title="Keep a copy in this chat’s folder",
                Filter="Photos, documents and media|*.png;*.jpg;*.jpeg;*.webp;*.txt;*.md;*.mp3;*.wav;*.mp4;*.webm;*.obj;*.scad" };
            if (pick.ShowDialog(Window) != true || Busy) return;
            Attempt(()=>{
                var info = new FileInfo(pick.FileName);
                if (info.Length == 0 || info.Length > Attachment.MaxBytes) throw new IOException("Choose a file up to 32 MB.");
                string ext = info.Extension.ToLowerInvariant();
                if (ext == ".html") throw new IOException("Choose a photo, text document or media file.");
                var file = creations.Save(Folder(History),Path.GetFileNameWithoutExtension(info.Name),ext,File.ReadAllBytes(info.FullName));
                ParkDraft();
                History.Add(new Turn("user",KeepFilePrompt));
                History.Add(new Turn("assistant","I saved a copy. The file stays out of the model’s chat.") { Creation=file });
                KeepChat(History);
            });
        }

        static bool StartsEdit(string prompt) => Regex.IsMatch(prompt,
            @"^(?:please )?(?:put|add|schedule|remove|change|update|revise|edit|replace|rewrite|make it|make the|give it|turn it)\b",RegexOptions.IgnoreCase);

        // History stores the two Keep actions as ordinary chat turns. Skip
        // only those links, never a document the user made or edited later.
        const string KeepFilePrompt="Keep a file in Creations.";
        const string KeepPhotoPrompt="Keep a photo in Creations.";
        internal static bool IsKeepRequest(string prompt) => prompt==KeepFilePrompt || prompt==KeepPhotoPrompt;
        internal const string DocumentEditReceipt="Your edited document is saved.";
        static string LatestProject(List<Turn> chat)
        {
            for (int i=chat.Count-1;i>=0;i--) {
                if (chat[i].Creation==null) continue;
                if (i>0 && chat[i-1].Role=="user" && IsKeepRequest(chat[i-1].Text)) continue;
                return chat[i].Creation;
            }
            return null;
        }

        // Called only when Starter.Match recognizes a follow-up. Do not
        // redirect generic edits (including color changes) away from a note.
        string CalendarBehindFiles(string prompt,string current)
        {
            if (current==null || current.EndsWith(".html",StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(prompt,@"^(?:please )?(?:put|add|schedule)\b|\b(?:next|previous) month[.!?]?$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
            var file=LatestProject(History);
            return file!=null && Path.GetDirectoryName(file)==Path.GetDirectoryName(current) &&
                Design(file)?.kind=="calendar" ? file : null;
        }

        bool HandleLocal(string prompt)
        {
            try {
                var action = Computer.Parse(prompt);
                if (action != null) {
                    string feedback = action.Run(Window);
                    Prompt.Clear();
                    Notice(feedback,true);
                    return true;
                }
                Starter previous = null;
                var current=CurrentFile(History);
                var item = Starter.Match(prompt,()=>previous=Starter.Read(creations,CalendarBehindFiles(prompt,current) ?? current));
                if (item == null) {
                    if (StartsEdit(prompt) && Design(current)!=null) {
                        EditProject(current);
                        Label("ProjectHint").Text="Make this change here. Your draft is still in chat.";
                        return true;
                    }
                    return false;
                }
                string file = item.Save(creations,Folder(History));
                History.Add(new Turn("user",prompt));
                History.Add(new Turn("assistant",previous == null ? item.Hint : item.Updated) { Creation=file });
                if (workspace!=null) Prompt.Clear();
                KeepChat(History);
                return true;
            } catch (Exception ex) { Notice(ex.Message); return true; }
        }

        bool KeepChat(List<Turn> chat)
        {
            if (workspace!=null && chat==History) {
                Redraw();
                Refresh();
                return SaveWorkspace();
            }
            SelectChat(chat);
            if (History!=chat) return false;
            chats.Remove(chat);
            chats.Insert(0,chat);
            Recents();
            return SaveCurrentChat();
        }

        internal void SaveReply(Turn reply,string ext,bool manual)
        {
            bool script=Creations.IsScript(ext);
            if (reply.Creation!=null || (!manual && (script || server!=null)) ||
                (manual && (Busy || !History.Contains(reply))) ||
                (reply.Notice!=null && ext!=".txt")) return;
            // Keep standalone refusals as ordinary chat replies. A document can still start with an apology.
            const string refusal = @"^(?:(?:i['’]m |i am )?sorry[,.]? (?:but )?)?" +
                @"i(?: can['’]t| cannot|(?:['’]m| am) (?:unable|not able) to) " +
                @"(?:(?:help|assist)(?: you)? with|do|write|create|generate|provide|fulfill|comply with) " +
                @"(?:(?:this|that)(?: (?:request|story|poem|letter|document))?|your request)[.!]?$";
            if (!manual && ext == ".txt" && Regex.IsMatch(reply.Text.Trim(),refusal,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) {
                reply.FileStatus="No document was saved. You can still save this reply from its menu.";
                return;
            }
            try {
                int index=History.IndexOf(reply);
                string request=index>0 && History[index-1].Role=="user" ? History[index-1].Text : null;
                bool unchanged;
                reply.Creation=script ? creations.SaveScript(Folder(History),reply.Text,ext,request,out unchanged) :
                    creations.SaveAnswer(Folder(History),reply.Text,ext,request,out unchanged,reply.FreshBrowserData,
                        ext==".html" ? LastWebPage(History.Take(index))?.Creation : null);
                if (reply.RepairMode!=null && ext==".html") FinishReview(index);
                reply.FileStatus=unchanged ? "No changes. Kept the existing file." : null;
                Recents();
                if (manual) {
                    Redraw();
                    SaveCurrentChat();
                }
            } catch (Exception ex) {
                var message="Couldn’t save the file. "+ex.Message;
                if (manual) Notice(message);
                else reply.FileStatus=message;
            }
        }

        static void Launch(string path)
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute=true });
        }

        void Reveal(string file = null) => Attempt(()=>Launch(creations.DirectoryFor(Path.GetDirectoryName(file))));

        Button FileCard(string file,bool gallery)
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            string title = Path.GetFileNameWithoutExtension(file);
            bool web = ext == ".html", text = ext == ".txt";
            var button = new Button { Style=(Style)Window.Resources["Tile"], Margin=new Thickness(0,6,0,0),
                ToolTip=file };
            var line = new DockPanel();
            var design=Design(file);
            var thumbnail=Thumbnail(file,design);
            if (thumbnail!=null) line.Children.Add(new Image {Source=thumbnail,Width=78,Height=52,
                Margin=new Thickness(0,0,13,0),Stretch=System.Windows.Media.Stretch.UniformToFill});
            var label = new TextBlock { Text=design?.kind=="game" ? "Play  ↗" : design?.kind=="tray" ? "View in 3D  ↗" :
                design?.kind=="calendar" ? "Open calendar  ↗" : web ? "Open in browser  ↗" : text ? "Open" : "Show in folder",
                VerticalAlignment=VerticalAlignment.Center, Foreground=Brush("Violet"), FontWeight=FontWeights.SemiBold, Margin=new Thickness(9,0,0,0) };
            DockPanel.SetDock(label,Dock.Right);
            line.Children.Add(label);
            var names = new StackPanel();
            names.Children.Add(new TextBlock { Text=title, FontWeight=FontWeights.SemiBold, FontSize=16, TextTrimming=TextTrimming.CharacterEllipsis });
            names.Children.Add(new TextBlock { Text=design!=null ?
                (design.kind=="tray" ? design.width+" × "+design.depth+" × "+design.height+" mm" :
                design.kind=="calendar" ? "Calendar · "+(design.notes?.Count(n=>!string.IsNullOrWhiteSpace(n))??0)+" days with plans" :
                "Game · "+design.color+" · "+new[]{"Normal","Fast","Very fast"}[design.speed-1]) :
                gallery ? web ? "Web page" : text ? "Text document" : ext.TrimStart('.').ToUpperInvariant() : "Saved in Creations",
                Foreground=Brush("Muted"), FontSize=12, Margin=new Thickness(0,3,0,0), TextTrimming=TextTrimming.CharacterEllipsis });
            line.Children.Add(names);
            button.Content=line;
            AutomationProperties.SetName(button,label.Text + " " + title);
            button.Click += (_,e) => {
                if (web || text) Attempt(()=>Launch(creations.Resolve(file)));
                else Reveal(file);
            };
            return button;
        }

        void ShowCreation(StackPanel panel,Turn turn,TextBox body)
        {
            var source=Creations.Source(turn.Text,".html");
            if (source != null || Path.GetExtension(turn.Creation) == ".scad") {
                panel.Children.Remove(body);
                panel.Children.Add(new Expander { Header="View source", Content=body, Foreground=Brush("Muted"), FontSize=12 });
            }
            panel.Children.Add(FileCard(turn.Creation,false));
            string ext=Path.GetExtension(turn.Creation);
            if (Creations.IsScript(ext))
                panel.Children.Add(new TextBlock { Text=ScriptHelp(ext),TextWrapping=TextWrapping.Wrap,Foreground=Brush("Muted") });
            var actions = new WrapPanel { Margin=new Thickness(0,5,0,0) };
            if (server==null && (Design(turn.Creation)!=null || ext==".txt"))
                actions.Children.Add(ActionButton("Edit",()=>EditProject(turn.Creation)));
            if (ext==".html") OfferRepair(panel,actions,turn,source);
            actions.Children.Add(ActionButton("Open folder",()=>Reveal(turn.Creation)));
            if (server==null) actions.Children.Add(ActionButton("Try a new version",()=>Branch(turn)));
            panel.Children.Add(actions);
        }

        void OfferRepair(StackPanel panel,WrapPanel actions,Turn turn,string source)
        {
            if (source==null || History.LastOrDefault()!=turn) return;
            // FileStatus and Notice affect which source compaction keeps.
            // A hint should never displace a complete, editable answer.
            var hint=WebAppCheck.Review(source);
            if (hint!=null) panel.Children.Add(new TextBlock { Text="Possible issue · "+hint,
                TextWrapping=TextWrapping.Wrap, Foreground=System.Windows.Media.Brushes.SaddleBrown,
                FontSize=13, Margin=new Thickness(2,8,2,4) });
            if (hint!=null) {
                string suggestion=WebAppCheck.Fix(source);
                if (suggestion!=null) LocalRepair(panel,turn,source,suggestion);
            }
            void Prepare(string mode) {
                if (Busy || History.LastOrDefault()!=turn) return;
                if (!CanMake || Prompt.Text.Length>0) {
                    Notice("Use a plain chat and send or clear your draft first.");
                    return;
                }
                ChooseFormat(mode);
                Draft("Fix the web page above. "+(hint==null ? "" : hint+" "));
                Notice(mode==EditLines ? "Describe the change. Include a script line number to limit edits to that script." :
                    "Add details or paste the browser check here. Review your message before sending.",true);
            }
            if (turn.Creation==null) actions.Children.Insert(0,PreviewButton(source));
            var fix=ActionButton("Ask for a fix",()=>Prepare(FixPage));
            fix.ToolTip="Ask the model for a complete revised page";
            AutomationProperties.SetAutomationId(fix,"FixCreation");
            actions.Children.Add(fix);
            if (source.Length<=WebEdits.MaxPage) {
                var edit=ActionButton("Edit lines",()=>Prepare(EditLines));
                edit.ToolTip="Ask the model to replace up to 12 lines. Review the changes before saving.";
                AutomationProperties.SetAutomationId(edit,"EditCreationLines");
                actions.Children.Add(edit);
            }
        }

        Button More(string name,Action<ContextMenu> fill)
        {
            var more = new Button { Content="•••", Padding=new Thickness(7,3,7,3), FontSize=12, Foreground=Brush("Violet") };
            more.ToolTip=name;
            AutomationProperties.SetName(more,name);
            more.Click += (_,e) => {
                if (Busy) return;
                var menu = new ContextMenu { PlacementTarget=more, Placement=PlacementMode.Bottom };
                fill(menu);
                menu.IsOpen=true;
            };
            return more;
        }

        static void Choice(ItemsControl menu,string label,Action click)
        {
            var item = new MenuItem { Header=label };
            item.Click += (_,e) => click();
            menu.Items.Add(item);
        }

        void AddAnswerMenu(DockPanel header,Turn turn)
        {
            var more = More("More options for this answer",menu=>{
                if (!string.IsNullOrWhiteSpace(turn.Text))
                    Choice(menu,"Save WAV",async ()=>await SaveSpeech(turn.Text));
                if (turn.Raw) return;
                if (turn.Creation == null && !string.IsNullOrWhiteSpace(turn.Text)) {
                    Choice(menu,turn.Notice==null ? "Save as a document" : "Save partial text",()=>SaveReply(turn,".txt",true));
                    if (turn.Notice==null && Creations.Source(turn.Text,".html") != null)
                        Choice(menu,"Save as a web page",()=>SaveReply(turn,".html",true));
                    if (turn.Notice==null && Creations.Source(turn.Text,".scad") != null)
                        Choice(menu,"Save as a 3D design",()=>SaveReply(turn,".scad",true));
                    if (turn.Notice==null && turn.Calls.Count==0 && Creations.ScriptExtension(turn.Text) is string script)
                        Choice(menu,"Save as a "+FormatName(script)+" script ("+script+")",()=>SaveReply(turn,script,true));
                }
                if (server==null) Choice(menu,"Start a new chat from here",()=>Branch(turn));
            });
            DockPanel.SetDock(more,Dock.Right);
            header.Children.Add(more);
        }

        FrameworkElement RecentRow(List<Turn> chat,Button item)
        {
            var row = new DockPanel();
            var more = More("Options for " + ChatName(chat),menu=>{
                if (CurrentFile(chat) != null) Choice(menu,"Open folder",()=>Reveal(CurrentFile(chat)));
                Choice(menu,"Delete chat…",()=>DeleteChat(chat));
            });
            DockPanel.SetDock(more,Dock.Right);
            row.Children.Add(more);
            row.Children.Add(item);
            return row;
        }

        internal void Branch(Turn through)
        {
            if (Busy || server!=null || !History.Contains(through)) return;
            Attempt(()=>{
                var copy = new List<Turn>();
                var copies=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                string folder = null;
                foreach (var turn in History) {
                    var next = new Turn(turn.Role,turn.Text) { Raw=turn.Raw, Reasoning=turn.Reasoning, Notice=turn.Notice,
                        Building=turn.Building,Spoken=turn.Spoken,CreationFormat=turn.CreationFormat,
                        RepairMode=turn.RepairMode,FileStatus=turn.FileStatus };
                    next.Files.AddRange(turn.Files);
                    if (turn.Creation != null) {
                        if (!copies.TryGetValue(turn.Creation,out next.Creation))
                            copies[turn.Creation]=next.Creation=creations.Copy(turn.Creation,true,folder);
                        folder=Path.GetDirectoryName(next.Creation);
                    }
                    copy.Add(next);
                    if (turn == through) break;
                }
                if (KeepChat(copy))
                    Notice("This is a separate copy. The original is unchanged.",true);
            });
        }

        List<Turn> deleting;
        internal void DeleteChat(List<Turn> chat)
        {
            if (Busy || !chats.Contains(chat)) return;
            deleting = chat;
            string folder = Folder(chat);
            var check = Get<CheckBox>("RemoveFolder");
            check.IsChecked = false;
            bool exists=folder!=null && Directory.Exists(Path.Combine(creations.Root,folder));
            bool linked=exists && projectStore.UsesFolder(folder);
            check.Visibility = exists && !linked ? Visibility.Visible : Visibility.Collapsed;
            Label("DeleteHelp").Visibility=exists ? Visibility.Visible : Visibility.Collapsed;
            Label("DeleteName").Text = ChatName(chat);
            Label("DeleteHelp").Text = linked ? "A named project may still need this folder. Your files will stay in Creations." :
                "Leave unchecked to keep your files and project note. Moving the folder includes files you added and forgets the note.";
            Get<Grid>("Workspace").IsEnabled = false;
            Get<Grid>("DeleteOverlay").Visibility = Visibility.Visible;
            Button("KeepChat").Focus();
        }

        void CloseDelete()
        {
            deleting = null;
            Get<Grid>("DeleteOverlay").Visibility = Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled = true;
            Prompt.Focus();
        }

        void ConfirmDelete()
        {
            var chat = deleting;
            CloseDelete();
            if (Busy || chat == null || !chats.Contains(chat)) return;
            var folder = Folder(chat);
            bool remove = folder != null && Get<CheckBox>("RemoveFolder").IsChecked == true;
            if (server == null && saved.Enabled && !StoreHistory(chats.Where(c=>c!=chat).ToList())) return;
            bool gallery = InGallery;
            chats.Remove(chat);
            drafts.Remove(chat);
            if (History == chat) RestoreChat(new List<Turn>());
            else Recents();
            if (remove && !chats.Any(c=>Folder(c)==folder) && !projectStore.UsesFolder(folder)) Attempt(()=>{
                var key=ProjectKeyFor(chat);
                creations.Retire(folder);
                if (key!=null && notes.ContainsKey(key)) SaveNote(key,"");
            });
            if (gallery && string.IsNullOrEmpty(Label("Notice").Text)) Gallery();
            Refresh();
        }

        internal void ResumeProject(string file)
        {
            if (Busy || server!=null) return;
            var existing=chats.FirstOrDefault(c=>CurrentFile(c)==file);
            if (existing!=null) {OpenChat(existing);return;}
            ContinueFile(file,false);
        }

        internal void ContinueFile(string file,bool copy=true)
        {
            if (Busy || server!=null) return;
            Attempt(()=>{
                var starter = Starter.Read(creations,file);
                string content = starter?.Hint;
                if (content == null) {
                    content = Encoding.UTF8.GetString(creations.Read(file,128*1024));
                    if (Path.GetExtension(file) == ".html") content = Creations.Original(content);
                }
                var title = Path.GetFileNameWithoutExtension(file);
                KeepChat(new List<Turn> { new Turn("user",(copy ? "Start with a copy of " : "Continue ") + title + "."),
                    new Turn("assistant",content){ Creation=copy ? creations.Copy(file) : file } });
            });
        }

        internal void Gallery()
        {
            if (Busy) return;
            ShowLibrary(false);
            Get<DockPanel>("GalleryPage").Visibility=Visibility.Visible;
            Get<ScrollViewer>("Gallery").ScrollToTop();
            Get<StackPanel>("Composer").Visibility=Get<ScrollViewer>("Scroll").Visibility=Visibility.Collapsed;
            Button("CreationsButton").Foreground=Brush("Violet");
            Label("Location").Text=@"Documents\Arcane Creations";
            Label("Location").ToolTip=creations.Root;
            designs.Clear();
            var projects=Get<StackPanel>("Projects");
            projects.Children.Clear();
            Notice("");
            Refresh();
            Attempt(()=>{
                foreach (var group in creations.Recent(true).GroupBy(f=>Path.GetDirectoryName(f))) {
                    var file=group.First();
                    var linked=chats.FirstOrDefault(chat=>CurrentFile(chat)==file);
                    // Without history a kept text file and a new document
                    // look alike. Prefer the latest built-in page in that case.
                    var ext=Path.GetExtension(file).ToLowerInvariant();
                    if (ext!=".html" && ext!=".scad" && !Creations.IsScript(ext)) {
                        var project=linked!=null ? LatestProject(linked) :
                            group.FirstOrDefault(f=>f.EndsWith(".html",StringComparison.OrdinalIgnoreCase));
                        if (group.Contains(project) && Design(project)!=null) file=project;
                    }
                    var bar = new DockPanel { Margin=new Thickness(0,12,0,0) };
                    bool canResume=new[]{".txt",".scad",".html"}.Contains(Path.GetExtension(file));
                    var extra=More("Options for "+group.Key,menu=>{
                        if (canResume && server==null) Choice(menu,"Make a copy",()=>ContinueFile(file));
                        Choice(menu,"Open folder",()=>Reveal(file));
                    });
                    DockPanel.SetDock(extra,Dock.Right);
                    bar.Children.Add(extra);
                    if (server==null && (Design(file)!=null || Path.GetExtension(file)==".txt")) {
                        var edit=ActionButton("Edit",()=>EditProject(file));
                        DockPanel.SetDock(edit,Dock.Right);
                        bar.Children.Add(edit);
                    }
                    if (canResume) {
                        var resume=ActionButton("Resume",()=>{
                            if (Busy) return;
                            if (workspace!=null && Folder(History)==group.Key) ShowLibrary(false);
                            else if (linked!=null) OpenChat(linked);
                            else if (server!=null) Attempt(()=>ProjectFromFile(file));
                            else ResumeProject(file);
                        });
                        DockPanel.SetDock(resume,Dock.Right);
                        bar.Children.Add(resume);
                    }
                    bar.Children.Add(new TextBlock { Text=group.Key, TextTrimming=TextTrimming.CharacterEllipsis,
                        FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center });
                    projects.Children.Add(bar);
                    projects.Children.Add(FileCard(file,true));
                    if (group.Count() > 1) {
                        var older = new StackPanel();
                        foreach (string version in group.Where(f=>f!=file)) {
                            older.Children.Add(FileCard(version,true));
                            if (server==null && (Design(version)!=null || Path.GetExtension(version)==".txt")) {
                                var edit=ActionButton("Edit this version",()=>EditProject(version));
                                edit.HorizontalAlignment=HorizontalAlignment.Left;
                                older.Children.Add(edit);
                            }
                        }
                        projects.Children.Add(new Expander { Header="Other files (" + (group.Count()-1) + ")", Content=older,
                            Margin=new Thickness(4,8,0,5), FontSize=13, Foreground=Brush("Muted") });
                    }
                }
                if (projects.Children.Count == 0) projects.Children.Add(new TextBlock {
                    Text="Things you make in chat will appear here. Try a game, a calendar or a 3D tray.", TextWrapping=TextWrapping.Wrap });
            });
        }
    }
}
