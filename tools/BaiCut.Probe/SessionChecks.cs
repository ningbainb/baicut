using System.Diagnostics;
using System.Text.Json;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

internal static partial class SessionChecks
{
    public static int ShowFixture(string folder)
    {
        if (!Directory.Exists(folder) || !Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) return 2;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var source = new TestPattern(1920, 1080) { Text = "BaiCut Fixture " + Path.GetFileName(folder) };
        int exit = 1;
        source.Shown += async (_, _) =>
        {
            try
            {
                source.PrepareWindow();
                nint handle = source.Handle;
                using var end = new CancellationTokenSource(TimeSpan.FromSeconds(175));
                var drawing = Task.Run(() => source.Draw(handle, 60, end.Token));
                while (!drawing.IsCompleted && !File.Exists(Path.Combine(folder, "done"))) await Task.Delay(125);
                await end.CancelAsync();
                await drawing;
                exit = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { source.Close(); }
        };
        Application.Run(source);
        return exit;
    }

    public static int Run(string folder)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var source = new TestPattern(1280, 720);
        int exit = 1;
        source.Shown += async (_, _) =>
        {
            try
            {
                source.PrepareWindow();
                nint hwnd = source.Handle;
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(55));
                var results = new List<object>();
                for (int index = 0; index < 3; index++)
                {
                    bool audio = index == 1;
                    var settings = new RecordingOptions(folder, index == 0 ? 60 : 30, 720, false)
                    {
                        Crop = index == 0 ? new Core.FrameRect(160, 90, 960, 540) : null,
                        KeepStems = audio,
                        TestSystem = audio ? WriteSystemPulses : null,
                        TestSignal = audio ? WriteTestPulses : null
                    };
                    var target = RecordingTarget.Window(hwnd, (uint)Environment.ProcessId, "BaiCut synthetic fixture");
                    var session = new RecordingSession(target, settings);
                    using var draw = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                    var drawing = Task.Run(() => source.Draw(hwnd, 60, draw.Token));
                    try
                    {
                        var recording = session.RunAsync();
                        while (!session.IsLive && !recording.IsCompleted)
                            await Task.Delay(25, deadline.Token);
                        if (recording.IsCompleted) await recording;
                        var watch = Stopwatch.StartNew();
                        await Task.Delay(550, deadline.Token);
                        if (index == 0)
                        {
                            if (!session.Pause() || session.Pause()) throw new InvalidOperationException("Pause was not exclusive.");
                            var frozen = session.Elapsed;
                            await Task.Delay(800, deadline.Token);
                            if (session.Elapsed != frozen || !session.Resume()) throw new InvalidOperationException("Pause clock drift.");
                        }
                        if (index == 2)
                        {
                            await draw.CancelAsync();
                            await drawing;
                        }
                        await Task.Delay(1350, deadline.Token);
                        if (index == 1)
                        {
                            source.ClientSize = new Size(960, 680);
                            source.Location = new Point(Screen.PrimaryScreen!.Bounds.X - 958, Screen.PrimaryScreen.Bounds.Y - 678);
                            await Task.Delay(750, deadline.Token);
                            source.ClientSize = new Size(1280, 720);
                            source.PrepareWindow();
                            await Task.Delay(450, deadline.Token);
                        }
                        if (index == 2)
                        {
                            // Destroy only the fixture's HWND to exercise the WGC Closed event.
                            source.DestroyTestWindow();
                        }
                        else
                        {
                            session.Stop();
                            session.Stop();
                        }
                        var wall = watch.Elapsed.TotalSeconds;
                        var result = await recording.WaitAsync(TimeSpan.FromSeconds(10));
                        if (index == 1 && result.Resizes < 1) throw new InvalidOperationException("No resize handled.");
                        if (Math.Abs(result.Duration.TotalSeconds - wall + (index == 0 ? .8 : 0)) > .42)
                            throw new InvalidOperationException($"Wall time mismatch {wall} vs {result.Duration}.");
                        if (!File.Exists(result.Path) || result.Audio != audio || result.Size.Width != (settings.Crop?.Width ?? 1280) || result.Size.Height != (settings.Crop?.Height ?? 720))
                            throw new InvalidOperationException("Unexpected result.");
                        results.Add(new
                        {
                            Name = Path.GetFileName(result.Path),
                            ActiveSeconds = result.Duration.TotalSeconds,
                            result.Size.Width,
                            result.Size.Height,
                            result.Audio,
                            result.Received,
                            result.Skipped,
                            result.Dropped,
                            result.Submitted,
                            result.Resizes,
                            result.Warning
                        });
                    }
                    finally
                    {
                        session.Stop();
                        await draw.CancelAsync();
                        await drawing;
                    }
                }
                Console.WriteLine(JsonSerializer.Serialize(results));
                exit = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { Application.ExitThread(); }
        };
        source.Show();
        Application.Run();
        return exit;
    }

    // Short, deterministic synchronization impulses. No speaker or microphone access.
    private static void WriteSystemPulses(long first, short[] samples)
    {
        Array.Clear(samples);
        for (int i = 0; i < samples.Length / 2; i++)
            if ((first + i) % 24000 is >= 3600 and < 3640)
                samples[2 * i] = samples[2 * i + 1] = 1800;
    }

    private static void WriteTestPulses(long first, short[] samples)
    {
        Array.Clear(samples);
        for (int i = 0; i < samples.Length / 2; i++)
            if ((first + i) % 24000 is >= 12000 and < 12030)
                samples[2 * i] = samples[2 * i + 1] = 9000;
    }
}
