namespace BaiCut.Core.Tests;

public class FollowingTests
{
    private static PointerSample P(double t, double x, double y, bool click = false) => new((long)(t * 90000), x, y, true, click);
    private static FollowTrack Plan(PointerSample[] points, LensMode mode = LensMode.Clicks, int mag = 160) =>
        new(points, 0, 900000, new PointerLook(mode, mag));

    [Fact]
    public void PointerBridgesRemovedTimeWithoutMovingTheViewportOrTheClick()
    {
        var style = new PointerLook(LensMode.CursorOnly, Smooth:false);
        PointerSample[] keys = [P(0,.1,.3), P(1,.2,.3), P(2,.9,.8), P(2.125,.9,.8,true)];
        var first = new FollowTrack(keys,0,90000,style);
        var next = new FollowTrack(keys,180000,90000,style);
        var pair = FollowTrack.Join(first,next,true);
        Assert.InRange(pair.Before.At(89999).CursorX,.15,.9);
        Assert.Equal(pair.Before.At(89999).CursorX,pair.After.At(0).CursorX,3);
        Assert.Equal(.9,pair.After.At(11250).CursorX,6);
        Assert.Equal(0,pair.After.At(11250).Ring,6);
        Assert.Equal(1,pair.After.At(0).Scale);
        Assert.Equal(.9,next.At(0).CursorX,6);
        var earlier = pair.After.At(500);
        Assert.InRange(earlier.CursorX,pair.After.At(0).CursorX,.9);
        Assert.Equal(earlier,pair.After.At(500));
    }

    [Fact]
    public void NoBridgeOnAnUncutPathOrInvisiblePointer()
    {
        var look = new PointerLook(LensMode.CursorOnly);
        var a = new FollowTrack([P(0,.1,.3)],0,90000,look);
        var b = new FollowTrack([P(1,.6,.6)],90000,90000,look);
        Assert.Same(b,FollowTrack.Join(a,b,false).After);
        var hidden = new FollowTrack([P(2,.7,.6)],180000,90000,look with { Visible = false });
        Assert.Same(hidden,FollowTrack.Join(a,hidden,true).After);
    }

    [Fact]
    public void StartsBeforeClickAndWaitsForContinuousMotionBeforeEasingOut()
    {
        var plan = Plan([P(.3, .25, .4), P(1, .25, .4, true), P(1.75, .35, .4), P(2.4, .7, .4), P(3.32, .73, .4), P(4.3, .9, .5)]);
        var shot = Assert.Single(plan.Shots);
        Assert.Equal(58500, shot.Begin);
        Assert.Equal(436500, shot.HoldEnd);
        Assert.Equal(499500, shot.End);
        Assert.Equal(1, plan.At(58000).Scale, 5);
        Assert.InRange(plan.At(90000).Scale, 1.01, 1.6);
        Assert.Equal(1.6, plan.At(360000).Scale, 5);
        Assert.Equal(1, plan.At(550000).Scale, 5);
    }

    [Fact]
    public void StabilizationHoldsSmallMovesAndFollowsOnlyTheAxisLeavingTheRestArea()
    {
        var plan = Plan([P(.8, .36, .45, true), P(1.5, .38, .44), P(2, .48, .44), P(2.1, .9, .48), P(2.9, .9, .47), P(3.4, .9, .48)]);
        var from = plan.At(142000);
        var within = plan.At(180000);
        var after = plan.At(278000);
        Assert.Equal(from.Left, within.Left, 4);
        // At 120 Hz the pan advances from .36 to .55, then to .76. Beyond .70
        // the Mac safe framing rule keeps the focus at .70 on the destination.
        Assert.InRange(after.Left, .76 - .7 / 1.6 - .0002, .76 - .7 / 1.6 + .0002);
        Assert.Equal(from.Top, after.Top, 3);
        Assert.InRange(after.CursorX, 0, 1);
        Assert.Equal(1.6, after.Scale, 4);
        Assert.Equal(within, plan.At(180000));
    }

    [Fact]
    public void FollowCanRunWithoutClicksAndChangesStayInsideThePicture()
    {
        var points = new[] { P(0, .04, .1), P(1, .04, .05), P(1.2, .93, .99), P(3, .9, .92) };
        var idle = Plan(points);
        Assert.Empty(idle.Shots);
        var plan = Plan(points, LensMode.Continuous, 225);
        foreach (int t in Enumerable.Range(0, 600))
        {
            var frame = plan.At(t * 1500L);
            Assert.InRange(frame.Left, 0, 1 - 1 / frame.Scale + 1e-9);
            Assert.InRange(frame.Top, 0, 1 - 1 / frame.Scale + 1e-9);
        }
        Assert.True(plan.At(235000).Left > plan.At(85000).Left + .42);
    }

    [Fact]
    public void ANewTakeNeverAnticipatesADeletedClick()
    {
        var plan = new FollowTrack([P(.95, .4, .6, true), P(1.4, .1, .9), P(3.1, .9, .3, true)], 90000, 180000, new());
        Assert.Empty(plan.Shots);
        var move = plan.At(80000);
        Assert.Equal(1, move.Scale);
        Assert.True(move.Visible);
        Assert.Equal(.1, move.CursorX, 2);
    }

    [Fact]
    public void AdjacentClicksDoNotPulseAndAHiddenPointerStaysHidden()
    {
        var plan = Plan([P(.6, .5, .5, true), P(1.7, .78, .75, true), new(170000, 0, 0, false), P(5, .2, .2, true)]);
        Assert.Equal(2, plan.Shots.Count);
        Assert.Equal(1.6, plan.At(150000).Scale, 4);
        Assert.False(plan.At(200000).Visible);
        Assert.InRange(plan.At(160000).Ring, 0, .99);
        Assert.True(plan.At(460000).Visible);
    }
    [Fact]
    public void ZeroPhaseFilterHitsEachMouseDownAndDoesNotLagOnFastMoves()
    {
        var keys = Enumerable.Range(0, 121).Select(i => new PointerSample(i * 1500, .1 + i / 150d, .3 + .06 * Math.Sin(i * .1), true, i == 50 || i == 55)).ToArray();
        var lens = new FollowTrack(keys, 0, 300000, new(LensMode.CursorOnly));
        foreach (int i in new[] { 50, 55 })
        {
            var hit = lens.At(i * 1500);
            Assert.Equal(keys[i].X, hit.CursorX, 6);
            Assert.Equal(keys[i].Y, hit.CursorY, 6);
        }
        Assert.InRange(Math.Abs(lens.At(132000).CursorX - keys[88].X), 0, .001);
        Assert.InRange(lens.At(133000).Angle, -.2, 0);
        var hidden = new FollowTrack(keys, 0, 450000, new(LensMode.CursorOnly, HideWhenIdle: true));
        Assert.False(hidden.At(330000).Visible);
        Assert.True(hidden.At(145000).Visible);
    }

    [Fact]
    public void CursorPressAnimationIsAnchoredEvenWithRingsOff()
    {
        var path = new FollowTrack([P(0, .2, .3, true)], 0, 90000, new(LensMode.CursorOnly, Rings: false));
        Assert.Equal(.82, path.At(7200).Press, 3);
        Assert.Equal(-1, path.At(7200).Ring);
        Assert.Equal(1, path.At(23400).Press);
        Assert.Equal(.2, path.At(7200).CursorX, 5);
    }

    [Fact]
    public void CameraCurveDoesNotPrecomputeTheCursorOrCameraAndMatchesWarmedFrames()
    {
        var plan = Plan([P(0, .3, .45), P(.8, .38, .42, true), P(1.9, .94, .32), P(2.2, .87, .15, true)]);
        var samples = Enumerable.Range(0, 310).Select(i => plan.ScaleAt(i * 1500L)).ToArray();
        Assert.False(plan.Prepared);
        var alternative = plan.Reframe(plan.Style with { Ink = 2, Tilt = 4 });
        plan.Prepare();
        Assert.True(plan.Prepared);
        for (int i = 0; i < samples.Length; i++)
        {
            var pose = plan.At(i * 1500L);
            Assert.Equal(samples[i], pose.Scale, 6);
            Assert.Equal(pose.CursorX, alternative.At(i * 1500L).CursorX, 6);
        }
        var disabled = plan.Reframe(plan.Style with { Shots = [new ShotAdjustment(72000, 160, Disabled: true)] });
        Assert.All(Enumerable.Range(0, 200), i => Assert.Equal(1, disabled.ScaleAt(i * 1500L)));
    }

    [Fact]
    public void ASeekOrStyleChangeNeverAltersTheMovieOrAudio()
    {
        var session = new EditSession(Guid.NewGuid(), 900000);
        var original = session.Current;
        Assert.True(session.SetPointerLook(new(LensMode.Continuous, 190)));
        Assert.False(original.SamePlaybackAs(session.Current));
        Assert.True(original.SameAudioAs(session.Current));
        Assert.True(session.Split(410000));
        Assert.All(session.Current.Clips, c => Assert.Equal(190, c.Pointer?.Percent));
        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.Same(original, session.Current);
    }

    [Fact]
    public void MotionFeelAndEasingCurvesProduceMonotonicBoundedTransitions()
    {
        foreach (var feel in Enum.GetValues<LensFeel>())
        foreach (var easing in Enum.GetValues<LensEasing>())
        {
            var look = new PointerLook(LensMode.Clicks, 180, TransitionMs: 600, HoldMs: 800, Feel: feel, Easing: easing);
            var plan = new FollowTrack([P(1.0, .4, .5, true)], 0, 450000, look);
            var shot = Assert.Single(plan.Shots);
            Assert.Equal(1, plan.ScaleAt(Math.Max(0, shot.Begin - 1)), 5);
            Assert.Equal(1.8, plan.ScaleAt((shot.Begin + 600 * 90 + shot.HoldEnd) / 2), 4);
            Assert.Equal(1, plan.ScaleAt(Math.Min(449999, shot.End + 1)), 5);
            double mid = plan.Ease(0.5);
            Assert.InRange(mid, 0, 1);
            Assert.Equal(0, plan.Ease(0), 6);
            Assert.Equal(1, plan.Ease(1), 6);
        }
        Assert.Equal(0.5, FollowTrack.Bezier(0.65, 0, 0.35, 1, 0.5), 2);
        Assert.Equal(0.5, FollowTrack.Bezier(0.82, 0, 0.18, 1, 0.5), 2);
    }

    [Fact]
    public void AdjacentShotsHandOffWithoutDippingToFullFrame()
    {
        var look = new PointerLook(LensMode.Clicks, 160, TransitionMs: 700, HoldMs: 900,
            Shots: [new ShotAdjustment(90000, 150), new ShotAdjustment(225000, 200)]);
        var plan = new FollowTrack([P(1.0, .25, .5, true), P(2.5, .75, .5, true)], 0, 450000, look);
        var shot = Assert.Single(plan.Shots);
        Assert.Equal(150, shot.Percent);
        for (long t = 121500; t <= shot.HoldEnd; t += 4500)
        {
            double s = plan.At(t).Scale;
            Assert.InRange(s, 1.49, 1.51);
        }
    }
}
