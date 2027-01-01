using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class RecordingBudgetTests
{
    [Theory]
    [InlineData(1920,1080,8)]
    [InlineData(2560,1440,7)]
    [InlineData(3840,2160,5)]
    public void SizeCapsAreBoundedAndLeaveEncoderHeadroom(int w,int h,int target)
    {
        var budget=RecordingBudget.For(w,h);
        Assert.Equal(3,budget.CaptureFrames);
        Assert.Equal(target,budget.Queue);
        Assert.InRange(budget.Initial,2,4);
        Assert.InRange(budget.Maximum,budget.Queue+6,14);
        Assert.True(budget.Backpressure<budget.Queue);
        Assert.Equal(w>=3840 ? 7 : budget.Maximum,budget.ExportMaximum);
        Assert.InRange(budget.ExportMaximum,7,budget.Maximum);
        Assert.True(budget.EstimateBytes(w,h)<4L*w*h*4+16L*w*h*3/2);
    }

    [Fact]
    public void DiskReserveCoversMoreThanOnePollingIntervalOnLargeRecordings()
    {
        Assert.Equal(96,RecordingBudget.ReserveMiB(12_000_000));
        Assert.True(RecordingBudget.ReserveMiB(160_000_000)>=200);
    }
}
