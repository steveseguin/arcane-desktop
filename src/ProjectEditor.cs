using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        Action saveProject;
        readonly Dictionary<string,Starter> designs = new Dictionary<string,Starter>(StringComparer.OrdinalIgnoreCase);

        Starter Design(string file)
        {
            if (file == null || !file.EndsWith(".html",StringComparison.OrdinalIgnoreCase)) return null;
            if (!designs.TryGetValue(file,out var item)) {
                try { item=Starter.Read(creations,file); }
                catch (Exception) { return null; }
                if (designs.Count>=128) designs.Clear();
                designs[file]=item;
            }
            return item;
        }

        // Paint small previews from the actual project data. Never execute a web
        // page or load its external resources while listing the user's files.
        ImageSource Thumbnail(string file,Starter item)
        {
            if (item==null && Regex.IsMatch(file,@"\.(png|jpe?g|webp)$",RegexOptions.IgnoreCase)) {
                try {
                    using (var input=new MemoryStream(creations.Read(file,Attachment.MaxBytes))) {
                        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.None);
                        if (decoder.Frames.Count==0) return null;
                        var frame=decoder.Frames[0];
                        if (frame.PixelWidth<=0 || frame.PixelHeight<=0 || (long)frame.PixelWidth*frame.PixelHeight>16000000) return null;
                        input.Position=0;
                        var image=new BitmapImage();
                        image.BeginInit();
                        image.StreamSource=input;
                        image.CacheOption=BitmapCacheOption.OnLoad;
                        if (frame.PixelWidth>=frame.PixelHeight) image.DecodePixelWidth=164;
                        else image.DecodePixelHeight=164;
                        image.EndInit();
                        image.Freeze();
                        return image;
                    }
                } catch (Exception) { return null; }
            }
            var draw=new DrawingVisual();
            using (var dc=draw.RenderOpen()) {
                var color=(Color)ColorConverter.ConvertFromString(item?.color ?? "purple");
                if (item==null || item.color=="purple") color=Color.FromRgb(105,77,211);
                else if (item.color=="pink") color=Color.FromRgb(205,75,148);
                var ink=new SolidColorBrush(color);
                void Box(Brush brush,double x,double y,double w,double h,double r=0) =>
                    dc.DrawRoundedRectangle(brush,null,new Rect(x,y,w,h),r,r);
                void Shape(Brush brush,string path) => dc.DrawGeometry(brush,null,Geometry.Parse(path));
                Box(Brushes.Lavender,0,0,96,64,7);
                if (item?.kind=="calendar") {
                    Box(Brushes.White,4,4,88,56,4);
                    Box(ink,4,4,88,10,3);
                    var date=new DateTime(item.year,item.month,1);
                    for (int i=0;i<DateTime.DaysInMonth(item.year,item.month);i++) {
                        int pos=i+(int)date.DayOfWeek;
                        Box(string.IsNullOrWhiteSpace(item.notes?[i]) ? Brushes.Lavender : ink,9+pos%7*11.5,17+pos/7*7,9,5,1);
                    }
                } else if (item?.kind=="tray") {
                    double w=75.0*item.width/(item.width+item.depth);
                    double z=Math.Min(26,Math.Max(5,item.height*75.0/(item.width+item.depth)));
                    Point P(double x,double y,double h) => new Point(10+x+y,32+z/2+(x-y-w+37.5)*.35-h);
                    Point a=P(0,0,z),b=P(w,0,z),c=P(w,75-w,z),d=P(0,75-w,z);
                    void Poly(Brush fill,params Point[] points) {
                        var geometry=new StreamGeometry();
                        using(var g=geometry.Open()){g.BeginFigure(points[0],true,true);g.PolyLineTo(points.Skip(1).ToArray(),true,true);}
                        dc.DrawGeometry(fill,null,geometry);
                    }
                    Poly(ink,a,b,c,d);
                    Poly(ink,a,b,P(w,0,0),P(0,0,0));
                    Poly(ink,b,c,P(w,75-w,0),P(w,0,0));
                    dc.PushOpacity(.28);
                    Poly(Brushes.Black,a,b,c,d);
                    Poly(Brushes.White,a,b,P(w,0,0),P(0,0,0));
                    dc.Pop();
                    dc.DrawLine(new Pen(Brushes.White,1.6),a,b);
                    dc.DrawLine(new Pen(Brushes.White,1.6),b,c);
                } else if (item?.kind=="game") {
                    dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(28,25,68),color,70),null,new Rect(0,0,96,64),7,7);
                    foreach (var point in new[]{new Point(23,22),new Point(53,13),new Point(75,32)}) {
                        dc.PushTransform(new TranslateTransform(point.X,point.Y));
                        Shape(Brushes.Gold,"M0,-7 L2,-2 7,-2 3,1 4,6 0,3 -4,6 -3,1 -7,-2 -2,-2Z");
                        dc.Pop();
                    }
                    Shape(Brushes.Lavender,"M33,45 A14,12 0 0 0 61,45 Z");
                    Box(Brushes.White,30,44,34,3,1);
                    Box(Brushes.MidnightBlue,42,49,2,2,1);Box(Brushes.MidnightBlue,50,49,2,2,1);
                } else {
                    Box(Brushes.White,26,6,44,52,3);
                    Box(ink,33,15,20,4,2);
                    for (int i=0;i<5;i++) Box(Brushes.LightSteelBlue,33,25+i*5,i==4?16:30,2,1);
                }
            }
            var result=new RenderTargetBitmap(192,128,192,192,PixelFormats.Pbgra32);
            result.Render(draw);
            result.Freeze();
            return result;
        }

        void CloseProject()
        {
            saveProject=null;
            Get<Grid>("ProjectOverlay").Visibility=Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled=true;
            Get<StackPanel>("ProjectFields").Children.Clear();
            if (!InGallery) Prompt.Focus();
        }

        internal void EditProject(string file)
        {
            if (Busy || server!=null) return;
            Attempt(()=>{
                var item=Starter.Read(creations,file);
                var fields=Get<StackPanel>("ProjectFields");
                var group=Path.GetDirectoryName(file);
                string title=Path.GetFileNameWithoutExtension(file);
                var hint=Label("ProjectHint");
                hint.Text="Your original will stay in Creations.";
                fields.Children.Clear();
                void Row(string label,Control control) {
                    var row=new DockPanel {Margin=new Thickness(0,3,0,3)};
                    row.Children.Add(new TextBlock {Text=label,Width=112,VerticalAlignment=VerticalAlignment.Center});
                    AutomationProperties.SetName(control,label);
                    row.Children.Add(control);
                    fields.Children.Add(row);
                }
                TextBox Input(string label,string text,int max=100) {
                    var box=new TextBox {Text=text,MaxLength=max,Style=(Style)Window.Resources["Input"]};
                    Row(label,box);
                    return box;
                }
                ComboBox Pick(string label,string[] values,int selected) {
                    var combo=new ComboBox {ItemsSource=values,SelectedIndex=selected,Padding=new Thickness(8,6,8,6)};
                    Row(label,combo);
                    return combo;
                }
                Action apply=null;
                TextBox document=null;
                if (item==null) {
                    if (!file.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)) return;
                    document=new TextBox {Style=(Style)Window.Resources["Input"],Text=Encoding.UTF8.GetString(creations.Read(file,128*1024)),
                        TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,Height=300,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                    AutomationProperties.SetName(document,"Document");
                    fields.Children.Add(document);
                } else {
                    var colors=new[]{"purple","blue","green","pink","orange","red"};
                    var color=Pick("Color",colors,Array.IndexOf(colors,item.color));
                    apply=()=>item.color=(string)color.SelectedItem;
                    if (item.kind=="game") {
                        var speed=Pick("Speed",new[]{"Normal","Fast","Very fast"},item.speed-1);
                        apply+=()=>item.speed=speed.SelectedIndex+1;
                    } else if (item.kind=="tray") {
                        var width=Input("Width (mm)",item.width.ToString(),3);
                        var depth=Input("Depth (mm)",item.depth.ToString(),3);
                        var height=Input("Height (mm)",item.height.ToString(),3);
                        apply+=()=>{
                            if (!int.TryParse(width.Text,out int w)||!int.TryParse(depth.Text,out int d)||!int.TryParse(height.Text,out int h))
                                throw new IOException("Enter whole millimeters.");
                            item.width=w;item.depth=d;item.height=h;
                        };
                    } else {
                        var days=new List<TextBox>();
                        var import=ActionButton("Import calendar\u2026",()=>{
                            var picker=new OpenFileDialog {Filter="Arcane calendar|*.html",Title="Choose your downloaded calendar"};
                            if (picker.ShowDialog(Window)!=true) return;
                            try {
                                const int maxCalendarBytes=1024*1024;
                                byte[] raw;
                                using (var stream=new FileStream(picker.FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                                    if (stream.Length>maxCalendarBytes) throw new IOException("Choose a calendar under 1 MB.");
                                    using (var buffer=new MemoryStream()) {
                                        var chunk=new byte[81920];
                                        int n;
                                        long total=0;
                                        while ((n=stream.Read(chunk,0,chunk.Length))>0) {
                                            total+=n;
                                            if (total>maxCalendarBytes) throw new IOException("Choose a calendar under 1 MB.");
                                            buffer.Write(chunk,0,n);
                                        }
                                        raw=buffer.ToArray();
                                    }
                                }
                                var copy=Starter.Decode(Encoding.UTF8.GetString(raw));
                                if (copy?.kind!="calendar" || copy.month!=item.month || copy.year!=item.year)
                                    throw new IOException("Choose an Arcane calendar for "+item.Title+".");
                                for (int i=0;i<days.Count;i++) days[i].Text=copy.notes!=null && i<copy.notes.Length ? copy.notes[i]??"" : "";
                                color.SelectedIndex=Array.IndexOf(colors,copy.color);
                                hint.Text="Review the imported days, then save.";
                            } catch(Exception ex){hint.Text=ex.Message;}
                        });
                        fields.Children.Add(import);
                        for (int i=0;i<DateTime.DaysInMonth(item.year,item.month);i++){
                            var day=new DateTime(item.year,item.month,i+1);
                            var box=Input(day.ToString("ddd d",CultureInfo.CurrentCulture),item.notes!=null && i<item.notes.Length ? item.notes[i]??"" : "",800);
                            box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;
                            days.Add(box);
                        }
                        apply+=()=>{
                            item.notes=new string[31];
                            for(int i=0;i<days.Count;i++) item.notes[i]=days[i].Text;
                        };
                    }
                }
                Label("ProjectTitle").Text="Edit "+(item?.Title??title);
                saveProject=()=>{
                    try {
                        apply?.Invoke();
                        var relative=item!=null?item.Save(creations,group):
                            creations.Save(group,Regex.Replace(title,@" \(\d+\)$",""),".txt",Encoding.UTF8.GetBytes(document.Text));
                        CloseProject();
                        designs.Clear();
                        bool historySaved=true;
                        var target=InGallery && !(workspace!=null && Folder(History)==group)
                            ? localChats.FirstOrDefault(c=>Folder(c)==group) : History;
                        if (target!=null) {
                            target.Add(new Turn("user","Save my edits to "+(item?.Title??title)+"."));
                            target.Add(new Turn("assistant",item?.Updated??DocumentEditReceipt){Creation=relative});
                            if (InGallery) {
                                if (target==History && workspace!=null) historySaved=SaveWorkspace();
                                else if (saved.Enabled) historySaved=StoreHistory(localChats);
                                if (target==History) Redraw();
                            } else {
                                ParkDraft();
                                historySaved=KeepChat(History);
                            }
                        }
                        var warning=historySaved ? "" : " "+Label("Notice").Text;
                        if (InGallery) Gallery();
                        Notice("Saved "+Path.GetFileName(relative)+" in Creations."+warning,historySaved);
                    } catch(Exception ex) {hint.Text=ex.Message;}
                };
                Get<Grid>("Workspace").IsEnabled=false;
                Get<Grid>("ProjectOverlay").Visibility=Visibility.Visible;
                Button("ProjectCancel").Focus();
            });
        }
    }
}
