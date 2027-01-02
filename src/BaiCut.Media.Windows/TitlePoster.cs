using BaiCut.Core;

namespace BaiCut.Media.Windows;

// A shelf carries one small bitmap per design. Allocate the live compositor
// only for the tile currently under the pointer. Avoid a device per thumbnail.
public static partial class TitlePixels
{
    public static CaptionFrame Poster(TitleArt art,int width=224,int height=126)
    {
        art.Validate();
        if(width is <8 or >1024||height is <8 or >1024)throw new ArgumentOutOfRangeException(nameof(width));
        double ratio=art.Aspect>0?art.Aspect:width/(double)height;
        double cw=Math.Min(width,ratio*height),ch=cw/ratio;
        var pixels=new byte[width*height*4];
        foreach(var n in art.Layers)
        {
            var pose=n.Pose(art.Poster,art.Seconds);
            if(pose.Alpha<=0||pose.Reveal<=0)continue;
            var tile=Render(n,(int)cw,(int)ch);
            double c=Math.Cos(pose.Angle*Math.PI/180),s=Math.Sin(pose.Angle*Math.PI/180);
            double w=Math.Max(1,cw*pose.W),h=Math.Max(1,ch*pose.H);
            double dx=(Math.Abs(w*c)+Math.Abs(h*s))*.5,dy=(Math.Abs(w*s)+Math.Abs(h*c))*.5;
            double cx=(width-cw)*.5+pose.X*cw,cy=(height-ch)*.5+pose.Y*ch;
            int x0=Math.Max(0,(int)Math.Floor(cx-dx)),x1=Math.Min(width,(int)Math.Ceiling(cx+dx));
            int y0=Math.Max(0,(int)Math.Floor(cy-dy)),y1=Math.Min(height,(int)Math.Ceiling(cy+dy));
            for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++)
            {
                double ax=x+.5-cx,ay=y+.5-cy;
                double u=(ax*c+ay*s)/w+.5,v=(ay*c-ax*s)/h+.5;
                if(u<0||u>=pose.Reveal||v<0||v>=1)continue;
                int j=((int)(v*tile.Box.Height)*tile.Box.Width+(int)(u*tile.Box.Width))*4;
                int d=(y*width+x)*4;
                double inverse=1-pose.Alpha*tile.Bgra[j+3]/255;
                for(int k=0;k<4;k++)
                    pixels[d+k]=(byte)Math.Min(255,(int)Math.Round(tile.Bgra[j+k]*pose.Alpha+pixels[d+k]*inverse));
            }
        }
        return new(new(0,0,width,height),pixels);
    }
}
