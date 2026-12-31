using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class CaptureLoadTests
{
    [Fact]
    public void StressDoesNotLatchOrOscillateWhenTheWriterRecovers()
    {
        var clock=new CaptureLoad();
        Assert.False(clock.Update(0,0,0));
        Assert.True(clock.Update(10,1,0));
        Assert.True(clock.Update(900,1,0));
        Assert.True(clock.Update(1300,1,4));
        Assert.True(clock.Update(2500,1,0));
        Assert.False(clock.Update(2900,1,0));
        Assert.Equal(0,CaptureLoad.ExportInterval(false,true,3840*2160));
        Assert.True(CaptureLoad.ExportInterval(true,true,3840*2160)>CaptureLoad.ExportInterval(true,false,3840*2160));
    }
}
