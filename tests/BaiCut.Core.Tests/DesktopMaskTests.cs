namespace BaiCut.Core.Tests;
using BaiCut.Core;

public class DesktopMaskTests
{
    private readonly FrameRect _screen=new(-400,120,400,300);
    private readonly CaptureSize _canvas=new(400,300);
    private readonly DesktopLayer[] _layers=[
        new(new(-320,300,100,120),false),new(new(-400,380,400,40),true),new(new(-350,140,180,140),false)];
    private static bool Covered(FrameRect[] list,int x,int y)=>list.Any(p=>x>=p.X && x<p.X+p.Width && y>=p.Y && y<p.Y+p.Height);

    [Theory]
    [InlineData(DesktopParts.Files,true,false)]
    [InlineData(DesktopParts.Taskbar,false,true)]
    [InlineData(DesktopParts.Files|DesktopParts.Taskbar,true,true)]
    [InlineData(DesktopParts.None,false,false)]
    public void PreservesForegroundAndOnlyReplacesRequestedSurfaces(DesktopParts hide,bool files,bool bar)
    {
        var mask=DesktopMaskPlan.Build(_screen,_canvas,_layers,hide);
        Assert.Equal(files,Covered(mask,20,40));
        Assert.Equal(bar,Covered(mask,50,270));
        Assert.False(Covered(mask,140,270)); // foreground overlaps taskbar
        Assert.False(Covered(mask,100,80));
        Assert.All(mask,v=>Assert.Equal(0,(v.X|v.Y|v.Width|v.Height)&1));
    }

    [Fact]
    public void RegionUsesGlobalCoordinatesAndKeepsLetterboxClear()
    {
        var mask=DesktopMaskPlan.Build(new(-375,135,200,200),new(320,180),_layers,DesktopParts.Files);
        Assert.False(Covered(mask,10,25));
        Assert.True(Covered(mask,75,25));
        Assert.False(Covered(mask,140,25));
        Assert.All(mask,p=>Assert.True(p.X>=70 && p.X+p.Width<=250 && p.Y>=0 && p.Y+p.Height<=180));
    }

    [Fact]
    public void OneCoveringApplicationCompletelyBypassesTheMask()
    {
        Assert.Empty(DesktopMaskPlan.Build(_screen,_canvas,[new(_screen,false),.._layers],DesktopParts.Files|DesktopParts.Taskbar));
    }
}
