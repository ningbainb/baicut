using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

// An inset is sampled only by OverlayBatch. Keeping the two original NV12
// planes saves a separate video-processor pass and a full-size BGRA image.
// Own the copy: the decoder and history ring are free to recycle their slots.
internal sealed class PlanarLayer : IDisposable
{
    private readonly ID3D11Texture2D _image;
    internal readonly ID3D11ShaderResourceView Luma, Chroma;
    private readonly Vortice.Mathematics.Box _area;
    internal bool Hd { get; private set; }
    internal bool FullRange { get; private set; }

    internal PlanarLayer(ID3D11Device device,CaptureSize visible)
    {
        _area=new(0,0,0,visible.Width,visible.Height,1);
        _image=ExportVideoPlane.Surface(device,visible,Format.NV12,BindFlags.ShaderResource);
        ID3D11ShaderResourceView View(Format format) => device.CreateShaderResourceView(_image,
            new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D,format,0,1));
        try
        {
            Luma=View(Format.R8_UNorm);
            Chroma=View(Format.R8G8_UNorm);
        }
        catch { Dispose(); throw; }
    }

    public static PlanarLayer? TryCreate(ID3D11Device device,CaptureSize size)
    {
        try {return new(device,size);}
        catch(SharpGen.Runtime.SharpGenException){return null;}
    }

    internal void Upload(ID3D11DeviceContext context,byte[] pixels,int pitch,bool hd,bool full)
    {
        if(pitch<_area.Right || pixels.Length<(long)pitch*_area.Bottom*3/2)
            throw new InvalidDataException("Incomplete NV12 layer.");
        context.UpdateSubresource(_image,0,null,Marshal.UnsafeAddrOfPinnedArrayElement(pixels,0),(uint)pitch,0);
        GC.KeepAlive(pixels);
        Hd=hd;
        FullRange=full;
    }

    internal void Copy(ID3D11DeviceContext context, ID3D11Texture2D input,uint slice,bool hd,bool full)
    {
        context.CopySubresourceRegion(_image,0,0,0,0,input,slice,_area);
        Hd=hd;
        FullRange=full;
    }

    public void Dispose()
    {
        Chroma?.Dispose();
        Luma?.Dispose();
        _image.Dispose();
    }
}
