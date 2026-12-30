using System.Buffers.Binary;

namespace BaiCut.Core.Tests;

public sealed class InteractionSoundTests
{
    [Fact]
    public void StreamedClicksAndMotionKeepExactStereoSamplesAcrossBlocks()
    {
        var cues=new InteractionCue[] { new(44300,InteractionCueKind.MotionPush),new(44999,InteractionCueKind.Click,.7),
            new(90000,InteractionCueKind.MotionRelease),new(174000,InteractionCueKind.Click) };
        var mix = new InteractionSoundLook(true,true);
        var reference = InteractionSoundSynth.RenderWav(180000,cues,mix);
        using var result = new MemoryStream();
        InteractionSoundSynth.WriteWave(result,180000,cues,mix);
        Assert.Equal(reference,result.ToArray());
        Assert.Equal(44 + 24000*2*4,result.Length);
    }

    private static bool HasNonZeroSamples(byte[] wav)
    {
        for (int i = 44; i + 1 < wav.Length; i += 2)
        {
            if (BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(i, 2)) != 0)
                return true;
        }
        return false;
    }

    private static double PeakAmplitude(byte[] wav, int startFrame = 0, int endFrame = -1)
    {
        int totalFrames = (wav.Length - 44) / 4;
        int lo = Math.Clamp(startFrame, 0, totalFrames);
        int hi = endFrame < 0 ? totalFrames : Math.Clamp(endFrame, lo, totalFrames);
        int peak = 0;
        for (int f = lo; f < hi; f++)
        {
            int pos = 44 + f * 4;
            int l = Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(pos, 2)));
            int r = Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(pos + 2, 2)));
            peak = Math.Max(peak, Math.Max(l, r));
        }
        return peak / 32767.0;
    }

    [Theory]
    [InlineData(ClickSoundVoice.Quiet)]
    [InlineData(ClickSoundVoice.Crisp)]
    [InlineData(ClickSoundVoice.Trackpad)]
    public void ClickVoicesProduceValidStereoPcmWav(ClickSoundVoice voice)
    {
        var look = new InteractionSoundLook(ClickEnabled: true, ClickVoice: voice, ClickVolume: 65);
        var cues = new[] { new InteractionCue(45_000, InteractionCueKind.Click, 1.0) };
        var wav = InteractionSoundSynth.RenderWav(180_000, cues, look);
        Assert.NotNull(wav);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(24_000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22, 2)));
        Assert.True(HasNonZeroSamples(wav));
    }

    [Theory]
    [InlineData(MotionSoundVoice.Bass)]
    [InlineData(MotionSoundVoice.Soft)]
    public void MotionVoicesProduceValidPushAndReleaseAudio(MotionSoundVoice voice)
    {
        var look = new InteractionSoundLook(MotionEnabled: true, MotionVoice: voice, MotionVolume: 70);
        var cues = new[]
        {
            new InteractionCue(10_000, InteractionCueKind.MotionPush, 1.0),
            new InteractionCue(90_000, InteractionCueKind.MotionRelease, 0.9)
        };
        var wav = InteractionSoundSynth.RenderWav(180_000, cues, look);
        Assert.NotNull(wav);
        Assert.True(PeakAmplitude(wav, 0, 24_000) > 0.05);
        Assert.True(PeakAmplitude(wav, 24_000, 48_000) > 0.04);
    }

    [Fact]
    public void DoubleClickAttenuatesSecondHitAndContinuousModeStaysQuiet()
    {
        var src = Guid.NewGuid();
        var session = new EditSession(src, 900_000, new PointerLook(LensMode.Continuous));
        Assert.True(session.SetSounds(new InteractionSoundLook(MotionEnabled: true, ClickEnabled: true)));
        var samples = new PointerSample[]
        {
            new(90_000, 0.5, 0.5, true, true),
            new(103_500, 0.5, 0.5, true, true) // 150 ms later -> double click
        };
        var cues = InteractionSoundSynth.CollectCues(
            session.Current,
            id => id == src ? samples : null,
            _ => [new LensShot(0, 180_000, 270_000, 90_000, 160, 0.5, 0.5, false, false)]);
        Assert.Equal(2, cues.Count);
        Assert.All(cues, c => Assert.Equal(InteractionCueKind.Click, c.Kind));
        Assert.Equal(1.0, cues[0].Gain, 3);
        Assert.Equal(0.72, cues[1].Gain, 3);
    }

    [Fact]
    public void AuditionAndSessionHistoryWorkCleanly()
    {
        var motionWav = InteractionSoundSynth.RenderAuditionWav(isMotion: true, 0, 55);
        var clickWav = InteractionSoundSynth.RenderAuditionWav(isMotion: false, 1, 45);
        Assert.True(motionWav.Length > 44 && HasNonZeroSamples(motionWav));
        Assert.True(clickWav.Length > 44 && HasNonZeroSamples(clickWav));

        var session = new EditSession(Guid.NewGuid(), 450_000);
        var before = session.Current;
        Assert.True(session.SetSounds(new InteractionSoundLook(ClickEnabled: true, ClickVolume: 50)));
        Assert.False(session.Current.SameAudioAs(before));
        Assert.True(session.Undo());
        Assert.True(session.Current.SameAudioAs(before));
    }

    [Fact]
    public void InvalidSoundVolumeThrows()
    {
        var session = new EditSession(Guid.NewGuid(), 450_000);
        Assert.Throws<InvalidDataException>(() => session.SetSounds(new InteractionSoundLook(ClickEnabled: true, ClickVolume: 101)));
        Assert.Throws<InvalidDataException>(() => session.SetSounds(new InteractionSoundLook(MotionEnabled: true, MotionVolume: -1)));
    }
}
