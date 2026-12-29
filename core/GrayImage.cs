namespace Ktav.Core;
public readonly record struct Region(int X, int Y, int Width, int Height) {
    public int Right => X + Width;
    public int Bottom => Y + Height;
}
public sealed class GrayImage {
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }
    public GrayImage(int width, int height, byte[] pixels) {
        if (width < 1 || height < 1 || (long)width*height != pixels.Length) throw new ArgumentException("Invalid image size");
        Width=width; Height=height; Pixels=pixels;
    }
    public GrayImage Crop(Region r) {
        int x=Math.Clamp(r.X,0,Width-1), y=Math.Clamp(r.Y,0,Height-1);
        int w=Math.Clamp(r.Width,1,Width-x), h=Math.Clamp(r.Height,1,Height-y);
        var result=new byte[w*h];
        for(int i=0;i<h;i++) Array.Copy(Pixels,(y+i)*Width+x,result,i*w,w);
        return new GrayImage(w,h,result);
    }
    public GrayImage Resize(int w,int h) {
        // Pillow-style separable antialiased bilinear resizing.
        if(w==Width && h==Height) return this;
        var work=new byte[checked(w*Height)]; var result=new byte[checked(w*h)];
        var horizontal=Weights(Width,w); var vertical=Weights(Height,h);
        for(int y=0;y<Height;y++) for(int x=0;x<w;x++){
            var (start,weights)=horizontal[x]; double value=0;
            for(int j=0;j<weights.Length;j++) value+=Pixels[y*Width+start+j]*weights[j];
            work[y*w+x]=(byte)Math.Clamp((int)(value+.5),0,255);
        }
        for(int y=0;y<h;y++) {
            var (start,weights)=vertical[y];
            for(int x=0;x<w;x++){
                double value=0; for(int j=0;j<weights.Length;j++) value+=work[(start+j)*w+x]*weights[j];
                result[y*w+x]=(byte)Math.Clamp((int)(value+.5),0,255);
            }
        }
        return new GrayImage(w,h,result);
    }
    static (int,double[])[] Weights(int from,int to){
        var result=new (int,double[])[to]; double scale=(double)from/to, support=Math.Max(1,scale);
        for(int i=0;i<to;i++){
            double center=(i+.5)*scale-.5;
            int first=Math.Max(0,(int)Math.Ceiling(center-support)), last=Math.Min(from-1,(int)Math.Floor(center+support));
            double[] weights=new double[last-first+1]; double sum=0;
            for(int j=first;j<=last;j++){weights[j-first]=Math.Max(0,1-Math.Abs(j-center)/support);sum+=weights[j-first];}
            for(int j=0;j<weights.Length;j++) weights[j]/=sum;
            result[i]=(first,weights);
        }
        return result;
    }
    public static GrayImage LoadPgm(string path) { // test fixture reader
        var data=File.ReadAllBytes(path); int at=0;
        string Token(){ while(at<data.Length && char.IsWhiteSpace((char)data[at])) at++; int start=at;while(at<data.Length&&!char.IsWhiteSpace((char)data[at]))at++;return System.Text.Encoding.ASCII.GetString(data,start,at-start); }
        if(Token()!="P5")throw new InvalidDataException("Expected P5 PGM");
        int w=int.Parse(Token()),h=int.Parse(Token()); if(Token()!="255")throw new InvalidDataException();
        at++; return new GrayImage(w,h,data.AsSpan(at).ToArray());
    }
}
public static class PageSegmenter {
    // Projection segmentation for reasonably straight, single-column pages.
    // Suppresses near-horizontal continuous ruled lines and isolated specks.
    public static List<Region> Detect(GrayImage img) {
        double scale=Math.Min(1,1800.0/Math.Max(img.Width,img.Height));
        var small=scale<1 ? img.Resize(Math.Max(1,(int)(img.Width*scale)),Math.Max(1,(int)(img.Height*scale))) : img;
        int w=small.Width,h=small.Height;
        if(h<8||w<8)return new();
        var mask=new byte[w*h]; var rowInk=new int[h];
        var hist=new int[256];foreach(var b in small.Pixels)hist[b]++;
        int cutoff=0, sum=0;while(cutoff<255 && (sum+=hist[cutoff])<small.Pixels.Length*.80) cutoff++;
        int t=Math.Clamp(cutoff-34,55,214);
        // Use an adaptive threshold for shadows, with a global cap to avoid paper texture.
        var integral=new long[(w+1)*(h+1)];
        for(int y=0;y<h;y++){ long s=0;for(int x=0;x<w;x++){s+=small.Pixels[y*w+x];integral[(y+1)*(w+1)+x+1]=integral[y*(w+1)+x+1]+s;}}
        int radius=Math.Clamp(Math.Min(w,h)/40,9,40);
        for(int y=0;y<h;y++){
            int lrun=0,run=0;
            int y0=Math.Max(0,y-radius),y1=Math.Min(h,y+radius+1);
            for(int x=0;x<w;x++){
                int x0=Math.Max(0,x-radius),x1=Math.Min(w,x+radius+1);
                long s=integral[y1*(w+1)+x1]-integral[y0*(w+1)+x1]-integral[y1*(w+1)+x0]+integral[y0*(w+1)+x0];
                double mean=(double)s/((x1-x0)*(y1-y0));
                if(small.Pixels[y*w+x]<Math.Min(t,mean-18)) {mask[y*w+x]=1;rowInk[y]++;run++;lrun=Math.Max(lrun,run);}
                else run=0;
            }
            if(lrun>w*.42 || rowInk[y]>w*.75){rowInk[y]=0;Array.Clear(mask,y*w,w);}
        }
        int minInk=Math.Max(3,w/400);
        var spans=new List<(int Start,int End)>();int begin=-1,last=-1;
        int bridge=Math.Clamp(h/450,1,5);
        for(int y=0;y<h;y++){
            if(rowInk[y]>=minInk){if(begin<0)begin=y;last=y;}
            else if(begin>=0 && y-last>bridge){spans.Add((begin,last+1));begin=-1;}
        }
        if(begin>=0)spans.Add((begin,last+1));
        int typical=spans.Count==0?0:spans.Select(s=>s.End-s.Start).OrderByDescending(x=>x).Take(Math.Max(1,(spans.Count+1)/2)).OrderBy(x=>x).ElementAt(Math.Max(0,((spans.Count+1)/2-1)/2));
        // Combine small detached marks with the nearest adjoining line.
        var merged=new List<(int Start,int End)>();
        foreach(var span in spans){
            if(merged.Count>0){var prev=merged[^1]; int gap=span.Start-prev.End;
                if(gap<=Math.Max(2,typical/3) && (span.End-span.Start<typical*.42 || prev.End-prev.Start<typical*.42)){
                    merged[^1]=(prev.Start,span.End);continue;}}
            merged.Add(span);
        }
        var result=new List<Region>();
        for(int i=0;i<merged.Count;i++){
            var (a,b)=merged[i]; int left=w,right=0,ink=0;
            for(int y=a;y<b;y++) for(int x=0;x<w;x++)if(mask[y*w+x]!=0){left=Math.Min(left,x);right=Math.Max(right,x+1);ink++;}
            if(ink<Math.Max(18,w/12) || right-left<Math.Max(8,w/35) || b-a<3)continue;
            // Avoid cropping letter edges; add space, constrained by adjacent line midpoint.
            int pad=Math.Max(2,(b-a)/12);
            int y0=Math.Max(i==0?0:(merged[i-1].End+a)/2,a-pad),y1=Math.Min(i==merged.Count-1?h:(b+merged[i+1].Start)/2,b+pad);
            int x0=Math.Max(0,left-pad),x1=Math.Min(w,right+pad);
            int xx=(int)Math.Floor(x0/scale),yy=(int)Math.Floor(y0/scale);
            int rr=Math.Min(img.Width,(int)Math.Ceiling(x1/scale)),bb=Math.Min(img.Height,(int)Math.Ceiling(y1/scale));
            if(rr>xx&&bb>yy) result.Add(new(xx,yy,rr-xx,bb-yy));
        }
        return result;
    }
}
