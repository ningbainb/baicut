using System.Text;
namespace BaiCut.Core;

public enum TakeEnd { Save,Restart,Discard }

public readonly record struct TakeSource(long Handle,uint Owner,string Device,FrameRect Bounds,FrameRect? Crop)
{
    public bool Matches(TakeSource candidate)
    {
        if(this!=candidate || Handle==0)return false;
        if(Owner!=0)return Device.Length==0 && Crop==null;
        return !string.IsNullOrEmpty(Device) && Bounds.Width>0 && Bounds.Height>0 &&
            (Crop==null || CaptureRegion.Contains(Bounds.Width,Bounds.Height,Crop.Value));
    }
}

public static class TakeTitle
{
    public static string Clean(string? title)
    {
        var name=(title??"").Trim();
        if(name.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase))name=name[..^4];
        var safe=new StringBuilder();
        foreach(var rune in name.EnumerateRunes())
        {
            if(safe.Length+rune.Utf16SequenceLength>80)break;
            if(Rune.IsControl(rune) || rune.IsAscii && "<>:\"/\\|?*".Contains((char)rune.Value))safe.Append('_');
            else safe.Append(rune);
        }
        name=safe.ToString().Trim(' ','.');
        var stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if(stem is "AUX" or "CON" or "PRN" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length==4 && (stem[..3] is "COM" or "LPT") && "0123456789¹²³".Contains(stem[3]))
            name="_"+name;
        return name;
    }
}

// The warning is derived only from explicit allocator / queue losses.
// Idle frames and intentional 120/144 Hz pacing are excluded.
public sealed class CaptureHealth
{
    public readonly record struct Status(long Good,long Dropped,long Interval,bool Warn);
    private long _at=-1,_written,_dropped;
    private int _bad,_healthy;
    public Status Current {get;private set;}
    public Status Observe(long ms,long written,long dropped,bool paused)
    {
        if(paused || _at<0 || ms<_at || written<_written || dropped<_dropped)
        {
            _at=ms;_written=written;_dropped=dropped;_bad=0;
            if(!paused){Current=default;_healthy=0;}
            return Current;
        }
        if(ms-_at<1000)return Current;
        long delta=ms-_at,good=written-_written,loss=dropped-_dropped;
        _at=ms;_written=written;_dropped=dropped;
        if(loss==0)
        {
            _bad=0;
            if(Current.Warn && ++_healthy>=5)Current=default;
        }
        else
        {
            _healthy=0;
            _bad++;
            if(Current.Warn || loss>=3 || loss>=2 && loss*20>=good+loss || _bad>=2)
                Current=new(good,loss,delta,true);
        }
        return Current;
    }
}
