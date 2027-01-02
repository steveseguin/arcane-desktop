using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcaneDesktop
{
    // Use the Windows PDF content filter on a read-only snapshot. Never launch
    // the registered PDF viewer, resolve links or ask for embedded documents.
    internal static class ProjectPdf
    {
        static readonly Guid WindowsPdf = new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5");
        static readonly Guid Storage = new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC");

        [DllImport("shlwapi.dll",ExactSpelling=true)]
        static extern IntPtr SHCreateMemStream(byte[] buffer, int length);

        [ComImport,Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithStream
        {
            void Initialize(IntPtr stream, uint mode);
        }

        // STAT_CHUNK from filter.h. Desktop is x64.
        [StructLayout(LayoutKind.Explicit,Size=64)]
        struct Chunk
        {
            [FieldOffset(4)] internal int Break;
            [FieldOffset(8)] internal uint Flags;
            [FieldOffset(16)] internal Guid Property;
            [FieldOffset(40)] internal int Id;
        }

        [ComImport,Guid("89BCB740-6119-101A-BCB7-00DD010655AF"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFilter
        {
            void Init(uint flags, uint count, IntPtr attributes, out uint filterFlags);
            [PreserveSig] int GetChunk(out Chunk chunk);
            [PreserveSig] int GetText(ref int size, IntPtr buffer);
        }

        internal static string Extract(byte[] bytes, int maxChars)
        {
            if (bytes==null || bytes.Length<5 || Encoding.ASCII.GetString(bytes,0,5)!="%PDF-")
                throw new ProjectDocuments.ReadFailure("Missing PDF header.");
            if (maxChars<=0) throw new ProjectDocuments.ReadFailure("PDF contains too much text.");
            object obj=null;
            IntPtr stream=IntPtr.Zero,buffer=IntPtr.Zero;
            try {
                var clsid=Type.GetTypeFromCLSID(WindowsPdf);
                if (clsid==null) throw new ProjectDocuments.ReadFailure("The Windows PDF text filter is unavailable.");
                obj=Activator.CreateInstance(clsid);
                stream=SHCreateMemStream(bytes,bytes.Length);
                if (stream==IntPtr.Zero) throw new ProjectDocuments.ReadFailure("Cannot copy the PDF.");
                ((IInitializeWithStream)obj).Initialize(stream,0);
                var filter=(IFilter)obj;
                const uint noEmbedded=2048, normalizeSpaces=8;
                filter.Init(noEmbedded|normalizeSpaces,0,IntPtr.Zero,out _);
                const int end=unchecked((int)0x80041700), noMore=unchecked((int)0x80041701), last=0x41709;
                const int size=4096;
                buffer=Marshal.AllocHGlobal(size*2);
                var result=new StringBuilder();
                for (int chunkIndex=0;chunkIndex<4096;chunkIndex++) {
                    int status=filter.GetChunk(out var chunk);
                    if (status==end) {
                        if (result.Length==0) throw new ProjectDocuments.ReadFailure("No searchable text. Scanned PDFs need OCR first.");
                        return result.ToString();
                    }
                    Marshal.ThrowExceptionForHR(status);
                    // Only PID_STG_CONTENTS, never author or other metadata.
                    if ((chunk.Flags&1)==0 || chunk.Property!=Storage || chunk.Id!=19) continue;
                    if (chunk.Break!=0 && result.Length!=0) {
                        if ((long)result.Length+Environment.NewLine.Length>maxChars)
                            throw new ProjectDocuments.ReadFailure("PDF contains too much text.");
                        result.AppendLine();
                    }
                    while (true) {
                        int n=size;
                        status=filter.GetText(ref n,buffer);
                        if (status==noMore) break;
                        Marshal.ThrowExceptionForHR(status);
                        if (n<=0 || n>size) throw new ProjectDocuments.ReadFailure("Unreadable PDF text.");
                        if ((long)result.Length+n>maxChars) throw new ProjectDocuments.ReadFailure("PDF contains too much text.");
                        result.Append(Marshal.PtrToStringUni(buffer,n));
                        if (status==last) break;
                    }
                }
                throw new ProjectDocuments.ReadFailure("Too many PDF text sections.");
            } catch (COMException e) when (e.ErrorCode==unchecked((int)0x80040154)) {
                throw new ProjectDocuments.ReadFailure("The Windows PDF text filter is unavailable.");
            } catch (Exception e) when (e is COMException || e is InvalidCastException) {
                throw new ProjectDocuments.ReadFailure("Windows could not read this PDF. Check that it opens without a password.");
            } finally {
                if (obj!=null) Marshal.FinalReleaseComObject(obj);
                if (stream!=IntPtr.Zero) Marshal.Release(stream);
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
