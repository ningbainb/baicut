using BaiCut.Core;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.UI;

namespace BaiCut.Media.Windows;

public sealed class VideoAsset
{
    internal MediaClip Source { get; }
    public Guid Id { get; }
    public string Path { get; }
    public int Width { get; }
    public int Height { get; }
    public double Fps { get; }
    public long Duration { get; }
    public bool HasAudio => Source.EmbeddedAudioTracks.Count > 0;

    private VideoAsset(Guid id, string path, MediaClip source)
    {
        Id = id;
        Path = path;
        Source = source;
        var props = source.GetVideoEncodingProperties();
        Width = (int)props.Width;
        Height = (int)props.Height;
        Fps = props.FrameRate.Denominator > 0 ? (double)props.FrameRate.Numerator / props.FrameRate.Denominator : 30;
        Duration = EditSession.Ticks(source.OriginalDuration);
        if (Width < 2 || Height < 2 || Duration < 1) throw new InvalidDataException("未找到可用的视频画面。");
    }

    public static async Task<VideoAsset> Load(string path, Guid? id = null)
    {
        var input = await StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath(path));
        var source = await MediaClip.CreateFromFileAsync(input);
        return new(id ?? Guid.NewGuid(), input.Path, source);
    }

    internal MediaClip Extract(EditClip edit)
    {
        var result = Source.Clone();
        var begin = EditSession.Time(edit.Start);
        var end = edit.Start + edit.Length == Duration ? result.OriginalDuration : EditSession.Time(edit.Start + edit.Length);
        result.TrimTimeFromStart = begin;
        result.TrimTimeFromEnd = result.OriginalDuration - end;
        result.Volume = edit.Volume;
        return result;
    }

    public MediaComposition Original()
    {
        var view = new MediaComposition();
        view.Clips.Add(Source.Clone());
        return view;
    }
}

public static class EditorMedia
{
    public static readonly (uint Start, uint End)[] Swatches =
    [
        (0x141720, 0x141720), (0x395CE0, 0x64DDE2), (0x5645AD, 0xF0A9CE), (0xFFB267, 0xF16D83),
        (0x0A5958, 0x8CDCB5), (0x111D43, 0x586AC5), (0xD4DCE7, 0xF8FAFF), (0xFFFFFF, 0xFFFFFF)
    ];

    public static CaptureSize Size(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files, int resolution)
    {
        var source = files[edit.Clips[0].SourceId];
        return edit.Look.Output(source.Width, source.Height, resolution);
    }

    public static MediaComposition Plain(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files)
    {
        var sequence = new MediaComposition();
        foreach (var cut in edit.Clips) sequence.Clips.Add(files[cut.SourceId].Extract(cut));
        return sequence;
    }

    public static async Task<MediaComposition> Compose(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files, CaptureSize size)
    {
        bool overlay = edit.Look.Padding > 0 || edit.Clips.Any(clip =>
        {
            var a = files[clip.SourceId];
            return Math.Abs((double)a.Width / a.Height - (double)size.Width / size.Height) > .002;
        });
        if (!overlay) return Plain(edit, files);
        var sequence = new MediaComposition();
        var layer = new MediaOverlayLayer();
        TimeSpan delay = TimeSpan.Zero;
        foreach (var cut in edit.Clips)
        {
            var source = files[cut.SourceId];
            var clip = source.Extract(cut);
            var rect = edit.Look.Frame(size, source.Width, source.Height);
            var track = new MediaOverlay(clip, new Rect(rect.X, rect.Y, rect.Width, rect.Height), 1)
            {
                AudioEnabled = source.HasAudio,
                Delay = delay
            };
            layer.Overlays.Add(track);
            delay += clip.TrimmedDuration;
        }
        sequence.Clips.Add(await Backdrop(size, edit.Look.Background, delay));
        sequence.OverlayLayers.Add(layer);
        return sequence;
    }

    private static async Task<MediaClip> Backdrop(CaptureSize size, int index, TimeSpan duration)
    {
        var (a, b) = Swatches[index];
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut", "CanvasCache");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{size.Width}x{size.Height}-{a:X6}-{b:X6}.png");
        if (!File.Exists(path))
        {
            string tmp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");
            try
            {
                byte[] pixels = await Task.Run(() => Ramp(size.Width, size.Height, a, b));
                using (var stream = File.Open(tmp, FileMode.CreateNew, FileAccess.ReadWrite))
                using (var random = stream.AsRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, random);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)size.Width, (uint)size.Height, 96, 96, pixels);
                    await encoder.FlushAsync();
                }
                try { File.Move(tmp, path, false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        return await MediaClip.CreateFromImageFileAsync(await StorageFile.GetFileFromPathAsync(path), duration);
    }

    private static byte[] Ramp(int w, int h, uint a, uint b)
    {
        var pixels = new byte[checked(w * h * 4)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float f = .5f * (x / (w - 1f) + y / (h - 1f));
                int i = (y * w + x) * 4;
                for (int channel = 0; channel < 3; channel++)
                {
                    int p = (int)(a >> (8 * channel)) & 255, q = (int)(b >> (8 * channel)) & 255;
                    pixels[i + channel] = (byte)MathF.Round(p + (q - p) * f);
                }
                pixels[i + 3] = 255;
            }
        return pixels;
    }

    public static async Task<string> Export(EditSnapshot edit, IReadOnlyDictionary<Guid, VideoAsset> files,
        int resolution, int fps, string directory, string title, IProgress<double>? progress, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);
        token.ThrowIfCancellationRequested();
        var size = Size(edit, files, resolution);
        var sequence = await Compose(edit, files, size);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video.Width = (uint)size.Width;
        profile.Video.Height = (uint)size.Height;
        profile.Video.FrameRate.Numerator = (uint)fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.PixelAspectRatio.Numerator = 1;
        profile.Video.PixelAspectRatio.Denominator = 1;
        profile.Video.Bitrate = (uint)Math.Clamp((long)size.Width * size.Height * fps / 9, 1_500_000L, 56_000_000L);
        if (!edit.Clips.Any(c => files[c.SourceId].HasAudio)) profile.Audio = null;
        Directory.CreateDirectory(directory);
        string tmp = Path.Combine(directory, $".baicut-{Guid.NewGuid():N}.partial.mp4");
        title = string.Concat(title.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        if (title.Length > 100) title = title[..100];
        if (title.Length == 0) title = "BaiCut";
        var cueAssets = new List<string>();
        try
        {
            await CaptionRenderer.Attach(sequence, edit, size, cueAssets, token);
            using (File.Open(tmp, FileMode.CreateNew)) { }
            var target = await StorageFile.GetFileFromPathAsync(tmp);
            var render = sequence.RenderToFileAsync(target, MediaTrimmingPreference.Precise, profile);
            var outcome = await render.AsTask(token, progress);
            if (outcome != TranscodeFailureReason.None) throw new InvalidOperationException($"无法完成视频编码，原因 {outcome}。");
            if (new FileInfo(tmp).Length < 256) throw new IOException("导出文件内容无效。");
            token.ThrowIfCancellationRequested();
            for (int n = 1; n <= 999; n++)
            {
                var output = Path.Combine(directory, title + (n == 1 ? "" : $" ({n})") + ".mp4");
                try { File.Move(tmp, output, false); return output; }
                catch (IOException) when (File.Exists(output)) { }
            }
            throw new IOException("目录下已有过多同名文件，请换一个名称。");
        }
        finally
        {
            foreach (string cue in cueAssets)
            {
                try { File.Delete(cue); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
