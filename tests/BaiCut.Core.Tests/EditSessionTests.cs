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

    [Fact]
    public void MergeRestoresContiguousSplitSeamAndUndoReopensIt()
    {
        var session = Start();
        var original = session.Current;
        Assert.True(session.Split(360_000));
        Assert.Equal(2, session.Current.Clips.Count);
        Assert.True(session.CanMergeWithNext(0));
        Assert.False(session.CanMergeWithNext(1));
        Assert.True(session.MergeWithNext(0));
        Assert.Single(session.Current.Clips);
        Assert.Equal(900_000, session.Current.Clips[0].Length);
        Assert.True(session.Current.SamePlaybackAs(original));
        Assert.True(session.Undo());
        Assert.Equal(2, session.Current.Clips.Count);
    }

    [Fact]
    public void PasteAttributesRangeUpdatesMultipleClipsInOneUndoableStep()
    {
        var session = Start();
        Assert.True(session.Split(300_000));
        Assert.True(session.Split(600_000));
        session.Select(0);
        Assert.True(session.SetVolume(0.4));
        Assert.True(session.SetPointerLook(new PointerLook(LensMode.Fixed, 180, X: 0.3, Y: 0.7)));
        var source = session.Selection;
        Assert.True(session.PasteAttributesRange(source, 0, 2, volume: true, pointer: true, caption: false));
        Assert.All(session.Current.Clips, c =>
        {
            Assert.Equal(0.4, c.Volume, 5);
            Assert.Equal(180, c.Pointer?.Percent);
        });
        Assert.True(session.Undo());
        Assert.Equal(1.0, session.Current.Clips[1].Volume, 5);
        Assert.Null(session.Current.Clips[2].Pointer);
    }

    [Fact]
    public void FrameStylesAndVignetteValidateAndPreserveChromeCompatibility()
    {
        var legacy = new CanvasLook(1, 9, 1, 3, 50, Chrome: true);
        Assert.Equal(FrameStyle.WindowLight, legacy.EffectiveFrame);
        Assert.True(legacy.Decorated);

        var browser = new CanvasLook(1, 8, 2, 3, 40, FrameKind: (int)FrameStyle.BrowserDark, Vignette: 35);
        Assert.Equal(FrameStyle.BrowserDark, browser.EffectiveFrame);
        Assert.True(browser.Decorated);

        var session = Start();
        Assert.True(session.SetCanvas(browser));
        Assert.Equal(35, session.Current.Look.Vignette);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(browser with { FrameKind = 9 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(browser with { Vignette = 101 }));

        var graded = browser with { FrameText = "https://baicut.local", Exposure = 15, Contrast = 20, Saturation = -30 };
        Assert.True(graded.ColorGraded);
        Assert.True(session.SetCanvas(graded));
        Assert.Equal("https://baicut.local", session.Current.Look.FrameText);
        Assert.Equal(-30, session.Current.Look.Saturation);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(graded with { Exposure = 51 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(graded with { Contrast = -51 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(graded with { Saturation = 101 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(graded with { FrameText = new string('a', 121) }));
    }

    [Fact]
    public void AppendRangeAddsTrimmedClipAndValidatesBounds()
    {
        var session = Start();
        var second = Guid.NewGuid();
        session.AppendRange(second, 900_000, 180_000, 270_000);
        Assert.Equal(2, session.Current.Clips.Count);
        Assert.Equal(180_000, session.Current.Clips[1].Start);
        Assert.Equal(270_000, session.Current.Clips[1].Length);
        Assert.Equal(1_170_000, session.Current.Duration);
        Assert.Throws<ArgumentOutOfRangeException>(() => session.AppendRange(second, 900_000, 800_000, 200_000));
    }

    [Fact]
    public void DepthAndCropMarginsValidateAndFlagGpuFx()
    {
        var look = new CanvasLook(0, 0, 0, Depth: 45, FocusAngle: -25, CropLeft: 0.1, CropRight: 0.1, CropTop: 0.05, CropBottom: 0.05);
        Assert.True(look.HasCrop);
        Assert.True(look.GpuFx);
        var session = Start();
        Assert.True(session.SetCanvas(look));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(look with { Depth = 101 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(look with { FocusAngle = 91 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(look with { CropLeft = 0.5, CropRight = 0.5 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.SetCanvas(look with { CropTop = double.NaN }));
    }
}
