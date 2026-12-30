using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

internal static class StudioChecks
{
    public static async Task<int> Run(string directory)
    {
        if (!Directory.Exists(directory) || !Guid.TryParseExact(Path.GetFileName(directory), "N", out _)) return 2;
        var source = await VideoAsset.Load(Path.Combine(directory, "fixture.mp4"));
        var clip = new EditClip(Guid.NewGuid(), source.Id, 18000, 90000);
        foreach (var effect in Enum.GetValues<ClipEffect>())
        {
            var settings = new ClipAdjustment(effect, .48, .47, 1.6, 2, Cursor: 39000, Points: [new MotionPoint(54000, .6, .35)], Path: [new(17000, .2, .3), new(53000, .6, .35), new(75000, .5, .6), new(94000, .8, .8)]);
            string path = await ClipRenderer.Render(source, clip, settings, directory, null, CancellationToken.None);
            var rendered = await VideoAsset.Load(path);
            long expected = effect switch { ClipEffect.Speed => 45000, ClipEffect.Freeze => 180000, _ => 90000 };
            if (Math.Abs(rendered.Duration - expected) > 4500 || rendered.HasAudio != (effect != ClipEffect.Freeze))
                throw new InvalidDataException($"Timing or audio mismatch for {effect}.");
            Console.WriteLine($"{effect}  {rendered.Width} x {rendered.Height}  {rendered.Duration} ticks");
        }
        var sources = new Dictionary<Guid, VideoAsset> { [source.Id] = source };
        var session = new EditSession(source.Id, source.Duration);
        var video = await StudioTrack.Load(source.Path, LayerType.Video);
        var picture = await StudioTrack.Load(Path.Combine(directory, "logo.png"), LayerType.Photo);
        var audio = await StudioTrack.Load(Path.Combine(directory, "click.m4a"), LayerType.Audio);
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var handles = new Dictionary<Guid, StudioTrack> { [ids[0]] = video, [ids[1]] = picture, [ids[2]] = audio };
        session.SetCanvas(new(1, 10, 5, 3, 52, true));
        session.SetText(new("BaiCut · 多轨合成"));
        session.SetLayer(new(ids[0], LayerType.Video, 0, source.Duration, 0, 0, 26, 6, 65));
        session.SetLayer(new(ids[1], LayerType.Photo, 0, source.Duration, 0, 0, 12, 92, 50));
        session.SetLayer(new(ids[2], LayerType.Audio, 0, source.Duration, 0, .35));
        session.Split(45000);
        session.Split(90000);
        session.Select(1);
        session.Delete();
        foreach (var codec in Enum.GetValues<ExportCodec>())
        {
            var output = await EditorMedia.Export(session.Current, sources, 720, 30, directory, codec.ToString(), null,
                CancellationToken.None, handles, codec);
            Console.WriteLine(Path.GetFileName(output));
        }
        var selected = session.Range(0, 0);
        await EditorMedia.Export(selected, sources, 2160, 60, directory, "range", null, CancellationToken.None, handles);
        return 0;
    }
}
