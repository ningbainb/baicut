namespace BaiCut.Core;

// The UI clock and direct renderer each publish their own timestamp.
// Only the background indexer reads both. The video path never waits.
public sealed class PlaybackBudget
{
    private long _since=-1,_last=-1,_moved=-1,_position,_until=-1;
    private long _delivered=-1;
    public void Delivered(long pts)=>Volatile.Write(ref _delivered,pts);

    // Direct playback only. Reserve about five 60 Hz frames for the
    // media pipeline. One short yield is advisory, never a decoder reset.
    public bool DeferBlock(long now)
    {
        if(!Allows(now))return false;
        long head=Volatile.Read(ref _delivered);
        long age=now-Volatile.Read(ref _last);
        if(head<0||age is <0 or >90)return false;
        long ahead=head-Volatile.Read(ref _position)-age*90;
        return ahead is >=-9000 and <7200;
    }

    public void Reset()
    {
        _since=_last=_moved=-1;
        Volatile.Write(ref _delivered,-1);
        Volatile.Write(ref _until,-1);
    }

    public void Tick(long now,long position,double speed)
    {
        if(speed is <=0 or >1 || !double.IsFinite(speed)){Reset();return;}
        if(_last<0 || now<_last || now-_last>=90 || position<_position || position-_position>13500 ||
            now-_moved>=100)
        {
            _since=_moved=now;
            Volatile.Write(ref _until,-1);
        }
        if(position!=_position)_moved=now;
        Volatile.Write(ref _position,position);Volatile.Write(ref _last,now);
        if(now-_since>=1200)Volatile.Write(ref _until,now+90);
    }

    public bool Allows(long now)=>now<Volatile.Read(ref _until);

    public static bool Spare(int cores,ulong idle,ulong elapsed) =>
        cores>=12 && elapsed>0 && idle<=elapsed && (double)idle/elapsed>=.38;
}
