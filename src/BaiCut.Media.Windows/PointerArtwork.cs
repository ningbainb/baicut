using System.Globalization;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

// Generated ASS vector paths use numeric coordinates only. No project text, shell or absolute paths.
// Keep a moving cursor as one vector event per key span, with no full-frame bitmap allocations.
internal static class PointerArtwork
{
    private const string Arrow = "m 0 0 l 7 30 13 22 20 34 25 31 18 19 29 19";
    private const string Disc = "m 0 20 b 0 9 9 0 20 0 31 0 40 9 40 20 40 31 31 40 20 40 9 40 0 31 0 20";
    private static string Stamp(long cs) => FormattableString.Invariant($"{cs / 360000}:{cs / 6000 % 60:D2}:{cs / 100 % 60:D2}.{cs % 100:D2}");
    private static int Pixel(double value, int scale) => (int)Math.Round(value * (scale - 1));
    internal static async Task Write(string path, int w, int h, EditClip clip, ClipAdjustment job, CancellationToken token)
    {
        if (job.PointerSize is < 50 or > 350 || job.PointerStyle is < 0 or > 2) throw new InvalidDataException("指针参数无效。");
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
        await using var text = new StreamWriter(file, new UTF8Encoding(false), 65536);
        await text.WriteLineAsync($"""
            [Script Info]
            ScriptType: v4.00+
            PlayResX: {w}
            PlayResY: {h}
            ScaledBorderAndShadow: yes
            WrapStyle: 2
            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Vector,Arial,20,&H001C1915,&H00FFFFFF,&H00FFFFFF,&H60000000,0,0,0,0,100,100,0,0,1,2,1,7,0,0,0,1
            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            """);
        int count = 0;
        int size = (int)Math.Round(job.PointerSize * h / 900d);
        if (job.Effect == ClipEffect.Pointer)
        {
            string ink = job.PointerStyle switch
            {
                1 => @"\1c&HFFFFFF&\3c&H272220&",
                2 => @"\1c&HFF8525&\3c&HFFFFFF&",
                _ => @"\1c&H211C17&\3c&HFFFFFF&"
            };
            string style = FormattableString.Invariant($@"{ink}\an7\fscx{size}\fscy{size}\bord{Math.Max(.9, size * .019):0.##}\shad{Math.Max(1, size * .016):0.##}\p1");
            var moves = PointerPath.Build(job.Path ?? [], clip.Start, clip.Length, job.Smooth);
            foreach (var move in moves)
            {
                token.ThrowIfCancellationRequested();
                long begin = (move.Begin + 450) / 900, end = (move.End + 450) / 900;
                if (end <= begin) continue;
                var tag = $@"\move({Pixel(move.X, w)},{Pixel(move.Y, h)},{Pixel(move.ToX, w)},{Pixel(move.ToY, h)})";
                await text.WriteLineAsync($"Dialogue: 2,{Stamp(begin)},{Stamp(end)},Vector,,0,0,0,,{{{tag}{style}}}{Arrow}");
                count++;
            }
        }
        if (job.Effect == ClipEffect.ClickHalo || job.Rings)
            foreach (var point in job.Points ?? [])
            {
                if (point.Tick < clip.Start || point.Tick >= clip.Start + clip.Length || point.X is not (>= 0 and <= 1) || point.Y is not (>= 0 and <= 1)) continue;
                token.ThrowIfCancellationRequested();
                long start = (point.Tick - clip.Start) / 900;
                string tag = $@"\an5\pos({Pixel(point.X, w)},{Pixel(point.Y, h)})\1c&HFF9135&\1a&HA8&\3c&HFFAA58&\shad0\bord2\blur0.65\fscx{size / 2}\fscy{size / 2}\t(0,400,0.65,\fscx{size * 2}\fscy{size * 2})\fad(20,260)\p1";
                await text.WriteLineAsync($"Dialogue: 1,{Stamp(start)},{Stamp(start + 42)},Vector,,0,0,0,,{{{tag}}}{Disc}");
                count++;
            }
        if (count == 0) throw new InvalidDataException("当前片段没有可见的光标或点击。");
    }
}
