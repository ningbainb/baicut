namespace BaiCut.Core;

public enum RegionKind { Blur, Spotlight, Cover }
public enum RegionTransition { None, Linear, Smooth }

// Top-left normalized source coordinates, as in DogSC OverlayTimeline.
// A shot can extend beyond the cut to preserve its phase after a split.
public sealed record ScreenRegion(long Start,long End,double X,double Y,double Width,double Height,
    RegionKind Kind=RegionKind.Blur,double Intensity=.55,double Dim=.22,double Radius=.08,
    RegionTransition Transition=RegionTransition.None,int InMs=300,int OutMs=300)
{
    public void Validate()
    {
        static bool Unit(double n)=>double.IsFinite(n) && n is >=0 and <=1;
        if (Start< -90000000000L || End>90000000000L || End<=Start || !Unit(X) || !Unit(Y) ||
            !Unit(Width) || !Unit(Height) || Width<=0 || Height<=0 || X+Width>1.000001 || Y+Height>1.000001 ||
            !Unit(Intensity) || !Unit(Dim) || !Unit(Radius) || Radius>.5 || !Enum.IsDefined(Kind) ||
            !Enum.IsDefined(Transition) || InMs is <0 or >60000 || OutMs is <0 or >60000)
            throw new InvalidDataException("局部效果范围无效。");
    }
    public float Envelope(long time)
    {
        if (time<Start || time>=End) return 0;
        if (Transition==RegionTransition.None || Kind==RegionKind.Cover) return 1;
        float t=Math.Min(InMs==0 ? 1 : (time-Start)/(InMs*90f),OutMs==0 ? 1 : (End-time)/(OutMs*90f));
        t=Math.Clamp(t,0,1);
        return Transition==RegionTransition.Smooth ? t*t*t*(t*(t*6-15)+10) : t;
    }
}

public sealed partial class EditSession
{
    public bool SetRegions(ScreenRegion[]? effects)
    {
        if(effects is {Length:0})effects=null;
        var candidate=Selection with {Regions=effects?.ToArray()};
        return !candidate.SameRegions(Selection) && Replace(candidate);
    }

    public bool AddRegion(ScreenRegion effect)
    {
        effect.Validate();
        if(effect.Start<0 || effect.End>Current.Duration)return false;
        var clips=Current.Clips.ToArray();
        int first=Current.Find(effect.Start);
        for(int i=first;i<clips.Length && Current.At(i)<effect.End;i++)
        {
            var c=clips[i];
            long shift=c.Start-Current.At(i);
            var local=effect with {Start=effect.Start+shift,End=effect.End+shift};
            clips[i]=c with {Regions=(c.Regions ?? []).Append(local).OrderBy(e=>e.Start).ToArray()};
        }
        return Apply(clips,first);
    }
}
