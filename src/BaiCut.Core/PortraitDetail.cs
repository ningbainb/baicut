using System.Numerics;
using System.Runtime.CompilerServices;

namespace BaiCut.Core;

// Build a small colour-line model only around a boundary. The input is the
// sharp camera RGB, not the defocused backdrop. A single linear tap in
// the shader can then recover coverage at the ORIGINAL output resolution.
public static class PortraitDetail
{
    public const uint Neutral=0x80808080;
    public static void Build(ReadOnlySpan<float> rgb,int w,int h,ReadOnlySpan<byte> matte,Span<byte> guide)
    {
        int n=checked(w*h);
        if(w<1||h<1||rgb.Length!=checked(n*3)||matte.Length!=checked(n*4)||guide.Length!=matte.Length)
            throw new ArgumentException("Invalid detail planes.");
        guide.Fill(128);
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int p=y*w+x,i=p*4+3;
            int a=matte[i];
            bool outer=false;
            if((a==0||a==255)&&x>0&&x+1<w&&y>0&&y+1<h&&
                matte[i-4]==a&&matte[i+4]==a&&matte[i-4*w]==a&&matte[i+4*w]==a&&
                matte[i-4*w-4]==a&&matte[i-4*w+4]==a&&matte[i+4*w-4]==a&&matte[i+4*w+4]==a)
            {
                // One extra cell out can contain a strand whose mean colour
                // was lost in downsampling. Require strong nearby support.
                if(a==255||x<2||x+2>=w||y<2||y+2>=h||
                    (matte[i-8]<205&&matte[i+8]<205&&matte[i-8*w]<205&&matte[i+8*w]<205))continue;
                outer=true;
            }
            Vector3 f=default,b=default;
            float nf=0,nb=0,energy=0;
            int radius=outer?3:2;
            for(int v=Math.Max(0,y-radius);v<=Math.Min(h-1,y+radius);v++)
            for(int u=Math.Max(0,x-radius);u<=Math.Min(w-1,x+radius);u++)
            {
                int j=v*w+u,coverage=matte[j*4+3];
                if(coverage is >46 and <209)continue;
                float weight=1f/(1+(u-x)*(u-x)+(v-y)*(v-y));
                if(p==j)weight=.35f;
                var colour=new Vector3(rgb[j+2*n],rgb[j+n],rgb[j]);
                energy+=weight*colour.LengthSquared();
                if(coverage>=209){f+=colour*weight;nf+=weight;}
                else{b+=colour*weight;nb+=weight;}
            }
            if(nf<.42f||nb<.42f)continue;
            f/=nf;b/=nb;
            Vector3 d=f-b;
            float contrast=d.LengthSquared();
            if(!(contrast>.008f))continue;
            // Don't invent detail in a flat wall or a noisy textured region.
            float noise=Math.Max(0,(energy-nf*f.LengthSquared()-nb*b.LengthSquared())/(nf+nb));
            float confidence=outer?.79f*contrast/(contrast+.035f+noise*3f)
                :.97f*contrast/(contrast+.009f+noise*1.35f);
            var slope=d*(confidence/contrast);
            float offset=confidence*(.5f-a/255f)-Vector3.Dot(slope,(f+b-new Vector3(1))*.5f);
            float peak=Math.Max(Math.Abs(offset),Vector3.Abs(slope).MaxComponent());
            float k=peak>3.9f?3.9f/peak:1;
            guide[i-3]=Pack(k*slope.X);
            guide[i-2]=Pack(k*slope.Y);
            guide[i-1]=Pack(k*slope.Z);
            guide[i]=Pack(k*offset);
        }
    }

    private static float MaxComponent(this Vector3 v)=>Math.Max(v.X,Math.Max(v.Y,v.Z));
    private static byte Pack(float value)=>(byte)Math.Clamp((int)MathF.Round(value*32)+128,0,255);

    public static float Refine(ReadOnlySpan<byte> guide,float prior,byte b,byte g,byte r)=>
        Refine(guide[0],guide[1],guide[2],guide[3],prior,b,g,r);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Refine(float x,float y,float z,float bias,float prior,byte b,byte g,byte r)
    {
        float d=(x-128)*(b/255f-.5f)+(y-128)*(g/255f-.5f)+(z-128)*(r/255f-.5f)+(bias-128);
        // A steep projection amplifies tiny colour changes into a strong
        // negative correction on translucent pixels. Retain the semantic
        // edge in that case. Positive detail is still allowed to surface.
        if(d<0&&r+2*g+b>560)
        {
            float u=x-128,v=y-128,w=z-128;
            float fragile=Math.Clamp(((u*u+v*v+w*w)*(1f/1024)-1)*(1f/2.25f),0,1);
            float soft=4*prior*(1-prior);
            float highlight=Math.Clamp((r+2*g+b-560)*(1f/96),0,1);
            d*=1-highlight*fragile*soft*soft*soft*soft;
        }
        return Math.Clamp(prior+d*(1f/32),0,1);
    }
}
