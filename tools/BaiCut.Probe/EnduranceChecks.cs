using System.Diagnostics;
using BaiCut.Core;
using System.Text.Json;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

// Exercise the exact desktop RecordingSession with a private, non-activating D3D source.
// Intentionally no selectable window, monitor, hardware audio input or pointer.
internal static class EnduranceChecks
{
    private sealed record Sample(double Second, double WorkingMiB, double PrivateMiB, double ManagedMiB, double Cpu, long Drops, int Handles,double MaxSourceGapMs);

    public static int Run(string folder, int seconds,bool hevc,int height=1080,bool prores=false)
    {
        if (!Directory.Exists(folder) || !Guid.TryParseExact(Path.GetFileName(folder), "N", out _) ||
            height is not (1080 or 2160) || seconds is < 5 or > 3600 || Directory.EnumerateFiles(folder, "*.mp4").Any()) return 2;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var source = new TestPattern(height*16/9,height) { Text = "BaiCut endurance pattern" };
        int exit = 1;
        source.Shown += async (_, _) =>
        {
            try
            {
                source.PrepareWindow();
                nint hwnd = source.Handle;
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds + 60));
                var timeline=new PresentTrace(seconds);
                var drawing = Task.Run(() => source.Draw(hwnd, prores?30:60, deadline.Token, timeline.Presented));
                using var process = Process.GetCurrentProcess();
                var watch = Stopwatch.StartNew();
                var cpuStart = process.TotalProcessorTime;
                double Cpu() => Math.Round(100 * (process.TotalProcessorTime - cpuStart).TotalSeconds /
                    Math.Max(.001, watch.Elapsed.TotalSeconds) / Environment.ProcessorCount, 3);
                var seen = new List<Sample>();
                var recording = new RecordingSession(RecordingTarget.Window(hwnd, (uint)Environment.ProcessId, "BaiCut test window"),
                    new RecordingOptions(folder,prores?30:60,height,false)
                    {
                        GapHistory=1024,GapThreshold=TimeSpan.TicksPerSecond/40,
                        Codec=prores?CaptureCodec.ProRes422:hevc?CaptureCodec.Hevc:CaptureCodec.H264,
                        TestSignal=prores?static (offset,data)=>
                        {
                            for(int i=0;i<data.Length/2;i++)data[i*2]=data[i*2+1]=(short)((i+offset)%24000<2400?
                                2800*Math.Sin((i+offset)*Math.Tau*440/48000):0);
                        }:null
                    });
                var result = recording.RunAsync();
                try
                {
                    using var log = new StreamWriter(Path.Combine(folder, "samples.jsonl")) { AutoFlush = true };
                    while (!result.IsCompleted && !recording.IsLive)
                        await Task.Delay(16, deadline.Token);
                    while (!result.IsCompleted && !recording.Stopping)
                    {
                        if (drawing.IsCompleted) { await drawing; throw new InvalidOperationException("Target closed too early."); }
                        process.Refresh();
                        double time = recording.Elapsed.TotalSeconds;
                        static double MiB(long bytes) => Math.Round(bytes / 1048576d, 2);
                        var sample = new Sample(Math.Round(time, 3), MiB(process.WorkingSet64), MiB(process.PrivateMemorySize64),
                            MiB(GC.GetTotalMemory(false)), Cpu(), recording.Dropped, process.HandleCount,recording.LongestSourceGapMs);
                        seen.Add(sample);
                        await log.WriteLineAsync(JsonSerializer.Serialize(sample, JsonSerializerOptions.Web));
                        if (time >= seconds || File.Exists(Path.Combine(folder, "stop"))) break;
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(1, seconds - time)), deadline.Token);
                    }
                }
                finally
                {
                    recording.Stop();
                    await deadline.CancelAsync();
                    await drawing;
                }

                var clip = await result.WaitAsync(TimeSpan.FromSeconds(30));
                process.Refresh();
                static double? Mid(IEnumerable<double> values)
                {
                    var array = values.Order().ToArray();
                    return array.Length == 0 ? null : Math.Round((array[(array.Length - 1) / 2] + array[array.Length / 2]) / 2, 3);
                }
                var early = seen.Where(p => p.Second >= 60 && p.Second < 360).ToArray();
                var late = seen.Where(p => p.Second >= seconds - 300).ToArray();
                double? first = seconds >= 660 ? Mid(early.Select(s => s.WorkingMiB)) : null;
                double? last = seconds >= 660 ? Mid(late.Select(s => s.WorkingMiB)) : null;
                var intervals=recording.Gaps.Snapshot();
                var stats = new
                {
                    codec=clip.Encoding.Label,
                    targetSeconds = seconds,
                    captureSeconds = Math.Round(clip.Duration.TotalSeconds, 6),
                    clip.Adapter,
                    clip.Size.Width,
                    clip.Size.Height,
                    clip.Audio,
                    clip.Received,
                    clip.Submitted,
                    clip.Dropped,clip.PoolDrops,clip.QueueDrops,clip.MaskDrops,clip.MaxBuffered,
                    clip.Skipped,
                    clip.Resizes,
                    clip.Warning,
                    clip.MaxArrivalGapMs,
                    clip.MaxConvertMs,
                    clip.MaxWriteMs,
                    clip.MaxSourceGapMs,clip.SourceGaps,clip.ArrivalGaps,
                    clip.SlowConversions,clip.SlowWrites,clip.RecoveredUpdates,
                    displayHz = source.RefreshRate,
                    sourcePresents = source.Presents, readableStatistics=timeline.Readable,
                    // Join the export's diagnostic cut times on one monotonic clock.
                    originTicks=recording.Gaps.Origin,
                    gapEvidence = intervals.Where(g=>g.GapMs>50).Select(timeline.Match).ToArray(),
                    shorterGaps = intervals.Where(g=>g.GapMs<=50).Select(g=>new[]{g.EndPts,g.Interval}).ToArray(),
                    recording.EarlyMisses, recording.Polls, recording.PolledFrames, recording.LatePolls,
                    averageCpu = Cpu(),
                    peakWorkingMiB = Math.Round(process.PeakWorkingSet64 / 1048576d, 2),
                    earlyMedianMiB = first,
                    lastMedianMiB = last,
                    deltaMiB = last.HasValue && first.HasValue ? (double?)Math.Round(last.Value - first.Value, 3) : null,
                    firstHandles = early.FirstOrDefault()?.Handles,
                    lastHandles = late.LastOrDefault()?.Handles,
                    peakPrivateMiB = seen.Max(s => s.PrivateMiB),
                    peakManagedMiB = seen.Max(s => s.ManagedMiB)
                };
                await File.WriteAllTextAsync(Path.Combine(folder, "capture.json"), JsonSerializer.Serialize(stats, JsonSerializerOptions.Web));
                exit = clip.Warning == null && Math.Abs(clip.Duration.TotalSeconds - seconds) < .5 ? 0 : 1;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { source.Close(); }
        };
        Application.Run(source);
        return exit;
    }
}
