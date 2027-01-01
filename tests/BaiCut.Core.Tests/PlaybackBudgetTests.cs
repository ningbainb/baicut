using BaiCut.Core;

namespace BaiCut.Core.Tests;

public sealed class PlaybackBudgetTests
{
    [Fact]
    public void IndexYieldsOnlyWhileTheLivePlayerIsRunningOutOfFrames()
    {
        var budget=new PlaybackBudget();
        for(int n=0;n<=60;n++)budget.Tick(n*20,n*1800,1);
        Assert.False(budget.DeferBlock(1200)); // no direct renderer
        budget.Delivered(118800);
        Assert.False(budget.DeferBlock(1200)); // 120 ms ready
        Assert.True(budget.DeferBlock(1250));  // 70 ms left
        budget.Delivered(123300);
        Assert.False(budget.DeferBlock(1250));
        budget.Reset();
        Assert.False(budget.DeferBlock(1300));
        budget.Tick(1300,1000,1);
        Assert.False(budget.DeferBlock(1300));
    }

    [Fact]
    public void IndexingNeedsSteadyPlaybackAndExpiresWithoutUiPulses()
    {
        var budget=new PlaybackBudget();
        for(int i=0;i<=59;i++)budget.Tick(i*20,i*1800,1);
        Assert.False(budget.Allows(1180));
        budget.Tick(1200,108000,1);
        Assert.True(budget.Allows(1201));
        Assert.False(budget.Allows(1300));
        budget.Tick(1300,117000,1);
        Assert.False(budget.Allows(1301));
    }

    [Fact]
    public void SeekBufferingFastPlayAndBusyMachineSuspendSpeculation()
    {
        var budget=new PlaybackBudget();
        for(int i=0;i<70;i++)budget.Tick(i*20,i*1800,1);
        budget.Tick(1400,820000,1);
        Assert.False(budget.Allows(1401));
        for(int i=1;i<=70;i++)budget.Tick(1400+i*20,820000+i*1800,1);
        Assert.True(budget.Allows(2801));
        for(int i=1;i<8;i++)budget.Tick(2800+i*20,946000,1);
        Assert.False(budget.Allows(2941));
        for(int i=1;i<80;i++)budget.Tick(2940+i*20,946000+i*3600,2);
        Assert.False(budget.Allows(4500));
        Assert.False(PlaybackBudget.Spare(8,90,100));
        Assert.False(PlaybackBudget.Spare(16,20,100));
        Assert.True(PlaybackBudget.Spare(16,56,100));
        Assert.False(PlaybackBudget.Spare(16,0,0));
    }
}
