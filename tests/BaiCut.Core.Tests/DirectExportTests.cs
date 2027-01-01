using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class DirectExportTests
{
    [Theory]
    [InlineData(30, 108)]
    [InlineData(60, 216)]
    public void ExactCutsAndFinalPartialFrameShareOneClock(int fps, int frames)
    {
        var grid = new ExportGrid(324000, fps);
        Assert.Equal(frames, grid.Frames);
        Assert.Equal(172800, ExportGrid.AudioAt(grid.End));
        long until = 0;
        for (long i = 0; i < grid.Frames; ++i)
        {
            var frame = grid.At(i);
            Assert.Equal(until, frame.Start);
            Assert.True(frame.End > frame.Start);
            until = frame.End;
        }
        Assert.Equal(grid.End, until);
        var tail = new ExportGrid(grid.End + 300, fps);
        Assert.Equal(frames + 1, tail.Frames);
        Assert.Equal(300, tail.At(frames).End - tail.At(frames).Start);
        Assert.Throws<ArgumentOutOfRangeException>(() => tail.At(tail.Frames));
    }

    [Fact]
    public void LongVideoDoesNotAccumulateAudioOrNanosecondRounding()
    {
        var grid = new ExportGrid(90_000L * 3600 * 8 + 450, 60);
        var last = grid.At(grid.Frames - 1);
        Assert.Equal(8 * 3600 * 48000L, ExportGrid.AudioAt(last.Start));
        Assert.Equal(240, ExportGrid.AudioAt(last.End) - ExportGrid.AudioAt(last.Start));
        Assert.Equal(50000, (EditSession.Time(last.End) - EditSession.Time(last.Start)).Ticks);
    }

    [Fact]
    public void SubtitlesHaveTheSameHalfOpenStepsAsTheLegacyRenderer()
    {
        Assert.Equal(1d/8, ExportGrid.Phase(0, 7, 4400));
        Assert.Equal(1d/8, ExportGrid.Phase(4399, 7, 4400));
        Assert.Equal(.25, ExportGrid.Phase(4400, 7, 4400));
        Assert.Equal(1, ExportGrid.Phase(88000, 7, 4400));
        Assert.Equal(1, ExportGrid.Phase(0, 0, 0));
    }
}
