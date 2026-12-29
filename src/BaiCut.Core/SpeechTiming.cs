using System.Buffers;
using System.Text;

namespace BaiCut.Core;

// Raw token times are converted once to the editor's presentation clock.
// These are recognition units, not a dictionary-based Chinese word segmentation.
public readonly record struct SpeechWord(long Start, long End, string Text);

public sealed class WordAssembler
{
    private readonly List<SpeechWord> _words = [];
    private readonly ArrayBufferWriter<byte> _tail = new();
    private long _begin;
    private string _prefix = "";
    private bool _invalid;

    public void Add(ReadOnlySpan<byte> bytes, long begin, long end)
    {
        if (_invalid || bytes.IsEmpty || bytes.StartsWith("[_"u8) && bytes.EndsWith("]"u8)) return;
        if (_tail.WrittenCount == 0) _begin = begin;
        if (_tail.WrittenCount + bytes.Length > 2048) { _invalid = true; return; }
        _tail.Write(bytes);
        var span = _tail.WrittenSpan;
        while (!span.IsEmpty)
        {
            var status = Rune.DecodeFromUtf8(span, out _, out int n);
            if (status == OperationStatus.NeedMoreData) return;
            if (status != OperationStatus.Done) { _invalid = true; return; }
            span = span[n..];
        }
        string raw = Encoding.UTF8.GetString(_tail.WrittenSpan);
        _tail.Clear();
        if (string.IsNullOrWhiteSpace(raw)) { _prefix += raw; return; }
        string text = _prefix + raw;
        _prefix = "";
        if (!text.EnumerateRunes().Any(Rune.IsLetterOrDigit))
        {
            if (_words.Count == 0) _prefix += text;
            else _words[^1] = _words[^1] with { Text = _words[^1].Text + text };
            return;
        }
        static bool Alpha(char c) => c <= 0x024F && char.IsLetterOrDigit(c);
        if (_words.Count > 0 && Alpha(text[0]) && Alpha(_words[^1].Text[^1]))
        {
            var prior = _words[^1];
            _words[^1] = prior with { Text = prior.Text + text, End = Math.Max(prior.End, end) };
        }
        else _words.Add(new(_begin, end, text));
    }

    public SpeechWord[] Finish(string original, long begin, long end)
    {
        if (begin >= end || string.IsNullOrWhiteSpace(original)) return [];
        SpeechWord[] Fallback() => [new(begin, end, original.Trim())];
        if (_invalid || _tail.WrittenCount != 0 || _words.Count == 0 || string.Concat(_words.Select(t => t.Text)).Trim() != original.Trim())
            return Fallback();
        var result = new List<SpeechWord>(_words.Count);
        string leading = "";
        for (int i = 0; i < _words.Count; i++)
        {
            var w = _words[i];
            long start = Math.Max(w.Start, result.Count == 0 ? begin : result[^1].End);
            long bound = i + 1 < _words.Count ? Math.Min(end, _words[i + 1].Start) : end;
            long stop = w.End <= start ? bound : Math.Min(bound, w.End);
            if (start >= stop)
            {
                // Some Whisper tokens have an empty or shared timestamp. Combine
                // their text with a measured neighbour instead of dividing by letters.
                if (result.Count == 0) leading += w.Text;
                else result[^1] = result[^1] with { Text = result[^1].Text + w.Text };
                continue;
            }
            result.Add(new(start, stop, leading + w.Text));
            leading = "";
        }
        return result.Count == 0 ? Fallback() : result.ToArray();
    }
}

public static class SpeechTiming
{
    public static CaptionCue Line(IReadOnlyList<SpeechWord> words, int first, int last, string? text = null, string? secondary = null)
    {
        if (first < 0 || last < first || last >= words.Count) throw new InvalidDataException("词编号超出当前识别范围。");
        if (string.IsNullOrWhiteSpace(text))
        {
            var builder = new StringBuilder();
            for (int i = first; i <= last; i++)
            {
                if (builder.Length + words[i].Text.Length > 242) throw new InvalidDataException("这句字幕太长，请分行。");
                builder.Append(words[i].Text);
            }
            text = builder.ToString().Trim();
        }
        return new(Guid.NewGuid(), words[first].Start, words[last].End, text.Trim(), secondary?.Trim() ?? "");
    }

    // Inward-only adjustment. Neither an edit boundary nor missing evidence is a
    // reason to extend a caption across another take. Keep human text and IDs intact.
    public static CaptionTrack Align(CaptionTrack source, SpeechEvidence evidence)
    {
        var regions = evidence.Phrases;
        if (regions.Count == 0 || source.Cues.Count == 0) return source;
        int pos = 0;
        var output = source.Cues.ToArray();
        bool changed = false;
        for (int i = 0; i < output.Length; i++)
        {
            var cue = output[i];
            while (pos < regions.Count && regions[pos].End <= cue.Start) pos++;
            if (pos == regions.Count) break;
            if (regions[pos].Start >= cue.End) continue;
            int tail = pos;
            while (tail + 1 < regions.Count && regions[tail + 1].Start < cue.End) tail++;
            long left = regions[pos].Start, right = regions[tail].End;
            const int guard = 4 * SpeechEvidence.WindowTicks, pad = 2 * SpeechEvidence.WindowTicks;
            long begin = left - cue.Start >= guard ? left - pad : cue.Start;
            long end = cue.End - right >= guard ? right + pad : cue.End;
            if (end - begin < 9000 || (begin == cue.Start && end == cue.End)) continue;
            output[i] = cue with { Start = begin, End = end };
            changed = true;
        }
        return changed ? new(output, source.Style, source.Visible) : source;
    }
}
