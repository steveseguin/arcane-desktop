using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed class Attachment
    {
        internal const int MaxBytes = 32 * 1024 * 1024;
        internal readonly string Name, Kind, Format;
        internal readonly byte[] Data;
        internal readonly BitmapSource Preview;
        internal Attachment(string name, byte[] data, Features caps, bool audioWebm = false)
        {
            Name = Path.GetFileName(name);
            Format = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
            if (Format == "jpg") Format = "jpeg";
            if (new[] {"png","jpeg","webp","svg"}.Contains(Format)) Kind = "image";
            else if (Format == "mp4" || Format == "webm" && !audioWebm) Kind = "video";
            else if (new[] {"wav","mp3","ogg","flac","m4a","aac","webm"}.Contains(Format)) Kind = "audio";
            else throw new ArgumentException("Select a supported image, audio recording or video.");
            if (Kind == "image" && !caps.Images || Kind == "video" && !caps.Video || Kind == "audio" && !caps.Audio)
                throw new ArgumentException("The current model cannot accept " + Kind + ". Check the server’s media helpers.");
            if (data.Length == 0 || data.Length > MaxBytes) throw new ArgumentException("Choose a nonempty file up to 32 MiB.");
            Data = data;
            if (Kind == "image" && (Format == "png" || Format == "jpeg")) {
                using (var input = new MemoryStream(data,false)) {
                    var frame = BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.None).Frames[0];
                    if ((long)frame.PixelWidth * frame.PixelHeight > 16000000) throw new ArgumentException("Choose an image of up to 16 megapixels.");
                    double scale = Math.Min(1.0,160.0 / Math.Max(frame.PixelWidth,frame.PixelHeight));
                    var thumbnail = new TransformedBitmap(frame, new System.Windows.Media.ScaleTransform(scale,scale));
                    var copy = new WriteableBitmap(thumbnail);
                    copy.Freeze();
                    Preview = copy;
                }
            }
        }

        internal object Part()
        {
            var data = Convert.ToBase64String(Data);
            if (Kind == "audio") return new { type="input_audio", input_audio=new { data, format=Format } };
            string url = "data:" + Kind + "/" + (Format == "svg" ? "svg+xml" : Format) + ";base64," + data;
            if (Kind == "image") return new { type="image_url", image_url=new { url } };
            return new { type="video_url", video_url=new { url } };
        }
    }

    internal sealed partial class ChatWindow
    {
        readonly List<Attachment> pending = new List<Attachment>();
        bool CanAttach => !Options.Raw && (Caps.Images || Caps.Video || Caps.Audio);
        void InitializeAttachments()
        {
            Button("Attach").Click += (_,e) => {
                var picker = new OpenFileDialog { Multiselect = true, Title = "Add to this message",
                    Filter = server == null ? "Images|*.png;*.jpg;*.jpeg;*.webp" :
                        "Media|*.png;*.jpg;*.jpeg;*.webp;*.svg;*.mp4;*.webm;*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac" };
                if (picker.ShowDialog(Window) == true) ReadFiles(picker.FileNames);
            };
            var area = Get<StackPanel>("Composer");
            area.AllowDrop = true;
            area.PreviewDragOver += (_,e) => {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effects = CanAttach && !Busy ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            area.PreviewDrop += (_,e) => {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled = true;
                if (CanAttach && !Busy) ReadFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            };
            Prompt.PreviewKeyDown += (_,e) => {
                if (Busy || e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
                try {
                    if (Clipboard.ContainsFileDropList()) {
                        e.Handled = true;
                        ReadFiles(Clipboard.GetFileDropList().Cast<string>());
                    } else if (Clipboard.ContainsImage() && !Clipboard.ContainsText()) {
                        e.Handled = true;
                        if (!Caps.Images) { Notice("Image paste requires a vision model and projector or a vision helper."); return; }
                        var image = Clipboard.GetImage();
                        if (image == null || (long)image.PixelWidth * image.PixelHeight > 16000000)
                            throw new IOException("Paste an image of up to 16 megapixels.");
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(image));
                        using (var stream = new MemoryStream()) {
                            png.Save(stream);
                            AddFiles(new[] { new Attachment("Clipboard.png", stream.ToArray(), Caps) });
                        }
                    }
                } catch (Exception ex) { Notice(ex.Message); }
            };
        }

        void ReadFiles(IEnumerable<string> files)
        {
            try {
                if (!CanAttach) throw new ArgumentException("Media requires a compatible Arcane server.");
                var items = new List<Attachment>();
                long room = Attachment.MaxBytes - pending.Sum(f => f.Data.Length);
                foreach (string file in files) {
                    if ((room -= new FileInfo(file).Length) < 0 || items.Count + pending.Count >= 16)
                        throw new IOException("Choose up to 16 files totaling at most 32 MiB.");
                    bool audio = false;
                    if (Path.GetExtension(file).Equals(".webm", StringComparison.OrdinalIgnoreCase) && Caps.Audio)
                        audio = !Caps.Video || MessageBox.Show(Window,"Use this WebM as audio?", "Arcane",
                            MessageBoxButton.YesNo) == MessageBoxResult.Yes;
                    items.Add(new Attachment(file, File.ReadAllBytes(file), Caps, audio));
                }
                AddFiles(items);
            } catch (Exception ex) { Notice(ex.Message); }
        }

        internal void AddFiles(IEnumerable<Attachment> files)
        {
            var all = pending.Concat(files).ToArray();
            if (all.Length > 16 || all.Sum(f => (long)f.Data.Length) > Attachment.MaxBytes)
                throw new ArgumentException("Choose up to 16 files totaling at most 32 MiB.");
            pending.AddRange(all.Skip(pending.Count));
            Notice("");
            ShowFiles();
        }

        void ShowFiles()
        {
            var list = Get<WrapPanel>("Attachments");
            list.Children.Clear();
            foreach (var file in pending) {
                var content = new DockPanel();
                if (file.Preview != null) content.Children.Add(new Image { Source = file.Preview, Width = 32, Height = 32, Margin = new Thickness(0,0,6,0) });
                var remove = new TextBlock { Text = " ×", VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(remove,Dock.Right);
                content.Children.Add(remove);
                content.Children.Add(new TextBlock { Text = file.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var chip = new Button { Content = content,
                    ToolTip = "Remove " + file.Name, MaxWidth = 192, Foreground = Brush("Violet"), FontSize = 13, Padding = new Thickness(8,4,8,4) };
                System.Windows.Automation.AutomationProperties.SetName(chip,"Remove " + file.Name);
                chip.Click += (_,e) => { pending.Remove(file); ShowFiles(); };
                list.Children.Add(chip);
                if (file.Kind == "audio" && server?.Transcriptions==true) {
                    var speech = new Button { Content = "Transcribe", ToolTip = "Send this recording to " + server.Address,
                        Foreground = Brush("Violet"), FontSize = 13, Padding = new Thickness(6,4,6,4) };
                    speech.Click += async (_,e) => await Transcribe(file);
                    list.Children.Add(speech);
                }
            }
            UpdateSend();
        }

        async Task Transcribe(Attachment file)
        {
            if (Busy) return;
            cancel = new CancellationTokenSource();
            Refresh("Transcribing…");
            try {
                string text = await server.Transcribe(file,cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(text)) throw new IOException("No speech detected.");
                Prompt.Text += (Prompt.Text.Length > 0 ? "\n" : "") + text;
                pending.Remove(file);
                ShowFiles();
            } catch (Exception ex) { Notice(cancel.IsCancellationRequested ? "Transcription cancelled." : ex.Message); }
            finally { EndOperation(); }
        }
    }
}
