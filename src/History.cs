using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    // A saved file is also the opt-in. Each snapshot contains complete local text
    // conversations only. The worker, server client and model catalog never read it.
    internal sealed class SavedChats
    {
        const int MaxBytes = 2 * 1024 * 1024;
        const int MaxChats = 30;
        const int LegacyTurns = 512, MaxTurns = 4096;
        readonly string path;
        byte[] previous;
        internal bool Enabled => previous != null;
        internal SavedChats(string path) { this.path = path; }

        byte[] Read()
        {
            try {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (stream.Length > MaxBytes + 4096) throw new InvalidDataException();
                    int expected = (int)stream.Length;
                    byte[] buffer = new byte[expected];
                    int offset = 0;
                    while (offset < expected) {
                        int n = stream.Read(buffer, offset, expected - offset);
                        if (n <= 0) throw new InvalidDataException();
                        offset += n;
                    }
                    return buffer;
                }
            } catch (FileNotFoundException) {
                return null;
            }
        }

        internal List<List<Turn>> Load()
        {
            var result = new List<List<Turn>>();
            var bytes = Read();
            if (bytes == null) return result;
            var plain = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            if (plain.Length < 4 || plain.Length > MaxBytes) throw new InvalidDataException();
            using (var reader = new BinaryReader(new MemoryStream(plain))) {
                int version = reader.ReadInt32();
                if (version < 1 || version > 4) throw new InvalidDataException();
                int limit = version >= 3 ? MaxTurns : LegacyTurns;
                while (reader.BaseStream.Position < plain.Length) {
                    int n = reader.ReadInt32();
                    if (result.Count >= MaxChats || n <= 0 || n > limit || n % 2 != 0) throw new InvalidDataException();
                    var chat = new List<Turn>();
                    for (int i = 0; i < n; i++) {
                        var turn = new Turn(i % 2 == 0 ? "user" : "assistant", reader.ReadString());
                        if (version >= 2 && reader.ReadBoolean()) turn.Creation = reader.ReadString();
                        if (version>=4 && i%2==1) {
                            int mode=reader.ReadByte();
                            if (mode>2 || (mode!=0 && (i<3 || turn.Creation!=null))) throw new InvalidDataException();
                            if (mode!=0) {
                                turn.RepairMode=chat[i-1].RepairMode=mode==1 ? ChatWindow.FixPage : ChatWindow.EditLines;
                                turn.CreationFormat=chat[i-1].CreationFormat=".html";
                                turn.Building=true;
                            }
                        }
                        chat.Add(turn);
                    }
                    result.Add(chat);
                }
            }
            previous = bytes;
            return result;
        }

        static bool Eligible(List<Turn> chat) => chat.Count > 0 && chat.Count % 2 == 0 &&
            !chat.Where((t,i) => t.Role != (i % 2 == 0 ? "user" : "assistant") ||
                t.Raw || t.Files.Count != 0 || t.Calls.Count != 0 || t.Notice != null ||
                string.IsNullOrWhiteSpace(t.Text)).Any();

        // A rejected proposal contains no usable page. Leave this pair out
        // without making the previous project disappear from the next snapshot.
        static List<Turn> CompleteRepairs(List<Turn> chat)
        {
            List<Turn> copy=null;
            for (int i=chat.Count-1;i>=3;i-=2) {
                var t=chat[i];
                if (t.RepairMode==null || t.RepairMode!=chat[i-1].RepairMode ||
                    t.Notice==null || t.Creation!=null || t.Role!="assistant" || chat[i-1].Role!="user") continue;
                if (copy==null) copy=new List<Turn>(chat);
                copy.RemoveRange(i-1,2);
            }
            return copy ?? chat;
        }

        static byte Pending(Turn t,int index) => index<3 || t.Role!="assistant" || t.Creation!=null ? (byte)0 :
            t.RepairMode==ChatWindow.FixPage ? (byte)1 : t.RepairMode==ChatWindow.EditLines ? (byte)2 : (byte)0;

        static IOException Full(string limit) => new IOException("Exceeded "+limit+". No changes saved. "+
            "Copy new text, then delete long chats or turn off Save chats to erase saved history.");

        static byte[] Encode(IEnumerable<List<Turn>> chats)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream)) {
                var snapshot = chats.Select(CompleteRepairs).Where(Eligible).Take(MaxChats).ToList();
                // V3 uses the V2 record layout with a larger message count. Keep
                // writing the older formats whenever an older reader can open them.
                bool longer = snapshot.Any(chat=>chat.Count > LegacyTurns);
                // V4 adds one byte per answer only while an unsaved proposal
                // needs its review controls restored after a restart.
                bool pending=snapshot.Any(chat=>chat.Where((t,i)=>Pending(t,i)!=0).Any());
                bool links = pending || longer || snapshot.Any(chat=>chat.Any(turn=>turn.Creation != null));
                writer.Write(pending ? 4 : longer ? 3 : links ? 2 : 1);
                foreach (var chat in snapshot) {
                    if (chat.Count > MaxTurns) throw Full(MaxTurns+" messages in one chat");
                    // Bound allocations before writing. Check the actual encoded
                    // size including length prefixes and link flags afterwards.
                    if (stream.Length + chat.Sum(t => (long)Encoding.UTF8.GetByteCount(t.Text) +
                        Encoding.UTF8.GetByteCount(t.Creation ?? "")) > MaxBytes) throw Full("2 MiB");
                    writer.Write(chat.Count);
                    for (int i = 0; i < chat.Count; i++) {
                        var turn = chat[i];
                        writer.Write(turn.Text);
                        if (!links) continue;
                        writer.Write(turn.Creation != null);
                        if (turn.Creation != null) writer.Write(turn.Creation);
                        if (pending && turn.Role=="assistant") writer.Write(Pending(turn,i));
                    }
                    if (stream.Length > MaxBytes) throw Full("2 MiB");
                }
                return ProtectedData.Protect(stream.ToArray(), null, DataProtectionScope.CurrentUser);
            }
        }

        internal void Save(IEnumerable<List<Turn>> chats)
        {
            string full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            // Serialize writers and reject a stale window after another window clears history.
            using (new FileStream(full + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)) {
                var current = Read();
                if (Enabled ? current == null || !previous.SequenceEqual(current) : current != null)
                    throw new IOException("Saved chats changed in another window. Reopen Desktop.");
                if (chats == null) {
                    File.Delete(full);
                    previous = null;
                    return;
                }
                var bytes = Encode(chats);
                string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }
                    if (Enabled) File.Replace(temp, full, null);
                    else File.Move(temp, full);
                    previous = bytes;
                } finally {
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (IOException) {}
                    catch (UnauthorizedAccessException) {}
                }
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        SavedChats saved;
        bool historyError;
        internal Func<string,bool> ConfirmHistoryChange;
        void InitializeHistory()
        {
            var toggle = Get<CheckBox>("SaveChats");
            saved = new SavedChats(settings.HistoryPath);
            try {
                localChats.AddRange(saved.Load());
                Recents();
            } catch (Exception) {
                Notice("Could not read saved chats. The file has been left untouched.");
                historyError = true;
                return;
            }
            toggle.IsChecked = saved.Enabled;
            ConfirmHistoryChange = text => MessageBox.Show(Window,text,"Save local chats", MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes;
            // UI Automation changes IsChecked without raising Click.
            bool confirming = false;
            toggle.Checked += ChangeHistory;
            toggle.Unchecked += ChangeHistory;
            bool CanChange() => !closing && !Window.Dispatcher.HasShutdownStarted && server == null && toggle.IsEnabled;
            void ChangeHistory(object sender, RoutedEventArgs e) {
                bool enable = toggle.IsChecked == true;
                if (enable == saved.Enabled) return;
                // Keep the committed state visible and let UI Automation return before opening a modal dialog.
                toggle.IsChecked = saved.Enabled;
                if (confirming || !CanChange()) return;
                confirming = true;
                string text = enable
                    ? "Save up to 30 recent local text chats, including this session, protected by your Windows account? Server chats, media chats, raw prompts and reasoning are excluded."
                    : "Delete saved chats from this PC and stop saving? Open chats stay in memory until you exit. Your creations stay in Documents.";
                Window.Dispatcher.BeginInvoke(new Action(() => {
                    try {
                        if (!CanChange() || !ConfirmHistoryChange(text) || !CanChange()) return;
                        if (StoreHistory(enable ? localChats : null)) {
                            toggle.IsChecked = saved.Enabled;
                            Refresh();
                        }
                    } finally { confirming = false; }
                }));
            }
        }

        bool StoreHistory(List<List<Turn>> list)
        {
            try { saved.Save(list); return true; }
            catch (Exception ex) { Notice("Could not update saved chats. " + ex.Message); return false; }
        }
    }
}
