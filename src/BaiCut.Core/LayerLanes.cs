namespace BaiCut.Core;

// Visual packing only. Overdraw order stays in the immutable edit and in the renderer.
public sealed class LayerLanes
{
    private readonly List<LayerClip> _clips=[];
    private LayerLanes(LayerType kind,int number) { Kind=kind; Number=number; }
    public LayerType Kind { get; }
    public int Number { get; }
    public IReadOnlyList<LayerClip> Items => _clips;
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
