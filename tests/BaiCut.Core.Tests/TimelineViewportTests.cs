using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class TimelineViewportTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(240.25)]
    [InlineData(937)]
    public void PointerOwnsItsTimeAcrossTheZoomRange(double x)
    {
        var fit=new TimelineViewport(937,1,0);
        var tight=fit.Resize(4096,.94,x);
        Assert.Equal(x/fit.View,(tight.Offset+x)/tight.Width,11);
        Assert.Equal(0,tight.Resize(1,.02,x).Offset);
    }

    [Fact]
    public void VisibleHeadOrViewportCenterOwnsButtonAndSliderZoom()
    {
        var view=new TimelineViewport(1000,4,500);
        Assert.Equal(1300,view.Resize(8,.20).Offset,6);
        Assert.Equal(1500,view.Resize(8,.9).Offset,6);
        Assert.Equal(1500,view.Reveal(.5));
        Assert.Equal(3000,view.Reveal(1));
        Assert.Equal(0,view.Reveal(0));
    }

    [Fact]
    public void SmallWheelDeltasAndEdgeTravelAreContinuous()
    {
        double zoom=4;
        for(int i=0;i<10;i++)zoom=TimelineViewport.Wheel(zoom,.1);
        Assert.Equal(4*1.24,zoom,10);
        Assert.Equal(zoom,TimelineViewport.FromSlider(TimelineViewport.Slider(zoom)),10);
        Assert.Equal(4096,TimelineViewport.Wheel(4000,2));
        Assert.Equal(1,TimelineViewport.Wheel(1,-.2));
        Assert.Equal(0,TimelineViewport.EdgeSpeed(350,700));
        Assert.Equal(-TimelineViewport.EdgeSpeed(8,700),TimelineViewport.EdgeSpeed(692,700));
        Assert.True(TimelineViewport.EdgeSpeed(693,700)>TimelineViewport.EdgeSpeed(680,700));
    }

    [Fact]
    public void OverviewPreservesTheOppositeEdgeAndProvidesAnExplicitSeek()
    {
        var map=TimelineOverview.From(new(800,4,800),1000);
        Assert.Equal(250,map.ThumbLeft);
        Assert.Equal(TimelineOverview.Part.Left,map.Hit(257));
        Assert.Equal(TimelineOverview.Part.Right,map.Hit(499));
        Assert.Equal(TimelineOverview.Part.Body,map.Hit(412));
        Assert.Equal(TimelineOverview.Part.Outside,map.Hit(526));
        Assert.Equal(TimelineOverview.Part.Seek,map.Hit(257,true));
        Assert.Equal(TimelineOverview.Part.Seek,TimelineOverview.From(new(800,1,0),1000).Hit(500));
        Assert.Equal(.5,map.Center(625));
        Assert.Equal((.375,8d),map.Resize(TimelineOverview.Part.Left,125));
        Assert.Equal((.25,2d),map.Resize(TimelineOverview.Part.Right,250));
        Assert.Equal((.25,4096d),map.Resize(TimelineOverview.Part.Right,-500));
    }

    [Fact]
    public void MinimumSizeOverviewThumbCanStillPanToEitherEnd()
    {
        var map=TimelineOverview.From(new(800,4096,4096*400),1000);
        Assert.Equal(26,map.ThumbWidth);
        Assert.Equal(0,map.Pan(-map.ThumbLeft),12);
        Assert.Equal(1-map.Fraction,map.Pan(map.Width-map.ThumbWidth-map.ThumbLeft),12);
        Assert.Equal(0,map.Center(-150));
        Assert.Equal(1-map.Fraction,map.Center(1200));
    }

    [Fact]
    public void ReorderUsesNeighborMidpointsAndOneHistoryStep()
    {
        const long second=90000;
        var id=Guid.NewGuid();
        var edit=new EditSession(id,10*second);
        Assert.True(edit.Split(2*second));
        Assert.True(edit.Split(7*second));
        edit.Select(1);
        var moving=edit.Selection;
        Assert.Equal((0,0L),TimelineViewport.Slot(edit.Current,1,second-1));
        Assert.Equal((1,2*second),TimelineViewport.Slot(edit.Current,1,3*second));
        var drop=TimelineViewport.Slot(edit.Current,1,4*second);
        Assert.Equal((2,5*second),drop);
        Assert.True(edit.Move(drop.Index-1));
        Assert.Equal(moving.Id,edit.Current.Clips[2].Id);
        Assert.True(edit.Undo());
        Assert.Equal(moving.Id,edit.Current.Clips[1].Id);
    }

    [Fact]
    public void ScrubIndexSharesPositionsButNeverGestureState()
    {
        var index=new TimelineMagnet.Index([200,100,200,100,500]);
        var first=index.Begin(100);
        Assert.Equal(200,first.Resolve(196,1,0,500));
        Assert.Equal(200,first.Resolve(212,1,0,500));
        Assert.Equal(212,index.Begin(100).Resolve(212,1,0,500));
        Assert.Equal(502,index.Begin().Resolve(502,1,0,600,true));
    }

    [Fact]
    public void TwoHourSourceRoundTripsAtIndividualTickPrecision()
    {
        const long duration=7200L*90_000;
        const double width=4096*1400;
        foreach(long t in new[]{0,1,1499,1500,318_222_221,duration-1,duration})
            Assert.Equal(t,TimelineViewport.Time(t*width/duration,width,duration));
    }
}
