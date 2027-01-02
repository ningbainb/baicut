using BaiCut.Core;
using Vortice.Direct3D11;
using Windows.Foundation.Collections;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;

namespace BaiCut.Media.Windows;

internal sealed record PortraitInput(LayerClip Layer,int Width,int Height,PortraitClock? Clock);

// MediaComposition fallback for audible insets, non-H.264 media, mixed photo
// layers and the OS encoder. Reuse the D3D11 shader from direct export. Only
// retain a private copy when the source texture cannot be sampled directly.
[WinRT.WinRTExposedType(typeof(EffectFrames.Portrait))]
internal sealed class PortraitCompositor : IVideoCompositor
{
    private ID3D11Device? _gpu;
    private ID3D11DeviceContext? _context;
    private ID3D11Texture2D? _sample,_target;
    private OverlayBatch? _draw;
    private TitleBatch? _titles;
    private PortraitInput? _input;
    public bool TimeIndependent=>false;
    public void SetProperties(IPropertySet properties) =>
        _input=properties["portrait"] as PortraitInput??throw new InvalidDataException("缺少人像框参数。");
    public void SetEncodingProperties(VideoEncodingProperties properties,IDirect3DDevice device)=>Release();
    public void DiscardQueuedFrames(){}
    public void Close(MediaEffectClosedReason reason)=>Release();
    private void Release()
    {
        _titles?.Dispose();_titles=null;
        _draw?.Dispose();_draw=null;
        _sample?.Dispose();_sample=null;
        _target?.Dispose();_target=null;
        _context?.Dispose();_context=null;
        _gpu?.Dispose();_gpu=null;
    }

    private ID3D11Texture2D Bind(ID3D11Texture2D image,BindFlags flags,ref ID3D11Texture2D? copy)
    {
        var d=image.Description;
        if((d.BindFlags&flags)==flags)return image;
        if(copy==null||copy.Description.Width!=d.Width||copy.Description.Height!=d.Height||copy.Description.Format!=d.Format)
        {
            copy?.Dispose();
            d.BindFlags=flags;
            d.MiscFlags=ResourceOptionFlags.None;
            d.CPUAccessFlags=CpuAccessFlags.None;
            d.Usage=ResourceUsage.Default;
            copy=_gpu!.CreateTexture2D(d);
        }
        return copy;
    }

    public void CompositeFrame(CompositeVideoFrameContext context)
    {
        var frame=context.OutputFrame;
        var baseFrame=context.BackgroundFrame;
        using var output=CaptureInterop.GetTexture(frame.Direct3DSurface);
        using var background=CaptureInterop.GetTexture(baseFrame.Direct3DSurface);
        var surfaces=context.SurfacesToOverlay;
        using var image=surfaces.Count==0?null:CaptureInterop.GetTexture(surfaces[0]);
        Composite(output,background,image,frame.RelativeTime??baseFrame.RelativeTime??TimeSpan.Zero);
    }

    internal void Composite(ID3D11Texture2D output,ID3D11Texture2D background,ID3D11Texture2D? image,TimeSpan time)
    {
        var info=_input??throw new InvalidOperationException();
        if(_draw==null)
        {
            _gpu=output.Device.QueryInterface<ID3D11Device>();
            _context=_gpu.ImmediateContext;
            _draw=new OverlayBatch(_gpu);
        }
        if(image==null)
        {
            _context!.CopyResource(output,background);
            return;
        }
        long tick=EditSession.Ticks(time);
        var size=output.Description;
        if(info.Layer.Card?.Art!=null)
        {
            var surface=Bind(output,BindFlags.RenderTarget,ref _target);
            _context!.CopyResource(surface,background);
            _draw.Begin(surface);
            (_titles??=new()).Paint(_gpu!,_context,_draw,info.Layer,tick,new((int)size.Width,(int)size.Height));
            _draw.Submit(_context);
            if(surface!=output)_context.CopyResource(output,surface);
            return;
        }
        var pose=info.Layer.Portrait!.Layout(info.Layer,(int)size.Width,(int)size.Height,
            info.Width,info.Height,info.Clock?.ZoomAt(tick)??1,tick);
        var target=Bind(output,BindFlags.RenderTarget,ref _target);
        _context!.CopyResource(target,background);
        var sample=Bind(image,BindFlags.ShaderResource,ref _sample);
        if(sample!=image)_context.CopyResource(sample,image);
        using var view=_gpu!.CreateShaderResourceView(sample);
        _draw.Begin(target);
        _draw.Portrait(view,pose,info.Layer.Opacity*.01,mode:info.Layer.Portrait.Background,
            matte:_draw.Matte(_context,view,null,info.Layer),rotation:info.Layer.Rotation?.SampleMatrix(info.Width,info.Height)??default);
        _draw.Submit(_context);
        if(target!=output)_context.CopyResource(output,target);
    }
}
