using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class TimelineFragmentTests
{
    private static EditSession Example()
    {
        var id=Guid.NewGuid();
        EditClip[] cuts=[new(Guid.NewGuid(),id,45000,90000),new(Guid.NewGuid(),id,360000,90000),
            new(Guid.NewGuid(),id,90000,180000)];
        var layer=new LayerClip(Guid.NewGuid(),LayerType.Video,60000,120000,12000,.4);
        return new EditSession(new Dictionary<Guid,long>{{id,540000}},cuts,default,[layer],
            new CaptionTrack([new(Guid.NewGuid(),76000,108000,"观点")]),
            keys:new KeyboardHintLook(true){Edits=[new(70000,95000,KeyboardActivity.Save)]});
    }

    [Fact]
    public void ExactRangeKeepsSubframeOffsetsAndDoesNotAlterTheEditor()
    {
        var s=Example();
        var before=s.Current;
        var range=s.Range(new TimeSpan90(75001,100007));
        Assert.Equal(25006,range.Duration);
        Assert.Equal(120001,range.Clips[0].Start);
        Assert.Equal(14999,range.Clips[0].Length);
        Assert.Equal(360000,range.Clips[1].Start);
        Assert.Equal(10007,range.Clips[1].Length);
        Assert.Equal(27001,range.Layers[0].Offset);
        Assert.Equal(0,range.Layers[0].Start);
        Assert.Equal(999,range.Dialogue.Cues[0].Start);
        Assert.Equal(25006,range.Dialogue.Cues[0].End);
        Assert.Equal(19999,Assert.Single(range.Keys.Edits!).End);
        Assert.Same(before,s.Current);
        Assert.False(s.CanUndo);
    }

    [Fact]
    public void MixedCopyAndPasteInTheMiddleSplitsOnlyExistingMaterialAndUndoesOnce()
    {
        var s=Example();
        var before=s.Current;
        var choice=new TimelineSelection();
        choice.Primary.Add(before.Clips[0].Id);
        choice.Layers.Add(before.Layers[0].Id);
        choice.Captions.Add(before.Dialogue.Cues[0].Id);
        var group=s.CopySelection(choice)!;
        Assert.True(s.Paste(group,240000));
        var after=s.Current;
        Assert.Equal(450000,after.Duration);
        Assert.Equal(45000,after.Clips[3].Start);
        Assert.Equal(150000,after.Clips[4].Start);
        Assert.Equal(300000,after.Layers[1].Start);
        Assert.Equal(12000,after.Layers[1].Offset);
        Assert.NotEqual(before.Layers[0].Id,after.Layers[1].Id);
        Assert.Equal(before.Layers[0].MediaId,after.Layers[1].MediaId);
        Assert.Equal(316000,after.Dialogue.Cues[1].Start);
        Assert.Equal(310000,after.Keys.Edits![1].Start);
        Assert.Equal(330000,after.Keys.Edits[1].End);
        Assert.True(s.Undo());
        Assert.Same(before,s.Current);
        Assert.False(s.CanUndo);
        Assert.True(s.Redo());
        Assert.Same(after,s.Current);
    }

    [Fact]
    public void ARejectedCutDoesNotClearTheClipboardOrRemoveUnrelatedMaterial()
    {
        var s=Example();
        var before=s.Current;
        var q=new TimelineSelection();
        q.Captions.Add(before.Dialogue.Cues[0].Id);
        var clip=s.CopySelection(q);
        var saved=clip;
        Assert.False(s.Paste(clip!,80000));
        Assert.False(Example().Paste(clip!,0));
        foreach(var c in before.Clips)q.Primary.Add(c.Id);
        Assert.False(s.CutSelection(q,ref clip));
        Assert.Same(saved,clip);
        Assert.Same(before,s.Current);
        Assert.False(s.CanUndo);
        Assert.True(s.Paste(clip!,210000));
        Assert.Equal(before.Duration,s.Current.Duration);
        Assert.Equal(210000,s.Current.Dialogue.Cues[1].Start);
    }

    [Fact]
    public void NonAdjacentClipsRetainTheirDistanceWithoutDuplicatingUnselectedTracks()
    {
        var s=Example();
        var q=new TimelineSelection();
        q.Primary.Add(s.Current.Clips[0].Id);q.Primary.Add(s.Current.Clips[2].Id);
        var group=s.CopySelection(q)!;
        Assert.False(s.Paste(group,360000));
        Assert.True(s.Paste(group,0));
        Assert.Equal(180000,s.Current.At(2));
        Assert.Equal(90000,s.Current.Clips[2].Start);
        // The second insert splits the old caption at its 90,000 tick boundary.
        Assert.Collection(s.Current.Dialogue.Cues,
            a=>Assert.Equal((166000L,180000L),(a.Start,a.End)),
            b=>Assert.Equal((360000L,378000L),(b.Start,b.End)));
        Assert.Equal(32000,s.Current.Dialogue.Cues.Sum(c=>c.Length));
        Assert.Single(s.Current.Layers.Select(l=>l.MediaId).Distinct());
    }

    [Fact]
    public void IntervalCutAndPastePreserveShortEdgesAndIncludeEditedKeyHints()
    {
        var s=Example();
        var work=new TimeSpan90(500,132500);
        var saved=s.CopyRange(work);
        Assert.True(s.DeleteRange(work));
        Assert.Equal(500,s.Current.Clips[0].Length);
        Assert.Equal(228000,s.Current.Duration);
        Assert.True(s.Paste(saved,500));
        Assert.Equal(360000,s.Current.Duration);
        Assert.Equal(76000,Assert.Single(s.Current.Dialogue.Cues).Start);
        Assert.Equal(70000,Assert.Single(s.Current.Keys.Edits!).Start);
        Assert.False(s.DeleteRange(new(0,s.Current.Duration)));
    }
}
