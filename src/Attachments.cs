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
        internal Attachment(string name, byte[] data, Features caps, bool audioWebm = false, Action<BitmapSource> review = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Select a supported image, audio recording or video.");
            if (data == null) throw new ArgumentException("Choose a nonempty file up to 32 MiB.");
            Name = Path.GetFileName(name);
            Format = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
            if (Format == "jpg") Format = "jpeg";
            if (new[] {"png","jpeg","webp","svg"}.Contains(Format)) Kind = "image";
            else if (Format == "mp4" || Format == "webm" && !audioWebm) Kind = "video";
            else if (new[] {"wav","mp3","ogg","flac","m4a","aac","webm"}.Contains(Format)) Kind = "audio";
            else throw new ArgumentException("Select a supported image, audio recording or video.");
            if (caps == null || Kind == "image" && !caps.Images || Kind == "video" && !caps.Video || Kind == "audio" && !caps.Audio)
                throw new ArgumentException("The current model cannot accept " + Kind + ". Check the server\u2019s media helpers.");
            if (data.Length == 0 || data.Length > MaxBytes) throw new ArgumentException("Choose a nonempty file up to 32 MiB.");
            Data = data;
            if (review!=null && (Kind!="image" || Format=="svg")) throw new ArgumentException("Choose a JPEG, PNG or WebP photo.");
            if (Kind == "image" && (Format == "png" || Format == "jpeg" || review!=null)) {
                using (var input = new MemoryStream(data,false)) {
                    var decoder = BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.None);
                    if (decoder.Frames.Count == 0) throw new ArgumentException("Choose a valid JPEG, PNG or WebP photo.");
                    var frame = decoder.Frames[0];
                    if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 || (long)frame.PixelWidth * frame.PixelHeight > 16000000)
                        throw new ArgumentException("Choose an image of up to 16 megapixels.");
                    // Only the review dialog needs the larger image. Keep the normal thumbnail in chat.
                    var source = review==null ? frame : Scaled(frame,1024);
                    review?.Invoke(source);
                    Preview = Scaled(source,160);
                }
            }
        }

        static BitmapSource Scaled(BitmapSource image,int edge)
        {
            if (image == null || image.PixelWidth <= 0 || image.PixelHeight <= 0 || edge <= 0)
                throw new ArgumentException("Choose a valid JPEG, PNG or WebP photo.");
            double scale = Math.Min(1.0,(double)edge / Math.Max(image.PixelWidth,image.PixelHeight));
            var copy = new WriteableBitmap(new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale,scale)));
            copy.Freeze();
            return copy;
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
        bool CanAttach => workspace==null && !Options.Raw && (Caps.Images || Caps.Video || Caps.Audio);
        void InitializeAttachments()
        {
            Button("Attach").Click += (_,e) => {
                var picker = new OpenFileDialog { Multiselect = true, Title = "Add to this message",
                    Filter = !CanAttach ? "Project documents|*.*" : "Media or project documents|*.*|Images|*.png;*.jpg;*.jpeg;*.webp" };
                if (picker.ShowDialog(Window) == true) ReadFiles(picker.FileNames);
            };
            var area = Get<StackPanel>("Composer");
            area.AllowDrop = true;
            area.PreviewDragOver += (_,e) => {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effects = (CanAttach || PlainChat) && !Busy ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            area.PreviewDrop += (_,e) => {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled = true;
                if ((CanAttach || PlainChat) && !Busy) ReadFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            };
            Prompt.PreviewKeyDown += (_,e) => {
                if (Busy || e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
                try {
                    if (Clipboard.ContainsFileDropList()) {
                        e.Handled = true;
                        ReadFiles(Clipboard.GetFileDropList().Cast<string>());
                    } else if (Clipboard.ContainsImage() && !Clipboard.ContainsText()) {
                        e.Handled = true;
                        if (workspace!=null) { Notice("Start a regular chat to attach an image."); return; }
                        if (!Caps.Images) { Notice("Image paste requires a vision model and projector or a vision helper."); return; }
                        var image = Clipboard.GetImage();
                        if (image == null || image.PixelWidth <= 0 || image.PixelHeight <= 0 || (long)image.PixelWidth * image.PixelHeight > 16000000)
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
            if (files == null) return;
            try {
                var paths=files.Where(p=>!string.IsNullOrWhiteSpace(p)).ToArray();
                string[] media={".png",".jpg",".jpeg",".webp",".svg",".mp4",".webm",".wav",".mp3",".ogg",".flac",".m4a",".aac"};
                if (PlainChat && paths.Any(p=>!media.Contains(Path.GetExtension(p),StringComparer.OrdinalIgnoreCase))) {
                    ReviewDocuments(paths);
                    return;
                }
                if (workspace!=null) throw new ArgumentException("Project sources use text documents. Start a regular chat to attach media.");
                if (!CanAttach) throw new ArgumentException("Media requires a compatible Arcane server.");
                var items = new List<Attachment>();
                long room = Attachment.MaxBytes - pending.Sum(f => (long)f.Data.Length);
                foreach (string file in paths) {
                    if (items.Count + pending.Count >= 16 || room <= 0)
                        throw new IOException("Choose up to 16 files totaling at most 32 MiB.");
                    byte[] bytes;
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                        if (stream.Length > room)
                            throw new IOException("Choose up to 16 files totaling at most 32 MiB.");
                        using (var buffer = new MemoryStream()) {
                            var chunk = new byte[81920];
                            int n;
                            long total = 0;
                            while ((n = stream.Read(chunk, 0, chunk.Length)) > 0) {
                                total += n;
                                if (total > room)
                                    throw new IOException("Choose up to 16 files totaling at most 32 MiB.");
                                buffer.Write(chunk, 0, n);
                            }
                            bytes = buffer.ToArray();
                        }
                    }
                    room -= bytes.Length;
                    bool audio = false;
                    if (Path.GetExtension(file).Equals(".webm", StringComparison.OrdinalIgnoreCase) && Caps.Audio)
                        audio = !Caps.Video || MessageBox.Show(Window,"Use this WebM as audio?", "Arcane",
                            MessageBoxButton.YesNo) == MessageBoxResult.Yes;
                    items.Add(new Attachment(file, bytes, Caps, audio));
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
                // Keep each action next to its file even when the row wraps.
                var content = new StackPanel { Orientation=Orientation.Horizontal };
                list.Children.Add(new Border { Child=content,Background=Brush("Pale"),CornerRadius=new CornerRadius(9),
                    Margin=new Thickness(0,0,6,5),Padding=new Thickness(file.Preview==null ? 9 : 4,3,3,3) });
                if (file.Preview!=null) content.Children.Add(new Image { Source=file.Preview,Width=28,Height=28,Margin=new Thickness(0,0,6,0) });
                content.Children.Add(new TextBlock { Text=file.Name,ToolTip=file.Name,MaxWidth=130,FontSize=13,
                    TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center });
                if (file.Kind == "audio" && server?.Transcriptions==true) {
                    var speech=ActionButton("Transcribe",async ()=>await Transcribe(file));
                    speech.ToolTip="Send "+file.Name+" to "+server.Address;
                    System.Windows.Automation.AutomationProperties.SetName(speech,"Transcribe "+file.Name);
                    content.Children.Add(speech);
                }
                var remove=ActionButton("\u00D7",()=>{ pending.Remove(file); ShowFiles(); Prompt.Focus(); });
                remove.Width=remove.Height=28;
                remove.FontSize=17;
                remove.Foreground=Brush("Muted");
                remove.Padding=new Thickness(0);
                remove.ToolTip="Remove "+file.Name;
                System.Windows.Automation.AutomationProperties.SetName(remove,"Remove "+file.Name);
                content.Children.Add(remove);
            }
            UpdateSend();
        }

        async Task Transcribe(Attachment file)
        {
            if (Busy) return;
            var op = new CancellationTokenSource();
            cancel = op;
            Refresh("Transcribing\u2026");
            try {
                string text = await server.Transcribe(file,op.Token);
                op.Token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(text)) throw new IOException("No speech detected.");
                Draft(Prompt.Text + (Prompt.Text.Length > 0 ? "\n" : "") + text);
                pending.Remove(file);
                ShowFiles();
            } catch (Exception ex) { Notice(op.IsCancellationRequested ? "Transcription cancelled." : ex.Message); }
            finally { EndOperation(); }
        }
    }
}
