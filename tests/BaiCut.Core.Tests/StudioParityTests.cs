using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class StudioParityTests
{
    [Fact]
    public void CompactOnlyAffectsSingleWindowHevcAndKeepsTheOriginalSize()
    {
        var standard=CaptureEncoding.Plan(CaptureCodec.Hevc,false,false);
        var small=CaptureEncoding.Plan(CaptureCodec.Hevc,false,true);
        Assert.True(small.Compact);
        Assert.True(small.Bitrate(3840,2160,60)<standard.Bitrate(3840,2160,60));
        Assert.Equal(standard,CaptureEncoding.Plan(CaptureCodec.Hevc,true,true));
        Assert.Equal(CaptureEncoding.Plan(CaptureCodec.H264,false,false),CaptureEncoding.Plan(CaptureCodec.H264,false,true));
        Assert.Equal(12000000u,CaptureEncoding.Plan(CaptureCodec.H264,true,false).Bitrate(1920,1080,60));
        Assert.Equal(CaptureCodec.H264,CaptureEncoding.Plan((CaptureCodec)99,false,true).Codec);
    }

    [Fact]
    public void LevelWaveUsesBothChannelsAndForgetsTheOldestSampleAfter44Ticks()
    {
        var wave=new InputWave();
        Assert.Equal(0,InputWave.Sample([]));
        Assert.Equal(0,InputWave.Sample([0,0,0]));
        Assert.True(InputWave.Sample([0,short.MinValue,0,0])>.4f);
        wave.Push(1);
        for(int i=1;i<44;i++)wave.Push(0);
        Assert.Equal(1,wave[0]);
        wave.Push(float.NaN);
        Assert.Equal(0,wave[0]);
        Assert.Equal(0,wave[43]);
        wave.Push(3);
        Assert.Equal(1,wave[43]);
        Assert.Equal(2.5,InputWave.Height(0));
        Assert.Equal(40,InputWave.Height(1));
    }

    [Fact]
    public void RetakeAndEditKeepTheChosenLineUnlessTheCaretOverridesIt()
    {
        var script=new PrompterScript("开场。\n在这里开始。\n这一行念错了。",18);
        script.Seek(1);
        var take=script.Bookmark;
        script.Seek(2);
        var revised=new PrompterScript("新的一段。\n开场。\n在这里开始。\n重录。",18);
        revised.Restore(take);
        Assert.Equal(2,revised.Index);
        revised.Restore(take,0);
        Assert.Equal(0,revised.Index);
        Assert.Equal(-1,revised.VisibleStart(3));
        Assert.Equal(0,revised.VisibleStart(2));
        revised.Hear("新的一段");
        Assert.Equal(1,revised.Index);
        revised.Seek(0);
        revised.Hear("新的一段");
        Assert.Equal(1,revised.Index);
        new PrompterScript("",18).Restore(take);
    }

    [Fact]
    public void RepeatedRecognitionDoesNotReadATwinLineTwice()
    {
        var s=new PrompterScript("先检查声音。先检查声音。然后录制。",18);
        s.Hear("先检查声音");
        Assert.Equal(1,s.Index);
        s.Hear("先检查声音嗯");
        Assert.Equal(1,s.Index);
        s.Hear("先检查声音嗯先检查声音");
        Assert.Equal(2,s.Index);
    }

    [Fact]
    public void KeepsQuantitiesAndClosingQuotesTogetherAcrossCueBoundaries()
    {
        var s=new PrompterScript("大约需要准备12,500 MB。接下来。",8);
        Assert.Equal("大约需要准备",s.TextAt(0));
        Assert.Equal("12,500 MB。",s.TextAt(1));
        Assert.Equal("“现在开始！”",new PrompterScript("“现在开始！” 下一条。",12).TextAt(0));
    }

    [Fact]
    public void CameraChoiceInitiallyFollowsMemoButThenStaysIndependent()
    {
        var saved=new PrompterDraft{Open=true};
        Assert.True(saved.StudioOpen);
        Assert.False((saved with {CameraEnabled=false}).StudioOpen);
        Assert.True((saved with {Open=false,CameraEnabled=true}).StudioOpen);
        Assert.False(saved.WarnOffScript);
    }
}
