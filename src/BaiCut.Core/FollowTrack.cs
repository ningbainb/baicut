namespace BaiCut.Core;

public enum LensMode { CursorOnly, Clicks, Continuous, Fixed }
public sealed record ShotAdjustment(long Click, int Percent, double? X = null, double? Y = null, bool Disabled = false);
public sealed record PointerLook(LensMode Mode = LensMode.Clicks, int Percent = 160, int TransitionMs = 700, int HoldMs = 900,
    int Size = 130, int Ink = 0, bool Visible = true, bool Rings = true, bool Smooth = true, double X = .5, double Y = .5,
    ShotAdjustment[]? Shots = null, bool HideWhenIdle = false, int IdleMs = 1200, int Tilt = 2, bool Press = true,
    CursorShape Shape = CursorShape.Auto, ClickFeedback Feedback = ClickFeedback.Ripple, int RingSize = 100, int RingOpacity = 80, int RingInk = 0)
{
    // An array deserialized twice has two identities. A camera shot crossing an
    // otherwise lossless split must remain one shot after saving and reopening.
    public static bool Same(PointerLook? a, PointerLook? b) =>
        a == b || a != null && b != null && a.Shots != b.Shots &&
        a with { Shots = b.Shots } == b && (a.Shots ?? []).AsSpan().SequenceEqual(b.Shots ?? []);

    public void Validate()
    {
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(Shape) || !Enum.IsDefined(Feedback) ||
            RingSize is < 40 or > 300 || RingOpacity is < 5 or > 100 || RingInk is < 0 or > 4 || Percent is < 105 or > 400 || TransitionMs is < 0 or > 3000 || HoldMs is < 100 or > 8000 ||
            Size is < 50 or > 350 || Ink is < 0 or > 2 || X is not (>= 0 and <= 1) || Y is not (>= 0 and <= 1) ||
            IdleMs is < 200 or > 15000 || Tilt is < 0 or > 4 || Shots is { Length: > 10000 } || Shots?.Any(s => s == null || s.Click < 0 || s.Percent is < 105 or > 400 ||
                s.X.HasValue != s.Y.HasValue || (s.X.HasValue && (s.X is not (>= 0 and <= 1) || s.Y is not (>= 0 and <= 1)))) == true)
            throw new InvalidDataException("鼠标跟随参数无效。");
        if (Shots != null && Shots.Select(s => s.Click).Distinct().Count() != Shots.Length) throw new InvalidDataException("镜头编号重复。");
    }
}

public readonly record struct LensShot(long Begin, long HoldEnd, long End, long Click, int Percent, double X, double Y, bool Manual, bool Disabled);
public readonly record struct CameraFrame(double Scale, double Left, double Top, double CursorX, double CursorY, bool Visible,
    double RingX, double RingY, double Ring, double Press, double Angle, CursorShape Shape);

// A source-local, seekable port of DogSC AutoZoomPlanner, ProjectPointerTrack and ZoomAnimation
// (f57b469, MIT). One fixed 120 Hz camera solution is shared by the GPU player, still frame and encoder.
public sealed class FollowTrack
{
    private const long Step = 750;                    // 90 kHz / 120
    private const long Idle = 126000, Settle = 49500;    // 1.4 s and 550 ms
    private const double Mass = 2.4, K = 210, Damping = 42;
    private readonly long _origin, _length, _ramp;
    private readonly PointerLook _look;
    private readonly PointerSample[] _points, _clicks;
    private readonly LensShot[] _shots;
    private readonly Lazy<Key[]> _frames;
    private readonly Lazy<CursorSpring> _cursor;
    private bool AnimatedCursor => _look.Smooth && _look.Visible;
    public bool Prepared => _frames.IsValueCreated && (!AnimatedCursor || _cursor.IsValueCreated);
    private readonly record struct Key(long Time, float X, float Y);
    public IReadOnlyList<LensShot> Shots => _shots;
    public PointerLook Style => _look;
    public FollowTrack(IReadOnlyList<PointerSample> keys, long start, long length, PointerLook look)
    {
        if (start < 0 || length <= 0 || start > long.MaxValue - length || length > 90000L * 86400) throw new ArgumentOutOfRangeException(nameof(length));
        look.Validate();
        _origin = start; _length = length; _look = look; _ramp = look.TransitionMs * 90L;
        PointerPath.Validate(keys);
        var points = new List<PointerSample>();
        PointerSample? last = null;
        foreach (var item in keys)
        {
            if (item.Tick < start) { last = item; continue; }
            if (item.Tick >= start + length) break;
            if (points.Count == 0 && item.Tick > start && last is { } before)
                points.Add(before with { Tick = 0, Click = false });
            points.Add(item with { Tick = item.Tick - start });
        }
        if (points.Count == 0 && last is { } anchor) points.Add(anchor with { Tick = 0, Click = false });
        _points = points.ToArray();
        _clicks = _points.Where(p => p.Visible && p.Click).ToArray();
        var path = _points;
        _cursor = new(() => new CursorSpring(path));
        _shots = Plan(start).ToArray();
        _frames = new(() => Simulate().ToArray());
    }

    private FollowTrack(FollowTrack input, PointerLook look)
    {
        look.Validate();
        _origin = input._origin; _length = input._length; _look = look; _ramp = look.TransitionMs * 90L;
        _points = input._points; _clicks = input._clicks; _cursor = input._cursor;
        var prior = input._look;
        if (look.Mode == prior.Mode && look.Percent == prior.Percent && _ramp == input._ramp && look.HoldMs == prior.HoldMs &&
            look.Shots == prior.Shots && look.X == prior.X && look.Y == prior.Y)
        {
            _shots = input._shots; _frames = input._frames;
        }
        else
        {
            _shots = Plan(_origin).ToArray();
            _frames = new(() => Simulate().ToArray());
        }
    }

    // Ink, size and visibility edits share the same immutable trajectory. Background
    // warmup builds the expensive filters. The timeline only needs shot envelopes.
    public FollowTrack Reframe(PointerLook look) => new(this, look);

    public void Prepare()
    {
        _ = _frames.Value;
        if (AnimatedCursor) _ = _cursor.Value;
    }

    private IEnumerable<LensShot> Plan(long origin)
    {
        if (_look.Mode == LensMode.CursorOnly) yield break;
        if (_look.Mode is LensMode.Continuous or LensMode.Fixed)
        {
            var first = _points.FirstOrDefault(p => p.Visible);
            bool fixedFocus = _look.Mode == LensMode.Fixed;
            if (!fixedFocus && !first.Visible) yield break;
            yield return new(0, _length, _length, -1, _look.Percent, fixedFocus ? _look.X : first.X, fixedFocus ? _look.Y : first.Y, fixedFocus, false);
            yield break;
        }
        var preferences = _look.Shots?.ToDictionary(x => x.Click);
        // RecordingPointerFinalization.prepare passes 0.50, overriding the generic 0.18.
        long lead = _ramp / 2;
        for (int i = 0; i < _points.Length; i++)
        {
            var first = _points[i];
            if (!first.Visible || !first.Click) continue;
            long begin = Math.Max(0, first.Tick - lead), recent = first.Tick;
            long hold = Math.Max(begin + _ramp, recent + _look.HoldMs * 90L);
            while (i + 1 < _points.Length)
            {
                var next = _points[i + 1];
                if (!next.Visible || next.Hold) { i++; continue; }
                if (next.Tick - recent > Idle)
                {
                    if (!next.Click || next.Tick - lead > hold + _ramp) break;
                }
                recent = next.Tick;
                hold = Math.Max(hold, recent + (next.Click ? _look.HoldMs * 90L : Settle));
                i++;
            }
            var id = origin + first.Tick;
            var custom = preferences?.GetValueOrDefault(id);
            yield return new(begin, Math.Min(hold, _length), Math.Min(hold + _ramp, _length), id,
                custom?.Percent ?? _look.Percent, custom?.X ?? first.X, custom?.Y ?? first.Y,
                custom?.X != null, custom?.Disabled ?? false);
        }
    }

    private static int Floor<T>(T[] array, long time, Func<T, long> stamp)
    {
        int left = 0, right = array.Length;
        while (left < right)
        {
            int mid = left + (right - left) / 2;
            if (stamp(array[mid]) <= time) left = mid + 1; else right = mid;
        }
        return left - 1;
    }

    private PointerSample Raw(long t)
    {
        int n = Floor(_points, t, static p => p.Tick);
        if (n < 0) return default;
        var a = _points[n];
        if (!a.Visible || n == _points.Length - 1 || a.Tick == t) return a;
        var b = _points[n + 1];
        if (!b.Visible) return a;
        long left = b.Tick - a.Tick <= Idle ? a.Tick : b.Tick - 5400;
        if (t <= left) return a;
        double s = (double)(t - left) / (b.Tick - left);
        return new(t, a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s, Shape: a.Shape);
    }

    private IEnumerable<Key> Simulate()
    {
        foreach (var shot in _shots)
        {
            if (shot.Disabled) continue;
            var x = shot.X; var y = shot.Y; double vx = 0, vy = 0, tx = x, ty = y;
            // Equality belongs to the rest area. Avoid rounding a threshold touch into a
            // pan (e.g. normalized 0.725 - 0.55 at 1.6x).
            double rest = Math.Max(.01, .28 / (shot.Percent / 100d)) + 1e-9;
            var start = Math.Min(shot.HoldEnd, shot.Begin + _ramp);
            yield return new(shot.Begin, (float)x, (float)y);
            if (shot.Manual) continue;
            if (start > shot.Begin) yield return new(start, (float)x, (float)y);
            bool held = false;
            for (long now = start; now < shot.HoldEnd;)
            {
                long t = Math.Min(now + Step, shot.HoldEnd);
                var p = Raw(t);
                if (p.Visible)
                {
                    if (Math.Abs(p.X - tx) > rest) tx = p.X;
                    if (Math.Abs(p.Y - ty) > rest) ty = p.Y;
                }
                if (Math.Abs(x - tx) + Math.Abs(y - ty) + Math.Abs(vx) + Math.Abs(vy) < .000001)
                {
                    held = true; now = t;
                    int next = Floor(_points, t, static point => point.Tick) + 1;
                    if (next == _points.Length || _points[next].Tick > shot.HoldEnd + 5400) break;
                    var upcoming = _points[next];
                    bool sleeps = !upcoming.Visible || (Math.Abs(upcoming.X - tx) <= rest && Math.Abs(upcoming.Y - ty) <= rest);
                    long until = sleeps ? upcoming.Tick - Step : upcoming.Tick - Idle;
                    if (until > now + Step) now += (until - now) / Step * Step;
                    continue;
                }
                if (held) { yield return new(now, (float)x, (float)y); held = false; }
                double dt = (t - now) / 90000d;
                vx += (K * (tx - x) - Damping * vx) / Mass * dt;
                vy += (K * (ty - y) - Damping * vy) / Mass * dt;
                x = Math.Clamp(x + vx * dt, 0, 1); y = Math.Clamp(y + vy * dt, 0, 1);
                yield return new(t, (float)x, (float)y);
                now = t;
            }
        }
    }

    private static double Spring(double p)
    {
        if (p <= 0 || p >= 1) return Math.Clamp(p, 0, 1);
        const double z = Damping / (2 * Mass);
        double w = Math.Sqrt(K / Mass - z * z);
        double Response(double t) => 1 - Math.Exp(-z * t) * (Math.Cos(w * t) + z / w * Math.Sin(w * t));
        return Math.Clamp(Response(p * .72) / Response(.72), 0, 1);
    }

    private double Phase(LensShot shot, long time)
    {
        long entering = Math.Min(_ramp, shot.HoldEnd - shot.Begin);
        return time < shot.Begin + entering ? Spring((time - shot.Begin) / (double)entering) :
            time < shot.HoldEnd ? 1 : 1 - Spring((time - shot.HoldEnd) / (double)Math.Max(1, shot.End - shot.HoldEnd));
    }

    public (double X, double Y) FocusAt(LensShot shot, long time)
    {
        if (shot.Disabled || shot.Manual || !_frames.IsValueCreated && time <= shot.Begin) return (shot.X, shot.Y);
        time = Math.Clamp(time, shot.Begin, shot.HoldEnd);
        var path = _frames.Value;
        if (path.Length == 0) return (shot.X, shot.Y);
        int index = Math.Max(0, Floor(path, time, static k => k.Time));
        var a = path[index];
        var b = index + 1 < path.Length && path[index + 1].Time <= shot.HoldEnd ? path[index + 1] : a;
        double r = b.Time == a.Time ? 0 : Math.Clamp((time - a.Time) / (double)(b.Time - a.Time), 0, 1);
        return (a.X + (b.X - a.X) * r, a.Y + (b.Y - a.Y) * r);
    }

    public double ScaleAt(long time)
    {
        time = Math.Clamp(time, 0, _length - 1);
        int n = Floor(_shots, time, static s => s.Begin);
        if (n < 0 || time >= _shots[n].End || _shots[n].Disabled) return 1;
        return 1 + (_shots[n].Percent / 100d - 1) * Phase(_shots[n], time);
    }

    public CameraFrame At(long time)
    {
        time = Math.Clamp(time, 0, _length - 1);
        double scale = 1, left = 0, top = 0;
        int n = Floor(_shots, time, static p => p.Begin);
        if (n >= 0 && time < _shots[n].End && !_shots[n].Disabled)
        {
            var shot = _shots[n];
            double phase = Phase(shot, time);
            scale = 1 + (shot.Percent / 100d - 1) * phase;
            var focus = FocusAt(shot, time);
            double Edge(double focus)
            {
                double dest = focus + (Math.Clamp(focus, .3, .7) - focus) * phase;
                return Math.Clamp(focus - dest / scale, 0, 1 - 1 / scale);
            }
            left = Edge(focus.X); top = Edge(focus.Y);
        }
        var cursor = Raw(time);
        int rawIndex = Floor(_points, time, static p => p.Tick);
        if (rawIndex >= 0 && _points[rawIndex].Hold) rawIndex--;
        var last = rawIndex >= 0 ? _points[rawIndex].Tick : 0;
        double angle = 0;
        if (AnimatedCursor && cursor.Visible)
        {
            var spring = _cursor.Value;
            var tip = spring.At(time);
            cursor = cursor with { X = tip.X, Y = tip.Y };
            angle = spring.Angle(time, last, tip.X, tip.Y, _look.Tilt);
        }
        bool visible = cursor.Visible && _look.Visible && (!_look.HideWhenIdle || time - last <= _look.IdleMs * 90L);
        double cx = (cursor.X - left) * scale, cy = (cursor.Y - top) * scale;
        int recent = Floor(_clicks, time, static p => p.Tick);
        var click = recent >= 0 ? _clicks[recent] : default;
        var duration = _look.Feedback switch { ClickFeedback.Glow => 320, ClickFeedback.Pulse => 380, ClickFeedback.Burst => 220, _ => 360 };
        double ring = recent >= 0 && _look.Rings ? (time - click.Tick) / (duration * 90d) : -1;
        double press = 1;
        if (recent >= 0 && _look.Press)
        {
            double elapsed = (time - click.Tick) / 90000d;
            if (elapsed < .08) press = 1 - .18 * (1 - Math.Pow(1 - elapsed / .08, 2));
            else if (elapsed < .26)
            {
                double q = (elapsed - .08) / .18 - 1;
                press = 1 + .18 * (2.2 * q * q * q + 1.2 * q * q);
            }
        }
        return new(scale, left, top, cx, cy, visible, (click.X - left) * scale, (click.Y - top) * scale, ring is >= 0 and < 1 ? ring : -1, press, angle,
            _look.Shape == CursorShape.Auto ? cursor.Shape : _look.Shape);
    }
}
