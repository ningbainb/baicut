using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class PortraitDetailTests
{
    [Fact]
    public void DistantPairSharesOneCropAndMissingBodiesAreNeverSynthesized()
    {
        const int w=128,h=72;
        float[] mask=new float[w*h];
        Assert.Equal(0,PortraitFocus.Locate(mask,w,h).Weight);
        for(int y=16;y<63;y++)
        for(int x=8;x<36;x++)
            if(x<18||x>26)mask[y*w+x]=.97f;
        var region=PortraitFocus.Locate(mask,w,h);
        Assert.True(region.Weight>.6f);
        Assert.InRange(region.Width,w/2,w-1);
        Assert.InRange(region.Left,0,8);
        Assert.True(region.Left+region.Width>=36&&region.Top<=16&&region.Top+region.Height>=63);
        Array.Fill(mask,.85f);
        Assert.Equal(0,PortraitFocus.Locate(mask,w,h).Weight);
    }

    [Fact]
    public void SeparatedSubjectsAndFullWidthShotsKeepTheWholeView()
    {
        const int w=80,h=40;
        float[] mask=new float[w*h];
        for(int y=5;y<h;y++)
        for(int x=2;x<w-2;x++)if(x<8||x>w-9)mask[y*w+x]=1;
        Assert.Equal(0,PortraitFocus.Locate(mask,w,h).Weight);
    }

    [Fact]
    public void OriginalPixelsSeparateAFineStrandFromTheWallInOneMaskCell()
    {
        const int w=18,h=10,n=w*h;
        float[] mask=new float[n],rgb=new float[3*n];
        byte[] map=new byte[n*4],guide=new byte[n*4];
        for(int i=0;i<n;i++)
        {
            bool hair=i%w<9;
            mask[i]=hair?1:0;
            rgb[i]=rgb[i+n]=rgb[i+2*n]=hair?.14f:.83f;
        }
        PortraitEdges.Write(mask,rgb,w,h,map);
        PortraitDetail.Build(rgb,w,h,map,guide);
        int edge=4*(5*w+9);
        var model=guide.AsSpan(edge,4);
        Assert.True(PortraitDetail.Refine(model,0,36,36,36)>.55f);
        Assert.True(PortraitDetail.Refine(model,0,211,211,211)<.1f);
        Assert.InRange(PortraitDetail.Refine(model,0,120,120,120),.17f,.75f);
        Assert.Equal(0,PortraitDetail.Refine(guide.AsSpan(edge+24,4),0,36,36,36));
    }

    [Fact]
    public void WeakForegroundColourCanRecoverButIdenticalBackgroundWithoutAMaskCannot()
    {
        const int n=80*40;
        float[] rgb=new float[n*3],mask=new float[n];
        for(int i=0;i<340;i++) { rgb[i]=.7f;mask[i]=.95f; }
        rgb[340]=rgb[341]=.7f;
        mask[340]=mask[1200]=.27f;
        PortraitFocus.Support(mask,rgb,1);
        Assert.True(mask[340]>.60f);
        Assert.Equal(0,mask[341]);
        Assert.True(mask[1200]<.30f);
    }

    [Fact]
    public void AFailedSecondPredictionLeavesTheOriginalPersonIntact()
    {
        float[] first=Enumerable.Repeat(.86f,512).ToArray();
        new PortraitFocus(4,0,16,16,1).Merge(first,new float[512],32,16);
        Assert.All(first,x=>Assert.Equal(.86f,x));
    }

    [Fact]
    public void SimilarColoursKeepTheSoftNetworkEstimate()
    {
        const int w=12,h=8,n=w*h;
        var rgb=Enumerable.Repeat(.51f,n*3).ToArray();
        byte[] guide=new byte[4*n],map=new byte[4*n];
        for(int i=0;i<n;i++)map[i*4+3]=(byte)(i%w<6?255:0);
        PortraitDetail.Build(rgb,w,h,map,guide);
        Assert.Equal(.37f,PortraitDetail.Refine(guide.AsSpan(4*(3*w+6),4),.37f,128,129,130),3);
    }
}
