namespace BaiCut.Core.Tests;

public class RecordingTests
{
    [Theory]
    [InlineData(2560, 1600, 1080, 1728, 1080)]
    [InlineData(1081, 1921, 1080, 1080, 1918)]
    [InlineData(3840, 2160, 1080, 1920, 1080)]
    [InlineData(5120, 1440, 1080, 1920, 540)]
    [InlineData(785, 577, 0, 784, 576)]
    [InlineData(2560, 1600, 0, 2560, 1600)]
    [InlineData(640, 480, 720, 640, 480)]
    [InlineData(4000, 4000, 0, 2160, 2160)]
    public void EncoderCanvasPreservesAspectWithinEvenBounds(int w, int h, int cap, int x, int y)
    {
        var size = CaptureSize.FromSource(w, h, cap);
        Assert.Equal(new CaptureSize(x, y), size);
    }

    [Theory]
    [InlineData(1728,1080,576,360)]
    [InlineData(1080,1920,202,360)]
    [InlineData(3840,1080,640,180)]
    public void ThumbnailPreservesUnusualScreenAspect(int width, int height, int expectedWidth, int expectedHeight)
    {
        var bounds = new CaptureSize(640, 360);
        var thumb = bounds.Fit(width, height);
        Assert.Equal((expectedWidth, expectedHeight), (thumb.Width, thumb.Height));
    }

    [Fact]
    public void ResizedSourceIsCenteredWithoutStretching()
    {
        var frame = new CaptureSize(1920, 1080);
        Assert.Equal(new FrameRect(420, 0, 1080, 1080), frame.Fit(800, 800));
        Assert.Equal(new FrameRect(0, 60, 1920, 960), frame.Fit(1600, 800));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureSize.FromSource(0, 500, 1080));
    }

    [Fact]
    public void PauseCutsWallTimeAndRejectsLateFrames()
    {
        var clock = new CaptureClock();
        Assert.False(clock.Pause(30));
        clock.Start(200);
        Assert.False(clock.Map(199, out _));
        Assert.True(clock.Map(250, out var pts));
        Assert.Equal(50, pts);
        Assert.True(clock.Pause(300));
        Assert.False(clock.Pause(401));
        Assert.False(clock.Map(400, out _));
        Assert.Equal(100, clock.Elapsed(500));
        Assert.True(clock.Resume(700));
        Assert.False(clock.Resume(800));
        Assert.False(clock.Map(698, out _));
        Assert.True(clock.Map(709, out pts));
        Assert.Equal(109, pts);
        Assert.True(clock.Stop(810));
        Assert.False(clock.Stop(900));
        Assert.False(clock.Map(901, out _));
        Assert.Equal(210, clock.Elapsed(950));
    }

    [Fact]
    public void StopDuringPauseAndStopBeforeStartAreTerminal()
    {
        var a = new CaptureClock();
        a.Start(100);
        a.Pause(700);
        a.Stop(800);
        Assert.Equal(600, a.Elapsed(900));
        Assert.False(a.Resume(950));
        var b = new CaptureClock();
        Assert.True(b.Stop(100));
        Assert.False(b.Start(101));
        Assert.Equal(0, b.Elapsed(999));
    }

    [Theory]
    [InlineData(120, 60)]
    [InlineData(144, 60)]
    [InlineData(120, 30)]
    [InlineData(60, 60)]
    [InlineData(60, 30)]
    public void RefreshConversionDoesNotSlowDownWithRounding(int hz, int target)
    {
        var rate = new FramePacer(target);
        int count = 0;
        for (long i = 0; i < hz * 10L; i++)
            if (rate.Accept(i * TimeSpan.TicksPerSecond / hz)) count++;
        Assert.Equal(target * 10, count);
    }

    [Fact]
    public void PacerKeepsNewImagesWhenUnderfedSourceDriftsAcrossSlots()
    {
        var rate=new FramePacer(60);
        int[] jitter=[0,2,0,2,-3,1];
        int count=0;
        for(long i=0;i<550;i++)
            if(rate.Accept(i*TimeSpan.TicksPerSecond/55+jitter[i%6]*TimeSpan.TicksPerMillisecond)) count++;
        Assert.Equal(550,count);
        Assert.True(rate.Accept(long.MaxValue-1));
        Assert.False(rate.Accept(long.MaxValue));
    }

    [Fact]
    public void PacerHonorsStaticGapsAndNeverEmitsBackwards()
    {
        var rate = new FramePacer(60);
        Assert.True(rate.Accept(0));
        Assert.False(rate.Accept(0));
        Assert.True(rate.Accept(100_000_000));
        Assert.False(rate.Accept(99_999_999));
        Assert.False(rate.Accept(100_000_003));
        Assert.True(rate.Accept(100_166_666));
    }

    [Fact]
    public void PacerAbsorbsRealistic60HzJitterWithoutSkippingFrames()
    {
        var rate = new FramePacer(60);
        int accepted = 0;
        long baseStep = TimeSpan.TicksPerSecond / 60;
        int[] offsetsMs = [0, -3, 2, -3, 3, -2, 1, -3, 2, 0];
        for (int i = 0; i < 600; i++)
        {
            long jitter = i == 0 ? 0 : offsetsMs[i % offsetsMs.Length] * TimeSpan.TicksPerMillisecond;
            if (rate.Accept(i * baseStep + jitter)) accepted++;
        }
        Assert.Equal(600, accepted);
    }

    [Fact]
    public void SelectionCancelAndDoubleStartNeverCreateAnotherSession()
    {
        var flow = new RecorderFlow();
        Assert.True(flow.Begin());
        Assert.False(flow.Begin());
        Assert.True(flow.Cancel());
        Assert.False(flow.Arm());
        Assert.True(flow.Begin());
        Assert.True(flow.Arm());
        Assert.True(flow.Start());
        Assert.False(flow.Start());
        Assert.False(flow.Cancel());
        Assert.True(flow.Live());
        Assert.True(flow.TogglePause());
        Assert.Equal(RecorderPhase.Paused, flow.Phase);
        Assert.True(flow.Stop());
        Assert.False(flow.Stop());
        Assert.False(flow.Begin());
        flow.Complete();
        Assert.Equal(RecorderPhase.Review, flow.Phase);
        Assert.True(flow.Begin());
    }
}
