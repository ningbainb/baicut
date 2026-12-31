using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class PrompterTests
{
    [Fact]
    public void DefaultsAndInvalidSettingsKeepTheLocalScriptUsable()
    {
        var defaults=new PrompterDraft();
        Assert.Equal(22,defaults.Font);
        Assert.Equal(.92,defaults.Opacity);
        Assert.False(defaults.Open);
        Assert.Equal(3,defaults.Lines);
        Assert.Equal(new double[]{.3,.5,.75,1,1.25,1.5,2,2.5},PrompterDraft.Rates);
        var stale=(defaults with {Text="保留换行\n第二段",Font=100,Speed=4,Opacity=.2,Lines=-2}).Normalize();
        Assert.Equal(40,stale.Font);
        Assert.Equal(1,stale.Speed);
        Assert.Equal(.55,stale.Opacity);
        Assert.Equal(3,stale.Lines);
        Assert.Equal("保留换行\n第二段",stale.Text);
        Assert.Equal(.92,(defaults with {Opacity=double.NaN}).Normalize().Opacity);
    }

    [Fact]
    public void ScrollingAccumulatesSubpixelsAndLimitsStallsRegardlessOfRefreshRate()
    {
        var draft=new PrompterDraft();
        foreach(int hz in new[]{30,60,120})
        {
            double position=0;
            for(int i=0;i<hz;i++)position=draft.Advance(position,1000,1d/hz);
            Assert.Equal(18.7,position,6);
        }
        Assert.Equal(18.7*.08,draft.Advance(0,1000,3),6);
        Assert.Equal(10,draft.Advance(10,1000,-1));
        Assert.Equal(100,draft.Advance(99.9,100,.05));
        Assert.Equal(0,PrompterDraft.ResumeAt(99.9,100));
        Assert.Equal(20,PrompterDraft.ResumeAt(20,100));
    }

    [Fact]
    public void HidingDuringSelectionOrUnsafeCaptureDoesNotForgetOpenPreference()
    {
        var draft=new PrompterDraft{Open=true};
        Assert.True(draft.CanShow(RecorderPhase.Idle,false,false));
        Assert.False(draft.CanShow(RecorderPhase.Picking,false,true));
        Assert.False(draft.CanShow(RecorderPhase.Countdown,false,true));
        Assert.False(draft.CanShow(RecorderPhase.Starting,true,true));
        Assert.False(draft.CanShow(RecorderPhase.Live,true,false));
        Assert.True(draft.CanShow(RecorderPhase.Live,false,false));
        Assert.True(draft.CanShow(RecorderPhase.Paused,true,true));
        Assert.False(draft.CanShow(RecorderPhase.Saving,true,true));
        Assert.False(draft.CanShow(RecorderPhase.Review,false,true));
        Assert.False((draft with {Open=false}).CanShow(RecorderPhase.Idle,false,true));
    }
}
