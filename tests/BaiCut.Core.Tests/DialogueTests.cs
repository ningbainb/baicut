namespace BaiCut.Core.Tests;

public sealed class DialogueTests
{
    private static readonly Guid Voice = Guid.NewGuid();
    private static CaptionCue Cue(long start, long end, string text, string next = "") => new(Guid.NewGuid(), start, end, text, next);

    [Fact]
    public void RecognitionIsIndependentOfVisualCutsAndOneUndo()
    {
        var edit = new EditSession(Voice, 900000);
        var initial = edit.Current;
        var first = Cue(4000, 152000, "你好", "Hello");
        var second = Cue(500000, 720000, "世界");
        Assert.True(edit.SetDialogue(new([first, second])));
        Assert.Same(first, edit.Current.Dialogue.At(80000));
        Assert.Null(edit.Current.Dialogue.At(152000));
        Assert.Single(edit.Current.Clips);
        Assert.True(initial.SamePlaybackAs(edit.Current));
        Assert.True(edit.Undo());
        Assert.Empty(edit.Current.Dialogue.Cues);
        Assert.True(edit.Redo());
        Assert.True(edit.Split(90000));
        Assert.Equal(2, edit.Current.Dialogue.Cues.Count);
    }

    [Fact]
    public void TwoRippleCutsPreserveTheSharedMediaClockAndCaptions()
    {
        var edit = new EditSession(Voice, 900000);
        var first = Cue(10000, 140000, "第一句");
        var tail = Cue(530000, 890000, "最后一句", "Last one");
        edit.SetDialogue(new([first, Cue(180000, 350000, "重复"), tail]));
        var mic = new LayerClip(Guid.NewGuid(), LayerType.Mic, 0, 900000);
        edit.SetLayer(mic);
        var old = edit.Current;
        Assert.True(edit.RemoveRanges([new(160000, 370000), new(350000, 400000), new(635000, 680000)]));
        Assert.Equal(615000, edit.Current.Duration);
        Assert.Equal(2, edit.Current.Dialogue.Cues.Count);
        var last = edit.Current.Dialogue.Cues.Last();
        Assert.Equal(290000, last.Start);
        Assert.Equal(605000, last.End);
        Assert.Equal("Last one", last.Secondary);
        Assert.Equal(3, edit.Current.Layers.Count);
        Assert.All(edit.Current.Layers, x => Assert.Equal(mic.Id, x.MediaId));
        Assert.Equal(680000, edit.Current.Map.Resolve(395000)!.Value.Ticks);
        Assert.True(edit.Undo());
        Assert.Same(old, edit.Current);
    }

    [Fact]
    public void ExportRangeRebasesCuesAndPreservesBilingualSrt()
    {
        var edit = new EditSession(Voice, 900000);
        edit.SetDialogue(new([Cue(10000, 278000, "你好", "Hello"), Cue(290000, 400000, "末尾")]));
        edit.Split(180000);
        var shortEdit = edit.Range(1, 1);
        Assert.Equal(0, shortEdit.Dialogue.Cues[0].Start);
        Assert.Equal(98000, shortEdit.Dialogue.Cues[0].End);
        Assert.Contains("你好\nHello", Subtitles.Encode(shortEdit).ReplaceLineEndings("\n"));
        Assert.Throws<InvalidDataException>(() => new CaptionTrack([Cue(0, 5000, "早"), Cue(2000, 10000, "晚")]));
        Assert.Throws<InvalidDataException>(() => new CaptionTrack([], new SubtitleLook { FontPercent = 0 }));
    }

    [Fact]
    public void VoiceRegionsRespectBreathsAndTrimLongPauses()
    {
        var frames = Enumerable.Repeat(-80f, 30).Concat(Enumerable.Repeat(-18f, 70)).Concat(Enumerable.Repeat(-75f, 12))
            .Concat(Enumerable.Repeat(-17f, 50)).Concat(Enumerable.Repeat(-80f, 50))
            .Concat(Enumerable.Repeat(-16f, 55)).Concat(Enumerable.Repeat(-90f, 25)).ToArray();
        var proof = SpeechEvidence.Analyze(frames, frames.Length * 1800L);
        Assert.Equal(2, proof.Phrases.Count);
        Assert.Equal(54000, proof.Phrases.First().Start);
        var trimmed = proof.Silences(new PauseRules(MinimumMs: 500, RetainMs: 200));
        Assert.Equal(3, trimmed.Count);
        Assert.Equal(72000, trimmed[1].Length);
        Assert.Empty(SpeechEvidence.Analyze(Enumerable.Repeat(-100f, 150).ToArray(), 270000).Silences(new()));
    }

    [Fact]
    public void RepeatedTakesKeepLastAndNeverSelectEntireProgram()
    {
        var first = Cue(0, 180000, "今天我们来学习如何录制屏幕。");
        var second = Cue(270000, 450000, "今天我们学习如何录制屏幕！");
        var final = Cue(470000, 700000, "这是剪辑台。");
        var cut = Assert.Single(SpeechEvidence.Repetitions([first, second, final]));
        Assert.Equal(0, cut.Start);
        Assert.Equal(first.End, cut.End);
        Assert.Empty(SpeechEvidence.Repetitions([first, final, second]));
        var edit = new EditSession(Voice, 720000);
        Assert.False(edit.RemoveRanges([new(0, 720000)]));
        Assert.False(edit.CanUndo);
    }
}
