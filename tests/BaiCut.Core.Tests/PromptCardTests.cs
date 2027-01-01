using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class PromptCardTests
{
    [Fact]
    public void OldASRPrefixCannotUndoAManualSeekButRetakesAcceptTheSameText()
    {
        var script=new PrompterScript("镜头缓缓向前推进。\r第二句话接着讲。\r最后停一秒。",16);
        script.Hear("镜头缓缓向前推进");
        Assert.Equal(1,script.Index);
        script.CorrectLine(0);
        script.Hear("镜头缓缓向前推进。");
        script.Hear("镜头缓缓向前推进啊");
        Assert.Equal(0,script.Index);
        script.NewUtterance();
        script.Hear("镜头缓缓向前推进");
        Assert.Equal(1,script.Index);
    }

    [Theory]
    [InlineData(390,22,3,126,16)]
    [InlineData(300,40,1,89,6)]
    [InlineData(760,16,2,80,20)]
    public void UsesStudioTypeAndLeavesRoomForNotice(int width,int font,int rows,int height,int columns)
    {
        var layout=PromptCardLayout.Measure(width,font,rows);
        Assert.Equal(height,layout.Height);
        Assert.Equal(columns,layout.Columns);
        Assert.Equal(height+19,layout.WithNotice);
        Assert.InRange(layout.Width,290,544);
    }

    [Fact]
    public void WinUiLineEndingsKeepTheCaretOnTheSameCue()
    {
        var script=new PrompterScript("第一句。\r第二句。\r第三句。",16);
        script.SeekOffset(6);
        Assert.Equal("第二句。",script.TextAt(script.Index));
        Assert.Equal(0,script.VisibleStart(3));
        Assert.Equal(1,script.VisibleStart(2));
        var revised=new PrompterScript("新的引言。\r第一句。\r第二句。\r第三句。",16);
        revised.Restore(script.Bookmark);
        Assert.Equal("第二句。",revised.TextAt(revised.Index));
        revised.Restore(script.Bookmark,0);
        Assert.Equal("新的引言。",revised.TextAt(revised.Index));
    }
}
