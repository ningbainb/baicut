namespace BaiCut.Core.Tests;

public sealed class MotionTests
{
    [Fact]
    public void FocusUsesClipLocalTimeAndIgnoresOutOfBoundsClicks()
    {
        var windows = MotionPlan.Build(
        [
            new(6000, .3, .6), new(110000, double.NaN, .5), new(123000, .5, -.1),
            new(180000, .7, .35), new(181000, .71, .35), new(540000, .6, .3)
        ], 90000, 450000, 60);
        var focus = Assert.Single(windows);
        Assert.True(focus.Begin < 60 && focus.End > 60);
        Assert.Equal(.7, focus.X, 2);
        Assert.Equal(.35, focus.Y, 2);
    }

    [Fact]
    public void AdjacentFocusMovementsNeverOverlapOrRunPastClipEnd()
    {
        var windows = MotionPlan.Build([new(310000, .4, .5), new(60000, .8, .2), new(180000, .4, .5)], 0, 360000, 30);
        Assert.Equal(3, windows.Count);
        Assert.True(windows[0].End <= windows[1].Begin && windows[1].End <= windows[2].Begin);
        Assert.InRange(windows[^1].End, 104, 119);
        Assert.All(windows, w => Assert.InRange(w.Ramp, 1, (w.End - w.Begin) / 2));
    }

    [Fact]
    public void ClipEffectsPreserveLabelsAllowUndoAndLeaveOriginalAvailable()
    {
        var id = Guid.NewGuid();
        var edit = new EditSession(id, 180000);
        edit.SetText(new("标题"));
        var untouched = edit.Current;
        Assert.True(edit.UseDerived(Guid.NewGuid(), 90000));
        Assert.Equal("标题", edit.Selection.Caption!.Value);
        Assert.True(edit.UseDerived(Guid.NewGuid(), 180000, true));
        Assert.Null(edit.Selection.Caption);
        Assert.Equal(270000, edit.Current.Duration);
        Assert.True(edit.Undo());
        Assert.True(edit.Undo());
        Assert.Same(untouched, edit.Current);
    }
}
