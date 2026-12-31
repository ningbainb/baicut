namespace BaiCut.Core;

/// <summary>Immutable half-open ranges in authoring order. Sorted internally by
/// start, with a maximum end for each subtree (DogSC OverlayPlaybackIndex).</summary>
public sealed class IntervalIndex
{
    private readonly record struct Span(long Start, long End, int Index);
    private readonly Span[] _spans;
    private readonly long[] _ends;

    public IntervalIndex(IEnumerable<TimeSpan90> ranges)
    {
        _spans = ranges.Select((r,i)=>new Span(r.Start,r.End,i))
            .Where(s=>s.End>s.Start).OrderBy(s=>s.Start).ToArray();
        _ends = new long[_spans.Length];
        Build(0,_spans.Length);
    }

    private long Build(int lo,int hi)
    {
        if(lo>=hi)return long.MinValue;
        int mid=(lo+hi)/2;
        return _ends[mid]=Math.Max(_spans[mid].End, Math.Max(Build(lo,mid),Build(mid+1,hi)));
    }

    public void Query(long start,long end,List<int> matches)
    {
        matches.Clear();
        if(end<=start)return;
        Collect(0,_spans.Length,start,end,matches);
        // Nested layers paint in the same order as StudioTrack.Attach.
        if(matches.Count>1)matches.Sort();
    }

    private void Collect(int lo,int hi,long start,long end,List<int> result)
    {
        if(lo>=hi || _spans[lo].Start>=end)return;
        int mid=(lo+hi)/2;
        if(_ends[mid]<=start)return;
        var current=_spans[mid];
        Collect(lo,mid,start,end,result);
        if(current.Start>=end)return;
        if(current.End>start)result.Add(current.Index);
        Collect(mid+1,hi,start,end,result);
    }
}
