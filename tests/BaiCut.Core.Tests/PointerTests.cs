namespace BaiCut.Core.Tests;

public class PointerTests
{
    [Fact]
    public void HiddenPeriodsStayEmptyAndATrimInterpolatesInSourceTime()
    {
        PointerSample[] input = [new(0,0,.3),new(4500,.5,.3),new(9000,0,0,false),
            new(18000,.7,.8),new(22500,.8,.9)];
        var moves = PointerPath.Build(input, 2250, 22500, false);
        Assert.Equal(.25, moves[0].X, 3);
        Assert.Equal(0, moves[0].Begin);
        Assert.Equal(.5, moves[0].ToX, 3);
        Assert.Equal(22500, moves[^1].End);
        Assert.All(moves, m => Assert.True(m.End <= 6750 || m.Begin >= 15750));
    }
    [Fact]
    public void SmoothingDoesNotMoveClicksOrCrossAnInterruption()
    {
        PointerSample[] points = [new(0,0,0),new(3000,1,.8,true,true),new(6000,.2,.1),
            new(9000,.9,.9,false),new(12000,.93,.95)];
        var segments = PointerPath.Build(points, 0, 18000, true);
        Assert.Equal(1, segments[0].ToX);
        Assert.Equal(.93, segments[^1].X, 4);
        Assert.Equal(segments[0].ToX, segments[1].X);
    }
    [Fact]
    public void BadPeripheralDataDoesNotBecomeAnOverlay()
    {
        Assert.Throws<InvalidDataException>(() => PointerPath.Build([new(0, double.NaN, .5)], 0, 2000, true));
        Assert.Throws<InvalidDataException>(() => PointerPath.Build([new(900, .25, .5), new(0, 0, 0)], 0, 2000, false));
    }
}
