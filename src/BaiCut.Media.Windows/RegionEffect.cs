using System.Numerics;
using BaiCut.Core;
using Vortice;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using GaussianBlur = Vortice.Direct2D1.Effects.GaussianBlur;

namespace BaiCut.Media.Windows;

// Each effect is bound to a source rectangle, before zoom, crop or tilt.
// Preview edits publish immutable arrays. Each frame reads just one revision.
internal sealed class RegionPlan(ScreenRegion[] items,long sourceStart)
{
    public volatile ScreenRegion[] Items=items;
    public readonly long SourceStart=sourceStart;
}

internal sealed partial class PointerEffect
{
    private RegionPlan? _regionPlan;
    private ID2D1Bitmap1? _regionImage;
    private ID2D1SolidColorBrush? _regionBlack;
    private ID2D1Layer? _regionLayer;
    private GaussianBlur? _soften;
    private ScreenRegion[]? _shapesFor;
    private readonly Dictionary<ScreenRegion,ID2D1Geometry> _regionShapes=[];

    private ID2D1Geometry Shape(ScreenRegion effect,RawRectF rect,int w,int h)
    {
        if(_regionShapes.TryGetValue(effect,out var cached))return cached;
        float r=(float)(Math.Min(rect.Right-rect.Left,rect.Bottom-rect.Top)*effect.Radius);
        var factory=_factory!;
        var box=factory.CreateRoundedRectangleGeometry(new RoundedRectangle(rect,r,r));
        if(effect.Kind!=RegionKind.Spotlight) return _regionShapes[effect]=box;
        using(box)
        using(var outer=factory.CreateRectangleGeometry(new RawRectF(0,0,w,h)))
            return _regionShapes[effect]=factory.CreateGeometryGroup(FillMode.Alternate,[outer,box]);
    }

    private ID2D1Bitmap1 ApplyRegions(ID2D1DeviceContext dc,ID2D1Bitmap1 source,RegionPlan plan,long time)
    {
        var items=plan.Items;
        if(!ReferenceEquals(_shapesFor,items))
        {
            foreach(var shape in _regionShapes.Values)shape.Dispose();
            _regionShapes.Clear(); _shapesFor=items;
        }
        bool any=false;
        foreach(var region in items)if(region.Envelope(time)>0){any=true;break;}
        if(!any)return source;
        int w=(int)source.Size.Width,h=(int)source.Size.Height;
        if(_regionImage!=null && (_regionImage.Size.Width!=w || _regionImage.Size.Height!=h)) ReleaseRegions();
        _regionImage ??= dc.CreateBitmap(new SizeI(w,h),new BitmapProperties1(FormatBgra,96,96,BitmapOptions.Target));
        _regionBlack ??= dc.CreateSolidColorBrush(new Color4(0,0,0,1));
        dc.Target=_regionImage;
        try
        {
            dc.BeginDraw();
            dc.Transform=Matrix3x2.Identity;
            dc.DrawBitmap(source,new RawRectF(0,0,w,h),1,InterpolationMode.NearestNeighbor,new RawRectF(0,0,w,h),null);
            for(int pass=0;pass<3;pass++)
            {
                var kind=pass==0 ? RegionKind.Blur:pass==1 ? RegionKind.Spotlight:RegionKind.Cover;
                foreach(var effect in items)
                {
                    if(effect.Kind!=kind) continue;
                    float opacity=effect.Envelope(time);
                    if(opacity<=0)continue;
                    var rect=new RawRectF((float)Math.Floor(effect.X*w),(float)Math.Floor(effect.Y*h),
                        (float)Math.Min(w,Math.Ceiling((effect.X+effect.Width)*w)),
                        (float)Math.Min(h,Math.Ceiling((effect.Y+effect.Height)*h)));
                    var geometry=Shape(effect,rect,w,h);
                    if(kind!=RegionKind.Blur)
                    {
                        _regionBlack.Opacity=kind==RegionKind.Cover ? 1 : (float)effect.Dim*opacity;
                        dc.FillGeometry(geometry,_regionBlack);
                        continue;
                    }
                    // Limit the output rectangle so Direct2D requests only the
                    // affected area plus the halo needed by the Gaussian.
                    _soften ??= new GaussianBlur(dc) { BorderMode=BorderMode.Hard,Optimization=GaussianBlurOptimization.Speed };
                    _regionLayer ??= dc.CreateLayer(null);
                    _soften.StandardDeviation=(float)(4+44*effect.Intensity)*opacity;
                    _soften.SetInput(0,source,true);
                    using var softened=_soften.Output;
                    var layer=new LayerParameters1
                    {
                        ContentBounds=rect,GeometricMask=geometry,MaskAntialiasMode=AntialiasMode.PerPrimitive,
                        MaskTransform=Matrix3x2.Identity,Opacity=1,LayerOptions=LayerOptions1.None
                    };
                    dc.PushLayer(layer,_regionLayer);
                    dc.DrawImage(softened,new Vector2(rect.Left,rect.Top),rect,InterpolationMode.Linear,CompositeMode.SourceOver);
                    dc.PopLayer();
                }
            }
            dc.EndDraw().CheckError();
        }
        finally { dc.Target=null; }
        return _regionImage;
    }

    private void ReleaseRegions()
    {
        foreach(var g in _regionShapes.Values)g.Dispose();
        _regionShapes.Clear();
        _shapesFor=null;
        _regionBlack?.Dispose(); _regionBlack=null;
        _soften?.Dispose(); _soften=null;
        _regionLayer?.Dispose(); _regionLayer=null;
        _regionImage?.Dispose(); _regionImage=null;
    }
}
