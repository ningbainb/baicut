using System.Diagnostics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT;

namespace BaiCut.Desktop;

// One decoder, one pending target. While a pointer is moving let the current
// decode finish, then skip directly to the newest target. Mouse-up, stopping
// hover or changing the project invalidates busier work immediately.
internal sealed class SeekPresenter : IDisposable
{
    [ComImport, Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPanel { void SetSwapChain(nint chain); }
    private enum Mode { Prepare, Exact, Scrub, Hover, Opening, Freeze, Prefetch }
    private sealed record Request(PreviewRun Run,long Tick,long Since,Action? Ready,Mode Mode,double Width,double Height)
    {
        // Only touched on the dispatcher thread.
        public Action? Settled;
        public bool Delivered;
        public bool Promoted;
    }
    private readonly SwapChainPanel _panel;
    private readonly OriginalFrames? _original;
    public bool Indexed=>_video?.Indexed==true;
    public bool Displayed { get; private set; }
    public bool DecoderAdvancing=>_wanted is {Delivered:false} && _video?.DecoderAdvancing==true;
    private long _lastUse;
    private bool _waitingForIdle;
    private bool _retire,_keepWorkspace;
    private System.Threading.Timer? _workspaceTimer;
    private volatile bool _trimmed;
    private readonly IReadOnlyList<PreviewRun> _runs;
    private readonly CaptureSize _size;
    private readonly PreviewScene? _scene;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue;
    private readonly object _gate = new();
    private readonly HashSet<Guid> _unsupported = [];
    private IPanel? _host;
    private Request? _pending;
    private volatile Request? _wanted;
    private volatile bool _closed, _failed;
    private Task? _worker;
    private PausedVideo? _video;
#if BAICUT_DIAGNOSTICS
    public int Offered, Presented;
    internal long PresentedAt {get;private set;}
    internal long PresentedSource {get;private set;}
    public bool MeasureGpu;
    public readonly System.Collections.Concurrent.ConcurrentQueue<object> Decisions=new();
    public readonly System.Collections.Concurrent.ConcurrentQueue<double> Drained = new(), VisibleUI = new();
    public bool HardwareFrames=>_video?.HardwareFrames==true;
    public readonly System.Collections.Concurrent.ConcurrentQueue<double> Latencies = new();
#endif

    public SeekPresenter(SwapChainPanel panel,OriginalFrames? original,IReadOnlyList<PreviewRun> runs,CaptureSize size,PreviewScene? scene)
    {
        _panel=panel; _original=original; _runs=runs; _size=size; _scene=scene;
        _queue=panel.DispatcherQueue;
        panel.SizeChanged+=Resize;
    }

    private void Resize(object sender,SizeChangedEventArgs args)
    {
        if (_failed || _host==null) return;
        try { _video?.Resize(args.NewSize.Width,args.NewSize.Height); }
        catch (Exception) { _failed=true; Dispose(); }
    }

    private PreviewRun RunAt(long tick)
    {
        int lo=0, hi=_runs.Count;
        while(lo+1<hi)
        {
            int mid=(lo+hi)/2;
            if (_runs[mid].From<=tick) lo=mid;
            else hi=mid;
        }
        return _runs[lo];
    }

    public void HintViewport(long tick)
    {
        if(_failed || _closed || _original==null || _wanted is {Delivered:false})return;
        var run=RunAt(tick);
        long source=run.SourceStart+tick-run.From;
        if(source>=0 && source<run.Source.Duration)
            _original.Request(run.Source,EditSession.Time(source).Ticks,viewport:true);
    }

    public bool Expect(long tick,Action? sync=null,bool prepare=false,bool hover=false,bool scrub=false,bool opening=false,bool freeze=false,bool prefetch=false)
    {
        if (_failed || _closed || (prepare && (_video!=null && !_trimmed || _wanted!=null))) return false;
        var run=RunAt(tick);
        if(!PausedVideo.Supports(run.Source) || _unsupported.Contains(run.Source.Id) || _scene?.Supported(tick)==false) return false;
        if(prefetch&&(_scene!=null||_original==null||_original.Parked||_original.PlaybackBusy||
            _wanted is {Delivered:false,Mode:not Mode.Prefetch}||_wanted is {Mode:Mode.Prefetch} prior&&prior.Tick==tick||
            !OriginalFrames.RoomForWorkspace()))return false;
        Mode mode=prefetch ? Mode.Prefetch : freeze ? Mode.Freeze : opening ? Mode.Opening : prepare ? Mode.Prepare : hover ? Mode.Hover : scrub ? Mode.Scrub : Mode.Exact;
        // A single drag can generate hover, press and release for the
        // very same frame. Preserve the request and its GPU work throughout.
        if(mode is Mode.Scrub or Mode.Exact && _wanted is {Mode:Mode.Scrub or Mode.Hover} active &&
            active.Tick==tick && (!active.Delivered || Displayed))
        {
            active.Promoted=true;
            if(mode==Mode.Exact)
            {
                if(active.Delivered)
                {
                    if(!Indexed && _original!=null)_=PrepareNearby(active);
                    sync?.Invoke();
                }
                else active.Settled=sync;
            }
            return true;
        }
        var request=new Request(run,tick,Stopwatch.GetTimestamp(),sync,mode,_panel.ActualWidth,_panel.ActualHeight);
        lock(_gate)
        {
            _lastUse=Environment.TickCount64;
            if(!_waitingForIdle)
            {
                _waitingForIdle=true;
                _=RetireWhenIdle();
            }
            _pending=_wanted=request;
            WakeLocked();
        }
        return true;
    }

    private async Task RetireWhenIdle()
    {
        int wait=1250;
        while(!_closed)
        {
            await Task.Delay(wait).ConfigureAwait(false);
            lock(_gate)
            {
                if(_closed || _failed)return;
                long elapsed=Environment.TickCount64-_lastUse;
                // The native AVC pool is far smaller than DXVA's 4K surface
                // allocation. Preserve it for a short editing burst. Trim all
                // readers promptly under memory pressure or on parking.
                if(elapsed<1250){wait=(int)(1250-elapsed);continue;}
                int grace=_video?.UsingAvc==true && OriginalFrames.RoomForWorkspace()?2100:1250;
                if(elapsed<grace){wait=(int)(grace-elapsed);continue;}
                // Return full-size pixel pools first. A second idle pass
                // releases all tables and small converters. No timer polling
                // is needed between passes or in a parked editor.
                _keepWorkspace=grace>1250 && !_trimmed && elapsed<25_000;
                _waitingForIdle=false;
                _retire=true;
                WakeLocked();
                if(_keepWorkspace)
                {
                    _workspaceTimer??=new System.Threading.Timer(ReleaseWorkspace);
                    _workspaceTimer.Change(23_000,Timeout.Infinite);
                }
                return;
            }
        }
    }

    private void ReleaseWorkspace(object? state)
    {
        lock(_gate)
        {
            if(_closed || _failed || Environment.TickCount64-_lastUse<25_000 || !_trimmed)return;
            // Do not tear down the resume path in the middle of initial
            // reference preparation. This extension is bounded and is
            // disabled under memory pressure or while parked.
            if(_original is {ReferenceCount:>0,Parked:false,PlaybackBusy:false} index &&
               !index.Worker.IsCompleted && Environment.TickCount64-_lastUse<60_000 && OriginalFrames.RoomForWorkspace())
            {
                _workspaceTimer?.Change(5000,Timeout.Infinite);
                return;
            }
            _retire=true;
            _keepWorkspace=false;
            WakeLocked();
        }
    }

    public void Clear(bool keep=false)
    {
        if(keep) return;
        _wanted=null;
        _panel.Opacity=0;
        Displayed=false;
    }

    private bool Obsolete(Request request)
    {
        var target=_wanted;
        if(_closed || _failed || target==null) return true;
        if(ReferenceEquals(request,target)) return false;
        if(request.Mode==Mode.Prefetch&&target.Tick==request.Tick&&target.Mode==Mode.Exact)return false;
        if(request.Mode!=target.Mode || request.Mode is not (Mode.Scrub or Mode.Hover))return true;
        // Abandon expensive distant walks when the pointer has left the
        // area, while allowing small movements to display a recent frame.
        return !ReferenceEquals(request.Run.Source,target.Run.Source) ||
            Math.Abs(request.Tick-target.Tick)>11_000 && _video is {PacketDepth:>60,ReferenceDepth:<0};
    }

    // Keep Media Foundation and D3D work on one MTA worker for a burst.
    // Sleep when idle rather than waiting behind thumbnail pool work on
    // each click. Retiring the readers also retires the thread.
    private void WakeLocked()
    {
        _worker??=Task.Factory.StartNew(Work,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        Monitor.PulseAll(_gate);
    }

    private void Work()
    {
        Thread.CurrentThread.Priority=ThreadPriority.AboveNormal;
        while(!_closed && !_failed)
        {
            Request? request;
            bool keepWorkspace;
            lock(_gate)
            {
                while(_pending==null && !_retire && _waitingForIdle && !_closed && !_failed)
                    Monitor.Wait(_gate);
                if(_closed || _failed)return;
                if (_pending==null && !_retire) { _worker=null;return; }
                request=_pending; _pending=null; _retire=false;
                keepWorkspace=_keepWorkspace;_keepWorkspace=false;
            }
            if(request==null)
            {
                _trimmed=true;
                try{_video?.ReleaseReaders(keepWorkspace);}
                catch(Exception e){Program.Trace("Preview trim "+e.Message);}
                continue;
            }
            if(Obsolete(request)) continue;
            try
            {
#if BAICUT_DIAGNOSTICS
                bool wasTrimmed=_trimmed;
#endif
                _trimmed=false;
                if(_video==null)
                {
                    var video=new PausedVideo(_size,_original);
                    _video=video;
                    // DXGI latches the composition transform on Present. Setting it
                    // only when attaching the panel crops the first paused frame.
                    video.Resize(request.Width,request.Height);
                }
#if BAICUT_DIAGNOSTICS
                bool readyBefore=_video.UsingAvc;
                if(request.Mode==Mode.Exact) Interlocked.Increment(ref Offered);
#endif
                if(request.Mode==Mode.Prefetch)
                {
                    _video.Prefetch(request.Run,request.Tick,()=>Obsolete(request));
                    _queue.TryEnqueue(()=>request.Delivered=true);
                    continue;
                }
                if(request.Mode==Mode.Opening)_original?.WaitForCover(request.Run.Source,
                    request.Run.SourceStart+request.Tick-request.Run.From,()=>Obsolete(request));
                if(Obsolete(request))continue;
                // Flip-sequential keeps the displayed frame until the back buffer is presented.
                // Short-GOP sources can cheaply warm the entire pipeline,
                // including per-angle video processors and the effect pass.
                bool prime=request.Mode==Mode.Prepare && _original!=null && !_original.IsShort(request.Run.Source);
                bool ok=_video.TryRender(request.Run,request.Tick,_scene,()=>Obsolete(request),prime);
                if(Obsolete(request)) continue;
#if BAICUT_DIAGNOSTICS
                if(ok && request.Mode==Mode.Exact)
                {
                    Latencies.Enqueue(Stopwatch.GetElapsedTime(request.Since).TotalMilliseconds);
                    Decisions.Enqueue(new{target=EditSession.Time(request.Run.SourceStart+request.Tick-request.Run.From).Ticks,
                        stamp=_video.DecodedStamp,end=_video.DecodedEnd,readMs=Math.Round(_video.ReadMs,2),
                        referenceDepth=_video.ReferenceDepth,refreshDepth=_video.RefreshDepth,packetDepth=_video.PacketDepth,hevc=_video.Hevc,
                        wasTrimmed,readyBefore,directPackets=_video.DirectPackets,indexed=_video.Indexed,hardware=_video.HardwareFrames});
                }
#endif
                _queue.TryEnqueue(()=>Show(request,ok));
                if(ok && request.Mode is Mode.Prepare or Mode.Freeze)
                    _video.PrimeOnPartialHit(()=>Obsolete(request));
#if BAICUT_DIAGNOSTICS
                if (MeasureGpu && ok && request.Mode == Mode.Exact)
                {
                    _video.DrainForMeasurement();
                    Drained.Enqueue(Stopwatch.GetElapsedTime(request.Since).TotalMilliseconds);
                }
#endif
            }
            catch(Exception) when(request.Mode==Mode.Prefetch)
            {
                _queue.TryEnqueue(()=>{if(ReferenceEquals(_wanted,request))_wanted=null;});
            }
            catch(NotSupportedException)
            {
                _queue.TryEnqueue(()=> { _unsupported.Add(request.Run.Source.Id); Show(request,false); });
            }
            catch(Exception ex)
            {
                _failed=true;
                _queue.TryEnqueue(()=>{if(!_closed) Dispose();});
                Program.Trace("Preview fallback "+ex.Message);
            }
        }
    }

    private void Show(Request request,bool ready)
    {
        if(Obsolete(request) || _video==null) return;
        request.Delivered=true;
        Displayed=false;
        if(!ready)
        {
            _panel.Opacity=0;
            if(request.Mode==Mode.Exact)request.Ready?.Invoke();
            request.Settled?.Invoke();
            return;
        }
        try
        {
            if(_host==null)
            {
                _host=_panel.As<IPanel>();
                _host.SetSwapChain(_video.SwapChain);
                _video.Resize(_panel.ActualWidth,_panel.ActualHeight);
            }
            if(request.Mode==Mode.Prepare) return;
            if(_panel.Opacity!=1)_panel.Opacity=1;
            Displayed=true;
            if(!Indexed && (request.Mode==Mode.Exact || request.Promoted) && _original!=null)_=PrepareNearby(request);
#if BAICUT_DIAGNOSTICS
            if(request.Mode==Mode.Exact) { PresentedAt=Stopwatch.GetTimestamp();PresentedSource=_video.DecodedStamp;Presented++; VisibleUI.Enqueue(Stopwatch.GetElapsedTime(request.Since).TotalMilliseconds); }
#endif
            request.Ready?.Invoke();
            request.Settled?.Invoke();
        }
        catch(Exception ex) { _failed=true;Dispose();Program.Trace("Paused surface unavailable "+ex.Message); }
    }

    private async Task PrepareNearby(Request request)
    {
        await Task.Delay(215);
        if(!_closed && ReferenceEquals(_wanted,request) && _original!=null)
            _original.Request(request.Run.Source,EditSession.Time(request.Run.SourceStart+request.Tick-request.Run.From).Ticks);
    }

    public void Dispose()
    {
        if(_closed)return;
        _closed=true;
        Clear();
        _panel.SizeChanged-=Resize;
        try { _host?.SetSwapChain(0); } catch(COMException) { }
        Task? worker;
        lock(_gate)
        {
            _workspaceTimer?.Dispose();_workspaceTimer=null;
            worker=_worker;_pending=null;
            Monitor.PulseAll(_gate);
        }
        // Teardown can overlap the next composition. Always release even if a
        // driver failed, and never let an old presenter detach a newer host.
        _=Task.Run(async () =>
        {
            try { if(worker!=null)await worker; }
            finally { _video?.Dispose(); _video=null; }
        });
    }
}
