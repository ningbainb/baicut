using System.Runtime.InteropServices;
using Windows.Graphics.Capture;

namespace BaiCut.Media.Windows;

/// <summary>An explicit, validated choice. A stale HWND or monitor must never silently select another display.</summary>
public sealed class RecordingTarget
{
    internal GraphicsCaptureItem Item { get; }
    public string Label { get; }
    public bool IsDisplay { get; }
    internal nint Monitor { get; private init; }
    internal uint ProcessId { get; private init; }
    public int Width => Item.Size.Width;
    public int Height => Item.Size.Height;

    private RecordingTarget(GraphicsCaptureItem item, string label, bool display)
    {
        Item = item ?? throw new InvalidOperationException("所选画面不可用，请重新选择。");
        Label = label;
        IsDisplay = display;
    }

    public static RecordingTarget Window(nint handle, uint processId, string label)
    {
        if (handle == 0 || processId == 0 || GetWindowThreadProcessId(handle, out var owner) == 0 || owner != processId)
            throw new InvalidOperationException("窗口已关闭或已更换，请重新选择。");
        if (IsIconic(handle)) throw new InvalidOperationException("请先还原要录制的窗口。");
        return new(CaptureInterop.ForWindow(handle), label, false){ProcessId=processId};
    }

    public static RecordingTarget Display(nint monitor, string label)
    {
        if (monitor == 0) throw new ArgumentException("未找到所选显示器。", nameof(monitor));
        return new(CaptureInterop.ForMonitor(monitor), label, true){Monitor=monitor};
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint owner);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint handle);
}
