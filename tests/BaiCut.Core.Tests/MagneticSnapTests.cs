using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class MagneticSnapTests
{
    [Fact]
    public void MovingRightBoundaryHoldsAtSevenAndReleasesPastFourteenPixels()
    {
        var snap=new TimelineMagnet([260,800],100,60);
        Assert.Equal(200,snap.Resolve(193,1,0,880));
        Assert.Equal(260,snap.Target);
        Assert.Equal(200,snap.Resolve(214,1,0,880));
        Assert.Equal(215,snap.Resolve(215,1,0,880));
        Assert.Null(snap.Target);
        Assert.Equal(200,snap.Resolve(206,1,0,880));
        Assert.Equal(206,snap.Resolve(206,1,0,880,true));
        Assert.Null(snap.Target);
    }

    [Fact]
    public void InitialEdgesAreSuppressedButDoNotHideAdjacentTargets()
    {
        var snap=new TimelineMagnet([200,201,205],200);
        Assert.Equal(199,snap.Resolve(199,1,0,400));
        Assert.Equal(201,snap.Resolve(201,1,0,400));
        Assert.Equal(205,snap.Resolve(205,1,0,400));
        Assert.Equal(270,snap.Resolve(270,1,0,400));
        Assert.Equal(200,snap.Resolve(200,1,0,400));
    }

    [Fact]
    public void DenseCutPointsDoNotJitterOrOverrideMediaAndCueLimits()
    {
        var snap=new TimelineMagnet([1000,1060,2000],null);
        Assert.Equal(1000,snap.Resolve(983,10,0,3000));
        Assert.Equal(1000,snap.Resolve(1034,10,0,3000));
        Assert.Equal(1060,snap.Resolve(1050,10,0,3000));
        Assert.Equal(1000,snap.Resolve(1050,10,0,1049));
        Assert.Equal(1899,snap.Resolve(2000,10,1200,1899));
        Assert.Null(snap.Target);
    }

    [Fact]
    public void ClampedTailCannotAdvertiseFalseAlignmentAndLongProjectsStayExact()
    {
        long t=90_000L*3600*12;
        var snap=new TimelineMagnet([t-50,t,t+200],t-700,300);
        Assert.Equal(t-350,snap.Resolve(t-307,10,t-700,t-320));
        Assert.Equal(t-50,snap.Target);
        Assert.Equal(t-321,snap.Resolve(t-321,10,t-700,t-320,true));
    }
}
