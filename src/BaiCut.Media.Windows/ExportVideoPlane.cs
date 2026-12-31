using BaiCut.Core;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using DFormat = Vortice.DCommon.PixelFormat;
using Alpha = Vortice.DCommon.AlphaMode;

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
    public VideoAsset Asset { get; }
    public ID3D11Texture2D Image { get; }
    public ID2D1Bitmap1 Picture { get; }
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

    internal static ID2D1Bitmap1 Bitmap(ID2D1DeviceContext draw, ID3D11Texture2D texture, bool target=false)
    {
        using var surface=texture.QueryInterface<IDXGISurface>();
        return draw.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
            new DFormat(Format.B8G8R8A8_UNorm,Alpha.Ignore),96,96,
            target ? BitmapOptions.Target|BitmapOptions.CannotDraw : BitmapOptions.None));
    }

    internal ExportVideoPlane(ID3D11Device gpu, ID3D11DeviceContext context, ID2D1DeviceContext draw,
        VideoAsset asset, CaptureSize size)
    {
        _gpu=gpu;
        _context=context;
        Asset=asset;
        _size=size;
        Image=Surface(gpu,size);
        try { Picture=Bitmap(draw, Image); }
        catch { Image.Dispose(); throw; }
    }

    private void Convert(ID3D11Texture2D plane, uint slice)
    {
        var desc=plane.Description;
        if (_color == null || desc.Width != _width || desc.Height != _height)
        {
            _color?.Dispose();
            _width=desc.Width;
            _height=desc.Height;
            _color=new Nv12Converter(_gpu,_context,_width,_height,(uint)Math.Clamp(Asset.Fps,1,120),
                _size,new FrameRect(0,0,Asset.Width,Asset.Height),PausedVideo.Space(_reader!.Hd,_reader.FullRange));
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

    public void Read(long tick, CancellationToken token)
    {
        long requested = EditSession.Time(tick).Ticks;
        if (_valid && _start <= requested + 60 && requested + 60 < _end) return;
        bool Fetch()
        {
            if (!_reader!.Read(requested, () => token.IsCancellationRequested, Upload, Convert)) return false;
            _start = _reader.Stamp;
            _end = _reader.End;
            _valid = true;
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
        Picture.Dispose();
        Image.Dispose();
        _upload?.Dispose();
        _color?.Dispose();
        _reader?.Dispose();
    }
}
