using ArcaneDesktop;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    // A tiny, valid PDF with a normal xref table and one text layer.
    static byte[] SampleTextPdf()
    {
        string text="BT /F1 12 Tf 36 100 Td (Northland crates 873) Tj ET";
        var objects=new[] {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /Resources << /Font << /F1 4 0 R >> >> /MediaBox [0 0 300 200] /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Length "+text.Length+" >>\nstream\n"+text+"\nendstream"
        };
        var pdf=new StringBuilder("%PDF-1.4\n");
        var index=new StringBuilder("xref\n0 6\n0000000000 65535 f \n");
        for (int i=0;i<objects.Length;i++) {
            index.Append(pdf.Length.ToString("D10")).Append(" 00000 n \n");
            pdf.Append(i+1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        int offset=pdf.Length;
        pdf.Append(index).Append("trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n").Append(offset).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    static void DocumentTests()
    {
        var root=Directory.CreateDirectory(Path.GetFullPath("build/document-test-"+Guid.NewGuid())).FullName;
        string Write(string name,string text) {
            var file=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,text);
            return file;
        }
        string Package(string name,params string[] parts) {
            var file=Path.Combine(root,name);
            using (var zip=new ZipArchive(File.Create(file),ZipArchiveMode.Create)) {
                for (int i=0;i<parts.Length;i+=2)
                    using (var writer=new StreamWriter(zip.CreateEntry(parts[i]).Open()))
                        writer.Write(parts[i+1]);
            }
            return file;
        }
        ProjectDocuments.Result Read(params string[] paths) => ProjectDocuments.Read(paths);
        string Content(string file) => Read(file).Files.Single().Text;
        try {
            var folder=Path.Combine(root,"samples");
            string note=Write("samples/sub/notes.md","Café\n## Harvest");
            Write("samples/bin/other.md","build output");
            Write("samples/crates.CSV","kind,amount\npear,873");
            Write("samples/sub/test.py","print('Hello')");
            Write("samples/sub/keys.env.txt","not for a prompt");
            Write("samples/.secrets","private");
            Write("samples/sub/data.txt","OPENAI_API_KEY=placeholder");
            Write("samples/binary.txt","test\0test");
            Write("samples/hidden/credentials.json","{}");
            Write("samples/example.exe","executable");
            var hidden=Write("samples/notvisible.md","hidden");
            File.SetAttributes(hidden,FileAttributes.Hidden);
            var result=Read(folder,note);
            Check(result.Files.Count==3 && result.Files.Any(f=>f.Name=="samples/sub/notes.md" && f.Text=="Café\n## Harvest") &&
                result.Files.Any(f=>f.Name=="samples/crates.CSV") && result.Files.Any(f=>f.Name=="samples/sub/test.py"),
                "folders preserve relative names and Unicode in notes, CSV and source without running code");
            Check(result.Warnings.Count==9 && !result.Warnings.Any(w=>w.Contains(root) || w.Contains("placeholder")),
                "document scan explains skipped secrets, binaries, hidden items, build folders and duplicates without including contents");
            var invalid=Write("malformed.txt","");
            File.WriteAllBytes(invalid,new byte[] {0xc3,0x28});
            var unsafeText=Read(invalid,Write("sample\u202e.txt","misleading"),Write("settings.json","{\"password\":\"example\"}"),
                Write("test.log","Authorization: Bearer "+new string('x',30)),Write("key.txt","-----BEGIN PRIVATE KEY-----"));
            Check(unsafeText.Files.Count==0 && unsafeText.Warnings.Count==5 && !unsafeText.Warnings.Any(w=>w.Contains("\u202e")),
                "malformed Unicode, misleading direction controls and common sensitive values stay out of imports");
            string unicode=Write("wide.txt","");
            File.WriteAllText(unicode,"熊 20",Encoding.Unicode);
            var same=Write("another/wide.txt","pear");
            var both=Read(unicode,same);
            Check(both.Files.First().Text=="熊 20" && both.Files.Select(f=>f.Name).Distinct().Count()==2,
                "UTF-16 and equal basenames from different folders stay distinct");
            string large=Write("large.log",new string('a',ProjectDocuments.MaxChars+1));
            var mixed=Read(large,note,Path.Combine(root,"missing.txt"),@"\\invalid\share\document.txt",note+":alternate");
            Check(mixed.Files.Count==1 && mixed.Files[0].Text=="Café\n## Harvest" && mixed.Warnings.Count==4,
                "large, missing, network and alternate stream inputs do not displace a readable document");
            for (int i=0;i<ProjectDocuments.MaxFiles+2;i++) Write("many/"+i+".txt","sample");
            var many=Read(Path.Combine(root,"many"));
            Check(many.Files.Count==ProjectDocuments.MaxFiles && many.Warnings.Any(w=>w.Contains("limit")),
                "recursive imports stop and report the file limit");
            string[] chunks=Enumerable.Range(0,6).Select(n=>Write("chunks/"+n+".txt",new string('x',ProjectDocuments.MaxChars))).ToArray();
            var all=Read(chunks);
            Check(all.Files.Sum(f=>f.Text.Length)==ProjectDocuments.TotalChars && all.Warnings.Count>0,
                "an import caps total included text and never silently truncates a document");

            string doc=Package("example.docx","word/document.xml",
                "<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body>"+
                "<w:p><w:r><w:t>Pear</w:t><w:tab/><w:t>873</w:t></w:r></w:p>"+
                "<w:p><w:del><w:r><w:t>removed</w:t></w:r></w:del><w:r><w:rPr><w:vanish/></w:rPr><w:t>hidden</w:t></w:r>"+
                "<w:r><w:t>Boxes</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>Farms</w:t></w:r></w:p></w:tc>"+
                "<w:tc><w:p><w:r><w:t>12</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:body></w:document>","word/comments.xml","<t>private</t>");
            Check(Content(doc)=="Pear\t873\nBoxes\nFarms\t12","DOCX tables and paragraphs without deleted text, hidden runs or comments");
            const string rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            string book=Package("example.xlsx",
                "xl/workbook.xml","<workbook xmlns:r='"+rel+"'><sheets><sheet name='Harvest' r:id='a'/>"+
                    "<sheet name='Notes' state='veryHidden' r:id='b'/></sheets></workbook>",
                "xl/_rels/workbook.xml.rels","<Relationships><Relationship Id='a' Target='/xl/worksheets/sheet1.xml'/>"+
                    "<Relationship Id='b' Target='worksheets/sheet2.xml'/></Relationships>",
                "xl/sharedStrings.xml","<sst><si><t>Crop</t></si><si><r><t>Pe</t></r><r><t>ars</t></r></si></sst>",
                "xl/worksheets/sheet1.xml","<worksheet><cols><col min='2' max='2' hidden='1'/></cols><sheetData>"+
                    "<row><c r='A1' t='s'><v>0</v></c><c r='B1'><v>hidden</v></c><c r='C1' t='inlineStr'><is><t>Boxes</t></is></c></row>"+
                    "<row><c r='A2' t='s'><v>1</v></c><c r='C2'><f>formula</f><v>873</v></c></row>"+
                    "<row hidden='1'><c r='C3'><v>private</v></c></row></sheetData></worksheet>",
                "xl/worksheets/sheet2.xml","<worksheet><row><c r='A1'><v>private</v></c></row></worksheet>");
            var cells=Content(book);
            Check(cells.Contains("Harvest") && cells.Contains("A1=Crop") && cells.Contains("A2=Pears") &&
                cells.Contains("C1=Boxes") && cells.Contains("C2=873") && !cells.Contains("private") &&
                !cells.Contains("hidden") && !cells.Contains("formula") && !cells.Contains("Notes"),
                "XLSX resolves shared and inline text, addresses and cached results while skipping hidden sheets, rows and columns");
            string slides=Package("example.pptx",
                "ppt/presentation.xml","<presentation xmlns:r='"+rel+"'><sldId r:id='b'/><sldId r:id='a'/></presentation>",
                "ppt/_rels/presentation.xml.rels","<Relationships><Relationship Id='a' Target='slides/slide1.xml'/>"+
                    "<Relationship Id='b' Target='slides/slide2.xml'/></Relationships>",
                "ppt/slides/slide1.xml","<sld><p><t>Apples</t></p></sld>",
                "ppt/slides/slide2.xml","<sld><p><t>Pears</t></p></sld>",
                "ppt/notesSlides/notesSlide1.xml","<sld><p><t>notes</t></p></sld>");
            string deck=Content(slides);
            Check(deck.Contains("Pears") && deck.IndexOf("Apples")>deck.IndexOf("Pears") && !deck.Contains("notes"),
                "PPTX follows presentation order and leaves out speaker notes");
            var unsafeParts=Read(Package("bad.docx","word/document.xml","<!DOCTYPE x [<!ENTITY n 'bad'>]><x><t>&n;</t></x>"),
                Package("external.pptx","ppt/presentation.xml","<deck xmlns:r='"+rel+"'><sldId r:id='a'/></deck>",
                    "ppt/_rels/presentation.xml.rels","<Relationships><Relationship Id='a' TargetMode='External' Target='slides/x.xml'/></Relationships>",
                    "ppt/slides/x.xml","<sld><t>external</t></sld>"),
                Write("broken.xlsx","invalid"),Write("broken.pdf","invalid"));
            Check(unsafeParts.Files.Count==0 && unsafeParts.Warnings.Count==4,
                "malformed packages, PDF headers, DTDs and external Office links cannot supply document text");
            var compressed=Package("large.docx","word/document.xml","<document><t>"+new string('a',ProjectDocuments.MaxChars+1)+"</t></document>");
            Check(Read(compressed).Files.Count==0,"small compressed packages cannot exceed the document text budget");
            int room=ProjectDocuments.MaxChars+100;
            try { ProjectOffice.Extract(File.ReadAllBytes(compressed),"docx",ProjectDocuments.MaxChars,ref room); }
            catch (InvalidDataException) { }
            Check(room<100,"failed Office reads still count toward the expanded XML limit");
            string pdf=Path.Combine(root,"note.pdf");
            File.WriteAllBytes(pdf,SampleTextPdf());
            var pdfResult=Read(pdf);
            // Some Windows Server images omit the optional Windows PDF filter.
            using (var cls=Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\{6C337B26-3E38-4F98-813B-FBA18BAB64F5}"))
            if (cls==null) {
                Check(pdfResult.Files.Count==0 && pdfResult.Warnings.Any(w=>w.Contains("PDF")),
                    "missing Windows PDF filter explains the skipped PDF");
                Console.WriteLine("SKIPPED PDF text extraction. Windows PDF filter unavailable.");
            } else Check(pdfResult.Files.Single().Text.Contains("Northland crates 873"),
                "Windows extracts actual PDF page text in memory");
        } finally {
            Directory.Delete(root,true);
        }
    }
}
