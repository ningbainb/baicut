using System.Diagnostics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;

namespace BaiCut.Media.Windows;

// One worker owns the decoders, D3D context and every render target. No XAML,
// readback or PNG files on the per-frame path. Reuse the editor's scene layout.
internal sealed class ExportCanvas : IDisposable
{
    private readonly ID3D11Device _gpu;
    internal bool Recording { get; set; }
    private readonly bool _shared;
    internal string? MainDecode=>_base?.DecodePath;
    internal int MainPreroll=>_base?.Preroll??0;
    private readonly ID3D11DeviceContext _context;
    private OverlayBatch? _draw;
    private TitleBatch? _titles;
    private ID3D11Texture2D? _canvas;
    private readonly List<int> _lastVisible = [];
    private ClipText? _lastTitle;
    private CaptionCue? _lastCue;
    private double _lastPhase;
    private readonly bool _measure=EditorMedia.ExportTrace!=null;
    internal long MainTicks {get;private set;}
    internal long InsetTicks {get;private set;}
    internal long BatchTicks {get;private set;}
    internal long SubmitTicks {get;private set;}
    public int ReusedFrames { get; private set; }
    public int DirectOverlays { get; private set; }
    public int SharedAngles { get; private set; }
    public int NativeFrames { get; private set; }
    public int PlanarDraws {get;private set;}
    public int BufferedAngles {get;private set;}
    public int ReboundAngles {get;private set;}
    private readonly OverlayHistory[] _history;
    private int _historyIndex;
    private InsetFrames? _ring;
    private readonly EditSnapshot _edit;
    private readonly PreviewScene _scene;
    private readonly CaptureSize _size;
    private readonly FrameRect _bounds;
    private readonly List<int> _visible = [];
    private readonly Dictionary<int,ExportVideoPlane> _angles = [];
    private readonly List<int> _expired = [];
    private readonly HashSet<int> _copies = [];
    private readonly HashSet<int> _needed = [];
    private readonly LayerClip[] _cards;
    private readonly IntervalIndex _cardIndex;
    private readonly List<int> _activeCards = [];
    private readonly IReadOnlyList<KeyboardWindow> _keys;
    private int _key;
    private PreviewRun? _run;
    private ExportVideoPlane? _base;
    private PointerEffect? _effect;
    private ID3D11Texture2D? _processed;
    private ID3D11ShaderResourceView? _image;
    private ID3D11ShaderResourceView? _ramp, _border;
    private FrameRect _decorated;
    private sealed record Tile(ID3D11ShaderResourceView Bitmap,FrameRect Box,int Bytes);
    private readonly Dictionary<object,Tile> _tiles = [];
    private int _tileBytes;
    public ID3D11Texture2D Image { get; private set; } = null!;

    public ExportCanvas(ID3D11Device gpu, ID3D11DeviceContext context, EditSnapshot edit, PreviewScene scene,
        CaptureSize size,IReadOnlyList<KeyboardWindow> keys,int fps)
    {
        _gpu=gpu;
        try { _shared=Environment.ProcessorCount>=12 && gpu.CheckFeatureOptions2().UnifiedMemoryArchitecture; }
        catch(SharpGen.Runtime.SharpGenException) { _shared=false; }
        _context=context;
        _size=size;
        _edit=edit;
        _scene=scene;
        _bounds=new(0,0,size.Width,size.Height);
        _keys=keys;
        _history=OverlayHistory.Plan(scene.Items.Select((item,i)=>(item,i))
            .Where(p=>p.item.Video!=null)
            .Select(p=>new OverlaySpan(p.i,p.item.Path,p.item.Clip.Start,
                p.item.Clip.Start+Math.Min(p.item.Clip.Length,p.item.Duration-p.item.Clip.Offset),
                p.item.Clip.Offset,p.item.Video!.Width,p.item.Video.Height)),fps);
        _cards=edit.Layers.Where(x=>x.Card!=null && x.Opacity>0).ToArray();
        _cardIndex=new(_cards.Select(x=>new TimeSpan90(x.Start,x.Start+x.Length)));
    }

    private ID3D11ShaderResourceView Upload(byte[] bytes,FrameRect box) =>
        OverlayBatch.Upload(_gpu,_context,bytes,box);

    private Tile Cached(object key, Func<CaptionFrame> create)
    {
        if (_tiles.TryGetValue(key,out var hit)) return hit;
        var frame=create();
        while (_tiles.Count>0 && (_tiles.Count>=(_keys.Count>0?54:24) || _tileBytes+frame.Bgra.Length>32*1024*1024))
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

    private CanvasLook? _painted;
    private void MainPlane(PreviewRun run,FrameRect box)
    {
        if (ReferenceEquals(run,_run)) return;
        var size=new CaptureSize(box.Width,box.Height);
        if (_base==null || _base.Asset!=run.Source || _run?.Frame!=run.Frame)
        {
            _image?.Dispose(); _image=null;
            _processed?.Dispose(); _processed=null;
            _base?.Dispose(); _base=null;
            _base=new(_gpu,_context,run.Source,size);
        }
        _effect?.Release(); _effect=null;
        if (run.Controls!=null)
        {
            _processed??=ExportVideoPlane.Surface(_gpu,size);
            _image??=_gpu.CreateShaderResourceView(_processed);
            _effect=new PointerEffect();
            _effect.SetProperties(run.Controls);
            using var dxgi=_gpu.QueryInterface<IDXGIDevice>();
            _effect.InitializeDevice(dxgi);
        }
        _run=run;
        var style=run.Layout??_scene.Look;
        if(_painted!=style)
        {
            _painted=style;
            _ramp?.Dispose();_ramp=null;_border?.Dispose();_border=null;_decorated=default;
        }
        if (_bounds!=box && _ramp==null)
        {
            var colors=EditorMedia.Swatches[style.Background];
            _ramp=Upload(EditorMedia.Ramp(_size.Width,_size.Height,colors.Start,colors.End),_bounds);
        }
        if (style.Decorated && box!=_decorated)
        {
            var path=FrameDecoration.Get(style,_size,box).GetAwaiter().GetResult().Path;
            _border?.Dispose(); _border=null;
            _border=Upload(PausedVideo.Pixels(path,_size.Width,_size.Height).GetAwaiter().GetResult(),_bounds);
            _decorated=box;
        }
    }

    private static CaptureSize InsetSize(PreviewScene.Item item,VideoAsset video) =>
        item.Clip.Portrait==null && item.Clip.Framing is {Zoom:>100}
            ? new(video.Width,video.Height) : new(item.Rect.Width,item.Rect.Height);

    private void ReadAngles(long tick, long mainTime, CancellationToken token)
    {
        while(_historyIndex<_history.Length && tick>=_history[_historyIndex].End)
        {
            _ring?.Dispose();_ring=null;_historyIndex++;
        }
        int ahead=-1,behind=-1;
        if(_historyIndex<_history.Length && tick>=_history[_historyIndex].Start)
        {
            var pair=_history[_historyIndex];
            _ring??=new InsetFrames(_gpu,_context,pair.Slots);
            ahead=pair.From;
            behind=pair.To;
        }
        _copies.Clear();
        _needed.Clear();
        foreach (int index in _visible)
        {
            var item=_scene.Items[index];
            if(item.Video==null) continue;
            if (item.At(tick)==mainTime && string.Equals(item.Path,_base!.Asset.Path,StringComparison.OrdinalIgnoreCase))
                _copies.Add(index);
            else if(!_needed.Add(item.Plane)) ++SharedAngles;
        }
        _expired.Clear();
        foreach (int plane in _angles.Keys)
            if (!_needed.Contains(plane)) _expired.Add(plane);
        // Reuse a matching reader at this exact cut, before constructing new
        // planes. No retained pool across gaps and no extra decode session.
        foreach(int key in _expired)
        {
            if(!_angles.Remove(key,out var old))continue;
            int next=-1;
            foreach(int index in _visible)
            {
                var item=_scene.Items[index];
                if(item.Video is not { } video || !_needed.Contains(item.Plane) ||
                   _angles.ContainsKey(item.Plane) || !old.Rebind(video,InsetSize(item,video)))continue;
                next=item.Plane;
                break;
            }
            if(next<0)old.Dispose();
            else {_angles.Add(next,old);ReboundAngles++;}
        }
        long pixels=0;
        if (_needed.Count>PreviewScene.MaxVideoLayers)
            throw new NotSupportedException("Too many concurrent video planes.");
        foreach (int index in _visible)
        {
            var item=_scene.Items[index];
            if (item.Video is not { } video || _copies.Contains(index) || !_needed.Remove(item.Plane)) continue;
            pixels+=(long)video.Width*video.Height;
            if (pixels>3L*3840*2160) throw new NotSupportedException("Too many concurrent video pixels.");
            if (!_angles.TryGetValue(item.Plane,out var plane))
                _angles[item.Plane]=plane=new(_gpu,_context,video,InsetSize(item,video),inset:true);
            long time=item.At(tick);
            if(index==behind && plane.TryHistory(time,_ring!)){BufferedAngles++;continue;}
            plane.Read(time,token,store:index==ahead?_ring:null);
        }
    }

    private bool AnglesUnchanged(long tick)
    {
        if (!CollectionsMarshal.AsSpan(_visible).SequenceEqual(CollectionsMarshal.AsSpan(_lastVisible))) return false;
        foreach (int index in _visible)
        {
            var item=_scene.Items[index];
            if (item.Clip.Animation!=null||item.Clip.Portrait?.Moves?.Length>0) return false;
            if (item.Video==null || _copies.Contains(index)) continue;
            if (!_angles.TryGetValue(item.Plane,out var plane) || !plane.Holds(item.At(tick))) return false;
        }
        return true;
    }

    public bool Render(PreviewRun run,long tick,long? nextSource,Func<IMFSample> target,CancellationToken token)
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
            return false;
        }
        _lastTitle=title;
        _lastCue=cue;
        _lastPhase=phase;
        _lastVisible.Clear();
        _lastVisible.AddRange(_visible);
        MainPlane(run,box);
        bool clean=box==_bounds && _border==null && _visible.Count==0 && title==null && cue==null;
        if(clean && _cards.Length>0)
        {
            _cardIndex.Query(tick,tick+1,_activeCards);
            clean=_activeCards.Count==0;
        }
        while (_key<_keys.Count && _keys[_key].End<=tick) _key++;
        if (_key<_keys.Count && _keys[_key].Start<=tick) clean=false;
        long a=_measure?Stopwatch.GetTimestamp():0;
        bool protect=Recording && _shared && (long)run.Source.Width*run.Source.Height>2560*1440;
        _base!.Read(run.SourceStart+local,token,clean && _effect==null?target():null,nextSource,protect:protect);
        long b=_measure?Stopwatch.GetTimestamp():0;
        ReadAngles(tick,run.SourceStart+local,token);
        if(_measure){MainTicks+=b-a;InsetTicks+=Stopwatch.GetTimestamp()-b;}
        if (_base.Copied){++NativeFrames;return true;}
        if (_effect!=null) _effect.Render(_base.Image,_processed!,run.EffectTime+local);
        if (clean)
        {
            Image=_effect==null?_base.Image:_processed!;
            return false;
        }
        // When this main image will never be sampled again, add overlays on
        // its BGRA surface. A 4K copy otherwise costs 31.6 MiB plus a full pass.
        bool direct=box==_bounds && (_effect!=null || _base.CanOverlay(nextSource,_copies.Count!=0));
        if (direct)
        {
            ++DirectOverlays;
            Image=_effect==null?_base.Image:_processed!;
        }
        else Image=_canvas??=ExportVideoPlane.Surface(_gpu,_size);
        long batch=_measure?Stopwatch.GetTimestamp():0;
        _draw??=new OverlayBatch(_gpu);
        _draw.Begin(Image);
        if (box!=_bounds) _draw!.Paint(_ramp!,_bounds,opaque:true);
        if (!direct) _draw!.Paint(_effect==null?_base.Picture:_image!,box,opaque:true);
        if (_border!=null) _draw!.Paint(_border,_bounds);
        double? zoom=null;
        foreach (var index in _visible)
        {
            var item=_scene.Items[index];
            if (item.Video!=null)
            {
                var layer=_copies.Contains(index)?_base:_angles[item.Plane];
                if (layer.Planar!=null) ++PlanarDraws;
                if(item.Clip.Portrait!=null)zoom??=run.ZoomAt(tick);
                _draw!.Video(_context,layer.Planar?.Luma??layer.Picture,item,_size,zoom??1,layer.Planar,layer.PresentationTime,tick);
                continue;
            }
            var tile=Cached((item.Path,item.Rect.Width,item.Rect.Height),()=>new CaptionFrame(item.Rect,
                PausedVideo.Pixels(item.Path,item.Rect.Width,item.Rect.Height).GetAwaiter().GetResult()));
            if (item.Clip.Animation is { } motion)
            {
                var pose=motion.At(item.Clip,tick,_size,item.Rect);
                _draw!.Paint(tile.Bitmap,pose.Box,pose.Opacity);
            }
            else _draw!.Paint(tile.Bitmap,item.Rect,item.Clip.Opacity/100d);
        }
        Typography(tick);
        long submit=_measure?Stopwatch.GetTimestamp():0;
        _draw.Submit(_context);
        if(_measure){BatchTicks+=submit-batch;SubmitTicks+=Stopwatch.GetTimestamp()-submit;}
        return false;
    }

    private void Typography(long tick)
    {
        if (_lastTitle is { } title)
        {
            var tile=Cached(title,()=>CaptionRenderer.Draw(title,_size));
            _draw!.Paint(tile.Bitmap,tile.Box);
        }
        _cardIndex.Query(tick,tick+1,_activeCards);
        foreach (var i in _activeCards)
        {
            var item=_cards[i];
            if(item.Card?.Art!=null)
            {
                (_titles??=new()).Paint(_gpu,_context,_draw!,item,tick,_size);
                continue;
            }
            int target=Math.Max(600,_size.Width*item.Scale/100);
            var tile=Cached((item.Card!,target),()=>CaptionRenderer.DrawCard(item.Card!,target));
            var pose=CaptionRenderer.CardPose(item,tick,_size);
            _draw!.Paint(tile.Bitmap,pose.Box,pose.Opacity);
        }
        if (_lastCue is { } cue)
        {
            var style=_edit.Dialogue.Style;
            double phase=_lastPhase;
            var text=style.Motion==SubtitleMotion.Type?CaptionRenderer.Reveal(cue,phase):cue;
            var tile=Cached((text.Text,text.Secondary),()=>CaptionRenderer.DrawDialogue(text,style,_size));
            var pose=CaptionRenderer.Pose(tile.Box,style,phase);
            _draw!.Paint(tile.Bitmap,pose.Box,pose.Opacity);
        }
        if (_key>=_keys.Count || _keys[_key].Start>tick) return;
        if(KeyboardHintTrack.Evaluate(_keys[_key],tick) is not {} hint)return;
        var look=_edit.Keys;
        var pill=Cached((hint.Activity,hint.TypingPose),()=>KeyboardHintRenderer.DrawPill(hint.Activity,look,_size,hint.TypingPose,true));
        var box=KeyboardHintTrack.Placement(_size,pill.Box.Width,pill.Box.Height,hint.Visibility);
        _draw!.Paint(pill.Bitmap,box,hint.Visibility*look.Opacity/100d);
    }

    public void Dispose()
    {
        _ring?.Dispose();
        foreach(var tile in _tiles.Values) tile.Bitmap.Dispose();
        foreach(var angle in _angles.Values) angle.Dispose();
        _border?.Dispose(); _ramp?.Dispose();
        _base?.Dispose(); _effect?.Release();
        _image?.Dispose(); _processed?.Dispose();
        _canvas?.Dispose();
        _titles?.Dispose();_draw?.Dispose();
    }
}
