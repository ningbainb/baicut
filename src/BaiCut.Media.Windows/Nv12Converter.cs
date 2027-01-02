using BaiCut.Core;
using Vortice;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;

namespace BaiCut.Media.Windows;

/// <summary>Convert the borrowed WGC surface into an allocator-owned video sample on the GPU.</summary>
internal sealed class Nv12Converter : IDisposable
{
    private readonly ID3D11VideoDevice _video;
    private readonly ID3D11DeviceContext _copy;
    private readonly ID3D11VideoContext1 _context;
    private readonly ID3D11VideoProcessorEnumerator _enumerator;
    private readonly ID3D11VideoProcessor _processor;
    private readonly VideoProcessorStream[] _stream = new VideoProcessorStream[1];

    internal Nv12Converter(ID3D11Device device, ID3D11DeviceContext context, uint width, uint height, uint fps,
        CaptureSize? canvas = null, FrameRect? crop = null, ColorSpaceType? decode = null)
    {
        _copy=context;
        _video = device.QueryInterface<ID3D11VideoDevice>();
        try
        {
            _context = context.QueryInterface<ID3D11VideoContext1>();
            _enumerator = _video.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
            {
                InputFrameFormat = VideoFrameFormat.Progressive,
                InputFrameRate = new Rational(fps, 1),
                OutputFrameRate = new Rational(fps, 1),
                InputWidth = width,
                InputHeight = height,
                OutputWidth = (uint)(canvas?.Width ?? (int)width),
                OutputHeight = (uint)(canvas?.Height ?? (int)height),
                Usage = VideoUsage.OptimalSpeed
            });
            _processor = _video.CreateVideoProcessor(_enumerator, 0);
            _context.VideoProcessorSetStreamFrameFormat(_processor, 0, VideoFrameFormat.Progressive);
            _context.VideoProcessorSetStreamAutoProcessingMode(_processor, 0, false);
            _context.VideoProcessorSetStreamColorSpace1(_processor, 0, decode ?? ColorSpaceType.RgbFullG22NoneP709);
            _context.VideoProcessorSetOutputColorSpace1(_processor, decode != null ? ColorSpaceType.RgbFullG22NoneP709 : ColorSpaceType.YcbcrStudioG22LeftP709);
            if (canvas is { } target)
            {
                var source = crop ?? new FrameRect(0, 0, (int)width, (int)height);
                var area = target.Fit(source.Width, source.Height);
                _context.VideoProcessorSetStreamSourceRect(_processor, 0, true,
                    new RawRect(source.X, source.Y, source.X + source.Width, source.Y + source.Height));
                _context.VideoProcessorSetStreamDestRect(_processor, 0, true,
                    new RawRect(area.X, area.Y, area.X + area.Width, area.Y + area.Height));
                _context.VideoProcessorSetOutputTargetRect(_processor, true, new RawRect(0, 0, target.Width, target.Height));
                _context.VideoProcessorSetOutputBackgroundColor(_processor, false,
                    new VideoColor { Rgba = new VideoColorRgba { A = 1 } });
            }
        }
        catch { Dispose(); throw; }
    }

    // Preserve the original limited-range 709 planes. Never retain an MFT
    // sample or send its borrowed texture directly to the encoder.
    internal static bool CopyPlanes(ID3D11DeviceContext context, ID3D11Texture2D source,uint sourceSlice, IMFSample sample)
    {
        using var buffer=sample.GetBufferByIndex(0);
        using var dxgi=buffer.QueryInterface<IMFDXGIBuffer>();
        using var output=new ID3D11Texture2D(dxgi.GetResource(typeof(ID3D11Texture2D).GUID));
        var dst=output.Description;
        var src=source.Description;
        if(src.Format!=Format.NV12 || dst.Format!=src.Format || src.Width!=dst.Width || src.Height!=dst.Height ||
           src.MipLevels!=1 || dst.MipLevels!=1 || sourceSlice>=src.ArraySize || dxgi.SubresourceIndex>=dst.ArraySize)
            return false;
        context.CopySubresourceRegion(output,dxgi.SubresourceIndex,0,0,0,source,sourceSlice);
        using var plane=buffer.QueryInterface<IMF2DBuffer>();
        buffer.CurrentLength=plane.ContiguousLength;
        return true;
    }

    internal void Convert(ID3D11Texture2D source, IMFSample sample,DesktopMask.Plan? mask=null,bool directRgb=false)
    {
        using var buffer = sample.GetBufferByIndex(0);
        using var dxgi = buffer.QueryInterface<IMFDXGIBuffer>();
        using var destination = new ID3D11Texture2D(dxgi.GetResource(typeof(ID3D11Texture2D).GUID));
        uint slice=destination.Description.ArraySize>1?dxgi.SubresourceIndex:0;
        if(directRgb&&destination.Description.Format==source.Description.Format&&
           destination.Description.Width==source.Description.Width&&destination.Description.Height==source.Description.Height)
            _copy.CopySubresourceRegion(destination,slice,0,0,0,source,0);
        else Convert(source,destination,slice);
        mask?.Paint(_copy,destination,slice);
        using var plane = buffer.QueryInterface<IMF2DBuffer>();
        buffer.CurrentLength = plane.ContiguousLength;
    }

    internal void Convert(ID3D11Texture2D source,ID3D11Texture2D destination,uint slice=0,uint sourceSlice=0)
    {
        var src=new VideoProcessorInputViewDescription {ViewDimension=VideoProcessorInputViewDimension.Texture2D};
        src.Texture2D.ArraySlice=sourceSlice;
        using var input=_video.CreateVideoProcessorInputView(source,_enumerator,src);
        var view = new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D };
        if (destination.Description.ArraySize > 1)
        {
            view.ViewDimension = VideoProcessorOutputViewDimension.Texture2DArray;
            view.Texture2DArray.FirstArraySlice = slice;
            view.Texture2DArray.ArraySize = 1;
        }
        using var output = _video.CreateVideoProcessorOutputView(destination, _enumerator, view);
        _stream[0] = new VideoProcessorStream { Enable = true, InputSurface = input };
        _context.VideoProcessorBlt(_processor, output, 0, _stream).CheckError();
    }

    public void Dispose()
    {
        _processor?.Dispose();
        _enumerator?.Dispose();
        _context?.Dispose();
        _video.Dispose();
    }
}
