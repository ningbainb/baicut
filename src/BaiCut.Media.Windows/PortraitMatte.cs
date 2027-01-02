using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D11;

namespace BaiCut.Media.Windows;

// The RGB channels store defocused colour, alpha stores foreground coverage.
// Upload once per decoded picture. Moving the inset never re-runs the network.
internal sealed class MatteTexture : IDisposable
{
    internal static readonly CaptureSize Size=new(PortraitProcessor.Width,
        PortraitProcessor.TextureBytes/(PortraitProcessor.Width*4));
    internal float Focus {get;private set;}
    internal float Exposure {get;private set;}
    private readonly ID3D11Texture2D _image;
    internal readonly ID3D11ShaderResourceView View;
    internal MatteTexture(ID3D11Device device)
    {
        _image=ExportVideoPlane.Surface(device,Size,flags:BindFlags.ShaderResource);
        try{View=device.CreateShaderResourceView(_image);}
        catch{_image.Dispose();throw;}
    }
    internal void Upload(ID3D11DeviceContext context,byte[] pixels)
    {
        Focus=pixels[PortraitProcessor.TextureBytes]*(1f/255);
        Exposure=pixels[PortraitProcessor.TextureBytes+1]*(1f/255);
        context.UpdateSubresource<byte>(pixels.AsSpan(0,PortraitProcessor.TextureBytes),_image,0,PortraitProcessor.Width*4,0);
    }
    public void Dispose(){View.Dispose();_image.Dispose();}
}

// Hardware decoders may provide a texture only. Downsample that inset on
// the GPU before reading it back. Never map the canvas or a codec surface.
internal sealed class PortraitMatte : IDisposable
{
    private readonly OverlayBatch _reduce;
    private readonly ID3D11Texture2D _small,_staging;
    private readonly PortraitProcessor _model;
    private const int SampleWidth=PortraitProcessor.Width*2,SampleHeight=PortraitProcessor.Height*2;
    private readonly byte[] _pixels=new byte[SampleWidth*SampleHeight*4];
    private readonly MatteTexture _texture;
    private (Guid Id,long Pts,PortraitBackground Mode,int Amount)? _last;

    internal PortraitMatte(ID3D11Device gpu)
    {
        try
        {
            _model=new();
            _texture=new(gpu);
            _reduce=new(gpu);
            _small=ExportVideoPlane.Surface(gpu,new(SampleWidth,SampleHeight));
            var desc=_small.Description;
            desc.Usage=ResourceUsage.Staging;
            desc.BindFlags=BindFlags.None;
            desc.CPUAccessFlags=CpuAccessFlags.Read;
            _staging=gpu.CreateTexture2D(desc);
        }
        catch{Dispose();throw;}
    }

    internal MatteTexture Sample(ID3D11DeviceContext context,ID3D11DeviceContext batch,ID3D11ShaderResourceView source,PlanarLayer? planar,
        LayerClip clip,long? pts)
    {
        var style=clip.Portrait!;
        var next=(clip.MediaId,pts.GetValueOrDefault(),style.Background,style.BlurAmount);
        if(pts!=null && _last==next)return _texture;
        const int w=SampleWidth,h=SampleHeight;
        _reduce.Begin(_small);
        _reduce.Paint(source,new(0,0,w,h),opaque:true,planar:planar);
        _reduce.Submit(context);
        context.CopyResource(_staging,_small);
        var mapped=context.Map(_staging,0,MapMode.Read,MapFlags.None);
        try
        {
            if(mapped.RowPitch==w*4)Marshal.Copy(mapped.DataPointer,_pixels,0,_pixels.Length);
            else for(int i=0;i<h;i++)
                Marshal.Copy(mapped.DataPointer+(int)(i*mapped.RowPitch),_pixels,i*w*4,w*4);
        }
        finally{context.Unmap(_staging,0);}
        _model.Evaluate(_pixels,w,h,_pixels.AsSpan(0,PortraitProcessor.Bytes),style.Background,style.BlurAmount);
        // Record in layer order. Two portraits in one batch must not both
        // sample the last update made on the immediate context.
        _texture.Upload(batch,_pixels);
        _last=pts==null?null:next;
        return _texture;
    }

    public void Dispose()
    {
        _model?.Dispose();_texture?.Dispose();_reduce?.Dispose();_staging?.Dispose();_small?.Dispose();
    }
}
