using System.Numerics;

namespace BaiCut.Core;

// DogSC ProjectPointerTrack.swift (f57b469), adapted to 90 kHz and clip-relative clocks.
// Precompute one curve per retained seam. Neither the source path nor camera framing is changed.
public sealed partial class FollowTrack
{
    private Seam? _arrival, _departure;

    private sealed record Seam(long Start, long End, Vector2 A, Vector2 B, Vector2 Incoming, Vector2 Outgoing)
    {
        internal Vector2? Evaluate(long tick)
        {
            if (tick < Start || tick >= End) return null;
            float t = (float)(tick - Start) / (End - Start), s = 1 - t;
            return Vector2.Clamp((1 + 2 * t) * s * s * A + (1 + 2 * s) * t * t * B
                + t * s * s * Incoming - t * t * s * Outgoing, Vector2.Zero, Vector2.One);
        }
    }

    private Vector2? Tip(long tick)
    {
        var raw = Raw(tick);
        if (!raw.Visible) return null;
        if (!AnimatedCursor) return new((float)raw.X,(float)raw.Y);
        if(_look.Glide)
        {
            var point=_glide.Value.At(tick,raw);
            return new((float)point.X,(float)point.Y);
        }
        var p = _cursor.Value.At(tick);
        return new((float)p.X,(float)p.Y);
    }

    // Callers pair only neighboring segments from the same source. The two bounded
    // intervals (55% + 45%) never overlap on the middle clip of three short cuts.
    public static (FollowTrack Before, FollowTrack After) Join(FollowTrack before, FollowTrack after, bool last)
    {
        const long epsilon = 9, clickClearance = 3600, frame = 1500;
        long end = before._length;
        if (after._look.Mode==LensMode.Clicks && after._look.TransitionMs<=1 &&
            after._shots.Length>0 && after._shots[0].Begin<=epsilon && !after._shots[0].Disabled)
            return (before,after);
        if (before._origin + end == after._origin || !before._look.Visible || !after._look.Visible ||
            before.Tip(Math.Max(0,end-epsilon)) is not { } previous || after.Tip(0) is not { } next)
            return (before, after);

        double weight = Math.Clamp((Vector2.Distance(previous, next) - .10) / .45, 0, 1);
        long desired = 25200 + (long)Math.Round(14400 * weight);
        long firstClick = after._clicks.Length > 0 ? after._clicks[0].Tick : long.MaxValue;
        long free = before._clicks.Length == 0 ? end : Math.Max(0, end - before._clicks[^1].Tick - clickClearance);
        long post = Math.Min(desired, Math.Min(firstClick, last ? after._length : after._length * 55 / 100));
        long pre = Math.Min(desired - post, Math.Min(free, end * 45 / 100));
        long duration = pre + post;
        long a = Math.Max(0, end - pre - epsilon), b = Math.Max(0, Math.Min(after._length - epsilon, post));
        if (duration <= epsilon || before.Tip(a) is not { } start || after.Tip(b) is not { } finish)
            return (before, after);
        var chord = finish - start;
        float distance = chord.Length();
        Vector2 Tangent(FollowTrack track, long origin, Vector2 tip, long other)
        {
            if (origin == other || track.Tip(other) is not { } refPoint) return Vector2.Zero;
            var tangent = (refPoint - tip) * ((float)duration / (other - origin));
            float length = tangent.Length();
            if (length < .000001f) return Vector2.Zero;
            float align = distance > .0001f ? Vector2.Dot(tangent, chord) / (length * distance) : 0;
            float limit = Math.Clamp(distance * (1.8f + .6f * Math.Clamp(align,-1,1)), .04f, .72f);
            return length > limit ? tangent * (limit / length) : tangent;
        }

        var curve = new Seam(-pre,post,start,finish,Tangent(before,a,start,Math.Max(0,a-frame)),
            post >= firstClick - epsilon ? Vector2.Zero : Tangent(after,b,finish,Math.Max(0,Math.Min(after._length-epsilon,b+frame))));
        if (pre > 0) { before = (FollowTrack)before.MemberwiseClone(); before._departure = curve; }
        if (post > 0) { after = (FollowTrack)after.MemberwiseClone(); after._arrival = curve; }
        return (before,after);
    }
}
