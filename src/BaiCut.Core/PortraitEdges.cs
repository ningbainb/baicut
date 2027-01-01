namespace BaiCut.Core;

// A cutout can be fully transparent when the lens is covered. Keep the
// preview discoverable without flashing a warning for a blink or a fast turn.
public sealed class PortraitPresence
{
    private long? _emptySince;
    public bool Update(ReadOnlySpan<byte> bgra,long ms)
    {
        int needed=Math.Max(1,bgra.Length/(64*200));
        for(int i=3;i<bgra.Length;i+=64)
            if(bgra[i]>=128&&--needed==0){_emptySince=null;return false;}
        _emptySince??=ms;
        return ms-_emptySince.Value>=800;
    }
}

public static class PortraitEdges
{
    public static void Write(ReadOnlySpan<float> mask,ReadOnlySpan<float> colors,int width,int height,Span<byte> map)
    {
        int area=checked(width*height);
        if(width<=0||height<=0||mask.Length!=area||colors.Length!=checked(area*3)||map.Length!=checked(area*4))
            throw new ArgumentException("Invalid segmentation planes.");
        for(int p=0;p<area;p++)
        {
            float m=mask[p];
            if(!(m>.16f)){map[4*p+3]=0;continue;}
            if(m>=.98f)
            {
                // A mask can snap to one on the background side of a
                // high-contrast outline. Only inspect the one-pixel boundary.
                if(p>=width&&p+width<area&&p%width!=0&&p%width!=width-1&&
                    (mask[p-1]<.16f||mask[p+1]<.16f||mask[p-width]<.16f||mask[p+width]<.16f))
                    m=.97f;
                else {map[4*p+3]=255;continue;}
            }
            // Require nearby confident foreground. A smoothstep alone
            // makes small reflections float next to a moving head.
            int y=p/width,x=p-y*width,fg=-1,bg=-1,fd=10,bd=10;
            for(int j=Math.Max(y-2,0);j<=Math.Min(y+2,height-1);j++)
            for(int i=Math.Max(x-2,0);i<=Math.Min(x+2,width-1);i++)
            {
                int q=j*width+i;
                if(q==p)continue;
                int d=(i-x)*(i-x)+(j-y)*(j-y);
                if(mask[q]>.82f && d<fd){fg=q;fd=d;}
                if(mask[q]<.08f && d<bd){bg=q;bd=d;}
            }
            if(fg<0&&m<.79f){map[4*p+3]=0;continue;}
            if(fg>=0&&bg>=0)
            {
                // Suppress colour spill only when subject and background
                // are distinguishable and this pixel matches the latter.
                float contrast=Distance(colors,fg,bg,area);
                float similarity=Distance(colors,p,bg,area);
                if(contrast>.035f&&similarity<contrast*.3f)
                    m*=1-Math.Min(.95f,(contrast-.035f)*7f)*(1-similarity/(contrast*.3f));
            }
            float a=Math.Clamp((m-.16f)*(1f/.71f),0,1);
            map[4*p+3]=(byte)(255*a*a*(3-2*a)+.5f);
        }
    }

    private static float Distance(ReadOnlySpan<float> rgb,int a,int b,int n)
    {
        float r=rgb[a]-rgb[b],g=rgb[a+n]-rgb[b+n],blue=rgb[a+2*n]-rgb[b+2*n];
        return r*r+g*g+blue*blue;
    }
}
