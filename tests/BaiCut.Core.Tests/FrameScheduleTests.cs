namespace BaiCut.Core.Tests;

public class FrameScheduleTests
{
    [Theory]
    [InlineData(0, 60, 0)]
    [InlineData(1, 30, 1)]
    [InlineData(1_499, 60, 1)]
    [InlineData(1_500, 60, 1)]
    [InlineData(1_501, 60, 2)]
    [InlineData(90_000, 30, 30)]
    [InlineData(648_000_000, 60, 432_000)]
    [InlineData(long.MaxValue, 60, 6_148_914_691_236_518)]
    public void EndIsExcludedWithoutLosingAPartialFrame(long ticks, int rate, long count) =>
        Assert.Equal(count, new FrameSchedule(ticks, rate).Count);

    [Fact]
    public void TwoHoursRetainExactPtsAndContinuousMediaFoundationDurations()
    {
        var schedule = new FrameSchedule(648_000_000, 60);
        Assert.Equal(647_998_500, schedule.Pts(431_999));
        Assert.Equal(0, schedule.MediaTime(0).Start.Ticks);
        Assert.Equal(166_667, schedule.MediaTime(1).Start.Ticks);
        Assert.Equal(72_000_000_000, schedule.MediaTime(431_999).End.Ticks);
        Assert.Equal(schedule.MediaTime(1).End, schedule.MediaTime(2).Start);
    }

    [Fact]
    public void FinalPartialFrameEndsAtTheProjectEnd()
    {
        var timing = new FrameSchedule(90_001, 30).MediaTime(30);
        Assert.Equal(TimeSpan.FromSeconds(1), timing.Start);
        Assert.Equal(10_000_111, timing.End.Ticks);
    }

    [Fact]
    public void RejectsInvalidRangesAndRates()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameSchedule(-1, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameSchedule(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameSchedule(0, 59));
        var schedule = new FrameSchedule(90_000, 30);
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Pts(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Pts(30));
        Assert.Throws<OverflowException>(() => new FrameSchedule(long.MaxValue, 60).MediaTime(100_000_000_000_000));
    }
}
