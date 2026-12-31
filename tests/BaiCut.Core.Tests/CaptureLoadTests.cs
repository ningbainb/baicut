using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class CaptureLoadTests
{
    [Fact]
    public void SourceMissIsVisibleBeforeAFrameWriterStalls()
    {
        var monitor=new SourceCadence(60);
        for(int i=0;i<10;i++)monitor.Sample(166900);
        monitor.Sample(333800);
        Assert.Equal(1,monitor.Misses);
        monitor.Sample(500750);
        Assert.Equal(2,monitor.Misses);
        monitor.Sample(20_000_000);
        monitor.Sample(900000);
        Assert.Equal(2,monitor.Misses);
        Assert.Equal(3,SourceCadence.SurfaceCount(3840,2160,60,true));
        Assert.Equal(5,SourceCadence.SurfaceCount(1920,1080,60,true));
        Assert.Equal(3,SourceCadence.SurfaceCount(1920,1080,30,true));
        Assert.Equal(3,SourceCadence.SurfaceCount(1920,1080,60,false));
    }

    [Fact]
    public void QuietWindowsNeverSpinOrAcquireEndlessExtraSurfaces()
    {
        var cadence=new SourceCadence(60);
        Assert.False(cadence.Poll(0));
        for(int i=0;i<8;i++)cadence.Sample(166666);
        Assert.False(cadence.Poll(180000));
        Assert.True(cadence.Poll(230000));
        Assert.True(cadence.Poll(1300000));
        Assert.False(cadence.Poll(2400000));
        Assert.False(cadence.Poll(20_000_000));
    }

    [Fact]
    public void ConcurrentExportIsBoundedAndRespondsToPressureBeforeTheNextFrame()
    {
        var policy=new ExportCadence();
        Assert.Equal(0,policy.Delay(1000,true,false,3840L*2160));
        policy.Submitted(1000);
        Assert.InRange(policy.Delay(1001,true,false,3840L*2160),64,95);
        Assert.Equal(240,policy.Delay(1080,true,true,3840L*2160));
        Assert.Equal(0,policy.Delay(1090,false,true,3840L*2160));
        Assert.Equal(0,policy.Delay(1100,true,true,1280*720));
    }

    [Fact]
    public void StressDoesNotLatchOrOscillateWhenTheWriterRecovers()
    {
        var clock=new CaptureLoad();
        Assert.False(clock.Update(0,0,0));
        Assert.True(clock.Update(10,1,0));
        Assert.True(clock.Update(900,1,0));
        Assert.True(clock.Update(1300,1,4));
        Assert.True(clock.Update(2500,1,0));
        Assert.False(clock.Update(2900,1,0));
        Assert.Equal(0,CaptureLoad.ExportInterval(false,true,3840*2160));
        Assert.True(CaptureLoad.ExportInterval(true,true,3840*2160)>CaptureLoad.ExportInterval(true,false,3840*2160));
    }
}
