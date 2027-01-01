using BaiCut.Core;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using BaiCut.Media.Windows;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace BaiCut.Probe;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args is ["--packet-export",var muxFolder,"hevc" or "h264"])
            return ExportChecks.PacketCuts(Path.GetFullPath(muxFolder),args[2]=="hevc"?ExportCodec.Hevc:ExportCodec.H264).GetAwaiter().GetResult();
        if(args is ["--layers-export",var path,var resolution,var variant] && int.TryParse(resolution,out int size))
            return ExportChecks.Layers(Path.GetFullPath(path),size,variant).GetAwaiter().GetResult();
        if(args is ["--compare-export",var folder])return ExportChecks.Run(Path.GetFullPath(folder)).GetAwaiter().GetResult();
        if(args is ["--verify-live-preview","camera" or "microphone"])return InputChecks.Run(args[1]);
        if (args.Length is 3 or 4 && args[0] is "--endurance" or "--endurance-hevc" && int.TryParse(args[1], out int duration))
        {
            int lines=1080;
            if(args.Length==4 && !int.TryParse(args[3],out lines))return 2;
            return EnduranceChecks.Run(Path.GetFullPath(args[2]),duration,args[0]=="--endurance-hevc",lines);
        }
        if (args.Length == 2 && args[0] == "--follow")
        {
            try { return FollowChecks.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult(); }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args.Length == 2 && args[0] == "--studio")
            return StudioChecks.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();
        if(args is ["--self-audio"])return SessionChecks.SelfAudio();
        if (args.Length == 2 && args[0] == "--mask")
            return SessionChecks.Mask(Path.GetFullPath(args[1]));
        if (args.Length == 2 && args[0] == "--fixture")
            return SessionChecks.ShowFixture(Path.GetFullPath(args[1]));
        if (args.Length == 2 && args[0] == "--exercise")
            return SessionChecks.Run(Path.GetFullPath(args[1]));
        if (args.Length != 5 || args[0] is not ("--synthetic" or "--hevc" or "--hevc-compact") ||
            !int.TryParse(args[1], out int seconds) || seconds is < 2 or > 120 ||
            !int.TryParse(args[2], out int height) || height is not (1080 or 1440 or 2160) ||
            !int.TryParse(args[3], out int fps) || fps is not (30 or 60) ||
            !Path.GetExtension(args[4]).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Usage: BaiCut.Probe --synthetic <2..120 seconds> <1080|1440|2160> <30|60> <new.mp4>");
            return 2;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var pattern = new TestPattern(height * 16 / 9, height);
        int exit = 1;
        pattern.Shown += async (_, _) =>
        {
            try
            {
                pattern.PrepareWindow();
                nint window = pattern.Handle;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds + 25));
                var drawing = Task.Run(() => pattern.Draw(window, fps, timeout.Token));
                using var process = Process.GetCurrentProcess();
                var cpuStart = process.TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                CaptureReport capture;
                try
                {
                    var recording = Task.Run(() => WindowCapture.Measure(
                        window, TimeSpan.FromSeconds(seconds), fps, Path.GetFullPath(args[4]), timeout.Token,
                        CaptureEncoding.Plan(args[0]=="--synthetic"?CaptureCodec.H264:CaptureCodec.Hevc,false,args[0]=="--hevc-compact")));
                    if (await Task.WhenAny(drawing, recording) == drawing)
                        await drawing;
                    capture = await recording;
                }
                finally
                {
                    await timeout.CancelAsync();
                    await drawing;
                }
                var elapsed = clock.Elapsed;
                process.Refresh();
                double cpu = (process.TotalProcessorTime - cpuStart).TotalSeconds / elapsed.TotalSeconds;
                var result = new
                {
                    capture,
                    displayHz = pattern.RefreshRate,
                    sourcePresents = pattern.Presents,
                    wallSeconds = Math.Round(elapsed.TotalSeconds, 3),
                    processCpuPercent = Math.Round(100 * cpu / Environment.ProcessorCount, 2),
                    peakWorkingSetMiB = Math.Round(process.PeakWorkingSet64 / 1048576.0, 1)
                };
                Console.WriteLine(JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
                exit = 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            finally { pattern.Close(); }
        };
        Application.Run(pattern);
        return exit;
    }
}

/// <summary>Opaque, non-activating Direct3D source. No external HWND or desktop is accepted.</summary>
internal sealed class TestPattern : Form
{
    private readonly int _width, _height;
    private readonly Screen _screen;
    public int RefreshRate { get; private set; }
    public int Presents { get; private set; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(nint dc, int index);

    public TestPattern(int width, int height)
    {
        (_width, _height) = (width, height);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        MaximumSize = new System.Drawing.Size(width, height);
        ClientSize = MaximumSize;
        _screen = Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).First();
        Location = new Point(_screen.Bounds.Left - width + 2, _screen.Bounds.Top - height + 2);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
    }

    protected override bool ShowWithoutActivation => true;

    internal void DestroyTestWindow() => DestroyHandle();

    public void PrepareWindow()
    {
        // Avoid the default track-size clamp on small displays. Only a 2 x 2 corner needs to intersect.
        const uint noActivate = 0x10, noSendChanging = 0x0400;
        if (!SetWindowPos(Handle, 1, _screen.Bounds.Left - _width + 2, _screen.Bounds.Top - _height + 2,
                _width, _height, noActivate | noSendChanging))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (ClientSize.Width != _width || ClientSize.Height != _height)
            throw new InvalidOperationException($"Windows limited the test source to {ClientSize.Width}x{ClientSize.Height}.");
        using var graphics = CreateGraphics();
        var dc = graphics.GetHdc();
        try { RefreshRate = GetDeviceCaps(dc, 116); } // VREFRESH
        finally { graphics.ReleaseHdc(dc); }
    }

    public void Draw(nint window, int fps, CancellationToken token, PresentTrace? trace=null)
    {
        using var device = D3D11.D3D11CreateDevice(DriverType.Hardware,
            DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0]);
        using var baseContext = device.ImmediateContext;
        using var context = baseContext.QueryInterface<ID3D11DeviceContext1>();
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        using var chain = factory.CreateSwapChainForHwnd(device, window, new SwapChainDescription1((uint)_width, (uint)_height));
        using var buffer = chain.GetBuffer<ID3D11Texture2D>(0);
        using var target = device.CreateRenderTargetView(buffer);
        var clock = Stopwatch.StartNew();
        Span<RawRect> rect = stackalloc RawRect[1];
        int phase = 0;
        while (!token.IsCancellationRequested)
        {
            int x = (int)(_width * (0.42 + 0.32 * Math.Sin(clock.Elapsed.TotalSeconds * Math.PI)));
            context.ClearRenderTargetView(target, new Color4(0.08f, 0.12f, 0.21f, 1f));
            rect[0] = new RawRect(0, _height / 2, _width, _height);
            context.ClearView(target, new Color4(0.22f, 0.39f, 0.90f, 1f), rect);
            rect[0] = new RawRect(x, 0, x + _width / 6, _height);
            context.ClearView(target, new Color4(0.24f, 0.88f, 0.81f, 1f), rect);
            rect[0] = new RawRect(x, _height / 4, x + _width / 18, _height * 3 / 4);
            context.ClearView(target, new Color4(1f, 1f, 1f, 1f), rect);
            // Distribute non-integral refresh ratios. One DXGI present can wait at most 4 refreshes.
            phase += Math.Max(RefreshRate, fps);
            int intervals = phase / fps;
            phase %= fps;
            long submitting=trace==null?0:RecordingSession.Now;
            chain.Present((uint)Math.Min(intervals, 4)).CheckError();
            trace?.Presented(submitting,chain);
            if (intervals > 4)
            {
                using var display = chain.GetContainingOutput();
                for (int i = 4; i < intervals; i++) display.WaitForVBlank();
            }
            Presents++;
        }
    }
}
