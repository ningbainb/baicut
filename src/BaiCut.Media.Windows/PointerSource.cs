using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

public sealed record PointerRecording(PointerSample[] Samples, LensMode Mode, bool Glide=false);

public sealed class PointerSource
{
    private readonly Dictionary<(long Start, long Length, PointerLook Look), Lazy<FollowTrack>> _cache = [];
    private PointerSource(PointerSample[] data, MotionPoint[] clicks, PointerLook? look)
    {
        Samples = data; Clicks = clicks; Default = look;
    }
    public IReadOnlyList<PointerSample> Samples { get; }
    public IReadOnlyList<MotionPoint> Clicks { get; }
    public PointerLook? Default { get; }
    public bool HasPath => Default != null;
    // Source was validated when loaded. Slice to this retained interval, plus the
    // preceding sample as an anchor. Avoid rescanning the whole recording per cut.
    private ArraySegment<PointerSample> SamplesFor(EditClip clip)
    {
        var all = (PointerSample[])Samples;
        int Lower(long tick)
        {
            int lo = 0, hi = all.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (all[mid].Tick < tick) lo = mid + 1; else hi = mid;
            }
            return lo;
        }
        int start = Math.Max(0, Lower(clip.Start) - 1);
        return new(all,start,Lower(checked(clip.Start + clip.Length)) - start);
    }

    public FollowTrack For(EditClip clip)
    {
        var config = clip.Pointer ?? Default ?? new PointerLook(Visible: false, Rings: false);
        var key = (clip.Start, clip.Length, config);
        Lazy<FollowTrack> hit;
        lock (_cache)
        {
            if (!_cache.TryGetValue(key, out hit!))
            {
                FollowTrack? prior = null;
                foreach (var entry in _cache)
                {
                    if (entry.Key.Start != clip.Start || entry.Key.Length != clip.Length || !entry.Value.IsValueCreated) continue;
                    prior = entry.Value.Value;
                    if (prior.Style.Mode == config.Mode && prior.Style.Percent == config.Percent) break;
                }
                hit = new(() => prior?.Reframe(config) ?? new FollowTrack(SamplesFor(clip), clip.Start, clip.Length, config));
                if (_cache.Count >= 6) _cache.Remove(_cache.Keys.First());
                _cache.Add(key, hit);
            }
        }
        return hit.Value;
    }

    internal static async Task<PointerSource?> Load(string path)
    {
        var cursor = Path.ChangeExtension(path, ".cursor.json");
        var focus = Path.ChangeExtension(path, ".focus.json");
        if (!File.Exists(cursor) && !File.Exists(focus)) return null;
        return await Task.Run(() =>
        {
            static bool CanOpen(string file, int limit)
            {
                var info = new FileInfo(file);
                return info.Exists && info.Length > 0 && info.Length <= limit && !info.Attributes.HasFlag(FileAttributes.ReparsePoint);
            }
            try
            {
                if (CanOpen(cursor, 32 * 1024 * 1024))
                {
                    using var file = File.OpenRead(cursor);
                    int first = file.ReadByte(); file.Position = 0;
                    var rec = first == '[' ? new PointerRecording(JsonSerializer.Deserialize<PointerSample[]>(file, JsonSerializerOptions.Web) ?? [], LensMode.Clicks) :
                        JsonSerializer.Deserialize<PointerRecording>(file, JsonSerializerOptions.Web);
                    if (rec?.Samples is { Length: > 0 } data && rec.Mode is LensMode.Clicks or LensMode.Continuous or LensMode.CursorOnly)
                    {
                        PointerPath.Validate(data);
                        var points = data.Where(s => s.Click && s.Visible).Select(s => new MotionPoint(s.Tick, s.X, s.Y)).ToArray();
                        if (data.Any(p => p.Visible)) return new PointerSource(data, points, new(rec.Mode){Glide=rec.Glide});
                    }
                }
                if (CanOpen(focus, 1024 * 1024))
                {
                    using var file = File.OpenRead(focus);
                    var points = JsonSerializer.Deserialize<MotionPoint[]>(file, JsonSerializerOptions.Web);
                    if (points is { Length: > 0 and <= 10000 })
                    {
                        var ordered = points.OrderBy(c => c.Tick).DistinctBy(x => x.Tick).ToArray();
                        var events = ordered.Select(c => new PointerSample(c.Tick, c.X, c.Y, true, true)).ToArray();
                        PointerPath.Validate(events);
                        return new PointerSource(events, ordered, null);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException) { }
            return null;
        }).ConfigureAwait(false);
    }
}
