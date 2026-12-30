using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Collections;

namespace BaiCut.Media.Windows;

public sealed record PreviewRun(VideoAsset Source,long From,long SourceStart,long EffectTime,IPropertySet? Controls);

// A single on-demand decoder is used only while scrubbing. It does not open
// an audio renderer. Color conversion, zoom, pointer and optics stay on the GPU.
public sealed class PausedVideo : IDisposable
{
    private readonly ID3D11Device _gpu;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGISwapChain1 _chain;
    private readonly ID3D11Texture2D _back;
    private readonly CaptureSize _size;
    private readonly ID3D11Texture2D _picture;
    private ID3D11Texture2D? _planes;
    private Nv12Converter? _color;
    private PointerEffect? _effect;
    private IPropertySet? _controls;
    private LocalFrames? _reader;
    private VideoAsset? _source;
    public nint SwapChain => _chain.NativePointer;
    public void Resize(double width,double height)
    {
        if(width<=0 || height<=0) return;
        using var sized=_chain.QueryInterface<IDXGISwapChain2>();
        sized.MatrixTransform=System.Numerics.Matrix3x2.CreateScale((float)(width/_size.Width),(float)(height/_size.Height));
    }
    public static bool Supports(VideoAsset source) => LocalFrames.CanRead(source);

    public PausedVideo(CaptureSize size)
    {
        _size=size;
        try
        {
            _gpu=D3D11.D3D11CreateDevice(DriverType.Hardware,DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
                [FeatureLevel.Level_11_0]);
            _context=_gpu.ImmediateContext;
            using var guard=_context.QueryInterface<ID3D11Multithread>();
            guard.SetMultithreadProtected(true);
            using var dxgi=_gpu.QueryInterface<IDXGIDevice1>();
            dxgi.MaximumFrameLatency=1;
            using var adapter=dxgi.GetAdapter();
            using var factory=adapter.GetParent<IDXGIFactory2>();
            _chain=factory.CreateSwapChainForComposition(_gpu,new SwapChainDescription1
            {
                Width=(uint)size.Width,Height=(uint)size.Height,Format=Format.B8G8R8A8_UNorm,
                SampleDescription=new SampleDescription(1,0),BufferUsage=Usage.RenderTargetOutput,
                BufferCount=2,Scaling=Scaling.Stretch,SwapEffect=SwapEffect.FlipSequential,AlphaMode=AlphaMode.Ignore
            },null);
            _back=_chain.GetBuffer<ID3D11Texture2D>(0);
            _picture=Texture((uint)size.Width,(uint)size.Height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
        }
        catch {Dispose(); throw;}
    }

    private ID3D11Texture2D Texture(uint w,uint h,Format format,BindFlags flags) => _gpu.CreateTexture2D(new Texture2DDescription
    {
        Width=w,Height=h,Format=format,BindFlags=flags,MipLevels=1,ArraySize=1,SampleDescription=new SampleDescription(1,0)
    });

    private void UseSource(VideoAsset source,IPropertySet? controls)
    {
        if (_source!=source)
        {
            _reader?.Dispose(); _reader=null; _source=null;
            _color?.Dispose(); _color=null;
            _planes?.Dispose(); _planes=null;
            _reader=new LocalFrames(source);
            _source=source;
        }
        if(!ReferenceEquals(controls,_controls))
        {
            _effect?.Release(); _effect=null;
            if (controls!=null)
            {
                _effect=new PointerEffect();
                _effect.SetProperties(controls);
                using var dxgi=_gpu.QueryInterface<IDXGIDevice>();
                _effect.InitializeDevice(dxgi);
            }
            _controls=controls;
        }
    }

    public bool TryRender(VideoAsset source,IPropertySet? controls,long sourceTime,long timestamp,Func<bool> cancelled)
    {
        UseSource(source,controls);
        if (cancelled()) return false;
        bool ok=_reader!.Read(EditSession.Time(sourceTime).Ticks,cancelled,(data,pitch,rows)=>
        {
            if(_planes==null || _planes.Description.Height!=rows)
            {
                _planes?.Dispose(); _color?.Dispose();
                _planes=Texture((uint)source.Width,(uint)rows,Format.NV12,BindFlags.Decoder);
                var colorspace = _reader.Hd
                    ? (_reader.FullRange ? ColorSpaceType.YcbcrFullG22LeftP709 : ColorSpaceType.YcbcrStudioG22LeftP709)
                    : (_reader.FullRange ? ColorSpaceType.YcbcrFullG22LeftP601 : ColorSpaceType.YcbcrStudioG22LeftP601);
                _color=new Nv12Converter(_gpu,_context,(uint)source.Width,(uint)rows,(uint)Math.Clamp(source.Fps,1,120),
                    _size,new FrameRect(0,0,source.Width,source.Height),colorspace);
            }
            _context.UpdateSubresource(_planes,0,null,data,(uint)pitch,0);
        });
        if(!ok || cancelled())return false;
        _color!.Convert(_planes!,_picture);
        if (_effect!=null) _effect.Render(_picture,_back,timestamp);
        else _context.CopyResource(_back,_picture);
        if(cancelled())return false;
        _chain.Present(0,PresentFlags.None).CheckError();
        return true;
    }

    public void Dispose()
    {
        _reader?.Dispose(); _effect?.Release(); _color?.Dispose(); _planes?.Dispose();
        _picture?.Dispose(); _back?.Dispose(); _chain?.Dispose(); _context?.Dispose(); _gpu?.Dispose();
    }
}
