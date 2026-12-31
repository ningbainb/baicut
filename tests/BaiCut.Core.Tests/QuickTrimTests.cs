using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class QuickTrimTests
{
    [Theory]
    [InlineData(true,270000,180000)]
    [InlineData(false,180000,270000)]
    public void TrimsTheOccurrenceUnderTheHeadInOneUndo(bool left,long sourceStart,long cursor)
    {
        var s=new EditSession(Guid.NewGuid(),540000);
        s.Split(180000);s.Split(360000);s.Select(0);
        var cue=new CaptionCue(Guid.NewGuid(),376000,400000,"下一段");
        s.SetDialogue(s.Current.Dialogue.With(cue));
        var initial=s.Current;
        Assert.True(s.QuickTrim(270000,left,out var at));
        Assert.Equal(cursor,at);
        Assert.Equal(1,s.Selected);
        Assert.Equal(sourceStart,s.Current.Clips[1].Start);
        Assert.Equal(90000,s.Current.Clips[1].Length);
        Assert.Equal(286000,s.Current.Dialogue.Cues[0].Start);
        Assert.Equal(450000,s.Current.Duration);
        Assert.True(s.Undo());
        Assert.Same(initial,s.Current);
        Assert.True(s.Redo());
        Assert.Equal(450000,s.Current.Duration);
    }

    [Fact]
    public void APreviousSelectionCannotDeleteAnEntireNeighbour()
    {
        var s=new EditSession(Guid.NewGuid(),900000);s.Split(450000);s.Select(0);
        var before=s.Current;
        foreach(var at in new long[]{-1,0,450000,900000,1000000})
            foreach(var left in new[]{false,true})Assert.False(s.QuickTrim(at,left,out _));
        Assert.False(s.QuickTrim(3000,false,out _,layer:Guid.NewGuid()));
        Assert.Same(before,s.Current);
        Assert.Equal(0,s.Selected);
    }

    [Fact]
    public void TrimmingALayerOrSubtitleDoesNotRippleTheScreen()
    {
        var s=new EditSession(Guid.NewGuid(),900000);
        var angle=new LayerClip(Guid.NewGuid(),LayerType.Video,20000,400000,18000);
        var subtitle=new CaptionCue(Guid.NewGuid(),10000,180000,"字幕");
        s.SetLayer(angle);s.SetDialogue(s.Current.Dialogue.With(subtitle));
        Assert.True(s.QuickTrim(90000,true,out var cursor,layer:angle.Id));
        Assert.Equal(90000,cursor);
        Assert.Equal(88000,s.Current.Layers[0].Offset);
        Assert.Equal(330000,s.Current.Layers[0].Length);
        Assert.True(s.QuickTrim(90000,false,out _,cue:subtitle.Id));
        Assert.Equal(90000,s.Current.Dialogue.Cues[0].End);
        Assert.Equal(900000,s.Current.Duration);
        Assert.False(s.QuickTrim(120000,false,out _,cue:subtitle.Id));
        Assert.True(s.Undo());
        Assert.Equal(subtitle,s.Current.Dialogue.Cues[0]);
    }
}
