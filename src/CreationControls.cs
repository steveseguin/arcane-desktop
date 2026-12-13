using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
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
        bool LocalChat => server == null && !Options.Raw && !Options.Structured && Options.ToolText.Length == 0;
        bool InGallery => Get<ScrollViewer>("Gallery").Visibility == Visibility.Visible;
        static string CurrentFile(IEnumerable<Turn> chat) => chat.LastOrDefault(t => t.Creation != null)?.Creation;
        static string Folder(IEnumerable<Turn> chat) => Path.GetDirectoryName(CurrentFile(chat));
        static string ChatName(List<Turn> chat) => Folder(chat) ?? chat[0].Text.Replace('\n',' ').Replace('\r',' ');

        void InitializeCreations()
        {
            creations = new Creations(settings.CreationsRoot);
            Button("CreationsButton").Click += (_, e) => Gallery();
            Button("OpenCreations").Click += (_, e) => Reveal();
            Button("LeaveGallery").Click += (_, e) => ShowLibrary(false);
            Button("Explore").Click += (_, e) => ShowLibrary(true);
            Button("Game").Click += (_, e) => StarterDraft(Starter.Game);
            Button("Calendar").Click += (_, e) => StarterDraft(Starter.Calendar);
            Button("Tray").Click += (_, e) => StarterDraft(Starter.Tray);
            Button("KeepChat").Click += (_,e) => CloseDelete();
            Button("ConfirmDelete").Click += (_,e) => ConfirmDelete();
            Button("Quick").Click += (_,e) => {
                var menu = new ContextMenu { PlacementTarget=Button("Quick"), Placement=PlacementMode.Top };
                Choice(menu,"Keep a file in Creations…",ImportFile);
                menu.Items.Add(new Separator());
                foreach (var command in new[]{"Mute speakers","Unmute speakers","Set volume to 30%","Volume up","Volume down",
                    "Play music","Pause music","Next song","Previous song","Stop music","Open neural.download"}) {
                    if (command == "Play music" || command == "Open neural.download") menu.Items.Add(new Separator());
                    Choice(menu,command,()=>StarterDraft(command));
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
            Draft(prompt);
        }

        void UpdateDestination()
        {
            if (saved == null) return;
            var label = Label("Privacy");
            label.Text = server != null ? "Sending to " + server.Address : saved.Enabled ?
                "Local chat   ·   Recent text chats saved on this PC" : "Chats aren’t saved   ·   Creations stay in Documents";
            if (!Busy && LocalChat && pending.Count == 0) {
                var prompt = Prompt.Text.Trim();
                var command = Computer.Parse(prompt);
                if (command != null) label.Text = "On this PC   ·   " + command.Description;
                else if (Creations.Intent(prompt,CurrentFile(History)) != null || Starter.Match(prompt,()=>null) != null ||
                    (CurrentFile(History) != null && Starter.IsChange(prompt)))
                    label.Text = @"Saves a new file in Documents\Arcane Creations";
            }
            label.ToolTip = label.Text;
        }

        void Attempt(Action work)
        {
            try { work(); }
            catch (Exception ex) { Notice(ex.Message); }
        }

        void ImportFile()
        {
            if (!CanStartCopy() || !LocalChat) return;
            var pick = new OpenFileDialog { Title="Keep a copy in this chat’s folder",
                Filter="Photos, documents and media|*.png;*.jpg;*.jpeg;*.webp;*.txt;*.md;*.mp3;*.wav;*.mp4;*.webm;*.obj;*.scad" };
            if (pick.ShowDialog(Window) != true || Busy) return;
            Attempt(()=>{
                var info = new FileInfo(pick.FileName);
                if (info.Length == 0 || info.Length > Attachment.MaxBytes) throw new IOException("Choose a file up to 32 MB.");
                string ext = info.Extension.ToLowerInvariant();
                if (ext == ".html") throw new IOException("Choose a photo, text document or media file.");
                var file = creations.Save(Folder(History),Path.GetFileNameWithoutExtension(info.Name),ext,File.ReadAllBytes(info.FullName));
                History.Add(new Turn("user","Keep a file in Creations."));
                History.Add(new Turn("assistant","I saved a copy. The file stays out of the model’s chat.") { Creation=file });
                KeepChat(History);
            });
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
                var item = Starter.Match(prompt,()=>previous=Starter.Read(creations,CurrentFile(History)));
                if (item == null) return false;
                string file = item.Save(creations,Folder(History));
                History.Add(new Turn("user",prompt));
                History.Add(new Turn("assistant",previous == null ? item.Hint : item.Updated) { Creation=file });
                KeepChat(History);
                return true;
            } catch (Exception ex) { Notice(ex.Message); return true; }
        }

        void KeepChat(List<Turn> chat)
        {
            chats.Remove(chat);
            chats.Insert(0,chat);
            SelectChat(chat);
            if (saved.Enabled) StoreHistory(chats);
        }

        void SaveReply(Turn reply,string ext,bool manual)
        {
            Attempt(() => {
                reply.Creation = creations.SaveAnswer(Folder(History),reply.Text,ext);
                Recents();
                if (manual) {
                    Redraw();
                    if (saved.Enabled) StoreHistory(chats);
                }
            });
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
            string symbol = title.StartsWith("Star Catcher") ? "\uE734" : title.StartsWith("Desk tray") ? "\uE7B8" :
                web && DateTime.TryParseExact(title,"MMMM yyyy",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out _) ? "\uE787" : web ? "\uE774" : "\uE8A5";
            var icon = new TextBlock { Text=symbol, Style=(Style)Window.Resources["Glyph"],
                FontSize=23, Margin=new Thickness(1,0,15,0), Foreground=Brush("Violet") };
            line.Children.Add(icon);
            var label = new TextBlock { Text=web ? "Open in browser  ↗" : text ? "Open" : "Show in folder",
                VerticalAlignment=VerticalAlignment.Center, Foreground=Brush("Violet"), FontWeight=FontWeights.SemiBold, Margin=new Thickness(9,0,0,0) };
            DockPanel.SetDock(label,Dock.Right);
            line.Children.Add(label);
            var names = new StackPanel();
            names.Children.Add(new TextBlock { Text=title, FontWeight=FontWeights.SemiBold, FontSize=16, TextTrimming=TextTrimming.CharacterEllipsis });
            names.Children.Add(new TextBlock { Text=gallery ? web ? "Web page" : text ? "Text document" : ext.TrimStart('.').ToUpperInvariant()
                : "Saved in Creations  /  " + Path.GetDirectoryName(file),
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
            if (Creations.Source(turn.Text,".html") != null || Path.GetExtension(turn.Creation) == ".scad") {
                panel.Children.Remove(body);
                panel.Children.Add(new Expander { Header="View source", Content=body, Foreground=Brush("Muted"), FontSize=12 });
            }
            panel.Children.Add(FileCard(turn.Creation,false));
            var actions = new WrapPanel { Margin=new Thickness(0,5,0,0) };
            actions.Children.Add(ActionButton("Open folder",()=>Reveal(turn.Creation)));
            actions.Children.Add(ActionButton("Try a new version",()=>Branch(turn)));
            panel.Children.Add(actions);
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

        static void Choice(ContextMenu menu,string label,Action click)
        {
            var item = new MenuItem { Header=label };
            item.Click += (_,e) => click();
            menu.Items.Add(item);
        }

        void AddAnswerMenu(DockPanel header,Turn turn)
        {
            var more = More("More options for this answer",menu=>{
                if (turn.Creation == null && !string.IsNullOrWhiteSpace(turn.Text)) {
                    Choice(menu,"Save as a document",()=>SaveReply(turn,".txt",true));
                    if (Creations.Source(turn.Text,".html") != null)
                        Choice(menu,"Save as a web page",()=>SaveReply(turn,".html",true));
                    if (Creations.Source(turn.Text,".scad") != null)
                        Choice(menu,"Save as a 3D design",()=>SaveReply(turn,".scad",true));
                }
                Choice(menu,"Start a new chat from here",()=>Branch(turn));
            });
            DockPanel.SetDock(more,Dock.Right);
            header.Children.Add(more);
        }

        FrameworkElement RecentRow(List<Turn> chat,Button item)
        {
            var row = new DockPanel();
            var more = More("Options for " + ChatName(chat),menu=>{
                if (server == null && CurrentFile(chat) != null) Choice(menu,"Open folder",()=>Reveal(CurrentFile(chat)));
                Choice(menu,"Delete chat…",()=>DeleteChat(chat));
            });
            DockPanel.SetDock(more,Dock.Right);
            row.Children.Add(more);
            row.Children.Add(item);
            return row;
        }

        bool CanStartCopy()
        {
            if (Busy || server != null) return false;
            if (Prompt.Text.Length == 0 && pending.Count == 0) return true;
            Notice("Send or clear your draft first.");
            return false;
        }

        internal void Branch(Turn through)
        {
            if (!CanStartCopy() || !History.Contains(through)) return;
            Attempt(()=>{
                var copy = new List<Turn>();
                string folder = null;
                foreach (var turn in History) {
                    var next = new Turn(turn.Role,turn.Text) { Raw=turn.Raw, Reasoning=turn.Reasoning, Notice=turn.Notice };
                    next.Files.AddRange(turn.Files);
                    if (turn.Creation != null) {
                        if (folder == null) {
                            next.Creation = creations.Copy(turn.Creation);
                            folder = Path.GetDirectoryName(next.Creation);
                        } else next.Creation = creations.Save(folder,Path.GetFileNameWithoutExtension(turn.Creation),
                            Path.GetExtension(turn.Creation),creations.Read(turn.Creation,Attachment.MaxBytes));
                    }
                    copy.Add(next);
                    if (turn == through) break;
                }
                KeepChat(copy);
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
            check.Visibility = Label("DeleteHelp").Visibility =
                folder != null && Directory.Exists(Path.Combine(creations.Root,folder)) ? Visibility.Visible : Visibility.Collapsed;
            Label("DeleteName").Text = ChatName(chat);
            Label("DeleteHelp").Text = "Leave unchecked to keep your files where they are. Moving the folder includes files you added yourself.";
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
            if (History == chat) SelectChat(new List<Turn>());
            else Recents();
            if (remove && !chats.Any(c=>Folder(c)==folder)) Attempt(()=>creations.Retire(folder));
            if (gallery && string.IsNullOrEmpty(Label("Notice").Text)) Gallery();
            Refresh();
        }

        internal void ContinueFile(string file)
        {
            if (!CanStartCopy()) return;
            Attempt(()=>{
                var starter = Starter.Read(creations,file);
                string content = starter?.Hint;
                if (content == null) {
                    content = Encoding.UTF8.GetString(creations.Read(file,128*1024));
                    if (Path.GetExtension(file) == ".html") content = Creations.Original(content);
                }
                var title = Path.GetFileNameWithoutExtension(file);
                KeepChat(new List<Turn> { new Turn("user","Start with a copy of " + title + "."),
                    new Turn("assistant",content){ Creation=creations.Copy(file) } });
            });
        }

        internal void Gallery()
        {
            if (Busy || server != null) return;
            ShowLibrary(false);
            var gallery = Get<ScrollViewer>("Gallery");
            gallery.Visibility=Visibility.Visible;
            gallery.ScrollToTop();
            Get<StackPanel>("Composer").Visibility=Get<ScrollViewer>("Scroll").Visibility=Visibility.Collapsed;
            Button("CreationsButton").Foreground=Brush("Violet");
            Label("Location").Text=@"Documents\Arcane Creations";
            Label("Location").ToolTip=creations.Root;
            var projects=Get<StackPanel>("Projects");
            projects.Children.Clear();
            Notice("");
            Refresh();
            Attempt(()=>{
                foreach (var group in creations.Recent().GroupBy(f=>Path.GetDirectoryName(f))) {
                    var file=group.First();
                    var bar = new DockPanel { Margin=new Thickness(0,12,0,0) };
                    var folder = ActionButton("Open folder",()=>Reveal(file));
                    DockPanel.SetDock(folder,Dock.Right);
                    bar.Children.Add(folder);
                    if (new[]{".txt",".scad",".html"}.Contains(Path.GetExtension(file))) {
                        var copy = ActionButton("Start with a copy",()=>ContinueFile(file));
                        DockPanel.SetDock(copy,Dock.Right);
                        bar.Children.Add(copy);
                    }
                    bar.Children.Add(new TextBlock { Text=group.Key, TextTrimming=TextTrimming.CharacterEllipsis,
                        FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center });
                    projects.Children.Add(bar);
                    projects.Children.Add(FileCard(file,true));
                    if (group.Count() > 1) {
                        var older = new StackPanel();
                        foreach (string version in group.Skip(1)) older.Children.Add(FileCard(version,true));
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
