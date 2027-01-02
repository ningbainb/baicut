using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Graphics;

namespace BaiCut.Desktop;

/// <summary>Draw a tint and a hollow selection over the chosen monitor. No screen pixels are read.</summary>
internal sealed class RegionPicker : IDisposable
{
    private readonly Native.Rect _screen;
    private readonly Native.SubclassProc _callback;
    private readonly TaskCompletionSource<FrameRect?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly nint _window;
    private nint _font;
    private bool _drawing, _small;
    private int _x, _y;
    private FrameRect? _selection;
    private const int CancelKey = 771;

    internal RegionPicker(Native.Rect screen)
    {
        _screen = screen;
        _callback = Message;
        _window = CreateWindowEx(0x00080088, "STATIC", Ui("BaiCut · 框选范围"), 0x80000100,
            screen.Left, screen.Top, screen.Width, screen.Height, 0, 0, 0, 0);
        if (_window == 0) throw new InvalidOperationException(Ui("启动区域选择失败。"));
        if (!Native.SetWindowSubclass(_window, _callback, 7, 0) || !SetLayeredWindowAttributes(_window, 0xff00ff, 145, 3))
        {
            DestroyWindow(_window);
            throw new InvalidOperationException(Ui("不能显示区域选择器。"));
        }
    }

    internal Task<FrameRect?> Select()
    {
        _font = CreateFont(-(int)(16 * Native.GetDpiForWindow(_window) / 96d), 0, 0, 0, 620, 0, 0, 0, 1, 0, 0, 4, 0, "Microsoft YaHei UI");
        Native.SetWindowPos(_window, -1, _screen.Left, _screen.Top, _screen.Width, _screen.Height, 0x0040);
        Native.SetForegroundWindow(_window);
        SetFocus(_window);
        Native.RegisterHotKey(_window, CancelKey, 0x4000, 0x1b);
        InvalidateRect(_window, 0, false);
        return _result.Task;
    }

    private nint Message(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data)
    {
        switch (msg)
        {
            case 0x0020: SetCursor(LoadCursor(0, 32515)); return 1;
            case 0x0084: return 1;
            case 0x0014: return 1;
            case 0x000f: Paint(); return 0;
            case 0x0201:
                if (Native.GetCursorPos(out var start))
                {
                    _x = start.X - _screen.Left; _y = start.Y - _screen.Top;
                    _drawing = true; _small = false; _selection = null;
                    SetCapture(hwnd);
                }
                return 0;
            case 0x0200 when _drawing:
            case 0x0202 when _drawing:
                if (Native.GetCursorPos(out var point))
                    _selection = CaptureRegion.FromCorners(_screen.Width, _screen.Height, _x, _y, point.X - _screen.Left, point.Y - _screen.Top);
                if (msg == 0x0202 || (wp & 1) == 0)
                {
                    _drawing = false;
                    ReleaseCapture();
                    if (_selection != null) _result.TrySetResult(_selection);
                    else _small = true;
                }
                InvalidateRect(hwnd, 0, false);
                return 0;
            case 0x0204:
            case 0x0010:
            case 0x001f:
            case 0x007e:
            case 0x0008:
            case 0x0215 when _drawing:
            case 0x0100 when wp == 0x1b:
            case Native.HotKey when wp == CancelKey:
                _result.TrySetResult(null); return 0;
        }
        return Native.DefSubclassProc(hwnd, msg, wp, lp);
    }

    private void Paint()
    {
        ValidateRect(_window, 0);
        var dc = GetDC(_window);
        if (dc == 0) return;
        try
        {
            void Fill(int x, int y, int width, int height, uint color)
            {
                var rect = new Native.Rect { Left = x, Top = y, Right = x + width, Bottom = y + height };
                var brush = CreateSolidBrush(color);
                try { FillRect(dc, ref rect, brush); }
                finally { PanelShape.DeleteObject(brush); }
            }
            Fill(0, 0, _screen.Width, _screen.Height, 0x28180D);
            double scale = Native.GetDpiForWindow(_window) / 96d;
            int line = (int)Math.Ceiling(2 * scale);
            string message = _small ? Ui("请框选至少 64 × 64 像素，按 Esc 取消") : Ui("按住鼠标拖出录制区域    ·    松开确认    ·    Esc 取消");
            if (_selection is { } r)
            {
                Fill(r.X - line, r.Y - line, r.Width + line * 2, r.Height + line * 2, 0xffffff);
                Fill(r.X, r.Y, r.Width, r.Height, 0xff00ff);
                message = UiF($"{r.Width} × {r.Height}    ·    松开确认    ·    Esc 取消");
            }
            int width = Math.Min(_screen.Width, (int)(460 * scale)), h = (int)(40 * scale);
            int left = (_screen.Width - width) / 2, top = (int)(26 * scale);
            Fill(left, top, width, h, 0x3D2313);
            var area = new Native.Rect { Left = left, Top = top, Right = left + width, Bottom = top + h };
            var old = SelectObject(dc, _font);
            SetTextColor(dc, 0xffffff);
            SetBkMode(dc, 1);
            DrawText(dc, message, message.Length, ref area, 0x25);
            if (old != 0) SelectObject(dc, old);
        }
        finally { ReleaseDC(_window, dc); }
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(_window, CancelKey);
        Native.RemoveWindowSubclass(_window, _callback, 7);
        if (_drawing) ReleaseCapture();
        DestroyWindow(_window);
        if (_font != 0) PanelShape.DeleteObject(_font);
        _result.TrySetResult(null);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint ex, string name, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll")] private static extern nint LoadCursor(nint instance, nint name);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint window, nint rect, bool erase);
    [DllImport("user32.dll")] private static extern bool ValidateRect(nint window, nint rect);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, ref Native.Rect rect, nint brush);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawText(nint dc, string text, int length, ref Native.Rect box, uint flags);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFont(int height, int width, int angle, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint precision, uint clip, uint quality, uint family, string font);
}
