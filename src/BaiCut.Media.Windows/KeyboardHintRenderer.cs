using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;

namespace BaiCut.Media.Windows;

/// <summary>
/// Renders DogSC-style translucent dark rounded keyboard shortcut pills via Win32 GDI.
/// Bottom-right anchored, automatically shifting upward when a bottom subtitle is active.
/// </summary>
public static class KeyboardHintRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RectI { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Bytes;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int DensityX, DensityY;
        public uint Used, Important;
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapHeader header, uint usage, out nint data, nint section, uint offset);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateFont(int height, int width, int angle, int orientation, int weight, uint italic,
        uint underline, uint strike, uint charset, uint precision, uint clip, uint quality, uint family, string face);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawText(nint dc, string text, int length, ref RectI box, uint flags);

    public static async Task Attach(MediaComposition sequence, EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files,
        CaptureSize size, List<string> tempAssets, CancellationToken token)
    {
        var look = edit.Keys;
        if (!look.Enabled || look.Opacity <= 0) return;
        var events = KeyboardHintTrack.BuildTimelineEvents(edit, id => files.TryGetValue(id, out var a) ? a.Keys : null);
        var windows = KeyboardHintTrack.BuildWindows(events, edit.Duration);
        if (windows.Count == 0) return;

        var layer = new MediaOverlayLayer();
        string folder = Path.Combine(AppStorage.Home, "CanvasCache");
        Directory.CreateDirectory(folder);
        var cache = new Dictionary<KeyboardActivity, string>();
        foreach (var win in windows)
        {
            token.ThrowIfCancellationRequested();
            if (!cache.TryGetValue(win.Activity, out var path))
            {
                var (mods, key) = KeyboardHintTrack.Labels(win.Activity);
                var frame = DrawPill(mods, key, look, size);
                path = Path.Combine(folder, $".key-{Guid.NewGuid():N}.png");
                tempAssets.Add(path);
                using (var fs = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite))
                using (var ras = fs.AsRandomAccessStream())
                {
                    var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
                    enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)frame.Box.Width, (uint)frame.Box.Height, 96, 96, frame.Bgra);
                    await enc.FlushAsync();
                }
                cache[win.Activity] = path;
            }
            var (m2, k2) = KeyboardHintTrack.Labels(win.Activity);
            int pillH = Math.Max(14, (int)Math.Round(Math.Min(size.Height * 0.074, size.Width * 0.094) * Math.Clamp(look.Scale, 50, 160) / 100d));
            bool hasSubtitle = edit.Dialogue.Visible && edit.Dialogue.Cues.Any(c => c.Start < win.End && c.End > win.Start);
            var img = await MediaClip.CreateFromImageFileAsync(await StorageFile.GetFileFromPathAsync(path), EditSession.Time(win.End - win.Start));
            var dims = MeasurePill(m2, k2, pillH);
            int x = (int)Math.Max(8, size.Width - size.Width * 0.04 - dims.Width);
            int y = (int)Math.Max(8, size.Height - size.Height * (hasSubtitle ? 0.19 : 0.05) - pillH);
            layer.Overlays.Add(new MediaOverlay(img, new Rect(x, y, dims.Width, pillH), look.Opacity / 100d)
            {
                Delay = EditSession.Time(win.Start),
                AudioEnabled = false
            });
        }
        sequence.OverlayLayers.Add(layer);
    }

    private static (int Width, int Height) MeasurePill(string mods, string key, int h)
    {
        int est = (int)Math.Ceiling(Math.Max(h * 1.6, (mods.Length + key.Length + 1) * h * 0.36 + h * 1.15));
        return ((est + 1) & ~1, (h + 1) & ~1);
    }

    private static CaptionFrame DrawPill(string mods, string key, KeyboardHintLook look, CaptureSize size)
    {
        int h = Math.Max(16, (int)Math.Round(Math.Min(size.Height * 0.074, size.Width * 0.094) * Math.Clamp(look.Scale, 50, 160) / 100d));
        h = (h + 1) & ~1;
        int fontPx = Math.Max(9, (int)Math.Round(h * 0.48));
        var (w, _) = MeasurePill(mods, key, h);
        var bgra = new byte[checked(w * h * 4)];
        double radius = h * 0.5;
        double stroke = Math.Max(1.0, h / 38d);
        byte fillAlpha = (byte)Math.Clamp(Math.Round(look.BackgroundOpacity / 100d * 255), 0, 255);
        byte strokeAlpha = (byte)Math.Clamp(Math.Round(122 * Math.Min(1.0, look.BackgroundOpacity / 81d)), 0, 255);

        for (int y = 0; y < h; y++)
        {
            double dy = Math.Abs(y + 0.5 - h * 0.5) - (h * 0.5 - radius);
            for (int x = 0; x < w; x++)
            {
                double dx = Math.Abs(x + 0.5 - w * 0.5) - (w * 0.5 - radius);
                double d = Math.Min(Math.Max(dx, dy), 0) + Math.Sqrt(Math.Max(0, dx) * Math.Max(0, dx) + Math.Max(0, dy) * Math.Max(0, dy)) - radius;
                if (d > 0.5) continue;
                double mask = Math.Clamp(0.5 - d, 0, 1);
                bool onBorder = d > -stroke - 0.5;
                int pos = (y * w + x) * 4;
                if (onBorder)
                {
                    double edge = Math.Clamp(d + stroke + 0.5, 0, 1);
                    double r = 20 * (1 - edge) + 255 * edge;
                    double g = 25 * (1 - edge) + 255 * edge;
                    double b = 34 * (1 - edge) + 255 * edge;
                    bgra[pos] = (byte)Math.Clamp(Math.Round(b), 0, 255);
                    bgra[pos + 1] = (byte)Math.Clamp(Math.Round(g), 0, 255);
                    bgra[pos + 2] = (byte)Math.Clamp(Math.Round(r), 0, 255);
                    bgra[pos + 3] = (byte)Math.Round(mask * (fillAlpha * (1 - edge) + strokeAlpha * edge));
                }
                else
                {
                    bgra[pos] = 34; bgra[pos + 1] = 25; bgra[pos + 2] = 20;
                    bgra[pos + 3] = (byte)Math.Round(mask * fillAlpha);
                }
            }
        }

        // Draw crisp white "Ctrl | C" label using GDI
        nint dc = CreateCompatibleDC(0), dib = 0, oldDib = 0, font = 0, oldFont = 0;
        if (dc != 0)
        {
            try
            {
                var header = new BitmapHeader { Bytes = (uint)Marshal.SizeOf<BitmapHeader>(), Width = w, Height = -h, Planes = 1, Bits = 32 };
                dib = CreateDIBSection(dc, header, 0, out var bits, 0, 0);
                if (dib != 0 && bits != 0)
                {
                    oldDib = SelectObject(dc, dib);
                    font = CreateFont(-fontPx, 0, 0, 0, 620, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
                    if (font != 0)
                    {
                        oldFont = SelectObject(dc, font);
                        var maskBuf = new byte[bgra.Length];
                        Marshal.Copy(maskBuf, 0, bits, maskBuf.Length);
                        SetTextColor(dc, 0x00FFFFFF);
                        SetBkMode(dc, 1);
                        string label = string.IsNullOrEmpty(key) ? mods : $"{mods}  |  {key}";
                        var rect = new RectI { Left = 4, Top = 0, Right = w - 4, Bottom = h };
                        DrawText(dc, label, label.Length, ref rect, 0x0001 | 0x0004 | 0x0020 | 0x0800);
                        Marshal.Copy(bits, maskBuf, 0, maskBuf.Length);
                        for (int i = 0; i < bgra.Length; i += 4)
                        {
                            byte cov = maskBuf[i + 1];
                            if (cov == 0) continue;
                            double a = cov / 255d;
                            bgra[i] = (byte)Math.Clamp(Math.Round(bgra[i] * (1 - a) + 255 * a), 0, 255);
                            bgra[i + 1] = (byte)Math.Clamp(Math.Round(bgra[i + 1] * (1 - a) + 255 * a), 0, 255);
                            bgra[i + 2] = (byte)Math.Clamp(Math.Round(bgra[i + 2] * (1 - a) + 255 * a), 0, 255);
                            bgra[i + 3] = (byte)Math.Max(bgra[i + 3], Math.Round(a * 255));
                        }
                    }
                }
            }
            finally
            {
                if (oldFont != 0) SelectObject(dc, oldFont);
                if (font != 0) DeleteObject(font);
                if (oldDib != 0) SelectObject(dc, oldDib);
                if (dib != 0) DeleteObject(dib);
                DeleteDC(dc);
            }
        }
        return new CaptionFrame(new FrameRect(0, 0, w, h), bgra);
    }
}
