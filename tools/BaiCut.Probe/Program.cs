using BaiCut.Core;
using System.Diagnostics;
using System.Text.Json;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args is ["--camera-movie",var cameraFolder])
            return CameraMovieChecks.Run(Path.GetFullPath(cameraFolder)).GetAwaiter().GetResult();
        if(args is ["--portrait-motion",var sequence])
            return PortraitMotionChecks.Run(Path.GetFullPath(sequence));
        if(args is ["--packet-export",var muxFolder,"hevc" or "h264"])
            return ExportChecks.PacketCuts(Path.GetFullPath(muxFolder),args[2]=="hevc"?ExportCodec.Hevc:ExportCodec.H264).GetAwaiter().GetResult();
        if(args is ["--layers-export",var path,var resolution,var variant] && int.TryParse(resolution,out int size))
            return ExportChecks.Layers(Path.GetFullPath(path),size,variant).GetAwaiter().GetResult();
        if(args is ["--compare-export",var folder])return ExportChecks.Run(Path.GetFullPath(folder)).GetAwaiter().GetResult();
        if(args is ["--verify-live-preview","camera" or "microphone"])return InputChecks.Run(args[1]);
        if (args.Length is 3 or 4 && args[0] is "--endurance" or "--endurance-hevc" or "--prores" && int.TryParse(args[1], out int duration))
        {
            int lines=1080;
            if(args.Length==4 && !int.TryParse(args[3],out lines))return 2;
            return EnduranceChecks.Run(Path.GetFullPath(args[2]),duration,args[0]=="--endurance-hevc",lines,args[0]=="--prores");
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
