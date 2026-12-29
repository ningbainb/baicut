namespace BaiCut.Core;

/// <summary>Relative position inside the recorded picture, on the source's 90 kHz clock.</summary>
public readonly record struct MotionPoint(long Tick, double X, double Y);
public readonly record struct FocusWindow(long Begin, long End, int Ramp, double X, double Y);

public static class MotionPlan
{
    public static IReadOnlyList<FocusWindow> Build(IEnumerable<MotionPoint> points, long start, long length, int fps)
    {
        if (start < 0 || length < 1 || fps is < 1 or > 120) throw new ArgumentOutOfRangeException();
        var events = new List<(long Frame, MotionPoint Point)>();
        foreach (var item in points.Where(p => p.Tick >= start && p.Tick - start < length &&
            p.X is >= 0 and <= 1 && p.Y is >= 0 and <= 1).OrderBy(p => p.Tick))
        {
            long frame = (long)Math.Round((item.Tick - start) / 90000d * fps);
            if (events.Count != 0 && frame - events[^1].Frame < fps) continue;
            events.Add((frame, item));
        }

        long last = (long)Math.Ceiling(length / 90000d * fps) - 1;
        var result = new List<FocusWindow>();
        for (int i = 0; i < events.Count; i++)
        {
            var (frame, point) = events[i];
            long begin = Math.Max(0, frame - fps / 3);
            long end = Math.Min(last, frame + fps * 2);
            if (i + 1 < events.Count) end = Math.Min(end, events[i + 1].Frame - fps / 3);
            if (end - begin < 4) continue;
            int ramp = (int)Math.Min((end - begin) / 2, Math.Max(1, fps / 3));
            result.Add(new(begin, end, ramp, point.X, point.Y));
        }
        return result;
    }
}
