namespace BaiCut.Core.Tests;

public sealed class LinkedEditsTests
{
    [Fact]
    public void RemovingMiddleMovesOverlaysAndSkipsDeletedAudio()
    {
        var edit = new EditSession(Guid.NewGuid(), 900000);
        var track = new LayerClip(Guid.NewGuid(), LayerType.Video, 0, 900000, 34000);
        edit.SetLayer(track);
        edit.Split(270000);
        edit.Split(450000);
        edit.Select(1);
        Assert.True(edit.Delete());
        var parts = edit.Current.Layers;
        Assert.Equal(2, parts.Count);
        Assert.Equal(270000, parts[0].Length);
        Assert.Equal(270000, parts[1].Start);
        Assert.Equal(484000, parts[1].Offset);
        Assert.Equal(track.Id, parts[1].MediaId);
        Assert.NotEqual(parts[0].Id, parts[1].Id);
        Assert.True(edit.Undo());
        Assert.Equal(track, edit.Current.Layers.Single());
    }

    [Fact]
    public void TrimAndReorderFollowRecordedAudio()
    {
        var edit = new EditSession(Guid.NewGuid(), 900000);
        var track = new LayerClip(Guid.NewGuid(), LayerType.Narration, 270000, 450000);
        edit.SetLayer(track);
        edit.Split(270000);
        Assert.True(edit.Trim(90000, 0));
        var trimmed = edit.Current.Layers.Single();
        Assert.Equal(90000, trimmed.Offset);
        Assert.Equal(360000, trimmed.Length);
        edit.Move(-1);
        Assert.Equal(0, edit.Current.Layers.Single().Start);
    }

    [Fact]
    public void SeparatingTracksMutesOnlyThisInstanceAndUndoesAsOneStep()
    {
        var edit = new EditSession(Guid.NewGuid(), 900000);
        edit.Split(270000);
        var original = edit.Current;
        Assert.True(edit.SetStems(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(2, edit.Current.Layers.Count);
        Assert.Equal(1, edit.Current.Clips[0].Volume);
        Assert.Equal(0, edit.Selection.Volume);
        Assert.All(edit.Current.Layers, l =>
        {
            Assert.True(l.AudioOnly);
            Assert.Equal(270000, l.Start);
            Assert.Equal(270000, l.Offset);
            Assert.Equal(630000, l.Length);
        });
        Assert.True(edit.Undo());
        Assert.Same(original, edit.Current);
    }

    [Fact]
    public void CanvasFramesSurviveRangeAndUndoWithoutChangingTheEditClock()
    {
        var edit = new EditSession(Guid.NewGuid(), 450000);
        var scene = new CanvasLook(1, 9, 2, 3, 45, true);
        Assert.True(edit.SetCanvas(scene));
        Assert.True(edit.Current.Look.Decorated);
        Assert.Equal(scene, edit.Range(0, 0).Look);
        Assert.Throws<ArgumentOutOfRangeException>(() => edit.SetCanvas(scene with { Radius = 150 }));
        Assert.True(edit.Undo());
        Assert.False(edit.Current.Look.Decorated);
        Assert.Equal(450000, edit.Current.Duration);
    }

    [Fact]
    public void CaptionEdgeEditsNeverTrimActualVideo()
    {
        var edit = new EditSession(Guid.NewGuid(), 900000);
        edit.Split(270000);
        edit.SetText(new("B"));
        var before = edit.Current;
        Assert.True(edit.SlideBoundary(1, 350000));
        Assert.Equal(350000, edit.Selection.Start);
        Assert.Equal(350000, edit.Current.Clips[0].Length);
        Assert.True(before.SamePlaybackAs(edit.Current));
        Assert.False(edit.SlideBoundary(1, 899990));
        edit.CopyAfter(edit.Current.Clips[0]);
        Assert.False(edit.SlideBoundary(2, 600000));
    }
}
