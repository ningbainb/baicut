using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Collections;

namespace BaiCut.Media.Windows;

public sealed record PreviewRun(VideoAsset Source,long From,long SourceStart,long EffectTime,IPropertySet? Controls,FrameRect? Frame=null);

// A single on-demand decoder is used only while scrubbing. It does not open
// an audio renderer. Color conversion, zoom, pointer and optics stay on the GPU.
public sealed partial class PausedVideo : IDisposable
{
    private readonly ID3D11Device _gpu;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGISwapChain1 _chain;
    private readonly ID3D11Texture2D _back;
    private readonly OriginalFrames? _original;
    private byte[]? _unpacked,_scratch;
    private readonly CaptureSize _size;
    private ID3D11Texture2D _picture=null!;
    private long _decodedTime=-1;
    private bool _decodedFromIndex;
    private CaptureSize _mainSize;
    private ID3D11Texture2D? _planes;
    private Nv12Converter? _color;
    private PointerEffect? _effect;
    private IPropertySet? _controls;
    private LocalFrames? _reader;
    private VideoAsset? _source;
    private bool _noDxva;
    public bool Indexed {get; private set;}
    public bool HardwareFrames=>_reader?.Direct==true;
    public nint SwapChain => _chain.NativePointer;
    public void Resize(double width,double height)
    {
        if(width<=0 || height<=0) return;
        using var sized=_chain.QueryInterface<IDXGISwapChain2>();
        sized.MatrixTransform=System.Numerics.Matrix3x2.CreateScale((float)(width/_size.Width),(float)(height/_size.Height));
    }
    public static bool Supports(VideoAsset source) => LocalFrames.CanRead(source);

    public PausedVideo(CaptureSize size,OriginalFrames? original=null)
    {
        _original=original;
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
            _source=source;
            _noDxva=false;
            _decodedTime=-1;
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

    public bool TryRender(PreviewRun run,long tick,PreviewScene? scene,Func<bool> cancelled,bool prepare=false)
    {
        if(scene==null)return RenderMain(run,tick,null,cancelled,prepare);
        try
        {
            StartLayers(scene,run,tick,cancelled);
            return RenderMain(run,tick,scene,cancelled,prepare);
        }
        finally
        {
            // Even an obsolete main frame must return every borrowed sample.
            if(_tasks!=0)JoinLayers();
        }
    }

    private bool RenderMain(PreviewRun run,long tick,PreviewScene? scene,Func<bool> cancelled,bool prepare)
    {
        long delta=tick-run.From,sourceTime=run.SourceStart+delta,timestamp=run.EffectTime+delta;
        var source=run.Source;
        var controls=run.Controls;
        UseSource(source,controls);
        var main=run.Frame is { } area ? new CaptureSize(area.Width,area.Height) : _size;
        if(main!=_mainSize)
        {
            _planes?.Dispose();_planes=null;_color?.Dispose();_color=null;
            _processed?.Dispose();_processed=null; _picture?.Dispose();
            _decodedTime=-1;
            _picture=Texture((uint)main.Width,(uint)main.Height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
            _mainSize=main;
        }
        if (cancelled()) return false;
        long target=EditSession.Time(sourceTime).Ticks;
        void Upload(nint data,int pitch,int rows,bool hd,bool full)
        {
            if(_planes==null || _planes.Description.Height!=rows)
            {
                _planes?.Dispose(); _color?.Dispose();
                _planes=Texture((uint)source.Width,(uint)rows,Format.NV12,BindFlags.Decoder);
                var colorspace = Space(hd,full);
                _color=new Nv12Converter(_gpu,_context,(uint)source.Width,(uint)rows,(uint)Math.Clamp(source.Fps,1,120),
                    _mainSize,new FrameRect(0,0,source.Width,source.Height),colorspace);
            }
            _context.UpdateSubresource(_planes,0,null,data,(uint)pitch,0);
            _color!.Convert(_planes,_picture);
        }
        void Surface(ID3D11Texture2D texture,uint slice)
        {
            if(_planes!=null)
            {
                _planes.Dispose();_planes=null;
                _color?.Dispose();_color=null;
            }
            var desc=texture.Description;
            _color??=new Nv12Converter(_gpu,_context,desc.Width,desc.Height,(uint)Math.Clamp(source.Fps,1,120),
                _mainSize,new FrameRect(0,0,source.Width,source.Height),Space(_reader!));
            _color.Convert(texture,_picture,sourceSlice:slice);
        }
        bool Fetch()
        {
            if(_reader==null && !_noDxva && (long)source.Width*source.Height>2560*1440)
            {
                try {_reader=new LocalFrames(source,_gpu);}
                catch(Exception){_noDxva=true;}
            }
            _reader??=new LocalFrames(source);
            // During hidden preparation the native player still shows the
            // paused image. Prime the MFT with one sample, not the previous
            // long GOP, so a real seek does not wait behind discarded work.
            return _reader.Read(target,cancelled,(data,pitch,rows)=>Upload(data,pitch,rows,_reader.Hd,_reader.FullRange),
                Surface,sequential:prepare);
        }
        bool ok=target==_decodedTime;
        Indexed=ok && _decodedFromIndex;
        if(!ok)
        {
            _decodedTime=-1;
            ok=Indexed=_original?.TryRead(source,target,cancelled,ref _unpacked,ref _scratch,Upload)==true;
        }
        // Keep the decoder warm across adjacent hits/misses. Its frame pool is
        // retired once after a burst, never synchronously on a cache hit.
        if(!ok && !cancelled())
        {
            if(_original!=null && !_original.IsShort(source))_original.PrioritizeSeek();
            try {ok=Fetch();}
            catch(Exception) when(_reader?.Direct==true)
            {
                _noDxva=true;_reader.Dispose();_reader=null;
                _color?.Dispose();_color=null; _planes?.Dispose();_planes=null;
                if(cancelled())return false;
                ok=Fetch();
            }
        }
        if(!ok || cancelled())return false;
        // A warm-up sample is never presented or reused as an exact frame.
        // Still prime the converters on each angle before the first click.
        _decodedTime=prepare && !Indexed ? -1 : target;
        _decodedFromIndex=Indexed;
        if(scene!=null)
        {
            bool direct=run.Frame==null || run.Frame==new FrameRect(0,0,_size.Width,_size.Height);
            if(direct)
            {
                if(_effect!=null)_effect.Render(_picture,_back,timestamp);
                else _context.CopyResource(_back,_picture);
            }
            else if(_effect!=null)
            {
                _processed??=Texture((uint)_mainSize.Width,(uint)_mainSize.Height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
                _effect.Render(_picture,_processed,timestamp);
            }
            if(!Composite(scene,run,tick,direct?null:_effect==null?_picture:_processed,cancelled))return false;
        }
        else if (_effect!=null) _effect.Render(_picture,_back,timestamp);
        else _context.CopyResource(_back,_picture);
        if(cancelled())return false;
        if(prepare && !Indexed)return true;
        _chain.Present(1,PresentFlags.None).CheckError();
        return true;
    }

    public void ReleaseReaders()
    {
        _reader?.Dispose(); _reader=null;
        // The flip-chain front buffer alone owns the displayed frame.
        // Drop decode surfaces and intermediate passes, including textures
        // retained by the D3D context, without detaching the visible panel.
        for(int i=0;i<_overlays.Length;i++){_overlays[i]?.Dispose();_overlays[i]=null;}
        _effect?.Release();_effect=null;_controls=null;
        _planes?.Dispose();_planes=null;_color?.Dispose();_color=null;
        _picture?.Dispose();_picture=null!;_processed?.Dispose();_processed=null;
        _mainSize=default;_decodedTime=-1;
        _unpacked=null;_scratch=null;
        _context.ClearState();_context.Flush();
        using var device=_gpu.QueryInterfaceOrNull<IDXGIDevice3>();
        device?.Trim();
    }

    public void Dispose()
    {
        ReleaseComposite();
        _reader?.Dispose(); _effect?.Release(); _color?.Dispose(); _planes?.Dispose();
        _back?.Dispose(); _chain?.Dispose();
        _picture?.Dispose(); _context?.Dispose(); _gpu?.Dispose();
    }
}
