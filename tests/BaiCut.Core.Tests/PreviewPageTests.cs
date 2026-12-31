using BaiCut.Core;
namespace BaiCut.Core.Tests;

public class PreviewPageTests
{
    [Fact]
    public void PrioritizePlayheadThenRealCutsWhileContiguousSplitsSharePages()
    {
        Guid a=Guid.NewGuid(),b=Guid.NewGuid();
        var ranges=Enumerable.Range(0,500).Select(i=>new Cut(Guid.NewGuid(),a,i*9000L,9000))
            .Append(new Cut(Guid.NewGuid(),b,270000,900000)).ToArray();
        var plan=PreviewPages.Plan(ranges,4500000+90000,80).ToArray();
        Assert.Equal(new PreviewPage(b,2),plan[0]);
        Assert.Contains(new PreviewPage(a,0),plan.Take(5));
        Assert.Equal(plan.Length,plan.Distinct().Count());
        Assert.Equal(31,plan.Length);
        Assert.DoesNotContain(plan,x=>x.Source==b && x.Page==0);
    }

    [Fact]
    public void LargeSourcesShareAnIndexBudgetWithoutDuplicatingAliasedTracks()
    {
        var a=Guid.NewGuid();var b=Guid.NewGuid();
        var main=Enumerable.Range(0,800).Select(n=>new PreviewPage(a,n)).ToArray();
        var side=Enumerable.Range(0,800).Select(n=>new PreviewPage(b,n)).ToArray();
        var order=PreviewPages.Interleave([main,side,main],40).ToList();
        Assert.Equal(40,order.Count);
        Assert.Contains(new PreviewPage(b,0),order.Take(5));
        Assert.Equal(40,order.Distinct().Count());
        Assert.True(order.Count(key=>key.Source==a)>=16);
        Assert.True(order.Count(key=>key.Source==b)>=16);
    }

    [Fact]
    public void CacheLineProjectsRepeatedPageIntoEachOccurrenceAfterTrims()
    {
        const long s=90_000;
        var a=Guid.NewGuid();var b=Guid.NewGuid();
        var cuts=new Cut[]{new(Guid.NewGuid(),a,s,4*s),new(Guid.NewGuid(),b,2*s,s),new(Guid.NewGuid(),a,3*s,2*s)};
        Assert.Equal(new[]{new TimeSpan90(s,3*s),new TimeSpan90(5*s,6*s)},
            PreviewPages.Covered(cuts,[new(a,1)]));
        Assert.Equal(new[]{new TimeSpan90(s,7*s)},
            PreviewPages.Covered(cuts,[new(a,1),new(a,2),new(b,1)]));
        Assert.Empty(PreviewPages.Covered(cuts,[]));
    }

    [Fact]
    public void PlanningHugeOrReusedSourcesIsBounded()
    {
        Guid a=Guid.NewGuid();
        var cuts=new[]{new Cut(Guid.NewGuid(),a,9_000_000,90_000L*36000)};
        var plan=PreviewPages.Plan(cuts,90_000L*35999,32).ToArray();
        Assert.Equal(new PreviewPage(a,18049),plan[0]);
        Assert.Equal(32,plan.Length);
        Assert.Contains(new PreviewPage(a,50),plan);
        Assert.All(plan,x=>Assert.InRange(x.Page,50,18049));
    }
}
