using Ktav.Core;
using System.Text;
using System.Diagnostics;
using System.Text.RegularExpressions;
static string Norm(string s)=>Regex.Replace(s.Trim(),@"\s+"," ");
static int Distance(string a,string b){
    int[] row=Enumerable.Range(0,b.Length+1).ToArray();
    for(int i=1;i<=a.Length;i++){int old=row[0];row[0]=i;for(int j=1;j<=b.Length;j++){int next=row[j];row[j]=Math.Min(Math.Min(row[j]+1,row[j-1]+1),old+(a[i-1]==b[j-1]?0:1));old=next;}}
    return row[^1];
}
Console.OutputEncoding=Encoding.UTF8;
using var reader=new Reader(args[0],args.Length>2&&args[2]=="modern");
int errors=0, chars=0;
var watch=Stopwatch.StartNew();
foreach(var path in Directory.GetFiles(args[1],"*.pgm").OrderBy(x=>x)){
    var img=GrayImage.LoadPgm(path);var expected=Norm(File.ReadAllText(Path.ChangeExtension(path,".txt")));
    var result=reader.Read(img);var got=Norm(result.Text);int error=Distance(expected,got);errors+=error;chars+=expected.Length;
    Console.WriteLine($"{Path.GetFileName(path)} | {error}/{expected.Length} | {result.Confidence:F2} | {expected} | {got}");
}
Console.WriteLine($"Total: {errors}/{chars} = {(double)errors/chars:P2}; {watch.Elapsed.TotalSeconds:F2}s");
WordExport.Save(Path.Combine(args[1],"test.docx"),"בדיקה בעברית 123\nשורה שנייה");
if(Bidi.Logical("םולש 123")!="123 שלום")throw new Exception("Bidi failed");
Console.WriteLine("Word export and Bidi smoke test passed.");

var page=GrayImage.LoadPgm("page-composite.pgm");var boxes=PageSegmenter.Detect(page);
Console.WriteLine($"Composite page detected {boxes.Count}/6 lines");
if(boxes.Count!=6)throw new Exception("Page segmentation did not find all six rows");
foreach(var box in boxes) Console.WriteLine($"Detected {box}: {reader.Read(page.Crop(box)).Text}");
