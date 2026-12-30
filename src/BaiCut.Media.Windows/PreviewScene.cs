using BaiCut.Core;
using System.Runtime.InteropServices;
using Vortice;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using DFactory=Vortice.Direct2D1.FactoryType;
using DAlpha=Vortice.DCommon.AlphaMode;
using DFormat=Vortice.DCommon.PixelFormat;
using DInterpolation=Vortice.Direct2D1.InterpolationMode;

namespace BaiCut.Media.Windows;

// Immutable geometry captured on the UI thread. Never call MediaClip from the
// seek worker. Timeline, source and independent layer clocks are distinct.
public sealed class PreviewScene
{
    internal sealed record Item(LayerClip Clip,FrameRect Rect,string Path,VideoAsset? Video,long Duration)
    {
        public long At(long tick)=>tick-Clip.Start+Clip.Offset;
        public bool Active(long tick)=>tick>=Clip.Start && tick<Clip.Start+Clip.Length && At(tick)<Duration;
    }
    internal readonly Item[] Items;
    internal readonly CanvasLook Look;
    public PreviewScene(EditSnapshot state,IReadOnlyDictionary<Guid,StudioTrack> tracks,CaptureSize size)
    {
        Look=state.Look;
        var sources=new Dictionary<Guid,VideoAsset?>();
        List<Item> items=[];
        foreach(var clip in state.Layers)
        {
            if(clip.AudioOnly || clip.Card!=null || clip.Opacity==0)continue;
            var track=tracks[clip.MediaId];
            if(!sources.TryGetValue(clip.MediaId,out var video))
                sources[clip.MediaId]=video=track.PreviewAsset(clip.MediaId);
            items.Add(new(clip,track.Frame(clip,size),track.Source,video,track.Duration));
        }
        Items=items.ToArray();
    }
    public bool Supported(long tick)
    {
        int count=0;
        foreach(var item in Items)
            if(item.Active(tick) && item.Video is { } video && (++count>2 || !PausedVideo.Supports(video)))return false;
        return true;
    }
}

public sealed partial class PausedVideo
{
    private ID2D1Factory1? _drawFactory;
    private ID2D1Device? _drawDevice;
    private ID2D1DeviceContext? _draw;
    private ID3D11Texture2D? _processed;
    private ID2D1Bitmap1? _gradient,_decoration;
    private FrameRect? _decoratedFrame;
    private readonly Dictionary<(string, int, int),ID2D1Bitmap1> _photos=[];
    private readonly LayerPlane?[] _overlays=new LayerPlane?[2];

    // One video processor per active PiP, sized for its destination. A fixed
    // slot replaces the outgoing file when a different clip is encountered.
    private sealed class LayerPlane(PreviewScene.Item item) : IDisposable
    {
        internal readonly PreviewScene.Item Item=item;
        private LocalFrames? _frames;
        private Nv12Converter? _processor;
        private ID3D11Texture2D? _buffer,_rgb;
        internal ID3D11Texture2D Image=>_rgb!;
        internal bool Fetch(PausedVideo owner,long tick,Func<bool> cancelled)
        {
            var asset=Item.Video!;
            _frames??=new LocalFrames(asset);
            bool ok=_frames.Read(EditSession.Time(Item.At(tick)).Ticks,cancelled,(bytes,pitch,rows)=>
            {
                var gpu=owner._gpu;
                if(_buffer==null || _buffer.Description.Height!=rows)
                {
                    _processor?.Dispose();_buffer?.Dispose();_rgb?.Dispose();
                    uint w=(uint)Item.Rect.Width,h=(uint)Item.Rect.Height;
                    _buffer=owner.Texture((uint)asset.Width,(uint)rows,Format.NV12,BindFlags.Decoder);
                    _rgb=owner.Texture(w,h,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
                    _processor=new Nv12Converter(gpu,owner._context,(uint)asset.Width,(uint)rows,(uint)Math.Clamp(asset.Fps,1,120),
                        new((int)w,(int)h),new FrameRect(0,0,asset.Width,asset.Height),Space(_frames));
                }
                owner._context.UpdateSubresource(_buffer,0,null,bytes,(uint)pitch,0);
            });
            if(!ok || cancelled())return false;
            _processor!.Convert(_buffer!,_rgb!);
            return true;
        }
        public void Dispose()
        {
            _processor?.Dispose();_buffer?.Dispose();_rgb?.Dispose();_frames?.Dispose();
        }
    }

    private static ColorSpaceType Space(LocalFrames reader)=>Space(reader.Hd,reader.FullRange);
    private static ColorSpaceType Space(bool hd,bool full)=>hd
        ? (full ? ColorSpaceType.YcbcrFullG22LeftP709 : ColorSpaceType.YcbcrStudioG22LeftP709)
        : (full ? ColorSpaceType.YcbcrFullG22LeftP601 : ColorSpaceType.YcbcrStudioG22LeftP601);

    private static readonly DFormat Opaque=new(Format.B8G8R8A8_UNorm,DAlpha.Ignore);
    private ID2D1Bitmap1 Upload(byte[] bgra,int w,int h,bool alpha)
    {
        var pin=GCHandle.Alloc(bgra,GCHandleType.Pinned);
        try
        {
            return _draw!.CreateBitmap(new SizeI(w,h),pin.AddrOfPinnedObject(),(uint)w*4,
                new BitmapProperties1(alpha ? new DFormat(Format.B8G8R8A8_UNorm,DAlpha.Premultiplied) : Opaque,96,96));
        }
        finally {pin.Free();}
    }

    private static async Task<byte[]> Pixels(string path,int width,int height)
    {
        using var stream=await (await StorageFile.GetFileFromPathAsync(path)).OpenReadAsync();
        var decoder=await BitmapDecoder.CreateAsync(stream);
        var data=await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
            new BitmapTransform{ScaledWidth=(uint)width,ScaledHeight=(uint)height},ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);
        var bytes=data.DetachPixelData();
        if(bytes.Length!=checked(width*height*4))throw new NotSupportedException("Image geometry");
        return bytes;
    }

    private bool Composite(PreviewScene scene,PreviewRun run,long tick,ID3D11Texture2D? primary,Func<bool> cancelled)
    {
        if(_draw==null)
        {
            using var dxgi=_gpu.QueryInterface<IDXGIDevice>();
            _drawFactory=D2D1.D2D1CreateFactory<ID2D1Factory1>(DFactory.MultiThreaded);
            _drawDevice=_drawFactory.CreateDevice(dxgi);
            _draw=_drawDevice.CreateDeviceContext(DeviceContextOptions.None);
        }
        int w=_size.Width,h=_size.Height;
        var bounds=new FrameRect(0,0,w,h);
        var rect=run.Frame??bounds;
        if(rect!=bounds && _gradient==null)
        {
            var colors=EditorMedia.Swatches[scene.Look.Background];
            _gradient=Upload(EditorMedia.Ramp(w,h,colors.Start,colors.End),w,h,false);
        }
        if(scene.Look.Decorated && _decoratedFrame!=rect)
        {
            var path=FrameDecoration.Get(scene.Look,_size,rect).GetAwaiter().GetResult().Path;
            _decoration?.Dispose();_decoration=null;
            _decoration=Upload(Pixels(path,w,h).GetAwaiter().GetResult(),w,h,true);
            _decoratedFrame=rect;
        }
        int slots=0;
        foreach(var item in scene.Items)
        {
            if(!item.Active(tick))continue;
            if(cancelled())return false;
            if(item.Video==null)continue;
            var plane=_overlays[slots];
            if(!ReferenceEquals(plane?.Item,item))
            {
                plane?.Dispose();
                plane=_overlays[slots]=new LayerPlane(item);
            }
            if(!plane!.Fetch(this,tick,cancelled))return false;
            slots++;
        }
        for(int n=slots;n<_overlays.Length;n++){_overlays[n]?.Dispose();_overlays[n]=null;}
        if(cancelled())return false;
        var dc=_draw;
        void Paint(ID2D1Bitmap1 picture,FrameRect box,int opacity=100,VideoFraming? crop=null)
        {
            var dest=new RawRectF(box.X,box.Y,box.X+box.Width,box.Y+box.Height);
            var source=picture.Size;
            var area=(crop??VideoFraming.Default).Bounds;
            var src=new RawRectF((float)(area.Left*source.Width),(float)(area.Top*source.Height),
                (float)((1-area.Right)*source.Width),(float)((1-area.Bottom)*source.Height));
            dc.DrawBitmap(picture,dest,opacity*.01f,DInterpolation.Linear,src,null);
        }
        void PaintTexture(ID3D11Texture2D texture,FrameRect box,int opacity=100,VideoFraming? crop=null)
        {
            using var surface=texture.QueryInterface<IDXGISurface>();
            using var input=dc.CreateBitmapFromDxgiSurface(surface,new BitmapProperties1(Opaque));
            Paint(input,box,opacity,crop);
        }
        using var buffer=_back.QueryInterface<IDXGISurface>();
        using var target=dc.CreateBitmapFromDxgiSurface(buffer,new BitmapProperties1(Opaque,96,96,BitmapOptions.Target|BitmapOptions.CannotDraw));
        dc.Target=target;dc.BeginDraw();
        try
        {
            if(rect!=bounds)Paint(_gradient!,bounds);
            if(primary!=null)PaintTexture(primary,rect);
            if(_decoration!=null)Paint(_decoration,bounds);
            slots=0;
            foreach(var item in scene.Items)
            {
                if(!item.Active(tick))continue;
                if(item.Video!=null)
                    PaintTexture(_overlays[slots++]!.Image,item.Rect,item.Clip.Opacity,item.Clip.Framing);
                else
                {
                    var key=(item.Path,item.Rect.Width,item.Rect.Height);
                    if(!_photos.TryGetValue(key,out var photo))
                    {
                        if(_photos.Count>=4)
                        {
                            var oldest=_photos.First(); _photos.Remove(oldest.Key); oldest.Value.Dispose();
                        }
                        var pixels=Pixels(item.Path,item.Rect.Width,item.Rect.Height).GetAwaiter().GetResult();
                        _photos[key]=photo=Upload(pixels,item.Rect.Width,item.Rect.Height,true);
                    }
                    if(item.Clip.Animation is { } motion)
                    {
                        var pose=motion.At(item.Clip,tick,_size,item.Rect);
                        if(pose.Opacity>0)Paint(photo,pose.Box,(int)Math.Round(pose.Opacity*100));
                    }
                    else Paint(photo,item.Rect,item.Clip.Opacity);
                }
            }
        }
        finally {var result=dc.EndDraw();dc.Target=null;result.CheckError();}
        return !cancelled();
    }

    private void ReleaseComposite()
    {
        foreach(var plane in _overlays)plane?.Dispose();
        foreach(var image in _photos.Values)image.Dispose();
        _photos.Clear();
        _processed?.Dispose();
        _gradient?.Dispose();_decoration?.Dispose();
        _draw?.Dispose();_drawDevice?.Dispose();_drawFactory?.Dispose();
    }
}
