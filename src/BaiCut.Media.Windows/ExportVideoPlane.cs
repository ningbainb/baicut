using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;

namespace BaiCut.Media.Windows;

// A forward reader per visible angle. Keep the last *converted* surface, not
// the borrowed decoder sample. A 30 fps camera in a 60 fps export decodes once.
internal sealed class ExportVideoPlane : IDisposable
{
    private readonly ID3D11Device _gpu;
    private readonly ID3D11DeviceContext _context;
    private readonly CaptureSize _size;
    private LocalFrames? _reader;
    private ID3D11Texture2D? _upload;
    private Nv12Converter? _color;
    private bool _valid;
    private long _start, _end;
    private uint _width, _height;
    private bool _hd,_full;
    private InsetFrames? _store;
    public VideoAsset Asset { get; }
    private ID3D11Texture2D? _image;
    private ID3D11ShaderResourceView? _picture;
    private IMFSample? _native;
    private long? _following;
    public bool Copied {get;private set;}
    public ID3D11Texture2D Image=>_image??=Surface(_gpu,_size);
    public ID3D11ShaderResourceView Picture=>_picture??=_gpu.CreateShaderResourceView(Image);
    public bool Holds(long tick)
    {
        long target=EditSession.Time(tick).Ticks+60;
        return _valid && _start<=target && target<_end;
    }

    internal static ID3D11Texture2D Surface(ID3D11Device gpu, CaptureSize size,
        Format format = Format.B8G8R8A8_UNorm, BindFlags flags = BindFlags.RenderTarget | BindFlags.ShaderResource) =>
        gpu.CreateTexture2D(new Texture2DDescription
        {
            Width=(uint)size.Width, Height=(uint)size.Height, Format=format, BindFlags=flags,
            MipLevels=1, ArraySize=1, SampleDescription=new SampleDescription(1,0)
        });

    internal ExportVideoPlane(ID3D11Device gpu, ID3D11DeviceContext context,VideoAsset asset,CaptureSize size)
    {
        _gpu=gpu;
        _context=context;
        Asset=asset;
        _size=size;
    }

    public bool CanOverlay(long? next,bool shared) =>
        _valid && ExportGrid.CanOverlaySource(_end,next,Asset.Duration,shared,_start);

    private void Convert(ID3D11Texture2D plane, uint slice)
    {
        var desc=plane.Description;
        if (_native!=null && _reader!=null &&
            ExportGrid.NativePixels(_size,Asset.Width,Asset.Height,_reader.Hd,_reader.FullRange) &&
            desc.Width==Asset.Width && desc.Height==Asset.Height &&
            ExportGrid.CanOverlaySource(_reader.End,_following,Asset.Duration,false,_reader.Stamp) &&
            Nv12Converter.CopyPlanes(_context,plane,slice,_native))
        {
            Copied=true;
            return;
        }
        _store?.Store(plane,slice,_reader!);
        ToRgb(plane,slice,_reader!.Hd,_reader.FullRange);
    }

    public bool TryHistory(long tick,InsetFrames history)
    {
        if(Holds(tick))return false;
        if(history.Find(tick) is not {} frame)return false;
        ToRgb(frame.Texture,0,frame.Hd,frame.Full);
        _start=frame.Start;_end=frame.End;_valid=true;Copied=false;
        return true;
    }

    private void ToRgb(ID3D11Texture2D plane,uint slice,bool hd,bool full)
    {
        var desc=plane.Description;
        if (_color == null || desc.Width != _width || desc.Height != _height || hd!=_hd || full!=_full)
        {
            _color?.Dispose();
            _width=desc.Width;
            _height=desc.Height;
            _hd=hd;_full=full;
            _color=new Nv12Converter(_gpu,_context,_width,_height,(uint)Math.Clamp(Asset.Fps,1,120),
                _size,new FrameRect(0,0,Asset.Width,Asset.Height),PausedVideo.Space(hd,full));
        }
        _color.Convert(plane,Image,sourceSlice:slice);
    }

    private void Upload(nint address,int pitch,int rows)
    {
        if (_upload == null || _upload.Description.Height != rows)
        {
            _upload?.Dispose();
            _upload=Surface(_gpu,new(Asset.Width,rows),Format.NV12,BindFlags.Decoder);
        }
        _context.UpdateSubresource(_upload,0,null,address,(uint)pitch,0);
        Convert(_upload,0);
    }

    public void Read(long tick, CancellationToken token, IMFSample? native=null,long? following=null, InsetFrames? store=null)
    {
        Copied=false;
        _native=native;
        _store=store;
        _following=following;
        try { Decode(tick,token); }
        finally {_native=null;_store=null;}
    }

    private void Decode(long tick,CancellationToken token)
    {
        long requested = EditSession.Time(tick).Ticks;
        if (_valid && _start <= requested + 60 && requested + 60 < _end) return;
        bool Fetch()
        {
            if (!_reader!.Read(requested, () => token.IsCancellationRequested, Upload, Convert)) return false;
            _start = _reader.Stamp;
            _end = _reader.End;
            _valid = !Copied;
            return true;
        }

        try
        {
            _reader ??= new LocalFrames(Asset,_gpu,export:true);
            if (Fetch()) return;
        }
        catch (Exception error) when (!token.IsCancellationRequested && _reader?.Direct != false &&
            error is not (OutOfMemoryException or OperationCanceledException or IOException))
        {
            // Some decoders accept a DXGI manager but return system memory.
            // Only this angle needs an upload, composition stays on the GPU.
            _reader?.Dispose();
            _reader=null;
            _color?.Dispose();
            _color=null;
            _reader=new LocalFrames(Asset, export:true);
            if (Fetch()) return;
        }
        token.ThrowIfCancellationRequested();
        // The last audio packet may extend slightly beyond the video sample.
        if (_valid && requested >= _end && requested-_end <= 450000 &&
            Asset.Duration - tick <= 4500) return;
        throw new NotSupportedException("The source frame clock cannot be reproduced.");
    }

    public void Dispose()
    {
        _picture?.Dispose();
        _image?.Dispose();
        _upload?.Dispose();
        _color?.Dispose();
        _reader?.Dispose();
    }
}
