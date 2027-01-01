using BaiCut.Core;

namespace BaiCut.Media.Windows;

// The camera decoder may be slower than the screen recording. Placement
// follows the main timeline, never the last uploaded camera sample.
public sealed class PortraitClock
{
    internal readonly record struct Segment(long Start,FollowTrack? Lens);
    private readonly Segment[] _runs;
    internal PortraitClock(Segment[] runs)=>_runs=runs;
    public double ZoomAt(long tick)
    {
        int l=0,r=_runs.Length;
        while(l<r)
        {
            int m=(l+r)>>1;
            if(_runs[m].Start<=tick)l=m+1;else r=m;
        }
        if(l==0)return 1;
        ref readonly var run=ref _runs[l-1];
        return run.Lens?.ScaleAt(tick-run.Start)??1;
    }
}

public static partial class EditorMedia
{
    public static PortraitClock? PortraitTiming(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> assets)
    {
        if(!edit.Layers.Any(l=>l.Portrait!=null)||!edit.Clips.Any(c=>c.Pointer!=null))return null;
        var plan=PreparePlan(edit,assets,default);
        var result=new List<PortraitClock.Segment>();
        long at=0;
        foreach(var clip in Consecutive(edit))
        {
            result.Add(new(at,plan.Tracks.GetValueOrDefault(clip.Id)));
            at+=clip.Length;
        }
        return new(result.ToArray());
    }
}
