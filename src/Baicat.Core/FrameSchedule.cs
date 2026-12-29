namespace Baicat.Core;

/// <summary>Constant-rate export only. Live captures retain their original timestamps.</summary>
public sealed class FrameSchedule
{
    public const int TicksPerSecond = 90_000;
    private readonly long _duration;
    private readonly int _step;

    public FrameSchedule(long durationTicks, int framesPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationTicks);
        if (framesPerSecond is not (30 or 60))
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));

        _duration = durationTicks;
        _step = TicksPerSecond / framesPerSecond;
        // Ceiling division without overflowing when duration is close to long.MaxValue.
        Count = durationTicks == 0 ? 0 : 1 + (durationTicks - 1) / _step;
    }

    public long Count { get; }

    public long Pts(long index)
    {
        if ((ulong)index >= (ulong)Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        return index * _step;
    }

    public (TimeSpan Start, TimeSpan End) MediaTime(long index)
    {
        long start = Pts(index);
        long end = index == Count - 1 ? _duration : start + _step;
        return (ToMediaTime(start), ToMediaTime(end));
    }

    // Round absolute endpoints, never repeatedly add a rounded 1/60 of a second.
    private static TimeSpan ToMediaTime(long pts) =>
        TimeSpan.FromTicks(checked((long)(((Int128)pts * TimeSpan.TicksPerSecond + TicksPerSecond / 2) / TicksPerSecond)));
}
