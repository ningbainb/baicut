namespace BaiCut.Core;

public enum ZoomPace { Hold,SlowPush,PullBack }

// Source-relative geometry. End is the end of the hold, before the optional
// return. Do not restart the clock at a cut through a move.
public sealed record ZoomMove(long Start,long End,double X,double Y,int Percent=160,int EnterMs=550,
    int ExitMs=450,ZoomPace Pace=ZoomPace.Hold,SpatialCurve? Curve=null,bool Follow=false)
{
    public static void Validate(ZoomMove[] moves)
    {
        long prior=long.MinValue;
        if(moves.Length is <1 or >1024)throw new InvalidDataException("缩放区间数量无效。");
        foreach(var m in moves)
        {
            if(m==null || m.Start<prior || m.End<=m.Start || m.Start< -90000000000L || m.End>90000000000L ||
               m.Percent is <105 or >400 || m.X is not (>=0 and <=1) || m.Y is not (>=0 and <=1) ||
               m.EnterMs is <0 or >60000 || m.ExitMs is <0 or >60000 || m.Curve?.Valid()==false || !Enum.IsDefined(m.Pace))
                throw new InvalidDataException("缩放位置或时间无效，请检查镜头是否重叠。");
            prior=m.End;
        }
    }
    public double Progress(long tick)
    {
        long duration=Pace==ZoomPace.Hold ? Math.Min(End-Start,90L*EnterMs):End-Start;
        double t=duration==0 ? 1:Math.Clamp((tick-Start)/(double)duration,0,1);
        if(Pace!=ZoomPace.Hold)return FollowTrack.Bezier(.28,.08,.72,.92,t);
        return Curve is { } c ? FollowTrack.Bezier(c.X1,c.Y1,c.X2,c.Y2,t) : FollowTrack.Bezier(.65,0,.35,1,t);
    }
}

public sealed partial class FollowTrack
{
    // A touching cut has one incoming curve. Keep intentional overlaps stacked.
    private double? OutgoingZoom(LensShot lens,long local,SpatialShot[] shots)
    {
        if(local<lens.HoldEnd-750 || lens.Authored?.Pace==ZoomPace.PullBack)return null;
        var incoming=SpatialShot.Receiving(shots,lens.HoldEnd+_origin);
        if(incoming==null || incoming.Entrance!=SlideFrom.None)return null;
        return 1-incoming.Incoming(local+_origin);
    }

    internal float? OutgoingTilt(SpatialShot shot,long time)
    {
        long edge=shot.End-90L*shot.ExitMs-_origin;
        int i=Floor(_shots,edge+750,static x=>x.Begin);
        if(i<0 || Math.Abs(_shots[i].Begin-edge)>750)
        {
            edge=shot.End-_origin;
            i=Floor(_shots,edge+750,static x=>x.Begin);
        }
        if(i<0 || Math.Abs(_shots[i].Begin-edge)>750 || _shots[i].Disabled ||
            _shots[i].Authored?.Pace==ZoomPace.PullBack || PreviousAdjacent(i)!=null)return null;
        long local=time-_origin;
        return local<_shots[i].Begin?1:1-(float)Math.Clamp(Entry(_shots[i],local),0,1);
    }
}

public sealed partial class EditSession
{
    public bool AddZoom(ZoomMove move)
    {
        ZoomMove.Validate([move]);
        if(move.Start<0 || move.End>Current.Duration)return false;
        var next=Current.Clips.ToArray();
        int first=Current.Find(move.Start);
        for(int i=first;i<next.Length && Current.At(i)<move.End+90L*move.ExitMs;i++)
        {
            var clip=next[i];
            var style=clip.Pointer??new PointerLook(LensMode.Fixed,Visible:false,Rings:false);
            long shift=clip.Start-Current.At(i);
            var local=move with {Start=move.Start+shift,End=move.End+shift};
            var items=style.Moves??[];
            if(items.Any(m=>m.Start<local.End && m.End>local.Start))return false;
            next[i]=clip with {Pointer=style with {Moves=items.Append(local).OrderBy(m=>m.Start).ToArray()}};
        }
        return Apply(next,first);
    }
}
