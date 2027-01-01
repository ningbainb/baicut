using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class LiveSpeechTests
{
    [Fact]
    public void DelayedRecognitionStillGetsWordsBeforeASilentTailExactlyOnce()
    {
        var tap = new SpeechWindow();
        var stereo = new short[4 * 96000];
        Array.Fill(stereo, (short)2048, 96000, 48000);
        tap.PushStereo48(stereo, 12);
        var window = new float[SpeechWindow.Capacity];
        Assert.True(tap.Take(window, 12));
        Assert.Equal(.0625f, window[SpeechWindow.Rate]);
        tap.PushStereo48(new short[48000], 12);
        Assert.False(tap.Take(window, 12));
        tap.PushStereo48(stereo.AsSpan(96000,48000), 12);
        tap.PushStereo48(new short[4 * 96000], 12);
        Assert.False(tap.Take(window, 12));
    }

    [Fact]
    public void UsesOnlyCurrentMicrophoneGenerationAndKeepsStereoHistoryBounded()
    {
        var ring=new SpeechWindow();
        short[] stereo=new short[96000];
        Array.Fill(stereo,(short)4096);
        ring.PushStereo48(stereo,1);
        var work=new float[64000];
        Assert.True(ring.Take(work,1));
        Assert.Equal(0,work[47999]);
        Assert.Equal(.125f,work[48000]);
        Assert.False(ring.Take(work,1));
        Array.Fill(stereo,(short)-8192);
        ring.PushStereo48(stereo.AsSpan(0,200),2);
        Assert.False(ring.Take(work,1));
        ring.PushStereo48(stereo.AsSpan(200),2);
        Assert.True(ring.Take(work,2));
        Assert.Equal(0,work[47000]);
        Assert.Equal(-.25f,work[^1]);
        for(int i=0;i<5;i++)ring.PushStereo48(stereo,2);
        Assert.True(ring.Take(work,2));
        Assert.True(work.All(x=>x==-.25f));
        ring.PushStereo48(stereo,-1);
        Assert.False(ring.Take(work,-1));
    }
}
