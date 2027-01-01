using BaiCut.Core;
using System.Collections.Concurrent;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace BaiCut.Media.Windows;

public sealed record CaptureReport(
    string Adapter, int Width, int Height, int FramesReceived, int SamplesSubmitted,
    int PoolDrops, int QueueDrops, int TimestampRejects, double IntervalP95Ms, double IntervalP99Ms, double LongestIntervalMs);

/// <summary>Fixed-size SDR feasibility test. Run on a worker, with a window owned by this process.</summary>
public static class WindowCapture
{
    public static CaptureReport Measure(
        nint window, TimeSpan duration, int fps, string destination, CancellationToken token, CaptureEncoding encoding=default)
    {
        if (duration < TimeSpan.FromSeconds(2) || duration > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        if (!GraphicsCaptureSession.IsSupported())
            throw new PlatformNotSupportedException("Windows Graphics Capture is unavailable.");

        var target = CaptureInterop.ForOwnWindow(window);
        var size = target.Size;
        uint width = checked((uint)size.Width);
        uint height = checked((uint)size.Height);
        using var device = D3D11.D3D11CreateDevice(DriverType.Hardware,
            DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, [FeatureLevel.Level_11_0]);
        using var context = device.ImmediateContext;
        using var guard = context.QueryInterface<ID3D11Multithread>();
        guard.SetMultithreadProtected(true);
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgi.GetAdapter();
        using var captureDevice = CaptureInterop.AsDevice(dxgi);
        using var converter = new Nv12Converter(device, context, width, height, (uint)fps);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
        using var session = pool.CreateCaptureSession(target);
        session.IsCursorCaptureEnabled = false;
        // The synthetic window drives cadence. Do not throttle it again at the capture source.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
            session.MinUpdateInterval = TimeSpan.Zero;
        return HardwareVideo.Record(device, width, height, (uint)fps, destination, encoding, (allocator, write) =>
        {
            var pump = new FramePump(converter, allocator, target.Size, duration);
            return pump.Run(pool, session, write, adapter.Description.Description, token);
        });
    }

    private sealed class FramePump(Nv12Converter converter, IMFVideoSampleAllocatorEx allocator,
        global::Windows.Graphics.SizeInt32 size, TimeSpan duration)
    {
        private readonly object _gate = new();
        private readonly BlockingCollection<IMFSample> _ready = new(6);
        private readonly List<double> _intervals = [];
        private TimeSpan? _origin;
        private TimeSpan? _last;
        private Exception? _error;
        private int _received, _submitted, _poolDrops, _queueDrops, _timestampRejects;
        private bool _stopped;

        private void OnFrameArrived(Direct3D11CaptureFramePool pool, object _)
        {
            lock (_gate)
            {
                if (_stopped) return;
                try
                {
                    using var frame = pool.TryGetNextFrame();
                    if (frame is null) return;
                    if (frame.ContentSize.Width != size.Width || frame.ContentSize.Height != size.Height)
                        throw new InvalidOperationException("The fixed-size test window changed size.");
                    _origin ??= frame.SystemRelativeTime;
                    var pts = frame.SystemRelativeTime - _origin.Value;
                    if (pts >= duration) { Finish(); return; }
                    _received++;
                    if (pts <= _last) { _timestampRejects++; return; }
                    if (_last.HasValue) _intervals.Add((pts - _last.Value).TotalMilliseconds);
                    _last = pts;

                    IMFSample? sample;
                    try { sample = allocator.AllocateSample(); }
                    catch (SharpGen.Runtime.SharpGenException e)
                        when (e.ResultCode == Vortice.MediaFoundation.ResultCode.SampleallocatorEmpty)
                    {
                        _poolDrops++;
                        return;
                    }

                    try
                    {
                        using var texture = CaptureInterop.GetTexture(frame.Surface);
                        converter.Convert(texture, sample);
                        sample.SampleTime = pts.Ticks;
                        if (_ready.TryAdd(sample)) sample = null; // ownership moves to the writer
                        else _queueDrops++;
                    }
                    finally { sample?.Dispose(); }
                }
                catch (Exception error) { Finish(error); }
            }
        }

        private void Finish(Exception? error = null)
        {
            lock (_gate)
            {
                _error ??= error;
                if (_stopped) return;
                _stopped = true;
                _ready.CompleteAdding();
            }
        }

        internal CaptureReport Run(Direct3D11CaptureFramePool pool, GraphicsCaptureSession session,
            Action<IMFSample> write, string adapter, CancellationToken token)
        {
            IMFSample? pending = null;
            pool.FrameArrived += OnFrameArrived;
            try
            {
                session.StartCapture();
                while (_ready.TryTake(out var next, 5000, token))
                {
                    var previous = pending;
                    pending = next;
                    if (previous is not null) Submit(previous, next.SampleTime, write);
                }
                if (_error is not null) throw new InvalidOperationException("Capture failed.", _error);
                if (!_ready.IsCompleted)
                    throw new TimeoutException($"No capture frame in 5 seconds. Received {_received}, submitted {_submitted}.");
                if (pending is null || _intervals.Count == 0) throw new InvalidOperationException("Missing video frames.");
                var last = pending;
                pending = null;
                Submit(last, duration.Ticks, write);
                _intervals.Sort();
                double Percentile(double q) => Math.Round(_intervals[(int)Math.Ceiling(_intervals.Count * q) - 1], 3);
                return new CaptureReport(adapter, size.Width, size.Height, _received, _submitted,
                    _poolDrops, _queueDrops, _timestampRejects, Percentile(0.95), Percentile(0.99), Percentile(1));
            }
            finally
            {
                Finish();
                pool.FrameArrived -= OnFrameArrived;
                pending?.Dispose();
                while (_ready.TryTake(out var unused)) unused.Dispose();
                _ready.Dispose();
            }
        }

        // The next timestamp closes the previous sample, including real VFR gaps.
        private void Submit(IMFSample sample, long end, Action<IMFSample> write)
        {
            using (sample)
            {
                sample.SampleDuration = end - sample.SampleTime;
                write(sample);
                _submitted++;
            }
        }
    }
}
