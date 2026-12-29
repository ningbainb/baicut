namespace BaiCut.Core.Tests;

public class TimelineMapTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();
    private static readonly Guid Replay = Guid.NewGuid();
    private static readonly Dictionary<Guid, long> Lengths = new() { [A] = 500, [B] = 200 };
    private static readonly Cut[] Sequence =
    [
        new(First, A, 100, 50),
        new(Second, B, 20, 80),
        new(Replay, A, 120, 60)
    ];

    [Fact]
    public void ASpliceSelectsTheNextSourceAndNeverLeaksItsPredecessor()
    {
        var map = new TimelineMap(Lengths, Sequence);
        Assert.Equal(190, map.Duration);
        Assert.Null(map.Resolve(-1));
        Assert.Equal(new SourcePoint(First, A, 100), map.Resolve(0));
        Assert.Equal(new SourcePoint(First, A, 149), map.Resolve(49));
        Assert.Equal(new SourcePoint(Second, B, 20), map.Resolve(50));
        Assert.Equal(new SourcePoint(Replay, A, 120), map.Resolve(130));
        Assert.Equal(new SourcePoint(Replay, A, 179), map.Resolve(189));
        Assert.Null(map.Resolve(190));
    }

    [Fact]
    public void AnEventFollowsEachRetainedOccurrenceAndNeverTheDeletedGap()
    {
        var map = new TimelineMap(Lengths, Sequence);
        Assert.Equal([new EditPoint(First, 20), new EditPoint(Replay, 130)], map.Occurrences(A, 120));
        Assert.Equal([new EditPoint(Replay, 160)], map.Occurrences(A, 150));
        Assert.Equal([new EditPoint(Second, 50)], map.Occurrences(B, 20));
        Assert.Empty(map.Occurrences(A, 20));
        Assert.Empty(map.Occurrences(B, 100));
        Assert.Empty(map.Occurrences(A, 180));
        Assert.Empty(map.Occurrences(Guid.NewGuid(), 125));
    }

    [Fact]
    public void EditingTheInputCannotMutateAnActivePlaybackSnapshot()
    {
        var input = Sequence.ToArray();
        var map = new TimelineMap(Lengths, input);
        input[0] = Sequence[1];
        Assert.Equal(new SourcePoint(First, A, 100), map.Resolve(0));
        Assert.Equal(new EditPoint(First, 0), Assert.Single(map.Occurrences(A, 100)));
    }

    [Fact]
    public void InvalidMediaAndAmbiguousCutsAreRejectedBeforePlayback()
    {
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, []));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [Sequence[0], Sequence[0]]));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [new(Guid.Empty, A, 0, 1)]));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [new(First, Guid.NewGuid(), 0, 1)]));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [new(First, A, -1, 2)]));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [new(First, A, 0, 0)]));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [new(First, A, 499, 2)]));
        Assert.Throws<ArgumentException>(() => new TimelineMap(Lengths, [new(First, A, 1, long.MaxValue)]));
    }

    [Fact]
    public void ReplayingAClipCannotWrapTheProjectDuration()
    {
        var lengths = new Dictionary<Guid, long> { [A] = long.MaxValue };
        Assert.Throws<OverflowException>(() => new TimelineMap(lengths,
            [new(First, A, 0, long.MaxValue), new(Replay, A, 0, 1)]));
    }

    [Fact]
    public void EndpointsStayExactNearTheLargestSupportedTime()
    {
        var lengths = new Dictionary<Guid, long> { [A] = long.MaxValue };
        var map = new TimelineMap(lengths, [new(First, A, 0, long.MaxValue - 5), new(Replay, A, long.MaxValue - 5, 5)]);
        Assert.Equal(new SourcePoint(Replay, A, long.MaxValue - 1), map.Resolve(long.MaxValue - 1));
        Assert.Equal(new EditPoint(Replay, long.MaxValue - 1), Assert.Single(map.Occurrences(A, long.MaxValue - 1)));
    }
}
