namespace BaiCut.Core;

// Geometry adapted from DogSC 648c2d7 (MIT): CompositionScene.evaluateCamera,
// CameraMotion, CameraContentFill and FrameCameraScene. Positions are fractions
// of the available travel, not the center of a box measured in display pixels.
public enum PortraitBackground { Original, Cutout, Blur }
public enum PortraitShape { Square, Horizontal, Vertical, Original, Circle, Frameless }

public sealed record PortraitStyle(PortraitShape Shape=PortraitShape.Square,int Roundness=50,
    int Border=3,int Shadow=25,int DuringZoom=70,bool Mirror=false,
    PortraitBackground Background=PortraitBackground.Original,int BlurAmount=55)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CameraStep[]? Moves {get;init;}
    public void Validate()
    {
        CameraStep.Validate(Moves);
        if(Shape==PortraitShape.Frameless&&Background==PortraitBackground.Original||
            !Enum.IsDefined(Background)||BlurAmount is <1 or >100||!Enum.IsDefined(Shape)||Roundness is <0 or >100||Border is <0 or >18||
            Shadow is <0 or >100||DuringZoom is <10 or >200)
            throw new InvalidDataException("人像外框参数无效。");
    }

    public static PortraitStyle Recorded(int shape,PortraitBackground background=PortraitBackground.Original)=>new(shape switch
    {
        0=>PortraitShape.Circle, 2=>PortraitShape.Original, _=>PortraitShape.Square
    },Background:background);

    [System.Text.Json.Serialization.JsonIgnore]
    public int VisibleBorder=>Shape==PortraitShape.Frameless||Background==PortraitBackground.Cutout?0:Border;
    [System.Text.Json.Serialization.JsonIgnore]
    public int VisibleShadow=>Shape==PortraitShape.Frameless||Background==PortraitBackground.Cutout?0:Shadow;
    public double Aspect(double source)=>Shape switch
    {
        PortraitShape.Horizontal=>1.5, PortraitShape.Vertical=>.72,
        PortraitShape.Original or PortraitShape.Frameless=>Math.Max(.01,source), _=>1
    };
    public double Corner=>Shape==PortraitShape.Frameless?0:Shape==PortraitShape.Circle?.5:Roundness/200d;
    public double ScaleFactor(double zoom)=>1+(DuringZoom/100d-1)*Math.Clamp((zoom-1)/.565,0,1);

    public static FrameRect Unframed(LayerClip cut,CaptureSize size,int width,int height)
    {
        int w=Math.Max(2,size.Width*cut.Scale/100&~1),h=Math.Max(2,size.Height*cut.Scale/100&~1);
        if(cut.Rotation?.SwapsAxes==true)(width,height)=(height,width);
        var fit=new CaptureSize(w,h).Fit(width,height);
        return new((size.Width-fit.Width)*cut.Left/100&~1,(size.Height-fit.Height)*cut.Top/100&~1,
            fit.Width,fit.Height);
    }

    public PortraitFrame Layout(LayerClip clip,int width,int height,int sourceWidth,int sourceHeight,double zoom,long? tick=null)
    {
        var initial=BaseFrame(clip,width,height,sourceWidth,sourceHeight,zoom);
        if(Moves is not {Length:>0} path||tick==null)return initial;
        long t=tick.Value-clip.Start+clip.Offset;
        int slot=CameraStep.Locate(path,t);
        if(slot<0)return initial;
        var shot=path[slot];
        if(clip.Rotation?.SwapsAxes==true)(sourceWidth,sourceHeight)=(sourceHeight,sourceWidth);
        PortraitFrame Target(CameraStep m)
        {
            double side=Math.Min(width,height),u=side/1080;
            double aspect=m.Shape switch{PortraitShape.Original or PortraitShape.Frameless=>sourceWidth/(double)sourceHeight,
                PortraitShape.Vertical=>.72,PortraitShape.Horizontal=>1.5,_=>1};
            double h=m.Full?height:Math.Min(width/aspect,side*m.Size/100);
            double w=m.Full?width:h*aspect;
            double dx=Inset(width,w,side*.035+VisibleBorder*u),dy=Inset(height,h,side*.035+VisibleBorder*u);
            double corner=m.Full?0:m.Shape==PortraitShape.Circle?.5:m.Roundness/200d;
            var crop=Fill(sourceWidth,sourceHeight,w,h,clip.Framing??VideoFraming.Default);
            return new(dx+(width-w-2*dx)*m.Left*.01,dy+(height-h-2*dy)*m.Top*.01,w,h,
                Math.Min(w,h)*corner,m.Full?0:VisibleBorder*u,14*u,m.Full?0:8*u,m.Full?0:VisibleShadow*.01,
                Mirror?1-crop.U:crop.U,crop.V,Mirror?-crop.Width:crop.Width,crop.Height,dx,dy){Alpha=m.Opacity*.01};
        }
        var end=Target(shot);
        bool next=slot+1<path.Length&&path[slot+1].Start-shot.End<=750;
        bool prev=slot>0&&shot.Start-path[slot-1].End<=750;
        double easeIn=CameraStep.Ease(t-shot.Start,shot.EnterMs);
        double easeOut=next?1:CameraStep.Ease(shot.End-t,shot.ReturnMs);
        if(easeIn>=1&&easeOut>=1)return end;
        var from=prev&&easeIn<1?Target(path[slot-1]):initial;
        return CameraStep.Blend(from,end,Math.Min(easeIn,easeOut),sourceWidth,sourceHeight,clip.Framing??VideoFraming.Default,Mirror);
    }

    private PortraitFrame BaseFrame(LayerClip clip,int width,int height,int sourceWidth,int sourceHeight,double zoom)
    {
        double side=Math.Min(width,height), unit=side/1080;
        if(Shape==PortraitShape.Frameless)
        {
            // Applying AI to an existing inset must not crop or reposition it.
            var box=Unframed(clip,new(width,height),sourceWidth,sourceHeight);
            var r=(clip.Framing??VideoFraming.Default).Bounds;
            double s=ScaleFactor(zoom);
            return new(box.X+box.Width*(1-s)*clip.Left/100,box.Y+box.Height*(1-s)*clip.Top/100,
                box.Width*s,box.Height*s,0,0,14*unit,0,0,Mirror?1-r.Left:r.Left,r.Top,
                (1-r.Left-r.Right)*(Mirror?-1:1),1-r.Top-r.Bottom,0,0);
        }
        if(clip.Rotation?.SwapsAxes==true)(sourceWidth,sourceHeight)=(sourceHeight,sourceWidth);
        double aspect=Aspect((double)sourceWidth/sourceHeight);
        double h=Math.Clamp(side*clip.Scale/100*ScaleFactor(zoom),72*unit,side*1.2);
        h=Math.Min(h,width*1.2/aspect);
        double w=h*aspect;
        double edge=side*.035+VisibleBorder*unit;
        double dx=Inset(width,w,edge),dy=Inset(height,h,edge);
        double x=dx+(width-w-2*dx)*clip.Left/100;
        double y=dy+(height-h-2*dy)*clip.Top/100;
        var crop=Fill(sourceWidth,sourceHeight,w,h,clip.Framing??VideoFraming.Default);
        return new(x,y,w,h,Math.Min(w,h)*Corner,VisibleBorder*unit,14*unit,8*unit,VisibleShadow*.01,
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
    public double Alpha {get;init;}=1;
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
