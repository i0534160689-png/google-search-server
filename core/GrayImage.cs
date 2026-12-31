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
public sealed record PageAnalysis(List<Region> Regions, GrayImage CleanImage, IReadOnlyList<GrayImage>? Crops=null){
    public GrayImage ImageFor(int i)=>Crops is null?CleanImage.Crop(Regions[i]):Crops[i];
}
public static class PageSegmenter {
    // Line projection with scanner-rule removal, component filtering, and valley splitting.
    // The source image is never changed; a separate cleaned copy is used for OCR.
    public static List<Region> Detect(GrayImage img) => Analyze(img).Regions;
    public static PageAnalysis Analyze(GrayImage img,IReadOnlyList<int>? ruleRows=null) {
        if(ruleRows is {Count:>=5})return RuledPageSegmenter.Analyze(img,ruleRows);
        double scale=Math.Min(1,1800.0/Math.Max(img.Width,img.Height));
        var small=scale<1 ? img.Resize(Math.Max(1,(int)(img.Width*scale)),Math.Max(1,(int)(img.Height*scale))) : img;
        int w=small.Width,h=small.Height;
        if(h<8||w<8)return new(new(),img);
        var mask=new byte[w*h]; var rowInk=new int[h]; var colInk=new int[w];
        var bandCount=new int[12,w];
        var hist=new int[256];foreach(var b in small.Pixels)hist[b]++;
        int cutoff=0, sum=0;while(cutoff<255 && (sum+=hist[cutoff])<small.Pixels.Length*.80) cutoff++;
        int t=Math.Clamp(cutoff-34,55,214);
        var integral=new long[(w+1)*(h+1)];
        for(int y=0;y<h;y++){ long s=0;for(int x=0;x<w;x++){s+=small.Pixels[y*w+x];integral[(y+1)*(w+1)+x+1]=integral[y*(w+1)+x+1]+s;}}
        int radius=Math.Clamp(Math.Min(w,h)/40,9,40);
        for(int y=0;y<h;y++){
            int y0=Math.Max(0,y-radius),y1=Math.Min(h,y+radius+1),band=Math.Min(11,y*12/h);
            for(int x=0;x<w;x++){
                int x0=Math.Max(0,x-radius),x1=Math.Min(w,x+radius+1);
                long s=integral[y1*(w+1)+x1]-integral[y0*(w+1)+x1]-integral[y1*(w+1)+x0]+integral[y0*(w+1)+x0];
                double mean=(double)s/((x1-x0)*(y1-y0));
                if(small.Pixels[y*w+x]<Math.Min(t,mean-18)){
                    mask[y*w+x]=1;colInk[x]++;bandCount[band,x]++;
                }
            }
        }
        // A column occurring through almost the whole page is a ruled margin/scanner artefact,
        // not ordinary Hebrew letters. Include antialiased neighbouring rule pixels.
        var vertical=new bool[w];
        for(int x=0;x<w;x++){
            int bands=0;for(int b=0;b<12;b++) if(bandCount[b,x]>Math.Max(2,h/120))bands++;
            if(h>=w*.35 && (colInk[x]>.24*h || (colInk[x]>.12*h && bands>=7))) {
                for(int j=Math.Max(0,x-2);j<=Math.Min(w-1,x+2);j++) if(j==x||colInk[j]>.065*h)vertical[j]=true;
            }
        }
        var cleanPixels=(byte[])img.Pixels.Clone();
        for(int x=0;x<w;x++) if(vertical[x]){
            int xa=Math.Clamp((int)Math.Floor(x*(double)img.Width/w),0,img.Width-1);
            int xb=Math.Clamp((int)Math.Ceiling((x+1)*(double)img.Width/w),xa+1,img.Width);
            // Replace with surrounding paper intensity, not stark white on an aged page.
            for(int y=0;y<img.Height;y++){
                int left=Math.Max(0,xa-5),right=Math.Min(img.Width-1,xb+4);
                byte paper=Math.Max(img.Pixels[y*img.Width+left],img.Pixels[y*img.Width+right]);
                paper=Math.Max(paper,(byte)Math.Max(190,cutoff-6));
                for(int j=xa;j<xb;j++)cleanPixels[y*img.Width+j]=paper;
            }
        }
        for(int y=0;y<h;y++){
            int run=0,maxRun=0,ink=0;
            for(int x=0;x<w;x++){
                if(vertical[x])mask[y*w+x]=0;
                if(mask[y*w+x]!=0){ink++;maxRun=Math.Max(maxRun,++run);}else run=0;
            }
            // Very long horizontal rules are not text. Short underlines remain.
            if(maxRun>w*.42||ink>w*.75)Array.Clear(mask,y*w,w);
        }
        // Remove singleton specks and tiny isolated components from the projection only.
        // Do not erase them from the recognition image, where small marks may matter.
        var queue=new int[mask.Length];
        for(int i=0;i<mask.Length;i++){
            if(mask[i]!=1)continue;
            int head=0,tail=1,xmin=i%w,xmax=xmin,ymin=i/w,ymax=ymin;
            queue[0]=i;mask[i]=2;
            while(head<tail){
                int q=queue[head++],x=q%w,y=q/w;
                xmin=Math.Min(xmin,x);xmax=Math.Max(xmax,x);ymin=Math.Min(ymin,y);ymax=Math.Max(ymax,y);
                for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++){
                    int j=yy*w+xx;
                    if(mask[j]==1){mask[j]=2;queue[tail++]=j;}
                }
            }
            if(tail<=2 || (tail<=5 && xmax-xmin<=2 && ymax-ymin<=2 && w>850))
                for(int j=0;j<tail;j++)mask[queue[j]]=0;
        }
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(mask[y*w+x]!=0)rowInk[y]++;
        var projection=new double[h];
        for(int y=0;y<h;y++)projection[y]=(rowInk[Math.Max(0,y-1)]+2*rowInk[y]+rowInk[Math.Min(h-1,y+1)])*.25;
        var sorted=projection.OrderBy(x=>x).ToArray();
        // Absolute minimum prevents scan noise; the relative threshold prevents faint vertical
        // remnants and scattered dots from connecting genuine text lines.
        double minInk=Math.Max(Math.Max(3,w/250.0),sorted[(int)((h-1)*.90)]*.075);
        var spans=new List<(int Start,int End)>();int begin=-1,last=-1;
        int bridge=Math.Clamp(h/650,1,3);
        for(int y=0;y<h;y++){
            if(projection[y]>=minInk){if(begin<0)begin=y;last=y;}
            else if(begin>=0&&y-last>bridge){if(last-begin>=2)spans.Add((begin,last+1));begin=-1;}
        }
        if(begin>=0&&last-begin>=2)spans.Add((begin,last+1));
        var lengths=spans.Select(s=>s.End-s.Start).Where(n=>n>=Math.Max(3,h/400)).OrderBy(x=>x).ToArray();
        double typical=lengths.Length==0?Math.Max(6,h/55.0):lengths[(int)((lengths.Length-1)*.60)];
        // Split oversized regions at genuine projection valleys. This deals with long descenders
        // or scattered marks bridging lines; avoid blindly splitting a single tall line.
        var split=new List<(int Start,int End)>();
        void SplitSpan(int a,int b,int depth=0){
            if(b-a<typical*1.55||depth>8){split.Add((a,b));return;}
            int minSide=Math.Max(4,(int)(typical*.55)),best=-1;double value=double.MaxValue;
            for(int y=a+minSide;y<=b-minSide;y++){
                if(projection[y]>projection[Math.Max(a,y-1)]||projection[y]>projection[Math.Min(b-1,y+1)])continue;
                double left=0,right=0;
                for(int j=a;j<y;j++)left=Math.Max(left,projection[j]);
                for(int j=y;j<b;j++)right=Math.Max(right,projection[j]);
                double relative=projection[y]/Math.Max(1,Math.Min(left,right));
                if(relative<.52 && relative<value){best=y;value=relative;}
            }
            if(best<0){split.Add((a,b));return;}
            SplitSpan(a,best,depth+1);SplitSpan(best,b,depth+1);
        }
        foreach(var (a,b) in spans)SplitSpan(a,b);
        var merged=new List<(int Start,int End)>();
        foreach(var span in split) {
            if(merged.Count>0){var prev=merged[^1];int gap=span.Start-prev.End;
                double prevInk=0,nextInk=0;
                for(int j=prev.Start;j<prev.End;j++)prevInk+=projection[j];
                for(int j=span.Start;j<span.End;j++)nextInk+=projection[j];
                bool smallMarks=Math.Min(prevInk,nextInk)<Math.Max(prevInk,nextInk)*.095 && Math.Min(prev.End-prev.Start,span.End-span.Start)<typical*.55;
                if(gap>=0&&gap<=Math.Max(1,typical*.50)&&
                    (smallMarks || (gap<=typical*.25 && span.End-prev.Start<=typical*1.65&&
                    (span.End-span.Start<typical*.45||prev.End-prev.Start<typical*.45)))){
                    merged[^1]=(prev.Start,span.End);continue;
                }}
            merged.Add(span);
        }
        var result=new List<Region>();
        for(int i=0;i<merged.Count;i++){
            var (a,b)=merged[i];int left=w,right=0,ink=0;
            // Reserve a few pixels above/below threshold bands for ascenders/descenders.
            int pad=Math.Clamp((int)Math.Round(typical*.30),2,15);
            int y0=Math.Max(i==0?0:(merged[i-1].End+a)/2,a-pad),y1=Math.Min(i==merged.Count-1?h:(b+merged[i+1].Start)/2,b+pad);
            var lineColumns=new int[w];
            for(int y=y0;y<y1;y++)for(int x=0;x<w;x++)if(mask[y*w+x]!=0){lineColumns[x]++;ink++;}
            // Ignore tiny marks far from the main text. A distant margin speck must
            // not cause a short word to be stretched to the full page width.
            var groups=new List<(int Start,int End,int Ink)>();
            int xStart=-1,xLast=-1,xInk=0,gapLimit=Math.Max(5,(int)(typical*1.2));
            for(int x=0;x<w;x++){
                if(lineColumns[x]>0){
                    if(xStart<0||x-xLast>gapLimit){
                        if(xStart>=0)groups.Add((xStart,xLast+1,xInk));
                        xStart=x;xInk=0;
                    }
                    xLast=x;xInk+=lineColumns[x];
                }
            }
            if(xStart>=0)groups.Add((xStart,xLast+1,xInk));
            int primary=groups.Count==0?0:groups.Max(g=>g.Ink);
            while(groups.Count>1&&groups[0].Ink<Math.Max(6,primary*.075)&&groups[0].End-groups[0].Start<typical*1.8)groups.RemoveAt(0);
            while(groups.Count>1&&groups[^1].Ink<Math.Max(6,primary*.075)&&groups[^1].End-groups[^1].Start<typical*1.8)groups.RemoveAt(groups.Count-1);
            if(groups.Count==0)continue;
            left=groups[0].Start;right=groups[^1].End;
            if(ink<Math.Max(10,w/35)||right-left<Math.Max(6,w/65)||b-a<3)continue;
            int x0=Math.Max(0,left-pad),x1=Math.Min(w,right+pad);
            int xx=(int)Math.Floor(x0*(double)img.Width/w),yy=(int)Math.Floor(y0*(double)img.Height/h);
            int rr=Math.Min(img.Width,(int)Math.Ceiling(x1*(double)img.Width/w)),bb=Math.Min(img.Height,(int)Math.Ceiling(y1*(double)img.Height/h));
            if(rr>xx&&bb>yy)result.Add(new(xx,yy,rr-xx,bb-yy));
        }
        return new(result,new GrayImage(img.Width,img.Height,cleanPixels));
    }
}
