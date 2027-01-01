namespace BaiCut.Core;

/// A late frame, slow conversion or growing queue gives capture a short
/// recovery interval. A cumulative gap counter must never pin it permanently.
public sealed class CaptureLoad
{
    private long _seen, _until, _lastWarning=-1000;
    private int _misses;
    public bool Update(long now, long events, int queued, int misses=0)
    {
        // A single late source update can be a compositor hiccup or a
        // deliberately quiet app. Yield one turn. A cluster or an actual
        // conversion/write/queue stall warrants a longer recovery.
        if (events != _seen || queued >= 3) _until = now + 1500;
        if (misses != _misses)
        {
            _until=Math.Max(_until,now+(now-_lastWarning<400 ? 750 : 260));
            _lastWarning=now;
            _misses=misses;
        }
        _seen = events;
        return now < _until;
    }

    // Wall-clock pacing only. Timeline ticks and the encoded fps never change.
    public static int ExportInterval(bool recording, bool pressure, long pixels) =>
        !recording ? 0 : pressure ? 320 : pixels > 2560*1440 ? 80 : 48;
}

// Recheck immediately before submitting a frame. A warning can arrive
// during a wait, or the recording can finish while the export is parked.
public sealed class ExportCadence
{
    private long _last=-1, _steady=-1;

    public int Delay(long now,bool active,bool pressure,long pixels)
    {
        if (!active) { _last=_steady=-1; return 0; }
        if (pressure || _steady<0) _steady=now;
        if (_last<0) return 0;
        int interval=CaptureLoad.ExportInterval(active,pressure,pixels);
        // Start conservatively. Spend sustained headroom in small steps.
        // Never accumulate a backlog or "catch up" after a late frame.
        if (!pressure)
        {
            bool uhd=pixels>2560*1440;
            interval=(now-_steady) switch
            {
                >=12000 => uhd ? 34 : 20,
                >=6000 => uhd ? 42 : 25,
                >=2000 => uhd ? 67 : 33,
                _ => interval
            };
        }
        return (int)Math.Clamp(interval-(now-_last),0L,interval);
    }

    public void Submitted(long now)=>_last=now;
}
