using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using FactoryType = Vortice.Direct2D1.FactoryType;
using Alpha = Vortice.DCommon.AlphaMode;
using Pixel = Vortice.DCommon.PixelFormat;

namespace BaiCut.Media.Windows;

// One worker owns the decoders, D3D context and every render target. No XAML,
// readback or PNG files on the per-frame path. Reuse the editor's scene layout.
internal sealed class ExportCanvas : IDisposable
{
    private readonly ID3D11Device _gpu;
    private readonly ID3D11DeviceContext _context;
    private readonly ID2D1Factory1 _factory;
    private readonly ID2D1Device _device;
    private readonly ID2D1DeviceContext _draw;
    private ID2D1Bitmap1? _target;
    private ID3D11Texture2D? _canvas;
    private readonly List<int> _lastVisible = [];
    private ClipText? _lastTitle;
    private CaptionCue? _lastCue;
    private double _lastPhase;
    public int ReusedFrames { get; private set; }
    private readonly EditSnapshot _edit;
    private readonly PreviewScene _scene;
    private readonly CaptureSize _size;
    private readonly FrameRect _bounds;
    private readonly List<int> _visible = [];
    private readonly Dictionary<int,ExportVideoPlane> _angles = [];
    private readonly List<int> _expired = [];
    private readonly HashSet<int> _copies = [];
    private readonly LayerClip[] _cards;
    private readonly IntervalIndex _cardIndex;
    private readonly List<int> _activeCards = [];
    private readonly IReadOnlyList<KeyboardWindow> _keys;
    private int _key;
    private PreviewRun? _run;
    private ExportVideoPlane? _base;
    private PointerEffect? _effect;
    private ID3D11Texture2D? _processed;
    private ID2D1Bitmap1? _image;
    private ID2D1Bitmap1? _ramp, _border;
    private FrameRect _decorated;
    private sealed record Tile(ID2D1Bitmap1 Bitmap,FrameRect Box,int Bytes);
    private readonly Dictionary<object,Tile> _tiles = [];
    private int _tileBytes;
    public ID3D11Texture2D Image { get; private set; } = null!;

    public ExportCanvas(ID3D11Device gpu, ID3D11DeviceContext context, EditSnapshot edit, PreviewScene scene,
        CaptureSize size,IReadOnlyList<KeyboardWindow> keys)
    {
        _gpu=gpu;
        _context=context;
        _size=size;
        _edit=edit;
        _scene=scene;
        _bounds=new(0,0,size.Width,size.Height);
        _keys=keys;
        _cards=edit.Layers.Where(x=>x.Card!=null && x.Opacity>0).ToArray();
        _cardIndex=new(_cards.Select(x=>new TimeSpan90(x.Start,x.Start+x.Length)));
        using var dxgi=gpu.QueryInterface<IDXGIDevice>();
        _factory=D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.MultiThreaded);
        try
        {
            _device=_factory.CreateDevice(dxgi);
            _draw=_device.CreateDeviceContext(DeviceContextOptions.None);
        }
        catch { Dispose(); throw; }
    }

    private ID2D1Bitmap1 Upload(byte[] bytes,FrameRect box,bool transparent=true)
    {
        if (bytes.Length!=checked(box.Width*box.Height*4)) throw new InvalidDataException("Invalid image size.");
        var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
        try
        {
            return _draw.CreateBitmap(new SizeI(box.Width,box.Height),pin.AddrOfPinnedObject(),(uint)box.Width*4,
                new BitmapProperties1(new Pixel(Format.B8G8R8A8_UNorm,transparent?Alpha.Premultiplied:Alpha.Ignore),96,96));
        }
        finally { pin.Free(); }
    }

    private Tile Cached(object key, Func<CaptionFrame> create)
    {
        if (_tiles.TryGetValue(key,out var hit)) return hit;
        var frame=create();
        while (_tiles.Count>0 && (_tiles.Count>=24 || _tileBytes+frame.Bgra.Length>32*1024*1024))
        {
            var victim=_tiles.First();
            _tiles.Remove(victim.Key);
            _tileBytes-=victim.Value.Bytes;
            victim.Value.Bitmap.Dispose();
        }
        var tile=new Tile(Upload(frame.Bgra,frame.Box),frame.Box,frame.Bgra.Length);
        _tileBytes+=tile.Bytes;
        return _tiles[key]=tile;
    }

    private void Paint(ID2D1Bitmap1 bitmap, FrameRect box, double opacity=1,VideoFraming? crop=null)
    {
        if (opacity<=0) return;
        var dest=new RawRectF(box.X,box.Y,box.X+box.Width,box.Y+box.Height);
        var area=(crop??VideoFraming.Default).Bounds;
        var dim=bitmap.Size;
        var src=new RawRectF((float)(area.Left*dim.Width),(float)(area.Top*dim.Height),
            (float)((1-area.Right)*dim.Width),(float)((1-area.Bottom)*dim.Height));
        _draw.DrawBitmap(bitmap,dest,(float)opacity,Vortice.Direct2D1.InterpolationMode.Linear,src,null);
    }

    private void MainPlane(PreviewRun run,FrameRect box)
    {
        if (ReferenceEquals(run,_run)) return;
        var size=new CaptureSize(box.Width,box.Height);
        if (_base==null || _base.Asset!=run.Source || _run?.Frame!=run.Frame)
        {
            _image?.Dispose(); _image=null;
            _processed?.Dispose(); _processed=null;
            _base?.Dispose(); _base=null;
            _base=new(_gpu,_context,_draw,run.Source,size);
        }
        _effect?.Release(); _effect=null;
        if (run.Controls!=null)
        {
            _processed??=ExportVideoPlane.Surface(_gpu,size);
            _image??=ExportVideoPlane.Bitmap(_draw,_processed);
            _effect=new PointerEffect();
            _effect.SetProperties(run.Controls);
            using var dxgi=_gpu.QueryInterface<IDXGIDevice>();
            _effect.InitializeDevice(dxgi);
        }
        _run=run;
        if (_bounds!=box && _ramp==null)
        {
            var colors=EditorMedia.Swatches[_scene.Look.Background];
            _ramp=Upload(EditorMedia.Ramp(_size.Width,_size.Height,colors.Start,colors.End),_bounds,false);
        }
        if (_scene.Look.Decorated && box!=_decorated)
        {
            var path=FrameDecoration.Get(_scene.Look,_size,box).GetAwaiter().GetResult().Path;
            _border?.Dispose(); _border=null;
            _border=Upload(PausedVideo.Pixels(path,_size.Width,_size.Height).GetAwaiter().GetResult(),_bounds);
            _decorated=box;
        }
    }

    private void ReadAngles(long tick, long mainTime, CancellationToken token)
    {
        _expired.Clear();
        foreach (var index in _angles.Keys)
            if (!_visible.Contains(index)) _expired.Add(index);
        foreach (var index in _expired)
            if (_angles.Remove(index,out var old)) old.Dispose();
        _copies.Clear();
        int streams=0;
        long pixels=0;
        foreach (var index in _visible)
        {
            var item=_scene.Items[index];
            if (item.Video is not { } video) continue;
            if (item.At(tick)==mainTime && string.Equals(item.Path,_base!.Asset.Path,StringComparison.OrdinalIgnoreCase))
            {
                _copies.Add(index);
                continue;
            }
            pixels+=(long)video.Width*video.Height;
            if (++streams>PreviewScene.MaxVideoLayers || pixels>3L*3840*2160)
                throw new NotSupportedException("Too many concurrent video planes.");
            if (!_angles.TryGetValue(index,out var plane))
            {
                var size=item.Clip.Framing is {Zoom:>100}
                    ? new CaptureSize(video.Width,video.Height) : new CaptureSize(item.Rect.Width,item.Rect.Height);
                _angles[index]=plane=new(_gpu,_context,_draw,video,size);
            }
            plane.Read(item.At(tick),token);
        }
    }

    private bool AnglesUnchanged(long tick)
    {
        if (!CollectionsMarshal.AsSpan(_visible).SequenceEqual(CollectionsMarshal.AsSpan(_lastVisible))) return false;
        foreach (int index in _visible)
        {
            var item=_scene.Items[index];
            if (item.Clip.Animation!=null) return false;
            if (item.Video==null || _copies.Contains(index)) continue;
            if (!_angles.TryGetValue(index,out var plane) || !plane.Holds(item.At(tick))) return false;
        }
        return true;
    }

    public void Render(PreviewRun run, long tick, CancellationToken token)
    {
        var box=run.Frame??_bounds;
        long local=tick-run.From;
        _scene.Visible.Query(tick,tick+1,_visible);
        var title=_edit.Clips[_edit.Find(tick)].Caption;
        var cue=_edit.Dialogue.Visible?_edit.Dialogue.At(tick):null;
        double phase=1;
        if (cue!=null)
        {
            var (steps,delta)=CaptionRenderer.Timing(cue,_edit.Dialogue.Style);
            phase=ExportGrid.Phase(tick-cue.Start,steps,delta);
        }

        // Static-frame reuse, as in DogSC. Every visible source and all timed
        // typography must still agree. Never guess across a cut or an effect.
        if (ReferenceEquals(run,_run) && _effect==null && _cards.Length==0 && _keys.Count==0 &&
            title==_lastTitle && ReferenceEquals(cue,_lastCue) && phase==_lastPhase &&
            _base!.Holds(run.SourceStart+local) && AnglesUnchanged(tick))
        {
            ++ReusedFrames;
            return;
        }
        _lastTitle=title;
        _lastCue=cue;
        _lastPhase=phase;
        _lastVisible.Clear();
        _lastVisible.AddRange(_visible);
        MainPlane(run,box);
        _base!.Read(run.SourceStart+local,token);
        ReadAngles(tick,run.SourceStart+local,token);
        if (_effect!=null) _effect.Render(_base.Image,_processed!,run.EffectTime+local);
        if (box==_bounds && _border==null && _visible.Count==0 && _cards.Length==0 &&
            _keys.Count==0 && title==null && cue==null)
        {
            Image=_effect==null?_base.Image:_processed!;
            return;
        }
        Image=_canvas??=ExportVideoPlane.Surface(_gpu,_size);
        _target??=ExportVideoPlane.Bitmap(_draw,Image,true);
        _draw.Target=_target;
        _draw.BeginDraw();
        try
        {
            if (box!=_bounds) Paint(_ramp!,_bounds);
            Paint(_effect==null?_base.Picture:_image!,box);
            if (_border!=null) Paint(_border,_bounds);
            foreach (var index in _visible)
            {
                var item=_scene.Items[index];
                if (item.Video!=null)
                {
                    Paint(_copies.Contains(index)?_base.Picture:_angles[index].Picture,
                        item.Rect,item.Clip.Opacity/100d,item.Clip.Framing);
                    continue;
                }
                var tile=Cached((item.Path,item.Rect.Width,item.Rect.Height),()=>new CaptionFrame(item.Rect,
                    PausedVideo.Pixels(item.Path,item.Rect.Width,item.Rect.Height).GetAwaiter().GetResult()));
                if (item.Clip.Animation is { } motion)
                {
                    var pose=motion.At(item.Clip,tick,_size,item.Rect);
                    Paint(tile.Bitmap,pose.Box,pose.Opacity);
                }
                else Paint(tile.Bitmap,item.Rect,item.Clip.Opacity/100d);
            }
            Typography(tick);
        }
        finally
        {
            var result=_draw.EndDraw();
            _draw.Target=null;
            result.CheckError();
        }
    }

    private void Typography(long tick)
    {
        if (_lastTitle is { } title)
        {
            var tile=Cached(title,()=>CaptionRenderer.Draw(title,_size));
            Paint(tile.Bitmap,tile.Box);
        }
        _cardIndex.Query(tick,tick+1,_activeCards);
        foreach (var i in _activeCards)
        {
            var item=_cards[i];
            int target=Math.Max(600,_size.Width*item.Scale/100);
            var tile=Cached((item.Card!,target),()=>CaptionRenderer.DrawCard(item.Card!,target));
            var pose=CaptionRenderer.CardPose(item,tick,_size);
            Paint(tile.Bitmap,pose.Box,pose.Opacity);
        }
        if (_lastCue is { } cue)
        {
            var style=_edit.Dialogue.Style;
            double phase=_lastPhase;
            var text=style.Motion==SubtitleMotion.Type?CaptionRenderer.Reveal(cue,phase):cue;
            var tile=Cached((text.Text,text.Secondary),()=>CaptionRenderer.DrawDialogue(text,style,_size));
            var pose=CaptionRenderer.Pose(tile.Box,style,phase);
            Paint(tile.Bitmap,pose.Box,pose.Opacity);
        }
        while (_key<_keys.Count && _keys[_key].End<=tick) _key++;
        if (_key>=_keys.Count || _keys[_key].Start>tick) return;
        var win=_keys[_key];
        var look=_edit.Keys;
        var pill=Cached(win.Activity,()=>
        {
            var (mods,key)=KeyboardHintTrack.Labels(win.Activity);
            var frame=KeyboardHintRenderer.DrawPill(mods,key,look,_size);
            var b=frame.Bgra;
            for(int i=0;i<b.Length;i+=4)
                for(int color=0;color<3;color++)b[i+color]=(byte)((b[i+color]*b[i+3]+127)/255);
            return frame;
        });
        bool caption=_edit.Dialogue.Visible && _edit.Dialogue.Cues.Any(c=>c.Start<win.End && c.End>win.Start);
        int x=(int)Math.Max(8,_size.Width*.96-pill.Box.Width);
        int y=(int)Math.Max(8,_size.Height*(caption?.81:.95)-pill.Box.Height);
        Paint(pill.Bitmap,pill.Box with { X=x,Y=y },look.Opacity/100d);
    }

    public void Dispose()
    {
        foreach(var tile in _tiles.Values) tile.Bitmap.Dispose();
        foreach(var angle in _angles.Values) angle.Dispose();
        _border?.Dispose(); _ramp?.Dispose();
        _base?.Dispose(); _effect?.Release();
        _image?.Dispose(); _processed?.Dispose();
        _target?.Dispose(); _canvas?.Dispose();
        _draw?.Dispose(); _device?.Dispose(); _factory.Dispose();
    }
}
