namespace BaiCut.Core;

// Screen = world * zoom + translation. No per-node layout in the pan loop.
public readonly record struct BoardView(double X,double Y,double Zoom)
{
    public const double Min=.22,Max=3;
    public double WorldX(double x)=>(x-X)/Zoom;
    public double WorldY(double y)=>(y-Y)/Zoom;

    public BoardView ZoomAt(double x,double y,double factor)
    {
        double z=Math.Clamp(Zoom*factor,Min,Max);
        return new(x-WorldX(x)*z,y-WorldY(y)*z,z);
    }

    public bool Visible(double x,double y,double w,double h,double width,double height,double margin=48)=>
        (x+w)*Zoom+X>=-margin&&x*Zoom+X<=width+margin&&
        (y+h)*Zoom+Y>=-margin&&y*Zoom+Y<=height+margin;
}

// A shot is a contiguous run of primary cuts, not a second edit list. Indices
// and times are rechecked on commit, including after an asynchronous import.
public readonly record struct StoryShot(Guid Id,int First,int Count,long Start,long Length)
{
    public int Next=>First+Count;
    public long End=>Start+Length;
    public static StoryShot[] Read(EditSnapshot state)
    {
        var shots=new List<StoryShot>();
        var seen=new HashSet<Guid>();
        for(int i=0;i<state.Clips.Count;)
        {
            var clip=state.Clips[i];
            var key=clip.StoryId??clip.Id;
            int next=i+1;
            while(next<state.Clips.Count&&(state.Clips[next].StoryId??state.Clips[next].Id)==key)next++;
            long at=state.At(i);
            shots.Add(new(seen.Add(key)?key:clip.Id,i,next-i,at,(next<state.Clips.Count?state.At(next):state.Duration)-at));
            i=next;
        }
        return shots.ToArray();
    }
}

public sealed partial class EditSession
{
    public bool MoveShot(StoryShot shot,int to)
    {
        var all=StoryShot.Read(Current);
        if(to<0||to>=all.Length||shot==all[to]||!all.Contains(shot))return false;
        var dest=all[to];
        var clips=Current.Clips.ToList();
        var group=clips.GetRange(shot.First,shot.Count);
        clips.RemoveRange(shot.First,shot.Count);
        bool left=dest.First<shot.First;
        int index=left?dest.First:dest.Next-shot.Count;
        clips.InsertRange(index,group);
        return left?Rearrange(clips,index,(0,dest.Start),(shot.Start,shot.End),(dest.Start,shot.Start),(shot.End,Current.Duration)):
            Rearrange(clips,index,(0,shot.Start),(shot.End,dest.End),(shot.Start,shot.End),(dest.End,Current.Duration));
    }

    private bool ValidRange(Guid id,long duration,long start,long length)=>
        id!=Guid.Empty&&start>=0&&length>0&&length<=duration&&start<=duration-length&&
        (!_lengths.TryGetValue(id,out long prior)||prior==duration);

    public bool InsertShot(StoryShot? after,Guid source,long duration,long start,long length,
        PointerLook? pointer=null,double volume=1,IEnumerable<LayerClip>? tracks=null,IEnumerable<EditorMark>? marks=null)
    {
        if(!ValidRange(source,duration,start,length)||Current.Clips.Count>=10000||
            after is {} shot&&!StoryShot.Read(Current).Contains(shot))return false;
        int index=after?.Next??Current.Clips.Count;
        long at=after?.End??Current.Duration;
        if(tracks!=null&&tracks.Any(t=>t.Start!=at||t.Length>length))return false;
        var markers=Current.Markers.Merge(marks);
        var clips=Current.Clips.ToList();
        clips.Insert(index,new EditClip(Guid.NewGuid(),source,start,length,volume){Pointer=pointer});
        _lengths[source]=duration;
        if(!RippleTracks(clips,index,Current.Layers,tracks??[],Current.Dialogue,(0,at),(-1,length),(at,Current.Duration)))return false;
        Current=Current.WithMarkers(markers);
        return true;
    }

    // Only the adopted source changes. Never stretch a short take or flatten
    // precision cuts. Source-bound pointer/effect tracks cannot move to a
    // different recording. Refuse to discard privacy masks implicitly.
    public bool AdoptShot(StoryShot shot,Guid source,long duration,long start,long length,bool keep,
        PointerLook? pointer=null,double volume=1,IEnumerable<LayerClip>? tracks=null,IEnumerable<EditorMark>? marks=null)
    {
        if(!ValidRange(source,duration,start,length)||length<shot.Length||!StoryShot.Read(Current).Contains(shot))return false;
        var clips=Current.Clips.ToArray();
        for(int i=shot.First;i<shot.Next;i++)
        {
            var old=clips[i];
            if(old.HasMask)return false;
            clips[i]=new EditClip(old.Id,source,start+(Current.At(i)-shot.Start),old.Length,keep?0:volume,keep?old.Caption:null)
                {StoryId=shot.Id,Pointer=pointer,Layout=old.Layout,Finish=old.Finish,Rotation=old.Rotation};
        }
        var dialogue=keep?Current.Dialogue:Current.Dialogue.Slice((0,shot.Start),(-1,shot.Length),(shot.End,Current.Duration));
        var layers=Current.Layers.Concat(tracks??[]).ToArray();
        if(layers.Length>2048||layers.Select(x=>x.MediaId).Distinct().Count()>120)return false;
        _lengths[source]=duration;
        return Apply(clips,shot.First,layers:layers,dialogue:dialogue,markers:Current.Markers.Merge(marks));
    }
}
