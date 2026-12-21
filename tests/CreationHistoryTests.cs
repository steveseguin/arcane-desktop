using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static void CheckLongHistory()
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/history-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest") {
            CreationsRoot=Path.Combine(dir,"files")
        };
        var path=prefs.HistoryPath;
        var store=new SavedChats(path);
        List<Turn> Chat(int n) => Enumerable.Range(0,n)
            .Select(i=>new Turn(i%2==0 ? "user" : "assistant","Message "+i)).ToList();
        int Version() => BitConverter.ToInt32(ProtectedData.Unprotect(File.ReadAllBytes(path),null,
            DataProtectionScope.CurrentUser),0);
        void Reject(string limit,params List<Turn>[] chats)
        {
            byte[] before=File.Exists(path) ? File.ReadAllBytes(path) : null;
            try { store.Save(chats); throw new Exception("Accepted oversized history"); }
            catch (IOException ex) {
                Check(ex.Message.Contains(limit) && store.Enabled==(before!=null) &&
                    (before==null ? !File.Exists(path) : before.SequenceEqual(File.ReadAllBytes(path))),
                    "exceeding "+limit+" leaves the previous snapshot and opt-in unchanged");
            }
        }
        try {
            var longChat=Chat(4096);
            var overflow=Chat(4098);
            Reject("4096",overflow);
            var old=Chat(512);
            store.Save(new[]{old});
            Check(Version()==1 && new SavedChats(path).Load().Single().Count==512,"legacy plain history at 512 messages");
            old.Last().Creation=@"Test\Page.html";
            store.Save(new[]{old});
            Check(Version()==2 && new SavedChats(path).Load().Single().Last().Creation==old.Last().Creation,
                "short creation history still uses version 2");
            old.AddRange(Chat(2));
            longChat.Last().Reasoning="private";
            store.Save(new[]{old,longChat});
            var loaded=new SavedChats(path).Load();
            Check(Version()==3 && loaded[0].Count==514 && loaded[0][511].Creation==old[511].Creation &&
                loaded[1].Select(t=>t.Text).SequenceEqual(longChat.Select(t=>t.Text)) &&
                loaded[1].Last().Reasoning.Length==0,"long chats keep complete exchanges and links without reasoning");
            Reject("4096",overflow,old);
            var media=Chat(4098);
            media[0].Files.Add(new Attachment("example.wav",new byte[]{0},new Features { Audio=true }));
            store.Save(new[]{media,Chat(2)});
            Check(Version()==1 && new SavedChats(path).Load().Single().Count==2,
                "an ineligible long media chat does not block eligible chats");
            store.Save(Enumerable.Range(0,30).Select(_=>Chat(2)).Concat(new[]{overflow}));
            Check(Version()==1 && new SavedChats(path).Load().Count==30,
                "only the 30 most recent eligible chats count toward the limits");

            // Eight bytes for the header and count, two string lengths (3+1) and one answer byte.
            var page=new List<Turn>{new Turn("user",new string('a',2*1024*1024-13)),new Turn("assistant","x")};
            store.Save(new[]{page});
            Check(new SavedChats(path).Load().Single()[0].Text==page[0].Text,"an exact 2 MiB snapshot fits");
            page[1].Text="é";
            Reject("2 MiB",page);
            page[1].Text="x";
            Reject("2 MiB",Chat(2),page);
            store.Save(Array.Empty<List<Turn>>());
            Check(store.Enabled && new SavedChats(path).Load().Count==0,"clear chats works after overflow");
            Reject("4096",overflow);
            store.Save(null);
            Check(!store.Enabled && !File.Exists(path),"opt-out works after overflow");

            store.Save(new[]{Chat(2)});
            var window=new ChatWindow(prefs);
            try {
                void Delete(List<Turn> chat) {
                    window.DeleteChat(chat);
                    ((Button)window.Window.FindName("ConfirmDelete")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                var before=File.ReadAllBytes(path);
                window.SelectChat(overflow);
                window.Branch(overflow.Last());
                var largeCopy=window.History;
                var banner=(TextBlock)window.Window.FindName("Notice");
                Check(banner.Text.Contains("4096"),"branching an oversized chat keeps the save warning visible");
                var files=new Creations(prefs.CreationsRoot);
                var doc=files.SaveAnswer(null,"Original text",".txt");
                window.EditProject(doc);
                ((TextBox)((StackPanel)window.Window.FindName("ProjectFields")).Children[0]).Text="Edited text";
                ((Button)window.Window.FindName("ProjectSave")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var edit=largeCopy.Last().Creation;
                Check(banner.Text.Contains("4096") && banner.Text.Contains("in Creations") &&
                    File.ReadAllText(files.Resolve(edit))=="Edited text" && before.SequenceEqual(File.ReadAllBytes(path)),
                    "an editor save reports both the new file and the failed history update");
                File.Delete(files.Resolve(edit));
                File.Delete(files.Resolve(doc));
                Directory.Delete(files.DirectoryFor(Path.GetDirectoryName(doc)));
                Directory.Delete(files.Root);
                window.Branch(largeCopy[1]);
                Delete(window.History);
                var notice=((TextBlock)window.Window.FindName("Notice")).Text;
                Check(notice.Contains("4096") && notice.Contains("Save chats") && before.SequenceEqual(File.ReadAllBytes(path)),
                    "a delete that still exceeds capacity explains recovery and keeps the previous file");
                Delete(largeCopy);
                Check(new SavedChats(path).Load().Count==2 && Version()==1,
                    "deleting the oversized chat resumes saving the remaining chats");
            } finally { window.Window.Close(); }
        } finally {
            File.Delete(path);
            Directory.Delete(dir);
        }
    }
}
