namespace BaiCut.Core.Tests;

public sealed class EditSessionTests
{
    private static readonly Guid Source = Guid.NewGuid();
    private static EditSession Start() => new(Source, 900_000);

    [Fact]
    public void SplitDeleteRippleUndoAndRedoPreserveTheOriginalSpan()
    {
        var session = Start();
        Assert.True(session.Split(270_000));
        Assert.True(session.Split(630_000));
        session.Select(1);
        Assert.True(session.Delete());
        Assert.Equal(540_000, session.Current.Duration);
        Assert.Equal(630_000, session.Current.Map.Resolve(270_000)!.Value.Ticks);
        Assert.True(session.Undo());
        Assert.Equal(3, session.Current.Clips.Count);
        Assert.True(session.Undo());
        Assert.Equal(2, session.Current.Clips.Count);
        Assert.True(session.Redo());
        Assert.Equal(3, session.Current.Clips.Count);
        Assert.True(session.SetVolume(.25));
        Assert.False(session.CanRedo);
    }

    [Fact]
    public void SplitRetainsCaptionWithoutChangingDecodedMedia()
    {
        var edits = Start();
        var initial = edits.Current;
        var title = new ClipText("BaiCut", 1, 2, 1);
        Assert.True(edits.SetText(title));
        Assert.True(edits.Split(225_000));
        Assert.Equal(title, edits.Selection.Caption);
        Assert.True(edits.Current.SamePlaybackAs(initial));
        Assert.True(edits.SetText(null));
        Assert.True(edits.Current.SamePlaybackAs(initial));
        Assert.True(edits.Trim(12000, 0));
        Assert.False(edits.Current.SamePlaybackAs(initial));
        Assert.True(edits.Undo());
        Assert.True(edits.Current.SamePlaybackAs(initial));
        Assert.True(edits.SetVolume(.5));
        Assert.False(edits.Current.SamePlaybackAs(initial));
    }

    [Fact]
    public void TrimAndDuplicateNeverTouchSourceAndHistoryStaysValid()
    {
        var session = Start();
        Assert.False(session.Delete());
        Assert.False(session.Split(0));
        Assert.False(session.Split(899_999));
        Assert.True(session.Trim(45_000, 100_000));
        Assert.False(session.Trim(999_999, 0));
        Assert.True(session.Duplicate());
        Assert.NotEqual(session.Current.Clips[0].Id, session.Current.Clips[1].Id);
        Assert.True(session.Move(-1));
        Assert.Equal(45_000, session.Current.Clips[0].Start);
        Assert.Equal(1_510_000, session.Current.Duration);
        Assert.Equal(0, session.Selected);
    }

    [Fact]
    public void EditsAndPresentationShareAStableSnapshot()
    {
        var session = Start();
        var other = Guid.NewGuid();
        session.Append(other, 450_000);
        Assert.Equal(other, session.Current.Map.Resolve(900_000)!.Value.SourceId);
        var before = session.Current;
        Assert.True(session.SetCanvas(new CanvasLook(2, 15, 3)));
        Assert.Equal(new CaptureSize(1080, 1920), session.Current.Look.Output(1920, 1080, 1080));
        Assert.True(session.Undo());
        Assert.Same(before, session.Current);
        Assert.Equal(1, session.Current.Find(1_350_000));
        Assert.Equal(TimeSpan.FromSeconds(15), EditSession.Time(session.Current.Duration));
    }
}
