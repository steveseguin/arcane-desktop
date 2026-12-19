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
        readonly string path;
        byte[] previous;
        internal bool Enabled => previous != null;
        internal SavedChats(string path) { this.path = path; }

        byte[] Read()
        {
            if (!File.Exists(path)) return null;
            using (var stream = File.OpenRead(path)) {
                if (stream.Length > MaxBytes + 4096) throw new InvalidDataException();
                using (var reader = new BinaryReader(stream)) return reader.ReadBytes((int)stream.Length);
            }
        }

        internal List<List<Turn>> Load()
        {
            var result = new List<List<Turn>>();
            var bytes = Read();
            if (bytes == null) return result;
            var plain = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            using (var reader = new BinaryReader(new MemoryStream(plain))) {
                int version = reader.ReadInt32();
                if (version != 1 && version != 2) throw new InvalidDataException();
                while (reader.BaseStream.Position < plain.Length) {
                    int n = reader.ReadInt32();
                    if (result.Count >= MaxChats || n <= 0 || n > 512 || n % 2 != 0) throw new InvalidDataException();
                    var chat = new List<Turn>();
                    for (int i = 0; i < n; i++) {
                        var turn = new Turn(i % 2 == 0 ? "user" : "assistant", reader.ReadString());
                        if (version == 2 && reader.ReadBoolean()) turn.Creation = reader.ReadString();
                        chat.Add(turn);
                    }
                    result.Add(chat);
                }
            }
            previous = bytes;
            return result;
        }

        static byte[] Encode(IEnumerable<List<Turn>> chats)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream)) {
                var snapshot = chats.ToList();
                bool links = snapshot.Any(chat=>chat.Any(turn=>turn.Creation != null));
                writer.Write(links ? 2 : 1);
                int count = 0;
                foreach (var chat in snapshot) {
                    if (chat.Count == 0 || chat.Count > 512 || chat.Count % 2 != 0 ||
                        chat.Where((t,i) => t.Role != (i % 2 == 0 ? "user" : "assistant") ||
                            t.Raw || t.Files.Count != 0 || t.Calls.Count != 0 || t.Notice != null ||
                            string.IsNullOrWhiteSpace(t.Text)).Any()) continue;
                    if (stream.Length + 4 + chat.Sum(t => (long)Encoding.UTF8.GetByteCount(t.Text) +
                        Encoding.UTF8.GetByteCount(t.Creation ?? "") + 11) > MaxBytes)
                        continue;
                    writer.Write(chat.Count);
                    foreach (var turn in chat) {
                        writer.Write(turn.Text);
                        if (!links) continue;
                        writer.Write(turn.Creation != null);
                        if (turn.Creation != null) writer.Write(turn.Creation);
                    }
                    if (++count >= MaxChats) break;
                }
                return ProtectedData.Protect(stream.ToArray(), null, DataProtectionScope.CurrentUser);
            }
        }

        internal void Save(IEnumerable<List<Turn>> chats)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // Serialize writers and reject a stale window after another window clears history.
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)) {
                var current = Read();
                if (Enabled ? current == null || !previous.SequenceEqual(current) : current != null)
                    throw new IOException("Saved chats changed in another window. Reopen Desktop.");
                if (chats == null) {
                    File.Delete(path);
                    previous = null;
                    return;
                }
                var bytes = Encode(chats);
                string temp = path + "." + Guid.NewGuid() + ".tmp";
                try {
                    File.WriteAllBytes(temp, bytes);
                    if (Enabled) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    previous = bytes;
                } finally { File.Delete(temp); }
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
