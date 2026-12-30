using System.Text.Json;

namespace BaiCut.Core;

public enum EvidenceKind { None, Intro, Outro, Pause, Retake, Filler }
public enum EditIntent { Cut, Remove, ChangeText, AddText, Scene, Volume, Title, SubtitleStyle, Zoom }
public sealed record EditInstruction(EditIntent Action, string Label, long Start = 0, long End = 0, int Id = 0,
    string Text = "", string Secondary = "", double Value = 0, double X = .5, double Y = .5, EvidenceKind Kind = EvidenceKind.None);

/// <summary>Untrusted assistant output describes edits in the original clock only. No filenames or shell commands.</summary>
public sealed class EditProposal
{
    public EditSnapshot Basis { get; }
    public string Message { get; }
    public IReadOnlyList<EditInstruction> Changes { get; }
    public EditProposal(EditSnapshot basis, string message, IEnumerable<EditInstruction> changes)
    {
        Basis = basis;
        Message = message;
        Changes = Array.AsReadOnly(changes.ToArray());
    }
    public static CanvasLook[] Scenes => [default, new(1, 9, 1, 3, 58, true), new(1, 8, 2, 4, 55), new(2, 6, 4, 4, 68), new(3, 8, 6, 3, 46)];
    private static InvalidDataException Bad() => new("助手返回了无效的剪辑参数，当前工程未更改。");
    private static string Show(long value) => TimeSpan.FromSeconds(value / 90000d).ToString(value >= 324000000 ? @"hh\:mm\:ss\.ff" : @"mm\:ss\.ff");
    public static EditInstruction Cut(TimeSpan90 t, string name, EvidenceKind kind = EvidenceKind.None) =>
        new(EditIntent.Cut, $"{name}   {Show(t.Start)} – {Show(t.End)}", t.Start, t.End, Kind: kind);

    public static EditProposal Parse(string json, EditSnapshot basis)
    {
        if (json.Length is < 2 or > 500000) throw Bad();
        try
        {
            int start = json.IndexOf('{'), end = json.LastIndexOf('}');
            if (start < 0 || end <= start) throw Bad();
            using var doc = JsonDocument.Parse(json[start..(end + 1)], new JsonDocumentOptions { MaxDepth = 7 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("edits", out var list) ||
                list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 512) throw Bad();
            string summary = root.TryGetProperty("message", out var msg) ? msg.GetString() ?? "" : "";
            if (summary.Length > 1600) throw Bad();
            var steps = new List<EditInstruction>();
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw Bad();
                foreach (var field in item.EnumerateObject())
                    if (field.Name is not ("op" or "n" or "from" or "to" or "value" or "text" or "second" or "x" or "y")) throw Bad();
                string Get(string key, string fallback = "") => item.TryGetProperty(key, out var field) ? field.GetString()?.Trim() ?? "" : fallback;
                double Num(string key, double min, double max, double? defaultValue = null)
                {
                    double value = item.TryGetProperty(key, out var field) ? field.GetDouble() : defaultValue ?? throw Bad();
                    return !double.IsFinite(value) || value < min || value > max ? throw Bad() : value;
                }
                int Id(int max) => item.TryGetProperty("n", out var field) && field.TryGetInt32(out int n) && n > 0 && n <= max ? n : throw Bad();
                (long From, long To) Range()
                {
                    long a = (long)Math.Round(Num("from", 0, basis.Duration / 90000d + .001) * 90000);
                    long b = Math.Min(basis.Duration, (long)Math.Round(Num("to", 0, basis.Duration / 90000d + .001) * 90000));
                    if (b - a < 1500) throw Bad();
                    return (a, b);
                }
                string text = Get("text"), second = Get("second");
                if (text.Length > 240 || second.Length > 240 || text.Contains('\0') || second.Contains('\0')) throw Bad();
                switch (Get("op"))
                {
                    case "cut":
                        var span = Range();
                        steps.Add(Cut(new(span.From, span.To), "剪掉"));
                        break;
                    case "remove":
                    case "caption":
                        {
                            int n = Id(basis.Dialogue.Cues.Count);
                            var cue = basis.Dialogue.Cues[n - 1];
                            if (Get("op") == "remove")
                                steps.Add(new(EditIntent.Remove, $"删去第 {n} 句画面   {cue.Text}", cue.Start, cue.End, n));
                            else
                            {
                                if (text.Length == 0 && second.Length == 0) throw Bad();
                                steps.Add(new(EditIntent.ChangeText, $"第 {n} 句   {(text.Length > 0 ? text : cue.Text)}" + (second.Length == 0 ? "" : "  /  " + second),
                                    cue.Start, cue.End, n, text.Length == 0 ? cue.Text : text, Get("second", cue.Secondary)));
                            }
                            break;
                        }
                    case "add":
                    case "title":
                        {
                            if (text.Length == 0 || text.Length > 120) throw Bad();
                            var (from, to) = Range();
                            bool title = Get("op") == "title";
                            steps.Add(new(title ? EditIntent.Title : EditIntent.AddText, (title ? "标题   " : "字幕   ") + text, from, to, Text: text, Secondary: second));
                            break;
                        }
                    case "scene":
                        {
                            int n = Id(Scenes.Length);
                            steps.Add(new(EditIntent.Scene, "切换场景   " + new[] { "原始", "海风教程", "暮色作品", "松石竖屏", "薄雾方形" }[n - 1], Id: n));
                            break;
                        }
                    case "volume":
                        {
                            int n = Id(basis.Clips.Count); double v = Num("value", 0, 100);
                            steps.Add(new(EditIntent.Volume, $"第 {n} 段音量   {v:F0}%", basis.At(n - 1), Id: n, Value: v));
                            break;
                        }
                    case "style":
                        {
                            double v = Num("value", 2, 10);
                            steps.Add(new(EditIntent.SubtitleStyle, $"字幕字号   {v:F0}%", Value: v));
                            break;
                        }
                    case "zoom":
                        {
                            int n = Id(basis.Clips.Count); double v = Num("value", 105, 400);
                            if (steps.Count(x => x.Action == EditIntent.Zoom) >= 6 || steps.Any(x => x.Action == EditIntent.Zoom && x.Id == n)) throw Bad();
                            steps.Add(new(EditIntent.Zoom, $"第 {n} 段平滑放大   {v:F0}%", basis.At(n - 1), Id: n, Value: v,
                                X: Num("x", 0, 1, .5), Y: Num("y", 0, 1, .5)));
                            break;
                        }
                    default: throw Bad();
                }
            }
            return new(basis, summary, steps.Distinct());
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or OverflowException)
        { throw Bad(); }
    }

    // Silence candidates preserve a breath on either side. When the neighbouring
    // take is also removed that breath belongs to a deleted sentence, not an extra clip.
    public static IReadOnlyList<TimeSpan90> Ranges(IEnumerable<EditInstruction> changes, EditSnapshot basis)
    {
        var inputs = changes.Where(x => x.Action is EditIntent.Cut or EditIntent.Remove).OrderBy(x => x.Start).ToArray();
        var ranges = new List<TimeSpan90>();
        EditInstruction? prior = null;
        foreach (var item in inputs)
        {
            bool Gap(EditInstruction x) => x.Kind is EvidenceKind.Pause or EvidenceKind.Intro or EvidenceKind.Outro;
            bool Speech(EditInstruction x) => x.Kind is EvidenceKind.Filler or EvidenceKind.Retake;
            if (prior != null && item.Start > prior.End && item.Start - prior.End <= 11700 &&
                (Gap(prior) && Speech(item) || Speech(prior) && Gap(item)) &&
                basis.Dialogue.At(prior.End) == null && basis.Dialogue.At(item.Start - 1) == null)
                ranges.Add(new(prior.End, item.Start));
            ranges.Add(new(item.Start, item.End)); prior = item;
        }
        return TimeSpan90.Union(ranges, basis.Duration);
    }

    public EditSession Build(EditSession source, IReadOnlyList<EditInstruction>? selected = null, Action<EditSession, EditInstruction>? render = null, CaptionTrack? recognized = null)
    {
        if (!ReferenceEquals(source.Current, Basis)) throw new InvalidOperationException("工程已经变化，请重新生成建议。");
        var draft = source.Fork();
        var edits = selected ?? Changes;
        var cues = (recognized ?? Basis.Dialogue).Cues.ToList();
        var look = Basis.Dialogue.Style;
        foreach (var step in edits)
        {
            switch (step.Action)
            {
                case EditIntent.Volume: draft.Select(step.Id - 1); draft.SetVolume(step.Value / 100); break;
                case EditIntent.Scene: draft.SetCanvas(Scenes[step.Id - 1]); break;
                case EditIntent.SubtitleStyle: look = look with { FontPercent = (int)Math.Round(step.Value) }; break;
                case EditIntent.ChangeText:
                    cues[step.Id - 1] = cues[step.Id - 1] with { Text = step.Text, Secondary = step.Secondary }; break;
                case EditIntent.AddText:
                    cues.Add(new(Guid.NewGuid(), step.Start, step.End, step.Text, step.Secondary)); break;
                case EditIntent.Zoom:
                    if (render == null) throw new InvalidOperationException("需要生成镜头预览。");
                    draft.Select(step.Id - 1);
                    render(draft, step);
                    break;
            }
        }
        if (!cues.SequenceEqual(Basis.Dialogue.Cues) || look != Basis.Dialogue.Style)
            draft.SetDialogue(new(cues.OrderBy(x => x.Start), look, Basis.Dialogue.Visible));
        foreach (var step in edits.Where(x => x.Action == EditIntent.Title))
            draft.TitleRange(step.Start, step.End, step.Text);
        var cuts = Ranges(edits, draft.Current);
        if (cuts.Count > 0 && !draft.RemoveRanges(cuts)) throw new InvalidOperationException("剪辑后将没有可播放的内容，或切点过多。请减少删除范围。");
        draft.Select(draft.Current.Find(Math.Min(source.Current.At(source.Selected), draft.Current.Duration - 1)));
        return draft;
    }
}

public sealed partial class EditSession
{
    public bool TitleRange(long from, long to, string text,TitleFace face=TitleFace.Label)
    {
        if (from < 0 || to > Current.Duration || from >= to || string.IsNullOrWhiteSpace(text) || text.Length > 120) return false;
        var next = new List<EditClip>();
        for (int i = 0; i < Current.Clips.Count; i++)
        {
            var item = Current.Clips[i]; long start = Current.At(i), end = start + item.Length;
            if (start >= to || end <= from) { next.Add(item); continue; }
            long a = Math.Max(from, start), b = Math.Min(end, to);
            if (a > start) next.Add(item with { Length = a - start });
            next.Add(item with { Id = a == start ? item.Id : Guid.NewGuid(), Start = item.Start + (a - start), Length = b - a, Caption = new(text, face==TitleFace.Label ? 0:1, 0, 1,face) });
            if (b < end) next.Add(item with { Id = Guid.NewGuid(), Start = item.Start + (b - start), Length = end - b });
        }
        return Apply(next, Current.Find(from));
    }
}
