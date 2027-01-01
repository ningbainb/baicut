namespace BaiCut.Core;

// The anchor follows a source sample through splits and repeated takes.
// Duration lives on the output clock and may cross cuts (DogSC RecordingMarker).
public sealed record EditorMark(Guid SourceId,long Ticks,long Duration=0,string? Name=null);
public readonly record struct MarkerPosition(EditorMark Mark,long Stamp,long End);

public sealed class MarkerTrack
{
    public const int Limit=20_000;
    public static readonly MarkerTrack Empty=new([]);
    public IReadOnlyList<EditorMark> Items {get;}
    private readonly Dictionary<Guid,EditorMark[]> _index;
    private readonly long _longest;

    private MarkerTrack(EditorMark[] items)
    {
        Items=Array.AsReadOnly(items);
        _index=items.GroupBy(m=>m.SourceId).ToDictionary(g=>g.Key,g=>g.OrderBy(m=>m.Ticks).ToArray());
        foreach(var mark in items)_longest=Math.Max(_longest,mark.Duration);
    }

    public static MarkerTrack From(IEnumerable<EditorMark>? source)
    {
        if(source==null)return Empty;
        var items=source.Take(Limit+1).ToArray();
        if(items.Length>Limit || items.Any(m=>m is null || m.SourceId==Guid.Empty || m.Ticks<0 || m.Duration<0 || m.Name?.Length>120))
            throw new InvalidDataException("标记数量、范围或名称无效。");
        return items.Length==0?Empty:new MarkerTrack(items);
    }

    public MarkerTrack Merge(IEnumerable<EditorMark>? extra) =>
        extra is null or IReadOnlyCollection<EditorMark> {Count:0} ? this : From(Items.Concat(extra));

    public static TimeSpan90 Expand(long anchor,long duration)
    {
        long length=Math.Min(180000,duration);
        long space=duration-anchor;
        return space>=length || space>=anchor ? new(anchor,anchor+Math.Min(space,length))
            : new(Math.Max(0,anchor-length),anchor);
    }

    // Search only the visible cuts and the matching portion of each source.
    // Never materialize a marks × occurrences array for long repeated edits.
    public IEnumerable<MarkerPosition> Occurrences(EditSnapshot edit,long from=0,long until=long.MaxValue)
    {
        from=Math.Max(0,from);
        until=Math.Min(until,edit.Duration);
        if(from>=until || Items.Count==0)yield break;
        long low=Math.Max(0,from-_longest);
        for(int i=edit.Find(low);i<edit.Clips.Count && edit.At(i)<until;i++)
        {
            var clip=edit.Clips[i];
            if(!_index.TryGetValue(clip.SourceId,out var marks))continue;
            long offset=edit.At(i)-clip.Start;
            long start=clip.Start+Math.Max(0,low-edit.At(i));
            long stop=clip.Start+Math.Min(clip.Length,until-edit.At(i));
            int l=0,r=marks.Length;
            while(l<r)
            {
                int mid=l+(r-l)/2;
                if(marks[mid].Ticks<start)l=mid+1;else r=mid;
            }
            for(;l<marks.Length && marks[l].Ticks<stop;l++)
            {
                var mark=marks[l];
                long at=offset+mark.Ticks;
                long end=at+Math.Min(mark.Duration,edit.Duration-at);
                if(at>=from || end>from)yield return new(mark,at,end);
            }
        }
    }
}

public sealed partial class EditSession
{
    public bool EditMarker(EditorMark? original,long start,long end,string? name)
    {
        if(start<0 || end<start || end>Current.Duration || Current.Map.Resolve(start) is not {} point)return false;
        var list=Current.Markers.Items;
        if(original==null && list.Count>=MarkerTrack.Limit)return false;
        name=string.IsNullOrWhiteSpace(name)?null:name.Trim();
        if(name?.Length>120)return false;
        var next=new EditorMark(point.SourceId,point.Ticks,end-start,name);
        if(next==original || list.Any(x=>x!=original && x.SourceId==next.SourceId && x.Ticks==next.Ticks))return false;
        var items=list.ToList();
        if(original==null)items.Add(next);
        else if(items.IndexOf(original) is int i && i>=0)items[i]=next;
        else return false;
        return CommitState(Current.WithMarkers(MarkerTrack.From(items)),Selected);
    }

    public bool RemoveMarker(EditorMark? marker)
    {
        if(Current.Markers.Items.Count==0)return false;
        if(marker==null)return CommitState(Current.WithMarkers(MarkerTrack.Empty),Selected);
        var items=Current.Markers.Items.ToList();
        return items.Remove(marker) && CommitState(Current.WithMarkers(MarkerTrack.From(items)),Selected);
    }
}
