using System.Runtime.CompilerServices;

namespace BaiCut.Core;

// A distant wrist or wisp may be smaller than one segmentation cell.
// Classify the original pixel against this frame's trusted colours, not
// the already mixed colour at the model resolution.
public static class PortraitPalette
{
    public const int Count=16*16*16;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Bin(byte r,byte g,byte b)=>((r>>4)<<8)|((g>>4)<<4)|(b>>4);

    // Three signed 65-bin histograms for R-G, G-B and the channel range.
    // Their ratios distinguish a strand from the backdrop when brightness
    // varies along the strand. Keep them in one extra BGRA texture row.
    public const int ToneBytes=1024;
    private const int Levels=65,Used=3*Levels;

    public static float Learn(ReadOnlySpan<float> mask,ReadOnlySpan<float> rgb,Span<byte> destination,
        Span<byte> tones=default)
    {
        int n=mask.Length,shadow=0,inside=0,outside=0;
        if(n==0 || rgb.Length!=checked(n*3) || destination.Length is not (0 or Count)
            || tones.Length is not (0 or ToneBytes))throw new ArgumentException("Invalid palette planes.");
        int size=destination.Length+Used;
        Span<int> fg=stackalloc int[size],bg=stackalloc int[size];
        fg.Clear();bg.Clear();
        static int Level(float c)=>Math.Clamp((int)(c*16),0,15);
        static int Channel(float c)=>Math.Clamp((int)(c*32+32.5f),0,64);
        for(int i=0;i<n;i++)
        {
            float r=rgb[i],g=rgb[n+i],b=rgb[2*n+i];
            if(r+2*g+b<.56f)shadow++;
            float m=mask[i];
            if(m is >=.025f and <=.88f)continue;
            var bins=m>.88f?fg:bg;
            if(m>.88f)inside++;else outside++;
            if(!destination.IsEmpty)bins[Used+(Level(r)<<8)+(Level(g)<<4)+Level(b)]++;
            bins[Channel(r-g)]++;
            bins[Levels+Channel(g-b)]++;
            bins[2*Levels+Channel(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b)))]++;
        }
        for(int k=0;k<destination.Length;k++)
            destination[k]=(byte)MathF.Round(255*(fg[Used+k]+.2f)/(fg[Used+k]+bg[Used+k]+3f));
        if(!tones.IsEmpty)
        {
            tones.Fill(128);
            if(inside>32&&outside>32)
            {
                float scale=outside/(float)inside;
                for(int k=0;k<Used;k++)
                {
                    float ratio=(fg[k]+2)*scale/(bg[k]+2*scale);
                    tones[k]=(byte)Math.Clamp((int)MathF.Round(128+32*MathF.Log2(ratio)),0,255);
                }
            }
        }
        // In low light the foreground and background collapse into the
        // same few bins. Fade the correction, keeping the soft matte.
        return Math.Clamp((.88f-shadow/(float)n)*2.5f,0,1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Edge(float a,float confidence,ReadOnlySpan<byte> tones,byte r,byte g,byte b,
        float focus,float exposure)
    {
        static int Code(int d)=>((d+255)*32+127)/255;
        int range=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
        float evidence=(tones[Code(r-g)]+tones[Levels+Code(g-b)]+tones[2*Levels+Code(range)]-384)*(1f/96);
        float boost=Math.Clamp((evidence-.5f)*.86f,0,1)*Math.Min(1,confidence*2+.33f);
        float reject=Math.Clamp((-.25f-evidence)*.8f,0,1)*Math.Min(1,(1-confidence)*5);
        // Close-ups keep the original shape and only lift soft tips.
        float support=.42f*Math.Max(0,1-1.2f*a)*(exposure-focus)+.74f*focus;
        return a+(1-a)*boost*support-a*reject*.44f*focus*Math.Clamp(1.9f-a*2.2f,0,1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Resolve(float alpha,float confidence,byte likelihood,bool edge)
    {
        float score=likelihood*(1f/255);
        float support=Math.Clamp((score-.14f)*3.4f,0,1)*Math.Min(1,alpha*4+(edge?.76f:0));
        float veto=Math.Clamp((.045f-score)*24,0,1)*(edge?.32f:1)*Math.Min(1,(1-confidence)*8);
        float corrected=alpha+.78f*(1-alpha)*support-.95f*alpha*veto;
        if(edge&&confidence>corrected)
        {
            float mix=.58f*Math.Min(1,(confidence-corrected)*4);
            corrected=float.Lerp(corrected,MathF.Sqrt(confidence),mix);
        }
        return corrected;
    }
}
