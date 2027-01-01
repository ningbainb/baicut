using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class FrameGapTests
{
    [Fact]
    public void TimingKeepsTheWorstSourceGapAndCorrelatesOverdueDeliveries()
    {
        var log = new FrameGapLog(2);
        // Time in 100 ns ticks. Early callbacks are healthy. Three frames
        // then arrive 200 ms late before WGC drops the intervening frames.
        log.Add(0,10_000_000,10_010_000,0,0);
        log.Add(167_000,10_167_000,12_167_000,0,1);
        log.Add(334_000,10_334_000,12_174_000,0,1);
        log.Add(501_000,10_501_000,12_180_000,0,1);
        log.Add(3_001_000,13_001_000,13_021_000,0,0);
        log.Add(3_601_000,13_601_000,13_621_000,0,0);
        log.Add(4_301_000,14_301_000,14_321_000,0,0);
        Assert.Equal(3,log.Count);
        var gaps=log.Snapshot();
        Assert.Equal(2,gaps.Length);
        Assert.Equal(250,gaps[0].GapMs);
        Assert.Equal(200,gaps[0].PrecedingDelayMs);
        Assert.Equal(2,gaps[0].DelayMs);
        Assert.Equal(70,gaps[1].GapMs);
    }

    [Fact]
    public void ShortDiagnosticsRetainACommonClockAndOnlyTheCurrentProbes()
    {
        var log=new FrameGapLog(3,250_000);
        log.Add(20_000,1_020_000,1_021_000,0,0);
        log.Add(350_000,1_350_000,1_352_000,0,0,1,210_000);
        log.Add(520_000,1_520_000,1_523_000,0,0);
        log.Add(1_110_000,2_110_000,2_112_000,0,0,3,400_000);
        Assert.Equal(1_000_000,log.Origin);
        var gaps=log.Snapshot();
        Assert.Equal(2,gaps.Length);
        Assert.Equal(3,gaps[0].EmptyProbes);
        Assert.Equal(400_000,gaps[0].LastEmpty);
        Assert.Equal(210_000,gaps[1].LastEmpty);
        Assert.Equal(gaps[1].SourceTicks,gaps[1].EndPts+log.Origin);
    }

    [Fact]
    public void SignedLeadAndRegularIntervalsRemainObservable()
    {
        var log=new FrameGapLog(4);
        log.Add(0,1_000_000,980_000,0,0);
        log.Add(167_000,1_167_000,1_134_000,0,0);
        Assert.Equal(167_000,log.Longest);
        log.Add(667_100,1_667_100,1_627_100,0,0);
        Assert.Equal(-4,Assert.Single(log.Snapshot()).DelayMs);
    }
    [Fact]
    public void PauseAndSourceTimestampsDoNotBecomeFalseIntervalWarnings()
    {
        var log=new FrameGapLog(4);
        log.Add(0,50_000,60_000,0,0);
        log.Add(167_000,100_217_000,100_227_000,0,0);
        log.Add(667_000,100_717_000,100_727_000,0,0);
        Assert.Empty(log.Snapshot());
        log.Add(1_267_000,101_317_000,101_347_000,20_000,2);
        Assert.Equal(2,Assert.Single(log.Snapshot()).LockWaitMs);
    }
}
