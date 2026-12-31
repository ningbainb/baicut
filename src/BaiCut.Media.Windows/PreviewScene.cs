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
    }
    internal readonly Item[] Items;
    internal readonly CanvasLook Look;
    internal readonly IntervalIndex Visible;
    // Only the dispatcher calls Supported. Each renderer has its own list.
    private readonly List<int> _check=[];
    internal const int MaxVideoLayers=6;
    public PreviewScene(EditSnapshot state,IReadOnlyDictionary<Guid,StudioTrack> tracks,CaptureSize size)
    {
        Look=state.Look;
        var sources=new Dictionary<Guid,VideoAsset?>();
        List<Item> items=[];
        foreach(var clip in LayerLanes.PlaybackRuns(state.Layers))
        {
            if(clip.AudioOnly || clip.Card!=null || clip.Opacity==0)continue;
            var track=tracks[clip.MediaId];
            if(!sources.TryGetValue(clip.MediaId,out var video))
                sources[clip.MediaId]=video=track.PreviewAsset(clip.MediaId);
            items.Add(new(clip,track.Frame(clip,size),track.Source,video,track.Duration));
        }
        Items=items.ToArray();
        Visible=new(Items.Select(i=>new TimeSpan90(i.Clip.Start,
            i.Clip.Start+Math.Min(i.Clip.Length,i.Duration-i.Clip.Offset))));
    }
    public bool Supported(long tick)
    {
        int count=0;
        Visible.Query(tick,tick+1,_check);
        long pixels=0;
        foreach(int index in _check)
            if(Items[index].Video is { } video && (++count>MaxVideoLayers ||
                (pixels+=(long)video.Width*video.Height)>3L*3840*2160 || !PausedVideo.Supports(video)))return false;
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
    private readonly LayerPlane?[] _overlays=new LayerPlane?[PreviewScene.MaxVideoLayers];
    private readonly List<int> _active=[];
    private readonly int[] _slots=new int[PreviewScene.MaxVideoLayers];
    private int _tasks;
    private readonly Task<bool>?[] _jobs=new Task<bool>?[PreviewScene.MaxVideoLayers];

    // Readers operate independently. Copy the borrowed NV12 sample before the
    // Media Foundation callback returns. All GPU work stays on the owning worker.
    private sealed class LayerPlane(VideoAsset asset,int width,int height) : IDisposable
    {
        private LocalFrames? _frames;
        private VideoSeekReader? _avc;
        private bool _systemOnly;
        private Nv12Converter? _processor;
        private ID3D11Texture2D? _buffer,_rgb;
        private byte[]? _data,_scratch;
        private int _pitch,_rows;
        private bool _hd,_full;
        internal ID3D11Texture2D Image=>_rgb!;
        internal bool Fits(PreviewScene.Item item)=>asset.Id==item.Video?.Id &&
            width==item.Rect.Width && height==item.Rect.Height;
        internal bool KeepConverter=>_avc!=null && (long)asset.Width*asset.Height<=1920*1080;
        private void ReleaseReader()
        {
            _avc?.Dispose();_avc=null;
            _frames?.Dispose();_frames=null;
            _data=null;_scratch=null;
        }

        internal bool Decode(OriginalFrames? cache,long target,Func<bool> cancelled)
        {
            if(cancelled())return false;
            if(cache!=null && OriginalFrames.Eligible(asset) && cache.TryReadAlias(asset,target,cancelled,
                ref _data,ref _scratch,(ptr,pitch,rows,hd,full)=>{_pitch=pitch;_rows=rows;_hd=hd;_full=full;}))
                return true;
            if(cancelled())return false;
            if(!_systemOnly && cache!=null && (_avc!=null || VideoSeekReader.Available))
            {
                try
                {
                    _avc??=new VideoSeekReader(asset,plane:(long)asset.Width*asset.Height<=1920*1080,
                        background:true);
                    if(_avc.Read(target,cancelled,ref _data,
                        (ptr,pitch,rows,hd,full)=>{_pitch=pitch;_rows=rows;_hd=hd;_full=full;}))return true;
                }
                catch(Exception e) when(e is not OutOfMemoryException)
                {System.Diagnostics.Debug.WriteLine("Inset fallback: "+e.Message);}
                if(cancelled())return false;
                _avc?.Dispose();_avc=null;_systemOnly=true;
            }
            _frames??=new LocalFrames(asset);
            return _frames.Read(target,cancelled,(bytes,pitch,rows)=>
            {
                int length=checked(pitch*rows*3/2);
                if(_data==null || _data.Length<length)_data=GC.AllocateUninitializedArray<byte>(length,pinned:true);
                Marshal.Copy(bytes,_data,0,length);
                _pitch=pitch;_rows=rows;_hd=_frames.Hd;_full=_frames.FullRange;
            });
        }

        internal void Convert(PausedVideo owner)
        {
            if(_buffer==null || _buffer.Description.Height!=_rows)
            {
                _processor?.Dispose();_buffer?.Dispose();_rgb?.Dispose();
                _buffer=owner.Texture((uint)asset.Width,(uint)_rows,Format.NV12,BindFlags.Decoder);
                _rgb=owner.Texture((uint)width,(uint)height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
                _processor=new Nv12Converter(owner._gpu,owner._context,(uint)asset.Width,(uint)_rows,(uint)Math.Clamp(asset.Fps,1,120),
                    new(width,height),new FrameRect(0,0,asset.Width,asset.Height),Space(_hd,_full));
            }
            owner._context.UpdateSubresource(_buffer,0,null,Marshal.UnsafeAddrOfPinnedArrayElement(_data!,0),(uint)_pitch,0);
            _processor!.Convert(_buffer,_rgb!);
        }
        public void Dispose()
        {
            _processor?.Dispose();_buffer?.Dispose();_rgb?.Dispose();ReleaseReader();
        }
    }

    private void StartLayers(PreviewScene scene,PreviewRun run,long tick,Func<bool> cancelled)
    {
        scene.Visible.Query(tick,tick+1,_active);
        int video=0;
        foreach(int index in _active)
        {
            var item=scene.Items[index];
            if(item.Video==null)continue;
            if(item.At(tick)==tick-run.From+run.SourceStart &&
                string.Equals(item.Path,run.Source.Path,StringComparison.OrdinalIgnoreCase))
            {
                // Copying a cut as an inset does not need a second 4K decoder.
                _slots[video++]=-1;
                continue;
            }
            int slot=_tasks;
            for(int i=slot;i<_overlays.Length;i++)
            {
                if(_overlays[i]?.Fits(item)!=true)continue;
                (_overlays[slot],_overlays[i])=(_overlays[i],_overlays[slot]);
                break;
            }
            if(_overlays[slot]?.Fits(item)!=true)
            {
                _overlays[slot]?.Dispose();
                _overlays[slot]=new LayerPlane(item.Video,item.Rect.Width,item.Rect.Height);
            }
            var plane=_overlays[slot]!;
            long target=EditSession.Time(item.At(tick)).Ticks;
            _slots[video++]=slot;
            _jobs[slot]=Task.Run(()=>plane.Decode(_original,target,cancelled));
            _tasks++;
        }
        for(int n=_tasks;n<_overlays.Length;n++){_overlays[n]?.Dispose();_overlays[n]=null;}
    }

    private bool JoinLayers()
    {
        bool success=true;
        Exception? failure=null;
        for(int n=0;n<_tasks;n++)
        {
            try {success&=_jobs[n]!.GetAwaiter().GetResult();}
            catch(Exception ex){failure??=ex;}
            _jobs[n]=null;
        }
        _tasks=0;
        if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return success;
    }

    private bool ConvertLayers(Func<bool> cancelled)
    {
        int count=_tasks;
        if(!JoinLayers() || cancelled())return false;
        for(int i=0;i<count;i++)_overlays[i]!.Convert(this);
        return true;
    }

    private static ColorSpaceType Space(LocalFrames reader)=>Space(reader.Hd,reader.FullRange);
    internal static ColorSpaceType Space(bool hd,bool full)=>hd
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

    internal static async Task<byte[]> Pixels(string path,int width,int height)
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
        if(!ConvertLayers(cancelled))return false;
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
            int video=0;
            foreach(int index in _active)
            {
                var item=scene.Items[index];
                if(item.Video!=null)
                {
                    int slot=_slots[video++];
                    PaintTexture(slot<0?_picture:_overlays[slot]!.Image,item.Rect,item.Clip.Opacity,item.Clip.Framing);
                }
                else
                {
                    var key=(item.Path,item.Rect.Width,item.Rect.Height);
                    if(!_photos.TryGetValue(key,out var photo))
                    {
                        while(_photos.Count>0 && (_photos.Count>=4 ||
                            _photos.Keys.Sum(k=>(long)k.Item2*k.Item3)+(long)item.Rect.Width*item.Rect.Height>16_777_216))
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
