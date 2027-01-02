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
    public void SteepColourProjectionCannotStripTranslucentHairAgainstAHighlight()
    {
        // A shallow local colour difference creates a steep extrapolation.
        // A highlight on a mixed pixel must not erase the original soft edge.
        float fragile=PortraitDetail.Refine(98,92,93,129,.52f,149,165,183);
        Assert.InRange(fragile,.50f,.62f);
        float stable=PortraitDetail.Refine(138,138,138,128,.7f,0,0,0);
        Assert.True(stable<.3f);
    }

    [Fact]
    public void OriginalColourRescuesMixedPixelsButNotDetachedBackground()
    {
        var palette=new byte[PortraitPalette.Count];
        var rgb=new float[128*3];
        var mask=new float[128];
        for(int i=0;i<32;i++){rgb[i]=1;mask[i]=1;}
        PortraitPalette.Learn(mask,rgb,palette);
        var person=palette[PortraitPalette.Bin(255,0,0)];
        var wall=palette[PortraitPalette.Bin(0,0,0)];
        Assert.True(person>200&&wall<16);
        Assert.True(PortraitPalette.Resolve(.15f,.5f,person,true)>.5f);
        Assert.Equal(0,PortraitPalette.Resolve(0,0,person,false));
        Assert.Equal(1,PortraitPalette.Resolve(1,1,wall,false));
        Assert.True(PortraitPalette.Resolve(.45f,.2f,wall,false)<.3f);
    }

    [Fact]
    public void FineEdgeUsesThisFramesColourDifferencesAcrossBrightnessChanges()
    {
        const int n=300;
        float[] rgb=new float[n*3],mask=new float[n];
        var tones=new byte[PortraitPalette.ToneBytes];
        for(int i=0;i<n;i++)
        {
            bool person=i<100;
            rgb[i]=person?.70f:.22f;
            rgb[i+n]=person?.48f:.64f;
            rgb[i+2*n]=person?.41f:.72f;
            mask[i]=person?1:0;
        }
        Assert.Equal(1,PortraitPalette.Learn(mask,rgb,default,tones));
        Assert.True(PortraitPalette.Edge(.26f,.5f,tones,153,97,79,1,1)>.5f);
        Assert.True(PortraitPalette.Edge(.56f,.4f,tones,56,163,184,1,1)<.5f);
        Assert.Equal(.56f,PortraitPalette.Edge(.56f,.4f,tones,56,163,184,0,1));
        Assert.Equal(1,PortraitPalette.Edge(1,1,tones,56,163,184,1,1));
        Array.Clear(mask);
        PortraitPalette.Learn(mask,rgb,default,tones);
        Assert.Equal(.26f,PortraitPalette.Edge(.26f,.5f,tones,153,97,79,1,1));
    }

    [Fact]
    public void UnderexposureFadesColourEvidenceContinuously()
    {
        float[] rgb=new float[300],mask=new float[100];
        byte[] bins=new byte[PortraitPalette.Count];
        Assert.Equal(0,PortraitPalette.Learn(mask,rgb,bins));
        for(int i=0;i<30;i++)rgb[i+100]=.6f;
        Assert.InRange(PortraitPalette.Learn(mask,rgb,bins),.4f,.5f);
        Array.Fill(rgb,.5f);
        Assert.Equal(1,PortraitPalette.Learn(mask,rgb,bins));
    }

    [Fact]
    public void AllRgbNibblesAddressDistinctPaletteEntries()
    {
        var bins=new HashSet<int>();
        for(int r=0;r<256;r+=16)for(int g=0;g<256;g+=16)for(int b=0;b<256;b+=16)
            bins.Add(PortraitPalette.Bin((byte)r,(byte)g,(byte)b));
        Assert.Equal(PortraitPalette.Count,bins.Count);
        Assert.Equal(PortraitPalette.Count-1,PortraitPalette.Bin(255,255,255));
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
