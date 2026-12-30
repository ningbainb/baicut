namespace BaiCut.Core.Tests;

public class AudioRingTests
{
    [Fact]
    public void UnavailableDeviceFramesAreSilentInsteadOfReplayingStaleData()
    {
        var ring = new AudioRing(4);
        ring.Write(0, [4, 6, 10, 12]);
        ring.Write(5, [55, 66]);
        Assert.Equal((short)0, ring.Read(1, 0));
        Assert.Equal((short)0, ring.Read(4, 0));
        Assert.Equal((short)55, ring.Read(5, 0));
        Assert.Equal((short)66, ring.Read(5, 1));
    }

    [Fact]
    public void TwoInputsMixWithSaturationAndIndependentSilence()
    {
        var mic = new AudioRing(10);
        var system = new AudioRing(10);
        mic.Write(3, [30000, -20000, 1500, -1800]);
        system.Write(2, [2500, 4800, 30000, -29000]);
        var result = new short[8];
        AudioRing.Mix(mic, system, 2, result);
        Assert.Equal(new short[] { 2500, 4800, 32767, -32768, 1500, -1800, 0, 0 }, result);
        AudioRing.Mix(null, system, 2, result);
        Assert.Equal(new short[] { 2500, 4800, 30000, -29000, 0, 0, 0, 0 }, result);
    }

    [Fact]
    public void AudioBlockCannotCarryPausedOrMutedSoundAcrossResume()
    {
        var clock = new CaptureClock();
        clock.Start(10_000_000);
        Assert.True(clock.TryMapAudio(10_010_000, 480, 48_000, out var first, out int trim));
        Assert.Equal(0, first);
        Assert.Equal(432, trim);
        clock.Pause(20_000_000);
        Assert.False(clock.TryMapAudio(23_000_000, 480, 48_000, out _, out _));
        clock.Resume(40_000_000);
        Assert.True(clock.TryMapAudio(40_050_000, 480, 48_000, out first, out trim));
        Assert.Equal(48_000, first);
        Assert.Equal(240, trim);
        clock.SetMuted(true, 41_000_000);
        Assert.False(clock.TryMapAudio(41_200_000, 480, 48_000, out _, out _));
        Assert.True(clock.Map(41_200_000, out var video));
        Assert.Equal(11_200_000, video);
        clock.SetMuted(false, 42_000_000);
        Assert.True(clock.TryMapAudio(42_020_000, 480, 48_000, out first, out trim));
        Assert.Equal(57_600, first);
        Assert.Equal(384, trim);
        Assert.False(clock.TryMapAudio(41_900_000, 480, 48_000, out _, out _));
        Assert.True(clock.TryMapAudio(43_000_000, 480, 48_000, out first, out trim));
        Assert.Equal(61_920, first);
        Assert.Equal(0, trim);
    }

    [Fact]
    public void NegativePreRollIsTrimmedToTheFirstActiveSample()
    {
        var ring = new AudioRing(8);
        ring.Write(-1, [30, 40, 50, 60]);
        Assert.Equal((short)50, ring.Read(0, 0));
        Assert.Equal((short)60, ring.Read(0, 1));
        Assert.Throws<ArgumentException>(() => ring.Write(0, [1]));
    }
}
