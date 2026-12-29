namespace BaiCut.Core;

// DogSC PointerTrack (MIT, f57b469), evaluated off the media callback. Two opposed
// spring passes cancel the phase lag. Invisible intervals terminate a trajectory.
internal sealed class CursorSpring
{
    private const long Tick = 375, Tail = 58500, Support = 16200;
    private const double Mass = 2.8, Stiffness = 450 * 4, Damping = 66 * 2, Jitter = .00035;
    private readonly record struct Sample(long At, float X, float Y);
    private readonly record struct Anchor(long At, long Left, long Right, double X, double Y);
    private readonly Sample[] _path;
    private readonly Anchor[] _anchors;

    internal CursorSpring(PointerSample[] source)
    {
        var samples = new List<Sample>();
        var anchors = new List<Anchor>();
        for (int i = 0; i < source.Length;)
        {
            if (!source[i].Visible) { i++; continue; }
            int last = i;
            while (last + 1 < source.Length && source[last + 1].Visible && source[last + 1].Tick - source[last].Tick <= 2 * Tail) last++;
            int first = samples.Count;
            long finish = Math.Min(source[last].Tick + Tail, last + 1 < source.Length ? source[last + 1].Tick - 1 : long.MaxValue);
            Integrate(source, i, last, finish, samples);
            Correct(source, i, last, first, samples, anchors);
            if (last + 1 < source.Length && source[last + 1].Tick > finish + 1) samples.Add(samples[^1] with { At = source[last + 1].Tick - 1 });
            i = last + 1;
        }
        _path = samples.ToArray(); _anchors = anchors.ToArray();
    }

    private static void Integrate(PointerSample[] input, int first, int last, long end, List<Sample> list)
    {
        var current = input[first];
        int start = list.Count;
        double x = current.X, y = current.Y, tx = x, ty = y, vx = 0, vy = 0;
        long at = current.Tick;
        list.Add(new(at, (float)x, (float)y));
        if (first == last)
        {
            if (end > at) list.Add(new(end, (float)x, (float)y));
            return;
        }
        int j = first;
        for (; at < end;)
        {
            long t = Math.Min(end, at + Tick);
            while (j < last && input[j + 1].Tick <= t) j++;
            var a = input[j];
            double gx = a.X, gy = a.Y;
            if (j < last)
            {
                var b = input[j + 1];
                long d = b.Tick - a.Tick;
                double dx = b.X - a.X, dy = b.Y - a.Y;
                if (d <= 10800 || d <= 45000 && dx * dx + dy * dy <= .03 * .03)
                {
                    double p = (double)(t - a.Tick) / d;
                    gx += dx * p; gy += dy * p;
                }
            }
            if ((gx - tx) * (gx - tx) + (gy - ty) * (gy - ty) >= Jitter * Jitter) { tx = gx; ty = gy; }
            double dt = (t - at) / 90000d;
            Step(ref x, ref vx, tx, dt); Step(ref y, ref vy, ty, dt);
            list.Add(new(t, (float)x, (float)y)); at = t;
        }
        vx = vy = 0;
        for (int i = list.Count - 2; i >= start; i--)
        {
            var target = list[i];
            double dt = (list[i + 1].At - target.At) / 90000d;
            Step(ref x, ref vx, target.X, dt); Step(ref y, ref vy, target.Y, dt);
            list[i] = new(target.At, (float)x, (float)y);
        }
        // Keep the original samples during motion, and only store an
        // endpoint for stationary holds. Playback seeks need no filter state.
        int write = start + 1, lastIndex = list.Count - 1;
        for (int i = start + 1; i < lastIndex; i++)
        {
            var previous = list[write - 1]; var a = list[i]; var next = list[i + 1];
            if (a.X == previous.X && a.Y == previous.Y && next.X == a.X && next.Y == a.Y) continue;
            list[write++] = a;
        }
        list[write++] = list[lastIndex];
        if (write < list.Count) list.RemoveRange(write, list.Count - write);
    }
    private static void Step(ref double x, ref double v, double target, double dt)
    {
        v += (Stiffness * (target - x) - Damping * v) / Mass * dt;
        x = Math.Clamp(x + v * dt, 0, 1);
    }

    private static void Correct(PointerSample[] events, int first, int last, int start, List<Sample> keys, List<Anchor> corrections)
    {
        int previous = -1, slot = start;
        for (int i = first; i <= last; i++)
        {
            if (!events[i].Click) continue;
            var click = events[i]; var t = click.Tick;
            int next = i + 1;
            while (next <= last && !events[next].Click) next++;
            long left = Math.Max(events[first].Tick, Math.Max(t - Support, previous >= first ? (events[previous].Tick + t) / 2 : 0));
            long right = Math.Min(keys[^1].At, Math.Min(t + Support, next <= last ? (t + events[next].Tick) / 2 : long.MaxValue));
            while (slot + 1 < keys.Count && keys[slot + 1].At <= t) slot++;
            var (x, y) = Interpolate(keys[slot], keys[Math.Min(slot + 1, keys.Count - 1)], t);
            corrections.Add(new(t, left, right, click.X - x, click.Y - y));
            previous = i;
        }
    }

    private static (double X, double Y) Interpolate(Sample a, Sample b, long time)
    {
        if (a.At == b.At) return (a.X, a.Y);
        double f = Math.Clamp((double)(time - a.At) / (b.At - a.At), 0, 1);
        return (a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
    }

    public (double X, double Y) At(long time)
    {
        if (_path.Length == 0) return default;
        int lo = 0, hi = _path.Length;
        while (lo < hi) { int mid = (lo + hi) / 2; if (_path[mid].At <= time) lo = mid + 1; else hi = mid; }
        var (x, y) = Interpolate(_path[Math.Max(0, lo - 1)], _path[Math.Min(_path.Length - 1, lo)], time);
        int l = 0, r = _anchors.Length;
        while (l < r) { int mid = (l + r) / 2; if (_anchors[mid].Right < time) l = mid + 1; else r = mid; }
        if (l < _anchors.Length && time >= _anchors[l].Left)
        {
            var a = _anchors[l];
            double f = time == a.At ? 1 : time < a.At ? (double)(time - a.Left) / (a.At - a.Left) : (double)(a.Right - time) / (a.Right - a.At);
            double w = f * f * f * (10 + f * (-15 + 6 * f));
            x = Math.Clamp(x + w * a.X, 0, 1); y = Math.Clamp(y + w * a.Y, 0, 1);
        }
        return (x, y);
    }

    public double Angle(long time, long lastMove, double x, double y, int strength)
    {
        if (time - lastMove >= Support || strength == 0) return 0;
        var one = At(time - 7200); var two = At(time - 14400);
        double vx = ((x - one.X) * .62 + (one.X - two.X) * .38) / .08;
        double vy = ((y - one.Y) * .62 + (one.Y - two.Y) * .38) / .08;
        double speed = Math.Sqrt(vx * vx + vy * vy);
        if (speed <= .075) return 0;
        double d = Math.Sqrt((x - two.X) * (x - two.X) + (y - two.Y) * (y - two.Y));
        static double Smooth(double value) { double t = Math.Clamp(value, 0, 1); return t * t * (3 - 2 * t); }
        double torque = (vx - vy) / speed / Math.Sqrt(2);
        return -9 * Math.PI / 180 * Smooth((d - .018) / .095) * (.66 + .22 * (strength - 2)) * Smooth((speed - .075) / .36) * torque *
            Math.Clamp(1 - (time - lastMove) / (double)Support, 0, 1);
    }
}
