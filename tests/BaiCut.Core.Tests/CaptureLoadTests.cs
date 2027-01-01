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
        Assert.Equal(1,monitor.Warnings);
        monitor.LateProbe();
        Assert.Equal(2,monitor.Warnings);
        monitor.Sample(500750);
        Assert.Equal(2,monitor.Misses);
        Assert.Equal(2,monitor.Warnings); // same missing interval
        monitor.Sample(20_000_000);
        monitor.Sample(900000);
        Assert.Equal(2,monitor.Misses);
        Assert.Equal(3,SourceCadence.SurfaceCount(3840,2160,60,true));
        Assert.Equal(5,SourceCadence.SurfaceCount(1920,1080,60,true));
        Assert.Equal(3,SourceCadence.SurfaceCount(1920,1080,30,true));
        Assert.Equal(3,SourceCadence.SurfaceCount(1920,1080,60,false));
    }

    [Fact]
    public void HalfPeriodOfJitterWarnsWithoutReportingAHardMiss()
    {
        var cadence=new SourceCadence(60);
        for(int i=0;i<8;i++)cadence.Sample(166900);
        cadence.Sample(250330);
        Assert.Equal(1,cadence.Warnings);
        Assert.Equal(0,cadence.Misses);
        var export=new ExportCadence();
        Assert.Equal(0,export.Delay(0,true,false,3840L*2160));
        export.Submitted(2500);
        Assert.InRange(export.Delay(2500,true,false,3840L*2160),64,70);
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
    public void SteadyCaptureOpensBandwidthButPressureCancelsTheRamp()
    {
        var clock=new ExportCadence();
        const long pixels=3840L*2160;
        Assert.Equal(0,clock.Delay(10,true,false,pixels));
        clock.Submitted(10);
        Assert.Equal(80,clock.Delay(10,true,false,pixels));
        clock.Submitted(15010);
        Assert.InRange(clock.Delay(15010,true,false,pixels),32,42);
        Assert.Equal(300,clock.Delay(15030,true,true,pixels));
        clock.Submitted(15330);
        Assert.Equal(80,clock.Delay(15330,true,false,pixels));
        Assert.Equal(0,clock.Delay(15331,false,false,pixels));
        Assert.Equal(0,clock.Delay(16000,true,false,pixels));
        clock.Submitted(16000);
        Assert.Equal(80,clock.Delay(16000,true,false,pixels));
    }

    [Fact]
    public void MotionHasABoundedRecoveryWindowAndIdleReturnsToBlocking()
    {
        var input=new SourceCadence(60);
        Assert.Equal(32,input.WaitMilliseconds(0));
        for (int i=0;i<6;i++) input.Sample(166666);
        Assert.InRange(input.WaitMilliseconds(0),20,22);
        Assert.InRange(input.WaitMilliseconds(90000),10,13);
        Assert.InRange(input.WaitMilliseconds(220000),6,11);
        Assert.Equal(32,input.WaitMilliseconds(4_000_000));
        input.Sample(5_000_000);
        Assert.Equal(32,input.WaitMilliseconds(0));
    }

    [Fact]
    public void SourceJitterHasALighterBudgetThanRealBackpressure()
    {
        var load=new CaptureLoad();
        Assert.True(load.Update(100,0,0,1));
        Assert.False(load.Update(420,0,0,1));
        Assert.True(load.Update(450,0,0,2));
        Assert.True(load.Update(700,0,0,3));
        Assert.True(load.Update(1200,0,0,3));
        Assert.False(load.Update(1520,0,0,3));
        Assert.True(load.Update(1700,1,0,4));
        Assert.True(load.Update(3000,1,0,5));
        Assert.False(load.Update(3400,1,0,5));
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
