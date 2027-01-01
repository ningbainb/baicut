using System.Runtime.InteropServices;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

internal interface IDesktopSurfaces
{
    FrameRect Bounds {get;}
    void Read(List<DesktopLayer> stack);
    Task<byte[]> Backdrop(FrameRect region,CaptureSize canvas);
}

// Only geometry is inspected. No window titles, icons, file names, other
// desktop contents or application pixels are read by the layout worker.
internal sealed class DesktopSurfaces(nint monitor) : IDesktopSurfaces
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        internal int Left,Top,Right,Bottom;
        internal readonly FrameRect Frame=>new(Left,Top,Right-Left,Bottom-Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal Rect Screen,Work;
        internal uint Flags;
    }

    private readonly StringBuilder _class=new(128);
    private readonly HashSet<nint> _trays=[];
    private long _nextShellCheck;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern nint FindWindowEx(nint parent,nint after,string name,string? title);
    private void RefreshTaskbars()
    {
        long now=Environment.TickCount64;
        if(now<_nextShellCheck)return;
        _nextShellCheck=now+750;
        _trays.Clear();
        void Add(string name)
        {
            nint previous=0;
            while(_trays.Count<64 && (previous=FindWindowEx(0,previous,name,null))!=0 && _trays.Add(previous)){ }
        }
        Add("Shell_TrayWnd");Add("Shell_SecondaryTrayWnd");
    }
    private readonly uint _self=(uint)Environment.ProcessId;
    private delegate bool EnumProc(nint handle,nint arg);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc visit,nint arg);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window,out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window,out uint id);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window,out uint value);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] private static extern nint GetStyle(nint window,int key);
    [DllImport("user32.dll",EntryPoint="GetClassNameW",CharSet=CharSet.Unicode)] private static extern int GetClassName(nint window,StringBuilder name,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int Attribute(nint window,int key,out int value,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int BoundsOf(nint window,int key,out Rect rect,int size);

    public FrameRect Bounds
    {
        get
        {
            MonitorInfo info=new(){Size=Marshal.SizeOf<MonitorInfo>()};
            if(monitor==0 || !GetMonitorInfo(monitor,ref info))throw new InvalidOperationException("显示器已断开。");
            return info.Screen.Frame;
        }
    }

    public void Read(List<DesktopLayer> stack)
    {
        var monitorRect=Bounds;
        RefreshTaskbars();
        bool Visit(nint hwnd,nint _)
        {
            // Auto-hide leaves a two-pixel reveal edge on some shells,
            // even while IsWindowVisible is false. Clip its actual geometry.
            if((!IsWindowVisible(hwnd) && !_trays.Contains(hwnd)) || IsIconic(hwnd) || !GetWindowRect(hwnd,out var r) ||
                r.Left>=monitorRect.X+monitorRect.Width || r.Top>=monitorRect.Y+monitorRect.Height ||
                r.Right<=monitorRect.X || r.Bottom<=monitorRect.Y)return true;
            if(Attribute(hwnd,14,out int cloaked,4)==0 && cloaked!=0)return true;
            if(GetWindowThreadProcessId(hwnd,out var process)==0 || process==_self ||
               GetWindowDisplayAffinity(hwnd,out uint affinity) && affinity==0x11)return true;
            if(GetClassName(hwnd,_class,_class.Capacity)==0)return true;
            var name=_class.ToString();
            if(name is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "SysShadow" or "TaskListThumbnailWnd" or
                "Windows.UI.Core.CoreWindow.DesktopWindowXamlSource")return true;
            bool taskbar=name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
            // A transparent, click-through decoration must not punch a
            // full-screen hole in the desktop replacement.
            if(!taskbar && (GetStyle(hwnd,-20).ToInt64()&0x80020)==0x80020)return true;
            if(!taskbar && BoundsOf(hwnd,9,out var frame,16)==0)r=frame;
            if(r.Right>r.Left && r.Bottom>r.Top)stack.Add(new(r.Frame,taskbar));
            return stack.Count<=256;
        }
        if(!EnumWindows(Visit,0))throw new InvalidOperationException("无法计算录制窗口的可见区域。");
    }

    public Task<byte[]> Backdrop(FrameRect region,CaptureSize canvas)=>DesktopWallpaper.Image(Bounds,region,canvas);
}
