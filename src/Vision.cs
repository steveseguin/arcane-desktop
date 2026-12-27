using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArcaneDesktop
{
    internal sealed partial class Worker
    {
        // Pipe I takes a path to tightly packed RGB8, and returns a range of synthetic token IDs.
        // Files live only until the worker has acknowledged or rejected the request.
        internal static string RegisterImage(Attachment file, int ctx, Func<string,string> register)
        {
            if (file.Kind != "image" || file.Format == "svg")
                throw new ArgumentException("Use a raster image for local chat. SVG requires an Arcane server.");
            byte[] pixels;
            int w, h;
            using (var stream = new MemoryStream(file.Data,false)) {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                w = frame.PixelWidth;
                h = frame.PixelHeight;
                if (w <= 0 || h <= 0 || (long)w*h > 16000000)
                    throw new ArgumentException("Choose an image of up to 16 megapixels.");
                BitmapSource source = frame;
                if (Math.Max(w,h) > 1920) {
                    double scale = 1920.0/Math.Max(w,h);
                    source = new TransformedBitmap(frame,new ScaleTransform(scale,scale));
                    w = source.PixelWidth;
                    h = source.PixelHeight;
                }
                var rgb = new FormatConvertedBitmap(source,PixelFormats.Rgb24,null,0);
                pixels = new byte[w*h*3];
                rgb.CopyPixels(pixels,w*3,0);
            }
            int key;
            using (var hash = SHA256.Create()) {
                var header = Encoding.ASCII.GetBytes(w + "x" + h + ":");
                hash.TransformBlock(header,0,header.Length,header,0);
                hash.TransformBlock(pixels,0,pixels.Length,pixels,0);
                hash.TransformFinalBlock(Array.Empty<byte>(),0,0);
                key = BitConverter.ToInt32(hash.Hash,0) & 0x1fffffff;
            }
            var path = Path.Combine(Path.GetTempPath(), "arcane-" + Guid.NewGuid().ToString("N") + ".rgb");
            if (path.Any(char.IsWhiteSpace))
                throw new IOException("The native vision pipe requires a temp path without spaces. Use the Arcane server for this PC.");
            try {
                using (var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    output.Write(pixels,0,pixels.Length);
                var fields = register("I " + key + " " + w + " " + h + " " + path).Split(' ');
                if (fields.Length < 3 || fields[0] != key.ToString() || !int.TryParse(fields[1],out int n) ||
                    !int.TryParse(fields[2],out int first) || n <= 0 || n > ctx || first < 0 || first > int.MaxValue-(n-1))
                    throw new InvalidDataException("Invalid picture token range or image too large for context.");
                return string.Join(" ", Enumerable.Range(first,n));
            } finally { File.Delete(path); }
        }

        // Keep only the count for this worker. Never reuse the registered IDs
        // after a reset or keep a closed chat's image bytes alive.
        readonly ConditionalWeakTable<Attachment,StrongBox<int>> pictureSizes =
            new ConditionalWeakTable<Attachment,StrongBox<int>>();
        int? PictureTokens(Attachment file) =>
            pictureSizes.TryGetValue(file,out var size) ? size.Value : (int?)null;

        string Picture(Attachment file)
        {
            var ids = RegisterImage(file,context,command => Ask(command,"@@IMG"));
            bool lfm = arch.StartsWith("lfm",StringComparison.Ordinal);
            bool imageTags = lfm || arch == "muse-glimmer";
            string start = Encode(imageTags ? "<|image_start|>" : arch == "gemma4" ? "<|image>" : "<|vision_start|>",true);
            string end = Encode(imageTags ? "<|image_end|>" : arch == "gemma4" ? "<image|>" : "<|vision_end|>",true);
            if (int.TryParse(start,out _) && int.TryParse(end,out _)) ids = start + " " + ids + " " + end;
            else if (!lfm) throw new InvalidDataException("No matching vision delimiters in this model.");
            pictureSizes.GetOrCreateValue(file).Value = 1 + ids.Count(c => c == ' ');
            return ids;
        }

        // Replace a unique literal placeholder after native TC formatting. Only splice at token
        // boundaries, recovering any literal text merged into the boundary tokens by the tokenizer.
        string SpliceImages(string formatted, List<KeyValuePair<string,Attachment>> markers)
        {
            if (markers.Count == 0) return formatted;
            var ids = formatted.Split(' ').Select(int.Parse).ToArray();
            var offsets = new int[ids.Length+1];
            var raw = new StringBuilder();
            var bytes = Encoding.GetEncoding(28591);
            for (int i = 0; i < ids.Length; ++i) {
                raw.Append(bytes.GetString(pieces[ids[i]]));
                offsets[i+1] = raw.Length;
            }
            string value = raw.ToString();
            var result = new List<string>();
            int cursor = 0;
            foreach (var pair in markers) {
                int pos = value.IndexOf(pair.Key, StringComparison.Ordinal);
                int end = pos + pair.Key.Length;
                if (pos < offsets[cursor] || value.LastIndexOf(pair.Key,StringComparison.Ordinal) != pos)
                    throw new InvalidDataException("The model did not preserve the image placeholder.");
                while (cursor < ids.Length && offsets[cursor+1] <= pos) result.Add(ids[cursor++].ToString());
                void Literal(int from, int to) {
                    if (to > from) result.Add(Ask("E0 " + BitConverter.ToString(bytes.GetBytes(value.Substring(from,to-from))).Replace("-",""),"@@IDS"));
                }
                Literal(offsets[cursor],pos);
                result.Add(Picture(pair.Value));
                while (cursor < ids.Length && offsets[cursor] < end) cursor++;
                Literal(end,offsets[cursor]);
            }
            result.AddRange(ids.Skip(cursor).Select(i => i.ToString()));
            return string.Join(" ",result);
        }
    }
}
