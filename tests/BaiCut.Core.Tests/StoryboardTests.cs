namespace BaiCut.Core.Tests;

public sealed class StoryboardTests
{
    private const long S=FrameSchedule.TicksPerSecond;
    private static EditSession Session()
    {
        var s=new EditSession(Guid.NewGuid(),5*S);
        s.Append(Guid.NewGuid(),8*S);
        s.Append(Guid.NewGuid(),10*S);
        s.Append(Guid.NewGuid(),7*S);
        s.SetLayer(new(Guid.NewGuid(),LayerType.Video,14*S,3*S));
        s.SetDialogue(new([new(Guid.NewGuid(),15*S,18*S,"山谷")]));
        Assert.True(s.Split(16*S));
        Assert.True(s.Split(20*S));
        return s;
    }

    [Fact]
    public void ShotIsAViewOfCutsAndMovesAsOneWithItsLinkedItems()
    {
        var s=Session();
        var initial=s.Current;
        var shots=StoryShot.Read(initial);
        Assert.Equal(4,shots.Length);
        Assert.Equal((13*S,10*S,3),(shots[2].Start,shots[2].Length,shots[2].Count));
        Assert.True(s.MoveShot(shots[2],0));
        Assert.Equal([3*S,4*S,3*S],s.Current.Clips.Take(3).Select(x=>x.Length));
        Assert.Equal(S,Assert.Single(s.Current.Layers).Start);
        Assert.Equal(2*S,Assert.Single(s.Current.Dialogue.Cues).Start);
        Assert.False(s.MoveShot(shots[2],1));
        Assert.True(s.Undo());
        Assert.Same(initial,s.Current);
    }

    [Fact]
    public void SourceInOutAndProgramTimeAreSeparate()
    {
        var s=Session();
        var shot=StoryShot.Read(s.Current)[2];
        var source=Guid.NewGuid();
        Assert.False(s.InsertShot(shot,source,42*S,40*S,10*S));
        Assert.True(s.InsertShot(shot,source,42*S,8*S,10*S));
        Assert.Equal((40*S,23*S,8*S),(s.Current.Duration,s.Current.At(s.Selected),s.Selection.Start));
        Assert.True(s.Undo());
        Assert.False(s.AdoptShot(shot,source,42*S,8*S,9*S,true));
        Assert.Equal(30*S,s.Current.Duration);
        Assert.True(s.AdoptShot(shot,source,42*S,8*S,10*S,true));
        Assert.Equal([8*S,11*S,15*S],s.Current.Clips.Where(c=>c.SourceId==source).Select(c=>c.Start));
        Assert.Equal(4,StoryShot.Read(s.Current).Length);
        Assert.Equal("山谷",Assert.Single(s.Current.Dialogue.Cues).Text);
        Assert.True(s.Undo());
        Assert.True(s.AdoptShot(shot,source,42*S,8*S,10*S,false));
        Assert.Empty(s.Current.Dialogue.Cues);
        Assert.Equal(30*S,s.Current.Duration);
    }

    [Fact]
    public void StoryCameraAndRippleAreOneUndoAndCopiesGetNewIdentity()
    {
        var s=Session();
        var initial=s.Current;
        var camera=new LayerClip(Guid.NewGuid(),LayerType.Video,5*S,2*S,S,0);
        Assert.True(s.InsertShot(StoryShot.Read(initial)[0],Guid.NewGuid(),10*S,S,2*S,tracks:[camera]));
        Assert.Contains(camera,s.Current.Layers);
        Assert.Equal(17*S,Assert.Single(s.Current.Dialogue.Cues).Start);
        Assert.True(s.Undo());Assert.Same(initial,s.Current);
        s.Select(4);
        Assert.True(s.Duplicate());
        Assert.Equal(5,StoryShot.Read(s.Current).Length);
    }

    [Fact]
    public void PastedShotHasItsOwnNotesIdentityWithoutFlatteningCuts()
    {
        var s=Session();
        var src=StoryShot.Read(s.Current)[2];
        var fragment=s.CopyRange(new(src.Start,src.End));
        Assert.True(s.Paste(fragment,s.Current.Duration));
        var shots=StoryShot.Read(s.Current);
        Assert.Equal(5,shots.Length);Assert.Equal(3,shots[4].Count);
        Assert.NotEqual(shots[2].Id,shots[4].Id);
        var single=new EditSession(Guid.NewGuid(),4*S);
        Assert.True(single.DeleteRange(new(S,2*S)));
        Assert.Equal(2,Assert.Single(StoryShot.Read(single.Current)).Count);
    }

    [Fact]
    public void ZoomUsesPointerAndCardCullingIsInBoardUnits()
    {
        var view=new BoardView(130,-95,.8);
        var next=view.ZoomAt(470,99,1.5);
        Assert.Equal(view.WorldX(470),next.WorldX(470),6);
        Assert.Equal(view.WorldY(99),next.WorldY(99),6);
        Assert.True(next.Visible(400,221,240,180,900,550));
        Assert.False(next.Visible(2900,2100,240,180,900,550));
        Assert.Equal(BoardView.Max,view.ZoomAt(0,0,100).Zoom);
    }
}
