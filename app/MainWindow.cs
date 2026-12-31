using Ktav.Core;
using Region=Ktav.Core.Region;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
namespace Ktav;
internal sealed class MainWindow : Form {
    static readonly Color Navy=Color.FromArgb(22,37,62),Teal=Color.FromArgb(12,113,117),Ink=Color.FromArgb(28,42,65),
      Muted=Color.FromArgb(92,109,135),Paper=Color.FromArgb(245,248,252),Line=Color.FromArgb(218,226,237);
    readonly Preview preview=new(){Dock=DockStyle.Fill,Font=new Font("Segoe UI",13)};
    readonly RichTextBox output=new(){Dock=DockStyle.Fill,RightToLeft=RightToLeft.Yes,Font=new Font("Arial",17),BorderStyle=BorderStyle.None,DetectUrls=false,BackColor=Color.White,ForeColor=Ink,Multiline=true,AcceptsTab=true,ScrollBars=RichTextBoxScrollBars.Vertical};
    readonly Label fileLabel=new(){Text="טרם נבחרה תמונה",ForeColor=Muted,AutoSize=true,TextAlign=ContentAlignment.MiddleRight};
    readonly Label countLabel=new(){Text="0 תווים",ForeColor=Muted,AutoSize=true};
    readonly Label status=new(){Text="מוכן • כל העיבוד מתבצע במחשב",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleRight,ForeColor=Ink,AutoEllipsis=true};
    readonly CheckBox append=new(){Text="הוסף לתמלול הקיים",AutoSize=true,RightToLeft=RightToLeft.Yes,ForeColor=Ink};
    readonly CheckBox fast=new(){Text="מצב מהיר",AutoSize=true,RightToLeft=RightToLeft.Yes,ForeColor=Ink};
    readonly ProgressBar progress=new(){Dock=DockStyle.Fill,Style=ProgressBarStyle.Continuous};
    readonly Button open,detect,run,selected,rotateL,rotateR,cancel,saveWord,saveTxt,copy,clear;
    readonly ComboBox modelChoice=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=250,FlatStyle=FlatStyle.Flat,RightToLeft=RightToLeft.Yes,Font=new Font("Segoe UI",10)};
    PageAnalysis? pageAnalysis;GrayImage? gray;int[] guideRows=Array.Empty<int>();Bitmap? bitmap;ILineReader? reader;int readerModel=-1;
    CancellationTokenSource? cancellation;bool busy;
    string imageName="";
    public MainWindow(){
        Text="כתב | תמלול כתב יד בעברית";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(960,650);Size=new Size(1360,850);
        BackColor=Paper;Font=new Font("Segoe UI",11);RightToLeft=RightToLeft.No;AutoScaleMode=AutoScaleMode.Dpi;
        open=Button("פתיחת תמונה",true,(_,_)=>ChooseImage());
        detect=Button("איתור שורות",false,async (_,_)=>await Detect());
        run=Button("תמלול עמוד",true,async (_,_)=>await Recognize(false));
        selected=Button("תמלול שורה מסומנת",false,async (_,_)=>await Recognize(true));
        rotateL=Button("סיבוב שמאלה",false,(_,_)=>Rotate(false));
        rotateR=Button("סיבוב ימינה",false,(_,_)=>Rotate(true));
        cancel=Button("ביטול",false,(_,_)=>cancellation?.Cancel());
        saveWord=Button("שמירה ל-Word",true,(_,_)=>Save(true));
        saveTxt=Button("שמירה כטקסט",false,(_,_)=>Save(false));
        copy=Button("העתקה",false,(_,_)=>{try{if(output.TextLength>0){Clipboard.SetText(output.Text);SetStatus("הטקסט הועתק");}}catch(Exception ex){Error(ex);}});
        clear=Button("ניקוי",false,(_,_)=>{if(output.TextLength>0&&MessageBox.Show("למחוק את תוכן התמלול?","ניקוי",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)output.Clear();});
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(0),Margin=new Padding(0)};
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,91));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
        Controls.Add(root);
        var header=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24,10,24,10),BackColor=Navy,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,36));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,64));
        var title=new Label{Text="כתב",Font=new Font("Segoe UI",30,FontStyle.Bold),ForeColor=Color.White,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleRight};
        var desc=new Label{Text="תמלול כתב יד בעברית\nללא אינטרנט • ללא חשבון",Font=new Font("Segoe UI",12),ForeColor=Color.FromArgb(207,224,237),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
        header.Controls.Add(desc,0,0);header.Controls.Add(title,1,0);root.Controls.Add(header,0,0);
        modelChoice.Items.AddRange(new object[]{"כתב מודרני (HeOCR)","כתב ישן / כללי (HeOCR v1.4)","TrOCR Large (לא מסחרי)"});if(File.Exists(Path.Combine(AppContext.BaseDirectory,"models","torah-ngram.bin")))modelChoice.Items.Add("כתב תורני (ניסוי, לא מסחרי)");modelChoice.SelectedIndex=File.Exists(Path.Combine(AppContext.BaseDirectory,"models","cyttic-line-large-int8.onnx"))?2:0;modelChoice.Margin=new Padding(7,9,7,7);
        var toolbar=Flow(open,detect,run,selected,rotateR,rotateL,modelChoice,fast,append);toolbar.Padding=new Padding(18,10,18,4);toolbar.Dock=DockStyle.Fill;toolbar.AutoSize=true;toolbar.WrapContents=true;
        root.Controls.Add(toolbar,0,1);
        var workspace=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(16,4,16,6),Margin=new Padding(0)};
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,49));workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,51));
        var editorCard=Card("התמלול",countLabel,output,Flow(saveWord,saveTxt,copy,clear));
        var instructions=new Label{Text="גרור מסגרת סביב שורה או לחץ על שורה שזוהתה. לחיצה ימנית מבטלת סימון.",Dock=DockStyle.Fill,ForeColor=Muted,TextAlign=ContentAlignment.MiddleRight,Font=new Font("Segoe UI",10),AutoEllipsis=true};
        var imageCard=Card("התמונה",fileLabel,preview,instructions);
        workspace.Controls.Add(editorCard,0,0);workspace.Controls.Add(imageCard,1,0);root.Controls.Add(workspace,0,2);
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,BackColor=Color.White,Padding=new Padding(16,7,16,7),Margin=new Padding(0)};
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,104));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,23));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,77));
        bottom.Controls.Add(cancel,0,0);var progressHost=new Panel{Dock=DockStyle.Fill,Padding=new Padding(6,10,6,10)};progressHost.Controls.Add(progress);bottom.Controls.Add(progressHost,1,0);bottom.Controls.Add(status,2,0);root.Controls.Add(bottom,0,3);
        preview.AllowDrop=true;preview.DragEnter+=DragEnterImage;preview.DragDrop+=DropImage;AllowDrop=true;DragEnter+=DragEnterImage;DragDrop+=DropImage;
        preview.SelectionChanged+=UpdateButtons;output.TextChanged+=(_,_)=>{countLabel.Text=$"{output.TextLength:N0} תווים";UpdateButtons();};
        KeyPreview=true;KeyDown+=(_,e)=>{if(e.Control&&e.KeyCode==Keys.O&&!busy){ChooseImage();e.SuppressKeyPress=true;}else if(e.Control&&e.KeyCode==Keys.S&&!busy&&output.TextLength>0){Save(true);e.SuppressKeyPress=true;}};
        FormClosing+=(_,e)=>{if(busy){cancellation?.Cancel();e.Cancel=true;SetStatus("מבטל את התהליך. סגור שוב לאחר סיום הביטול.");}else if(output.Modified&&output.TextLength>0&&MessageBox.Show("יש טקסט שלא נשמר. לצאת?","יציאה",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)e.Cancel=true;};
        FormClosed+=(_,_)=>{bitmap?.Dispose();reader?.Dispose();};
        UpdateButtons();
    }
    TableLayoutPanel Card(string title,Label detail,Control main,Control footer){
        var p=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,BackColor=Color.White,Padding=new Padding(15),Margin=new Padding(7),CellBorderStyle=TableLayoutPanelCellBorderStyle.None};
        p.RowStyles.Add(new RowStyle(SizeType.Absolute,52));p.RowStyles.Add(new RowStyle(SizeType.Percent,100));p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
        var t=new Label{Text=title,Font=new Font("Segoe UI",17,FontStyle.Bold),ForeColor=Ink,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleRight};
        detail.Dock=DockStyle.Fill;detail.AutoSize=false;detail.TextAlign=ContentAlignment.MiddleLeft;detail.AutoEllipsis=true;
        heading.Controls.Add(detail,0,0);heading.Controls.Add(t,1,0);p.Controls.Add(heading,0,0);
        var host=new Panel{Dock=DockStyle.Fill,Padding=new Padding(1),BackColor=Line};host.Controls.Add(main);p.Controls.Add(host,0,1);
        footer.Dock=DockStyle.Fill;footer.MinimumSize=new Size(0,40);p.Controls.Add(footer,0,2);return p;
    }
    static FlowLayoutPanel Flow(params Control[] controls){
        var panel=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,WrapContents=true,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(0,7,0,0),Margin=new Padding(0)};
        foreach(var c in controls){if(c is CheckBox)c.Margin=new Padding(10,11,10,6);panel.Controls.Add(c);}return panel;
    }
    static Button Button(string text,bool primary,EventHandler action){
        var b=new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(80,38),Padding=new Padding(10,4,10,4),Margin=new Padding(4,4,4,4),FlatStyle=FlatStyle.Flat,BackColor=primary?Teal:Color.White,ForeColor=primary?Color.White:Ink,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,primary?FontStyle.Bold:FontStyle.Regular)};
        b.FlatAppearance.BorderSize=primary?0:1;b.FlatAppearance.BorderColor=Line;b.Click+=action;return b;
    }
    void SetStatus(string text){status.Text=text;}
    void UpdateButtons(){
        bool has=bitmap!=null;open.Enabled=!busy;detect.Enabled=run.Enabled=rotateL.Enabled=rotateR.Enabled=!busy&&has;selected.Enabled=!busy&&has&&preview.Selection!=null;
        fast.Enabled=append.Enabled=modelChoice.Enabled=!busy;cancel.Enabled=busy;preview.Enabled=!busy;
        saveWord.Enabled=saveTxt.Enabled=copy.Enabled=clear.Enabled=!busy&&output.TextLength>0;output.ReadOnly=busy;
    }
    void Error(Exception ex){SetStatus("הפעולה לא הושלמה.");MessageBox.Show(ex.GetBaseException().Message,"כתב – שגיאה",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    void ChooseImage(){
        using var dialog=new OpenFileDialog{Title="בחירת תמונה של כתב יד",Filter="תמונות|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif|כל הקבצים|*.*",CheckFileExists=true};
        if(dialog.ShowDialog(this)==DialogResult.OK)LoadImage(dialog.FileName);
    }
    void DragEnterImage(object? sender,DragEventArgs e){e.Effect=!busy&&e.Data?.GetDataPresent(DataFormats.FileDrop)==true?DragDropEffects.Copy:DragDropEffects.None;}
    void DropImage(object? sender,DragEventArgs e){if(!busy&&e.Data?.GetData(DataFormats.FileDrop) is string[] paths&&paths.Length>0)LoadImage(paths[0]);}
    void LoadImage(string path){
        try{
            using var source=Image.FromFile(path);
            if(source.Width<2||source.Height<2||(long)source.Width*source.Height>110_000_000)throw new InvalidDataException("התמונה גדולה מדי. יש להקטין אותה ולנסות שוב.");
            if(source.PropertyIdList.Contains(0x112)){
                try{int orientation=BitConverter.ToUInt16(source.GetPropertyItem(0x112)!.Value!,0);source.RotateFlip(orientation switch{2=>RotateFlipType.RotateNoneFlipX,3=>RotateFlipType.Rotate180FlipNone,4=>RotateFlipType.Rotate180FlipX,5=>RotateFlipType.Rotate90FlipX,6=>RotateFlipType.Rotate90FlipNone,7=>RotateFlipType.Rotate270FlipX,8=>RotateFlipType.Rotate270FlipNone,_=>RotateFlipType.RotateNoneFlipNone});}catch(ArgumentException){}
            }
            double ratio=Math.Min(1,5000.0/Math.Max(source.Width,source.Height));
            var b=new Bitmap(Math.Max(1,(int)(source.Width*ratio)),Math.Max(1,(int)(source.Height*ratio)),PixelFormat.Format24bppRgb);
            using(var g=Graphics.FromImage(b)){g.Clear(Color.White);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(source,0,0,b.Width,b.Height);}
            var previous=bitmap;bitmap=b;var prepared=Prepare(b);gray=prepared.Image;guideRows=prepared.RuleRows;pageAnalysis=null;preview.SetImage(b);previous?.Dispose();imageName=Path.GetFileName(path);
            fileLabel.Text=imageName;SetStatus("התמונה נטענה. בחר תמלול עמוד או סמן שורה.");progress.Value=0;UpdateButtons();
        }catch(Exception ex){Error(ex);}
    }
    static PreparedPage Prepare(Bitmap bmp){
        int w=bmp.Width,h=bmp.Height;var pixels=new byte[checked(w*h*3)];
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
        try{for(int y=0;y<h;y++)Marshal.Copy(data.Scan0+y*data.Stride,pixels,y*w*3,w*3);}
        finally{bmp.UnlockBits(data);}
        return PaperPreparation.FromBgr(w,h,pixels);
    }
    void Rotate(bool right){
        if(bitmap==null)return;bitmap.RotateFlip(right?RotateFlipType.Rotate90FlipNone:RotateFlipType.Rotate270FlipNone);var prepared=Prepare(bitmap);gray=prepared.Image;guideRows=prepared.RuleRows;pageAnalysis=null;preview.SetImage(bitmap);SetStatus("התמונה סובבה.");
    }
    void Start(string message){busy=true;cancellation=new CancellationTokenSource();progress.Value=0;SetStatus(message);UpdateButtons();}
    void End(){busy=false;cancellation?.Dispose();cancellation=null;UpdateButtons();}
    async Task Detect(){
        if(gray==null||busy)return;Start("מאתר שורות בתמונה...");
        try{var detected=await Task.Run(()=>PageSegmenter.Analyze(gray,guideRows));var found=detected.Regions;if(cancellation!.IsCancellationRequested){SetStatus("האיתור בוטל.");return;}
            pageAnalysis=detected;preview.Regions=found;preview.Invalidate();SetStatus(found.Count>0?$"נמצאו {found.Count} שורות. בדוק את המסגרות או סמן שורה ידנית.":"לא נמצאו שורות. סמן שורה בעזרת העכבר.");progress.Value=100;
        }catch(Exception ex){Error(ex);}finally{End();}
    }
    async Task Recognize(bool onlySelection){
        if(gray==null||busy)return;if(onlySelection&&preview.Selection==null)return;
        if(!append.Checked&&output.Modified&&output.TextLength>0&&MessageBox.Show("התמלול החדש יחליף את הטקסט הקיים. להמשיך?","החלפת טקסט",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        var image=gray;var area=preview.Selection;bool accurate=!fast.Checked, add=append.Checked; int chosenModel=modelChoice.SelectedIndex;
        Start("מכין את מנוע הזיהוי המקומי...");var ct=cancellation!.Token;
        try{
            PageAnalysis analysis;
            if(onlySelection){
                // A dragged box may accidentally contain multiple lines. Re-segment it rather
                // than squeezing a whole paragraph into a single-line recognizer.
                int selectedIndex=pageAnalysis?.Regions.IndexOf(area!.Value)??-1;
                var selectedImage=selectedIndex>=0?pageAnalysis!.ImageFor(selectedIndex):image.Crop(area!.Value);
                if(selectedIndex>=0){
                    analysis=new PageAnalysis(new List<Region>{new(0,0,selectedImage.Width,selectedImage.Height)},selectedImage);
                }else{
                var candidate=await Task.Run(()=>PageSegmenter.Analyze(selectedImage),ct);
                analysis=candidate.Regions.Count>1 ? candidate :
                    new PageAnalysis(new List<Region>{new Region(0,0,selectedImage.Width,selectedImage.Height)},selectedImage);
                }
            }else analysis=await Task.Run(()=>PageSegmenter.Analyze(image,guideRows),ct);
            var regions=analysis.Regions;

            if(regions.Count==0){SetStatus("לא נמצאו שורות. גרור מסגרת סביב שורה ובחר תמלול שורה מסומנת.");return;}
            if(!onlySelection){
                if(analysis.Crops==null&&regions.Count==1&&image.Width>image.Height*3)regions[0]=new Region(0,0,image.Width,image.Height);
                pageAnalysis=analysis;preview.Regions=regions;preview.Invalidate();
            }
            if(regions.Count>250){SetStatus("נמצאו יותר מדי מסגרות. מומלץ לחתוך את התמונה או לסמן שורה בודדת.");return;}
            var progressReport=new Progress<int>(n=>{progress.Value=Math.Min(100,100*n/regions.Count);SetStatus($"מתמלל שורה {Math.Min(n+1,regions.Count)} מתוך {regions.Count}...");});
            var result=await Task.Run(()=>{
                if(reader==null||readerModel!=chosenModel){
                    reader?.Dispose();reader=null;
                    string dir=Path.Combine(AppContext.BaseDirectory,"models");
                    reader=chosenModel>=2?new CytticReader(dir,chosenModel==3):new Reader(dir,chosenModel==0);
                    readerModel=chosenModel;
                }
                var lines=new List<string>();int blanks=0;
                for(int i=0;i<regions.Count;i++){ct.ThrowIfCancellationRequested();var reading=reader.Read(analysis.ImageFor(i),accurate,ct);lines.Add(reading.Text);if(reading.Text.Length==0)blanks++;((IProgress<int>)progressReport).Report(lines.Count);}
                return (Text:string.Join(Environment.NewLine,lines),Blanks:blanks);
            },ct);
            if(ct.IsCancellationRequested){SetStatus("התמלול בוטל. הטקסט הקודם נשמר.");return;}
            if(add&&output.TextLength>0)output.AppendText(Environment.NewLine+result.Text);else output.Text=result.Text;
            output.Modified=true;progress.Value=100;SetStatus($"התמלול הסתיים: {regions.Count} שורות"+(result.Blanks>0?$", מהן {result.Blanks} ללא זיהוי":"")+" • יש לבדוק ולתקן מול התמונה.");
        }catch(OperationCanceledException){SetStatus("התמלול בוטל. הטקסט הקודם נשמר.");}catch(Exception ex){Error(ex);}finally{End();}
    }
    void Save(bool word){
        if(output.TextLength==0)return;
        using var dialog=new SaveFileDialog{Title=word?"שמירת מסמך Word":"שמירת טקסט",Filter=word?"מסמך Word|*.docx":"קובץ טקסט|*.txt",DefaultExt=word?"docx":"txt",AddExtension=true,FileName=Path.GetFileNameWithoutExtension(imageName)+"-תמלול"};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            if(word)WordExport.Save(dialog.FileName,output.Text);else File.WriteAllText(dialog.FileName,output.Text,new UTF8Encoding(true));
            output.Modified=false;SetStatus("הקובץ נשמר בהצלחה.");
        }catch(Exception ex){Error(ex);}
    }
}
