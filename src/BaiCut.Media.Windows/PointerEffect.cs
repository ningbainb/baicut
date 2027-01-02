using System.Numerics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Foundation.Collections;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using WinRT;
using IActivationFactory = WinRT.Interop.IActivationFactory;

namespace BaiCut.Media.Windows;

// Windows activates an IBasicVideoEffect on the media worker via BaiCut's own application
// manifest. A property set owns the immutable plan for exactly as long as the MediaClip.
internal static class EffectBridge
{
    private const string ClassName = "BaiCut.Effects.PointerFollow";
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Resolve(nint name, out nint result);
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    [DllImport("BaiCut.Effects.dll", ExactSpelling = true)]
    private static extern void SetFactory(nint factory);
    private static readonly Resolve Callback = Activate;
    private static readonly Lazy<bool> Initialized = new(() =>
    {
        SetFactory(Marshal.GetFunctionPointerForDelegate(Callback));
        return true;
    });

    private static int Activate(nint name, out nint result)
    {
        result = 0;
        try
        {
            string id=MarshalString.FromAbi(name);
            if (id is not (ClassName or PortraitName)) return unchecked((int)0x80040154);
            result = MarshalInterface<IActivationFactory>.FromManaged(new Factory(id==PortraitName));
            return 0;
        }
        catch (Exception e) { return Marshal.GetHRForException(e); }
    }
    private const string PortraitName="BaiCut.Effects.PortraitFrame";
    private sealed class Factory(bool portrait) : IActivationFactory
    {
        public nint ActivateInstance() => MarshalInspectable<object>.FromManaged(portrait?new PortraitCompositor():new PointerEffect());
    }
    internal static VideoCompositorDefinition Portrait(PortraitInput data)
    {
        _=Initialized.Value;
        return new(PortraitName,new PropertySet {["portrait"]=data});
    }
    public static VideoEffectDefinition Create(FollowTrack plan, long timelineStart, int exposure = 0, int contrast = 0, int saturation = 0,
        int depth = 0, int focusAngle = 0, double cropLeft = 0, double cropTop = 0, double cropRight = 0, double cropBottom = 0, LensFinish? finish = null,
        SpatialShot[]? spatial = null, long sourceStart = 0, int background = 0, ScreenRegion[]? regions = null,ClipRotation? rotation=null,int sourceWidth=0,int sourceHeight=0,LensRange[]? ranges=null)
    {
        _ = Initialized.Value;
        var properties = new PropertySet
        {
            ["camera"] = plan,
            ["timelineStart"] = timelineStart,
            ["exposure"] = exposure,
            ["contrast"] = contrast,
            ["saturation"] = saturation,
            ["depth"] = depth,
            ["focusAngle"] = focusAngle,
            ["cropLeft"] = cropLeft,
            ["cropTop"] = cropTop,
            ["cropRight"] = cropRight,
            ["optics"] = (int)(finish?.Style ?? LensMaterial.None),
            ["strength"] = finish?.Strength ?? 0, ["scanlines"] = finish?.Scanlines ?? 0,
            ["cropBottom"] = cropBottom
        };
        if(rotation is {} r)
        {
            var sample=r.SampleMatrix(Math.Max(1,sourceWidth),Math.Max(1,sourceHeight));
            properties["rotateA"]=sample.X;properties["rotateB"]=sample.Y;
            properties["rotateC"]=sample.Z;properties["rotateD"]=sample.W;
        }
        if(ranges is {Length:>0})properties["textures"]=new TextureClock(ranges,sourceStart);
        if (regions is {Length:>0}) properties["regions"]=new RegionPlan(regions,sourceStart);
        if (spatial != null) properties["spatial"] = new SpatialPlan(spatial,sourceStart,background);
        return new VideoEffectDefinition(ClassName, properties);
    }
}

internal sealed record TextureClock(LensRange[] Items,long First);

internal sealed class SpatialPlan(SpatialShot[] shots, long sourceStart, int background)
{
    private SpatialShot[] _shots = shots;
    public SpatialShot[] Shots { get => Volatile.Read(ref _shots); set => Volatile.Write(ref _shots,value); }
    public long SourceStart { get; } = sourceStart;
    public int Background { get; } = background;
}

[WinRTExposedType(typeof(EffectFrames.Pointer))]
internal sealed partial class PointerEffect : IBasicVideoEffect
{
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INativeDevice { nint GetInterface(in Guid iid); }
    private static readonly Vortice.DCommon.PixelFormat FormatBgra = new(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore);
    private ID2D1Factory1? _factory;
    private ID2D1Device? _device;
    private ID2D1DeviceContext? _dc;
    private ID2D1PathGeometry? _cursor;
    private ID2D1SolidColorBrush? _paper, _ink, _tint, _shade;
    private Vortice.Direct2D1.Effects.ColorMatrix? _colorMatrix;
    private Vortice.Direct2D1.Effects.GaussianBlur? _blur;
    private ID2D1LinearGradientBrush? _depthBrush;
    private ID2D1Layer? _depthLayer;
    private float _depthW, _depthH;
    private FollowTrack? _camera;
    private PlaybackBudget? _playbackBudget;
    private ScreenOptics? _optics;
    private LensFinish _finish;
    private TextureClock? _textureClock;
    private SpatialPlan? _spatial;
    private long _timelineStart;
    private Vector4 _rotation;
    private int _exposure, _contrast, _saturation, _depth, _focusAngle;
    private double _cropLeft, _cropTop, _cropRight, _cropBottom;
    private bool _colorGraded => _exposure != 0 || _contrast != 0 || _saturation != 0;
    public bool IsReadOnly => false;
    public bool TimeIndependent => false;
    public MediaMemoryTypes SupportedMemoryTypes => MediaMemoryTypes.Gpu;
    public IReadOnlyList<VideoEncodingProperties> SupportedEncodingProperties =>
        [VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Argb32, 0, 0)];
    public void SetProperties(IPropertySet properties)
    {
        _camera = properties["camera"] as FollowTrack ?? throw new InvalidDataException("缺少鼠标跟随数据。");
        _timelineStart = (long)properties["timelineStart"];
        _playbackBudget=properties.TryGetValue("playbackBudget",out var budget)?budget as PlaybackBudget:null;
        _rotation=properties.TryGetValue("rotateA",out var ax)?
            new((float)ax,(float)properties["rotateB"],(float)properties["rotateC"],(float)properties["rotateD"]):default;
        _textureClock=properties.TryGetValue("textures",out var textures)?textures as TextureClock:null;
        _regionPlan=properties.TryGetValue("regions",out var regions) ? regions as RegionPlan : null;
        _spatial = properties.TryGetValue("spatial", out var plan) ? plan as SpatialPlan : null;
        _finish = new((LensMaterial)(int)properties["optics"], (int)properties["strength"], (int)properties["scanlines"]);
        _exposure = properties.TryGetValue("exposure", out var ev) ? (int)ev : 0;
        _contrast = properties.TryGetValue("contrast", out var cv) ? (int)cv : 0;
        _saturation = properties.TryGetValue("saturation", out var sv) ? (int)sv : 0;
        _depth = properties.TryGetValue("depth", out var dv) ? (int)dv : 0;
        _focusAngle = properties.TryGetValue("focusAngle", out var av) ? (int)av : 0;
        _cropLeft = properties.TryGetValue("cropLeft", out var cl) ? (double)cl : 0;
        _cropTop = properties.TryGetValue("cropTop", out var ct) ? (double)ct : 0;
        _cropRight = properties.TryGetValue("cropRight", out var cr) ? (double)cr : 0;
        _cropBottom = properties.TryGetValue("cropBottom", out var cb) ? (double)cb : 0;
    }
    public void DiscardQueuedFrames() { }
    public void SetEncodingProperties(VideoEncodingProperties properties, IDirect3DDevice device)
    {
        using var dxgi = new IDXGIDevice(device.As<INativeDevice>().GetInterface(typeof(IDXGIDevice).GUID));
        InitializeDevice(dxgi);
    }

    internal void InitializeDevice(IDXGIDevice dxgi)
    {
        Release();
        try
        {
            _factory = D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.MultiThreaded);
            _device = _factory.CreateDevice(dxgi);
            _dc = _device.CreateDeviceContext(DeviceContextOptions.None);
            _paper = _dc.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
            _ink = _dc.CreateSolidColorBrush(new Color4(.068f, .085f, .121f, 1));
            _tint = _dc.CreateSolidColorBrush(new Color4(.09f, .43f, .98f, 1));
            _shade = _dc.CreateSolidColorBrush(new Color4(.02f, .034f, .08f, .32f));
            _hand = MakeHand();
            _cursor = _factory.CreatePathGeometry();
            using var sink = _cursor.Open();
            sink.BeginFigure(new Vector2(0, 0), FigureBegin.Filled);
            sink.AddLine(new Vector2(6, 30)); sink.AddLine(new Vector2(12, 22));
            sink.AddLine(new Vector2(19, 34)); sink.AddLine(new Vector2(24, 31));
            sink.AddLine(new Vector2(17, 19)); sink.AddLine(new Vector2(29, 19));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
            if (_colorGraded)
            {
                float e = MathF.Pow(2f, _exposure / 100f);
                float c = 1f + _contrast / 100f;
                float s = 1f + _saturation / 100f;
                float g = e * c;
                float t = 0.5f * (1f - c);
                float sr = (1f - s) * 0.2126f, sg = (1f - s) * 0.7152f, sb = (1f - s) * 0.0722f;
                _colorMatrix = new Vortice.Direct2D1.Effects.ColorMatrix(_dc)
                {
                    AlphaMode = Vortice.Direct2D1.ColorMatrixAlphaMode.Straight,
                    Matrix = new Matrix5x4(
                        (sr + s) * g, sr * g, sr * g, 0f,
                        sg * g, (sg + s) * g, sg * g, 0f,
                        sb * g, sb * g, (sb + s) * g, 0f,
                        0f, 0f, 0f, 1f,
                        t, t, t, 0f)
                };
            }
            if (_depth > 0)
            {
                _blur = new Vortice.Direct2D1.Effects.GaussianBlur(_dc)
                {
                    BorderMode = BorderMode.Hard,
                    Optimization = GaussianBlurOptimization.Speed
                };
                _depthLayer = _dc.CreateLayer(null);
            }
        }
        catch { Release(); throw; }
    }
    partial void ProbeEntered();
    partial void ProbePresented(long tick,Vortice.Direct3D11.ID3D11Texture2D surface);
    internal void ProcessSurface(nint context)
    {
        ProbeEntered();
        using var source=EffectFrames.Video(context,0,true,out var time);
        using var output=EffectFrames.Video(context,1,false,out _);
        RunFrame(source,output,time??TimeSpan.Zero);
    }

    public void ProcessFrame(ProcessVideoFrameContext context)
    {
        ProbeEntered();
        var frame = context.InputFrame;
        using var source = CaptureInterop.GetTexture(frame.Direct3DSurface);
        using var output = CaptureInterop.GetTexture(context.OutputFrame.Direct3DSurface);
        RunFrame(source,output,frame.RelativeTime??TimeSpan.Zero);
    }

    internal void DrawPlayback(Vortice.Direct3D11.ID3D11Texture2D source,Vortice.Direct3D11.ID3D11Texture2D output,TimeSpan time)
    {
        ProbeEntered();
        RunFrame(source,output,time);
    }

    private void RunFrame(Vortice.Direct3D11.ID3D11Texture2D source,Vortice.Direct3D11.ID3D11Texture2D output,TimeSpan time)
    {
        long t=EditSession.Ticks(time);
        Render(source,output,t);
        _playbackBudget?.Delivered(t);
        ProbePresented(t,output);
    }

    internal void Render(Vortice.Direct3D11.ID3D11Texture2D source,Vortice.Direct3D11.ID3D11Texture2D output,long t)
    {
        var view = _camera ?? throw new InvalidOperationException("缺少镜头轨迹。");
        var dc = _dc ?? throw new InvalidOperationException("未初始化 GPU。");
        var stack = _spatial?.Shots;
        var pose = view.At(t - _timelineStart,stack);
        long local = t - _timelineStart;
        long sourceTick = local + (_spatial?.SourceStart ?? 0);
        var focus = pose.Visible ? new Vector2((float)pose.CursorX, (float)pose.CursorY) : new Vector2(.5f);
        var spatial = stack==null ? null : SpatialShot.Sample(stack,sourceTick,
            (float)output.Description.Width/output.Description.Height,focus,view);
        var finish=_textureClock is {} ranges?LensRange.At(ranges.Items,ranges.First+local,_finish):_finish;
        bool stylize = _rotation!=default || spatial != null || finish is { Style: not LensMaterial.None, Strength: > 0 };
        if(stylize)
        {
            _optics??=new ScreenOptics(output);
            if(!pose.Visible&&pose.Ring<0&&pose.Scale==1&&pose.Left==0&&pose.Top==0&&_regionPlan==null&&
                !_colorGraded&&_depth==0&&_cropLeft==0&&_cropTop==0&&_cropRight==0&&_cropBottom==0&&
                source.NativePointer!=output.NativePointer)
            {
                var src=source.Description;var dst=output.Description;
                if(src.Width==dst.Width&&src.Height==dst.Height&&src.Format==Format.B8G8R8A8_UNorm&&
                    src.ArraySize==1&&src.MipLevels==1&&src.SampleDescription.Count==1&&
                    (src.BindFlags&Vortice.Direct3D11.BindFlags.ShaderResource)!=0)
                {
                    var lens=spatial==null?default:CameraProjection.At(stack!,spatial.Value,_spatial!.Background,
                        sourceTick,local,view,focus,dst.Width,dst.Height);
                    _optics.Apply(output,finish,t,1,focus,Vector2.Zero,lens,_rotation,source);
                    return;
                }
            }
        }
        using var input = source.QueryInterface<IDXGISurface>();
        using var target = stylize ? null : output.QueryInterface<IDXGISurface>();
        using var original = dc.CreateBitmapFromDxgiSurface(input, new BitmapProperties1(FormatBgra));
        var picture = _regionPlan==null ? original :
            ApplyRegions(dc,original,_regionPlan,local+_regionPlan.SourceStart);
        using var surface = dc.CreateBitmapFromDxgiSurface(target ?? _optics!.Surface, new BitmapProperties1(FormatBgra, 96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw));
        var w = surface.Size.Width; var h = surface.Size.Height;
        var sw = picture.Size.Width; var sh = picture.Size.Height;
        double cW = Math.Max(0.1, 1.0 - _cropLeft - _cropRight);
        double cH = Math.Max(0.1, 1.0 - _cropTop - _cropBottom);
        double srcL = _cropLeft + pose.Left * cW;
        double srcT = _cropTop + pose.Top * cH;
        double spanX = cW / pose.Scale;
        double spanY = cH / pose.Scale;
        var crop = new RawRectF((float)(srcL * sw), (float)(srcT * sh),
            (float)((srcL + spanX) * sw), (float)((srcT + spanY) * sh));
        dc.Target = surface;
        try
        {
            dc.BeginDraw();
            dc.Transform = Matrix3x2.Identity;
            ID2D1Image? gradedImg = null;
            try
            {
                if (_colorMatrix != null)
                {
                    float cropW = Math.Max(1f, crop.Right - crop.Left);
                    float cropH = Math.Max(1f, crop.Bottom - crop.Top);
                    _colorMatrix.SetInput(0, picture, true);
                    dc.Transform = Matrix3x2.CreateScale(w / cropW, h / cropH);
                    gradedImg = _colorMatrix.Output;
                    dc.DrawImage(gradedImg, Vector2.Zero, crop, InterpolationMode.Linear, CompositeMode.SourceCopy);
                    dc.Transform = Matrix3x2.Identity;
                }
                else dc.DrawBitmap(picture, new RawRectF(0, 0, w, h), 1, InterpolationMode.Linear, crop, null);

                if (_blur != null && _depthLayer != null)
                {
                    EnsureDepthBrush(dc, w, h);
                    float cropW = Math.Max(1f, crop.Right - crop.Left);
                    float cropH = Math.Max(1f, crop.Bottom - crop.Top);
                    _blur.StandardDeviation = (_depth / 100f) * MathF.Max(2f, MathF.Min(w, h) * 0.014f);
                    _blur.SetInput(0, gradedImg ?? picture, true);
                    using var blurred = _blur.Output;
                    var lp = new LayerParameters1
                    {
                        ContentBounds = new RawRectF(0, 0, w, h),
                        Opacity = 1f,
                        OpacityBrush = _depthBrush,
                        MaskAntialiasMode = AntialiasMode.PerPrimitive,
                        MaskTransform = Matrix3x2.Identity,
                        LayerOptions = LayerOptions1.None
                    };
                    dc.PushLayer(lp, _depthLayer);
                    dc.Transform = Matrix3x2.CreateScale(w / cropW, h / cropH);
                    dc.DrawImage(blurred, Vector2.Zero, crop, InterpolationMode.Linear, CompositeMode.SourceOver);
                    dc.Transform = Matrix3x2.Identity;
                    dc.PopLayer();
                }
            }
            finally { gradedImg?.Dispose(); }
            float unit = Math.Max(.2f, Math.Min(w, h) / 1080f * (44f / 34) * view.Style.Size / 100f);
            if (pose.Ring >= 0) DrawFeedback(dc, view.Style, pose, w, h, unit);
            if (pose.Visible) DrawPointer(dc, view.Style, pose, w * (float)pose.CursorX, h * (float)pose.CursorY, unit * (float)pose.Press);
            dc.EndDraw().CheckError();
        }
        finally { dc.Target = null; }
        if (stylize)
        {
            var origin = new Vector2((float)(-pose.Left * pose.Scale), (float)(-pose.Top * pose.Scale));
            var projection = spatial == null ? default : CameraProjection.At(stack!,spatial.Value, _spatial!.Background,
                sourceTick, local, view, focus, w, h);
            _optics!.Apply(output, finish, t, (float)pose.Scale, focus, origin, projection,_rotation);
        }
    }

    private void EnsureDepthBrush(ID2D1DeviceContext dc, float w, float h)
    {
        if (_depthBrush != null && MathF.Abs(_depthW - w) < 0.5f && MathF.Abs(_depthH - h) < 0.5f) return;
        _depthBrush?.Dispose();
        _depthW = w; _depthH = h;
        float rad = (_focusAngle + 90f) * MathF.PI / 180f;
        float dx = MathF.Cos(rad), dy = MathF.Sin(rad);
        float halfSpan = 0.5f * (MathF.Abs(dx) * w + MathF.Abs(dy) * h);
        var center = new Vector2(w * 0.5f, h * 0.5f);
        GradientStop[] stops =
        [
            new(0.00f, new Color4(0, 0, 0, 1.0f)),
            new(0.26f, new Color4(0, 0, 0, 0.0f)),
            new(0.50f, new Color4(0, 0, 0, 0.0f)),
            new(0.74f, new Color4(0, 0, 0, 0.0f)),
            new(1.00f, new Color4(0, 0, 0, 1.0f))
        ];
        using var collection = dc.CreateGradientStopCollection(stops);
        _depthBrush = dc.CreateLinearGradientBrush(
            new LinearGradientBrushProperties(center - new Vector2(dx, dy) * halfSpan, center + new Vector2(dx, dy) * halfSpan),
            collection);
    }

    public void Close(MediaEffectClosedReason reason) => Release();
    internal void Release()
    {
        ReleaseRegions();
        _optics?.Dispose(); _optics = null;
        _depthBrush?.Dispose(); _depthBrush = null; _depthW = _depthH = 0;
        _depthLayer?.Dispose(); _depthLayer = null;
        _blur?.Dispose(); _blur = null;
        _hand?.Dispose(); _hand = null;
        _colorMatrix?.Dispose(); _colorMatrix = null;
        _effect?.Dispose(); _effect = null;
        _cursor?.Dispose(); _cursor = null;
        _shade?.Dispose(); _shade = null;
        _tint?.Dispose(); _tint = null;
        _ink?.Dispose(); _ink = null;
        _paper?.Dispose(); _paper = null;
        _dc?.Dispose(); _dc = null;
        _device?.Dispose(); _device = null;
        _factory?.Dispose(); _factory = null;
    }
}
