namespace BaiCut.Core.Tests;
using BaiCut.Core;

public class RecorderParityTests
{
    [Fact]
    public void ConfirmationIsBoundToTheActiveTakeAndCanOnlyWinOnce()
    {
        var f=new RecorderFlow();
        Assert.False(f.Finish(f.Generation,TakeEnd.Restart));
        Assert.True(f.Begin() && f.Arm() && f.Start());
        long id=f.Generation;
        Assert.False(f.Finish(id,TakeEnd.Discard));
        Assert.True(f.Live() && f.TogglePause());
        Assert.True(f.Finish(id,TakeEnd.Restart));
        Assert.False(f.Finish(id,TakeEnd.Discard));
        Assert.False(f.Stop());
        Assert.Equal(RecorderPhase.Saving,f.Phase);
        f.Reset();
        Assert.True(f.Begin() && f.Arm() && f.Start() && f.Live());
        Assert.False(f.Finish(id,TakeEnd.Restart));
        Assert.Equal(RecorderPhase.Live,f.Phase);
        Assert.True(f.Finish(f.Generation,TakeEnd.Discard));
    }

    [Theory]
    [InlineData("  产品演示.mp4 ","产品演示")]
    [InlineData("  ","")]
    [InlineData("..","")]
    [InlineData("LPT4","_LPT4")]
    [InlineData("CON.notes","_CON.notes")]
    [InlineData("A:/B\\C|D","A__B_C_D")]
    public void ARecordingTitleIsAlwaysASingleWindowsFilename(string input,string expected)
    {
        Assert.Equal(expected,TakeTitle.Clean(input));
        Assert.True(TakeTitle.Clean(new string('x',200)).Length<=80);
    }

    [Fact]
    public void AnUnchangedScreenOrWindowIsRequiredForRestart()
    {
        var win=new TakeSource(32,90,"",default,null);
        Assert.True(win.Matches(win));
        Assert.False(win.Matches(win with {Owner=91}));
        var display=new TakeSource(54,0,"A",new(-1920,0,1920,1080),new(20,14,1550,740));
        Assert.True(display.Matches(display));
        Assert.False(display.Matches(display with {Device="B"}));
        Assert.False(display.Matches(display with {Bounds=new(0,0,1920,1080)}));
        Assert.False(display.Matches(display with {Crop=null}));
        Assert.False((display with {Crop=new(2000,500,300,200)}).Matches(display with {Crop=new(2000,500,300,200)}));
    }

    [Fact]
    public void RecentDropsExcludePausedIntervalsAndRateLimiting()
    {
        var monitor=new CaptureHealth();
        monitor.Observe(0,0,0,false);
        Assert.False(monitor.Observe(1000,58,0,false).Warn);
        Assert.True(monitor.Observe(2000,106,12,false).Warn);
        Assert.True(monitor.Observe(2500,132,12,true).Warn);
        for(int i=1;i<5;i++)Assert.True(monitor.Observe(2500+1000*i,132+i*60,12,false).Warn);
        Assert.False(monitor.Observe(7500,432,12,false).Warn);
        Assert.False(monitor.Observe(8500,491,13,false).Warn);
        Assert.True(monitor.Observe(9500,550,14,false).Warn);
    }
}
