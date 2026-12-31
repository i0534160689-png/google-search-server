namespace Ktav.Core;
public static class SegmentationRegression {
    // Synthetic six-line page with two scan rules. No user's scanned image is redistributed.
    public static void Verify(){
        const int w=680,h=940;
        var p=Enumerable.Repeat((byte)240,w*h).ToArray();
        for(int y=0;y<h;y++)for(int x=580;x<583;x++)p[y*w+x]=24;
        for(int y=12;y<h-10;y++)p[y*w+650]=72;
        // Staggered letter-like strokes with gaps between words.
        for(int line=0;line<6;line++){
            int top=70+line*135;
            for(int j=0;j<38;j++){
                int x=56+j*13,yy=top+(j%3)*2;
                for(int y=yy;y<yy+24;y++)for(int dx=0;dx<3;dx++)p[y*w+x+dx]=30;
                for(int dx=0;dx<8;dx++)for(int dy=0;dy<3;dy++)p[(yy+12+dy)*w+x+dx]=25;
            }
            p[(top+65)*w+110]=25;
            p[(top+68)*w+245]=25;
        }
        var page=new GrayImage(w,h,p);
        var result=PageSegmenter.Analyze(page).Regions;
        if(result.Count!=6||result.Any(r=>r.Height>70))
            throw new InvalidOperationException($"Vertical-rule regression: expected 6 separate rows, got {result.Count}.");
        VerifyNotebook();
    }
    static void VerifyNotebook(){
        const int w=620,h=740,pitch=78,start=90;
        var bgr=Enumerable.Repeat((byte)255,w*h*3).ToArray();
        void Pixel(int x,int y,byte b,byte g,byte r){int i=(y*w+x)*3;bgr[i]=b;bgr[i+1]=g;bgr[i+2]=r;}
        for(int k=0;k<8;k++)for(int x=8;x<w-8;x++)Pixel(x,start+k*pitch,239,192,161);
        for(int y=0;y<h;y++)Pixel(580,y,239,192,161);
        for(int k=0;k<7;k++){
            int baseline=start+(k+1)*pitch;
            for(int j=0;j<24;j++){
                int x=60+j*19;
                for(int y=baseline-45;y<baseline+((j%4==0)?13:-4);y++)for(int dx=0;dx<3;dx++)Pixel(x+dx,y,30,30,30);
                for(int dx=0;dx<10;dx++)Pixel(x+dx,baseline-18,25,25,25);
            }
        }
        var prepared=PaperPreparation.FromBgr(w,h,bgr);
        if(prepared.RuleRows.Length!=8)throw new InvalidOperationException("Blue-rule detection regression");
        if(prepared.Image.Pixels[start*w+10]!=255||prepared.Image.Pixels[(start+pitch)*w+60]>50)
            throw new InvalidOperationException("Rule removal damaged dark ink or failed to remove a blue rule");
        var result=PageSegmenter.Analyze(prepared.Image,prepared.RuleRows);
        if(result.Regions.Count!=7||result.Crops?.Count!=7||result.Regions.Any(r=>r.Height>pitch*1.6))
            throw new InvalidOperationException($"Notebook regression: expected 7 lines, got {result.Regions.Count}");
        var blank=PaperPreparation.FromBgr(w,h,Enumerable.Repeat((byte)255,w*h*3).ToArray());
        if(blank.RuleRows.Length!=0)throw new InvalidOperationException("False ruled-page detection");
    }
}
