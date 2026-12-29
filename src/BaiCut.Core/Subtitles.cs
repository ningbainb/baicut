using System.Text;
using System.Text.RegularExpressions;

namespace BaiCut.Core;

public readonly record struct Subtitle(long Start, long End, string Text);

public static partial class Subtitles
{
    [GeneratedRegex(@"^(\d{1,3}):([0-5]\d):([0-5]\d)[,.](\d{3})$")]
    private static partial Regex Timestamp();

    private static long ReadTime(string s)
    {
        var match = Timestamp().Match(s.Trim());
        if (!match.Success) throw new InvalidDataException("字幕时间格式不正确。");
        int Part(int n) => int.Parse(match.Groups[n].Value);
        return (((Part(1) * 60L + Part(2)) * 60 + Part(3)) * 1000 + Part(4)) * 90;
    }

    public static IReadOnlyList<Subtitle> Parse(string input)
    {
        var lines = input.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        var list = new List<Subtitle>();
        for (int i = 0; i < lines.Length;)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) { i++; continue; }
            if (int.TryParse(lines[i].Trim(), out _)) i++;
            if (i >= lines.Length) throw new InvalidDataException("字幕缺少时间行。");
            var times = lines[i++].Split("-->", StringSplitOptions.TrimEntries);
            if (times.Length != 2) throw new InvalidDataException($"第 {i} 行不是 SRT 时间行。");
            long start = ReadTime(times[0]);
            long end = ReadTime(times[1].Split(' ')[0]);
            int from = i;
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i])) i++;
            string text = string.Join("\n", lines, from, i - from).Trim();
            if (start >= end || (list.Count > 0 && start < list[^1].End) || text.Length is 0 or > 481 || text.Contains('\0'))
                throw new InvalidDataException($"第 {list.Count + 1} 条字幕重叠、时间无效、为空或超过字幕长度限制。");
            list.Add(new(start, end, text));
            if (list.Count > 10000) throw new InvalidDataException("单次导入最多 10000 条字幕。");
        }
        if (list.Count == 0) throw new InvalidDataException("字幕文件没有有效内容。");
        return list;
    }

    public static string Encode(EditSnapshot edit)
    {
        var cues = edit.Dialogue.Cues.Select(c => new Subtitle(c.Start, c.End, c.Lines(edit.Dialogue.Style.ShowSecondary))).ToList();
        if (cues.Count == 0)
            for (int i = 0; i < edit.Clips.Count; i++)
            {
                var clip = edit.Clips[i];
                if (clip.Caption is not { } t) continue;
                var start = edit.At(i);
                var end = start + clip.Length;
                if (cues.Count > 0 && cues[^1].End == start && cues[^1].Text == t.Value)
                    cues[^1] = cues[^1] with { End = end };
                else cues.Add(new(start, end, t.Value));
            }
        static string Time(long t)
        {
            long ms = (t + 45) / 90;
            return $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00},{ms % 1000:000}";
        }
        var output = new StringBuilder();
        foreach (var pair in cues.Index())
        {
            output.AppendLine((pair.Index + 1).ToString());
            output.AppendLine($"{Time(pair.Item.Start)} --> {Time(pair.Item.End)}");
            output.AppendLine(pair.Item.Text).AppendLine();
        }
        return output.ToString();
    }
}
