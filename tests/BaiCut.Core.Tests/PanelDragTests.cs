namespace BaiCut.Core.Tests;

public sealed class PanelDragTests
{
    [Fact]
    public void ClickNeverArmsASecondMove()
    {
        var drag = new PanelDrag();
        Assert.True(drag.Begin(7, 960, 640, 300, 200));
        Assert.False(drag.Move(7, 960, 640, true, out _, out _));
        Assert.True(drag.End(7));
        Assert.False(drag.Move(7, 980, 670, false, out _, out _));
        Assert.False(drag.Active);
    }

    [Fact]
    public void PointerMovesOneForOneAcrossNegativeMonitorCoordinates()
    {
        var drag = new PanelDrag();
        Assert.True(drag.Begin(5, 980, 100, 325, 50));
        Assert.True(drag.Move(5, 981, 99, true, out int x, out int y));
        Assert.Equal((326, 49), (x, y));
        Assert.True(drag.Move(5, -720, 800, true, out x, out y));
        Assert.Equal((-1375, 750), (x, y));
        Assert.True(drag.Move(5, 980, 100, true, out x, out y));
        Assert.Equal((325, 50), (x, y));
        Assert.True(drag.End(5));
        Assert.False(drag.Move(5, 1111, 11, true, out _, out _));
    }

    [Fact]
    public void LostButtonOrCaptureDisarmsDragEvenWithoutAReleaseEvent()
    {
        var drag = new PanelDrag();
        drag.Begin(1, 50, 30, 22, 80);
        Assert.False(drag.Begin(2, 50, 30, 22, 80));
        Assert.False(drag.Move(2, 20, 22, true, out _, out _));
        Assert.False(drag.End(2));
        Assert.True(drag.Active);
        Assert.False(drag.Move(1, 19, 12, false, out _, out _));
        Assert.False(drag.Active);
        Assert.True(drag.Begin(1, 98, 40, 10, 90));
        drag.Cancel();
        Assert.False(drag.Active);
        Assert.False(drag.Move(1, 102, 40, true, out _, out _));
    }
}
