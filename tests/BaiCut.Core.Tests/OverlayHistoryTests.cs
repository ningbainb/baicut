using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class OverlayHistoryTests
{
    private static readonly OverlaySpan Ahead=new(4,"demo",0,324000,9000,960,540);
    private static readonly OverlaySpan Behind=new(1,"demo",36000,306000,27000,960,540);

    [Fact]
    public void TwoHundredMsAt30FpsUsesSevenSlotsAndPreservesOutputOrder()
    {
        var route=Assert.Single(OverlayHistory.Plan([Behind,Ahead],30));
        Assert.Equal((4,1,18000L,306000L,7),(route.From,route.To,route.Start,route.End,route.Slots));
        Assert.Equal(13,Assert.Single(OverlayHistory.Plan([Ahead,Behind],60)).Slots);
    }

    [Fact]
    public void NoCrossFileAliasesClockGuessOrLargeSurfaceHistory()
    {
        Assert.Empty(OverlayHistory.Plan([Ahead,Behind with {Path="other"}],30));
        Assert.Empty(OverlayHistory.Plan([Ahead,Behind with {Offset=27001}],30));
        Assert.Empty(OverlayHistory.Plan([Ahead,Behind with {Offset=45000}],30));
        Assert.Empty(OverlayHistory.Plan([Ahead with {Start=33000},Behind],30));
        Assert.Empty(OverlayHistory.Plan([Ahead with {Width=3840,Height=2160},
            Behind with {Width=3840,Height=2160}],30));
    }

    [Fact]
    public void SweepingNineConsecutiveScenesNeedsOnlyOneActiveCache()
    {
        var items=Enumerable.Range(0,9).SelectMany(i=>new[]{
            Ahead with {Index=2*i,Start=324000*i,End=324000*(i+1)},
            Behind with {Index=2*i+1,Start=324000*i+36000,End=324000*i+306000}
        }).ToArray();
        var routes=OverlayHistory.Plan(items,30);
        Assert.Equal(9,routes.Length);
        for(int i=1;i<9;i++)Assert.True(routes[i-1].End<=routes[i].Start);
    }
}
