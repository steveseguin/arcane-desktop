using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArcaneDesktop
{
    // Keep the DirectShow graph and all its COM references on the capture thread.
    // Only frozen, independently owned frames cross into WPF.
    internal static class Camera
    {
        [ComImport, Guid("29840822-5b84-11d0-bd3b-00a0c911ce86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Devices { [PreserveSig] int CreateClassEnumerator(ref Guid kind, out IEnumMoniker list, int flags); }
        [ComImport, Guid("55272a00-42cb-11ce-8135-00aa004bb851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Properties {
            void Read([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Struct)] out object value, IntPtr log);
        }
        [ComImport, Guid("56a86895-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Filter {}
        [ComImport, Guid("56a868a9-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Graph { void AddFilter(Filter filter,[MarshalAs(UnmanagedType.LPWStr)] string name); }
        [ComImport, Guid("93e5a4e0-2d50-11d2-abfa-00a0c9c6e38d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Builder {
            void SetFiltergraph(Graph graph);
            void GetFiltergraph(); void SetOutputFileName();
            void FindInterface(ref Guid pin,ref Guid type,Filter source,ref Guid iid,out Config config);
            void RenderStream(ref Guid category,ref Guid type,[MarshalAs(UnmanagedType.IUnknown)] object source,Filter middle,Filter sink);
        }
        [ComImport, Guid("c6e13340-30ac-11d0-a18c-00a0c9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Config {
            void SetFormat(IntPtr fmt);
            void GetFormat(out IntPtr fmt);
            void GetNumberOfCapabilities(out int n,out int size);
            void GetStreamCaps(int i,out IntPtr fmt,IntPtr data);
        }
        [ComImport, Guid("56a868b1-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface Control { void Run(); void Pause(); void Stop(); }
        [StructLayout(LayoutKind.Sequential)]
        struct Media {
            internal Guid Major, Subtype;
            internal int Fixed, Temporal, Size;
            internal Guid Type;
            internal IntPtr Unknown;
            internal int Length;
            internal IntPtr Format;
        }
        [ComImport, Guid("6B652FFF-11FE-4fce-92AD-0266B5D7C78F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Grabber {
            void SetOneShot(int value);
            void SetMediaType(ref Media type);
            void GetConnectedMediaType(out Media type);
            void SetBufferSamples(int value);
            [PreserveSig] int GetCurrentBuffer(ref int size,IntPtr pixels);
        }

        static object Create(string cls) => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(cls)));
        static void Release(object item) { if (item != null) Marshal.ReleaseComObject(item); }

        internal sealed class Device
        {
            internal string Id, Name;
            public override string ToString() => Name;
        }

        static IEnumerable<IMoniker> Sources()
        {
            var devices = (Devices)Create("62be5d10-60eb-11d0-bd3b-00a0c911ce86");
            IEnumMoniker list = null;
            try {
                Guid kind = new Guid("860bb310-5d01-11d0-bd3b-00a0c911ce86");
                if (devices.CreateClassEnumerator(ref kind,out list,0) != 0) yield break;
                var item = new IMoniker[1];
                while (list.Next(1,item,IntPtr.Zero) == 0) {
                    try { yield return item[0]; }
                    finally { Release(item[0]); }
                }
            } finally { Release(list); Release(devices); }
        }

        internal static List<Device> List()
        {
            var result = new List<Device>();
            foreach (var device in Sources()) {
                object bag = null;
                try {
                    Guid key = typeof(Properties).GUID;
                    device.GetDisplayName(null,null,out var id);
                    device.BindToStorage(null,null,ref key,out bag);
                    ((Properties)bag).Read("FriendlyName",out var name,IntPtr.Zero);
                    result.Add(new Device { Id=id, Name=(string)name });
                } catch (COMException) { }
                finally { Release(bag); }
            }
            return result;
        }

        static object Open(string id)
        {
            foreach (var device in Sources()) {
                device.GetDisplayName(null,null,out var key);
                if (key != id) continue;
                Guid iid=typeof(Filter).GUID;
                device.BindToObject(null,null,ref iid,out var source);
                return source;
            }
            throw new IOException("Camera disconnected. Connect it and try again.");
        }

        // Some virtual cameras negotiate NV12 successfully, then produce no RGB frames.
        // Prefer a modest YUY2 mode when offered. Otherwise let the graph negotiate.
        static void PreferYuy2(Builder capture,Filter source,Guid pin,Guid video)
        {
            Config config=null;
            IntPtr info=IntPtr.Zero, choice=IntPtr.Zero;
            try {
                var iid=typeof(Config).GUID;
                capture.FindInterface(ref pin,ref video,source,ref iid,out config);
                config.GetNumberOfCapabilities(out int n,out int size);
                if (size<=0 || size>65536) return;
                info=Marshal.AllocCoTaskMem(size);
                int best=int.MaxValue;
                for (int i=0;i<n;i++) {
                    config.GetStreamCaps(i,out var m,info);
                    try {
                        var f=Marshal.PtrToStructure<Media>(m);
                        if (f.Subtype!=new Guid("32595559-0000-0010-8000-00aa00389b71") ||
                            f.Type!=new Guid("05589f80-c356-11ce-bf01-00aa0055595a") || f.Length<88) continue;
                        int score=Math.Abs(Marshal.ReadInt32(f.Format,52)-1280);
                        if (score>=best) continue;
                        FreeMedia(choice);
                        choice=m;
                        m=IntPtr.Zero;
                        best=score;
                    } finally { FreeMedia(m); }
                }
                if (choice!=IntPtr.Zero) config.SetFormat(choice);
            } catch (COMException) { }
            finally { FreeMedia(choice); Marshal.FreeCoTaskMem(info); Release(config); }
        }

        static void FreeMedia(IntPtr address)
        {
            if (address==IntPtr.Zero) return;
            var f=Marshal.PtrToStructure<Media>(address);
            Marshal.FreeCoTaskMem(f.Format);
            if (f.Unknown!=IntPtr.Zero) Marshal.Release(f.Unknown);
            Marshal.FreeCoTaskMem(address);
        }

        internal static void Preview(Device device, Action<BitmapSource> show, CancellationToken token,int interval=100)
        {
            object graph=null, builder=null, camera=null, middle=null, sink=null;
            IntPtr buffer=IntPtr.Zero;
            try {
                token.ThrowIfCancellationRequested();
                camera=Open(device.Id);
                graph=Create("e436ebb3-524f-11ce-9f53-0020af0ba770");
                builder=Create("bf87b6e1-8c27-11d0-b3f0-00aa003761c5");
                middle=Create("c1f400a0-3f08-11d3-9f0b-006008039e37");
                sink=Create("c1f400a4-3f08-11d3-9f0b-006008039e37");
                var capture=(Builder)builder;
                capture.SetFiltergraph((Graph)graph);
                foreach (object part in new[] {camera,middle,sink}) ((Graph)graph).AddFilter((Filter)part,null);
                var samples=(Grabber)middle;
                var video=new Guid("73646976-0000-0010-8000-00aa00389b71");
                var pin=new Guid("fb6c4281-0353-11d1-905f-0000c0cc16ba");
                PreferYuy2(capture,(Filter)camera,pin,video);
                var wanted=new Media { Major=video, Subtype=new Guid("e436eb7d-524f-11ce-9f53-0020af0ba770"),
                    Type=new Guid("05589f80-c356-11ce-bf01-00aa0055595a") };
                samples.SetMediaType(ref wanted);
                samples.SetBufferSamples(1);
                capture.RenderStream(ref pin,ref video,camera,(Filter)middle,(Filter)sink);
                samples.GetConnectedMediaType(out var format);
                int width,height;
                try {
                    // VIDEOINFOHEADER.bmiHeader starts at byte 48.
                    if (format.Type!=wanted.Type || format.Subtype!=wanted.Subtype || format.Length<88)
                        throw new IOException("Unsupported camera format.");
                    width=Marshal.ReadInt32(format.Format,52);
                    height=Marshal.ReadInt32(format.Format,56);
                } finally {
                    Marshal.FreeCoTaskMem(format.Format);
                    if (format.Unknown!=IntPtr.Zero) Marshal.Release(format.Unknown);
                }
                if (width<=0 || height==0 || width>8192 || Math.Abs((long)height)>8192 || Math.Abs((long)height*width)>16000000)
                    throw new IOException("Try a camera resolution below 16 megapixels.");
                bool invert=height>0;
                height=Math.Abs(height);
                int stride=(width*3+3)&~3, bytes=stride*height;
                buffer=Marshal.AllocCoTaskMem(bytes);
                var data=new byte[bytes];
                token.ThrowIfCancellationRequested();
                ((Control)graph).Run();
                int timeout=0;
                while (!token.WaitHandle.WaitOne(interval)) {
                    int size=0;
                    if (samples.GetCurrentBuffer(ref size,IntPtr.Zero)<0 || size!=bytes ||
                        samples.GetCurrentBuffer(ref size,buffer)<0 || size!=bytes) {
                        if (++timeout*interval>=6000) throw new IOException("No picture received. Check camera access or try another camera.");
                        continue;
                    }
                    timeout=0;
                    if (invert) {
                        for (int y=0;y<height;y++) Marshal.Copy(IntPtr.Add(buffer,(height-1-y)*stride),data,y*stride,stride);
                    } else Marshal.Copy(buffer,data,0,bytes);
                    var frame=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr24,null,data,stride);
                    frame.Freeze();
                    show(frame);
                }
            } finally {
                try { if (graph!=null) ((Control)graph).Stop(); } catch (COMException) { }
                Marshal.FreeCoTaskMem(buffer);
                Release(builder); Release(graph); Release(sink); Release(middle); Release(camera);
            }
        }
    }
}
