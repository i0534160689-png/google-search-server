using Ktav.Core;
using System.Runtime.InteropServices;
namespace Ktav;
internal static class Program {
    [STAThread]
    static void Main(string[] args){
        bool ci=args.Length>1&&args[0]=="--ci-test";
        ApplicationConfiguration.Initialize();
        // Load app-local Microsoft C++ runtimes before the bundled ONNX native DLL.
        // Windows will reuse loaded module names for native dependencies.
        try {
            foreach(var name in new[]{"vcruntime140.dll","vcruntime140_1.dll","msvcp140.dll","msvcp140_1.dll"}){
                string p=Path.Combine(AppContext.BaseDirectory,name);
                if(File.Exists(p)) NativeLibrary.Load(p);
            }
        }catch(Exception ex){
            if(ci){File.WriteAllText(args[1],ex.ToString());Environment.ExitCode=1;return;}
            MessageBox.Show("טעינת סביבת ההרצה נכשלה. יש לחלץ את כל הקבצים לתיקייה אחת.\n"+ex.Message,"כתב – שגיאה");return;
        }
        if(ci){
            try{
                string modelDir=Path.Combine(AppContext.BaseDirectory,"models");
                var image=new GrayImage(128,64,Enumerable.Repeat((byte)255,128*64).ToArray());
                foreach(bool modern in new[]{false,true}){
                    using var engine=new Reader(modelDir,modern);
                    _=engine.Read(image,false);
                }
                using(var advanced=new CytticReader(modelDir)) _=advanced.Read(image, accurate:false);
                using(var rabbinic=new CytticReader(modelDir,true)) _=rabbinic.Read(image, accurate:false);
                SegmentationRegression.Verify();
                WordExport.Save(Path.ChangeExtension(args[1],".docx"),"בדיקת Word בעברית 123");
                File.WriteAllText(args[1],"PASS: three ONNX models, rabbinic language prior, vertical and blue ruled-page segmentation regressions and Word export");
            }catch(Exception ex){File.WriteAllText(args[1],ex.ToString());Environment.ExitCode=1;}
            return;
        }
        if(args.Length>0&&args[0]=="--self-test"){
            try {
                using var reader=new Reader(Path.Combine(AppContext.BaseDirectory,"models"),true);
                var input=new GrayImage(128,64,Enumerable.Repeat((byte)255,128*64).ToArray());reader.Read(input,false);
                WordExport.Save(Path.Combine(Path.GetTempPath(),"Ktav-self-test.docx"),"בדיקת ייצוא 123");
                MessageBox.Show("המודל נטען וקובץ Word נוצר בהצלחה.","בדיקת תקינות"); }
            catch(Exception ex){MessageBox.Show(ex.Message,"שגיאה בבדיקה");Environment.ExitCode=1;}
            return;
        }
        Application.Run(new MainWindow());
    }
}
