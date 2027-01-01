using BaiCut.Core;

namespace BaiCut.Core.Tests;

public sealed class CameraBubbleTests
{
    [Theory]
    [InlineData(0,1920,1080,240,240,120)]
    [InlineData(1,1920,1080,240,240,42)]
    [InlineData(2,1920,1080,288,162,26)]
    [InlineData(2,1080,1920,162,288,26)]
    [InlineData(2,0,0,288,162,26)]
    public void KeepsTheCaptureAspectOrAnExactCircle(int shape,int width,int height,int w,int h,int radius)
    {
        var frame=CameraBubble.Measure(shape,width,height);
        Assert.Equal(new CameraBubble(w,h,radius),frame);
    }
}
