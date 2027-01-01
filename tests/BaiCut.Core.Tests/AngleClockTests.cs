using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class AngleClockTests
{
    [Fact]
    public void DiscontinuitiesRebaseButSmallDeliveryJitterDoesNotSkipFrames()
    {
        var clock=new AngleClock();
        Assert.True(clock.Sync(0,0,false,1));
        Assert.False(clock.Sync(0,1,true,1));
        Assert.Equal(4500,clock.At(1.05));
        Assert.False(clock.Sync(4520,1.05,true,1));
        Assert.InRange(clock.At(1.1),8990,9020);
        Assert.True(clock.Sync(81_000,1.15,true,1));
        Assert.Equal(85_500,clock.At(1.20));
        Assert.True(clock.Sync(1000,1.21,true,1));
        Assert.Equal(1000,clock.At(1.21));
        Assert.False(clock.Sync(1900,1.22,false,1));
        Assert.Equal(1900,clock.At(100));
    }

    [Fact]
    public void TransientRepeatedPlayerTimestampsDoNotBunchTwoFramesTogether()
    {
        var clock=new AngleClock();
        clock.Sync(0,0,true,1);
        clock.Sync(1800,.020,true,1);
        Assert.False(clock.Sync(1800,.045,true,1));
        Assert.Equal(4500,clock.At(.050));
        Assert.False(clock.Sync(5400,.060,true,1));
        Assert.Equal(7200,clock.At(.080));
        Assert.False(clock.Sync(5400,.110,true,1));
        Assert.Equal(5400,clock.At(.150));
    }

    [Fact]
    public void DeliverySpacesAdjacentFramesWithoutDelayingAnExplicitSeekOrCatchUp()
    {
        // One 30 fps frame in a 100 ns media timebase.
        Assert.InRange(AngleClock.Spacing(333_333, 10_000, .016, 1),900,1150);
        Assert.Equal(0,AngleClock.Spacing(333_333, 10_000, .033, 1));
        Assert.Equal(0,AngleClock.Spacing(333_333, 10_000, .016, 2));
        Assert.Equal(0,AngleClock.Spacing(333_333, 10_000, .001, 0));
        Assert.Equal(0,AngleClock.Spacing(333_333, 400_000, .001, 1));
    }

    [Fact]
    public void NearbyAnglesFitOneBoundedPremultipliedSurface()
    {
        FrameRect[] row=[new(20,10,220,140),new(190,40,110,80),new(560,90,140,100)];
        Assert.Equal(new FrameRect(20,10,680,180),AngleClock.Join(row));
        FrameRect[] corners=[new(1190,648,652,366),new(46,16,364,204),new(1508,16,364,204),
            new(440,18,210,118),new(854,18,210,118),new(1264,18,210,118)];
        Assert.NotNull(AngleClock.Join(corners));
        Assert.Null(AngleClock.Join(row[..1]));
        Assert.Null(AngleClock.Join([..row,new(3700,2000,140,160)]));
        Assert.Null(AngleClock.Join([new(0,0,160,90),new(1780,980,120,100)]));
        Assert.Null(AngleClock.Join([new(0,0,0,90),row[0]]));
    }

    [Fact]
    public void AnEarlyLookAheadDoesNotDiscardTheFrameCurrentlyDue()
    {
        Assert.True(AngleClock.KeepDue(333333,55000,1));
        Assert.False(AngleClock.KeepDue(333333,82000,1));
        Assert.False(AngleClock.KeepDue(333333,1000,0));
        Assert.False(AngleClock.KeepDue(0,1000,1));
        Assert.False(AngleClock.KeepDue(166666,58000,1));
    }

    [Fact]
    public void HoldsDuringStallAndStopsExtrapolatingWhenClockIsNoLongerUpdated()
    {
        var clock=new AngleClock();
        clock.Sync(4500,2,true,2);
        Assert.Equal(8100,clock.At(2.02));
        Assert.InRange(clock.At(12),8100,27000);
        Assert.False(clock.Sync(4500,2.03,true,2));
        Assert.Equal(4500,clock.At(2.04));
        Assert.False(clock.Sync(8100,2.05,true,2));
        Assert.Equal(11700,clock.At(2.07));
    }
}
