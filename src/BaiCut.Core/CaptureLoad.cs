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
        !recording ? 0 : pressure ? 320 : pixels > 2560*1440 ? 100 : 60;
}
