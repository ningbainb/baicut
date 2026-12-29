using System.Runtime.InteropServices;
using System.Text;
using BaiCut.Media.Windows;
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
                throw new InvalidOperationException("显示器已断开，请重新选择。");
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
    internal const int StopKey = 21, PauseKey = 22, CancelKey = 23;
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
    internal static bool PrimaryButtonDown() => GetAsyncKeyState(GetSystemMetrics(23) == 0 ? 1 : 2) < 0;
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Rect rect);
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
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint hwnd, nint after,
        int x, int y, int width, int height, uint flags);

    internal static void RevealExisting()
    {
        var window = FindWindow(null, "BaiCut");
        if (window == 0) return;
        ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    internal static Rect WorkArea(nint hwnd)
    {
        GetCursorPos(out PointInt32 mouse);
        nint monitor = hwnd == 0 ? MonitorFromPoint(mouse, 2) : MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) ? info.Work : new Rect { Right = 1280, Bottom = 720 };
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
                string name = (info.Flags & 1) != 0 ? $"显示器 {id} · 主屏幕" : $"显示器 {id}";
                result.Add(new(handle, 0, true, name, $"{info.Monitor.Width} × {info.Monitor.Height}  ·  整个屏幕", info.Device));
            }
            return true;
        }, 0);
        return result;
    }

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
