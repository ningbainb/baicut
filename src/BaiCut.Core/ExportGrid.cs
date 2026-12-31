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

    public static long AudioAt(long time) => checked((time * 8 + 7) / 15);
    public static double Phase(long elapsed, int steps, long interval) => steps <= 0 || interval <= 0
        ? 1 : (1d + Math.Min(steps, elapsed / interval)) / (steps + 1);
}
