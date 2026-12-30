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
    private interface IPanel { void SetSwapChain(nint chain); }
    private enum Mode { Prepare, Exact, Scrub, Hover, Opening }
    private sealed record Request(PreviewRun Run,long Tick,long Since,Action? Ready,Mode Mode)
    {
        // Only touched on the dispatcher thread.
        public Action? Settled;
        public bool Delivered;
    }
    private readonly SwapChainPanel _panel;
    private readonly OriginalFrames? _original;
    public bool Indexed=>_video?.Indexed==true;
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
    public bool MeasureGpu;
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

    public bool Expect(long tick,Action? sync=null,bool prepare=false,bool hover=false,bool scrub=false,bool opening=false)
    {
        if (_failed || _closed || (prepare && (_video!=null || _wanted!=null))) return false;
        int lo=0, hi=_runs.Count;
        while(lo+1<hi)
        {
            int mid=(lo+hi)/2;
            if (_runs[mid].From<=tick) lo=mid;
            else hi=mid;
        }
        var run=_runs[lo];
        if(!PausedVideo.Supports(run.Source) || _unsupported.Contains(run.Source.Id) || _scene?.Supported(tick)==false) return false;
        Mode mode=opening ? Mode.Opening : prepare ? Mode.Prepare : hover ? Mode.Hover : scrub ? Mode.Scrub : Mode.Exact;
        // A click generally requests the very same frame again on button-up.
        // Promote the in-flight scrub to an exact seek instead of starting over.
        if(mode is Mode.Scrub or Mode.Exact && _wanted is {Mode:Mode.Scrub} active && active.Tick==tick)
        {
            if(mode==Mode.Exact)
            {
                if(active.Delivered) sync?.Invoke();
                else active.Settled=sync;
            }
            return true;
        }
        var request=new Request(run,tick,Stopwatch.GetTimestamp(),sync,mode);
        lock(_gate)
        {
            _pending=_wanted=request;
            _worker ??= Task.Run(Work);
        }
        return true;
    }

    public void Clear(bool keep=false)
    {
        if(keep) return;
        _wanted=null;
        _panel.Opacity=0;
    }

    private bool Obsolete(Request request)
    {
        var target=_wanted;
        if(_closed || _failed || target==null) return true;
        if(ReferenceEquals(request,target)) return false;
        return request.Mode!=target.Mode || request.Mode is not (Mode.Scrub or Mode.Hover);
    }

    private void Work()
    {
        while(!_closed && !_failed)
        {
            Request request;
            lock(_gate)
            {
                if (_pending==null) { _worker=null;return; }
                request=_pending; _pending=null;
            }
            if(Obsolete(request)) continue;
            try
            {
                _video ??= new PausedVideo(_size,_original);
#if BAICUT_DIAGNOSTICS
                if(request.Mode==Mode.Exact) Interlocked.Increment(ref Offered);
#endif
                // Flip-sequential keeps the displayed frame until the back buffer is presented.
                bool ok=_video.TryRender(request.Run,request.Tick,_scene,()=>Obsolete(request));
                if(Obsolete(request)) continue;
#if BAICUT_DIAGNOSTICS
                if(ok && request.Mode==Mode.Exact) Latencies.Enqueue(Stopwatch.GetElapsedTime(request.Since).TotalMilliseconds);
#endif
                _queue.TryEnqueue(()=>Show(request,ok));
#if BAICUT_DIAGNOSTICS
                if (MeasureGpu && ok && request.Mode == Mode.Exact)
                {
                    _video.DrainForMeasurement();
                    Drained.Enqueue(Stopwatch.GetElapsedTime(request.Since).TotalMilliseconds);
                }
#endif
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
            _panel.Opacity=1;
#if BAICUT_DIAGNOSTICS
            if(request.Mode==Mode.Exact) { Presented++; VisibleUI.Enqueue(Stopwatch.GetElapsedTime(request.Since).TotalMilliseconds); }
#endif
            request.Ready?.Invoke();
            request.Settled?.Invoke();
        }
        catch(Exception ex) { _failed=true;Dispose();Program.Trace("Paused surface unavailable "+ex.Message); }
    }

    public void Dispose()
    {
        if(_closed)return;
        _closed=true;
        Clear();
        _panel.SizeChanged-=Resize;
        try { _host?.SetSwapChain(0); } catch(COMException) { }
        Task? worker;
        lock(_gate) { worker=_worker; _pending=null; }
        // Teardown can overlap the next composition. Always release even if a
        // driver failed, and never let an old presenter detach a newer host.
        _=Task.Run(async () =>
        {
            try { if(worker!=null)await worker; }
            finally { _video?.Dispose(); _video=null; }
        });
    }
}
