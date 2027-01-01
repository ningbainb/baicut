namespace BaiCut.Core;

// Geometry adapted from DogSC 648c2d7 (MIT): CompositionScene.evaluateCamera,
// CameraMotion, CameraContentFill and FrameCameraScene. Positions are fractions
// of the available travel, not the center of a box measured in display pixels.
public enum PortraitShape { Square, Horizontal, Vertical, Original, Circle }

public sealed record PortraitStyle(PortraitShape Shape=PortraitShape.Square,int Roundness=50,
    int Border=3,int Shadow=25,int DuringZoom=70,bool Mirror=false)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Shape)||Roundness is <0 or >100||Border is <0 or >18||
            Shadow is <0 or >100||DuringZoom is <10 or >200)
            throw new InvalidDataException("人像外框参数无效。");
    }

    public static PortraitStyle Recorded(int shape)=>new(shape switch
    {
        0=>PortraitShape.Circle, 2=>PortraitShape.Original, _=>PortraitShape.Square
    });

    public double Aspect(double source)=>Shape switch
    {
        PortraitShape.Horizontal=>1.5, PortraitShape.Vertical=>.72,
        PortraitShape.Original=>Math.Max(.01,source), _=>1
    };
    public double Corner=>Shape==PortraitShape.Circle?.5:Roundness/200d;
    public double ScaleFactor(double zoom)=>1+(DuringZoom/100d-1)*Math.Clamp((zoom-1)/.565,0,1);

    public PortraitFrame Layout(LayerClip clip,int width,int height,int sourceWidth,int sourceHeight,double zoom)
    {
        double side=Math.Min(width,height), unit=side/1080;
        double aspect=Aspect((double)sourceWidth/sourceHeight);
        double h=Math.Clamp(side*clip.Scale/100*ScaleFactor(zoom),72*unit,side*1.2);
        h=Math.Min(h,width*1.2/aspect);
        double w=h*aspect;
        double edge=side*.035+Border*unit;
        double dx=Inset(width,w,edge),dy=Inset(height,h,edge);
        double x=dx+(width-w-2*dx)*clip.Left/100;
        double y=dy+(height-h-2*dy)*clip.Top/100;
        var crop=Fill(sourceWidth,sourceHeight,w,h,clip.Framing??VideoFraming.Default);
        return new(x,y,w,h,Math.Min(w,h)*Corner,Border*unit,14*unit,8*unit,Shadow*.01,
            Mirror?1-crop.U:crop.U,crop.V,Mirror?-crop.Width:crop.Width,crop.Height,dx,dy);
    }

    private static double Inset(double axis,double span,double requested)=>Math.Min(requested,Math.Max(0,(axis-span)*.5));

    // Sample the full source, independent of the destination mask. A 1% overscan
    // avoids a light seam from rounded video apertures and fractional coordinates.
    public static (double U,double V,double Width,double Height) Fill(double sourceW,double sourceH,
        double w,double h,VideoFraming view)
    {
        double scale=Math.Max(w/sourceW,h/sourceH)*1.01*(view.Zoom*.01);
        double uw=w/(sourceW*scale),vh=h/(sourceH*scale);
        return ((1-uw)*view.X*.01,(1-vh)*view.Y*.01,uw,vh);
    }
}

public readonly record struct PortraitFrame(double X,double Y,double Width,double Height,double Radius,
    double Border,double Blur,double Offset,double Shadow,double U,double V,double USize,double VSize,
    double InsetX,double InsetY)
{
    public FrameRect Aperture=>new((int)Math.Round(X),(int)Math.Round(Y),
        Math.Max(2,(int)Math.Round(Width)),Math.Max(2,(int)Math.Round(Height)));
    public FrameRect Bounds
    {
        get
        {
            double pad=Border+1+(Shadow>0?3*Blur:0);
            int l=(int)Math.Floor(X-pad),t=(int)Math.Floor(Y-pad);
            return new(l,t,(int)Math.Ceiling(X+Width+pad)-l,
                (int)Math.Ceiling(Y+Height+pad+(Shadow>0?Offset:0))-t);
        }
    }
    public bool Contains(double x,double y)
    {
        double dx=Math.Abs(x-X-Width*.5)-Width*.5-Border;
        double dy=Math.Abs(y-Y-Height*.5)-Height*.5-Border;
        if(dx>0||dy>0)return false;
        double r=Radius+Border,limit=Math.Min(Width,Height)*.5+Border;
        if(r<=0)return true;
        double blend=Math.Clamp((r/limit-.85)/.15,0,1);
        double e=Math.Min(1.5*r,limit)*(1-blend)+r*blend;
        double a=Math.Max(dx+e,0)/e,b=Math.Max(dy+e,0)/e;
        return (1-blend)*(Math.Pow(a,3.2)+Math.Pow(b,3.2))+blend*(a*a+b*b)<=1;
    }
}
