using Region = Ktav.Core.Region;
using Ktav.Core;
using System.Drawing.Drawing2D;
namespace Ktav;
internal sealed class Preview : Control {
    public Bitmap? Image { get; private set; }
    public List<Region> Regions { get; set; }=new();
    public Region? Selection { get; private set; }
    public event Action? SelectionChanged;
    Point? start;Point end;
    public Preview(){
        BackColor=Color.FromArgb(232,237,245);DoubleBuffered=true;ResizeRedraw=true;Cursor=Cursors.Cross;
    }
    public void SetImage(Bitmap? b){Image=b;Regions.Clear();Selection=null;start=null;Invalidate();SelectionChanged?.Invoke();}
    RectangleF ImageBounds{
        get{if(Image==null||Width<22||Height<22)return RectangleF.Empty;
        float scale=Math.Min((Width-24f)/Image.Width,(Height-24f)/Image.Height);
        float w=Image.Width*scale,h=Image.Height*scale;return new((Width-w)/2,(Height-h)/2,w,h);}
    }
    RectangleF DrawRect(Region r){var b=ImageBounds;if(Image==null)return RectangleF.Empty;return new(b.X+r.X*b.Width/Image.Width,b.Y+r.Y*b.Height/Image.Height,r.Width*b.Width/Image.Width,r.Height*b.Height/Image.Height);}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        if(Image==null){
            using var brush=new SolidBrush(Color.FromArgb(92,109,135));
            using var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.DirectionRightToLeft};
            g.DrawString("פתיחת תמונה או גרירת קובץ לכאן",Font,brush,ClientRectangle,fmt);return;
        }
        var bounds=ImageBounds;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        using var border=new Pen(Color.FromArgb(190,202,222),1);
        g.DrawImage(Image,bounds);g.DrawRectangle(border,bounds.X,bounds.Y,bounds.Width,bounds.Height);
        using var linePen=new Pen(Color.FromArgb(18,126,142),1.5f);
        using var area=new SolidBrush(Color.FromArgb(25,18,126,142));
        foreach(var r in Regions){var box=DrawRect(r);g.FillRectangle(area,box);g.DrawRectangle(linePen,box.X,box.Y,box.Width,box.Height);}
        if(Selection is Region sel){var box=DrawRect(sel);using var pen=new Pen(Color.FromArgb(235,125,25),2.5f);using var fill=new SolidBrush(Color.FromArgb(40,235,125,25));g.FillRectangle(fill,box);g.DrawRectangle(pen,box.X,box.Y,box.Width,box.Height);}
        if(start is Point p){using var pen=new Pen(Color.FromArgb(235,125,25),2){DashStyle=DashStyle.Dash};var r=Rect(p,end);g.DrawRectangle(pen,r);}
    }
    static Rectangle Rect(Point a,Point b)=>Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);
        if(e.Button==MouseButtons.Right){Selection=null;Invalidate();SelectionChanged?.Invoke();return;}
        if(e.Button!=MouseButtons.Left||Image==null||!ImageBounds.Contains(e.Location))return;
        start=e.Location;end=e.Location;Capture=true;Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(start!=null){end=e.Location;Invalidate();}}
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);if(start is not Point p)return;start=null;Capture=false;
        if(Image==null)return;
        var b=ImageBounds;var r=RectangleF.Intersect(Rect(p,e.Location),b);
        if(r.Width>=4&&r.Height>=4){
            int x=Math.Clamp((int)((r.X-b.X)*Image.Width/b.Width),0,Image.Width-1),y=Math.Clamp((int)((r.Y-b.Y)*Image.Height/b.Height),0,Image.Height-1);
            int x1=Math.Clamp((int)Math.Ceiling((r.Right-b.X)*Image.Width/b.Width),x+1,Image.Width),y1=Math.Clamp((int)Math.Ceiling((r.Bottom-b.Y)*Image.Height/b.Height),y+1,Image.Height);
            Selection=new(x,y,x1-x,y1-y);
        }else{
            Selection=null;
            foreach(var region in Regions)if(DrawRect(region).Contains(e.Location)){Selection=region;break;}
        }
        Invalidate();SelectionChanged?.Invoke();
    }
}
