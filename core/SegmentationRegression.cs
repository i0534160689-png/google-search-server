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
    }
}
