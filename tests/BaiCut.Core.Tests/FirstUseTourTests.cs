namespace BaiCut.Core.Tests;

public class FirstUseTourTests
{
    [Theory]
    [InlineData(GuideKind.Permissions, 3, "permission.screen", "permission.finish")]
    [InlineData(GuideKind.Recorder, 3, "recorder.source", "recorder.save")]
    [InlineData(GuideKind.Editor, 7, "editor.library", "editor.export")]
    public void PagesMatchTheUpstreamOrderAndStayInBounds(GuideKind kind, int count, string first, string last)
    {
        var tour = new FirstUseTour(kind);
        Assert.Equal(count, tour.Count);
        Assert.False(tour.Back());
        Assert.Equal(first, tour.Target);
        Assert.True(tour.Next());
        Assert.True(tour.Back());
        Assert.Equal(first, tour.Target);
        var ids = new HashSet<string> { first };
        while (tour.Next()) Assert.True(ids.Add(tour.Target));
        Assert.Equal(count, ids.Count);
        Assert.False(tour.Next());
        Assert.Equal(last, tour.Target);
        Assert.Equal(0, new FirstUseTour(kind).Index);
    }

    [Theory]
    [InlineData(0, 50, 40, 300)]
    [InlineData(940, 0, 60, 34)]
    [InlineData(0, 410, 1000, 200)]
    [InlineData(880, 260, 120, 200)]
    public void LessonStaysInsideTheWindowAndClearOfTheTarget(double x, double y, double w, double h)
    {
        var (left, top) = FirstUseTour.Place(1000, 610, 316, 266, x, y, w, h);
        Assert.InRange(left, 8, 1000 - 316 - 8);
        Assert.InRange(top, 8, 610 - 266 - 8);
        Assert.True(left >= x + w || left + 316 <= x || top >= y + h || top + 266 <= y);
    }
}
