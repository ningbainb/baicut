using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace BaiCut.Media.Windows;

// Immutable geometry captured on the UI thread. Never call MediaClip from the
// seek worker. Timeline, source and independent layer clocks are distinct.
public sealed class PreviewScene
{
    internal sealed record Item(LayerClip Clip,FrameRect Rect,string Path,VideoAsset? Video,long Duration,int Plane)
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
        Dictionary<VideoPlaneKey,int> planes=[];
        foreach(var clip in LayerLanes.PlaybackRuns(state.Layers))
        {
            if(clip.AudioOnly || clip.Card!=null || clip.Opacity==0)continue;
            var track=tracks[clip.MediaId];
            if(!sources.TryGetValue(clip.MediaId,out var video))
                sources[clip.MediaId]=video=track.PreviewAsset(clip.MediaId);
            var rect=track.Frame(clip,size);
            if(clip.Portrait is {} style && video!=null)
            {
                // Keep the plane at the largest required sampling density during zoom.
                var f=style.Layout(clip,size.Width,size.Height,video.Width,video.Height,style.DuringZoom>100?2:1);
                int Pixels(double wanted,int bound)=>Math.Min(bound,Math.Max(2,((int)Math.Ceiling(wanted)+1)&~1));
                rect=style.Moves?.Length>0?new(0,0,video.Width,video.Height):new(0,0,Pixels(f.Width/Math.Abs(f.USize),video.Width),Pixels(f.Height/f.VSize,video.Height));
            }
            int plane=-1;
            if(video!=null)
            {
                var key=VideoPlaneKey.From(track.Source,clip,rect);
                if(!planes.TryGetValue(key,out plane)) planes[key]=plane=planes.Count;
            }
            items.Add(new(clip,rect,track.Source,video,track.Duration,plane));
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
        Span<int> planes=stackalloc int[MaxVideoLayers];
        foreach(int index in _check)
        {
            var item=Items[index];
            if(item.Video is not { } video || planes[..count].Contains(item.Plane))continue;
            if(count==MaxVideoLayers || (pixels+=(long)video.Width*video.Height)>3L*3840*2160 ||
                !PausedVideo.Supports(video))return false;
            planes[count++]=item.Plane;
        }
        return true;
    }
}

public sealed partial class PausedVideo
{
    private OverlayBatch? _draw;
    private ID3D11Texture2D? _processed;
    private ID3D11ShaderResourceView? _gradient,_decoration;
    private FrameRect? _decoratedFrame;
    private readonly Dictionary<(string, int, int),ID3D11ShaderResourceView> _photos=[];
    private readonly LayerPlane?[] _overlays=new LayerPlane?[PreviewScene.MaxVideoLayers];
    private readonly List<int> _active=[];
    private int[] _slotsForItem=[];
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
        private DecodeBuffer? _data;
        private byte[]? _scratch;
        private int _pitch,_rows;
        private bool _hd,_full;
        internal ID3D11Texture2D Image=>_rgb!;
        internal PlanarLayer? Planar {get;private set;}
        private bool _tryPlanar=asset.Width<=width*6 && asset.Height<=height*6;
        internal bool Fits(PreviewScene.Item item)=>asset.Id==item.Video?.Id &&
            width==item.Rect.Width && height==item.Rect.Height;
        internal bool Park()
        {
            if(_avc==null || (long)asset.Width*asset.Height>1920*1080 || !_avc.Park())return false;
            _data?.Dispose();_data=null;_scratch=null;
            return true;
        }
        private void ReleaseReader()
        {
            _avc?.Dispose();_avc=null;
            _frames?.Dispose();_frames=null;
            _data?.Dispose();_data=null;_scratch=null;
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
                DecodeBuffer.Require(ref _data,length).CopyFrom(bytes,length);
                _pitch=pitch;_rows=rows;_hd=_frames.Hd;_full=_frames.FullRange;
            });
        }

        internal void Convert(PausedVideo owner)
        {
            if(_tryPlanar && _rows==asset.Height)
            {
                Planar??=PlanarLayer.TryCreate(owner._gpu,new(asset.Width,asset.Height));
                if (Planar!=null)
                {
                    Planar.Upload(owner._context,_data!,_pitch,_hd,_full);
                    return;
                }
            }
            Planar?.Dispose();Planar=null;_tryPlanar=false;
            if(_buffer==null || _buffer.Description.Height!=_rows)
            {
                _processor?.Dispose();_buffer?.Dispose();_rgb?.Dispose();
                _buffer=owner.Texture((uint)asset.Width,(uint)_rows,Format.NV12,BindFlags.Decoder);
                _rgb=owner.Texture((uint)width,(uint)height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
                _processor=new Nv12Converter(owner._gpu,owner._context,(uint)asset.Width,(uint)_rows,(uint)Math.Clamp(asset.Fps,1,120),
                    new(width,height),new FrameRect(0,0,asset.Width,asset.Height),Space(_hd,_full));
            }
            owner._context.UpdateSubresource(_buffer,0,null,_data!.Address,(uint)_pitch,0);
            GC.KeepAlive(_data);
            _processor!.Convert(_buffer,_rgb!);
        }
        public void Dispose()
        {
            Planar?.Dispose();_processor?.Dispose();_buffer?.Dispose();_rgb?.Dispose();ReleaseReader();
        }
    }

    private void StartLayers(PreviewScene scene,PreviewRun run,long tick,Func<bool> cancelled)
    {
        scene.Visible.Query(tick,tick+1,_active);
        if (_slotsForItem.Length<scene.Items.Length) _slotsForItem=new int[scene.Items.Length];
        Span<int> planes=stackalloc int[PreviewScene.MaxVideoLayers];
        foreach(int index in _active)
        {
            var item=scene.Items[index];
            if(item.Video==null)continue;
            if(item.At(tick)==tick-run.From+run.SourceStart &&
                string.Equals(item.Path,run.Source.Path,StringComparison.OrdinalIgnoreCase))
            {
                // Copying a cut as an inset does not need a second 4K decoder.
                _slotsForItem[index]=-1;
                continue;
            }
            int existing=planes[.._tasks].IndexOf(item.Plane);
            if(existing>=0){_slotsForItem[index]=existing;continue;}
            int slot=_tasks;
            planes[slot]=item.Plane;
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
            _slotsForItem[index]=slot;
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

    private CanvasLook? _currentBackdrop;
    private bool Composite(PreviewScene scene,PreviewRun run,long tick,ID3D11Texture2D? primary,Func<bool> cancelled)
    {
        int w=_size.Width,h=_size.Height;
        var bounds=new FrameRect(0,0,w,h);
        var rect=run.Frame??bounds;
        var look=run.Layout??scene.Look;
        if(_currentBackdrop!=look)
        {
            _currentBackdrop=look;_gradient?.Dispose();_gradient=null;
            _decoration?.Dispose();_decoration=null;_decoratedFrame=default;
        }
        if(rect!=bounds && _gradient==null)
        {
            var colors=EditorMedia.Swatches[look.Background];
            _gradient=OverlayBatch.Upload(_gpu,_context,EditorMedia.Ramp(w,h,colors.Start,colors.End),bounds);
        }
        if(look.Decorated && _decoratedFrame!=rect)
        {
            var path=FrameDecoration.Get(look,_size,rect).GetAwaiter().GetResult().Path;
            _decoration?.Dispose();_decoration=null;
            _decoration=OverlayBatch.Upload(_gpu,_context,Pixels(path,w,h).GetAwaiter().GetResult(),bounds);
            _decoratedFrame=rect;
        }
        if(!ConvertLayers(cancelled))return false;
        if(primary==null && _decoration==null && _active.Count==0)return !cancelled();
        _draw??=new OverlayBatch(_gpu);
        _draw.Begin(_back);
        if(rect!=bounds)_draw.Paint(_gradient!,bounds,opaque:true);
        if(primary!=null)
        {
            using var view=_gpu.CreateShaderResourceView(primary);
            _draw.Paint(view,rect,opaque:true);
        }
        if(_decoration!=null)_draw.Paint(_decoration,bounds);
        double? zoom=null;
        foreach(int index in _active)
        {
            var item=scene.Items[index];
            if(item.Video!=null)
            {
                int slot=_slotsForItem[index];
                if(item.Clip.Portrait!=null)zoom??=run.ZoomAt(tick);
                if(slot>=0 && _overlays[slot]!.Planar is { } planar)
                {
                    _draw.Video(_context,planar.Luma,item,_size,zoom??1,planar,tick:tick);
                    continue;
                }
                using var view=_gpu.CreateShaderResourceView(slot<0?_picture:_overlays[slot]!.Image);
                _draw.Video(_context,view,item,_size,zoom??1,tick:tick);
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
                    _photos[key]=photo=OverlayBatch.Upload(_gpu,_context,pixels,item.Rect);
                }
                if(item.Clip.Animation is { } motion)
                {
                    var pose=motion.At(item.Clip,tick,_size,item.Rect);
                    _draw.Paint(photo,pose.Box,pose.Opacity);
                }
                else _draw.Paint(photo,item.Rect,item.Clip.Opacity/100d);
            }
        }
        _draw.Submit(_context);
        return !cancelled();
    }

    private void ReleaseComposite()
    {
        foreach(var plane in _overlays)plane?.Dispose();
        _processed?.Dispose();
        ReleaseImages();
    }

    private void ReleaseImages()
    {
        foreach(var image in _photos.Values)image.Dispose();
        _photos.Clear();
        _gradient?.Dispose();_gradient=null;
        _decoration?.Dispose();_decoration=null;
        _decoratedFrame=null;
        _draw?.Dispose();_draw=null;
    }
}
