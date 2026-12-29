using System.Collections.ObjectModel;

namespace BaiCut.Core;

public enum LayerType { Video, Photo, Audio, Narration, Mic, SystemSound, Motion }
public sealed record LayerClip(Guid Id, LayerType Kind, long Start, long Length,
    long Offset = 0, double Volume = 1, int Scale = 28, int Left = 94, int Top = 92, int Opacity = 100)
{
    public MotionCard? Card { get; init; }
    public Guid? SharedSource { get; init; }
    public Guid MediaId => SharedSource ?? Id;
    public bool AudioOnly => Kind is LayerType.Audio or LayerType.Narration or LayerType.Mic or LayerType.SystemSound;
    internal void Validate()
    {
        if ((Kind == LayerType.Motion) != (Card != null) || Card != null && Volume != 0) throw new InvalidDataException("动效图层类型无效。");
        Card?.Validate();
        if (Id == Guid.Empty || MediaId == Guid.Empty || !Enum.IsDefined(Kind) || Start < 0 || Length <= 0 || Offset < 0 ||
            Start > long.MaxValue - Length || Offset > long.MaxValue - Length ||
            !double.IsFinite(Volume) || Volume is < 0 or > 1 || Scale is < 5 or > 100 ||
            Left is < 0 or > 100 || Top is < 0 or > 100 || Opacity is < 0 or > 100)
            throw new InvalidDataException("图层数据无效。");
    }

    public LayerClip? Intersect(long start, long end)
    {
        long a = Math.Max(start, Start), b = Math.Min(end, Start + Length);
        return b <= a ? null : this with { Start = a - start, Length = b - a, Offset = Offset + (a - Start) };
    }
}

public sealed record ClipText(string Value, int Placement = 2, int Color = 0, int Size = 0);
public sealed record EditClip(Guid Id, Guid SourceId, long Start, long Length, double Volume = 1, ClipText? Caption = null)
{
    public PointerLook? Pointer { get; init; }
}
public readonly record struct CanvasLook(int Aspect, int Padding, int Background, int Radius = 0, int Shadow = 0, bool Chrome = false)
{
    public bool Decorated => Radius != 0 || Shadow != 0 || Chrome;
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
    public ReadOnlyCollection<LayerClip> Layers { get; }
    public CaptionTrack Dialogue { get; }
    public TimelineMap Map { get; }
    public CanvasLook Look { get; }
    public long Duration => Map.Duration;
    private readonly long[] _starts;

    internal EditSnapshot(IReadOnlyDictionary<Guid, long> lengths, IEnumerable<EditClip> clips, CanvasLook look, IEnumerable<LayerClip>? layers = null, CaptionTrack? dialogue = null)
    {
        var array = clips.ToArray();
        foreach (var item in array) item.Pointer?.Validate();
        var tracks = layers?.ToArray() ?? [];
        foreach (var layer in tracks) layer.Validate();
        if (tracks.Select(x => x.Id).Distinct().Count() != tracks.Length || tracks.Length > 2048) throw new InvalidDataException("图层数量或编号无效。");
        Layers = Array.AsReadOnly(tracks);
        if (look.Aspect is < 0 or > 4 || look.Background is < 0 or > 7 || look.Padding is < 0 or > 30 ||
            look.Radius is < 0 or > 12 || look.Shadow is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(look));
        if (array.Any(c => !double.IsFinite(c.Volume) || c.Volume is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(clips));
        if (array.Any(c => c.Caption is { } t && (t.Value is not { Length: > 0 and <= 120 } ||
            t.Placement is < 0 or > 2 || t.Color is < 0 or > 3 || t.Size is < 0 or > 2)))
            throw new ArgumentException("Invalid caption.", nameof(clips));
        Look = look;
        Map = new TimelineMap(lengths, array.Select(c => new Cut(c.Id, c.SourceId, c.Start, c.Length)));
        Dialogue = dialogue ?? CaptionTrack.Empty;
        if (Dialogue.Cues.Count > 0 && Dialogue.Cues[^1].End > Map.Duration) throw new InvalidDataException("字幕超出了时间线。");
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
    public bool SamePlaybackAs(EditSnapshot other) => SameMediaAs(other, true);
    public bool SameAudioAs(EditSnapshot other) => SameMediaAs(other, false);
    private bool SameMediaAs(EditSnapshot other, bool video)
    {
        if (Duration != other.Duration || !Layers.Where(x => x.Card == null).SequenceEqual(other.Layers.Where(x => x.Card == null))) return false;
        long position = 0;
        int i = 0, j = 0;
        while (position < Duration)
        {
            var a = Clips[i];
            var b = other.Clips[j];
            if (a.SourceId != b.SourceId || a.Volume != b.Volume || video && !PointerLook.Same(a.Pointer, b.Pointer) ||
                a.Start - At(i) != b.Start - other.At(j)) return false;
            long endA = At(i) + a.Length, endB = other.At(j) + b.Length;
            position = Math.Min(endA, endB);
            if (endA == position) i++;
            if (endB == position) j++;
        }
        return true;
    }
}

public sealed partial class EditSession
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

    public EditSession(Guid source, long duration, PointerLook? pointer = null) : this(new Dictionary<Guid, long> { [source] = duration },
        [new EditClip(Guid.NewGuid(), source, 0, duration) { Pointer = pointer }], default)
    { }

    public EditSession(IReadOnlyDictionary<Guid, long> lengths, IEnumerable<EditClip> clips, CanvasLook look, IEnumerable<LayerClip>? layers = null, CaptionTrack? dialogue = null)
    {
        _lengths = new(lengths);
        Current = new(_lengths, clips, look, layers, dialogue);
    }

    public void Select(int index) => Selected = Math.Clamp(index, 0, Current.Clips.Count - 1);

    private bool Apply(IEnumerable<EditClip> clips, int selected, CanvasLook? look = null, IEnumerable<LayerClip>? layers = null, CaptionTrack? dialogue = null)
    {
        var next = new EditSnapshot(_lengths, clips, look ?? Current.Look, layers ?? Current.Layers, dialogue ?? Current.Dialogue);
        _undo.Add((Current, Selected));
        if (_undo.Count > 100) _undo.RemoveAt(0);
        _redo.Clear();
        Current = next;
        Select(selected);
        return true;
    }

    public bool SetPointerLook(PointerLook? look) => !PointerLook.Same(Selection.Pointer, look) && Replace(Selection with { Pointer = look });

    public void Append(Guid source, long duration, PointerLook? pointer = null)
    {
        if (duration < 1 || source == Guid.Empty || (_lengths.TryGetValue(source, out long old) && old != duration))
            throw new ArgumentOutOfRangeException(nameof(duration));
        _lengths[source] = duration;
        Apply(Current.Clips.Append(new EditClip(Guid.NewGuid(), source, 0, duration) { Pointer = pointer }), Current.Clips.Count);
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
        long at = Current.At(Selected), end = at + cut.Length;
        var clips = Current.Clips.ToArray();
        clips[Selected] = cut with { Start = cut.Start + left, Length = cut.Length - left - right };
        return Rearrange(clips, Selected, (0, at), (at + left, end - right), (end, Current.Duration));
    }

    public bool Delete()
    {
        if (Current.Clips.Count <= 1) return false;
        var clips = Current.Clips.ToList();
        long at = Current.At(Selected);
        clips.RemoveAt(Selected);
        return Rearrange(clips, Selected, (0, at), (at + Selection.Length, Current.Duration));
    }

    public bool Duplicate()
    {
        var clips = Current.Clips.ToList();
        clips.Insert(Selected + 1, Selection with { Id = Guid.NewGuid() });
        long start = Current.At(Selected), end = start + Selection.Length;
        return Rearrange(clips, Selected + 1, (0, end), (start, end), (end, Current.Duration));
    }

    public bool CopyAfter(EditClip source)
    {
        if (!_lengths.TryGetValue(source.SourceId, out var length) || source.Start < 0 ||
            source.Length < 1 || source.Start > length - source.Length) return false;
        var clips = Current.Clips.ToList();
        clips.Insert(Selected + 1, source with { Id = Guid.NewGuid() });
        long end = Current.At(Selected) + Selection.Length;
        return Rearrange(clips, Selected + 1, (0, end), (-1, source.Length), (end, Current.Duration));
    }

    public bool PasteStyle(EditClip source) => Replace(Selection with
    {
        Volume = source.Volume,
        Caption = source.Caption is { } style && Selection.Caption is { } caption ? style with { Value = caption.Value } : Selection.Caption
    });

    public bool SlideBoundary(int right, long cursor)
    {
        if (right < 1 || right >= Current.Clips.Count || cursor == Current.At(right)) return false;
        var list = Current.Clips.ToArray();
        var a = list[right - 1];
        var b = list[right];
        if (a.SourceId != b.SourceId || a.Start + a.Length != b.Start || a.Volume != b.Volume ||
            cursor - Current.At(right - 1) < Minimum || cursor > Current.At(right) + b.Length - Minimum) return false;
        long delta = cursor - Current.At(right);
        list[right - 1] = a with { Length = a.Length + delta };
        list[right] = b with { Start = b.Start + delta, Length = b.Length - delta };
        return Apply(list, Selected);
    }

    public bool Move(int delta)
    {
        int to = Selected + delta;
        if (to < 0 || to >= Current.Clips.Count || delta == 0) return false;
        var clips = Current.Clips.ToList();
        clips.RemoveAt(Selected);
        clips.Insert(to, Selection);
        long at = Current.At(Selected), end = at + Selection.Length;
        long dest = Current.At(to);
        if (delta < 0)
            return Rearrange(clips, to, (0, dest), (at, end), (dest, at), (end, Current.Duration));
        long last = dest + Current.Clips[to].Length;
        return Rearrange(clips, to, (0, at), (end, last), (at, end), (last, Current.Duration));
    }

    // A cut, trim or move is a list of source spans in the old timeline.
    // Reuse each media handle when a layer is split. Negative starts insert an empty gap.
    private bool Rearrange(IReadOnlyList<EditClip> clips, int selected, params (long Begin, long End)[] spans)
    {
        var track = Current.Dialogue.Slice(spans);
        if (Current.Layers.Count == 0) return Apply(clips, selected, dialogue: track);
        var result = new List<LayerClip>();
        foreach (var layer in Current.Layers)
        {
            long position = 0;
            int initial = result.Count;
            foreach (var (begin, end) in spans)
            {
                if (begin < 0) { position += end; continue; }
                if (layer.Intersect(begin, end) is { } slice)
                {
                    slice = slice with { Start = position + slice.Start };
                    if (result.Count == initial) result.Add(slice);
                    else
                    {
                        var prior = result[^1];
                        if (prior.Start + prior.Length == slice.Start &&
                            (prior.Kind == LayerType.Photo || prior.Offset + prior.Length == slice.Offset))
                            result[^1] = prior with { Length = prior.Length + slice.Length };
                        else result.Add(slice with { Id = Guid.NewGuid(), SharedSource = layer.MediaId });
                    }
                }
                position += end - begin;
            }
        }
        return result.Count <= 2048 && Apply(clips, selected, layers: result, dialogue: track);
    }

    private bool Replace(EditClip cut)
    {
        if (cut == Selection) return false;
        var clips = Current.Clips.ToArray();
        clips[Selected] = cut;
        return Apply(clips, Selected);
    }

    public bool SetStems(Guid mic, Guid system)
    {
        long at = Current.At(Selected);
        if (Current.Layers.Count > 2046 || Current.Layers.Select(x => x.MediaId).Distinct().Count() > 118 ||
            Current.Layers.Any(x => x.Kind is LayerType.Mic or LayerType.SystemSound &&
                x.Start < at + Selection.Length && x.Start + x.Length > at)) return false;
        var clips = Current.Clips.ToArray();
        clips[Selected] = Selection with { Volume = 0 };
        var layers = Current.Layers.ToList();
        layers.Add(new(mic, LayerType.Mic, at, Selection.Length, Selection.Start, Selection.Volume));
        layers.Add(new(system, LayerType.SystemSound, at, Selection.Length, Selection.Start, Selection.Volume));
        return Apply(clips, Selected, layers: layers);
    }

    public bool SetLayer(LayerClip layer)
    {
        var layers = Current.Layers.ToList();
        int i = layers.FindIndex(x => x.Id == layer.Id);
        if (i >= 0 && layers[i] == layer) return false;
        if (i < 0) layers.Add(layer);
        else layers[i] = layer;
        return Apply(Current.Clips, Selected, layers: layers);
    }

    public bool RemoveLayer(Guid id) => Current.Layers.Any(x => x.Id == id) &&
        Apply(Current.Clips, Selected, layers: Current.Layers.Where(x => x.Id != id));

    public bool UseDerived(Guid id, long duration, bool insert = false)
    {
        if (id == Guid.Empty || duration <= 0 || _lengths.ContainsKey(id)) return false;
        _lengths.Add(id, duration);
        var updated = Current.Clips.ToList();
        var clip = new EditClip(Guid.NewGuid(), id, 0, duration, Selection.Volume, insert ? null : Selection.Caption);
        if (insert) updated.Insert(Selected + 1, clip);
        else updated[Selected] = clip;
        long at = Current.At(Selected), end = at + Selection.Length;
        if (insert) return Rearrange(updated, Selected + 1, (0, end), (-1, duration), (end, Current.Duration));
        if (duration == Selection.Length) return Apply(updated, Selected);
        return Rearrange(updated, Selected, (0, at + Math.Min(Selection.Length, duration)),
            (-1, Math.Max(0, duration - Selection.Length)), (end, Current.Duration));
    }

    public bool StyleCaptions(int placement, int color, int size)
    {
        var list = Current.Clips.Select(c => c.Caption is { } text
            ? c with { Caption = text with { Placement = placement, Color = color, Size = size } } : c).ToArray();
        return !Current.Clips.SequenceEqual(list) && Apply(list, Selected);
    }

    public bool SetText(ClipText? text) => Replace(Selection with { Caption = text });
    public bool SetVolume(double volume) => Replace(Selection with { Volume = Math.Clamp(volume, 0, 1) });
    public bool SetCanvas(CanvasLook look) => look != Current.Look && Apply(Current.Clips, Selected, look);

    public EditSnapshot Range(int first, int last)
    {
        if (first < 0 || first > last || last >= Current.Clips.Count) throw new ArgumentOutOfRangeException(nameof(last));
        long begin = Current.At(first), end = Current.At(last) + Current.Clips[last].Length;
        var layers = Current.Layers.Select(x => x.Intersect(begin, end)).OfType<LayerClip>();
        return new EditSnapshot(_lengths, Current.Clips.Skip(first).Take(last - first + 1), Current.Look, layers, Current.Dialogue.Slice((begin, end)));
    }

    public bool ApplySubtitles(IReadOnlyList<Subtitle> cues)
    {
        if (cues.Count == 0 || cues[0].Start >= Current.Duration) return false;
        var output = new List<EditClip>();
        int j = 0;
        for (int i = 0; i < Current.Clips.Count; i++)
        {
            var cut = Current.Clips[i];
            long at = Current.At(i), stop = at + cut.Length;
            while (at < stop)
            {
                while (j < cues.Count && cues[j].End <= at) j++;
                var within = j < cues.Count && cues[j].Start <= at;
                long until = j >= cues.Count ? stop : Math.Min(stop, within ? cues[j].End : cues[j].Start);
                if (until <= at) throw new InvalidDataException("无效字幕位置。");
                output.Add(cut with
                {
                    Id = at == Current.At(i) ? cut.Id : Guid.NewGuid(),
                    Start = cut.Start + at - Current.At(i),
                    Length = until - at,
                    Caption = within ? new ClipText(cues[j].Text) : null
                });
                at = until;
            }
        }
        if (output.Count > 10000) throw new InvalidDataException("字幕过多，请分段导入。");
        return Apply(output, 0);
    }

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
