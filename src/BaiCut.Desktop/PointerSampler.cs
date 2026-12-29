using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

// Sample on the capture clock, independent of UI scheduling. No global mouse hook,
// keyboard events, system-wide timer-period change, or work on WGC's callback.
internal sealed class PointerSampler : IAsyncDisposable
{
    private readonly ManualResetEvent _stop = new(false);
    public Task<PointerHistory> Result { get; }

    internal static PointerSampler Start(RecordingSession capture, SourceChoice source, FrameRect? crop)
    {
        bool left = true, right = true;
        PointerSample? Read()
        {
            if (capture.PointerTime() is not { } now)
            {
                left = right = true;
                return null;
            }
            bool down = Native.PrimaryButtonDown(), other = Native.RightButtonDown();
            bool pressed = down && !left || other && !right;
            left = down; right = other;
            if (!Native.TryCapturePoint(source, crop, out double x, out double y, out var shape))
                return new PointerSample(now, 0, 0, false);
            return new PointerSample(now, x, y, true, pressed, shape);
        }
        return new PointerSampler(Read);
    }

    internal PointerSampler(Func<PointerSample?> sample)
    {
        Result = Task.Factory.StartNew(() => Run(sample), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private PointerHistory Run(Func<PointerSample?> sample)
    {
        var history = new PointerHistory();
        using var timer = new SamplingTimer();
        WaitHandle[] waits = [_stop, timer];
        do
        {
            if (sample() is { } item) history.Observe(item);
        } while (timer.Running ? WaitHandle.WaitAny(waits) == 1 : !_stop.WaitOne(8));
        return history;
    }

    internal void Stop() => _stop.Set();
    public async ValueTask DisposeAsync()
    {
        Stop();
        try { await Result.ConfigureAwait(false); }
        finally { _stop.Dispose(); }
    }

    private sealed class SamplingTimer : WaitHandle
    {
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint callback, nint arg, bool resume);
        internal bool Running { get; }
        public SamplingTimer()
        {
            SafeWaitHandle = CreateWaitableTimerExW(0, 0, 2, 0x100002);
            long due = -80000;
            Running = !SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle, in due, 8, 0, 0, false);
        }
    }
}
