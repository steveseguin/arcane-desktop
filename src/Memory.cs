using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal static class PrivateFile
    {
        internal static IDictionary<string,object> Read(string path)
        {
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            return Json.Map(Json.Read(Encoding.UTF8.GetString(bytes)));
        }

        internal static void Write(string path,object value)
        {
            var data=Encoding.UTF8.GetBytes(Json.Write(value));
            var full=Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            string lockPath=full+".wlock";
            FileStream guard=null;
            for (int attempt=0;;attempt++) {
                try {
                    guard=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
                    break;
                } catch (Exception ex) when (attempt<50 && (ex is IOException || ex is UnauthorizedAccessException)) {
                    System.Threading.Thread.Sleep(5);
                }
            }
            using (guard) {
                string temp=full+"."+Guid.NewGuid().ToString("N");
                try {
                    File.WriteAllBytes(temp,ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
                    if (File.Exists(full)) File.Replace(temp,full,null);
                    else File.Move(temp,full);
                } finally { File.Delete(temp); }
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        // Explicit, editable notes. Only local, interactive model turns can use them.
        const string Everywhere="*";
        const int NoteLength=500;
        readonly Dictionary<string,string> notes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string MemoryPath => Path.ChangeExtension(settings.ServicePath,".memory");
        bool memoryError;

        void InitializeMemory()
        {
            Button("Memory").Click+=(_,e)=>MemoryDialog().ShowDialog();
            if (!File.Exists(MemoryPath)) return;
            try {
                foreach (var pair in PrivateFile.Read(MemoryPath)) {
                    if (!(pair.Value is string value) || value.Length>NoteLength) throw new InvalidDataException();
                    notes.Add(pair.Key,value);
                }
            } catch (Exception) {
                notes.Clear();
                memoryError=true;
                Notice("Couldn’t read saved memory. Open Memory to reset it.");
            }
        }

        internal string ProjectKey() => ProjectKeyFor(History);
        string ProjectKeyFor(List<Turn> chat)
        {
            string folder=Folder(chat);
            if (folder==null) return null;
            try {
                string path=creations.DirectoryFor(folder);
                return path+"|"+Directory.GetCreationTimeUtc(path).Ticks;
            } catch (IOException) { return null; }
              catch (UnauthorizedAccessException) { return null; }
        }

        internal void SaveNote(string key,string value)
        {
            if (value.Length>NoteLength) throw new ArgumentException("Keep your note under 500 characters.");
            var updated=new Dictionary<string,string>(notes,StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(value)) updated.Remove(key);
            else updated[key]=value.Trim();
            if (updated.Count==0) { if (File.Exists(MemoryPath)) File.Delete(MemoryPath); }
            else PrivateFile.Write(MemoryPath,updated);
            notes.Clear();
            foreach (var pair in updated) notes.Add(pair.Key,pair.Value);
            memoryError=false;
            MemoryLabel();
        }

        void MemoryLabel()
        {
            Button("Memory").Content=notes.Count==0 ? "Memory" : "Memory · "+notes.Count;
        }

        internal Generation ForPersonalChat(Generation input,bool interactive)
        {
            if (!interactive || notes.Count==0 || !LocalChat || input.Raw || input.Structured || input.ToolText.Length!=0) return input;
            notes.TryGetValue(Everywhere,out string general);
            string project=null;
            if (notes.Count>1 || general==null) notes.TryGetValue(ProjectKey() ?? "",out project);
            if (general==null && project==null) return input;
            var result=input.Copy();
            result.SystemPrompt=string.Join("\n",new[]{input.SystemPrompt,
                general==null ? null : "My preferences for local chats\n"+general,
                project==null ? null : "Notes for this project\n"+project
            }.Where(s=>!string.IsNullOrEmpty(s)));
            return result;
        }

        internal static string MemoryRequest(string prompt,out bool project,out string note)
        {
            project=false;
            note="";
            var request=Regex.Replace(prompt.Trim(),@"(?i)^(?:please\s+|(?:can|could) you\s+)","");
            if (Regex.IsMatch(request,@"(?i)^what do you remember (?:about (?:me|this project)|for this project)[.?!]?$")) {
                project=Regex.IsMatch(request,@"(?i)this project");
                return "show";
            }
            if (Regex.IsMatch(request,@"(?i)^forget (?:everything about this project|(?:the |my )?(?:notes? for this project|project notes?))[.?!]?$")) {
                project=true;
                return "forget";
            }
            var match=Regex.Match(request,@"(?i)^remember\s+(?:(for this project)[,:]?\s+)?(?:that\s+)?(.+?)(?:\s+(for this project)[.!]?)?$");
            if (!match.Success) return null;
            note=match.Groups[2].Value.Trim();
            project=match.Groups[1].Success || match.Groups[3].Success;
            if (note.Length==0 || note.EndsWith("?") || (!project && !Regex.IsMatch(request,@"(?i)^remember (?:that |my |I )"))) return null;
            return "add";
        }

        bool ReviewMemory(string prompt,bool spoken=false)
        {
            if (!LocalChat || pending.Count!=0) return false;
            string intent=MemoryRequest(prompt,out bool project,out string note);
            if (intent==null) return false;
            if (spoken) CloseCapture();
            var key=project ? ProjectKey() : Everywhere;
            if (key==null) {Notice("Open a project in Creations first. Your general preferences are unchanged.");return true;}
            if (intent=="forget" && !notes.ContainsKey(key)) {Notice("This project has no saved note.",true);return true;}
            string old=notes.TryGetValue(key,out var value) ? value : "";
            string candidate=old.Length==0 ? note : old+"\n"+note;
            if (intent=="add" && candidate.Length>NoteLength) {
                Notice("That would exceed the 500-character note limit. Open Memory to shorten it first.");
                return true;
            }
            bool accepted=false;
            var dialog=MemoryDialog(key,intent,intent=="add" ? candidate : null,()=>accepted=true);
            dialog.ShowDialog();
            if (!spoken && accepted && Prompt.Text.Trim()==prompt) Prompt.Clear();
            return true;
        }

        internal Window MemoryDialog(string initial=null,string intent=null,string proposal=null,Action accepted=null)
        {
            var dialog=AppDialog("Memory",out var panel);
            AppHint(panel,intent=="forget" ? "Forget this project’s note? Your files and existing chats will stay as they are." :
                "Only notes you save here are remembered. They stay on this PC and help with local chats and voice. Answers may repeat them.");
            var current=ProjectKey();
            var keys=new List<string>{Everywhere};
            if (current!=null) keys.Add(current);
            keys.AddRange(notes.Keys.Except(keys,StringComparer.OrdinalIgnoreCase).OrderBy(s=>s));
            var scope=new ComboBox {Padding=new Thickness(6),ItemsSource=keys.Select(key=>key==Everywhere ?
                "All local chats" : Path.GetFileName(key.Split('|')[0])+(key==current ? " · This project" : "")).ToArray()};
            AutomationProperties.SetName(scope,"Where this note applies");
            panel.Children.Add(scope);
            var hint=AppHint(panel,"");
            var field=AppField(panel,100);
            field.MaxLength=NoteLength;
            AutomationProperties.SetName(field,"What should Arcane remember?");
            var status=AppHint(panel,"");
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            panel.Children.Add(actions);
            void Save(string value) {
                try {
                    SaveNote(keys[scope.SelectedIndex],value);
                    accepted?.Invoke();
                    dialog.Close();
                    Notice(value.Length==0 ? "Note forgotten. Existing chats are unchanged." : "Memory saved on this PC.",true);
                } catch (Exception ex) {status.Text=ex.Message;}
            }
            var forget=AppAction(actions,memoryError ? "Reset memory" : "Forget",()=>Save(""));
            AppAction(actions,intent=="show" ? "Done" : "Cancel",()=>{if (intent=="show") accepted?.Invoke();dialog.Close();});
            var save=AppAction(actions,"Save",()=>Save(field.Text.Trim()),true);
            string original="";
            field.TextChanged+=(_,e)=>{
                scope.IsEnabled=intent!="forget" && field.Text==original;
                save.IsEnabled=!memoryError && field.Text!=original;
                status.Text=field.Text.Length+" / "+NoteLength;
            };
            scope.SelectionChanged+=(_,e)=>{
                var key=keys[scope.SelectedIndex];
                bool exists=notes.TryGetValue(key,out string note);
                hint.Text=key==Everywhere ? "For example, “I prefer short answers and metric units.”" :
                    "For example, “This game uses the arrow keys and has no timer.”";
                original=note ?? "";
                field.Text=original;
                status.Text=memoryError ? "Saved memory can’t be read. Reset removes all notes." : field.Text.Length+" / "+NoteLength;
                field.IsEnabled=!memoryError;
                forget.Visibility=intent!="show" && (exists || memoryError) ? Visibility.Visible : Visibility.Collapsed;
                save.IsEnabled=false;
            };
            scope.SelectedIndex=initial==null ? (current==null ? 0 : 1) : keys.IndexOf(initial);
            if (intent=="forget" || intent=="show") {
                field.IsReadOnly=true;
                scope.IsEnabled=intent=="show";
                save.Visibility=Visibility.Collapsed;
            }
            if (proposal!=null && !memoryError) {
                field.Text=proposal;
                field.CaretIndex=field.Text.Length;
                field.ScrollToEnd();
                hint.Text="Review your updated note before saving.";
            }
            return dialog;
        }
    }
}
