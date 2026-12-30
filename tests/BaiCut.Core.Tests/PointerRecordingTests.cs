using System.Text.Json;

namespace BaiCut.Core.Tests;

public class PointerRecordingTests
{
    [Fact]
    public void ALongStationaryHoldDoesNotLookLikeMorePointerActivity()
    {
        var trace = new PointerHistory();
        trace.Observe(new(0, .3, .6, true, true));
        for (int t = 750; t < 125000; t += 750) trace.Observe(new(t, .3, .6));
        trace.Observe(new(127000, .8, .5));
        Assert.Equal(3, trace.Samples.Count);
        Assert.True(trace.Samples[1].Hold);
        Assert.False(trace.Samples[1].Click);
        var plan = new FollowTrack(trace.Samples, 0, 540000, new());
        Assert.Equal(81000, plan.Shots.Single().HoldEnd);
        Assert.Equal(.3, new FollowTrack(trace.Samples, 0, 540000, new(LensMode.CursorOnly, Smooth: false)).At(90000).CursorX, 4);
        Assert.Single(trace.Clicks);
    }

    [Fact]
    public void HiddenSamplesCannotSaveCoordinatesOrClicksAndShapesFollowTheHotspot()
    {
        var trace = new PointerHistory();
        trace.Observe(new(200, .1, .2, true, false, CursorShape.Hand));
        trace.Observe(new(300, .1, .2, true, false, CursorShape.Text));
        trace.Observe(new(800, .8, .8, false, true, CursorShape.Hand));
        trace.Observe(new(799, .1, .2, true, true));
        trace.Observe(new(900, .5, .3, true, true, CursorShape.Cross));
        Assert.Equal(4, trace.Samples.Count);
        Assert.Equal(new PointerSample(800, 0, 0, false), trace.Samples[2]);
        Assert.Single(trace.Clicks);
        var plan = new FollowTrack(trace.Samples, 0, 90000, new(LensMode.CursorOnly));
        Assert.Equal(CursorShape.Hand, plan.At(275).Shape);
        Assert.Equal(CursorShape.Text, plan.At(335).Shape);
        Assert.False(plan.At(850).Visible);
        Assert.Equal(CursorShape.Cross, plan.At(900).Shape);
        Assert.Equal(CursorShape.Dot, plan.Reframe(plan.Style with { Shape = CursorShape.Dot }).At(275).Shape);
    }

    [Theory]
    [InlineData(ClickFeedback.Ripple, 360)]
    [InlineData(ClickFeedback.Glow, 320)]
    [InlineData(ClickFeedback.Pulse, 380)]
    [InlineData(ClickFeedback.Burst, 220)]
    public void ClickAnimationDurationRespectsTheMacPreset(ClickFeedback style, int ms)
    {
        var plan = new FollowTrack([new(0, .5, .5, true, true)], 0, 90000, new(LensMode.CursorOnly, Feedback: style));
        Assert.Equal(.5, plan.At(ms * 45).Ring, 5);
        Assert.Equal(-1, plan.At(ms * 90).Ring);
        Assert.Equal(.82, plan.At(7200).Press, 4);
    }

    [Fact]
    public void AReopenedSplitRetainsTheSamePerShotOverrides()
    {
        var first = new PointerLook(Shots: [new(36000, 175, 0.7, 0.2)]);
        var second = JsonSerializer.Deserialize<PointerLook>(JsonSerializer.Serialize(first))!;
        var id = Guid.NewGuid();
        var edit = new EditSession(id, 540000, first);
        var initial = edit.Current;
        Assert.True(edit.Split(200000));
        var reopened = new EditSession(new Dictionary<Guid, long> { { id, 540000 } },
            edit.Current.Clips.Select((clip, i) => i == 1 ? clip with { Pointer = second } : clip), edit.Current.Look);
        Assert.True(initial.SamePlaybackAs(reopened.Current));
        Assert.True(reopened.SetPointerLook(second with { Shots = [new(36000, 205)] }));
        Assert.False(initial.SamePlaybackAs(reopened.Current));
    }

    [Fact]
    public void LegacyPointerRecordingDefaultsToAnArrow()
    {
        var old = JsonSerializer.Deserialize<PointerSample>("""{"tick":1,"x":0.6,"y":0.6,"visible":true}""", JsonSerializerOptions.Web);
        Assert.Equal(CursorShape.Arrow, old.Shape);
        Assert.False(old.Hold);
        var style = JsonSerializer.Deserialize<PointerLook>("""{"mode":1,"percent":160}""", JsonSerializerOptions.Web)!;
        style.Validate();
        Assert.Equal(CursorShape.Auto, style.Shape);
        Assert.Equal(ClickFeedback.Ripple, style.Feedback);
    }
}
