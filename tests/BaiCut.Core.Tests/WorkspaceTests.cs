namespace BaiCut.Core.Tests;

public sealed class WorkspaceTests
{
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
