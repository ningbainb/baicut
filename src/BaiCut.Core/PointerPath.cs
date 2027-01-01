namespace BaiCut.Core;

public enum CursorShape { Arrow, Hand, Text, Cross, Prohibited, Dot, Auto, Horizontal, Vertical, DiagonalDown, DiagonalUp, Move }
public enum ClickFeedback { Ripple, Glow, Pulse, Burst }
public readonly record struct PointerSample(long Tick, double X, double Y, bool Visible = true, bool Click = false,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    CursorShape Shape=CursorShape.Arrow,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Hold=false,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Dragging=false);

// The recorder is the sole writer. Readers get the history only after capture has stopped.
public sealed class PointerHistory
{
    private readonly List<PointerSample> _samples = [];
    private readonly List<MotionPoint> _clicks = [];
    private long _last = -1;
    public IReadOnlyList<PointerSample> Samples => _samples;
    public IReadOnlyList<MotionPoint> Clicks => _clicks;
    public void Observe(PointerSample item)
    {
        if (item.Tick <= _last) return;
        var previous = _last; _last = item.Tick;
        if (!item.Visible) item = new(item.Tick, 0, 0, false);
        if (item.Click && _clicks.Count < 10000) _clicks.Add(new(item.Tick, item.X, item.Y));
        if (_samples.Count >= PointerPath.Maximum) return;
        if (_samples.Count != 0)
        {
            var last = _samples[^1];
            if (!item.Click && item.Visible == last.Visible && item.X == last.X && item.Y == last.Y && item.Shape == last.Shape && item.Dragging==last.Dragging) return;
            if (last.Visible && previous - last.Tick > 3000 && _samples.Count < PointerPath.Maximum - 1)
                _samples.Add(last with { Tick = previous, Click = false, Hold = true });
        }
        _samples.Add(item);
    }
}
public readonly record struct PointerSpan(long Begin, long End, double X, double Y, double ToX, double ToY);

public static class PointerPath
{
    public const int Maximum = 240000;
    public static void Validate(IReadOnlyList<PointerSample> keys)
    {
        if (keys.Count > Maximum) throw new InvalidDataException("指针轨迹过长。");
        long previous = -1;
        foreach (var p in keys)
        {
            if (p.Tick <= previous || !Enum.IsDefined(p.Shape) || p.Hold && p.Click || p.X is not (>= 0 and <= 1) || p.Y is not (>= 0 and <= 1))
                throw new InvalidDataException("指针关键帧无效。");
            previous = p.Tick;
        }
    }

    // Preserve the click anchor and never bridge a hidden span. Static samples are held
    // until the next actual movement, so a long pause costs one span, not one per frame.
    public static IReadOnlyList<PointerSpan> Build(IReadOnlyList<PointerSample> keys, long start, long length, bool smooth)
    {
        Validate(keys);
        if (start < 0 || length <= 0 || start > long.MaxValue - length) throw new ArgumentOutOfRangeException(nameof(start));
        var points = keys.ToArray();
        if (smooth)
            for (int i = 1; i < keys.Count - 1; i++)
            {
                var a = keys[i - 1]; var b = keys[i]; var c = keys[i + 1];
                if (b.Click || !b.Visible || !a.Visible || !c.Visible || c.Tick - a.Tick > 13500) continue;
                points[i] = b with { X = (a.X + 2 * b.X + c.X) * .25, Y = (a.Y + 2 * b.Y + c.Y) * .25 };
            }
        var output = new List<PointerSpan>();
        for (int i = 0; i < points.Length; i++)
        {
            var a = points[i];
            if (!a.Visible) continue;
            if (a.Tick >= start + length) break;
            var b = i + 1 < points.Length ? points[i + 1] : a with { Tick = start + length };
            if (b.Tick <= start) continue;
            if (!b.Visible) b = a with { Tick = b.Tick };
            long left = Math.Max(a.Tick, start), right = Math.Min(b.Tick, start + length);
            long ramp = Math.Max(a.Tick, b.Tick - 5400);
            if (left < ramp)
            {
                output.Add(new(left - start, Math.Min(right, ramp) - start, a.X, a.Y, a.X, a.Y));
                left = ramp;
            }
            if (right <= left) continue;
            double t = (left - ramp) / (double)(b.Tick - ramp), u = (right - ramp) / (double)(b.Tick - ramp);
            output.Add(new(left - start, right - start, a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y), a.X + u * (b.X - a.X), a.Y + u * (b.Y - a.Y)));
        }
        return output;
    }
}
