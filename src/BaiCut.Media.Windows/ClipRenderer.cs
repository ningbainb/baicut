using System.Diagnostics;
using System.Globalization;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

public enum ClipEffect { Zoom, PushIn, FollowClicks, Speed, Freeze, Mirror, Blur, Mask, Desaturate, Fade, Rotate, Spotlight, Perspective, Move3D, Beauty, ClickHalo, Pointer }
public sealed record ClipAdjustment(ClipEffect Effect, double X = .5, double Y = .5, double Zoom = 1.7,
    double Rate = 1, double Width = .28, double Height = .16, long Cursor = 0, IReadOnlyList<MotionPoint>? Points = null,
    IReadOnlyList<PointerSample>? Path = null, int PointerStyle = 0, int PointerSize = 100, bool Smooth = true, bool Rings = true, bool Flip = false);

/// <summary>Only selected ranges go through the optional offline processor. Playback never launches a process.</summary>
public static class ClipRenderer
{
    private sealed class Fraction(IProgress<double> receiver) : IProgress<double>
    {
        public void Report(double value) => receiver.Report(value * .45);
    }

    internal static readonly string? Tool = FindTool();
    public static bool Available => Tool != null;
    public static bool VendorToolsAvailable => Tool is { } path &&
        File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "ffprobe.exe"));

    private static string? FindTool()
    {
        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            var dir = path.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(dir) || dir.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            var exe = Path.Combine(dir, "ffmpeg.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    private static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    // Use a balanced tree so finding the active focus area takes logarithmic work per frame.
    private static string Branch(IReadOnlyList<FocusWindow> steps, int lo, int hi, Func<FocusWindow, string> value)
    {
        if (lo == hi) return value(steps[lo]);
        int mid = (lo + hi) / 2;
        return $"if(lt(in,{steps[mid + 1].Begin}),{Branch(steps, lo, mid, value)},{Branch(steps, mid + 1, hi, value)})";
    }

    private static string Filter(int w, int h, int fps, EditClip clip, ClipAdjustment job)
    {
        double seconds = clip.Length / 90000d;
        int Even(double value) => (int)Math.Round(value / 2) * 2;
        string Focus(string z, string x, string y) =>
            $"fps={fps},format=yuv444p,zoompan=z='{z}':x='clip(iw*{x}-iw/zoom/2,0,iw-iw/zoom)':" +
            $"y='clip(ih*{y}-ih/zoom/2,0,ih-ih/zoom)':d=1:s={w}x{h}:fps={fps}";
        string amount = N(job.Zoom - 1);
        switch (job.Effect)
        {
            case ClipEffect.Zoom:
                int cw = Math.Clamp(Even(w / job.Zoom), 2, w), ch = Math.Clamp(Even(h / job.Zoom), 2, h);
                int left = Math.Clamp(Even(w * job.X - cw / 2d), 0, w - cw);
                int top = Math.Clamp(Even(h * job.Y - ch / 2d), 0, h - ch);
                return $"crop={cw}:{ch}:{left}:{top},scale={w}:{h}:flags=lanczos";
            case ClipEffect.PushIn:
                var reach = N(Math.Max(1, Math.Min(1.25, seconds * .85) * fps));
                return Focus($"1+{amount}*(0.5-0.5*cos(PI*min(1,in/{reach})))", N(job.X), N(job.Y));
            case ClipEffect.FollowClicks:
                var steps = MotionPlan.Build(job.Points ?? [], clip.Start, clip.Length, fps);
                if (steps.Count == 0) throw new InvalidOperationException("片段内没有可用点击位置。");
                if (steps.Count > 2000) throw new InvalidOperationException("请先分段，再应用点击缩放。");
                string curves = Branch(steps, 0, steps.Count - 1, step =>
                    $"(0.5-0.5*cos(PI*clip(min(in-{step.Begin},{step.End}-in)/{step.Ramp},0,1)))");
                return Focus($"1+{amount}*{curves}", Branch(steps, 0, steps.Count - 1, a => N(a.X)),
                    Branch(steps, 0, steps.Count - 1, a => N(a.Y)));
            case ClipEffect.Speed:
                return $"setpts=(PTS-STARTPTS)/{N(job.Rate)},fps={fps}";
            case ClipEffect.Freeze:
                return $"trim=end_frame=1,setpts=PTS-STARTPTS,tpad=stop_mode=clone:stop_duration=2.2,fps={fps},trim=duration=2";
            case ClipEffect.Mirror: return "hflip";
            case ClipEffect.Rotate: return "transpose=clock";
            case ClipEffect.Desaturate: return "hue=s=0";
            case ClipEffect.Fade:
                double fade = Math.Min(.4, seconds / 3);
                return $"fade=in:d={N(fade)},fade=out:st={N(seconds - fade)}:d={N(fade)}";
            case ClipEffect.Move3D:
                string wobble = $"sin(PI*on/{N(Math.Max(1, seconds * fps))})";
                return $"fps={fps},perspective=x0=0:y0=H*0.022*{wobble}:x1=W*(1-0.035*{wobble}):y1=H*0.12*{wobble}:x2=0:y2=H*(1-0.022*{wobble}):x3=W:y3=H*(1-0.09*{wobble}):eval=frame:interpolation=cubic";
            case ClipEffect.Beauty:
                return (job.Flip ? "hflip," : "") + "bilateral=sigmaS=3.5:sigmaR=0.055:planes=1,eq=brightness=0.018:contrast=1.035:saturation=1.04";
            case ClipEffect.Perspective:
                return "perspective=x0=0:y0=0:x1=W:y1=H*0.09:x2=0:y2=H:x3=W:y3=H*0.91:interpolation=cubic";
            case ClipEffect.Spotlight:
            case ClipEffect.Blur:
            case ClipEffect.Mask:
                int bw = Math.Clamp(Even(w * job.Width), 2, w), bh = Math.Clamp(Even(h * job.Height), 2, h);
                int x = Math.Clamp(Even(w * job.X - bw / 2d), 0, w - bw);
                int y = Math.Clamp(Even(h * job.Y - bh / 2d), 0, h - bh);
                if (job.Effect == ClipEffect.Mask) return $"drawbox=x={x}:y={y}:w={bw}:h={bh}:color=black:t=fill";
                if (job.Effect == ClipEffect.Spotlight)
                    return $"split=2[main][tile];[tile]crop={bw}:{bh}:{x}:{y}[light];[main]eq=brightness=-0.20:contrast=0.75[shade];[shade][light]overlay={x}:{y}";
                int radius = Math.Clamp(Math.Min(bw, bh) / 5, 1, 35);
                return $"split=2[main][tile];[tile]crop={bw}:{bh}:{x}:{y},boxblur={radius}:3:0[soft];[main][soft]overlay={x}:{y}";
            default: throw new ArgumentOutOfRangeException(nameof(job));
        }
    }

    public static async Task<string> Render(VideoAsset source, EditClip clip, ClipAdjustment job, string folder,
        IProgress<double>? progress, CancellationToken token,CaptureCodec codec=CaptureCodec.H264)
    {
        if (Tool == null) throw new NotSupportedException("此功能需要在系统 PATH 中提供 FFmpeg。");
        if (job.X is not (>= 0 and <= 1) || job.Y is not (>= 0 and <= 1) || job.Zoom is not (>= 1 and <= 5) ||
            job.Width is not (> 0 and <= 1) || job.Height is not (> 0 and <= 1) || job.Rate is not (>= .5 and <= 2))
            throw new InvalidDataException("无效的画面设置。");
        if (clip.SourceId != source.Id || clip.Start < 0 || clip.Length < 1 || clip.Start > source.Duration - clip.Length)
            throw new InvalidDataException("片段范围无效。");
        token.ThrowIfCancellationRequested();
        int fps = source.Fps > 40 ? 60 : 30;
        bool freeze = job.Effect == ClipEffect.Freeze, speed = job.Effect == ClipEffect.Speed;
        long offset = freeze ? Math.Clamp(job.Cursor, 0, Math.Max(0, clip.Length - 90000 / fps)) : 0;
        double duration = freeze ? 2 : clip.Length / 90000d / (speed ? job.Rate : 1);
        bool pointer = job.Effect is ClipEffect.ClickHalo or ClipEffect.Pointer;
        var directory = Path.GetFullPath(Path.Combine(folder, "BaiCut 衍生素材"));
        Directory.CreateDirectory(directory);
        var key = Guid.NewGuid().ToString("N");
        string final = Path.Combine(directory, $"{job.Effect}-{key}.mp4");
        string temp = Path.Combine(directory, $".{key}.partial.mp4");
        string script = Path.Combine(directory, $".{key}.filter");
        string ink = Path.Combine(directory, $"{key}.ass");
        bool withLens = clip.Regions != null || clip.Spatial != null || clip.Finish != null ||
            clip.Pointer != null && !pointer && job.Effect != ClipEffect.FollowClicks;
        string? cameraInput = null;
        var size = withLens ? CaptureSize.FromSource(source.Width, source.Height, 2160) : new CaptureSize(source.Width & ~1, source.Height & ~1);
        string filters = (pointer ? $"setpts=PTS-STARTPTS,ass={key}.ass" : Filter(size.Width, size.Height, fps, clip, job)) + ",setsar=1";
        try
        {
            // Offline filters work in the displayed coordinate system. Feed them the
            // native camera result, otherwise cursor-free source MP4s lose their lens.
            // Keep the original audio source and the timeline volume. Freeze needs only one frame.
            if (withLens)
            {
                if (freeze)
                {
                    await Task.Run(() => source.Pointer?.For(clip).Prepare(), token);
                    using var frame = await source.Original(clip).GetThumbnailAsync(EditSession.Time(offset), size.Width, size.Height,
                        global::Windows.Media.Editing.VideoFramePrecision.NearestFrame).AsTask(token);
                    string image = Path.Combine(directory, $".{key}.camera.jpg");
                    await using var still = File.Open(image, FileMode.CreateNew, FileAccess.Write);
                    cameraInput = image;
                    await frame.AsStreamForRead().CopyToAsync(still, token);
                }
                else
                {
                    var isolated = new EditSession(new Dictionary<Guid, long> { { source.Id, source.Duration } },
                        [clip with { Volume = 0, Caption = null }], default);
                    cameraInput = await EditorMedia.Export(isolated.Current, new Dictionary<Guid, VideoAsset> { { source.Id, source } },
                        2160, fps, directory, $".{key}.camera", progress == null ? null : new Fraction(progress), token);
                }
            }
            if (pointer) await Task.Run(() => PointerArtwork.Write(ink, source.Width, source.Height, clip, job, token), token);
            if (filters.Length > 18000)
                await File.WriteAllTextAsync(script, filters, new UTF8Encoding(false), token);
            bool recording=CaptureActivity.Active;
            foreach (bool hardware in new[] { true, false })
            {
                if(recording && hardware)continue;
                token.ThrowIfCancellationRequested();
                var args = new ProcessStartInfo(Tool)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    WorkingDirectory = directory
                };
                void Add(params string[] tokens) { foreach (var item in tokens) args.ArgumentList.Add(item); }
                Add("-v", "error", "-nostdin", "-n", "-progress", "pipe:1", "-nostats", "-filter_threads", recording?"1":"4","-threads",recording?"2":"4");
                if (cameraInput != null) Add("-protocol_whitelist", "file,pipe", "-i", cameraInput);
                if (cameraInput == null || !freeze && source.HasAudio)
                    Add("-protocol_whitelist", "file,pipe", "-ss", N((clip.Start + offset) / 90000d),
                        "-t", N((clip.Length - offset) / 90000d), "-i", source.Path);
                Add("-map", "0:v:0");
                if (filters.Length > 18000) Add("-/filter:v", script);
                else Add("-vf", filters);
                if (hardware) Add("-c:v", codec==CaptureCodec.Hevc?"hevc_mf":"h264_mf", "-hw_encoding", "1", "-rate_control", "quality", "-quality", "90", "-pix_fmt", "nv12");
                else Add("-c:v", codec==CaptureCodec.Hevc?"libx265":"libx264", "-threads", recording?"2":"6", "-preset", "veryfast", "-crf", "16", "-pix_fmt", "yuv420p");
                if (!freeze && source.HasAudio)
                {
                    Add("-map", cameraInput == null ? "0:a:0?" : "1:a:0?", "-c:a", "aac", "-b:a", "192k");
                    if (speed) Add("-af", "atempo=" + N(job.Rate));
                }
                else Add("-an");
                Add("-map_metadata", "-1", "-t", N(duration), "-movflags", "+faststart", temp);
                using var process = Process.Start(args) ?? throw new InvalidOperationException("无法启动片段处理器。");
                try { process.PriorityClass=ProcessPriorityClass.BelowNormal; } catch(Exception) { }
                using var stop = token.Register(() => { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } });
                var errors = process.StandardError.ReadToEndAsync();
                while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us))
                        progress?.Report(withLens && !freeze ? 45 + .55 * Math.Clamp(us / 10000d / duration, 0, 99) : Math.Clamp(us / 10000d / duration, 0, 99));
                }
                await process.WaitForExitAsync().ConfigureAwait(false);
                string error = await errors.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (process.ExitCode == 0 && File.Exists(temp) && new FileInfo(temp).Length > 0)
                {
                    File.Move(temp, final);
                    progress?.Report(100);
                    return final;
                }
                File.Delete(temp);
                if (!hardware)
                    throw new InvalidOperationException("片段处理失败。" + error.Trim()[..Math.Min(160, error.Trim().Length)]);
            }
            throw new InvalidOperationException("未生成有效画面。");
        }
        finally
        {
            if (cameraInput != null && File.Exists(cameraInput)) File.Delete(cameraInput);
            if (File.Exists(script)) File.Delete(script);
            if (pointer && File.Exists(ink)) File.Delete(ink);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
