using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
namespace Ktav.Core;
public static class WordExport {
    public static void Save(string path,string text){
        using var fs=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None);
        using var zip=new ZipArchive(fs,ZipArchiveMode.Create);
        void Add(string name,string content){using var writer=new StreamWriter(zip.CreateEntry(name,CompressionLevel.Optimal).Open(),new UTF8Encoding(false));writer.Write(content);}
        Add("[Content_Types].xml","<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
        Add("_rels/.rels","<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body=new XElement(w+"body");
        foreach(string line in text.Replace("\r\n","\n").Replace("\r","\n").Split('\n')){
            string sanitized=new string(line.Where(c=>c=='\t'||c>=32&&c!='\ufffe'&&c!='\uffff').ToArray());
            body.Add(new XElement(w+"p",new XElement(w+"pPr",new XElement(w+"bidi"),new XElement(w+"jc",new XAttribute(w+"val","right"))),
                new XElement(w+"r",new XElement(w+"rPr",new XElement(w+"rFonts",new XAttribute(w+"ascii","Arial"),new XAttribute(w+"hAnsi","Arial"),new XAttribute(w+"cs","Arial")),new XElement(w+"sz",new XAttribute(w+"val","26")),new XElement(w+"szCs",new XAttribute(w+"val","26")),new XElement(w+"lang",new XAttribute(w+"bidi","he-IL"))),
                    new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),sanitized))));
        }
        body.Add(new XElement(w+"sectPr",new XElement(w+"pgSz",new XAttribute(w+"w","11906"),new XAttribute(w+"h","16838")),new XElement(w+"pgMar",new XAttribute(w+"top","1440"),new XAttribute(w+"bottom","1440"),new XAttribute(w+"left","1440"),new XAttribute(w+"right","1440")),new XElement(w+"bidi")));
        var document=new XElement(w+"document",new XAttribute(XNamespace.Xmlns+"w",w),body);
        Add("word/document.xml","<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"+document.ToString(SaveOptions.DisableFormatting));
    }
}
