namespace BaiCut.Core;

/// A late frame, slow conversion or growing queue gives capture a short
/// recovery interval. A cumulative gap counter must never pin it permanently.
public sealed class CaptureLoad
{
    private long _seen, _until;
    public bool Update(long now, long events, int queued)
    {
        if (events != _seen || queued >= 3) _until = now + 1500;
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
    private long _last=-1;

    public int Delay(long now,bool active,bool pressure,long pixels)
    {
        if (!active) _last=-1;
        if (_last<0) return 0;
        int interval=CaptureLoad.ExportInterval(active,pressure,pixels);
        return (int)Math.Clamp(interval-(now-_last),0L,interval);
    }

    public void Submitted(long now)=>_last=now;
}
