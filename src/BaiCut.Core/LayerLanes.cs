namespace BaiCut.Core;

// Visual packing only. Overdraw order stays in the immutable edit and in the renderer.
public sealed class LayerLanes
{
    private readonly List<LayerClip> _clips=[];
    private LayerLanes(LayerType kind,int number) { Kind=kind; Number=number; }
    public LayerType Kind { get; }
    public int Number { get; }
    public IReadOnlyList<LayerClip> Items => _clips;
    public int FirstVisible(long tick)
    {
        int lo=0,hi=_clips.Count;
        while(lo<hi)
        {
            int mid=(lo+hi)/2;
            var item=_clips[mid];
            if(item.Start+item.Length<=tick) lo=mid+1; else hi=mid;
        }
        return lo;
    }

    public LayerClip? Hit(long tick)
    {
        int lo=0,hi=_clips.Count;
        while(lo<hi)
        {
            int mid=lo+(hi-lo)/2;
            if(_clips[mid].Start<=tick) lo=mid+1; else hi=mid;
        }
        return lo>0 && tick<_clips[lo-1].Start+_clips[lo-1].Length ? _clips[lo-1] : null;
    }

    // Coalesce adjacent occurrences only when they reference the same
    // contiguous media and all visible/audible parameters agree. Do not
    // reorder layers: the authored order is also their compositing order.
    public static IEnumerable<LayerClip> PlaybackRuns(IEnumerable<LayerClip> clips)
    {
        LayerClip? run=null;
        long length=0;
        foreach(var next in clips)
        {
            if(next.Card!=null)continue;
            if(run!=null && run.Kind==next.Kind && run.MediaId==next.MediaId &&
               run.Animation==null && next.Animation==null && run.Start+length==next.Start &&
               (run.Kind==LayerType.Photo || run.Offset+length==next.Offset) && run.Volume==next.Volume &&
               run.Scale==next.Scale && run.Top==next.Top && run.Left==next.Left && run.Opacity==next.Opacity &&
               run.Rotation==next.Rotation && run.Framing==next.Framing && run.Portrait==next.Portrait)
            {
                length+=next.Length;
                continue;
            }
            if(run!=null)yield return run.Length==length?run:run with{Length=length};
            run=next;
            length=next.Length;
        }
        if(run!=null)yield return run.Length==length?run:run with{Length=length};
    }

    public static IReadOnlyList<LayerLanes> Pack(IReadOnlyList<LayerClip> layers,bool motionOnTop)
    {
        if(layers.Count==0) return [];
        var rows=new List<LayerLanes>();
        foreach(var group in layers.Where(l=>!motionOnTop || l.Card==null).GroupBy(l=>l.Kind)
            .OrderBy(g=>g.Key switch { LayerType.Motion=>0,LayerType.Photo=>1,LayerType.Video=>2,LayerType.Narration=>3,LayerType.Audio=>4,_=>5 }))
        {
            var pending=new PriorityQueue<LayerLanes,(long End,int Row)>();
            int num=0;
            foreach(var clip in group.OrderBy(l=>l.Start))
            {
                LayerLanes row;
                if(pending.TryPeek(out _,out var available) && available.End<=clip.Start)
                    row=pending.Dequeue();
                else
                {
                    row=new(group.Key,++num);
                    rows.Add(row);
                }
                row._clips.Add(clip);
                pending.Enqueue(row,(clip.Start+clip.Length,row.Number));
            }
        }
        return rows;
    }
}
