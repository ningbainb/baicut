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
            if (MarshalString.FromAbi(name) != ClassName) return unchecked((int)0x80040154);
            result = MarshalInterface<IActivationFactory>.FromManaged(new Factory());
            return 0;
        }
        catch (Exception e) { return Marshal.GetHRForException(e); }
    }
    private sealed class Factory : IActivationFactory
    {
        public nint ActivateInstance() => MarshalInspectable<object>.FromManaged(new PointerEffect());
    }
    public static VideoEffectDefinition Create(FollowTrack plan, long timelineStart)
    {
        _ = Initialized.Value;
        var properties = new PropertySet { ["camera"] = plan, ["timelineStart"] = timelineStart };
        return new VideoEffectDefinition(ClassName, properties);
    }
}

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
    private FollowTrack? _camera;
    private long _timelineStart;
    public bool IsReadOnly => false;
    public bool TimeIndependent => false;
    public MediaMemoryTypes SupportedMemoryTypes => MediaMemoryTypes.Gpu;
    public IReadOnlyList<VideoEncodingProperties> SupportedEncodingProperties =>
        [VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Argb32, 0, 0)];
    public void SetProperties(IPropertySet properties)
    {
        _camera = properties["camera"] as FollowTrack ?? throw new InvalidDataException("缺少鼠标跟随数据。");
        _timelineStart = (long)properties["timelineStart"];
    }
    public void DiscardQueuedFrames() { }
    public void SetEncodingProperties(VideoEncodingProperties properties, IDirect3DDevice device)
    {
        Release();
        try
        {
            using var dxgi = new IDXGIDevice(device.As<INativeDevice>().GetInterface(typeof(IDXGIDevice).GUID));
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
        }
        catch { Release(); throw; }
    }
    public void ProcessFrame(ProcessVideoFrameContext context)
    {
        var view = _camera ?? throw new InvalidOperationException("缺少镜头轨迹。");
        var dc = _dc ?? throw new InvalidOperationException("未初始化 GPU。");
        var frame = context.InputFrame;
        long t = EditSession.Ticks(frame.RelativeTime ?? TimeSpan.Zero);
        // Both MediaClip and MediaOverlay report absolute composition time here.
        // Subtract the output start once. Source trim was applied when building the plan.
        var pose = view.At(t - _timelineStart);
        using var source = CaptureInterop.GetTexture(frame.Direct3DSurface);
        using var output = CaptureInterop.GetTexture(context.OutputFrame.Direct3DSurface);
        using var input = source.QueryInterface<IDXGISurface>();
        using var target = output.QueryInterface<IDXGISurface>();
        using var picture = dc.CreateBitmapFromDxgiSurface(input, new BitmapProperties1(FormatBgra));
        using var surface = dc.CreateBitmapFromDxgiSurface(target, new BitmapProperties1(FormatBgra, 96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw));
        var w = surface.Size.Width; var h = surface.Size.Height;
        var sw = picture.Size.Width; var sh = picture.Size.Height;
        var crop = new RawRectF((float)(pose.Left * sw), (float)(pose.Top * sh),
            (float)((pose.Left + 1 / pose.Scale) * sw), (float)((pose.Top + 1 / pose.Scale) * sh));
        dc.Target = surface;
        try
        {
            dc.BeginDraw();
            dc.Transform = Matrix3x2.Identity;
            dc.DrawBitmap(picture, new RawRectF(0, 0, w, h), 1, InterpolationMode.Linear, crop, null);
            float unit = Math.Max(.2f, Math.Min(w, h) / 1080f * (44f / 34) * view.Style.Size / 100f);
            if (pose.Ring >= 0) DrawFeedback(dc, view.Style, pose, w, h, unit);
            if (pose.Visible) DrawPointer(dc, view.Style, pose, w * (float)pose.CursorX, h * (float)pose.CursorY, unit * (float)pose.Press);
            dc.EndDraw().CheckError();
        }
        finally { dc.Target = null; }
    }

    public void Close(MediaEffectClosedReason reason) => Release();
    private void Release()
    {
        _hand?.Dispose(); _hand = null;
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
