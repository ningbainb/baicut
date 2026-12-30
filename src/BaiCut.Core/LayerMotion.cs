namespace BaiCut.Core;

public enum StickerMotion { None,Fade,Pop,SlideLeft,SlideRight,SlideUp,SlideDown,SlideTopLeft,SlideTopRight,SlideBottomLeft,SlideBottomRight }
public enum ElementCurve { Smooth,Swift,Gentle }

// Port of ElementMotion and FrameScene.stickerAnimationTransform. Positions
// are canvas relative. Only the entry/exit windows need timed overlay samples.
public sealed record LayerMotion(StickerMotion Entry=StickerMotion.Pop,StickerMotion? Exit=null,
    ElementCurve Curve=ElementCurve.Swift,int EnterMs=400,int ExitMs=300)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Entry) || Exit is { } e && !Enum.IsDefined(e) || !Enum.IsDefined(Curve) ||
            EnterMs is <0 or >5000 || ExitMs is <0 or >5000)
            throw new InvalidDataException("贴图动效无效。");
    }
    public StickerMotion Departure()=>Exit??Entry switch
    {
        StickerMotion.SlideLeft=>StickerMotion.SlideRight,StickerMotion.SlideRight=>StickerMotion.SlideLeft,
        StickerMotion.SlideUp=>StickerMotion.SlideDown,StickerMotion.SlideDown=>StickerMotion.SlideUp,
        StickerMotion.SlideTopLeft=>StickerMotion.SlideBottomRight,StickerMotion.SlideTopRight=>StickerMotion.SlideBottomLeft,
        StickerMotion.SlideBottomLeft=>StickerMotion.SlideTopRight,StickerMotion.SlideBottomRight=>StickerMotion.SlideTopLeft,
        _=>Entry
    };
    private double Ease(double t)
    {
        t=Math.Clamp(t,0,1);
        return Curve switch
        {
            ElementCurve.Smooth=>t*t*t*(t*(6*t-15)+10),
            ElementCurve.Gentle=>1-Math.Pow(1-t,3),
            _=>1-Math.Pow(1-t,4)
        };
    }
    private (long A,long B) Times(long length)
    {
        long a=Entry==StickerMotion.None ? 0:EnterMs*90L;
        long b=Departure()==StickerMotion.None?0:ExitMs*90L;
        if(a+b<=length)return (a,b);
        a=(long)(length*(double)a/(a+b));return(a,length-a);
    }

    public (FrameRect Box,double Opacity,long Next) At(LayerClip clip,long time,CaptureSize canvas,FrameRect box)
    {
        long total=clip.Length+clip.Offset,t=Math.Clamp(time-clip.Start+clip.Offset,0,total);
        var (intro,outro)=Times(total);
        bool entering=t<intro,leaving=t>=total-outro && outro>0;
        var mode=entering?Entry:leaving?Departure():StickerMotion.None;
        const long step=3000;
        long sample=t/step*step;
        double p=entering?Ease(sample/(double)intro):leaving?Ease((total-Math.Max(total-outro,sample))/(double)outro):1;
        long next=entering?Math.Min(intro,sample+step):leaving?Math.Min(total,sample+step):total-outro;
        double x=box.X+box.Width*.5,y=box.Y+box.Height*.5;
        double external=Math.Max(.85,box.Width*.5/canvas.Width+.06);
        int horizontal=mode switch
        {
            StickerMotion.SlideLeft or StickerMotion.SlideTopLeft or StickerMotion.SlideBottomLeft=>-1,
            StickerMotion.SlideRight or StickerMotion.SlideTopRight or StickerMotion.SlideBottomRight=>1,_=>0
        };
        int vertical=mode switch
        {
            StickerMotion.SlideUp or StickerMotion.SlideTopLeft or StickerMotion.SlideTopRight=>-1,
            StickerMotion.SlideDown or StickerMotion.SlideBottomLeft or StickerMotion.SlideBottomRight=>1,_=>0
        };
        if(horizontal!=0)x+=((horizontal<0?-external:1+external)*canvas.Width-x)*(1-p);
        if(vertical!=0)y+=((vertical<0?-external:1+external)*canvas.Height-y)*(1-p);
        double zoom=mode==StickerMotion.Pop?.72+p*.28:1;
        int w=Math.Max(2,(int)Math.Round(box.Width*zoom)),h=Math.Max(2,(int)Math.Round(box.Height*zoom));
        return (new((int)Math.Round(x-w*.5),(int)Math.Round(y-h*.5),w,h),p*clip.Opacity*.01,
            time+Math.Max(1,next-t));
    }
}
