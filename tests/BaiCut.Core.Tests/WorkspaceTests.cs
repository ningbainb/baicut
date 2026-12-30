namespace BaiCut.Core.Tests;

public sealed class WorkspaceTests
{
    [Fact]
    public void SpatialShotRoundTripsAndSplitsWithoutRestartingItsClock()
    {
        var s = new EditSession(Guid.NewGuid(), 360000);
        var clean = s.Current;
        var shot = new SpatialShot(0, 360000, 23, -32, 16, 82, 65, 450, 500, 40);
        Assert.True(s.SetSpatial([shot]));
        Assert.False(s.Current.SameDecoderInputAs(clean));
        Assert.True(s.Current.SameAudioAs(clean));
        var center = new System.Numerics.Vector2(.5f);
        var frame = shot.At(100000, 16f/9, center);
        var test = new System.Numerics.Vector2(.33f,.65f);
        Assert.True(System.Numerics.Vector2.Distance(test,frame.Unproject(frame.Project(test)))<.00001f);
        Assert.True(System.Numerics.Vector2.Distance(test,shot.At(0,1,center).Project(test))<.00001f);
        Assert.True(s.Split(180000));
        Assert.Equal(shot,Assert.Single(s.Selection.Spatial!));
        Assert.True(s.Undo());
        Assert.Throws<InvalidDataException>(() => s.SetSpatial([shot with { Yaw = 76 }]));
        Assert.True(s.Undo());
        Assert.Same(clean,s.Current);
    }

    [Fact]
    public void AShotCanOptOutOfGlobalTextureAndKeepIndependentAudioHistory()
    {
        var session = new EditSession(Guid.NewGuid(), 270000);
        var film = new LensFinish(LensMaterial.Film);
        session.SetCanvas(session.Current.Look with { Finish = film });
        Assert.True(session.Current.Look.GpuFx);
        Assert.True(session.Split(90000));
        Assert.True(session.Split(180000));
        var before = session.Current;
        Assert.True(session.SetFinish(1, 2, new LensFinish(LensMaterial.None)));
        Assert.True(session.Current.SameAudioAs(before));
        Assert.False(session.Current.SameDecoderInputAs(before));
        Assert.True(session.Current.Look.ForClip(session.Current.Clips[0]).GpuFx);
        Assert.False(session.Current.Look.ForClip(session.Current.Clips[1]).GpuFx);
        Assert.True(session.Undo());
        Assert.Same(before, session.Current);
        Assert.Throws<InvalidDataException>(() => session.SetFinish(0, 2, new LensFinish((LensMaterial)9)));
        Assert.Throws<InvalidDataException>(() => session.SetCanvas(session.Current.Look with { Finish = new(LensMaterial.Crt, 101) }));
        Assert.False((session.Current.Look with { Finish = film with { Strength = 0 } }).GpuFx);
    }

    [Fact]
    public void OverlappingLayersGetSeparateRowsAndHalfOpenEdgesCanReuseARow()
    {
        static LayerClip Clip(LayerType kind,long at,long length)=>new(Guid.NewGuid(),kind,at,length);
        var timeline = new[] { Clip(LayerType.Audio,0,100),Clip(LayerType.Audio,50,50),
            Clip(LayerType.Audio,100,100),Clip(LayerType.Photo,20,20) };
        var lanes = LayerLanes.Pack(timeline,false);
        Assert.Equal(3,lanes.Count);
        var audio=lanes.First(l=>l.Kind==LayerType.Audio);
        Assert.Equal(timeline[0],audio.Hit(99));
        Assert.Equal(timeline[2],audio.Hit(100));
        Assert.Null(audio.Hit(200));
        Assert.Equal(4,lanes.Sum(l=>l.Items.Count));
    }

    [Fact]
    public void AppendingAProjectRetainsEditsAndOffsetsLayersAndCuesAsOneUndo()
    {
        var a = new EditSession(Guid.NewGuid(),90000);
        var b = new EditSession(Guid.NewGuid(),270000);
        b.Split(90000);
        b.SetLayer(new LayerClip(Guid.NewGuid(),LayerType.Video,45000,180000));
        b.SetDialogue(new([new(Guid.NewGuid(),0,60000,"字幕","Caption")]));
        var original=a.Current;
        Assert.True(a.AppendProject(b));
        Assert.Equal(360000,a.Current.Duration);
        Assert.Equal(3,a.Current.Clips.Count);
        Assert.Equal(135000,a.Current.Layers[0].Start);
        Assert.Equal("Caption",a.Current.Dialogue.At(90000)?.Secondary);
        Assert.True(a.Undo());
        Assert.Same(original,a.Current);
        Assert.True(a.Redo());
        Assert.Equal(3,a.Current.Clips.Count);
    }

    [Fact]
    public void ReframeIsNonDestructiveAndDoesNotInvalidateTheAudioAnalysis()
    {
        var edit=new EditSession(Guid.NewGuid(),90000);
        var layer=new LayerClip(Guid.NewGuid(),LayerType.Video,0,90000);
        edit.SetLayer(layer);
        var before=edit.Current;
        var framed=layer with { Framing=new VideoFraming(200,20,80) };
        Assert.True(edit.SetLayer(framed));
        Assert.True(before.SameAudioAs(edit.Current));
        Assert.False(before.SamePlaybackAs(edit.Current));
        var bounds=framed.Framing!.Value.Bounds;
        Assert.Equal(.1,bounds.Left,6);
        Assert.Equal(.4,bounds.Top,6);
        Assert.Equal(.5,1-bounds.Left-bounds.Right,6);
        Assert.Throws<InvalidDataException>(()=>edit.SetLayer(layer with { Framing = new VideoFraming(500,0,0) }));
        Assert.True(edit.Undo());
        Assert.Same(before,edit.Current);
    }

    [Theory]
    [InlineData(840,600)]
    [InlineData(1024,720)]
    [InlineData(1200,760)]
    [InlineData(1664,1080)]
    public void PreservePreviewBudgetWithTwoOversizedPanels(int width, int height)
    {
        var fit = WorkspaceLayout.Fit(width,height,true,true,480,480,640);
        Assert.True(width - 52 - fit.Library - fit.Inspector >= 402);
        Assert.True(fit.Library >= 220);
        Assert.True(fit.Inspector == 0 || fit.Inspector >= 240);
        Assert.InRange(fit.Timeline,150,height-252);
        Assert.Equal(322, WorkspaceLayout.Fit(1664,1024,false,true).Inspector);
        Assert.Equal(316, WorkspaceLayout.Fit(1664,1024,true,true).Library);
    }
}
