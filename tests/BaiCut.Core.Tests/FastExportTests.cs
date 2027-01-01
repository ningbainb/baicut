using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class FastExportTests
{
    [Fact]
    public void OnlyExactContiguousOriginalCanSkipEncoding()
    {
        var id=Guid.NewGuid();
        var s=new EditSession(id,900000);
        bool Eligible()=>ExportPlan.Identity(s.Current,id,900000);
        Assert.True(Eligible());
        s.Split(360000);
        Assert.True(Eligible());
        s.SetVolume(.8);Assert.False(Eligible());s.Undo();
        s.SetText(new("说明"));Assert.False(Eligible());s.Undo();
        s.SetCanvas(new(0,3,0));Assert.False(Eligible());s.Undo();
        s.SetDialogue(s.Current.Dialogue.With(new(Guid.NewGuid(),0,140000,"字幕")));
        Assert.False(Eligible());s.Undo();
        s.Trim(9000,0);Assert.False(Eligible());s.Undo();
        s.Move(-1);Assert.False(Eligible());
    }

    [Fact]
    public void NoShortcutForActivePointerOrLayer()
    {
        var id=Guid.NewGuid();
        var s=new EditSession(id,90000,new PointerLook(LensMode.Fixed));
        Assert.False(ExportPlan.Clean(s.Current));
        s.SetPointerLook(null);
        s.SetLayer(new(Guid.NewGuid(),LayerType.Video,0,30000));
        Assert.False(ExportPlan.Clean(s.Current));
    }
}
