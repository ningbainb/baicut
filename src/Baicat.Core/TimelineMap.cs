namespace Baicat.Core;

/// <summary>A 1×, half-open source interval. Times use the 90 kHz edit clock.</summary>
public readonly record struct Cut(Guid Id, Guid SourceId, long Start, long Length);
public readonly record struct SourcePoint(Guid CutId, Guid SourceId, long Ticks);
public readonly record struct EditPoint(Guid CutId, long Ticks);

/// <summary>Immutable snapshot shared by playback, editing tools and export.</summary>
public sealed class TimelineMap
{
    private readonly Cut[] _cuts;
    private readonly long[] _starts;

    public TimelineMap(IReadOnlyDictionary<Guid, long> sourceLengths, IEnumerable<Cut> cuts)
    {
        ArgumentNullException.ThrowIfNull(sourceLengths);
        _cuts = cuts.ToArray();
        if (_cuts.Length == 0)
            throw new ArgumentException("At least one cut is required.", nameof(cuts));

        _starts = new long[_cuts.Length];
        HashSet<Guid> ids = [];
        for (int i = 0; i < _cuts.Length; i++)
        {
            var cut = _cuts[i];
            if (cut.Id == Guid.Empty || !ids.Add(cut.Id))
                throw new ArgumentException("Each occurrence needs a unique, non-empty ID.", nameof(cuts));
            if (cut.SourceId == Guid.Empty || !sourceLengths.TryGetValue(cut.SourceId, out long duration) ||
                cut.Start < 0 || cut.Length <= 0 || cut.Start >= duration || cut.Length > duration - cut.Start)
                throw new ArgumentException("Cut falls outside its source.", nameof(cuts));

            _starts[i] = Duration;
            Duration = checked(Duration + cut.Length);
        }
    }

    public long Duration { get; }

    /// <summary>Resolve one preview/export sample without per-frame allocations.</summary>
    public SourcePoint? Resolve(long outputTicks)
    {
        if (outputTicks < 0 || outputTicks >= Duration)
            return null;
        int i = Array.BinarySearch(_starts, outputTicks);
        if (i < 0)
            i = ~i - 1;
        var cut = _cuts[i];
        return new SourcePoint(cut.Id, cut.SourceId, cut.Start + (outputTicks - _starts[i]));
    }

    /// <summary>Map an authored marker into every retained occurrence, in edit order.</summary>
    public IEnumerable<EditPoint> Occurrences(Guid sourceId, long sourceTicks)
    {
        for (int i = 0; i < _cuts.Length; i++)
        {
            var cut = _cuts[i];
            if (cut.SourceId == sourceId && sourceTicks >= cut.Start && sourceTicks < cut.Start + cut.Length)
                yield return new EditPoint(cut.Id, _starts[i] + (sourceTicks - cut.Start));
        }
    }
}
