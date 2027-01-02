namespace BaiCut.Core.Tests;

public sealed class WorkspaceTests
{
    [Fact]
    public void SourceRegionsSpanRealCutsWithoutMovingTheAudioOrRestartingTheFade()
    {
        var first=Guid.NewGuid(); var second=Guid.NewGuid();
        var project=new EditSession(first,90000);
        project.AppendRange(second,360000,180000,90000);
        var old=project.Current;
        var effect=new ScreenRegion(45000,135000,.2,.25,.3,.28,RegionKind.Spotlight,Transition:RegionTransition.Smooth);
        Assert.True(project.AddRegion(effect));
        var now=project.Current;
        Assert.False(now.SameDecoderInputAs(old));
        Assert.True(now.SameAudioAs(old));
        var left=Assert.Single(now.Clips[0].Regions!);
        var right=Assert.Single(now.Clips[1].Regions!);
        Assert.Equal(135000L,right.Start);
        Assert.Equal(left.Envelope(90000),right.Envelope(180000));
        Assert.Equal(0,right.Envelope(225000));
        Assert.Throws<InvalidDataException>(()=>project.SetRegions([effect with { Width=double.NaN }]));
        Assert.True(project.Undo());
        Assert.Same(old,project.Current);
    }

    [Fact]
    public void MergingASeamCannotSilentlyDiscardAnIndependentShot()
    {
        var s = new EditSession(Guid.NewGuid(),360000);
        Assert.True(s.Split(180000));
        Assert.True(s.CanMergeWithNext(0));
        Assert.True(s.SetSpatial([new SpatialShot(180000,360000)]));
        Assert.False(s.MergeWithNext(0));
        Assert.True(s.Undo());
        Assert.True(s.CanMergeWithNext(0));
    }

    [Fact]
    public void TitleFaceOnlyChangesTheRequestedRangeAndKeepsTheSharedDecoder()
    {
        var s=new EditSession(Guid.NewGuid(),360000);
        var original=s.Current;
        Assert.True(s.TitleRange(90000,270000,"标题",TitleFace.Serif));
        var title=s.Current.Clips[1];
        Assert.Equal(TitleFace.Serif,title.Caption!.Face);
        Assert.True(title.NeedsSchema11);
        Assert.Null(s.Current.Clips[0].Caption);
        Assert.Null(s.Current.Clips[2].Caption);
        Assert.True(s.Current.SameDecoderInputAs(original));
        Assert.True(s.Undo());
        Assert.Same(original,s.Current);
    }

    [Fact]
    public void ReceivingCameraReplacesTheOldReturnInBothDirections()
    {
        var look=new PointerLook(LensMode.Fixed,Moves:[
            new(0,90000,.5,.5,200,500,200),
            new(180000,270000,.5,.5,160,500,300)]);
        var lens=new FollowTrack([],0,360000,look);
        SpatialShot[] shots=[new(90000,207000,EnterMs:500,ExitMs:300,Easing:LensEasing.Linear)];
        Assert.Equal(2,lens.At(90000,shots).Scale,4);
        Assert.Equal(1.5,lens.At(112500,shots).Scale,4);
        Assert.Equal(1,lens.At(135000,shots).Scale,4);
        var half=SpatialShot.Sample(shots,202500,1.6f,new(.5f),lens);
        Assert.InRange(half!.Value.Plane.Weight,.499f,.501f);
        Assert.Null(SpatialShot.Sample(shots,225000,1.6f,new(.5f),lens));
        Assert.Equal(1.5,lens.At(112500,shots).Scale,4);
        var s=new EditSession(Guid.NewGuid(),180000);
        Assert.True(s.Split(90000));
        Assert.True(s.AddZoom(new(45000,135000,.3,.4)));
        Assert.All(s.Current.Clips,c=>Assert.True(c.NeedsSchema12));
        Assert.True(s.Undo());
        Assert.All(s.Current.Clips,c=>Assert.Null(c.Pointer));
    }

    [Fact]
    public void OpeningSpansCutsAndPreservesExistingCameraEdits()
    {
        var s=new EditSession(Guid.NewGuid(),270000);
        Assert.True(s.Split(45000));
        Assert.True(s.AddSpatial(new(120000,180000)));
        Assert.False(s.SetOpening(OpeningCamera.Focus,140000));
        foreach(var preset in Enum.GetValues<OpeningCamera>())
        {
            Assert.True(s.SetOpening(preset,90000,ElementCurve.Smooth));
            var a=s.Current.Clips[0].Spatial![0];
            Assert.Equal(a,s.Current.Clips[1].Spatial![0]);
            var plane=a.At(89999,1.6f,new(.5f));
            Assert.InRange(plane.Weight,0,.001f);
            Assert.True(s.SetOpening(null,90000));
            Assert.Null(s.Current.Clips[0].Spatial);
            Assert.Single(s.Current.Clips[1].Spatial!);
        }
    }

    [Fact]
    public void TouchingShotsInheritPoseAndShutterEvenWhenSeekingBackward()
    {
        var from=new SpatialShot(0,90000,Yaw:38,Roll:170,Scale:125,Shutter:70,X:30);
        var to=new SpatialShot(90300,270000,Yaw:-34,Roll:-170,Scale:85,Shutter:10,X:60,SlowPush:true);
        SpatialFrame At(long t)=>SpatialShot.Sample([from,to],t,1.6f,new(.5f))!.Value;
        Assert.Equal(10,At(to.End-to.ExitMs*90).Shutter);
        var a=At(90000); var b=At(90300);
        Assert.Equal(70,b.Shutter);
        Assert.True(System.Numerics.Vector2.Distance(a.Plane.A,b.Plane.A)<.0001f);
        Assert.True(System.Numerics.Vector2.Distance(a.Plane.Pivot,b.Plane.Pivot)<.0001f);
        var mid=At((to.Start+to.End-to.ExitMs*90)/2);
        Assert.InRange(mid.Shutter,39.99f,40.01f);
        Assert.True(mid.Plane.A.X<0);
        Assert.Equal(b,At(90300));
        Assert.Throws<InvalidDataException>(()=>SpatialShot.Validate([to with {Curve=new(0,1,float.NaN,0)}]));
    }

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
    [InlineData(WorkspaceLayout.MinimumBoth-1,600)]
    [InlineData(WorkspaceLayout.MinimumBoth,600)]
    [InlineData(1024,720)]
    [InlineData(1200,760)]
    [InlineData(1664,1080)]
    public void PreservePreviewBudgetWithTwoOversizedPanels(int width, int height)
    {
        var fit = WorkspaceLayout.Fit(width,height,true,true,480,480,640);
        Assert.True(width - WorkspaceLayout.Rail - fit.Library - fit.Inspector >= 402);
        Assert.True(fit.Library >= 220);
        Assert.True(width < WorkspaceLayout.MinimumBoth ? fit.Inspector == 0 : fit.Inspector >= 240);
        Assert.InRange(fit.Timeline,150,height-252);
        Assert.Equal(322, WorkspaceLayout.Fit(1664,1024,false,true).Inspector);
        Assert.Equal(316, WorkspaceLayout.Fit(1664,1024,true,true).Library);
    }
}
