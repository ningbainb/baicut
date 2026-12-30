namespace BaiCut.Core.Tests;

public sealed class StudioTests
{
    [Fact]
    public void DraggingBackwardsAndOutsideKeepsCropWithinDisplay()
    {
        var result = CaptureRegion.FromCorners(1920, 1080, 2100, 975, 191, 105);
        Assert.Equal(new FrameRect(192, 106, 1728, 868), result);
        Assert.Null(CaptureRegion.FromCorners(1920, 1080, 45, 0, 5, 400));
        Assert.Null(CaptureRegion.FromCorners(1920, 1080, -1, -1, -9, -9));
        Assert.False(CaptureRegion.Contains(1280, 720, result!.Value));
    }

    [Fact]
    public void CaptionsAreOneUndoableEditAcrossAnExistingCut()
    {
        var session = new EditSession(Guid.NewGuid(), 540000);
        session.Split(180000);
        var before = session.Current;
        var cues = Subtitles.Parse("1\n00:00:01,000 --> 00:00:02,750\n你好\nHello\n\n2\n00:00:03,000 --> 00:00:05,000\nCafé\n");
        Assert.True(session.ApplySubtitles(cues));
        Assert.True(session.Current.SamePlaybackAs(before));
        Assert.Equal(6, session.Current.Clips.Count);
        var roundtrip = Subtitles.Parse(Subtitles.Encode(session.Current));
        Assert.Equal(cues.ToArray(), roundtrip.ToArray());
        Assert.True(session.StyleCaptions(1, 2, 1));
        Assert.Equal(cues.ToArray(), Subtitles.Parse(Subtitles.Encode(session.Current)).ToArray());
        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.Same(before, session.Current);
    }

    [Fact]
    public void InvalidSubtitlesDoNotDamageCurrentEdit()
    {
        Assert.Throws<InvalidDataException>(() => Subtitles.Parse("1\n00:00:05,000 --> 00:00:02,000\n错误"));
        var session = new EditSession(Guid.NewGuid(), 900000);
        Assert.False(session.ApplySubtitles([new Subtitle(1000000, 1100000, "off")]));
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void OverlayIntersectsTheExportRangeAndRemainsUndoable()
    {
        var session = new EditSession(Guid.NewGuid(), 900000);
        session.Split(180000);
        session.Split(630000);
        var asset = new LayerClip(Guid.NewGuid(), LayerType.Video, 90000, 270000);
        var old = session.Current;
        session.SetLayer(asset);
        Assert.False(old.SamePlaybackAs(session.Current));
        var clip = session.Range(1, 1).Layers.Single();
        Assert.Equal(0, clip.Start);
        Assert.Equal(90000, clip.Offset);
        Assert.Equal(180000, clip.Length);
        Assert.True(session.Undo());
        Assert.Empty(session.Current.Layers);
        Assert.True(session.Redo());
        Assert.True(session.RemoveLayer(asset.Id));
    }

    [Fact]
    public void SelectedExportHasOnlyTheRequestedSpan()
    {
        var session = new EditSession(Guid.NewGuid(), 900000);
        session.Split(180000); session.Split(630000);
        var result = session.Range(1, 1);
        Assert.Equal(450000, result.Duration);
        Assert.Equal(180000, result.Map.Resolve(0)!.Value.Ticks);
        Assert.Equal(900000, session.Current.Duration);
    }
}
