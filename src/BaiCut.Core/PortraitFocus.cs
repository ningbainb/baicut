namespace BaiCut.Core;

// Locate one compact group in the *current* prediction. Never discard
// the full view, never carry a crop or mask across a seek or a hard cut.
public readonly record struct PortraitFocus(int Left,int Top,int Width,int Height,float Weight)
{
    public static PortraitFocus Locate(ReadOnlySpan<float> mask,int width,int height)
    {
        if(width is <8 or >4096 || height is <8 or >4096 || mask.Length!=width*height)
            throw new ArgumentException("Invalid person mask.");
        Span<int> cols=stackalloc int[width],rows=stackalloc int[height];
        cols.Clear();rows.Clear();
        int count=0;
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            if(!(mask[y*width+x]>.72f))continue;
            cols[x]++;rows[y]++;count++;
        }
        float occupancy=(float)count/mask.Length;
        if(occupancy is <.003f or >=.21f)return default;
        int discard=count/100;
        static int Margin(ReadOnlySpan<int> histogram,bool reverse,int discard)
        {
            for(int i=0;i<histogram.Length;i++)
            {
                discard-=histogram[reverse?histogram.Length-1-i:i];
                if(discard<0)return i;
            }
            return 0;
        }
        int l=Margin(cols,false,discard),r=width-Margin(cols,true,discard);
        int t=Margin(rows,false,discard),b=height-Margin(rows,true,discard);
        if(r-l>width*.65f || r-l<3 || b-t<6)return default;
        // Discrete zoom steps, generous margins and a central dead zone
        // avoid chasing a hand that just entered or exited the silhouette.
        int w=(r-l)*3<=width?width*9/16:(r-l)*2<=width?width*3/4:width;
        int h=b-t<=height/3?height*2/3:b-t<=height/2?height*7/8:height;
        if(w>=width&&h>=height)return default;
        static int Origin(int lo,int hi,int size,int full)
        {
            int middle=(full-size)/2;
            if(lo>=middle+size/10&&hi<=middle+size-size/10)return middle;
            int step=Math.Max(1,full/32);
            return Math.Clamp((lo+hi-size+step)/(2*step)*step,0,full-size);
        }
        float weight=Math.Clamp((.21f-occupancy)*16,0,1);
        return new(Origin(l,r,w,width),Origin(t,b,h,height),w,h,weight);
    }

    // Learn a small per-frame colour histogram from confident samples.
    // Never expand into a pixel with no semantic support. No trained skin
    // colour, previous frame, background photo or persistent identity data.
    public static void Support(Span<float> mask,ReadOnlySpan<float> colors,float weight)
    {
        if(weight<=0)return;
        int n=mask.Length;
        if(colors.Length!=checked(3*n))throw new ArgumentException("Invalid foreground colours.");
        Span<int> inside=stackalloc int[4096],outside=stackalloc int[4096];
        inside.Clear();outside.Clear();
        static int Level(float value)=>Math.Clamp((int)(value*16),0,15);
        static int Bin(ReadOnlySpan<float> c,int p,int n)=>
            (Level(c[p])<<8)|(Level(c[p+n])<<4)|Level(c[p+2*n]);
        for(int i=0;i<n;i++)
        {
            if(mask[i]>.80f)inside[Bin(colors,i,n)]++;
            else if(mask[i]<.035f)outside[Bin(colors,i,n)]++;
        }
        for(int i=0;i<n;i++)
        {
            float m=mask[i];
            if(m is <.055f or >.83f)continue;
            int k=Bin(colors,i,n);
            float evidence=(inside[k]+.2f)/(inside[k]+outside[k]+3f);
            float hint=Math.Clamp((evidence-.1f)*3,0,1)*Math.Min(1,(m-.05f)*6f);
            float reject=Math.Clamp((.03f-evidence)*30,0,1);
            mask[i]=m+weight*(hint*(1-m)*.84f-reject*m*.32f);
        }
    }

    // Preserve the original outside the refinement, especially when people
    // are separated. Discard a failed second pass instead of erasing a subject.
    public void Merge(Span<float> full,ReadOnlySpan<float> local,int width,int height)
    {
        if(Weight<=0)return;
        if(width<=0||height<=0||full.Length!=checked(width*height)||full.Length!=local.Length||
           Width<=0||Height<=0||Left<0||Top<0||Left>width-Width||Top>height-Height)
            throw new ArgumentException("Invalid person crop.");
        int expected=0,hit=0,found=0;
        for(int y=0;y<Height;y++)
        {
            int source=(int)((y+.5f)*height/Height)*width;
            for(int x=0;x<Width;x++)
            {
                bool prior=full[(y+Top)*width+Left+x]>.70f;
                bool next=local[source+(int)((x+.5f)*width/Width)]>.55f;
                if(prior)expected++;
                if(next)found++;
                if(prior&&next)hit++;
            }
        }
        if(expected==0 || hit<expected*.45f || found>expected*2.5f)return;
        float strength=Weight*Math.Clamp((hit/(float)expected-.42f)*2.5f,0,.78f);
        for(int y=0;y<Height;y++)
        {
            float v=(y+.5f)*height/Height-.5f;
            int row=(int)v*width,below=Math.Min(row+width,local.Length-width);
            v-=(int)v;
            for(int x=0;x<Width;x++)
            {
                float u=(x+.5f)*width/Width-.5f;
                int a=(int)u,b=Math.Min(a+1,width-1);
                u-=a;
                float m=float.Lerp(float.Lerp(local[row+a],local[row+b],u),float.Lerp(local[below+a],local[below+b],u),v);
                int p=(y+Top)*width+x+Left;
                int margin=Math.Min(Left==0?8:x,Left+Width==width?8:Width-1-x);
                margin=Math.Min(margin,Math.Min(Top==0?8:y,Top+Height==height?8:Height-1-y));
                float prior=full[p];
                // A soft tip or wisp often survives in only one view.
                // Give it support only when the other view agrees locally.
                float a0=Math.Min(prior,m),a1=Math.Max(prior,m);
                float agreement=Math.Clamp((a0-.06f)*4,0,1);
                float hint=agreement*Math.Clamp((a1-.16f)*4,0,1);
                float mixed=float.Lerp(prior,m,strength);
                mixed+=hint*Weight*.105f*(1-mixed);
                full[p]=float.Lerp(prior,mixed,Math.Min(1,margin*.125f));
            }
        }
    }
}
