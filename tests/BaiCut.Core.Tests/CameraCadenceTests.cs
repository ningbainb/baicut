using BaiCut.Core;
using Xunit;

namespace BaiCut.Core.Tests;

public sealed class CameraCadenceTests
{
    [Fact]
    public void BurstyThirtyHzDoesNotBecomeSeventeen()
    {
        var clock=new CameraCadence();
        // USB timestamps quantized on entry, with an occasional delayed callback.
        int sent=0;
        for(int n=0;n<180;n++)
        {
            long us=n*1_000_000L/30+(n%2==0?14_000:0);
            if(clock.Take(us,1_000_000))sent++;
        }
        Assert.Equal(180,sent);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public void FastInputsLeaveTimeForTheRecorder(int hz)
    {
        var clock=new CameraCadence();
        int count=0;
        for(int n=0;n<10*hz;n++)if(clock.Take(n*120000L/hz,120000))count++;
        Assert.InRange(count,299,302);
        Assert.True(clock.Take(30*120000,120000));
        Assert.False(clock.Take(30*120000,120000));
    }

    [Fact]
    public void LaterShotsDoNotOpenAtTheBeginningOrKeepDecodingAfterTheirEnd()
    {
        const long start=90_000*60*12, length=270_000;
        Assert.False(AngleClock.NeedsDecoder(0,start,length,1));
        Assert.False(AngleClock.NeedsDecoder(start-1,start,length,0));
        Assert.True(AngleClock.NeedsDecoder(start-60_000,start,length,1));
        Assert.True(AngleClock.NeedsDecoder(start-120_000,start,length,2));
        Assert.True(AngleClock.NeedsDecoder(start,start,length,0));
        Assert.True(AngleClock.NeedsDecoder(start+length-1,start,length,1));
        Assert.False(AngleClock.NeedsDecoder(start+length,start,length,1));
    }

    [Fact]
    public void LowFpsSensorIsNotDuplicatedAndDoesNotAccumulateCredits()
    {
        var clock=new CameraCadence();
        for(int i=0;i<90;i++)Assert.True(clock.Take(i*60,1000));
        Assert.True(clock.Take(30500,1000));
        Assert.False(clock.Take(30506,1000));
        Assert.True(clock.Take(30534,1000));
    }
}
