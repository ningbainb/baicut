namespace BaiCut.Core.Tests;

public sealed class KeyboardHintTests
{
    [Fact]
    public void WindowsTruncateOverlapAndEvaluateSmoothVisibility()
    {
        var events = new KeyboardEvent[]
        {
            new(90_000, KeyboardActivity.Copy),
            new(135_000, KeyboardActivity.Paste) // 0.5 s later -> truncates Copy window
        };
        var windows = KeyboardHintTrack.BuildWindows(events, 900_000);
        Assert.Equal(2, windows.Count);
        Assert.Equal(135_000, windows[0].End);
        Assert.Equal(135_000 + 94_500, windows[1].End);

        Assert.Null(KeyboardHintTrack.Evaluate(windows, 89_000));
        var active = KeyboardHintTrack.Evaluate(windows, 112_000);
        Assert.NotNull(active);
        Assert.Equal("Ctrl", active.Value.ModifierText);
        Assert.Equal("C", active.Value.KeyText);
        Assert.InRange(active.Value.Visibility, 0.5, 1.0);

        var paste = KeyboardHintTrack.Evaluate(windows, 175_000);
        Assert.NotNull(paste);
        Assert.Equal("V", paste.Value.KeyText);
        Assert.Null(KeyboardHintTrack.Evaluate(windows, 250_000));
    }

    [Fact]
    public void EditedHintsFollowCutsAndAppendsAndDoNotReappearAfterRemoval()
    {
        var session = new EditSession(Guid.NewGuid(), 180_000);
        var manual = new KeyboardHintLook(Enabled: true)
        {
            Edits = [new(20_000, 70_000, KeyboardActivity.Copy), new(110_000, 130_000, KeyboardActivity.Cut)]
        };
        Assert.True(session.SetKeys(manual));
        Assert.True(session.Trim(40_000, 0));
        Assert.Equal(new KeyboardWindow(0, 30_000, KeyboardActivity.Copy), session.Current.Keys.Edits![0]);
        Assert.True(session.Split(50_000));
        Assert.Equal(new KeyboardWindow(20_000, 40_000, KeyboardActivity.Cut), Assert.Single(session.Range(1,1).Keys.Edits!));
        var next = new EditSession(Guid.NewGuid(), 90_000);
        Assert.True(session.AppendProject(next, id => [new(30_000, KeyboardActivity.Save)]));
        Assert.Equal(new KeyboardWindow(170_000, 230_000, KeyboardActivity.Save), session.Current.Keys.Edits![2]);
        Assert.True(session.Undo());
        Assert.Equal(2, session.Current.Keys.Edits!.Count);
        Assert.True(session.SetKeys(manual with { Edits = [] }));
        Assert.Empty(KeyboardHintTrack.Resolve(session.Current, _ => [new(0, KeyboardActivity.Cut)]));
        Assert.Throws<InvalidDataException>(() => session.SetKeys(manual with { Edits = [new(0, 150_000, KeyboardActivity.Cut)] }));
        Assert.Throws<InvalidDataException>(() => session.SetKeys(manual with { Edits = [new(0, 50, KeyboardActivity.Copy), new(45, 100, KeyboardActivity.Paste)] }));
    }

    [Fact]
    public void TimelineEventsFollowTrimAndSplitAndKeysSupportUndo()
    {
        var src = Guid.NewGuid();
        var session = new EditSession(src, 900_000);
        Assert.True(session.Trim(90_000, 0));
        var mapped = KeyboardHintTrack.BuildTimelineEvents(session.Current,
            id => id == src ? [new(50_000, KeyboardActivity.Cut), new(180_000, KeyboardActivity.Save)] : null);
        var single = Assert.Single(mapped);
        Assert.Equal(90_000, single.Tick);
        Assert.Equal(KeyboardActivity.Save, single.Activity);

        var before = session.Current;
        Assert.True(session.SetKeys(new KeyboardHintLook(Enabled: true, Scale: 120, Opacity: 90, BackgroundOpacity: 75)));
        Assert.False(session.Current.SamePlaybackAs(before));
        Assert.True(session.Current.SameDecoderInputAs(before));
        Assert.True(session.Undo());
        Assert.True(session.Current.SamePlaybackAs(before));
        Assert.Throws<InvalidDataException>(() => session.SetKeys(new KeyboardHintLook(Enabled: true, Scale: 200)));
    }
}
