using System.Collections.ObjectModel;

namespace BaiCut.Core;

public sealed record ClipText(string Value, int Placement = 2, int Color = 0, int Size = 0);
public sealed record EditClip(Guid Id, Guid SourceId, long Start, long Length, double Volume = 1, ClipText? Caption = null);
public readonly record struct CanvasLook(int Aspect, int Padding, int Background)
{
    public CaptureSize Output(int width, int height, int limit)
    {
        if (limit is not (720 or 1080 or 1440 or 2160)) throw new ArgumentOutOfRangeException(nameof(limit));
        int longer = limit * 16 / 9;
        return Aspect switch
        {
            0 => CaptureSize.FromSource(width, height, limit),
            1 => new(longer, limit),
            2 => new(limit, longer),
            3 => new(limit, limit),
            4 => new(limit * 4 / 3, limit),
            _ => throw new ArgumentOutOfRangeException(nameof(Aspect))
        };
    }

    public FrameRect Frame(CaptureSize output, int width, int height)
    {
        int x = (output.Width * Padding / 100) & ~1;
        int y = (output.Height * Padding / 100) & ~1;
        var area = new CaptureSize(output.Width - x * 2, output.Height - y * 2).Fit(width, height);
        return area with { X = area.X + x, Y = area.Y + y };
    }
}

public sealed class EditSnapshot
{
    public ReadOnlyCollection<EditClip> Clips { get; }
    public TimelineMap Map { get; }
    public CanvasLook Look { get; }
    public long Duration => Map.Duration;
    private readonly long[] _starts;

    internal EditSnapshot(IReadOnlyDictionary<Guid, long> lengths, IEnumerable<EditClip> clips, CanvasLook look)
    {
        var array = clips.ToArray();
        if (look.Aspect is < 0 or > 4 || look.Background is < 0 or > 7 || look.Padding is < 0 or > 30)
            throw new ArgumentOutOfRangeException(nameof(look));
        if (array.Any(c => !double.IsFinite(c.Volume) || c.Volume is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(clips));
        if (array.Any(c => c.Caption is { } t && (t.Value is not { Length: > 0 and <= 120 } ||
            t.Placement is < 0 or > 2 || t.Color is < 0 or > 3 || t.Size is < 0 or > 2)))
            throw new ArgumentException("Invalid caption.", nameof(clips));
        Look = look;
        Map = new TimelineMap(lengths, array.Select(c => new Cut(c.Id, c.SourceId, c.Start, c.Length)));
        Clips = Array.AsReadOnly(array);
        _starts = new long[array.Length];
        for (int i = 1; i < array.Length; i++) _starts[i] = _starts[i - 1] + array[i - 1].Length;
    }

    public int Find(long cursor)
    {
        int i = Array.BinarySearch(_starts, Math.Clamp(cursor, 0, Duration - 1));
        return i >= 0 ? i : ~i - 1;
    }

    public long At(int index) => _starts[index];

    // Different cut boundaries can represent identical video/audio samples. Walk both
    // timelines together so a split, caption change, or its undo keeps the player alive.
    public bool SamePlaybackAs(EditSnapshot other)
    {
        if (Duration != other.Duration) return false;
        long position = 0;
        int i = 0, j = 0;
        while (position < Duration)
        {
            var a = Clips[i];
            var b = other.Clips[j];
            if (a.SourceId != b.SourceId || a.Volume != b.Volume ||
                a.Start - At(i) != b.Start - other.At(j)) return false;
            long endA = At(i) + a.Length, endB = other.At(j) + b.Length;
            position = Math.Min(endA, endB);
            if (endA == position) i++;
            if (endB == position) j++;
        }
        return true;
    }
}

public sealed class EditSession
{
    private const long Minimum = FrameSchedule.TicksPerSecond / 30;
    private readonly Dictionary<Guid, long> _lengths = new();
    private readonly List<(EditSnapshot State, int Index)> _undo = [];
    private readonly List<(EditSnapshot State, int Index)> _redo = [];
    public EditSnapshot Current { get; private set; }
    public int Selected { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public EditClip Selection => Current.Clips[Selected];

    public EditSession(Guid source, long duration) : this(new Dictionary<Guid, long> { [source] = duration },
        [new EditClip(Guid.NewGuid(), source, 0, duration)], default)
    { }

    public EditSession(IReadOnlyDictionary<Guid, long> lengths, IEnumerable<EditClip> clips, CanvasLook look)
    {
        _lengths = new(lengths);
        Current = new(_lengths, clips, look);
    }

    public void Select(int index) => Selected = Math.Clamp(index, 0, Current.Clips.Count - 1);

    private bool Apply(IEnumerable<EditClip> clips, int selected, CanvasLook? look = null)
    {
        var next = new EditSnapshot(_lengths, clips, look ?? Current.Look);
        _undo.Add((Current, Selected));
        if (_undo.Count > 100) _undo.RemoveAt(0);
        _redo.Clear();
        Current = next;
        Select(selected);
        return true;
    }

    public void Append(Guid source, long duration)
    {
        if (duration < 1 || source == Guid.Empty || (_lengths.TryGetValue(source, out long old) && old != duration))
            throw new ArgumentOutOfRangeException(nameof(duration));
        _lengths[source] = duration;
        Apply(Current.Clips.Append(new(Guid.NewGuid(), source, 0, duration)), Current.Clips.Count);
    }

    public bool Split(long pts)
    {
        int index = Current.Find(pts);
        var clips = Current.Clips.ToList();
        var cut = clips[index];
        long t = pts - Current.At(index);
        if (t < Minimum || cut.Length - t < Minimum) return false;
        clips[index] = cut with { Length = t };
        clips.Insert(index + 1, cut with { Id = Guid.NewGuid(), Start = cut.Start + t, Length = cut.Length - t });
        return Apply(clips, index + 1);
    }

    public bool Trim(long left, long right)
    {
        var cut = Selection;
        if (left < 0 || right < 0 || left > cut.Length - Minimum || right > cut.Length - Minimum - left || left + right == 0)
            return false;
        return Replace(cut with { Start = cut.Start + left, Length = cut.Length - left - right });
    }

    public bool Delete()
    {
        if (Current.Clips.Count <= 1) return false;
        var clips = Current.Clips.ToList();
        clips.RemoveAt(Selected);
        return Apply(clips, Selected);
    }

    public bool Duplicate()
    {
        var clips = Current.Clips.ToList();
        clips.Insert(Selected + 1, Selection with { Id = Guid.NewGuid() });
        return Apply(clips, Selected + 1);
    }

    public bool Move(int delta)
    {
        int to = Selected + delta;
        if (to < 0 || to >= Current.Clips.Count || delta == 0) return false;
        var clips = Current.Clips.ToList();
        clips.RemoveAt(Selected);
        clips.Insert(to, Selection);
        return Apply(clips, to);
    }

    private bool Replace(EditClip cut)
    {
        if (cut == Selection) return false;
        var clips = Current.Clips.ToArray();
        clips[Selected] = cut;
        return Apply(clips, Selected);
    }

    public bool SetText(ClipText? text) => Replace(Selection with { Caption = text });
    public bool SetVolume(double volume) => Replace(Selection with { Volume = Math.Clamp(volume, 0, 1) });
    public bool SetCanvas(CanvasLook look) => look != Current.Look && Apply(Current.Clips, Selected, look);

    public bool Undo() => Restore(_undo, _redo);
    public bool Redo() => Restore(_redo, _undo);
    private bool Restore(List<(EditSnapshot, int)> from, List<(EditSnapshot, int)> to)
    {
        if (from.Count == 0) return false;
        to.Add((Current, Selected));
        (Current, Selected) = from[^1];
        from.RemoveAt(from.Count - 1);
        return true;
    }

    public static TimeSpan Time(long ticks) =>
        TimeSpan.FromTicks(checked((long)(((Int128)ticks * TimeSpan.TicksPerSecond + 45_000) / 90_000)));
    public static long Ticks(TimeSpan time) =>
        checked((long)(((Int128)time.Ticks * 90_000 + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond));
}
