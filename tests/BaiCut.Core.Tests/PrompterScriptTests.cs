using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class PrompterScriptTests
{
    [Fact]
    public void TracksSpeechLocallyAndAcceptsARetakeWithoutChasingDistantText()
    {
        var s=new PrompterScript("今天我们一起录制屏幕。\n先选好窗口再点击按钮。\n然后检查音频和镜头。\n这是下一段。\n打开设置。\n回到主页。\n本次课程到这里结束。",20);
        s.Hear("今天我们，一起录制屏幕！");
        Assert.Equal(1,s.Index);
        s.Hear("今天我们，一起录制屏幕！");
        Assert.Equal(1,s.Index);
        s.Hear("本次课程到这里结束");
        Assert.Equal(1,s.Index);
        s.Hear("先选好窗口再点击按键");
        Assert.Equal(2,s.Index);
        s.Hear("先选好窗口");
        Assert.Equal(1,s.Index);
        s.Hear("我想换一个跟录制完全无关的话题现在在说天气和明天的晚餐");
        Assert.True(s.OffScript);
        s.Seek(0);
        Assert.False(s.OffScript);
        Assert.Equal(0,s.Index);
    }

    [Fact]
    public void WrapsWithoutBreakingGraphemesAndCanResumeAtAnEditorOffset()
    {
        string draft="📷 欢迎你，今天一起录屏。\r\n下一句继续。\n\nＣａｆé demo";
        var s=new PrompterScript(draft,8);
        Assert.True(s.Count>=4);
        Assert.Contains("📷",s.TextAt(0));
        s.SeekOffset(draft.IndexOf("下一句",StringComparison.Ordinal));
        Assert.Equal("下一句继续。",s.TextAt(s.Index));
        Assert.Equal("cafedemo",PrompterScript.Normalize("Ｃａｆé — Demo！"));
        Assert.Equal("",s.TextAt(-1));
        Assert.Equal("",s.TextAt(s.Count));
        var empty=new PrompterScript(" \n\r\n",8);
        empty.Hear("你好");
        Assert.Equal(0,empty.Count);
    }

    [Fact]
    public void MatchesEnglishAndFiltersShortSpuriousPartialResults()
    {
        var s=new PrompterScript("Welcome back.\nChoose a window.\nStart recording.",20);
        s.Hear("start");
        Assert.Equal(0,s.Index);
        s.Hear("Welcome, BACK!");
        Assert.Equal(1,s.Index);
        s.Hear("Choose a window");
        Assert.Equal(2,s.Index);
        Assert.Equal("Start recording.",s.TextAt(s.Index));
    }
}
