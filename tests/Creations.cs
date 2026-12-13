using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task CreationChecks()
    {
        var dir = Directory.CreateDirectory(Path.GetFullPath("build/creations-" + Guid.NewGuid())).FullName;
        var prefs = new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(dir,"Arcane Creations")
        };
        var files = new Creations(prefs.CreationsRoot);
        var chat = new ChatWindow(prefs);
        var win = chat.Window;
        string Current() => chat.History.Last().Creation;
        async Task Send(string text) {
            chat.Prompt.Text = text;
            await chat.Send();
            string notice = ((TextBlock)win.FindName("Notice")).Text;
            if (chat.Prompt.Text.Length != 0 || chat.History.Count == 0 || Current() == null)
                throw new Exception(text + " failed. " + notice);
        }
        void Example(string name) => File.Copy(files.Resolve(Current()),"build/" + name + ".html",true);
        try {
            Check(!Directory.Exists(files.Root),"no project folders on launch");
            ((Button)win.FindName("Game")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(chat.Prompt.Text == Starter.Game && !Directory.Exists(files.Root),"editable starter before saving");
            await Send(chat.Prompt.Text);
            var game = Current();
            var first = chat.History.Last();
            Check(Starter.Read(files,game).kind == "game" && chat.Engine == null,"offline game in Documents");
            Snapshot(win,"creation");
            Example("game");
            await Send("Make it faster");
            var faster = Current();
            Check(faster != game && Path.GetDirectoryName(faster) == Path.GetDirectoryName(game) &&
                Starter.Read(files,game).speed == 1 && Starter.Read(files,faster).speed == 2,"keep earlier version");
            var original = chat.History;
            chat.Branch(first);
            Check(chat.History.Count == 2 && original.Count == 4 && Path.GetDirectoryName(Current()) != Path.GetDirectoryName(game),
                "new chat from an earlier message has its own folder");
            await Send("Make it blue");
            Check(Starter.Read(files,Current()).color == "blue" && Starter.Read(files,game).color == "purple","edit copy independently");
            chat.DeleteChat(chat.History);
            var remove = (CheckBox)win.FindName("RemoveFolder");
            Check(remove.IsChecked == false,"deleting a chat keeps files by default");
            Snapshot(win,"delete-chat",844,580);
            remove.IsChecked = true;
            ((Button)win.FindName("ConfirmDelete")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(File.Exists(files.Resolve(game)) && Directory.EnumerateDirectories(Path.Combine(files.Root,Creations.Removed)).Count()==1,
                "reversible removal leaves original intact");
            chat.SelectChat(new List<Turn>());
            await Send("Make a calendar for February 2028");
            Check(Starter.Read(files,Current()).month == 2,"calendar uses requested month");
            await Send("Add Skating on the 29th");
            Check(Starter.Read(files,Current()).notes[28]=="Skating","add calendar entry by conversation");
            Example("calendar");
            await Send("Next month");
            Check(Starter.Read(files,Current()).month == 3 && Starter.Read(files,Current()).notes == null,"follow-up month");
            chat.SelectChat(new List<Turn>());
            await Send(Starter.Tray);
            Example("tray");
            await Send("Make it 120 x 75 x 30 mm.");
            Check(Starter.Read(files,Current()).width == 120,"resize printable tray");
            Snapshot(win,"tray-compact",844,580);
            chat.Gallery();
            Snapshot(win,"gallery");
            chat.ContinueFile(game);
            Check(Current() != game && Starter.Read(files,Current()).kind == "game","reopen creation without saved chats");
            string html="<html><title>My stars</title><body><button onclick=\"this.textContent='Played'\">Play</button></body></html>";
            string preview=files.SaveAnswer(null,"```html\n" + html + "\n```",".html");
            string outer=File.ReadAllText(files.Resolve(preview));
            Check(outer.Contains("sandbox=\"allow-scripts\"") && !outer.Contains("<button") && !outer.Contains("allow-same-origin"),
                "generated HTML remains inside a browser frame");
            File.Copy(files.Resolve(preview),"build/preview.html",true);
            chat.ContinueFile(preview);
            Check(chat.History.Last().Text == html,"reopen generated page source");
            string copiedPage = files.Resolve(Current());
            chat.DeleteChat(chat.History);
            ((Button)win.FindName("ConfirmDelete")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(File.Exists(copiedPage) && chat.History.Count==0,"delete chat only keeps the real file");
            Check(Creations.Intent("Explain how a game works",null)==null && Creations.Intent("Make a racing game",null)==".html" &&
                Creations.Intent("Write me a story about music",null)==".txt" && Creations.Source("<html>unfinished",".html")==null,
                "only complete responses to creation requests are saved");
            string doc=files.SaveAnswer(null,"NUL",".txt");
            Check(File.ReadAllText(files.Resolve(doc))=="NUL","reserved Windows device names replaced");
            foreach (var path in new[]{@"..\a.html",@"bad\..\a.html",@"a\b.exe",@"C:\a.html",@"a\b:stream.txt",@"a\CON.txt"}) {
                try { files.Resolve(path); throw new Exception("Unexpected path " + path); }
                catch (IOException) {}
            }
            Check(Computer.Parse("unmute speakers").Mute == false && Computer.Parse("mute").Mute == true &&
                Computer.Parse("Set the volume to 45%").Percent == 45 && Computer.Parse("volume up").Delta == 5 &&
                Computer.Parse("next song").Media == 11 && Computer.Parse("stop music").Media == 13 &&
                Computer.Parse("play").Media == 46 && Computer.Parse("Pause").Media == 47 &&
                Computer.Parse("open http://127.0.0.1:8123/").Address == "http://127.0.0.1:8123/" &&
                Computer.Parse("open example.org/Hello?x=1").Address == "https://example.org/Hello?x=1",
                "direct speaker, playback and browser commands");
            Check(new[]{"Explain how to unmute","play a game","volume 101%","open file:///c:/test","open javascript:alert(1)",
                "Open https://example.org\nthen open another page","open https://user:pass@example.org"}.All(s=>Computer.Parse(s)==null),
                "conversation and other protocols stay out of PC controls");

            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer)) {
                writer.Write(1); writer.Write(2); writer.Write("Old question"); writer.Write("Old answer");
                File.WriteAllBytes(prefs.HistoryPath,ProtectedData.Protect(buffer.ToArray(),null,DataProtectionScope.CurrentUser));
            }
            var store = new SavedChats(prefs.HistoryPath);
            var old = store.Load().Single();
            store.Save(new[]{old,original});
            var loaded = new SavedChats(prefs.HistoryPath).Load();
            Check(loaded[0][1].Text=="Old answer" && loaded[1][1].Creation==game && loaded[1][3].Creation==faster,
                "upgrade protected 0.4 chats and reopen creation links");
        } finally {
            win.Close();
            if (Directory.GetParent(dir).FullName == Path.GetFullPath("build") && Path.GetFileName(dir).StartsWith("creations-"))
                Directory.Delete(dir,true);
        }
    }
}
