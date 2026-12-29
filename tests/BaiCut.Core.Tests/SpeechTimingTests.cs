using System.Text;

namespace BaiCut.Core.Tests;

public class SpeechTimingTests
{
    [Fact]
    public void ReassemblesUtf8PiecesAndAttachesPunctuationWithoutInventingWordTimes()
    {
        var tokens = new WordAssembler();
        var cut = Encoding.UTF8.GetBytes("剪");
        tokens.Add("转换"u8, 0, 10000);
        tokens.Add(cut.AsSpan(0, 2), 10500, 12700);
        tokens.Add(cut.AsSpan(2), 12800, 14000);
        tokens.Add("辑"u8, 15000, 19000);
        tokens.Add("。"u8, 19000, 24000);
        tokens.Add("[_TT_125]"u8, 24000, 24000);
        var words = tokens.Finish("转换剪辑。", 0, 24000);
        Assert.Equal(3, words.Length);
        Assert.Equal("剪", words[1].Text);
        Assert.Equal(10500, words[1].Start);
        Assert.Equal(14000, words[1].End);
        Assert.Equal("辑。", words[2].Text);
        Assert.Equal(19000, words[2].End);
    }

    [Fact]
    public void EnglishSubwordsStayTogetherAndTheOriginalSpacingIsKept()
    {
        var tokens = new WordAssembler();
        tokens.Add(" Screen"u8, 0, 6000);
        tokens.Add("cast"u8, 6000, 11000);
        tokens.Add(" ready"u8, 13000, 19000);
        tokens.Add("!"u8, 19000, 22000);
        var words = tokens.Finish("Screencast ready!", 0, 25000);
        Assert.Equal(2, words.Length);
        var cue = SpeechTiming.Line(words, 0, 1);
        Assert.Equal("Screencast ready!", cue.Text);
        Assert.Equal(19000, cue.End);
        Assert.Throws<InvalidDataException>(() => SpeechTiming.Line(words, 2, 2));
    }

    [Fact]
    public void ACorruptedWordFallsBackToTheMeasuredSegment()
    {
        var tokens = new WordAssembler();
        tokens.Add(new byte[] { 0xE5, 0x9B }, 3000, 5000);
        var words = tokens.Finish("回放", 2000, 12000);
        var one = Assert.Single(words);
        Assert.Equal(new SpeechWord(2000, 12000, "回放"), one);
    }

    [Fact]
    public void ExistingCaptionsMoveOnlyInwardAndNeverCrossCutsOrLoseTranslation()
    {
        var before = new CaptionTrack([new(Guid.NewGuid(), 0, 200000, "白剪辑", "BaiCut"), new(Guid.NewGuid(), 206000, 320000, "未匹配")]);
        var sound = new SpeechEvidence(360000, [new(35000, 78000), new(90000, 130000)], -40);
        var aligned = SpeechTiming.Align(before, sound);
        Assert.InRange(aligned.Cues[0].Start, 28000, 35000);
        Assert.InRange(aligned.Cues[0].End, 130000, 137000);
        Assert.Equal(before.Cues[0].Id, aligned.Cues[0].Id);
        Assert.Equal("BaiCut", aligned.Cues[0].Secondary);
        Assert.Equal(before.Cues[1], aligned.Cues[1]);
        Assert.Same(aligned, SpeechTiming.Align(aligned, sound));
    }
}
