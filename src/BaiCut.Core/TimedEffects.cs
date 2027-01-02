namespace BaiCut.Core;

// Keep source-clock boundaries on both sides of an edit. Split clips sample
// the same transition instead of starting it again at the cut.
public sealed record CameraStep(long Start,long End,int Left,int Top,int Size,int Roundness,
    int Opacity,PortraitShape Shape,bool Full,int EnterMs=450,int ReturnMs=350)
{
    internal static void Validate(CameraStep[]? moves)
    {
        if(moves==null)return;
        long prior=-86_400L*90000;
        if(moves.Length>2048)throw new InvalidDataException("摄像头运镜过多。");
        foreach(var m in moves)
        {
            if(m==null||m.Start<prior||m.End<=m.Start||m.End>172800L*90000||m.Left is <0 or >100||
               m.Top is <0 or >100||m.Size is <5 or >100||m.Roundness is <0 or >100||m.Opacity is <0 or >100||
               m.EnterMs is <0 or >60000||m.ReturnMs is <0 or >60000||!Enum.IsDefined(m.Shape))
                throw new InvalidDataException("摄像头运镜时间或参数无效。");
            prior=m.End;
        }
    }

    internal static int Locate(CameraStep[] moves,long time)
    {
        int lo=0,hi=moves.Length;
        while(lo<hi)
        {
            int k=(lo+hi)/2;
            if(moves[k].End<=time)lo=k+1;else hi=k;
        }
        return lo<moves.Length&&moves[lo].Start<=time?lo:-1;
    }
    internal static double Ease(long delta,int ms)
    {
        double t=ms==0?1:Math.Clamp(delta/(90d*ms),0,1);
        return t*t*t*(10+t*(6*t-15));
    }

    internal static PortraitFrame Blend(PortraitFrame a,PortraitFrame b,double mix,int sourceW,int sourceH,VideoFraming view,bool mirror)
    {
        double L(double u,double v)=>u+(v-u)*mix;
        double w=L(a.Width,b.Width),h=L(a.Height,b.Height);
        var crop=PortraitStyle.Fill(sourceW,sourceH,w,h,view);
        return new(L(a.X,b.X),L(a.Y,b.Y),w,h,L(a.Radius,b.Radius),L(a.Border,b.Border),L(a.Blur,b.Blur),
            L(a.Offset,b.Offset),L(a.Shadow,b.Shadow),mirror?1-crop.U:crop.U,crop.V,mirror?-crop.Width:crop.Width,
            crop.Height,L(a.InsetX,b.InsetX),L(a.InsetY,b.InsetY)){Alpha=L(a.Alpha,b.Alpha)};
    }
}

public sealed record LensRange(long Start,long End,LensFinish Look)
{
    internal static void Validate(LensRange[]? items)
    {
        if(items==null)return;
        if(items.Length>2048)throw new InvalidDataException("屏幕效果过多。");
        long prev=-86400L*90000;
        foreach(var item in items)
        {
            if(item==null||item.Start<prev||item.End<=item.Start||item.End>172800L*90000)
                throw new InvalidDataException("屏幕效果时间无效。");
            item.Look.Validate();prev=item.End;
        }
    }

    public static LensFinish At(LensRange[]? items,long stamp,LensFinish? rest)
    {
        var fallback=rest??None;
        if(items is not {Length:>0})return fallback;
        int first=0,end=items.Length;
        while(first<end)
        {
            int k=(first+end)/2;
            if(items[k].End<=stamp)first=k+1;else end=k;
        }
        if(first>=items.Length||items[first].Start>stamp)return fallback;
        var segment=items[first];
        double ramp=Math.Min(16200,(segment.End-segment.Start)*.3);
        double edge=Math.Min(stamp-segment.Start,segment.End-stamp);
        if(edge>=ramp)return segment.Look;
        double x=Math.Clamp(edge/ramp,0,1);x=x*x*(3-2*x);
        int from=fallback.Style==segment.Look.Style?fallback.Strength:0;
        return segment.Look with{Strength=(int)Math.Round(from+(segment.Look.Strength-from)*x)};
    }
    private static readonly LensFinish None=new(LensMaterial.None);
}

public sealed partial class EditSession
{
    public bool SetLensRange(TimeSpan90 span,LensFinish? finish)
    {
        if(span.Start<0||span.End>Current.Duration||span.Length<1500)return false;
        var clips=Current.Clips.ToArray();bool changed=false;
        for(int i=Current.Find(span.Start);i<clips.Length&&Current.At(i)<span.End;i++)
        {
            var clip=clips[i];long start=span.Start-Current.At(i)+clip.Start,end=start+span.Length;
            var list=new List<LensRange>();
            foreach(var previous in clip.Textures??[])
            {
                if(previous.End<=start||previous.Start>=end){list.Add(previous);continue;}
                if(previous.Start<start)list.Add(previous with{End=start});
                if(previous.End>end)list.Add(previous with{Start=end});
            }
            if(finish is {} insert)list.Add(new(start,end,insert));
            var next=clip with{Textures=list.Count==0?null:list.OrderBy(t=>t.Start).ToArray()};
            if(!clip.SameTextures(next)){changed=true;clips[i]=next;}
        }
        return changed&&Apply(clips,Selected);
    }
}
