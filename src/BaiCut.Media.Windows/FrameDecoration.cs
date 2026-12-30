using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using BaiCut.Core;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace BaiCut.Media.Windows;

/// <summary>Static transparent border above the screen layer. Reuse one mask for all frames of the same layout.</summary>
public static class FrameDecoration
{
    [StructLayout(LayoutKind.Sequential)]
    private struct TextBounds { public int Left, Top, Right, Bottom; }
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
    private static extern int DrawText(nint dc, string text, int length, ref TextBounds box, uint flags);

    public static async Task<StorageFile> Get(CanvasLook look, CaptureSize size, FrameRect rect)
    {
        var style = look.EffectiveFrame;
        string trimmedText = look.FrameText?.Trim() ?? "";
        string textHash = trimmedText.Length == 0 ? "" :
            "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(trimmedText)))[..10].ToLowerInvariant();
        string name = $"frame-v3-{size.Width}x{size.Height}-{rect.X}-{rect.Y}-{rect.Width}-{rect.Height}-{look.Background}-{look.Radius}-{look.Shadow}-{(int)style}-{look.Vignette}{textHash}.png";
        string folder = Path.Combine(AppStorage.Home, "CanvasCache");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        if (!File.Exists(path))
        {
            string tmp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
            try
            {
                byte[] pixels = await Task.Run(() => Paint(look, size, rect));
                using (var stream = File.Open(tmp, FileMode.CreateNew, FileAccess.ReadWrite))
                using (var random = stream.AsRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, random);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)size.Width, (uint)size.Height, 96, 96, pixels);
                    await encoder.FlushAsync();
                }
                try { File.Move(tmp, path); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        return await StorageFile.GetFileFromPathAsync(path);
    }

    private static double Distance(double x, double y, double halfW, double halfH, double radius)
    {
        var dx = Math.Abs(x) - halfW + radius;
        var dy = Math.Abs(y) - halfH + radius;
        return Math.Min(Math.Max(dx, dy), 0) + Math.Sqrt(Math.Max(0, dx) * Math.Max(0, dx) + Math.Max(0, dy) * Math.Max(0, dy)) - radius;
    }

    private static byte[] Paint(CanvasLook look, CaptureSize size, FrameRect rect)
    {
        int w = size.Width, h = size.Height;
        var style = look.EffectiveFrame;
        bool isDesktop = style is FrameStyle.WindowLight or FrameStyle.WindowDark or FrameStyle.BrowserLight or FrameStyle.BrowserDark;
        bool isDark = style is FrameStyle.WindowDark or FrameStyle.BrowserDark;
        bool isBrowser = style is FrameStyle.BrowserLight or FrameStyle.BrowserDark;
        bool isPhone = style == FrameStyle.Phone;
        bool isTablet = style == FrameStyle.Tablet;
        bool isDevice = isPhone || isTablet;
        int bar = isDesktop ? Math.Min(rect.Y, Math.Max(2, Math.Min(rect.Width / 8, rect.Height / 18))) : 0;
        int bezel = isDevice ? Math.Min(Math.Min(rect.X, rect.Y), Math.Max(4, (int)Math.Round(Math.Min(rect.Width, rect.Height) * (isPhone ? 0.032 : 0.036)))) : 0;
        double corner = Math.Min(rect.Width, rect.Height) * look.Radius / 100d;
        double outerCorner = isDevice ? corner + bezel * 0.9 : corner;
        double halfW = rect.Width / 2d + bezel;
        double halfH = (rect.Height + bar) / 2d + bezel;
        double left = rect.X - bezel, top = rect.Y - bar - bezel;
        double sx = left + halfW, sy = top + halfH;
        double innerHalfW = rect.Width / 2d, innerHalfH = rect.Height / 2d;
        double innerCx = rect.X + innerHalfW, innerCy = rect.Y + innerHalfH;
        double depth = Math.Max(1, Math.Min(w, h) * .036);
        int vig = look.Vignette;
        var (a, b) = EditorMedia.Swatches[look.Background];
        uint barColor = isDark ? 0x2C2F36u : 0xF7F8FBu;
        uint borderColor = isDark ? 0x454A54u : 0xD3D7DFu;
        uint pillColor = isDark ? 0x3D424Du : 0xE8EBF0u;
        uint pillGlyph = isDark ? 0x7A8294u : 0xB8C0CCu;
        var result = new byte[checked(w * h * 4)];
        bool hasInteriorOverlay = vig > 0 || isPhone;
        Parallel.For(0, h, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
        {
            double yy = y + .5 - sy;
            double inY = y + .5 - innerCy;
            double ny = inY / Math.Max(1, innerHalfH);
            for (int x = 0; x < w; x++)
            {
                bool inRectY = y >= rect.Y && y < rect.Y + rect.Height;
                bool inRectX = x >= rect.X && x < rect.X + rect.Width;
                if (!hasInteriorOverlay && inRectY && x > rect.X + corner && x < rect.X + rect.Width - corner) continue;
                double xx = x + .5 - sx;
                double d = Distance(xx, yy, halfW, halfH, outerCorner);

                // Inside the video viewport
                if (inRectY && inRectX)
                {
                    double innerD = Distance(x + .5 - innerCx, inY, innerHalfW, innerHalfH, corner);
                    if (innerD <= -.5)
                    {
                        int pos = (y * w + x) * 4;
                        // Dynamic Island capsule on Phone
                        if (isPhone)
                        {
                            double pillW = Math.Max(18, rect.Width * 0.19);
                            double pillH = Math.Max(7, rect.Height * 0.036);
                            double pillR = pillH * 0.5;
                            double pillTop = rect.Y + Math.Max(4, rect.Height * 0.022);
                            double id = Distance(x + .5 - innerCx, y + .5 - (pillTop + pillR), pillW * 0.5, pillR, pillR);
                            if (id <= 0.5)
                            {
                                double ia = Math.Clamp(0.5 - id, 0, 1);
                                result[pos] = 10;
                                result[pos + 1] = 10;
                                result[pos + 2] = 12;
                                result[pos + 3] = (byte)Math.Round(ia * 255);
                                continue;
                            }
                        }
                        if (vig > 0)
                        {
                            double nx = (x + .5 - innerCx) / Math.Max(1, innerHalfW);
                            double r = Math.Sqrt(nx * nx + ny * ny);
                            double t = Math.Clamp((r - 0.55) / (1.41421356 - 0.55), 0, 1);
                            double falloff = t * t * (3 - 2 * t);
                            double alpha = (vig / 100d) * 0.65 * falloff;
                            if (alpha > 0.002)
                            {
                                result[pos] = 0;
                                result[pos + 1] = 0;
                                result[pos + 2] = 0;
                                result[pos + 3] = (byte)Math.Round(alpha * 255);
                            }
                        }
                        continue;
                    }
                }
                if (d <= -.5 && (bar == 0 || y >= rect.Y) && !isDevice) continue;

                int pIdx = (y * w + x) * 4;
                double shade = 0;
                if (look.Shadow > 0)
                {
                    var dist = Math.Max(0, Distance(xx, yy - depth * .38, halfW, halfH, outerCorner));
                    shade = look.Shadow * .0075 * Math.Exp(-dist * dist / (2 * depth * depth));
                }
                double gradient = .5 * (x / (w - 1d) + y / (h - 1d));
                double outerMask = Math.Clamp(.5 - d, 0, 1);
                bool inTitleBar = bar > 0 && y < rect.Y && d <= .5;
                bool inBezel = isDevice && d <= .5;
                double alphaOut = 1 - outerMask;
                if (inTitleBar || inBezel)
                {
                    uint fg = barColor;
                    if (inTitleBar)
                    {
                        if (y == rect.Y - 1) fg = borderColor;
                        else if (x < left + corner + 3 * bar)
                        {
                            double dx = x - left - corner * .6 - bar * .55;
                            double dy = y + .5 - top - bar * .5;
                            int n = (int)Math.Round(dx / (bar * .59));
                            dx -= n * bar * .59;
                            if (n >= 0 && n < 3 && dx * dx + dy * dy <= bar * bar * .033)
                                fg = n switch { 0 => 0xFF625Au, 1 => 0xFFBE37u, _ => 0x29CA49u };
                        }
                        if (isBrowser && y < rect.Y - 1)
                        {
                            double addrW = Math.Max(24, rect.Width * 0.42);
                            double addrH = Math.Max(6, bar * 0.56);
                            double addrR = addrH * 0.35;
                            double ad = Distance(x + .5 - sx, y + .5 - (top + bar * 0.5), addrW * 0.5, addrH * 0.5, addrR);
                            if (ad <= 0)
                            {
                                fg = pillColor;
                                if (string.IsNullOrWhiteSpace(look.FrameText))
                                {
                                    double gd = Distance(x + .5 - sx, y + .5 - (top + bar * 0.5), addrW * 0.19, addrH * 0.15, addrH * 0.08);
                                    if (gd <= 0) fg = pillGlyph;
                                }
                            }
                        }
                    }
                    else if (isDevice)
                    {
                        // Metallic aluminum-to-charcoal bezel gradient
                        double vFrac = Math.Clamp((y - top) / Math.Max(1, halfH * 2), 0, 1);
                        int tone = d > -1.4 ? (int)Math.Round(160 - 80 * vFrac) : (int)Math.Round(34 - 18 * vFrac);
                        tone = Math.Clamp(tone, 12, 185);
                        fg = (uint)((tone << 16) | (tone << 8) | (tone + 4 > 255 ? 255 : tone + 4));
                        if (isTablet && y < rect.Y)
                        {
                            double cdx = x + .5 - innerCx;
                            double cdy = y + .5 - (top + bezel * 0.5);
                            double cr = Math.Max(1.6, bezel * 0.22);
                            if (cdx * cdx + cdy * cdy <= cr * cr) fg = 0x101318u;
                        }
                    }
                    double fgAlpha = outerMask;
                    double innerMask = isDevice ? Math.Clamp(.5 - Distance(x + .5 - innerCx, inY, innerHalfW, innerHalfH, corner), 0, 1) : 0;
                    if (isDevice && inRectY && inRectX && innerMask > 0) fgAlpha = 1 - innerMask;
                    for (int k = 0; k < 3; k++)
                    {
                        int p = (int)(a >> (k * 8)) & 255, q = (int)(b >> (k * 8)) & 255;
                        double bg = (p + (q - p) * gradient) * (1 - shade);
                        double paint = InDeviceClip(isDevice, inRectY, inRectX, innerMask)
                            ? ((fg >> (k * 8)) & 255)
                            : (bg * (1 - outerMask) + ((fg >> (k * 8)) & 255) * outerMask);
                        result[pIdx + k] = (byte)Math.Clamp(Math.Round(paint), 0, 255);
                    }
                    result[pIdx + 3] = InDeviceClip(isDevice, inRectY, inRectX, innerMask)
                        ? (byte)Math.Clamp(Math.Round(fgAlpha * 255), 0, 255)
                        : (byte)255;
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int p = (int)(a >> (k * 8)) & 255, q = (int)(b >> (k * 8)) & 255;
                        double bg = (p + (q - p) * gradient) * (1 - shade);
                        result[pIdx + k] = (byte)Math.Clamp(Math.Round(bg), 0, 255);
                    }
                    result[pIdx + 3] = (byte)Math.Round(alphaOut * 255);
                }
            }
        });
        if (isDesktop && bar >= 10 && !string.IsNullOrWhiteSpace(look.FrameText))
        {
            string label = look.FrameText.Trim();
            int boxW = Math.Clamp((int)Math.Round(rect.Width * (isBrowser ? 0.38 : 0.50)), 24, Math.Max(24, rect.Width - bar * 4));
            int boxH = Math.Max(8, bar - 2);
            int boxX = (int)Math.Round(sx - boxW * 0.5);
            int boxY = (int)Math.Round(top + (bar - boxH) * 0.5);
            uint inkRgb = isDark ? 0xE4E8F0u : 0x262B36u;
            BlendChromeText(result, w, h, boxX, boxY, boxW, boxH, label, Math.Max(8, (int)Math.Round(bar * (isBrowser ? 0.36 : 0.40))), inkRgb);
        }
        return result;
    }

    private static void BlendChromeText(byte[] bgra, int canvasW, int canvasH, int dstX, int dstY, int w, int h, string text, int fontPx, uint inkRgb)
    {
        nint dc = CreateCompatibleDC(0), dib = 0, oldDib = 0, font = 0, oldFont = 0;
        if (dc == 0) return;
        try
        {
            var header = new BitmapHeader { Bytes = (uint)Marshal.SizeOf<BitmapHeader>(), Width = w, Height = -h, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(dc, header, 0, out var bits, 0, 0);
            if (dib == 0 || bits == 0) return;
            oldDib = SelectObject(dc, dib);
            font = CreateFont(-fontPx, 0, 0, 0, 520, 0, 0, 0, 1, 0, 0, 4, 0, "Microsoft YaHei UI");
            if (font == 0) return;
            oldFont = SelectObject(dc, font);
            var mask = new byte[checked(w * h * 4)];
            Marshal.Copy(mask, 0, bits, mask.Length);
            SetTextColor(dc, 0x00FFFFFF);
            SetBkMode(dc, 1);
            const uint flags = 0x0001 | 0x0004 | 0x0020 | 0x0800 | 0x8000; // CENTER | VCENTER | SINGLELINE | NOPREFIX | END_ELLIPSIS
            var bounds = new TextBounds { Left = 4, Top = 0, Right = Math.Max(6, w - 4), Bottom = h };
            DrawText(dc, text, text.Length, ref bounds, flags);
            Marshal.Copy(bits, mask, 0, mask.Length);

            int inkB = (int)(inkRgb & 255), inkG = (int)((inkRgb >> 8) & 255), inkR = (int)((inkRgb >> 16) & 255);
            for (int y = 0; y < h; y++)
            {
                int ty = dstY + y;
                if ((uint)ty >= (uint)canvasH) continue;
                for (int x = 0; x < w; x++)
                {
                    int tx = dstX + x;
                    if ((uint)tx >= (uint)canvasW) continue;
                    byte cov = mask[(y * w + x) * 4 + 1];
                    if (cov == 0) continue;
                    double a = cov / 255d * 0.92;
                    int pos = (ty * canvasW + tx) * 4;
                    bgra[pos] = (byte)Math.Clamp(Math.Round(bgra[pos] * (1 - a) + inkB * a), 0, 255);
                    bgra[pos + 1] = (byte)Math.Clamp(Math.Round(bgra[pos + 1] * (1 - a) + inkG * a), 0, 255);
                    bgra[pos + 2] = (byte)Math.Clamp(Math.Round(bgra[pos + 2] * (1 - a) + inkR * a), 0, 255);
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

    private static bool InDeviceClip(bool isDevice, bool inRectY, bool inRectX, double innerMask) =>
        isDevice && inRectY && inRectX && innerMask > 0;
}
