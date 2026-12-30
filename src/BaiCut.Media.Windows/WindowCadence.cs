using System.Collections.Concurrent;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace BaiCut.Media.Windows;

// Diagnostic builds only. Read timestamps from our own synthetic window.
// No desktop, mapped image data, recorded file, audio or cursor.
public static class WindowCadence
{
    public static async Task<string> Measure(nint hwnd, int milliseconds)
    {
        var item = CaptureInterop.ForOwnWindow(hwnd);
        using var device = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0]);
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        using var capture = CaptureInterop.AsDevice(dxgi);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(capture, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100)) session.MinUpdateInterval = TimeSpan.Zero;
        var points = new ConcurrentQueue<double>();
        void OnFrame(Direct3D11CaptureFramePool source, object _)
        {
            try
            {
                using var frame = source.TryGetNextFrame();
                if (frame != null) points.Enqueue(frame.SystemRelativeTime.TotalMilliseconds);
            }
            catch (Exception) { /* A late callback can race teardown. */ }
        }
        pool.FrameArrived += OnFrame;
        try { session.StartCapture(); await Task.Delay(milliseconds); }
        finally { pool.FrameArrived -= OnFrame; }
        var times = points.ToArray();
        if (times.Length < 2) return "No frame timestamps";
        var intervals = times.Skip(1).Select((t,i)=>t-times[i]).Order().ToArray();
        return FormattableString.Invariant($"Brand WGC: {times.Length} frames in {times[^1]-times[0]:0.0} ms, avg {(times.Length-1)*1000 / (times[^1]-times[0]):0.00} fps, median {intervals[intervals.Length / 2]:0.00} ms, p95 {intervals[(int)(intervals.Length*.95)]:0.00} ms, max {intervals[^1]:0.00} ms");
    }
}
