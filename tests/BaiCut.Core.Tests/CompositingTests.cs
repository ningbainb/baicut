using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class CompositingTests
{
    [Fact]
    public void FullFrameTargetCannotOverwriteACopyRepeatedPictureOrAudioTail()
    {
        // Frame 0 of 30fps ends at 333333 in MF's 10 MHz units.
        Assert.False(ExportGrid.CanOverlaySource(333333,1500,360000,false));
        Assert.True(ExportGrid.CanOverlaySource(333333,3000,360000,false));
        Assert.False(ExportGrid.CanOverlaySource(333333,3000,360000,true));
        Assert.False(ExportGrid.CanOverlaySource(333333,0,360000,false));
        Assert.False(ExportGrid.CanOverlaySource(333333,358500,360000,false));
        Assert.True(ExportGrid.CanOverlaySource(333333,null,360000,false));
        Assert.False(ExportGrid.CanOverlaySource(333333,null,360000,true));
    }

    [Fact]
    public void JumpBackCanDiscardTheOldImageOnlyOutsideTheSampleWindow()
    {
        // A repeated take seeks back to 200ms. A short cut within the same
        // sample must retain a clean copy, including the 60-tick PTS tolerance.
        Assert.True(ExportGrid.CanOverlaySource(38000000,18000,360000,false,37666667));
        Assert.False(ExportGrid.CanOverlaySource(38000000,339000,360000,false,37666667));
        Assert.False(ExportGrid.CanOverlaySource(38000000,18000,360000,true,37666667));
        Assert.False(ExportGrid.CanOverlaySource(2333333,18000,360000,false,2000060));
        Assert.True(ExportGrid.CanOverlaySource(2333333,18000,360000,false,2000061));
    }

    [Fact]
    public void NativeYuvOnlyPassesUnscaledBt709StudioRangeWithNoDecoration()
    {
        var size=new CaptureSize(3840,2160);
        Assert.True(ExportGrid.NativePixels(size,3840,2160,true,false));
        Assert.False(ExportGrid.NativePixels(size,3840,2176,true,false));
        Assert.False(ExportGrid.NativePixels(size,1920,1080,true,false));
        Assert.False(ExportGrid.NativePixels(size,3840,2160,true,true));
        Assert.False(ExportGrid.NativePixels(size,3840,2160,false,false));
    }

    [Fact]
    public void ASecondPlacementMaySharePixelsButAnOffsetOrScaleChangeMustNot()
    {
        var a=new LayerClip(Guid.NewGuid(),LayerType.Video,3000,30000,9000);
        var b=a with {Id=Guid.NewGuid(),Start=15000,Offset=21000,Left=20,Top=5,Opacity=60};
        var rect=new FrameRect(8,10,640,360);
        var original=VideoPlaneKey.From("cam.mp4",a,rect);
        Assert.Equal(original,VideoPlaneKey.From("cam.mp4",b,rect with {X=400}));
        Assert.NotEqual(original,VideoPlaneKey.From("cam.mp4",b with {Offset=21001},rect));
        Assert.NotEqual(original,VideoPlaneKey.From("cam.mp4",b,rect with {Width=320}));
        Assert.NotEqual(original,VideoPlaneKey.From("cam.mp4",b with {Framing=new(200,0,0)},rect));
        Assert.NotEqual(original,VideoPlaneKey.From("cam2.mp4",b,rect));
    }
}
