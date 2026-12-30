using System.Text;

namespace BaiCut.Core;

public sealed record PauseRules(int MinimumMs = 720, int RetainMs = 260, bool Edges = true);

// An envelope sample covers 20 ms. The noise estimate can raise the gate on noisy recordings,
// but no timing is inferred from the number of characters in the transcript.
public sealed record SpeechEvidence(long Duration, IReadOnlyList<TimeSpan90> Phrases, float GateDb)
{
    public const int WindowTicks = 1800;
    public static SpeechEvidence Analyze(IReadOnlyList<float> levels, long duration, float? threshold = null, int breathMs = 620)
    {
        if (duration <= 0 || levels.Count == 0) return new(duration, [], -43);
        Span<int> histogram = stackalloc int[101];
        histogram.Clear();
        foreach (var level in levels) histogram[(int)Math.Clamp(Math.Round(level) + 100, 0, 100)]++;
        int floor = -100, accumulated = 0;
        while (floor < 0 && (accumulated += histogram[floor + 100]) < Math.Max(1, levels.Count / 8)) floor++;
        var gate = threshold ?? Math.Clamp(floor + 11, -45, -30);
        var speech = new List<TimeSpan90>();
        int start = -1, end = -1, voiced = 0;
        for (int i = 0; i <= levels.Count; i++)
        {
            if (i < levels.Count && levels[i] >= gate)
            {
                if (start < 0) start = i;
                voiced++;
                end = i + 1;
            }
            if (start < 0 || (i < levels.Count && (i - end + 1) * 20 < breathMs)) continue;
            var t0 = start * (long)WindowTicks;
            var t1 = Math.Min(duration, end * (long)WindowTicks);
            if (voiced >= 4 && t1 > t0) speech.Add(new(t0, t1));
            start = end = -1;
            voiced = 0;
        }
        return new(duration, speech.AsReadOnly(), gate);
    }

    public List<TimeSpan90> Silences(PauseRules settings)
    {
        if (settings.MinimumMs < 100 || settings.RetainMs < 0 || settings.RetainMs >= settings.MinimumMs)
            throw new ArgumentOutOfRangeException(nameof(settings));
        var cuts = new List<TimeSpan90>();
        if (Phrases.Count == 0) return cuts;
        long after = 0;
        long half = settings.RetainMs * 45L;
        foreach (var voice in Phrases)
        {
            if ((after != 0 || settings.Edges) && voice.Start - after >= settings.MinimumMs * 90L)
                cuts.Add(new(after == 0 ? 0 : after + half, voice.Start - half));
            after = voice.End;
        }
        if (settings.Edges && Duration - after >= settings.MinimumMs * 90L)
            cuts.Add(new(after + half, Duration));
        return cuts;
    }

    private static string Normalize(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormKC))
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    private static int Distance(string a, string b)
    {
        Span<int> row = stackalloc int[b.Length + 1];
        for (int j = 0; j < row.Length; j++) row[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int diag = row[0];
            row[0] = i;
            for (int j = 1; j < row.Length; j++)
            {
                int previous = row[j];
                row[j] = Math.Min(Math.Min(row[j - 1], previous) + 1, diag + (a[i - 1] == b[j - 1] ? 0 : 1));
                diag = previous;
            }
        }
        return row[^1];
    }

    public static IReadOnlyList<TimeSpan90> Repetitions(IReadOnlyList<CaptionCue> lines)
    {
        var result = new List<TimeSpan90>();
        for (int i = 1; i < lines.Count; i++)
        {
            var first = lines[i - 1]; var last = lines[i];
            if (last.Start - first.End > 4 * 90000 || first.Length > 20 * 90000) continue;
            var a = Normalize(first.Text);
            var b = Normalize(last.Text);
            if (Math.Min(a.Length, b.Length) < 5 || Math.Abs(a.Length - b.Length) > Math.Max(a.Length, b.Length) * .20) continue;
            // A changed number or negation can change the meaning despite high character similarity.
            if (!a.Where(char.IsDigit).SequenceEqual(b.Where(char.IsDigit)) ||
                !a.Where(c => "不没无非".Contains(c)).SequenceEqual(b.Where(c => "不没无非".Contains(c)))) continue;
            if (a == b || (Math.Min(a.Length, b.Length) >= 9 && Distance(a, b) <= Math.Max(a.Length, b.Length) * .15))
                result.Add(new(first.Start, first.End));
        }
        return result;
    }

    public static IReadOnlyList<TimeSpan90> Fillers(IReadOnlyList<CaptionCue> lines)
    {
        string[] common = ["嗯", "嗯嗯", "呃", "呃呃", "额", "啊", "那个", "uh", "um", "umm", "erm", "hmm"];
        return lines.Where(c => c.Length < 135000 && common.Contains(Normalize(c.Text))).Select(c => new TimeSpan90(c.Start, c.End)).ToArray();
    }
}
