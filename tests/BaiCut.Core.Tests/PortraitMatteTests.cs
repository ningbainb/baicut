using System.Text.Json;
using BaiCut.Core;
using Xunit;

namespace BaiCut.Core.Tests;

public sealed class PortraitMatteTests
{
    private static PortraitStyle Read(string json)=>JsonSerializer.Deserialize<PortraitStyle>(json)!;
    private static PortraitFrame Layout(PortraitStyle p)=>p.Layout(
        new LayerClip(Guid.NewGuid(),LayerType.Video,0,90000,Scale:30,Left:100,Top:50),1920,1080,1280,720,1);

    [Fact]
    public void RemovingTheRoomDoesNotLeaveAWhiteRectangleOrAnOpaqueShadow()
    {
        var s=Read("""{"Background":1,"Border":8,"Shadow":45,"Mirror":true}""");
        var frame=Layout(s);
        Assert.Equal(0,frame.Border);
        Assert.Equal(0,frame.Shadow);
        Assert.True(frame.USize<0);
        Assert.Equal(8,s.Border);
        Assert.Equal(45,s.Shadow);
    }

    [Fact]
    public void BlurKeepsTheRimAndSurvivesSaving()
    {
        var s=Read("""{"Background":2,"BlurAmount":78,"Border":4}""");
        var json=JsonSerializer.SerializeToElement(s);
        Assert.True(json.TryGetProperty("Background",out var kind)&&kind.GetInt32()==2);
        Assert.Equal(78,json.GetProperty("BlurAmount").GetInt32());
        Assert.Equal(4,Layout(s).Border);
    }

    [Fact]
    public void DetachedLowConfidenceReflectionsDisappearWhileSoftHairStays()
    {
        const int w=13,h=9,n=w*h;
        float[] mask=new float[n],colors=new float[n*3];
        var output=new byte[n*4];
        for(int y=1;y<h-1;y++)
        for(int x=1;x<6;x++)mask[y*w+x]=1;
        mask[4*w+6]=.57f; // soft edge attached to the person
        mask[4*w+9]=.53f; // background island
        mask[4*w+10]=.55f;
        PortraitEdges.Write(mask,colors,w,h,output);
        Assert.Equal(0,output[(4*w+9)*4+3]);
        Assert.InRange(output[(4*w+6)*4+3],(byte)40,(byte)230);
        Assert.Equal(255,output[(4*w+3)*4+3]);
    }

    [Fact]
    public void BlueHairAgainstAnOrangeWallDoesNotGrowAnOrangeHalo()
    {
        const int w=9,h=7,n=w*h;
        float[] mask=new float[n],colors=new float[n*3];
        var output=new byte[n*4];
        for(int i=0;i<n;i++)
        {
            bool person=i%w<4;
            colors[(person?2*n:0)+i]=1;
            mask[i]=person?1:i%w==4?.77f:0;
        }
        PortraitEdges.Write(mask,colors,w,h,output);
        Assert.InRange(output[(3*w+4)*4+3],(byte)0,(byte)32);
        Assert.Equal(255,output[(3*w+3)*4+3]);
        Assert.Equal(255,output[3]);
    }

    [Fact]
    public void EmptyPreviewIsExplainedOnlyAfterASustainedGap()
    {
        var state=new PortraitPresence();
        var blank=new byte[64*64*4];
        Assert.False(state.Update(blank,100));
        Assert.False(state.Update(blank,680));
        Assert.True(state.Update(blank,1000));
        blank.AsSpan(0,64*4*4).Fill(255);
        Assert.False(state.Update(blank,1034));
        Array.Clear(blank);
        Assert.False(state.Update(blank,1067));
    }

    [Fact]
    public void RemovingTheFramePreservesCutoutAndTheUnframedVideoCoordinates()
    {
        var s=Read("""{"Shape":5,"Background":1,"DuringZoom":100}""");
        var clip=new LayerClip(Guid.NewGuid(),LayerType.Video,0,90000,Scale:50,Left:100,Top:0)
            {Framing=new(200,0,100)};
        var f=s.Layout(clip,1920,1080,1080,1920,1.6);
        Assert.Equal(new FrameRect(1618,0,302,540),f.Aperture);
        Assert.Equal(0,f.Border);Assert.Equal(0,f.Radius);
        Assert.Equal(0,f.U);Assert.Equal(.5,f.V);Assert.Equal(.5,f.USize);
        s.Validate();
    }

    [Fact]
    public void OldProjectsRemainUnprocessed()
    {
        var s=Read("""{"Shape":2,"Border":3}""");
        var json=JsonSerializer.SerializeToElement(s);
        Assert.True(!json.TryGetProperty("Background",out var kind)||kind.GetInt32()==0);
        Assert.Equal(3,Layout(s).Border);
    }

    [Theory]
    [InlineData("""{"Background":7}""")]
    [InlineData("""{"Background":2,"BlurAmount":101}""")]
    [InlineData("""{"Background":1,"BlurAmount":-1}""")]
    public void CorruptedStyleCannotSilentlyRevealTheRoom(string json)=>
        Assert.Throws<InvalidDataException>(()=>Read(json).Validate());
}
