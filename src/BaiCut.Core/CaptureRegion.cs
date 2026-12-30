namespace BaiCut.Core;

public static class CaptureRegion
{
    public static FrameRect? FromCorners(int width, int height, int x1, int y1, int x2, int y2)
    {
        if (width < 64 || height < 64) return null;
        int left = (Math.Clamp(Math.Min(x1, x2), 0, width) + 1) & ~1;
        int top = (Math.Clamp(Math.Min(y1, y2), 0, height) + 1) & ~1;
        int right = Math.Clamp(Math.Max(x1, x2), 0, width) & ~1;
        int bottom = Math.Clamp(Math.Max(y1, y2), 0, height) & ~1;
        var area = new FrameRect(left, top, right - left, bottom - top);
        return Contains(width, height, area) ? area : null;
    }

    public static bool Contains(int width, int height, FrameRect r) =>
        r.X >= 0 && r.Y >= 0 && r.Width >= 64 && r.Height >= 64 && ((r.X | r.Y | r.Width | r.Height) & 1) == 0 &&
        r.X + (long)r.Width <= width && r.Y + (long)r.Height <= height;
}
