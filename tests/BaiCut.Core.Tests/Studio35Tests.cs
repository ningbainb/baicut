using BaiCut.Core;
using System.Numerics;

namespace BaiCut.Core.Tests;

public sealed class Studio35Tests
{
    [Fact]
    public void EmptyWorkspaceKeepsAspectAndRateUntilFirstMedia()
    {
        var plan=new ProjectSetup(2,60);
        var session=plan.Begin(Guid.NewGuid(),270000,null);
        Assert.Equal(2,session.Current.Look.Aspect);
        Assert.Equal(60,plan.FrameRate);
        Assert.Throws<InvalidDataException>(()=>new ProjectSetup(9,30).Validate());
        Assert.Throws<InvalidDataException>(()=>new ProjectSetup(1,11).Validate());
        Assert.Equal(60,System.Text.Json.JsonSerializer.Deserialize<ProjectSetup>(
            System.Text.Json.JsonSerializer.Serialize(plan)).FrameRate);
    }

    [Fact]
    public void TypingHasTheMacHoldAndIndependentSoundAndPicture()
    {
        var events=new[]{new KeyboardEvent(9000,KeyboardActivity.Typing),new KeyboardEvent(144000,KeyboardActivity.Typing)};
        var window=Assert.Single(KeyboardHintTrack.BuildWindows(events,450000));
        Assert.Equal(144000+112500,window.End);
        Assert.Equal(5,KeyboardHintTrack.Evaluate([window],24000)!.Value.TypingPose);
        var state=new EditSession(Guid.NewGuid(),450000);
        state.SetSounds(new(){Typing=TypingVoice.Mechanical,TypingVolume=34});
        state.SetKeys(new KeyboardHintLook(true){Edits=[window with{Hidden=true}]});
        var saved=state.Current;
        Assert.Null(KeyboardHintTrack.Evaluate(saved.Keys.Edits!,18000));
        Assert.Equal(2,InteractionSoundSynth.CollectCues(saved,_=>null,_=>null,_=>events).Count);
        state.SetKeys(saved.Keys with{Edits=[window with{Muted=true}]});
        Assert.Empty(InteractionSoundSynth.CollectCues(state.Current,_=>null,_=>null,_=>events));
        Assert.False(saved.SameAudioAs(state.Current));
        Assert.True(state.Current.Keys.Slice((17000,198000)).Edits![0].Muted);
        var pill=KeyboardHintTrack.Placement(new(1920,1080),264,80,1);
        Assert.Equal(54,pill.Y);
        Assert.Equal(1579,pill.X);
    }

    [Fact]
    public void CameraAndScreenEffectsEvaluateAtSourceTimeAfterSplits()
    {
        var state=new EditSession(Guid.NewGuid(),900000);
        var id=Guid.NewGuid();
        var style=new PortraitStyle{Moves=[new(90000,360000,50,50,42,50,100,PortraitShape.Original,true,500,400)]};
        var cam=new LayerClip(id,LayerType.Video,0,600000,Volume:0){Portrait=style};
        state.SetLayer(cam);
        var basePose=style.Layout(cam,1920,1080,1600,900,1,0);
        var full=style.Layout(cam,1920,1080,1600,900,1,190000);
        Assert.True(full.Width>basePose.Width);
        Assert.Equal(1920,full.Width);
        Assert.Equal(0,full.Border);
        Assert.Equal(basePose,style.Layout(cam,1920,1080,1600,900,1,450000));
        Assert.True(state.SplitLayer(id,150000,out _));
        Assert.Equal(full,style.Layout(state.Current.Layers[1],1920,1080,1600,900,1,190000));
        var span=new LensRange(90000,180000,new(LensMaterial.Crt,80));
        Assert.True(state.SetLensRange(new(90000,180000),span.Look));
        Assert.NotNull(state.Selection.Textures);
        Assert.Equal(80,LensRange.At(state.Selection.Textures,132000,default).Strength);
        Assert.InRange(LensRange.At(state.Selection.Textures,94000,default).Strength,1,79);
        Assert.Equal(LensMaterial.None,LensRange.At(state.Selection.Textures,250000,default).Style);
        Assert.True(state.SetLensRange(new(90000,180000),null));
        Assert.Null(state.Selection.Textures);
    }

    [Fact]
    public void ProductionCodecNeverSilentlyFallsBackToAvc()
    {
        var normal=CaptureEncoding.Plan(CaptureCodec.ProRes422,false,true);
        Assert.Equal(CaptureCodec.ProRes422,normal.Codec);
        Assert.False(normal.Compact);
        Assert.Equal("ProRes 422",normal.Label);
        Assert.Equal(".mov",normal.Extension);
        Assert.True(normal.Bitrate(3840,2160,60)>900_000_000);
        Assert.Equal(".mp4",CaptureEncoding.Plan(CaptureCodec.Hevc,false,true).Extension);
    }

    [Fact]
    public void CacheUsesAbsoluteTimeAndOnlyInvalidatesAffectedPictures()
    {
        var id=Guid.NewGuid();
        var edit=new EditSession(id,90000*13+741);
        var first=new CaptionCue(Guid.NewGuid(),90000,190000,"One");
        var second=new CaptionCue(Guid.NewGuid(),710000,750000,"Two");
        RenderSlice[] Keys(string word,double volume,string file="same",int fps=60)
        {
            var state=new EditSession(new Dictionary<Guid,long>{{id,edit.Current.Duration}},
                [edit.Selection with{Volume=volume}],default,null,new CaptionTrack([first with{Text=word},second])).Current;
            return RenderSlice.Plan(state,new(1920,1080),fps,false,_=>file);
        }
        var plan=Keys("a",1);
        Assert.Equal(4,plan.Length);
        Assert.Equal(0,plan[0].Start);
        Assert.Equal(edit.Current.Duration,plan[^1].End);
        Assert.Equal(781,plan.Sum(x=>x.Frames));
        Assert.Equal(plan,Keys("a",.2));
        var changed=Keys("b",1);
        Assert.NotEqual(plan[0],changed[0]);
        Assert.Equal(plan.Skip(1),changed.Skip(1));
        Assert.NotEqual(plan[1],Keys("a",1,"different")[1]);
        Assert.NotEqual(plan[1],Keys("a",1,fps:30)[1]);
        Assert.False(plan[1].Overlaps(0,plan[0].End));
    }

    [Fact]
    public void MotionChangesDoNotEvictAnUnrelatedSource()
    {
        var state=new EditSession(Guid.NewGuid(),RenderSlice.Span,new());
        state.Append(Guid.NewGuid(),RenderSlice.Span,new());
        RenderSlice[] Plan()=>RenderSlice.Plan(state.Current,new(3840,2160),60,false,id=>id.ToString());
        var a=Plan();
        state.Select(0);state.SetPointerLook(new(Percent:190));
        var b=Plan();
        Assert.NotEqual(a[0],b[0]);
        Assert.Equal(a[1],b[1]);
    }

    [Fact]
    public void Long4kExportCanBypassAQuotaBeforeWritingAnyBlocks()
    {
        var uhd=new CaptureSize(3840,2160);
        var thirtyMinutes=1800*90000L;
        Assert.False(RenderSlice.WithinQuota(uhd,60,thirtyMinutes,8));
        Assert.True(RenderSlice.WithinQuota(uhd,60,thirtyMinutes,16));
        Assert.True(RenderSlice.WithinQuota(uhd,30,thirtyMinutes,8));
        Assert.False(RenderSlice.WithinQuota(uhd,60,100000*RenderSlice.Span,64));
    }

    [Fact]
    public void LoudnessBoostsOnlySustainedQuietProgramMaterial()
    {
        static double Gain(double lufs,bool system=false,int count=50)=>
            LoudnessMeter.Gain(Enumerable.Repeat(Math.Pow(10,(lufs+.691)/10),count).ToArray(),system);
        Assert.Equal(1,Gain(-9));
        Assert.Equal(1,Gain(-44));
        Assert.Equal(1,Gain(-32,count:9));
        Assert.Equal(1,LoudnessMeter.Gain(new double[50],false));
        Assert.Equal(14,20*Math.Log10(Gain(-37)),5);
        Assert.Equal(24,20*Math.Log10(Gain(-44,true)),5);
        Assert.Equal(6,20*Math.Log10(Gain(-22)),5);
        Assert.InRange(LoudnessMeter.Limit(2.4f),.9f,1f);
        Assert.Equal(.75f,LoudnessMeter.Limit(.75f));
    }

    [Fact]
    public void ManualRotationRoundTripsAndKeepsAdjustmentsBounded()
    {
        var r=new ClipRotation(-1,71.234);
        Assert.True(r.SwapsAxes);
        Assert.Equal(3,r.Turns);
        Assert.Equal(45,r.Angle);
        var origin=new Vector2(.47f,.35f);
        Assert.True(Vector2.Distance(origin,r.Inverse(r.Forward(origin,1920,1080),1920,1080))<.0001f);
        var q=new ClipRotation(1,0);
        Assert.True(Vector2.Distance(q.Forward(Vector2.Zero,1920,1080),Vector2.UnitX)<.0001f);
        var s=new EditSession(Guid.NewGuid(),90000);
        Assert.True(s.SetRotation(null,q));
        Assert.False(ExportPlan.Clean(s.Current));
        Assert.True(s.Undo());
        Assert.True(ExportPlan.Clean(s.Current));
    }
}
