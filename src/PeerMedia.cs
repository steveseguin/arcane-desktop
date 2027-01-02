using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Allow room for the question, encrypted envelope and base64 expansion.
        // Re-encoding also strips camera and filesystem metadata.
        internal static byte[] PeerPhoto(BitmapSource source)
        {
            if (source==null || source.PixelWidth<=0 || source.PixelHeight<=0)
                throw new IOException("Try a simpler picture.");
            for (int side=320;side>=80;side-=40) {
                double scale=Math.Min(1,side/(double)Math.Max(source.PixelWidth,source.PixelHeight));
                var small=new TransformedBitmap(source,new ScaleTransform(scale,scale));
                var encoder=new JpegBitmapEncoder {QualityLevel=65};
                encoder.Frames.Add(BitmapFrame.Create(small));
                using (var buffer=new MemoryStream()) {
                    encoder.Save(buffer);
                    if (buffer.Length<=9600) return buffer.ToArray();
                }
            }
            throw new IOException("Try a simpler picture.");
        }

        byte[] TakePeerPhoto(AppPages ui,string name) {
            var dialog=AppDialog("Photo for "+name,out var body);
            dialog.Owner=ui.Dialog;
            var hint=AppHint(body,"Camera preview stays on this PC until you send the message.");
            var devices=new ComboBox();
            body.Children.Add(devices);
            var preview=new Image {Height=240,Margin=new Thickness(0,8,0,8)};
            preview.Name="PeerPreview";
            body.Children.Add(preview);
            var row=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            body.Children.Add(row);
            byte[] result=null;
            using (var stop=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                CancellationTokenSource active=null;
                AppAction(row,"Cancel",()=>dialog.Close());
                var take=AppAction(row,"Take photo",()=>{
                    try { result=PeerPhoto((BitmapSource)preview.Source); dialog.Close(); }
                    catch (Exception) { hint.Text="Couldn\u2019t prepare that photo. Try again."; }
                },true);
                take.IsEnabled=false;
                take.Name="PeerTake";
                devices.SelectionChanged+=async (_,e)=>{
                    active?.Cancel();
                    take.IsEnabled=false;
                    preview.Source=null;
                    if (!(devices.SelectedItem is Camera.Device device)) return;
                    using (var capture=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)) {
                        active=capture;
                        var token=capture.Token;
                        try {
                            await Task.Run(()=>Camera.Preview(device,frame=>dialog.Dispatcher.Invoke(()=>{
                                if (!token.IsCancellationRequested) { preview.Source=frame; take.IsEnabled=true; }
                            }),token));
                        } catch (Exception) {
                            if (!token.IsCancellationRequested) hint.Text="Check camera access or try another camera.";
                        } finally { if (active==capture) active=null; }
                    }
                };
                dialog.Loaded+=async (_,e)=>{
                    var token=stop.Token;
                    try {
                        var list=await Task.Run(Camera.List);
                        if (token.IsCancellationRequested) return;
                        if (list.Count==0) { hint.Text="No camera found."; return; }
                        devices.ItemsSource=list;
                        devices.SelectedIndex=0;
                    } catch (Exception) { hint.Text="Camera unavailable."; }
                };
                dialog.Closed+=(_,e)=>stop.Cancel();
                SessionAway+=dialog.Close;
                try { dialog.ShowDialog(); }
                finally { SessionAway-=dialog.Close; }
                return result;
            }
        }

        async Task<string> PeerWords(CancellationToken token,bool english=false) {
            var transcript=MicrophoneTranscript(english,token,_=>{});
            return await Microphone.Listen(token,_=>{},true,transcript);
        }
    }
}
