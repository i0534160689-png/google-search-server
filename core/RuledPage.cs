namespace Ktav.Core;

// Detect only long, regularly spaced BLUE notebook rules. Never modify the preview/source.
public sealed record PreparedPage(GrayImage Image,int[] RuleRows);
public static class PaperPreparation {
    public static PreparedPage FromBgr(int w,int h,byte[] bgr) {
        if(w<1||h<1||bgr.LongLength!=(long)w*h*3)throw new ArgumentException("Invalid BGR image");
        var p=new byte[w*h];var counts=new int[h];var columns=new int[w];
        bool Blue(int i)=>bgr[i]-bgr[i+2]>=12&&bgr[i]>=bgr[i+1]+3&&bgr[i]>=120&&bgr[i+2]>=70;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int j=y*w+x,i=j*3;p[j]=(byte)((29*bgr[i]+150*bgr[i+1]+77*bgr[i+2]+128)>>8);
            if(Blue(i)){counts[y]++;columns[x]++;}
        }
        var peaks=new List<int>();
        for(int y=0;y<h;y++)if(counts[y]>w*.36)peaks.Add(y);
        var rules=new List<int>();
        for(int k=0;k<peaks.Count;){
            int last=peaks[k],end=k+1;long total=counts[last],weighted=(long)last*counts[last];
            while(end<peaks.Count&&peaks[end]-last<=Math.Max(4,h/500)){
                last=peaks[end++];total+=counts[last];weighted+=(long)last*counts[last];
            }
            rules.Add((int)(weighted/total));k=end;
        }
        if(rules.Count<5)return new(new(w,h,p),Array.Empty<int>());
        var gaps=rules.Zip(rules.Skip(1),(a,b)=>b-a).OrderBy(x=>x).ToArray();
        int pitch=gaps[gaps.Length/2];
        // Fail closed on inconsistent guides, isolated coloured marks, or very dense graphics.
        if(pitch<16||pitch>h/3||gaps.Any(g=>Math.Abs(g-pitch)>Math.Max(4,pitch*.16)))
            return new(new(w,h,p),Array.Empty<int>());
        var near=new bool[h];int radius=Math.Clamp((int)Math.Round(pitch*.052),3,10);
        foreach(int y in rules)for(int j=Math.Max(0,y-radius);j<=Math.Min(h-1,y+radius);j++)near[j]=true;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            if(!near[y]&&columns[x]<=h*.35)continue;
            int j=y*w+x,i=j*3;
            // Preserve dark handwriting; remove only blue-coloured pixels in a guide stripe.
            if((Blue(i)&&p[j]>=150)||(bgr[i]-bgr[i+2]>=5&&bgr[i]>bgr[i+1]&&p[j]>175))p[j]=255;
        }
        return new(new(w,h,p),rules.ToArray());
    }
}
public static class RuledPageSegmenter {
    public static PageAnalysis Analyze(GrayImage img,IReadOnlyList<int> rules){
        int w=img.Width,h=img.Height;
        if(rules.Count<5||rules[0]<0||rules[^1]>=h||rules.Zip(rules.Skip(1),(a,b)=>b-a).Any(g=>g<16))
            return PageSegmenter.Analyze(img);
        int pitch=rules.Zip(rules.Skip(1),(a,b)=>b-a).OrderBy(x=>x).ElementAt((rules.Count-1)/2);
        var regions=new List<Region>();var crops=new List<GrayImage>();
        void Add(Region box,GrayImage crop){regions.Add(box);crops.Add(crop);}
        // Curving seams around ink is preferable to cutting straight across descending letters.
        int[][] seams=rules.Select(y=>Seam(img,y,pitch)).ToArray();
        int headerEnd=Math.Max(0,seams[0].Min());
        if(headerEnd>=12){
            var header=PageSegmenter.Analyze(img.Crop(new(0,0,w,headerEnd)));
            for(int i=0;i<header.Regions.Count;i++)Add(header.Regions[i],header.ImageFor(i));
        }
        for(int j=0;j<seams.Length-1;j++){
            int[] top=seams[j],bottom=seams[j+1];
            int y0=top.Min(),y1=bottom.Max(),hh=y1-y0;
            if(hh<=0)continue;
            var line=new byte[w*hh];Array.Fill(line,(byte)255);
            var rows=new int[hh];var cols=new int[w];int ink=0;
            for(int x=0;x<w;x++)for(int y=top[x];y<bottom[x];y++){
                byte v=img.Pixels[y*w+x];line[(y-y0)*w+x]=v;
                if(v<205){rows[y-y0]++;cols[x]++;ink++;}
            }
            if(ink<Math.Max(30,w/20))continue;
            int first=Array.FindIndex(rows,n=>n>2),last=Array.FindLastIndex(rows,n=>n>2);
            int left=Array.FindIndex(cols,n=>n>2),right=Array.FindLastIndex(cols,n=>n>2);
            if(first<0||left<0||right-left<5)continue;
            int x0=Math.Max(0,left-8),xx=Math.Min(w,right+9),yy=Math.Max(0,first-5),yb=Math.Min(hh,last+6);
            var box=new Region(x0,y0+yy,xx-x0,yb-yy);
            Add(box,new GrayImage(w,hh,line).Crop(new(x0,yy,xx-x0,yb-yy)));
        }
        int footerStart=seams[^1].Max();
        if(h-footerStart>=12){
            var footer=PageSegmenter.Analyze(img.Crop(new(0,footerStart,w,h-footerStart)));
            for(int i=0;i<footer.Regions.Count;i++){
                var b=footer.Regions[i];
                // Ignore tiny fragments of descending letters after the final baseline;
                // substantive writing outside the ruled region is still passed through.
                if(b.Height>=pitch*.30&&b.Width>=pitch)Add(b with{Y=b.Y+footerStart},footer.ImageFor(i));
            }
        }
        return new(regions,img,crops);
    }
    static int[] Seam(GrayImage img,int rule,int pitch){
        int w=img.Width,h=img.Height,step=Math.Max(3,pitch/15),n=(w+step-1)/step;
        int center=rule+(int)(pitch*.09),radius=(int)(pitch*.22);
        int lo=Math.Clamp(center-radius,0,h-1),hi=Math.Clamp(center+radius,lo,h-1),m=hi-lo+1;
        var back=new int[n*m];var prev=new double[m];var next=new double[m];
        double Cost(int j,int k){
            int y=lo+k,x0=j*step,x1=Math.Min(w,x0+step);double cost=0;
            for(int x=x0;x<x1;x++)for(int dy=-1;dy<=1;dy++)
                cost+=Math.Clamp((225-img.Pixels[Math.Clamp(y+dy,0,h-1)*w+x])/100.0,0,1);
            return cost*6/(3*(x1-x0))+Math.Abs(y-center)*.025;
        }
        for(int k=0;k<m;k++)prev[k]=Cost(0,k);
        for(int j=1;j<n;j++){
            for(int k=0;k<m;k++){
                double best=double.MaxValue;int bestIndex=k;
                for(int t=Math.Max(0,k-3);t<=Math.Min(m-1,k+3);t++){
                    double v=prev[t]+.15*Math.Abs(t-k);if(v<best){best=v;bestIndex=t;}
                }
                back[j*m+k]=bestIndex;next[k]=best+Cost(j,k);
            }
            (prev,next)=(next,prev);
        }
        var path=new int[n];path[^1]=Array.IndexOf(prev,prev.Min());
        for(int j=n-1;j>0;j--)path[j-1]=back[j*m+path[j]];
        var result=new int[w];
        for(int x=0;x<w;x++){
            double index=(x-step/2.0)/step;int a=Math.Clamp((int)Math.Floor(index),0,n-1),b=Math.Min(n-1,a+1);
            double f=Math.Clamp(index-a,0,1);
            result[x]=Math.Clamp(lo+(int)Math.Round(path[a]*(1-f)+path[b]*f),0,h);
        }
        return result;
    }
}
