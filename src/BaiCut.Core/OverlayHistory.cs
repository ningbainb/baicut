namespace BaiCut.Core;

// A later placement of the same source may request frames that an earlier
// one has just read. Plan in output time, verify against real sample PTS at use.
public readonly record struct OverlaySpan(int Index,string Path,long Start,long End,long Offset,int Width,int Height)
{
    public long Bias=>Offset-Start;
}

public readonly record struct OverlayHistory(int From,int To,long Start,long End,int Slots)
{
    public const int Limit=16*1024*1024;

    public static OverlayHistory[] Plan(IEnumerable<OverlaySpan> layers,int fps)
    {
        if(fps is not (30 or 60))return [];
        int step=90_000/fps;
        var candidates=new List<OverlayHistory>();
        foreach(var source in layers.GroupBy(l=>l.Path,StringComparer.Ordinal))
        {
            var group=source.OrderBy(l=>l.Start).ToArray();
            for(int i=1;i<group.Length;i++)
            {
                var b=group[i];
                if(b.End-b.Start<step*3 || b.Width<=0 || b.Height<=0 || b.Width>4096 || b.Height>4096)continue;
                for(int j=i-1;j>=0;j--)
                {
                    var a=group[j];
                    long lag=a.Bias-b.Bias;
                    if(lag<step || lag>step*15 || lag%step!=0 || a.Start>b.Start-lag || a.End<b.End ||
                        a.Width!=b.Width || a.Height!=b.Height)continue;
                    int slots=checked((int)(lag/step)+1);
                    long bytes=(long)((a.Width+63)&~63)*((a.Height+63)&~63)*3/2;
                    if(bytes*slots>Limit)continue;
                    candidates.Add(new(a.Index,b.Index,b.Start-lag,b.End,slots));
                    break;
                }
            }
        }
        // A single ring is shared across the export, even for 1000 placements.
        var jobs=new List<OverlayHistory>();
        foreach(var item in candidates.OrderBy(j=>j.Start).ThenByDescending(j=>j.End))
            if(jobs.Count==0 || jobs[^1].End<=item.Start)jobs.Add(item);
        return jobs.ToArray();
    }
}
