using System;
using System.IO;
using System.Text;
using System.Windows;

namespace ArcaneDesktop
{
    internal static class BenchmarkExport
    {
        // Only fixed catalog hints can leave this method. A name and size are
        // insufficient to certify checkpoint identity or calibrate other runs.
        internal static string Create(string file, long bytes, string arch, string device, bool baseline,
            int context, int promptTokens, int? reusedTokens, double? promptMs, int outputTokens,
            double? decodeTokS, double? firstVisibleMs, double elapsedMs, bool images)
        {
            string model = null, quantization = null;
            switch (Path.GetFileName(file)?.ToLowerInvariant()) {
                case "gemma-4-12b-it-q8_0.gguf" when arch=="gemma4":
                    model="google/gemma-4-12B-it"; quantization="Q8_0"; break;
                case "gemma-4-e4b-it-q8_0.gguf" when arch=="gemma4":
                    model="google/gemma-4-E4B-it"; quantization="Q8_0"; break;
                case "muse-glimmer-1.5-30b-int4-q4_k.gguf" when arch=="muse-glimmer":
                    model="meta-models/Muse-Glimmer-1.5-30B"; quantization="INT4-Q4_K"; break;
                case "qwen4-35b-a3b-ud-q4_k_xl-00001-of-00002.gguf" when arch=="qwen4exp":
                    model="Qwen/Qwen4-35B-A3B"; quantization="UD-Q4_K_XL"; break;
            }
            string gpu = device?.EndsWith(" · Xe-LPG",StringComparison.Ordinal)==true ? "xe_lpg" :
                device?.IndexOf("B70",StringComparison.OrdinalIgnoreCase)>=0 ? "b70" : "unknown";
            return Json.Write(new {
                schema="arcane.desktop.measurement.v1", model, quantization,
                firstFileBytes=model==null ? (long?)null : bytes, gpu, baseline, images, context,
                promptTokens, reusedTokens, promptMs, outputTokens, decodeTokS, firstVisibleMs, elapsedMs
            });
        }

        internal static void Save(Window owner, string json)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog {
                Title="Save performance data for ML Bottleneck", FileName="arcane-measurement.json",
                Filter="JSON file (*.json)|*.json", DefaultExt=".json"
            };
            if (dialog.ShowDialog(owner)!=true) return;
            try { File.WriteAllText(dialog.FileName,json,new UTF8Encoding(false)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                MessageBox.Show(owner,"Could not save the measurement. Check the destination and try again.","Arcane");
            }
        }
    }
}
