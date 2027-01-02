using System.Diagnostics;
using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Collections;

namespace BaiCut.Media.Windows;

// Single-source UHD. Audio, when present, is a separate PCM stream. Keep decoding, colour conversion, optics and
// presentation on the same device. The UI never waits for a packet or fence.
public sealed class GpuPlayback : IDisposable
{
    private readonly PausedVideo _surface;
    private readonly VideoSeekReader _reader;
    private readonly object _gate=new();
    private readonly AutoResetEvent _wake=new(false);
    private readonly CancellationTokenSource _stop=new();
    private readonly long _period;
    private readonly PlaybackRuns? _map;
    private readonly PreviewRun[]? _runs;
    private int _activeRun=-1;
    private long ProgrammeEnd=>_map?.End??_reader.MovieEnd;
    public bool Edited=>_map!=null;
    public bool CanSeekDirect(long programme)=>_map!=null&&
        _reader.NearKeyframe(_map.At(Math.Clamp(EditSession.Time(programme).Ticks,0,_map.End-1)).Source);
#if BAICUT_DIAGNOSTICS
    public long LastPresent=>Volatile.Read(ref _lastPresent);
    private long _lastPresent;
    public long LastFrame=>Volatile.Read(ref _lastFrame);
    private long _lastFrame=-1;
#endif
    private long _start,_origin,_end;
    private double _rate=1;
    private int _generation;
    private bool _playing,_loop,_closed;
    private bool _seeking;
    public Guid AssetId=>_reader.Source.Id;
    public TimeSpan Duration=>TimeSpan.FromTicks(ProgrammeEnd);
    public nint Chain=>_surface.SwapChain;
    public event Action? Ended,SeekCompleted;
    public event Action<string>? Failed;

    public static GpuPlayback Open(VideoAsset source,IPropertySet? controls,bool pairedAudio=false,PreviewRun[]? runs=null,long duration=0)
    {
        if((source.HasAudio&&!pairedAudio) || source.Width*(long)source.Height<=2560*1440 || source.Fps is <1 or >120 ||
            !VideoSeekReader.Available || !LocalFrames.CanRead(source))
            throw new NotSupportedException("Use the system player.");
        if(runs!=null&&runs.Any(r=>r.Source!=source||r.Frame!=null||r.Layout!=null))
            throw new NotSupportedException("Use the compositor for multi-source or decorated cuts.");
        return new(source,controls,runs,duration);
    }

    private GpuPlayback(VideoAsset asset,IPropertySet? controls,PreviewRun[]? runs,long duration)
    {
        if(runs!=null)
        {
            _runs=runs;
            _map=new PlaybackRuns(duration,runs.Select(r=>(r.From,r.SourceStart)).ToArray());
        }
        _surface=new(new CaptureSize(asset.Width,asset.Height));
        try
        {
            _reader=_surface.OpenMovie(asset,controls);
            _end=Draw(0,null);
            _period=_map==null?_end:(long)Math.Round(TimeSpan.TicksPerSecond/asset.Fps);
            _surface.ShowMovie();
            new Thread(Decode){IsBackground=true,Name="BaiCut UHD"}.Start();
        }
        catch{_surface.Dispose();_wake.Dispose();_stop.Dispose();throw;}
    }

    public void Resize(double width,double height)
    {
        lock(_gate)if(!_closed)_surface.Resize(width,height);
    }
    public bool Playing {get{lock(_gate)return _playing;}}
    public bool Loop {set{lock(_gate)_loop=value;}}
    public double Rate
    {
        set
        {
            if(!double.IsFinite(value)||value<=0)throw new ArgumentOutOfRangeException(nameof(value));
            lock(_gate)
            {
                if(_closed||_rate==value)return;
                _start=Now();
                if(_origin!=0)_origin=Stopwatch.GetTimestamp();
                _rate=value;
                _wake.Set();
            }
        }
    }

    private long Now()=>_origin==0?_start:Math.Min(ProgrammeEnd,
        _start+(long)(Stopwatch.GetElapsedTime(_origin).Ticks*_rate));

    public TimeSpan Position
    {
        get{lock(_gate)return TimeSpan.FromTicks(Now());}
        set
        {
            lock(_gate)
            {
                if(_closed)return;
                if(_generation==0&&!_playing&&value.Ticks==0&&_start==0)return;
                _start=Math.Clamp(value.Ticks,0,ProgrammeEnd-1);
                _origin=0;
                _generation++;
                _seeking=true;
                _wake.Set();
            }
        }
    }

    // Audio owns wall time. Ignore tiny quantization differences so an
    // occasional UI clock sample cannot add jitter to the high-res pacer.
    public void Synchronize(TimeSpan sound)
    {
        lock(_gate)
        {
            if(!_playing||_closed||_seeking||_origin==0)return;
            long delta=sound.Ticks-Now();
            if(Math.Abs(delta)<90000)return;
            long at=Math.Clamp(sound.Ticks,0,ProgrammeEnd-1);
            if(delta< -500000 || delta>1500000)
            {
                _start=at;_origin=0;_seeking=true;_generation++;
            }
            else
            {
                _start=at;_origin=Stopwatch.GetTimestamp();
            }
            _wake.Set();
        }
    }

    public void Play()
    {
        lock(_gate)
        {
            if(_closed||_playing)return;
            _playing=true;
            if(!_seeking)_origin=Stopwatch.GetTimestamp();
            _wake.Set();
        }
    }

    public void Pause()
    {
        lock(_gate)
        {
            if(_closed||!_playing)return;
            _start=Now();_origin=0;_playing=false;
            _wake.Set();
        }
    }

    // An edit boundary can cut through a frame. Align on the source clock,
    // then clip its presentation interval at the next programme boundary.
    private long Align(long tick)=>_map==null?_reader.Align(tick):tick;

    private long Draw(long tick,Func<bool>? stale)
    {
        if(_map==null)return _surface.DrawMovie(tick,_stop.Token,stale);
        var point=_map.At(tick);
        var run=_runs![point.Run];
        if(_activeRun!=point.Run)
        {
            _surface.MovieEffects(run);
            _activeRun=point.Run;
        }
        if(point.Source>_reader.MovieEnd+112)throw new InvalidDataException("Cut past end of video.");
        long sample=_reader.Align(Math.Min(point.Source,_reader.MovieEnd-1));
        long fx=EditSession.Time(run.EffectTime).Ticks+tick-EditSession.Time(run.From).Ticks;
        long end=_surface.DrawMovie(sample,_stop.Token,stale,fx);
        if(end<0)return -1;
        if(end>=_reader.MovieEnd&&point.Limit-point.Until(end)<=112)return point.Limit;
        long next=point.Until(end);
        if(next<=tick)throw new InvalidDataException("Non-advancing frame.");
        return next;
    }

    private void Decode()
    {
        using var timer=new PresentationTimer(_wake);
        try
        {
            long drawn=-1,until=-1;
            int generation=-1;
            Func<bool> stale=()=>generation!=Volatile.Read(ref _generation);
            while(true)
            {
                long next;
                double delay;
                bool seek;
                lock(_gate)
                {
                    if(_closed)return;
                    if(generation!=_generation){drawn=-1;generation=_generation;}
                    seek=_seeking;
                    next=seek?Align(_start):drawn>=0?drawn:_end;
                    long now=Now();
                    // Avoid an ever-growing delay at high playback rates
                    // or after the window was occluded. Consume inter-frame
                    // dependencies, skipping only obsolete presentations.
                    if(drawn<0 && !seek && _playing && next<ProgrammeEnd && now-next>_period*(_rate>1?1:3))
                        next=Align(Math.Min(now,ProgrammeEnd-1));
                    delay=seek?0:!_playing?double.PositiveInfinity:(next-now)/(_rate*TimeSpan.TicksPerMillisecond);
                }
                if(double.IsPositiveInfinity(delay)){_wake.WaitOne();continue;}
                // Prepare one actual original frame in the flip chain. A
                // changed playhead invalidates both the preroll and back buffer.
                if(next<ProgrammeEnd && next!=drawn)
                {
                    until=Draw(next,stale);
                    if(until<0)continue;
                    drawn=next;
                    continue;
                }
                if(delay>0){timer.Signaled(delay);continue;}
                if(next>=ProgrammeEnd)
                {
                    lock(_gate)
                    {
                        if(generation!=_generation||!_playing)continue;
                        _origin=0;
                        if(_loop){_start=0;_generation++;_seeking=true;continue;}
                        _playing=false;_start=ProgrammeEnd;
                    }
                    Ended?.Invoke();
                    continue;
                }
                lock(_gate)if(_closed||generation!=_generation||(!seek&&!_playing))continue;
                _surface.ShowMovie();
#if BAICUT_DIAGNOSTICS
                Volatile.Write(ref _lastPresent,Stopwatch.GetTimestamp());
                Volatile.Write(ref _lastFrame,_reader.Stamp);
#endif
                lock(_gate)
                {
                    if(_closed||generation!=_generation)continue;
                    _end=until;drawn=-1;
                    if(seek)
                    {
                        _seeking=false;
                        _origin=_playing?Stopwatch.GetTimestamp():0;
                    }
                }
                if(seek)SeekCompleted?.Invoke();
            }
        }
        catch(Exception ex)
        {
            if(!_stop.IsCancellationRequested)Failed?.Invoke(ex.Message);
        }
        finally
        {
            lock(_gate)_closed=true;
            _surface.Dispose();
            _stop.Dispose();_wake.Dispose();
        }
    }

    public void Dispose()
    {
        lock(_gate)
        {
            if(_closed)return;
            _closed=true;
            _stop.Cancel();
            _wake.Set();
        }
    }
}

public sealed partial class PausedVideo
{
    internal VideoSeekReader OpenMovie(VideoAsset source,IPropertySet? controls)
    {
        UseSource(source,controls);
        if(_effect!=null)
            _picture=Texture((uint)_size.Width,(uint)_size.Height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
        return _avc=new(source,plane:true,playback:_gpu);
    }

    internal void MovieEffects(PreviewRun run)
    {
        UseSource(run.Source,run.Controls);
        if(_effect!=null&&_picture==null)
            _picture=Texture((uint)_size.Width,(uint)_size.Height,Format.B8G8R8A8_UNorm,BindFlags.RenderTarget|BindFlags.ShaderResource);
    }

    internal long DrawMovie(long stamp,CancellationToken stop,Func<bool>? stale=null,long? effectTime=null)
    {
        using var decoded=_avc!.ReadTexture(stamp,stop,out uint slice,stale);
        if(decoded==null)return -1;
        if(_color==null)
        {
            using var dxgi=_gpu.QueryInterfaceOrNull<IDXGIDevice3>();
            dxgi?.Trim();
            var desc=decoded.Description;
            _color=new(_gpu,_context,desc.Width,desc.Height,(uint)Math.Clamp(_avc.Source.Fps,1,120),
                _size,new FrameRect(0,0,_size.Width,_size.Height),Space(true,false));
        }
        _color.Convert(decoded,_effect==null?_back:_picture,sourceSlice:slice);
        _effect?.DrawPlayback(_picture,_back,TimeSpan.FromTicks(effectTime??stamp));
        _context.Flush();
        return _avc.End;
    }

    partial void Submitted(long stamp);
    internal void ShowMovie()
    {
        _chain.Present(0,PresentFlags.None).CheckError();
        Submitted(_avc!.Stamp);
    }
}
