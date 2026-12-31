using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class MultitrackTests
{
    const int S = 90_000;
    private static LayerClip Video(long start, long length) => new(Guid.NewGuid(), LayerType.Video, start, length, 3*S, .4);
    private static EditSession Project(out LayerClip video, out CaptionCue cue)
    {
        Guid id = Guid.NewGuid();
        video = Video(S, 2*S);
        cue = new(Guid.NewGuid(), S, 2*S, "移");
        return new(new Dictionary<Guid,long> { [id]=8*S },
            Enumerable.Range(0,4).Select(n=>new EditClip(Guid.NewGuid(),id,2*S*n,2*S,.65)), default, [video],
            new CaptionTrack([cue,new(Guid.NewGuid(),6*S,7*S,"固定")]));
    }

    [Fact]
    public void FiveHundredCutsUseOneContinuousInsetRunButNeverEraseARealEdit()
    {
        var original=Video(0,500*S);
        var parts=Enumerable.Range(0,500).Select(n=>original with{
            Id=n==0?original.Id:Guid.NewGuid(), SharedSource=n==0?null:original.Id,
            Start=n*S,Offset=original.Offset+n*S,Length=S}).ToArray();
        Assert.Equal(original,Assert.Single(LayerLanes.PlaybackRuns(parts)));
        parts[270]=parts[270] with{Opacity=50};
        Assert.Equal(3,LayerLanes.PlaybackRuns(parts).Count());
        parts[310]=parts[310] with{Offset=0};
        Assert.Equal(5,LayerLanes.PlaybackRuns(parts).Count());
        parts[311]=parts[311] with{Volume=.1};
        Assert.Equal(6,LayerLanes.PlaybackRuns(parts).Count());
        Assert.Equal(500,parts.Length);
    }

    [Fact]
    public void DeleteAcrossTracksRipplesOnceAndRejectsRemovingLastPrimary()
    {
        var session=Project(out var video,out var cue);
        var before=session.Current;
        var pick=new TimelineSelection();
        pick.Primary.UnionWith([before.Clips[0].Id,before.Clips[2].Id]);
        pick.Layers.Add(video.Id);pick.Captions.Add(cue.Id);
        Assert.True(session.DeleteSelection(pick));
        Assert.Equal(4*S,session.Current.Duration);
        Assert.Empty(session.Current.Layers);
        Assert.Equal(2*S,session.Current.Dialogue.Cues.Single().Start);
        Assert.True(session.Undo());Assert.Same(before,session.Current);
        pick.Primary.UnionWith(before.Clips.Select(c=>c.Id));
        Assert.False(session.DeleteSelection(pick));
        Assert.True(session.CanRedo);
    }

    [Fact]
    public void ViewportIndexPreservesOrderAndHalfOpenEdges()
    {
        var rng = new Random(428);
        var times = Enumerable.Range(0,2048).Select(_=> (start:rng.Next(0,900),len:rng.Next(1,90))).ToArray();
        times[1500]=(0,1000);
        var index = new IntervalIndex(times.Select(x=>new TimeSpan90(x.start,x.start+x.len)));
        var result = new List<int>();
        for(int i=0;i<=1000;i+=11)
        {
            index.Query(i,i+1,result);
            Assert.Equal(Enumerable.Range(0,times.Length).Where(k=>times[k].start<=i && i<times[k].start+times[k].len),result);
        }
        index.Query(900,900,result);
        Assert.Empty(result);
        var lane=LayerLanes.Pack(Enumerable.Range(0,500).Select(n=>Video(10*n,10)).ToArray(),false).Single();
        Assert.Equal(498,lane.FirstVisible(4980));
        Assert.Equal(500,lane.FirstVisible(5000));
    }

    [Fact]
    public void MoveMixedSelectionIsAtomicAndKeepsSourceTime()
    {
        var s=Project(out var layer,out var cue);
        var before=s.Current;
        var cut=before.Clips[1];
        var picked=new TimelineSelection();
        picked.Primary.Add(cut.Id); picked.Layers.Add(layer.Id); picked.Captions.Add(cue.Id);
        Assert.True(s.MoveSelection(picked, S));
        Assert.Equal(cut,s.Selection);
        Assert.Equal(3*S,s.Current.At(s.Selected));
        Assert.Equal(before.Duration,s.Current.Duration);
        Assert.Equal(2*S,s.Current.Layers.Single().Start);
        Assert.Equal(layer.Offset,s.Current.Layers[0].Offset);
        Assert.Equal(2*S,s.Current.Dialogue.Cues[0].Start);
        Assert.Equal(before.Dialogue.Cues[1],s.Current.Dialogue.Cues[1]);
        Assert.True(s.Undo()); Assert.Same(before,s.Current); Assert.False(s.CanUndo);
        Assert.True(s.Redo()); Assert.Equal(3*S,s.Current.At(s.Selected));
    }

    [Fact]
    public void ConflictingCaptionsOrStaleSelectionCannotPartiallyMoveLayers()
    {
        var s=Project(out var layer,out var cue);
        var picked=new TimelineSelection();
        picked.Layers.Add(layer.Id); picked.Captions.Add(cue.Id);
        Assert.False(s.MoveSelection(picked,5*S));
        Assert.False(s.MoveSelection(picked,-2*S));
        picked.Primary.Add(Guid.NewGuid());
        Assert.False(s.MoveSelection(picked,1));
        Assert.False(s.CanUndo);
        Assert.Equal(layer,s.Current.Layers[0]);
    }

    [Fact]
    public void DisjointOccurrencesMoveTogetherWithoutChangingOtherFrames()
    {
        var s=Project(out _,out _);
        var old=s.Current;
        var picked=new TimelineSelection();
        picked.Primary.Add(old.Clips[0].Id);picked.Primary.Add(old.Clips[2].Id);
        Assert.True(s.MoveSelection(picked,S));
        Assert.Equal(8*S,s.Current.Duration);
        Assert.Equal(0,s.Current.Map.Resolve(S)!.Value.Ticks);
        Assert.Equal(4*S,s.Current.Map.Resolve(5*S)!.Value.Ticks);
        var samples=Enumerable.Range(0,8).Select(i=>s.Current.Map.Resolve(i*S)!.Value.Ticks).ToArray();
        Assert.Equal(Enumerable.Range(0,8).Select(i=>(long)i*S),samples.Order());
    }

    [Fact]
    public void MoveOrCopyMainAndPromoteLayerRippleExactlyOnce()
    {
        var s=Project(out _,out _); s.Select(2);
        var before=s.Current;var cut=s.Selection;var media=Guid.NewGuid();
        Assert.True(s.ToOverlay(cut.Id, media, S, true));
        Assert.Equal(0,s.Current.Layers[^1].Volume);
        Assert.Equal(before.Duration,s.Current.Duration);
        Assert.True(s.Undo());
        Assert.True(s.ToOverlay(cut.Id,media,S,false));
        var layer=s.Current.Layers[^1];
        Assert.Equal(cut.Start,layer.Offset); Assert.Equal(6*S,s.Current.Duration);
        Assert.Equal(.65,layer.Volume);
        Assert.True(s.ToPrimary(layer.Id,cut.SourceId,8*S,4*S));
        Assert.Equal(before.Duration,s.Current.Duration);
        Assert.Equal(cut,s.Selection with {Inset=null}); Assert.Equal(4*S,s.Current.At(s.Selected));
        Assert.DoesNotContain(s.Current.Layers,x=>x.Id==layer.Id);
        Assert.True(s.Undo()); Assert.Equal(6*S,s.Current.Duration); Assert.True(s.Undo()); Assert.Same(before,s.Current);
    }

    [Fact]
    public void MaskedPixelsCannotBypassThePrimaryTrackThroughCopyMoveOrSwap()
    {
        var session=Project(out var inset,out _);
        Assert.True(session.AddRegion(new ScreenRegion(0,2*S,.2,.2,.3,.3,RegionKind.Cover)));
        var original=session.Current;
        foreach(bool copy in new[]{true,false})
            Assert.False(session.ToOverlay(original.Clips[0].Id,Guid.NewGuid(),0,copy));
        Assert.False(session.SwapVideo(inset.Id,Guid.NewGuid(),8*S,_=>Guid.NewGuid()));
        Assert.Same(original,session.Current);
        Assert.True(session.Undo());Assert.False(session.CanUndo);
    }

    [Fact]
    public void ATrimmedOccurrenceRestoresPresentationAfterJsonRoundTrip()
    {
        var session=Project(out _,out _);
        session.Select(1);
        Assert.True(session.SetText(new ClipText("保留标题")));
        var original=session.Selection;
        Assert.True(session.ToOverlay(original.Id,Guid.NewGuid(),0,false));
        var layer=System.Text.Json.JsonSerializer.Deserialize<LayerClip>(
            System.Text.Json.JsonSerializer.Serialize(session.Current.Layers[^1]))!;
        Assert.Equal(original.Caption,layer.MainStyle!.Title);
        var more=layer with{Left=21,Top=66,Scale=19,Framing=new VideoFraming(130,32,65)};
        Assert.True(session.SetLayer(more));
        Assert.True(session.ToPrimary(layer.Id,original.SourceId,8*S,2*S));
        Assert.Equal(original,session.Selection with{Inset=null});
        Assert.True(session.ToOverlay(original.Id,layer.MediaId,0,false));
        Assert.Equal(more,session.Current.Layers[^1]);
    }

    [Fact]
    public void SwapMaintainsOtherTracksHandlesPartialCutsAndRestoresLayout()
    {
        var s=Project(out var video,out var cue);
        var before=s.Current;
        var insert=Guid.NewGuid(); var media=Guid.NewGuid();
        Assert.True(s.SwapVideo(video.Id,insert,8*S,_=>media));
        Assert.Equal(before.Duration,s.Current.Duration);
        Assert.Equal(before.Dialogue.Cues[0],s.Current.Dialogue.Cues[0]);
        Assert.Equal(3*S,s.Current.Map.Resolve(S)!.Value.Ticks);
        Assert.Equal(insert,s.Current.Map.Resolve(3*S-1)!.Value.SourceId);
        Assert.Equal(before.Clips[1].SourceId,s.Current.Map.Resolve(3*S)!.Value.SourceId);
        Assert.Equal(2,s.Current.Layers.Count);
        Assert.All(s.Current.Layers,x=>Assert.Equal(S,x.Length));
        Assert.True(s.Undo());Assert.Same(before,s.Current);
    }
}
