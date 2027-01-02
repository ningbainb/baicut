using System.Runtime.InteropServices;
using Windows.Graphics;

namespace BaiCut.Desktop;

/// <summary>Transparent, non-interactive decoration behind a clipped HWND. The bitmap changes
/// only when the outline changes. Normal dragging just moves the existing surface.</summary>
internal sealed class PanelShadow : IDisposable
{
    private nint _handle;
    private PanelShape? _painted;
    private bool _visible, _excluded;
    private int _x, _y;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitsPerPixel;
        public uint Compression, ImageSize;
        public int PixelsPerMeterX, PixelsPerMeterY;
        public uint ColorsUsed, ImportantColors;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Blend { public byte Operation, Flags, Alpha, Format; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint style, string name, string title, uint options, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc,
        in BitmapHeader header, uint kind, out nint pixels, nint section, uint offset);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint hwnd, nint screen,
        in PointInt32 dest, in SizeInt32 size, nint dc, in PointInt32 source, uint key, in Blend blend, uint flags);

    internal void Display(nint owner, PanelShape shape, RectInt32 window, bool capturingScreen)
    {
        if (_handle == 0)
        {
            // WS_EX_LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW | TOPMOST, WS_POPUP.
            _handle = CreateWindowEx(0x080800A8, "STATIC", "", 0x80000000,
                window.X, window.Y, 1, 1, 0, 0, 0, 0);
            if (_handle == 0) return;
        }
        if (_excluded != capturingScreen)
            _excluded = Native.SetWindowDisplayAffinity(_handle, capturingScreen ? 0x11u : 0u) && capturingScreen;
        if (capturingScreen && !_excluded) { Hide(); return; }
        if (_painted != shape)
        {
            if (!Paint(shape, window)) { Hide(); return; }
            _painted = shape;
        }
        _visible = Native.SetWindowPos(_handle, owner, window.X, window.Y, 0, 0, 0x0251);
        (_x, _y) = (window.X, window.Y);
    }

    internal void Follow(int x, int y)
    {
        if (!_visible || (_x == x && _y == y)) return;
        Native.SetWindowPos(_handle, 0, x, y, 0, 0, 0x0015);
        (_x, _y) = (x, y);
    }

    private bool Paint(PanelShape shape, RectInt32 window)
    {
        int width = shape.Width, height = shape.Height;
        if (width < 1 || height < 1 || (long)width * height > 6_000_000) return false;
        var header = new BitmapHeader { Size = (uint)Marshal.SizeOf<BitmapHeader>(), Width = width,
            Height = -height, Planes = 1, BitsPerPixel = 32 };
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return false;
        nint dib = 0, old = 0;
        try
        {
            dib = CreateDIBSection(dc, header, 0, out nint address, 0, 0);
            if (dib == 0 || address == 0) return false;
            old = SelectObject(dc, dib);
            if (old == 0) return false;
            // A top-down 32-bpp DIB has an integral pixel stride and no row
            // padding. The area was bounded before allocation. Do not borrow
            // a second, full-sized managed array for each island size.
            unsafe
            {
                var pixels = new Span<int>((void*)address, checked(width * height));
                pixels.Clear();
                Shade(shape.Bar, shape, pixels);
                if (shape.Card is { } card) Shade(card, shape, pixels);
            }
            var blend = new Blend { Alpha = 255, Format = 1 };
            return UpdateLayeredWindow(_handle, 0, new PointInt32(window.X, window.Y),
                new SizeInt32(width, height), dc, new PointInt32(), 0, blend, 2);
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (dib != 0) PanelShape.DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    private static void Shade(PanelFace face, PanelShape shape, Span<int> pixels)
    {
        int width = shape.Width, blur = Math.Max(1, shape.Blur);
        int radius = face.Radius, shift = (int)Math.Round(blur * 4d / 15);
        int start = Math.Max(0, face.Left - blur), end = Math.Min(width, face.Right + blur);
        int first = Math.Max(0, face.Top - blur + shift);
        int last = Math.Min(shape.Height, face.Bottom + blur + shift);
        int left = face.Left + radius, right = face.Right - radius;
        int top = face.Top + radius + shift, bottom = face.Bottom - radius + shift;
        float opacity = shape.Dark ? 108 : 52;
        // Premultiplied black. Skip the hidden middle of large faces.
        for (int y = first; y < last; y++)
        {
            float dy = Math.Max(0f, Math.Max(top - y - .5f, y + .5f - bottom));
            bool middle = y >= top + shift && y < bottom - shift;
            for (int x = start; x < end; x++)
            {
                if (middle && x > face.Left && x < face.Right - 1) x = face.Right - 1;
                float dx = Math.Max(0f, Math.Max(left - x - .5f, x + .5f - right));
                float distance = MathF.Sqrt(dx * dx + dy * dy) - radius;
                float q = Math.Clamp((blur - distance) / (blur + shift), 0f, 1f);
                int alpha = (int)MathF.Round(opacity * q * q);
                int i = y * width + x;
                pixels[i] = Math.Max(pixels[i] >>> 24, alpha) << 24;
            }
        }
    }

    internal void Hide()
    {
        if (_visible) Native.ShowWindow(_handle, 0);
        _visible = false;
    }

    public void Dispose()
    {
        if (_handle != 0) DestroyWindow(_handle);
        _handle = 0;
        _visible = false;
    }
}
