using System.Collections.ObjectModel;

namespace BaiCut.Core;

public enum SubtitleMotion { None, Fade, Rise, Pop, Type }
public sealed record SubtitleLook(string Font = "Microsoft YaHei UI", bool Bold = true, uint Color = 0xFFFFFF,
    int FontPercent = 4, int BoxOpacity = 81, int Bottom = 8, bool ShowSecondary = true, SubtitleMotion Motion = SubtitleMotion.None)
{
    internal void Check()
    {
        if (string.IsNullOrWhiteSpace(Font) || Font.Length > 64 || Font.Any(char.IsControl) || Color > 0xffffff ||
            FontPercent is < 2 or > 10 || BoxOpacity is < 0 or > 100 || Bottom is < 0 or > 75 || !Enum.IsDefined(Motion))
            throw new InvalidDataException("无效的字幕样式。");
    }
}

public readonly record struct TimeSpan90(long Start, long End)
{
    public long Length => End - Start;
    public static IReadOnlyList<TimeSpan90> Union(IEnumerable<TimeSpan90> values, long duration)
    {
        var result = new List<TimeSpan90>();
        foreach (var i in values.OrderBy(x => x.Start))
        {
            var item = new TimeSpan90(Math.Max(0, i.Start), Math.Min(duration, i.End));
            if (item.Start >= item.End) continue;
            if (result.Count > 0 && result[^1].End >= item.Start)
                result[^1] = new(result[^1].Start, Math.Max(result[^1].End, item.End));
            else result.Add(item);
        }
        return result;
    }
}

public sealed record CaptionCue(Guid Id, long Start, long End, string Text, string Secondary = "", double? Confidence = null)
{
    public long Length => End - Start;
    public string Lines(bool bilingual) => bilingual && !string.IsNullOrWhiteSpace(Secondary) ? Text + "\n" + Secondary : Text;
    public static CaptionCue FromSrt(Subtitle cue)
    {
        var lines = cue.Text.ReplaceLineEndings("\n").Split('\n', 2);
        return new(Guid.NewGuid(), cue.Start, cue.End, lines[0], lines.Length == 2 ? lines[1] : "");
    }
}

// Captions have their own clock and stable IDs. Typing, restyling or correcting a cue never splits the video.
public sealed class CaptionTrack
{
    public ReadOnlyCollection<CaptionCue> Cues { get; }
    public SubtitleLook Style { get; }
    public bool Visible { get; }
    public static CaptionTrack Empty { get; } = new([]);
    public CaptionTrack(IEnumerable<CaptionCue> cues, SubtitleLook? style = null, bool visible = true)
    {
        Style = style ?? new();
        Style.Check();
        Visible = visible;
        var items = cues.ToArray();
        if (items.Length > 10000) throw new InvalidDataException("一个工程最多支持一万句字幕。");
        long after = 0;
        var ids = new HashSet<Guid>();
        foreach (var c in items)
        {
            if (c == null || c.Start < after || c.Start >= c.End || c.Id == Guid.Empty || !ids.Add(c.Id) ||
                string.IsNullOrWhiteSpace(c.Text) || c.Text.Length > 240 || c.Text.Contains('\0') ||
                c.Secondary == null || c.Secondary.Length > 240 || c.Secondary.Contains('\0') ||
                c.Confidence is { } p && (!double.IsFinite(p) || p is < 0 or > 1))
                throw new InvalidDataException("字幕内容或次序无效，时间范围不可重叠。");
            after = c.End;
        }
        Cues = Array.AsReadOnly(items);
    }

    // Index of the first cue whose end is strictly after the requested time.
    public int Next(long at)
    {
        int a = 0, b = Cues.Count;
        while (a < b)
        {
            int mid = a + (b - a) / 2;
            if (Cues[mid].End <= at) a = mid + 1;
            else b = mid;
        }
        return a;
    }

    public CaptionCue? At(long at)
    {
        var n = Next(at);
        return n < Cues.Count && Cues[n].Start <= at ? Cues[n] : null;
    }

    public CaptionTrack Slice(params (long Begin, long End)[] spans)
    {
        if (Cues.Count == 0) return this;
        long offset = 0;
        var result = new List<CaptionCue>();
        var used = new HashSet<Guid>();
        Guid lastSource = Guid.Empty;
        long lastEnd = -1;
        foreach (var (begin, end) in spans)
        {
            if (begin < 0) { offset += end; continue; }
            if (end <= begin) continue;
            for (int i = Next(begin); i < Cues.Count && Cues[i].Start < end; i++)
            {
                var cue = Cues[i];
                long left = Math.Max(begin, cue.Start), right = Math.Min(end, cue.End);
                long start = offset + (left - begin), stop = offset + (right - begin);
                if (lastSource == cue.Id && left >= lastEnd && result[^1].End == start)
                    result[^1] = result[^1] with { End = stop };
                else result.Add(cue with { Id = used.Add(cue.Id) ? cue.Id : Guid.NewGuid(), Start = start, End = stop });
                lastSource = cue.Id;
                lastEnd = right;
            }
            offset += end - begin;
        }
        return new(result, Style, Visible);
    }

    public CaptionTrack With(CaptionCue current)
    {
        var index = Cues.ToList().FindIndex(x => x.Id == current.Id);
        if (index < 0) return new(Cues.Append(current).OrderBy(x => x.Start), Style, Visible);
        if (Cues[index] == current) return this;
        var items = Cues.ToArray();
        items[index] = current;
        return new(items, Style, Visible);
    }

    public CaptionTrack Remove(Guid id) => new(Cues.Where(x => x.Id != id), Style, Visible);
    public CaptionTrack Styled(SubtitleLook style) => style == Style ? this : new(Cues, style, Visible);
    public CaptionTrack Toggle() => new(Cues, Style, !Visible);
}

public sealed partial class EditSession
{
    public bool SetDialogue(CaptionTrack track) => Current.Dialogue != track && Apply(Current.Clips, Selected, dialogue: track);

    public bool RemoveRanges(IEnumerable<TimeSpan90> cuts)
    {
        var merged = TimeSpan90.Union(cuts, Current.Duration);
        if (merged.Count == 0 || merged.Count > 2048) return false;
        var spans = new List<(long Begin, long End)>();
        long cursor = 0;
        foreach (var cut in merged)
        {
            if (cut.Start - cursor >= 1500) spans.Add((cursor, cut.Start));
            cursor = cut.End;
        }
        if (Current.Duration - cursor >= 1500) spans.Add((cursor, Current.Duration));
        if (spans.Count == 0) return false;
        var clips = new List<EditClip>();
        var seen = new HashSet<Guid>();
        foreach (var (begin, end) in spans)
        {
            for (int i = Current.Find(begin); i < Current.Clips.Count && Current.At(i) < end; i++)
            {
                var cut = Current.Clips[i];
                long at = Current.At(i);
                long a = Math.Max(at, begin), b = Math.Min(at + cut.Length, end);
                clips.Add(cut with { Id = seen.Add(cut.Id) ? cut.Id : Guid.NewGuid(), Start = cut.Start + a - at, Length = b - a });
            }
        }
        return clips.Count is > 0 and <= 10000 && Rearrange(clips, 0, spans.ToArray());
    }

    private EditSession(EditSession source)
    {
        _lengths=new(source._lengths);
        Current=source.Current;
        Selected=source.Selected;
    }

    public EditSession Fork()=>new(this);

    // Commit a checked draft as exactly one history item. Late results must never touch a different edit.
    public bool CommitDraft(EditSnapshot basis, EditSession draft)
    {
        if (!ReferenceEquals(Current, basis)) return false;
        foreach (var pair in draft._lengths)
            if (_lengths.TryGetValue(pair.Key, out long old) && old != pair.Value) return false;
        foreach (var pair in draft._lengths) _lengths.TryAdd(pair.Key, pair.Value);
        var state = draft.Current;
        if (basis.Clips.SequenceEqual(state.Clips) && basis.Layers.SequenceEqual(state.Layers) &&
            basis.Look == state.Look && basis.Dialogue == state.Dialogue && basis.Sounds == state.Sounds && basis.Keys == state.Keys && ReferenceEquals(basis.Markers,state.Markers)) return false;
        return Apply(state.Clips, draft.Selected, state.Look, state.Layers, state.Dialogue, state.Sounds, state.Keys,state.Markers);
    }
}
