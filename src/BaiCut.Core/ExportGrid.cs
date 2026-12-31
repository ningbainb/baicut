namespace BaiCut.Core;

/// Absolute timestamps avoid adding a rounded 16.667 ms or AAC block duration.
public readonly record struct ExportGrid
{
    public long End { get; }
    public long Frames { get; }
    private readonly int _step;

    public ExportGrid(long duration, int fps)
    {
        if (duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        End = duration;
        _step = 90000 / fps;
        Frames = 1 + (duration - 1) / _step;
    }

    public (long Start, long End) At(long frame)
    {
        if ((ulong)frame >= (ulong)Frames) throw new ArgumentOutOfRangeException(nameof(frame));
        long start = frame * _step;
        return (start, start + Math.Min(_step, End - start));
    }

    // The output grid is 90 kHz. Decoder sample end is 100 ns. Do not
    // overwrite clean pixels needed by a second placement, a repeated frame,
    // a cut inside this same sample, or the last AAC packet trailing the picture.
    public static bool CanOverlaySource(long sampleEnd,long? nextSource,long duration,bool shared,long sampleStart=0)
    {
        if(shared)return false;
        if(nextSource==null)return true;
        if(nextSource.Value>duration-4500)return false;
        long next=EditSession.Time(nextSource.Value).Ticks;
        return next+50>=sampleEnd || next+60<sampleStart;
    }

    public static bool NativePixels(CaptureSize destination,int width,int height,bool bt709,bool fullRange) =>
        bt709 && !fullRange && destination.Width==width && destination.Height==height;

    public static long AudioAt(long time) => checked((time * 8 + 7) / 15);
    public static double Phase(long elapsed, int steps, long interval) => steps <= 0 || interval <= 0
        ? 1 : (1d + Math.Min(steps, elapsed / interval)) / (steps + 1);
}

// Two placements share a decode only if their media clock and output sampling
// agree. Position, alpha and crop location are applied at draw time.
public readonly record struct VideoPlaneKey(string Source,long Bias,int Width,int Height,bool FullSize)
{
    public static VideoPlaneKey From(string source,LayerClip clip,FrameRect box) =>
        new(source,clip.Offset-clip.Start,box.Width,box.Height,clip.Framing is {Zoom:>100});
}
