using System.Text.Json;
using BaiCut.Core;
using Xunit;

namespace BaiCut.Core.Tests;

public class PortraitAndGlideTests
{
    private static LayerClip Face(PortraitShape shape=PortraitShape.Square) =>
        new LayerClip(Guid.NewGuid(),LayerType.Video,0,90000,Scale:29,Left:100,Top:0)
        { Portrait=new PortraitStyle(shape) };

    [Fact]
    public void CameraFollowsMacShortSideAndKeepsItsDockWhenTheLensMoves()
    {
        var layer=Face();
        var a=layer.Portrait!.Layout(layer,1920,1080,1920,1080,1);
        var b=layer.Portrait!.Layout(layer,1920,1080,1920,1080,1.565);
        var uhd=layer.Portrait!.Layout(layer,3840,2160,1920,1080,1);
        Assert.Equal(313.2,a.Width,5);
        Assert.Equal(78.3,a.Radius,5);
        Assert.Equal(40.8,a.Y,5);
        Assert.Equal(3,a.Border);
        Assert.Equal(14,a.Blur);
        Assert.Equal(8,a.Offset);
        Assert.Equal(a.Width*.7,b.Width,5);
        Assert.Equal(a.X+a.Width,b.X+b.Width,5);
        Assert.Equal(a.X*2,uhd.X,5);
        Assert.Equal(a.Border*2,uhd.Border);
        Assert.Equal(a.U,uhd.U,6);
        Assert.False(a.Contains(a.X,a.Y));
        Assert.True(a.Contains(a.X+a.Width*.5,a.Y+a.Height*.5));
    }

    [Theory]
    [InlineData(PortraitShape.Circle,1)]
    [InlineData(PortraitShape.Horizontal,1.5)]
    [InlineData(PortraitShape.Vertical,.72)]
    [InlineData(PortraitShape.Original,1.77777777778)]
    public void ApertureCropsInsteadOfStretchingOrMovingTheFrame(PortraitShape shape,double ratio)
    {
        var l=Face(shape);
        var r=l.Portrait!.Layout(l,1080,1920,1920,1080,1);
        var tight=l.Portrait.Layout(l with {Framing=new(200,0,100)},1080,1920,1920,1080,1);
        Assert.Equal(ratio,r.Width/r.Height,6);
        Assert.Equal(ratio,1920*r.USize/(1080*r.VSize),6);
        Assert.Equal(r.X,tight.X);
        Assert.Equal(r.Height,tight.Height);
        Assert.Equal(r.USize/2,tight.USize,6);
        Assert.Equal(0,tight.U,6);
        Assert.Equal(1,tight.V+tight.VSize,6);
        Assert.True(r.U>=0 && r.V>=0 && r.USize<1 && r.VSize<1);
        if(shape==PortraitShape.Circle)Assert.Equal(r.Width/2,r.Radius,6);
    }

    [Fact]
    public void FrameSettingsSurviveSplitsAndNeverCoalesceDifferentApertures()
    {
        var l=Face();
        var next=l with {Id=Guid.NewGuid(),SharedSource=l.Id,Start=l.Length,Offset=l.Length};
        Assert.Single(LayerLanes.PlaybackRuns([l,next]));
        Assert.Equal(2,LayerLanes.PlaybackRuns([l,next with {Portrait=new(PortraitShape.Circle)}]).Count());
        Assert.Equal(l.Portrait,l.Intersect(6000,45000)!.Portrait);
        Assert.Equal(l,JsonSerializer.Deserialize<LayerClip>(JsonSerializer.Serialize(l)));
        Assert.DoesNotContain("Portrait",JsonSerializer.Serialize(l with {Portrait=null}));
        Assert.Throws<InvalidDataException>(()=>new PortraitStyle(Border:19).Validate());
    }

    private static PointerSample[] Travel() =>
        Enumerable.Range(0,31).Select(i=>new PointerSample(i*1500,.15+i*.02,.4+.04*Math.Sin(i*Math.PI/30),Click:i==30)).ToArray();
    private static FollowTrack Glide(PointerSample[] path) =>
        new(path,0,90000,new PointerLook(LensMode.CursorOnly){Glide=true});

    [Fact]
    public void GlideRetimePreservesClickAndQuietArrivalOnRandomSeeks()
    {
        var f=Glide(Travel());
        var mid=f.At(22500);
        Assert.True(f.At(4500).CursorX < .18);
        Assert.True(f.At(40500).CursorX > .735);
        Assert.Equal(.75,f.At(45000).CursorX,7);
        Assert.Equal(.4,f.At(45000).CursorY,7);
        Assert.Equal(0,f.At(45000).Angle,6);
        Assert.InRange(mid.CursorY,.41,.5);
        Assert.Equal(mid,f.At(22500));
        Assert.Equal(-1d,f.At(22500).Ring);
        Assert.Equal(0,f.At(45000).Ring);
    }
    [Theory]
    [InlineData("drag")]
    [InlineData("reversal")]
    [InlineData("invisible")]
    public void GlideDoesNotInventShortcutsThroughDragsStopsOrCuts(string kind)
    {
        var samples=Travel();
        if(kind=="drag")for(int i=1;i<30;i++)samples[i]=samples[i] with {Dragging=true};
        if(kind=="reversal")samples[15]=samples[15] with {X=.02};
        if(kind=="invisible")samples[15]=samples[15] with {Visible=false};
        var f=Glide(samples);
        var mid=f.At(22500);
        if(kind=="invisible")Assert.False(mid.Visible);
        else Assert.Equal(samples[15].X,mid.CursorX,6);
    }
}
