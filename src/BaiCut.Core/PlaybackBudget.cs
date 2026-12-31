namespace BaiCut.Core;

// Written by the playback clock, read by the single project indexer.
// No timer, UI callbacks or synchronization on the video delivery path.
public sealed class PlaybackBudget
{
    private long _since=-1,_last=-1,_moved=-1,_position,_until=-1;
    public void Reset()
    {
        _since=_last=_moved=-1;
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
        _last=now;_position=position;
        if(now-_since>=1200)Volatile.Write(ref _until,now+90);
    }

    public bool Allows(long now)=>now<Volatile.Read(ref _until);

    public static bool Spare(int cores,ulong idle,ulong elapsed) =>
        cores>=12 && elapsed>0 && idle<=elapsed && (double)idle/elapsed>=.38;
}
