using System.Numerics;
using BaiCut.Core;
using Vortice.Direct3D11;

namespace BaiCut.Media.Windows;

// One viewport per tile. Both the fast writer and the MediaComposition
// fallback run these transforms on the GPU, including sub-frame seeks.
internal sealed class TitleBatch : IDisposable
{
    private readonly Dictionary<TitleNode,(ID3D11ShaderResourceView View,int Bytes)> _tiles=new(ReferenceEqualityComparer.Instance);
    private int _resident;
    public void Paint(ID3D11Device gpu,ID3D11DeviceContext context,OverlayBatch batch,LayerClip item,long tick,CaptureSize size)
    {
        var art=item.Card!.Art!;
        var pose=CaptionRenderer.CardPose(item,tick,size);
        if(pose.Opacity<=0)return;
        var box=pose.Box;
        double time=(tick-item.Start+item.Offset)/90000d,seconds=(item.Length+item.Offset)/90000d;
        foreach(var node in art.Layers)
        {
            var t=node.Pose(time,seconds);
            if(t.Alpha<=0||t.Reveal<=0||t.W<=0||t.H<=0)continue;
            if(!_tiles.TryGetValue(node,out var tile))
            {
                var natural=CaptionRenderer.ArtSize(item,size);
                var target=TitlePixels.Resolution(art,natural.Width,natural.Height);
                var px=TitlePixels.Render(node,target.Width,target.Height);
                while(_tiles.Count>0&&(_tiles.Count>=160||_resident+px.Bgra.Length>40*1024*1024))
                {
                    var victim=_tiles.First();victim.Value.View.Dispose();
                    _resident-=victim.Value.Bytes;_tiles.Remove(victim.Key);
                }
                tile=(OverlayBatch.Upload(gpu,context,px.Bgra,px.Box),px.Bgra.Length);
                _resident+=tile.Bytes;_tiles[node]=tile;
            }
            double w=Math.Max(1,t.W*box.Width),h=Math.Max(1,t.H*box.Height);
            double sin=Math.Sin(t.Angle*Math.PI/180),cos=Math.Cos(t.Angle*Math.PI/180);
            int bw=(int)Math.Ceiling(Math.Abs(w*cos)+Math.Abs(h*sin)),bh=(int)Math.Ceiling(Math.Abs(w*sin)+Math.Abs(h*cos));
            var rect=new FrameRect(box.X+(int)Math.Round(t.X*box.Width-bw*.5),
                box.Y+(int)Math.Round(t.Y*box.Height-bh*.5),bw,bh);
            if(rect.X>=size.Width||rect.Y>=size.Height||rect.X+bw<=0||rect.Y+bh<=0)continue;
            var matrix=new Vector4((float)(cos*bw/w),(float)(sin*bh/w),(float)(-sin*bw/h),(float)(cos*bh/h));
            batch.Paint(tile.View,rect,pose.Opacity*t.Alpha,rotation:matrix,reveal:(float)t.Reveal);
        }
    }

    public void Dispose()
    {
        foreach(var tile in _tiles.Values)tile.View.Dispose();_tiles.Clear();_resident=0;
    }
}

public static partial class TitlePixels
{
    public static CaptureSize Resolution(TitleArt art,int width,int height)
    {
        // Budget for *all* layers of the scene. Keep text crisp without
        // holding a screen-size texture for every rule or background.
        double pixels=0;
        foreach(var node in art.Layers)
            if(node.Kind!=TitleShape.Box||node.Radius!=0)pixels+=node.Width*node.Height*width*height;
        double scale=Math.Min(1,Math.Sqrt(4500000/Math.Max(1,pixels)));
        return new(Math.Max(4,(int)(width*scale)),Math.Max(4,(int)(height*scale)));
    }
}
