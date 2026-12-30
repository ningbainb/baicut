using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

public sealed record CaptionPose(FrameRect Box, double Opacity);
public static partial class CaptionRenderer
{
    public static (int Steps, long StepTicks) Timing(CaptionCue cue, SubtitleLook style)
    {
        int steps = style.Motion == SubtitleMotion.None ? 0 : style.Motion == SubtitleMotion.Type ? Math.Min(14, cue.Text.Length) : 7;
        steps = Math.Min(steps, Math.Max(0, (int)Math.Min(15, cue.Length / 3600 - 1)));
        return (steps, steps == 0 ? 0 : Math.Min(4400, (cue.Length - 3000) / steps));
    }

    public static CaptionCue Reveal(CaptionCue cue, double progress)
    {
        if (progress >= 1) return cue;
        static string Part(string s, double p)
        {
            if (s.Length == 0) return s;
            var starts = StringInfo.ParseCombiningCharacters(s);
            int n = Math.Max(1, (int)Math.Ceiling(p * starts.Length));
            return n < starts.Length ? s[..starts[n]] : s;
        }
        return cue with { Text = Part(cue.Text, progress), Secondary = Part(cue.Secondary, progress) };
    }

    public static CaptionPose Pose(FrameRect box, SubtitleLook style, double phase)
    {
        var p = Math.Clamp(phase, 0, 1);
        var smooth = 1 - Math.Pow(1 - p, 3);
        if (style.Motion == SubtitleMotion.Fade) return new(box, p);
        if (style.Motion == SubtitleMotion.Rise) return new(box with { Y = box.Y + (int)Math.Round(box.Height * .19 * (1 - smooth)) }, p);
        if (style.Motion != SubtitleMotion.Pop) return new(box, 1);
        double scale = 1 - .21 * (1 - smooth) + .08 * Math.Sin(p * Math.PI);
        int width = Math.Max(2, (int)Math.Round(box.Width * scale));
        int height = Math.Max(2, (int)Math.Round(box.Height * scale));
        return new(new(box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height), Math.Min(1, p * 2));
    }

    public static CaptionFrame DrawDialogue(CaptionCue cue, SubtitleLook style, CaptureSize size)
    {
        const uint flags = 0x0001 | 0x0010 | 0x0800;
        string primary = cue.Text.Trim(), secondary = style.ShowSecondary ? cue.Secondary.Trim() : "";
        if (primary.Length == 0) primary = " ";
        int maxWidth = Math.Max(22, (int)(size.Width * .9));
        int fontSize = Math.Max(7, (int)Math.Round(Math.Min(size.Height, size.Width * 1.4) * style.FontPercent / 100));
        int padding = 0, vertical = 0, spacing = 0, width = 0, height = 0, firstHeight = 0;
        nint dc = CreateCompatibleDC(0), original = 0, dib = 0, prior = 0, font = 0, small = 0;
        if (dc == 0) throw new Win32Exception();
        try
        {
            nint Font(int pixels) => CreateFont(-pixels, 0, 0, 0, style.Bold ? 670 : 440, 0, 0, 0, 1, 0, 0, 4, 0, style.Font);
            Bounds Measure(nint selected, string text)
            {
                var previous = SelectObject(dc, selected);
                if (original == 0) original = previous;
                var box = new Bounds { Right = Math.Max(8, maxWidth - 2 * padding) };
                if (text.Length > 0 && DrawText(dc, text, text.Length, ref box, flags | 0x400) == 0) throw new InvalidDataException("字幕排版失败。");
                return box;
            }
            while (true)
            {
                padding = Math.Max(4, (int)Math.Round(fontSize * .68));
                vertical = Math.Max(3, (int)Math.Round(fontSize * .32));
                spacing = secondary.Length == 0 ? 0 : Math.Max(2, (int)Math.Round(fontSize * .14));
                font = Font(fontSize);
                small = Font(Math.Max(6, (int)Math.Round(fontSize * .80)));
                if (font == 0 || small == 0) throw new Win32Exception();
                var a = Measure(font, primary);
                var b = secondary.Length > 0 ? Measure(small, secondary) : new Bounds();
                firstHeight = a.Bottom;
                width = (Math.Max(a.Right, b.Right) + 2 * padding + 1) & ~1;
                height = (a.Bottom + b.Bottom + spacing + 2 * vertical + 1) & ~1;
                if (width <= maxWidth && height <= size.Height * .65 || fontSize <= 7) break;
                SelectObject(dc, original);
                DeleteObject(font); DeleteObject(small); font = small = 0;
                fontSize = Math.Max(7, (int)(fontSize * .88));
            }
            if (width > size.Width || height > size.Height) throw new InvalidDataException("字幕太长，请拆分语句。");
            var header = new Header { Bytes = (uint)Marshal.SizeOf<Header>(), Width = width, Height = -height, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(dc, header, 0, out var address, 0, 0);
            if (dib == 0 || address == 0) throw new Win32Exception();
            prior = SelectObject(dc, dib);
            byte[] bgra = new byte[checked(width * height * 4)];
            Marshal.Copy(bgra, 0, address, bgra.Length);
            SetTextColor(dc, 0xFFFFFF);
            SetBkMode(dc, 1);
            void Paint(nint face, string text, int y)
            {
                SelectObject(dc, face);
                var box = new Bounds { Left = padding, Right = width - padding, Top = y, Bottom = height };
                DrawText(dc, text, text.Length, ref box, flags);
            }
            Paint(font, primary, vertical);
            if (secondary.Length > 0) Paint(small, secondary, vertical + firstHeight + spacing);
            Marshal.Copy(address, bgra, 0, bgra.Length);
            int radius = Math.Max(3, (int)Math.Round(fontSize * .42));
            int[] color = [(int)(style.Color & 255), (int)((style.Color >> 8) & 255), (int)(style.Color >> 16)];
            int dark = style.BoxOpacity * 255 / 100;
            int splitY = vertical + firstHeight + spacing / 2;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int pos = (y * width + x) * 4;
                    int ink = bgra[pos + 1];
                    // Slight softening on secondary line for DogSC-style hierarchy.
                    int effInk = (secondary.Length > 0 && y >= splitY) ? ink * 230 / 255 : ink;
                    double dx = Math.Max(0, radius - Math.Min(x + .5, width - x - .5)), dy = Math.Max(0, radius - Math.Min(y + .5, height - y - .5));
                    double round = (dx == 0 || dy == 0) ? 1 : Math.Clamp(radius + .5 - Math.Sqrt(dx * dx + dy * dy), 0, 1);
                    int alpha = effInk + (int)((255 - effInk) * round * dark / 255);
                    for (int c = 0; c < 3; c++) bgra[pos + c] = (byte)((color[c] * effInk + 127) / 255);
                    bgra[pos + 3] = (byte)Math.Min(255, alpha);
                }
            int top = Math.Max(0, size.Height - height - size.Height * style.Bottom / 100);
            return new(new((size.Width - width) / 2 & ~1, top & ~1, width, height), bgra);
        }
        finally
        {
            if (prior != 0) SelectObject(dc, prior);
            if (original != 0) SelectObject(dc, original);
            if (dib != 0) DeleteObject(dib);
            if (font != 0) DeleteObject(font);
            if (small != 0) DeleteObject(small);
            DeleteDC(dc);
        }
    }

    public static async Task AttachDialogue(MediaComposition sequence, EditSnapshot state, CaptureSize size,
        List<string> temps, CancellationToken token)
    {
        if (!state.Dialogue.Visible || state.Dialogue.Cues.Count == 0) return;
        var style = state.Dialogue.Style;
        var layer = new MediaOverlayLayer();
        var cache = new Dictionary<(string, string), (StorageFile Image, FrameRect Box)>();
        foreach (var cue in state.Dialogue.Cues)
        {
            var (steps, delta) = Timing(cue, style);
            for (int step = 0; step <= steps; step++)
            {
                token.ThrowIfCancellationRequested();
                double p = (step + 1d) / (steps + 1);
                var text = style.Motion == SubtitleMotion.Type ? Reveal(cue, p) : cue;
                var key = (text.Text, text.Secondary);
                if (!cache.TryGetValue(key, out var cached))
                {
                    var frame = await Task.Run(() => DrawDialogue(text, style, size), token);
                    string path = Path.Combine(Path.GetTempPath(), "BaiCut-" + Guid.NewGuid().ToString("N") + ".png");
                    using (var stream = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite))
                    using (var random = stream.AsRandomAccessStream())
                    {
                        temps.Add(path);
                        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, random);
                        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)frame.Box.Width,
                            (uint)frame.Box.Height, 96, 96, frame.Bgra);
                        await encoder.FlushAsync();
                    }
                    cached = (await StorageFile.GetFileFromPathAsync(path), frame.Box);
                    cache[key] = cached;
                }
                var pose = Pose(cached.Box, style, p);
                var r = pose.Box;
                var start = EditSession.Time(cue.Start + step * delta);
                var end = EditSession.Time(step == steps ? cue.End : cue.Start + (step + 1) * delta);
                var clip = await MediaClip.CreateFromImageFileAsync(cached.Image, end - start);
                layer.Overlays.Add(new MediaOverlay(clip, new Rect(r.X, r.Y, r.Width, r.Height), pose.Opacity) { Delay = start, AudioEnabled = false });
            }
        }
        sequence.OverlayLayers.Add(layer);
    }
}
