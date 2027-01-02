using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace ArcaneDesktop
{
    // Read only main document text and explicitly referenced, visible slides
    // and worksheets. Never unpack files, evaluate formulas or fetch links.
    internal sealed class ProjectOffice
    {
        readonly ZipArchive archive;
        readonly int maxChars;
        readonly StringBuilder output=new StringBuilder();
        int remaining, elements=300000;
        ProjectOffice(ZipArchive zip,int limit,int bytes) { archive=zip; maxChars=limit; remaining=bytes; }

        internal static string Extract(byte[] bytes,string format,int maxChars,ref int available)
        {
            if (bytes==null || maxChars<0 || available<=0) throw new InvalidDataException();
            using (var zip=new ZipArchive(new MemoryStream(bytes,false),ZipArchiveMode.Read)) {
                if (zip.Entries.Count>2048) throw new InvalidDataException();
                int budget=Math.Min(16*1024*1024,available);
                var reader=new ProjectOffice(zip,maxChars,budget);
                try {
                    if (format=="docx") reader.Word();
                    else if (format=="pptx") reader.Slides();
                    else reader.Workbook();
                    return reader.output.ToString().Trim();
                } finally {
                    // Failed and empty packages still spend the scan's XML budget.
                    available-=budget-reader.remaining;
                }
            }
        }

        // Enforce the declared uncompressed byte limit on the actual deflate
        // stream so spoofed ZIP headers cannot expand past the XML budget.
        sealed class BoundedReadStream : Stream
        {
            readonly Stream inner;
            readonly long limit;
            long total;
            internal BoundedReadStream(Stream inner,long limit) { this.inner=inner; this.limit=limit; }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => total; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer,int offset,int count)
            {
                if (count<=0) return 0;
                long left=limit-total;
                if (left<=0) {
                    int probe=inner.Read(buffer,offset,1);
                    if (probe>0) throw new InvalidDataException();
                    return 0;
                }
                int ask=(int)Math.Min(count,left);
                int n=inner.Read(buffer,offset,ask);
                total+=n;
                return n;
            }
            public override long Seek(long offset,SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer,int offset,int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                if (disposing) inner.Dispose();
                base.Dispose(disposing);
            }
        }

        void Append(string text)
        {
            if (text==null || text.Length>maxChars-output.Length) throw new InvalidDataException();
            output.Append(text);
        }

        // Limit the actual stream as well as the ZIP's declared size. Reader
        // callbacks never interpret XML as commands, stylesheets or file names.
        void Read(string name,Action<XmlReader> visit)
        {
            var item=archive.GetEntry(name);
            if (item==null || item.Length<=0 || item.Length>remaining) throw new InvalidDataException();
            long limit=item.Length;
            remaining-=(int)limit;
            var settings=new XmlReaderSettings {
                XmlResolver=null, DtdProcessing=DtdProcessing.Prohibit,
                MaxCharactersInDocument=limit, MaxCharactersFromEntities=1024, IgnoreComments=true
            };
            using (var raw=item.Open())
            using (var stream=new BoundedReadStream(raw,limit))
            using (var xml=XmlReader.Create(stream,settings)) {
                while (xml.Read()) {
                    if (xml.NodeType!=XmlNodeType.Element) continue;
                    if (--elements<0 || xml.Depth>96) throw new InvalidDataException();
                    visit(xml);
                }
            }
        }

        static bool On(string value) => value=="true" || value=="1" || value=="on";
        static bool Off(string value) => value=="0" || value=="false" || value=="off";

        void Word()
        {
            bool hidden=false,firstCell=false,firstParagraph=false;
            int skip=-1,cell=-1;
            Read("word/document.xml",x=>{
                if (x.Depth<=skip) skip=-1;
                if (skip>=0) return;
                if (x.Depth<=cell) cell=-1;
                switch (x.LocalName) {
                    case "del": case "moveFrom": case "drawing": case "object": skip=x.Depth; break;
                    case "r": hidden=false; break;
                    case "vanish": hidden=!Off(x.GetAttribute("val",x.NamespaceURI) ?? x.GetAttribute("val")); break;
                    case "tr": Append("\n"); firstCell=true; break;
                    case "tc":
                        if (!firstCell) Append("\t");
                        firstCell=false;
                        firstParagraph=true;
                        cell=x.Depth;
                        break;
                    case "p":
                        if (cell<0) Append("\n");
                        else if (!firstParagraph) Append(" ");
                        firstParagraph=false;
                        break;
                    case "t": if (!hidden) Append(x.ReadString()); break;
                    case "tab": if (!hidden) Append("\t"); break;
                    case "br": case "cr": if (!hidden) Append("\n"); break;
                }
            });
        }

        // Map r:id through package relationships. External references and
        // noncanonical part paths never become filesystem or network reads.
        Dictionary<string,string> Links(string root,string part,params string[] folders)
        {
            var links=new Dictionary<string,string>();
            Read(root+"/_rels/"+part+".xml.rels",x=>{
                if (x.LocalName!="Relationship" ||
                    string.Equals(x.GetAttribute("TargetMode"),"External",StringComparison.OrdinalIgnoreCase)) return;
                string target=x.GetAttribute("Target") ?? "", key=x.GetAttribute("Id");
                string path=target.StartsWith("/") ? target.Substring(1) : root+"/"+target;
                bool matched=false;
                foreach (var folder in folders)
                    if (path.StartsWith(root+"/"+folder+"/",StringComparison.Ordinal)) { matched=true; break; }
                if (key!=null && matched &&
                    path.EndsWith(".xml",StringComparison.Ordinal) && path.Length<256 &&
                    !path.Contains("..") && !path.Contains("\\") && !path.Contains(":")) {
                    if (links.ContainsKey(key)) throw new InvalidDataException();
                    links.Add(key,path);
                }
            });
            return links;
        }

        static string Reference(XmlReader x)
        {
            return x.GetAttribute("id","http://schemas.openxmlformats.org/officeDocument/2006/relationships") ??
                x.GetAttribute("id","http://purl.oclc.org/ooxml/officeDocument/relationships") ?? "";
        }

        void Slides()
        {
            var links=Links("ppt","presentation","slides");
            int page=0;
            Read("ppt/presentation.xml",x=>{
                if (x.LocalName!="sldId") return;
                if (!links.TryGetValue(Reference(x),out string name) || ++page>256) throw new InvalidDataException();
                bool hidden=false;
                Read(name,s=>{
                    if (s.Depth==0) hidden=Off(s.GetAttribute("show"));
                    if (hidden) return;
                    if (s.Depth==0) Append("\nSlide "+page+"\n");
                    if (s.LocalName=="t") Append(s.ReadString());
                    if (s.LocalName=="p" || s.LocalName=="br") Append("\n");
                });
            });
        }

        void Workbook()
        {
            var links=Links("xl","workbook","worksheets","chartsheets","dialogsheets","macrosheets");
            var shared=new List<string>();
            if (archive.GetEntry("xl/sharedStrings.xml")!=null) {
                var text=new StringBuilder();
                int skip=-1;
                Read("xl/sharedStrings.xml",x=>{
                    if (skip>=0 && x.Depth<=skip) skip=-1;
                    if (skip>=0) return;
                    if (x.LocalName=="rPh") { if (!x.IsEmptyElement) skip=x.Depth; return; }
                    if (x.LocalName=="si") {
                        if (shared.Count>=65536) throw new InvalidDataException();
                        if (shared.Count>0) shared[shared.Count-1]=text.ToString();
                        shared.Add("");
                        text.Clear();
                    }
                    if (x.LocalName=="t") text.Append(x.ReadString());
                });
                if (shared.Count>0) shared[shared.Count-1]=text.ToString();
            }
            int count=0;
            Read("xl/workbook.xml",x=>{
                if (x.LocalName!="sheet") return;
                string state=x.GetAttribute("state");
                if (state!=null && state!="visible") return;
                if (!links.TryGetValue(Reference(x),out string name) || ++count>128) throw new InvalidDataException();
                if (!name.StartsWith("xl/worksheets/",StringComparison.Ordinal)) return;
                Append("\nSheet "+x.GetAttribute("name")+"\n");
                Worksheet(name,shared);
            });
        }

        void Worksheet(string name,List<string> shared)
        {
            var hidden=new bool[16385];
            int lastHidden=0, cellDepth=-1, skipDepth=-1;
            bool hiddenRow=false,hiddenCell=false;
            string type=null,address=null;
            var value=new StringBuilder();
            bool formula=false;
            void Finish()
            {
                if (address==null || hiddenRow || hiddenCell || (!formula && value.Length==0)) return;
                string text=value.ToString();
                if (text.Length==0) text="[no cached formula result]";
                else if (type=="s") {
                    if (!int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n) || n<0 || n>=shared.Count)
                        throw new InvalidDataException();
                    text=shared[n];
                } else if (type=="b") text=text=="1" ? "TRUE" : "FALSE";
                Append(address+"="+text+"\t");
            }
            Read(name,x=>{
                if (skipDepth>=0 && x.Depth<=skipDepth) skipDepth=-1;
                if (cellDepth>=0 && x.Depth<=cellDepth) { Finish(); address=null; cellDepth=-1; }
                if (skipDepth>=0) return;
                switch (x.LocalName) {
                    case "rPh":
                        if (!x.IsEmptyElement) skipDepth=x.Depth;
                        break;
                    case "col":
                        if (!On(x.GetAttribute("hidden"))) break;
                        if (!int.TryParse(x.GetAttribute("min"),NumberStyles.Integer,CultureInfo.InvariantCulture,out int first) ||
                            !int.TryParse(x.GetAttribute("max"),NumberStyles.Integer,CultureInfo.InvariantCulture,out int last))
                            throw new InvalidDataException();
                        if (first<1 || last<first || last>=hidden.Length || first<=lastHidden) throw new InvalidDataException();
                        for (int i=first;i<=last;i++) hidden[i]=true;
                        lastHidden=last;
                        break;
                    case "row":
                        Finish();
                        address=null;
                        cellDepth=-1;
                        hiddenRow=On(x.GetAttribute("hidden"));
                        if (!hiddenRow) Append("\n");
                        break;
                    case "c":
                        Finish();
                        value.Clear();
                        formula=false;
                        address=x.GetAttribute("r") ?? "";
                        int column=0;
                        foreach (char c in address) {
                            if (c<'A' || c>'Z') break;
                            column=column*26+c-'A'+1;
                            if (column>=hidden.Length) throw new InvalidDataException();
                        }
                        if (column==0 || address.Length>12) throw new InvalidDataException();
                        hiddenCell=hidden[column];
                        type=x.GetAttribute("t");
                        if (x.IsEmptyElement) { address=null; cellDepth=-1; }
                        else cellDepth=x.Depth;
                        break;
                    case "t": case "v": if (cellDepth>=0) value.Append(x.ReadString()); break;
                    case "f": if (cellDepth>=0) formula=true; break;
                }
            });
            Finish();
        }
    }
}
