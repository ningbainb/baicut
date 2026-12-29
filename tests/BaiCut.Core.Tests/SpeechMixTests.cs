namespace BaiCut.Core.Tests;

public class SpeechMixTests
{
    [Fact]
    public void MixedBackgroundIsExcludedAndPartialMicrophoneOverlapDoesNotEraseUncoveredSystemSpeech()
    {
        var edit = new EditSession(Guid.NewGuid(), 900000);
        var mic = new LayerClip(Guid.NewGuid(), LayerType.Mic, 180000, 270000);
        var system = new LayerClip(Guid.NewGuid(), LayerType.SystemSound, 0, 800000, 9000);
        var music = new LayerClip(Guid.NewGuid(), LayerType.Audio, 0, 900000);
        var narration = new LayerClip(Guid.NewGuid(), LayerType.Narration, 20000, 50000);
        foreach (var layer in new[] { mic, system, music, narration }) edit.SetLayer(layer);
        var result = SpeechMix.Select(edit.Current, true, new Dictionary<Guid, SpeechStem>(), true);
        Assert.DoesNotContain(result.Layers, x => x.Kind == LayerType.Audio);
        Assert.Contains(narration, result.Layers);
        var parts = result.Layers.Where(x => x.Kind == LayerType.SystemSound).ToArray();
        Assert.Equal(2, parts.Length);
        Assert.Equal(180000, parts[0].Length);
        Assert.Equal(450000, parts[1].Start);
        Assert.Equal(459000, parts[1].Offset);
        Assert.All(parts, x => Assert.Equal(system.Id, x.MediaId));
        Assert.Equal(4, edit.Current.Layers.Count);
        Assert.Contains(system, SpeechMix.Select(edit.Current, false, new Dictionary<Guid, SpeechStem>(), true).Layers);
    }

    [Fact]
    public void TrimmedClipsUseTheirOriginalMicrophoneInPointWithoutChangingTheEditorVolume()
    {
        var id = Guid.NewGuid();
        var editor = new EditSession(id, 900000);
        editor.Trim(90000, 180000);
        editor.SetVolume(.7);
        var stem = new SpeechStem(Guid.NewGuid(), 900000);
        var mix = SpeechMix.Select(editor.Current, true, new Dictionary<Guid, SpeechStem> { { id, stem } }, true);
        var voice = Assert.Single(mix.Layers);
        Assert.Equal(stem.Id, voice.MediaId);
        Assert.Equal(90000, voice.Offset);
        Assert.Equal(630000, voice.Length);
        Assert.Equal(.7, voice.Volume);
        Assert.Equal(0, mix.Clips[0].Volume);
        Assert.Equal(.7, editor.Current.Clips[0].Volume);
        Assert.Equal(630000, mix.Duration);
    }
}
