using System.Text.Json;

namespace BaiCut.Core.Tests;

public sealed class ClassicEditorTests
{
    private const long S=FrameSchedule.TicksPerSecond;
    private static EditSession ThreeCuts()
    {
        var cut=new EditSession(Guid.NewGuid(),3*S);
        cut.Append(Guid.NewGuid(),3*S);
        cut.Append(Guid.NewGuid(),3*S);
        cut.SetLayer(new(Guid.NewGuid(),LayerType.Video,3*S,3*S));
        cut.SetLayer(new(Guid.NewGuid(),LayerType.Audio,0,9*S,2*S){KeepTime=true});
        cut.SetLayer(new(Guid.NewGuid(),LayerType.Narration,3*S,S));
        cut.SetDialogue(new([new(Guid.NewGuid(),3*S,6*S,"第二遍")]));
        cut.Select(1);
        return cut;
    }

    [Fact]
    public void MappedPlaybackFollowsReorderedTrimmedAndRepeatedSourceTime()
    {
        var map=new PlaybackRuns(6*S,[(0L,6*S),(2*S,S),(4*S,6*S)]);
        long second=TimeSpan.TicksPerSecond;
        var almost=map.At(2*second-1);
        Assert.Equal((0,8*second-1),(almost.Run,almost.Source));
        Assert.Equal(2*second,almost.Until(8*second+30000));
        Assert.Equal((1,second),(map.At(2*second).Run,map.At(2*second).Source));
        Assert.Equal(6*second,map.At(4*second).Source);
        Assert.Equal(6*second,map.At(6*second-1).Until(8*second));
        Assert.Throws<ArgumentOutOfRangeException>(()=>map.At(6*second));
        Assert.Throws<ArgumentException>(()=>new PlaybackRuns(S,[(0L,0L),(0L,S)]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MovingClipOrShotPreservesBedAndMovesLocalSound(bool wholeShot)
    {
        var cut=ThreeCuts();
        var original=cut.Current;
        Assert.True(wholeShot?cut.MoveShot(StoryShot.Read(original)[1],2):cut.Move(1));
        Assert.Equal(6*S,Assert.Single(cut.Current.Dialogue.Cues).Start);
        Assert.All(cut.Current.Layers.Where(l=>!l.KeepTime),l=>Assert.Equal(6*S,l.Start));
        Assert.Equal(original.Layers[1],Assert.Single(cut.Current.Layers,l=>l.KeepTime));
        Assert.True(cut.Undo());
        Assert.Same(original,cut.Current);
        Assert.True(cut.Redo());
        Assert.Single(cut.Current.Layers,l=>l.KeepTime);
    }

    [Fact]
    public void LegacyAudioStillFollowsCutsAndTimeLockRoundTrips()
    {
        var cut=ThreeCuts();
        var layer=cut.Current.Layers[1];
        var json=JsonSerializer.Serialize(layer);
        Assert.Equal(layer,JsonSerializer.Deserialize<LayerClip>(json));
        var legacy=JsonSerializer.Serialize(layer with {KeepTime=false});
        Assert.DoesNotContain("KeepTime",legacy);
        cut.SetLayer(JsonSerializer.Deserialize<LayerClip>(legacy)!);
        cut.Move(1);
        Assert.Equal([2*S,8*S,5*S],cut.Current.Layers.Where(l=>l.Kind==LayerType.Audio).Select(l=>l.Offset));
        Assert.Throws<InvalidDataException>(()=>cut.SetLayer(new(Guid.NewGuid(),LayerType.Video,0,S){KeepTime=true}));
    }

    [Fact]
    public void InsertionAtPlayheadSplicesAllTracksInOneUndoWithoutCuttingMusic()
    {
        var cut=ThreeCuts();var before=cut.Current;var id=Guid.NewGuid();
        var camera=new LayerClip(Guid.NewGuid(),LayerType.Video,4*S,2*S,8*S);
        Assert.True(cut.InsertRange(4*S,id,10*S,6*S,2*S,tracks:[camera]));
        Assert.Equal(11*S,cut.Current.Duration);
        Assert.Equal((4*S,id,6*S,2*S),(cut.Current.At(cut.Selected),cut.Selection.SourceId,cut.Selection.Start,cut.Selection.Length));
        Assert.Equal([3*S,S,2*S,2*S,3*S],cut.Current.Clips.Select(c=>c.Length));
        Assert.Equal([3*S,6*S],cut.Current.Dialogue.Cues.Select(c=>c.Start));
        Assert.Equal(before.Layers[1],Assert.Single(cut.Current.Layers,l=>l.KeepTime));
        Assert.Contains(camera,cut.Current.Layers);
        Assert.True(cut.Undo());
        Assert.Same(before,cut.Current);
        Assert.False(cut.InsertRange(12*S,id,10*S,6*S,2*S));
        Assert.False(cut.InsertRange(0,id,10*S,9*S,2*S));
        Assert.False(cut.InsertRange(0,id,10*S,6*S,2*S,tracks:[camera]));
        Assert.Same(before,cut.Current);
    }

    [Fact]
    public void TrimEndsFixedBedWithoutReorderingOrJumpingItsSource()
    {
        var cut=ThreeCuts();
        cut.SetLayer(new(Guid.NewGuid(),LayerType.Audio,7*S,S){KeepTime=true});
        Assert.True(cut.Delete());
        var layer=Assert.Single(cut.Current.Layers,l=>l.KeepTime);
        Assert.Equal((0,6*S,2*S),(layer.Start,layer.Length,layer.Offset));
        Assert.True(cut.Undo());
        Assert.Equal(2,cut.Current.Layers.Count(l=>l.KeepTime));
    }

    [Fact]
    public void IndexFindsSpokenLineMarkAndNoteInSplitShotAndMovesAsGroup()
    {
        var cut=ThreeCuts();
        Assert.True(cut.Split(4*S));
        Assert.True(cut.EditMarker(null,5*S,5*S,"重拍"));
        var state=cut.Current;
        var index=ClipIndex.Build(state,_=>"video.mp4",_=>("",""));
        Assert.Equal(3,index.Sections.Length);
        Assert.Equal(2,index.Sections[1].Shot.Count);
        Assert.Equal(3*S,Assert.Single(index.Search("第二遍")).Position);
        Assert.Equal(5*S,Assert.Single(index.Search("重拍")).Position);
        Assert.Equal(3,index.Search("VIDEO").Count());
        var section=index.Sections[1].Shot;
        var renamed=ClipIndex.Build(state,_=>"video.mp4",id=>id==section.Id?("介绍","慢一点"):("",""),
            id=>id==state.Clips[1].SourceId?"补录 03":"");
        Assert.Equal(section,Assert.Single(renamed.Search("补录")).Shot);
        Assert.Equal(3,renamed.Search("video").Count());
        Assert.Equal(section,Assert.Single(renamed.Search("慢一点")).Shot);
        Assert.Equal("介绍",renamed.Sections[1].Title);
        Assert.True(cut.MoveShot(section,0));
        Assert.Equal(0,cut.Current.Dialogue.Cues[0].Start);
        Assert.Equal(2*S,cut.Current.Markers.Occurrences(cut.Current).Single().Stamp);
    }
}
