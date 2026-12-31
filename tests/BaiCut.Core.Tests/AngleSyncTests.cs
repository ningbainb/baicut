using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class AngleSyncTests
{
    private const long S=90_000;

    [Theory]
    [InlineData(84)]
    [InlineData(-65)]
    [InlineData(0)]
    public void FindsSignedLagAmidNoiseGainAndDifferentStarts(int lag)
    {
        var r=new Random(17);
        var reference=Enumerable.Range(0,1200).Select(i=>i%91<56?.12f*(float)r.NextDouble():.001f).ToArray();
        var secondary=Enumerable.Range(0,3100).Select(i=>(float)r.NextDouble()*.004f).ToArray();
        for(int i=0;i<reference.Length;i++)secondary[920+i+lag]+=reference[i]*.53f;
        var result=AngleSync.Match(reference,secondary,920*AngleSync.Step);
        Assert.True(result.HasValue);
        Assert.Equal(lag*AngleSync.Step,result.Value.Advance);
        Assert.True(result.Value.Score>.80);
    }

    [Fact]
    public void RejectsSilenceEmptyOverlapRepeatedPatternAndUnrelatedAudio()
    {
        var pulses=Enumerable.Range(0,1000).Select(i=>i%100<10?.4f:.002f).ToArray();
        var r=new Random(18);
        var other=pulses.Select(x=>(float)r.NextDouble()).ToArray();
        Assert.Null(AngleSync.Match(new float[1000],pulses,0));
        Assert.Null(AngleSync.Match(pulses,pulses,0));
        Assert.Null(AngleSync.Match(other,pulses,0));
        Assert.Null(AngleSync.Match(other,other,50*S));
        Assert.Null(AngleSync.Match(pulses[..90],pulses,0));
        Assert.Throws<OperationCanceledException>(()=>AngleSync.Match(other,other,0,new CancellationToken(true)));
    }

    [Fact]
    public void OffsetTrimsOnlyOverhangAndRetainsFramingAndSound()
    {
        var layer=new LayerClip(Guid.NewGuid(),LayerType.Video,S,5*S,S,.35,34,94,82,78){Framing=new(127,40,60)};
        var early=AngleSync.Place(layer,2*S,10*S,10*S);
        Assert.Equal(layer with {Start=0,Length=4*S,Offset=2*S},early);
        var late=AngleSync.Place(layer,-2*S,7*S,10*S);
        Assert.Equal(layer with {Start=3*S,Length=4*S},late);
        Assert.Null(AngleSync.Place(layer,7*S,10*S,10*S));
        Assert.Null(AngleSync.Place(layer,-8*S,7*S,10*S));
    }

    [Fact]
    public void LocalRealignmentSplitsOnceAndPreservesTheRestWithOneUndo()
    {
        var layer=new LayerClip(Guid.NewGuid(),LayerType.Video,S,6*S,0,0);
        var session=new EditSession(Guid.NewGuid(),10*S);
        session.SetLayer(layer);
        var before=session.Current;
        Assert.False(session.AlignLayer(layer,0,10*S,4*S));
        Assert.False(session.AlignLayer(layer,S,10*S,layer.Start));
        Assert.Same(before,session.Current);
        Assert.True(session.AlignLayer(layer,S/2,10*S,4*S));
        var parts=session.Current.Layers;
        Assert.Equal(2,parts.Count);
        Assert.Equal(layer with {Length=3*S},parts[0]);
        Assert.Equal(4*S,parts[1].Start);
        Assert.Equal(3*S,parts[1].Length);
        Assert.Equal(3*S+S/2,parts[1].Offset);
        Assert.Equal(layer.MediaId,parts[1].MediaId);
        Assert.NotEqual(layer.Id,parts[1].Id);
        Assert.True(session.Undo());
        Assert.Same(before,session.Current);
    }
}
