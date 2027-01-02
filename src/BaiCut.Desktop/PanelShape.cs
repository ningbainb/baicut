using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace BaiCut.Desktop;

internal readonly record struct PanelFace(int Left, int Top, int Right, int Bottom, int Radius)
{
    internal nint Region()
    {
        int diameter = Math.Min(2 * Radius, Math.Min(Right - Left, Bottom - Top));
        nint result = CreateRoundRectRgn(Left, Top, Right + 1, Bottom + 1, diameter, diameter);
        return result != 0 ? result : throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);
}

/// <summary>Limit both painting and input at the real HWND boundary. XAML visuals alone
/// do not clip the opaque host on all WinUI / DWM configurations.</summary>
internal readonly record struct PanelShape(int Width, int Height, PanelFace Bar, PanelFace? Card, int Blur, bool Dark)
{
    internal void Apply(nint window)
    {
        nint combined = Bar.Region();
        try
        {
            if (Card is { } face)
            {
                nint other = face.Region();
                try
                {
                    if (CombineRgn(combined, combined, other, 2) == 0) throw new Win32Exception();
                }
                finally { DeleteObject(other); }
            }
            // USER32 takes ownership on success only.
            if (SetWindowRgn(window, combined, true) == 0) throw new Win32Exception();
            combined = 0;
        }
        finally { if (combined != 0) DeleteObject(combined); }
    }

    [DllImport("gdi32.dll")] private static extern int CombineRgn(nint dest, nint first, nint second, int mode);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint shape, bool redraw);
}

internal sealed partial class RecorderWindow
{
    private PanelShape? _outline;
    private readonly PanelShadow _shadow = new();
    private bool _screenCapture;

    private void ShapeWindow(RectInt32 size)
    {
        if (_bar == null || _closing || size.Width <= 0 || size.Height <= 0) return;
        // Window regions are relative to the outer HWND. XAML positions are client DIPs.
        PointInt32 origin = new();
        if (!Native.ClientToScreen(_hwnd, ref origin) || !Native.GetWindowRect(_hwnd, out var outer)) return;
        int left = origin.X - outer.Left;
        int top = origin.Y - outer.Top;
        // LayoutIsland already measured the in-flight frame in DIPs.
        double sx=_scale,sy=_scale;
        PanelFace Face(Canvas item, int radius)
        {
            double x = Canvas.GetLeft(item), y = Canvas.GetTop(item);
            return new PanelFace(left + (int)Math.Round(x * sx), top + (int)Math.Round(y * sy),
                left + (int)Math.Round((x + item.Width) * sx), top + (int)Math.Round((y + item.Height) * sy),
                (int)Math.Round(radius * Math.Min(sx, sy)));
        }
        var next = new PanelShape(size.Width, size.Height, Face(_bar, _compact ? 12 : 14),
            _card == null ? null : Face(_card, 14), Px(15), Dark);
        if (next != _outline)
        {
            next.Apply(_hwnd);
            _outline = next;
        }
        if (AppWindow.IsVisible && (Program.Inspect == null || Program.SurfaceCheck || Program.MotionCheck))
            _shadow.Display(_hwnd, next, new RectInt32(outer.Left, outer.Top, outer.Width, outer.Height), _screenCapture);
    }
}
