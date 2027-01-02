using System.Runtime.InteropServices;
using System.Text;
using BaiCut.Media.Windows;
using CursorShape = BaiCut.Core.CursorShape;
using Windows.Graphics;

namespace BaiCut.Desktop;

internal sealed record SourceChoice(nint Handle, uint ProcessId, bool Display, string Name, string Subtitle,
    string Device = "")
{
    internal RecordingTarget Open()
    {
        if (Display)
        {
            if (!Native.Displays().Any(x => x.Handle == Handle && x.Device == Device))
                throw new InvalidOperationException(Ui("显示器已断开，请重新选择。"));
            return RecordingTarget.Display(Handle, Name);
        }
        return RecordingTarget.Window(Handle, ProcessId, Name);
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    private struct QueueOptions { public int Size, ThreadType, Apartment; }
    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(QueueOptions options, out nint dispatcher);

    private static Windows.System.DispatcherQueueController? _systemQueue;
    internal static void PrepareComposition()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(
            new QueueOptions { Size = Marshal.SizeOf<QueueOptions>(), ThreadType = 2, Apartment = 2 }, out var controller));
        try { _systemQueue = Windows.System.DispatcherQueueController.FromAbi(controller); }
        finally { Marshal.Release(controller); }
    }

    internal const uint HotKey = 0x0312;
    internal const int StopKey = 21, PauseKey = 22, CancelKey = 23, MarkKey = 24;
    internal delegate nint SubclassProc(nint hwnd, uint message, nuint wparam, nint lparam, nuint id, nuint data);
    private delegate bool EnumWindowsProc(nint hwnd, nint param);
    private delegate bool EnumMonitorsProc(nint monitor, nint dc, nint rect, nint data);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfo
    {
        internal int Size;
        internal Rect Monitor;
        internal Rect Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string windowName);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint handle);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint handle, int command);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowDisplayAffinity(nint handle, uint flags);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint handle);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint param);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint rect, EnumMonitorsProc callback, nint param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(PointInt32 point, uint flags);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out PointInt32 point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    internal static bool RightButtonDown() => GetAsyncKeyState(GetSystemMetrics(23) == 0 ? 2 : 1) < 0;
    internal static bool PrimaryButtonDown() => GetAsyncKeyState(GetSystemMetrics(23) == 0 ? 1 : 2) < 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct FocusData
    {
        internal int Size,Flags;
        internal nint Active,Focus,Capture,Menu,Move,Caret;
        internal Rect Bounds;
    }

    [DllImport("user32.dll")]private static extern bool GetGUIThreadInfo(uint tid,ref FocusData data);

    // Optional visual typing indicator. Observe the insertion caret only in a
    // known, visible, non-password edit control of the recorded foreground app.
    // No input hooks, key identities or control text. Caret coords never leave
    // this sampler. Custom controls with no verifiable caret are skipped.
    internal sealed class TypingPulse(SourceChoice source,BaiCut.Core.FrameRect? crop)
    {
        private readonly StringBuilder _name=new(80);
        private nint _seen;
        private int _x,_y;
        private long _last=-8100;
        internal void Reset(){_seen=0;_x=_y=0;_last=-8100;}
        internal bool Moved(long at)
        {
            if(at-_last<4050)return false;
            _last=at;
            var old=_seen;_seen=0;
            var fg=GetForegroundWindow();
            uint tid=GetWindowThreadProcessId(fg,out var pid);
            if(tid==0||pid==Environment.ProcessId||fg==0||
                (!source.Display&&(pid!=source.ProcessId||fg!=source.Handle))||
                source.Display&&MonitorFromWindow(fg,0)!=source.Handle)return false;
            var info=new FocusData{Size=Marshal.SizeOf<FocusData>()};
            if(!GetGUIThreadInfo(tid,ref info)||info.Active!=fg||info.Focus==0||info.Focus!=info.Caret||
                info.Capture!=0||info.Menu!=0||info.Move!=0||info.Bounds.Height<=0||
                GetWindowThreadProcessId(info.Focus,out var owner)!=tid||owner!=pid)return false;
            _name.Clear();
            if(GetClassName(info.Focus,_name,_name.Capacity)==0||_name.ToString() is not
               ("Edit" or "RichEditD2DPT" or "RICHEDIT50W" or "RichEdit20W" or "RICHEDIT" or "Scintilla"))return false;
            long styles=GetWindowLongPtr(info.Focus,-16).ToInt64();
            if((styles&0x10000000)==0||(styles&0x20)!=0||(styles&0x800)!=0)return false;
            var pt=new PointInt32(info.Bounds.Left,info.Bounds.Top);
            if(!ClientToScreen(info.Focus,ref pt)||!GetWindowRect(fg,out var win)||pt.X<win.Left||pt.X>=win.Right||
               pt.Y<win.Top||pt.Y>=win.Bottom)return false;
            if(source.Display)
            {
                var mon=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
                if(!GetMonitorInfo(source.Handle,ref mon))return false;
                var rect=crop??new(0,0,mon.Monitor.Width,mon.Monitor.Height);
                int u=pt.X-mon.Monitor.Left-rect.X,v=pt.Y-mon.Monitor.Top-rect.Y;
                if(u<0||v<0||u>=rect.Width||v>=rect.Height)return false;
            }
            int stride=Math.Abs(pt.X-_x);
            bool step=info.Focus==old&&pt.Y==_y&&stride>0&&stride<=info.Bounds.Height*3;
            _seen=info.Focus;_x=pt.X;_y=pt.Y;
            return step;
        }
    }

    internal static bool TryReadSafeShortcut(SourceChoice target, BaiCut.Core.FrameRect? crop, out BaiCut.Core.KeyboardActivity activity)
    {
        activity = 0;
        nint fg = GetForegroundWindow();
        if (fg == 0 || GetWindowThreadProcessId(fg, out uint pid) == 0 || pid == Environment.ProcessId) return false;
        if (!target.Display && (fg != target.Handle || pid != target.ProcessId)) return false;
        if (target.Display)
        {
            if (MonitorFromWindow(fg, 0) != target.Handle) return false;
            if (crop is { } rect)
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(target.Handle, ref info) || !GetWindowRect(fg, out var bounds)) return false;
                int left = info.Monitor.Left + rect.X, top = info.Monitor.Top + rect.Y;
                if (bounds.Right <= left || bounds.Bottom <= top ||
                    bounds.Left >= left + rect.Width || bounds.Top >= top + rect.Height) return false;
            }
        }
        bool ctrl = GetAsyncKeyState(0x11) < 0;
        if (!ctrl || GetAsyncKeyState(0x12) < 0) return false; // Exclude Ctrl+Alt combos
        bool shift = GetAsyncKeyState(0x10) < 0;
        if (GetAsyncKeyState('Z') < 0) { activity = shift ? BaiCut.Core.KeyboardActivity.Redo : BaiCut.Core.KeyboardActivity.Undo; return true; }
        if (shift) return false;
        if (GetAsyncKeyState('C') < 0) { activity = BaiCut.Core.KeyboardActivity.Copy; return true; }
        if (GetAsyncKeyState('X') < 0) { activity = BaiCut.Core.KeyboardActivity.Cut; return true; }
        if (GetAsyncKeyState('V') < 0) { activity = BaiCut.Core.KeyboardActivity.Paste; return true; }
        if (GetAsyncKeyState('Y') < 0) { activity = BaiCut.Core.KeyboardActivity.Redo; return true; }
        if (GetAsyncKeyState('A') < 0) { activity = BaiCut.Core.KeyboardActivity.SelectAll; return true; }
        if (GetAsyncKeyState('F') < 0) { activity = BaiCut.Core.KeyboardActivity.Find; return true; }
        if (GetAsyncKeyState('S') < 0) { activity = BaiCut.Core.KeyboardActivity.Save; return true; }
        return false;
    }
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder title, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder title, int count);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("comctl32.dll")] internal static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] internal static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] internal static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wparam, nint lparam);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(nint hwnd, ref PointInt32 point);
    [DllImport("user32.dll")]
    internal static extern bool SetWindowPos(nint hwnd, nint after,
        int x, int y, int width, int height, uint flags);

    internal static void RevealExisting()
    {
        var window = FindWindow(null, AppStorage.Portable ? Ui("BaiCut 便携版") : "BaiCut");
        if (window == 0) return;
        ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    internal static Rect? WorkAt(PointInt32 point)
    {
        var monitor=MonitorFromPoint(point,0);
        var info=new MonitorInfo {Size=Marshal.SizeOf<MonitorInfo>()};
        return monitor!=0 && GetMonitorInfo(monitor,ref info)?info.Work:null;
    }

    internal static Rect WorkArea(nint hwnd)
    {
        GetCursorPos(out PointInt32 mouse);
        nint monitor = hwnd == 0 ? MonitorFromPoint(mouse, 2) : MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) ? info.Work : new Rect { Right = 1280, Bottom = 720 };
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(PointInt32 point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int ExtendedBounds(nint hwnd, int attribute, out Rect frame, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { internal int Size, Flags; internal nint Handle; internal PointInt32 Position; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint LoadCursorW(nint instance, nint name);

    private static class CursorRoles
    {
        internal static readonly Dictionary<nint, CursorShape> Standard = Load();
        private static Dictionary<nint, CursorShape> Load()
        {
            var styles = new Dictionary<nint, CursorShape>();
            void Add(int id, CursorShape shape)
            {
                var cursor = LoadCursorW(0, id);
                if (cursor != 0) styles[cursor] = shape;
            }
            Add(32513, CursorShape.Text); Add(32649, CursorShape.Hand); Add(32515, CursorShape.Cross);
            Add(32648, CursorShape.Prohibited); Add(32644, CursorShape.Horizontal); Add(32645, CursorShape.Vertical);
            Add(32642, CursorShape.DiagonalDown); Add(32643, CursorShape.DiagonalUp); Add(32646, CursorShape.Move);
            return styles;
        }
    }

    internal static bool TryCapturePoint(SourceChoice target, BaiCut.Core.FrameRect? crop, out double x, out double y, out CursorShape shape)
    {
        x = y = 0; shape = CursorShape.Arrow;
        var infoCursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref infoCursor) || (infoCursor.Flags & 1) == 0) return false;
        var cursor = infoCursor.Position;
        nint root = GetAncestor(WindowFromPoint(cursor), 2);
        if (root == 0 || GetWindowThreadProcessId(root, out var pid) == 0 || pid == Environment.ProcessId) return false;
        Rect frame;
        if (target.Display)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(target.Handle, ref info)) return false;
            frame = info.Monitor;
            if (crop is { } rect)
            {
                frame.Left += rect.X;
                frame.Top += rect.Y;
                frame.Right = frame.Left + rect.Width;
                frame.Bottom = frame.Top + rect.Height;
            }
        }
        else
        {
            if (root != target.Handle || pid != target.ProcessId || GetForegroundWindow() != root) return false;
            if (ExtendedBounds(root, 9, out frame, Marshal.SizeOf<Rect>()) != 0 && !GetWindowRect(root, out frame)) return false;
        }
        if (frame.Width <= 0 || frame.Height <= 0 || cursor.X < frame.Left || cursor.Y < frame.Top ||
            cursor.X >= frame.Right || cursor.Y >= frame.Bottom) return false;
        shape = CursorRoles.Standard.GetValueOrDefault(infoCursor.Handle, CursorShape.Arrow);
        x = Math.Round((cursor.X - frame.Left) / (double)frame.Width, 5);
        y = Math.Round((cursor.Y - frame.Top) / (double)frame.Height, 5);
        return true;
    }

    internal static Rect DisplayBounds(nint monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) throw new InvalidOperationException(Ui("显示器已断开。"));
        return info.Monitor;
    }

    internal static List<SourceChoice> Displays()
    {
        var result = new List<SourceChoice>();
        EnumDisplayMonitors(0, 0, (handle, dc, rect, data) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info))
            {
                string id = info.Device.Split("DISPLAY").LastOrDefault() ?? "";
                if (id.Length == 0 || !id.All(char.IsDigit)) id = (result.Count + 1).ToString();
                string name = (info.Flags & 1) != 0 ? UiF($"显示器 {id} · 主屏幕") : UiF($"显示器 {id}");
                result.Add(new(handle, 0, true, name, UiF($"{info.Monitor.Width} × {info.Monitor.Height}  ·  整个屏幕"), info.Device));
            }
            return true;
        }, 0);
        return result;
    }

    internal static bool StillWindow(SourceChoice source) => !source.Display && source.Handle!=0 &&
        source.ProcessId!=0 && GetWindowThreadProcessId(source.Handle,out var pid)!=0 && pid==source.ProcessId &&
        IsWindowVisible(source.Handle) && !IsIconic(source.Handle) &&
        (DwmGetWindowAttribute(source.Handle,14,out int cloaked,4)!=0 || cloaked==0);

    internal static List<SourceChoice> ListWindows()
    {
        var choices = new List<SourceChoice>();
        EnumWindows((hwnd, param) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid == Environment.ProcessId) return true;
            if ((GetWindowLongPtr(hwnd, -20).ToInt64() & 0x80) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            if (!GetWindowRect(hwnd, out var frame) || frame.Width < 64 || frame.Height < 64) return true;
            var text = new StringBuilder(512);
            GetClassName(hwnd, text, text.Capacity);
            if (text.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            text.Clear();
            if (GetWindowText(hwnd, text, text.Capacity) <= 0) return true;
            string title = text.ToString().Trim();
            if (title.Length > 0) choices.Add(new(hwnd, pid, false, title, $"{frame.Width} × {frame.Height}"));
            return true;
        }, 0);
        return choices;
    }
}
