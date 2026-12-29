using BaiCut.Core;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace BaiCut.Media.Windows;

/// <summary>Static transparent border above the screen layer. Reuse one mask for all frames of the same layout.</summary>
public static class FrameDecoration
{
    public static async Task<StorageFile> Get(CanvasLook look, CaptureSize size, FrameRect rect)
    {
        string name = $"frame-v1-{size.Width}x{size.Height}-{rect.X}-{rect.Y}-{rect.Width}-{rect.Height}-{look.Background}-{look.Radius}-{look.Shadow}-{(look.Chrome ? 1 : 0)}.png";
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut", "CanvasCache");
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
        int bar = look.Chrome ? Math.Min(rect.Y, Math.Max(2, Math.Min(rect.Width / 8, rect.Height / 18))) : 0;
        double corner = Math.Min(rect.Width, rect.Height) * look.Radius / 100d;
        double halfW = rect.Width / 2d, halfH = (rect.Height + bar) / 2d;
        double left = rect.X, top = rect.Y - bar;
        double sx = left + halfW, sy = top + halfH;
        double depth = Math.Max(1, Math.Min(w, h) * .036);
        var (a, b) = EditorMedia.Swatches[look.Background];
        var result = new byte[checked(w * h * 4)];
        Parallel.For(0, h, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
        {
            double yy = y + .5 - sy;
            for (int x = 0; x < w; x++)
            {
                if (y >= rect.Y && y < rect.Y + rect.Height && x > left + corner && x < left + rect.Width - corner) continue;
                double xx = x + .5 - sx;
                var d = Distance(xx, yy, halfW, halfH, corner);
                if (d <= -.5 && (bar == 0 || y >= rect.Y)) continue;
                int pos = (y * w + x) * 4;
                double shade = 0;
                if (look.Shadow > 0)
                {
                    var dist = Math.Max(0, Distance(xx, yy - depth * .38, halfW, halfH, corner));
                    shade = look.Shadow * .0075 * Math.Exp(-dist * dist / (2 * depth * depth));
                }
                double gradient = .5 * (x / (w - 1d) + y / (h - 1d));
                double foreground = Math.Clamp(.5 - d, 0, 1);
                uint header = 0xF7F8FB;
                if (bar > 0 && y < rect.Y && x < left + corner + 3 * bar)
                {
                    double dx = x - left - corner * .6 - bar * .55;
                    double dy = y + .5 - top - bar * .5;
                    int n = (int)Math.Round(dx / (bar * .59));
                    dx -= n * bar * .59;
                    if (n >= 0 && n < 3 && dx * dx + dy * dy <= bar * bar * .033)
                        header = n switch { 0 => 0xFF625Au, 1 => 0xFFBE37u, _ => 0x29CA49u };
                }
                bool chrome = bar > 0 && y < rect.Y;
                for (int k = 0; k < 3; k++)
                {
                    int p = (int)(a >> (k * 8)) & 255, q = (int)(b >> (k * 8)) & 255;
                    double bg = (p + (q - p) * gradient) * (1 - shade);
                    double paint = chrome ? bg * (1 - foreground) + ((header >> (k * 8)) & 255) * foreground : bg;
                    result[pos + k] = (byte)Math.Clamp(Math.Round(paint), 0, 255);
                }
                result[pos + 3] = chrome ? (byte)255 : (byte)Math.Round((1 - foreground) * 255);
            }
        });
        return result;
    }
}
