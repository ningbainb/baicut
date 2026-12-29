using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Media.Editing;

namespace BaiCut.Probe;

internal static class FollowChecks
{
    public static async Task<int> Run(string directory)
    {
        if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _)) return 2;
        var source = Path.Combine(directory, "screen.mp4");
        var keys = new List<PointerSample>();
        static double Ease(double v)
        {
            v = Math.Clamp(v, 0, 1);
            return v * v * (3 - 2 * v);
        }
        for (int i = 0; i <= 220; i++)
        {
            double t = i / 60d;
            double x = .17 + .22 * Ease((t - .93) / .98) + .44 * Ease((t - 1.91) / .64);
            double y = .28 + .31 * Ease((t - 1.54) / .83) + .09 * Ease((t - 2.88) / .72);
            var shape = i switch { >= 28 and <= 53 => CursorShape.Hand, >= 80 and <= 104 => CursorShape.Text, >= 155 and <= 176 => CursorShape.Cross, _ => CursorShape.Arrow };
            keys.Add(new(i * 1500L, x, y, true, i == 36 || i == 174, shape));
        }
        await using (var writer = File.Open(Path.ChangeExtension(source, ".cursor.json"), FileMode.CreateNew))
            await JsonSerializer.SerializeAsync(writer, new PointerRecording(keys.ToArray(), LensMode.Clicks), JsonSerializerOptions.Web);
        var asset = await VideoAsset.Load(source);
        var files = new Dictionary<Guid, VideoAsset> { { asset.Id, asset } };
        var session = new EditSession(asset.Id, asset.Duration, asset.Pointer?.Default);
        if (session.Selection.Pointer == null) throw new InvalidDataException("Missing pointer track.");
        var plan = asset.Pointer!.For(session.Selection);
        var shot = plan.Shots.Single();
        var frames = new[] { .1, .7, 1.3, 1.8, 2.9, 3.5, 5.4 };
        var control = frames.Select(seconds => new { seconds, pose = plan.At((long)(seconds * 90000)) });
        await File.WriteAllTextAsync(Path.Combine(directory, "frames.json"), JsonSerializer.Serialize(control, JsonSerializerOptions.Web));
        Console.WriteLine($"Trajectory {keys.Count} positions / {plan.Shots.Count} camera window");
        var view = EditorMedia.Plain(session.Current, files);
        foreach (double t in new[] { 1.3, 3.5 })
        {
            using var frame = await view.GetThumbnailAsync(TimeSpan.FromSeconds(t), 640, 360, VideoFramePrecision.NearestFrame);
            await using var preview = File.Create(Path.Combine(directory, $"preview-{(int)(t * 10)}.jpg"));
            await frame.AsStreamForRead().CopyToAsync(preview);
        }
        var watch = Stopwatch.StartNew();
        await EditorMedia.Export(session.Current, files, 720, 60, directory, "follow", null, CancellationToken.None);
        Console.WriteLine($"Follow 720p60 rendered in {watch.Elapsed.TotalSeconds:F2}s");
        if (ClipRenderer.Available && File.Exists(Path.Combine(directory, "verify-filters.flag")))
        {
            var mirror = await ClipRenderer.Render(asset, session.Selection, new(ClipEffect.Mirror), directory, null, CancellationToken.None);
            File.Move(mirror, Path.Combine(directory, "mirror.mp4"));
            var still = await ClipRenderer.Render(asset, session.Selection, new(ClipEffect.Freeze, Cursor: 315000), directory, null, CancellationToken.None);
            File.Move(still, Path.Combine(directory, "freeze.mp4"));
        }
        if (!session.Split(90000) || !session.Trim(90000, 0)) throw new InvalidDataException("Cut failed.");
        var second = asset.Pointer.For(session.Selection);
        if (second.Shots.Single().Click != 174 * 1500L || second.At(12000).Scale != 1 || second.At(146000).Scale < 1.55)
            throw new InvalidDataException("The removed click leaked through a cut.");
        // Match EditorPlayback.PosterAsync and StackPoster respectively. MediaComposition's
        // own GetThumbnailAsync only decodes the base layer, omitting all overlays.
        foreach (var (preview, name, offset) in new[] { (EditorMedia.Plain(session.Current, files), "plain", 0d), (asset.Original(session.Selection), "stack", 1d) })
        {
            foreach (double time in new[] { 1.17, 2.58, 4.41 })
            {
                Console.WriteLine($"Cut preview {name} at {time:F2}");
                using var frame = await preview.GetThumbnailAsync(TimeSpan.FromSeconds(time - offset), 640, 360, VideoFramePrecision.NearestFrame);
                await using var output = File.Create(Path.Combine(directory, $"{name}-{(int)(time * 100)}.jpg"));
                await frame.AsStreamForRead().CopyToAsync(output);
            }
        }
        await EditorMedia.Export(session.Current, files, 720, 60, directory, "cut", null, CancellationToken.None);
        Console.WriteLine("Recomputed the incoming shot after excising source seconds 1–2.");
        foreach (var key in Enum.GetValues<ClickFeedback>())
        {
            var next = session.Current.Clips[0] with { Pointer = plan.Style with { Feedback = key } };
            using var frame = await asset.Original(next).GetThumbnailAsync(TimeSpan.FromSeconds(.68), 960, 540, VideoFramePrecision.NearestFrame);
            await using var output = File.Create(Path.Combine(directory, $"click-{key}.jpg"));
            await frame.AsStreamForRead().CopyToAsync(output);
        }
        return 0;
    }
}
