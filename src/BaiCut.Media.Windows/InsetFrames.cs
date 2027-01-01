using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

// All methods run on the export worker. The cache owns only bounded NV12
// surfaces, never a decoder's lease. The same GPU context orders copies and reads.
internal sealed class InsetFrames(ID3D11Device gpu,ID3D11DeviceContext context,int capacity) : IDisposable
{
    public readonly record struct Frame(ID3D11Texture2D Texture,long Start,long End,bool Hd,bool Full);
    private readonly Frame?[] _ring=new Frame?[capacity];
    private int _next;
    private bool _disabled;

    public Frame? Find(long tick)
    {
        if (_disabled)return null;
        long time=EditSession.Time(tick).Ticks+60;
        foreach(var slot in _ring)
            if(slot is { } sample && sample.Start<=time && time<sample.End)return sample;
        return null;
    }

    public void Store(ID3D11Texture2D source,uint slice,LocalFrames media)
    {
        if (_disabled)return;
        var desc=source.Description;
        if (desc.Format!=Format.NV12 || desc.MipLevels!=1 || slice>=desc.ArraySize ||
            (long)desc.Width*desc.Height*3/2*_ring.Length>OverlayHistory.Limit)
        { Dispose(); return; }
        int index=_next;
        var target=_ring[index]?.Texture;
        if(target!=null && (target.Description.Width!=desc.Width || target.Description.Height!=desc.Height))
        { Dispose(); return; }
        try
        {
            target??=ExportVideoPlane.Surface(gpu,new((int)desc.Width,(int)desc.Height),Format.NV12,BindFlags.Decoder);
            _ring[index]=new Frame(target,media.Stamp,media.End,media.Hd,media.FullRange);
            context.CopySubresourceRegion(target,0,0,0,0,source,slice);
            _next=(index+1)%_ring.Length;
        }
        catch (SharpGen.Runtime.SharpGenException) { Dispose(); }
    }

    public void Dispose()
    {
        if (_disabled)return;
        _disabled=true;
        foreach(var slot in _ring)slot?.Texture.Dispose();
        Array.Clear(_ring);
    }
}
