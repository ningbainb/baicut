using System.Diagnostics;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

// Pooled, silent PiP feeds. Each decoder reads forward on its own worker,
// filling a short bounded queue. Only the common presentation thread touches
// the immediate context. No per-frame WinUI callbacks or per-angle audio clocks.
public sealed partial class AngleSurface : IDisposable
{
    public sealed record Feed(VideoAsset Source,LayerClip Layer,FrameRect Box,CaptureSize Canvas=default);
    private readonly PortraitClock? _portraitClock;
    private double _lastZoom=1;
    private readonly bool _animated;
    public static bool Supported=>VideoSeekReader.Available;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly List<Plane> _planes=[];
    private readonly OverlayBatch? _batch;
    private bool _queued;
    private readonly Output? _group;
    private int _visible=-1;
    public FrameRect? GroupBox=>_group?.Box;
    private readonly object _clockLock=new();
    private readonly AngleClock _clock=new();
    private readonly AutoResetEvent _wake=new(false);
    private readonly Action _fallback;
    private Task? _presenter;
    private volatile bool _closed;
    private int _failed,_revision;
    private volatile bool _playing;
    private bool _parked;
    private static double Now=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;

    public AngleSurface(IReadOnlyList<Feed> feeds,Action fallback,PortraitClock? portraitClock=null)
    {
        _portraitClock=portraitClock;_animated=feeds.Any(f=>f.Layer.Portrait?.Moves?.Length>0);
        bool framed=feeds.Any(f=>f.Layer.Portrait!=null);
        _fallback=fallback;
        _device=GraphicsDevices.Open();
        _context=_device.ImmediateContext;
        try
        {
            using var guard=_context.QueryInterface<ID3D11Multithread>();
            guard.SetMultithreadProtected(true);
            using var dxgi=_device.QueryInterface<IDXGIDevice1>();
            using var adapter=dxgi.GetAdapter();
            using var factory=adapter.GetParent<IDXGIFactory2>();
            long allBytes=feeds.Sum(f=>(long)f.Source.Width*f.Source.Height*3/2+
                (f.Layer.Portrait is {Background:not PortraitBackground.Original}?PortraitProcessor.Bytes:0));
            int depth=(int)Math.Clamp((20L<<20)/Math.Max(1,allBytes),3,8);
            if (feeds.Count>1||framed)
            {
                try { _batch=new OverlayBatch(_device); }
                catch(SharpGen.Runtime.SharpGenException) { /* Use the video processor. */ }
            }
            foreach(var feed in feeds)_planes.Add(new Plane(this,feed,depth));
            var group=framed&&feeds.Count==1?feeds[0].Box:AngleClock.Join(feeds.Select(f=>f.Box).ToArray());
            if(_planes.All(p=>p.Planar) && group is { } box && (long)box.Width*box.Height<=1920*1080)
            {
                try {_group=new Output(this,factory,box,true);}
                catch(SharpGen.Runtime.SharpGenException){ /* Separate chains below. */ }
            }
            if(framed&&_group==null)throw new NotSupportedException("Use the system portrait compositor.");
            dxgi.MaximumFrameLatency=_group!=null?1u:(uint)Math.Clamp(feeds.Count,1,6);
            if(_group==null)foreach(var plane in _planes)plane.Connect(factory);
        }
        catch{DisposeResources();throw;}
    }

    public bool Parked {get{lock(_clockLock)return _parked;}}
    public int[] Presented()=>_planes.Select(plane=>plane.Presented).ToArray();
    public object[] Cadence()=>_planes.Select(plane=>plane.Cadence()).ToArray();
    private Output Surface(int index)=>_group??_planes[index].Separate!;
    public nint Chain(int index)=>Surface(index).Chain.NativePointer;
    public void Resize(int index,double width,double height)=>Surface(index).Resize(width,height);

    public void Sync(long tick,bool playing,double speed,bool force=false)
    {
        if(_closed)return;
        lock(_clockLock)
        {
            bool jump=_clock.Sync(tick,Now,playing,speed);
            _playing=playing;
            bool seek=jump||force||_parked&&playing;
            if(seek){_parked=false;_revision++;}
            if(!_parked)
                foreach(var plane in _planes)plane.Schedule(tick,_revision,playing?speed:0,seek);
        }
        _presenter??=Task.Factory.StartNew(Render,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        _wake.Set();
    }

    private void Render()
    {
        try
        {
            // Keep the short presentation pass responsive if thumbnail
            // generation or another app is occupying the general queue.
            Thread.CurrentThread.Priority=ThreadPriority.AboveNormal;
            using var deadline=new PresentationTimer(_wake);
            while(!_closed)
            {
                long tick;
                int revision;
                double rate;
                double submitted=Now;
                // Allow one compositor update to consume the new surface.
                // Paused and explicit seeks always use the requested time.
                lock(_clockLock)
                {
                    revision=_revision;
                    rate=_clock.Rate;
                    tick=_clock.At(submitted+(rate>0?Math.Min(.008,.008/rate):0));
                }
                long until=9000;
                foreach(var plane in _planes)
                    until=Math.Min(until,plane.Show(tick,revision,rate,submitted));
                // Upload all due planes before the first driver present.
                // A late or cancelled pass must not publish an older epoch.
                if(_group!=null)
                {
                    PresentGroup(tick,revision,rate);
                    // Camera images may arrive at 24 Hz. Reposition the last NV12
                    // sample at display cadence while the screen lens moves.
                    if(_visible!=0 && rate>0 && until>1500 && (_animated||_portraitClock!=null &&
                        Math.Abs(_portraitClock.ZoomAt(tick+until)-_lastZoom)>.00001))
                        until=1500;
                }
                else if(_queued) { _batch!.Submit(_context); _queued=false; }
                foreach(var plane in _planes)plane.Present(revision,submitted,_playing);
                // Wake on producer publication, a clock update or the next
                // display deadline. No spin loop when the user pauses.
                if(rate>0)deadline.Until(until/(90d*rate)-(Now-submitted)*1000);
                else
                {
                    bool idle;
                    lock(_clockLock)idle=!_playing && !_parked;
                    if(!idle){_wake.WaitOne();continue;}
                    if(_wake.WaitOne(1600))continue;
                    lock(_clockLock)
                    {
                        if(_closed || _playing || revision!=_revision ||
                           _planes.Any(p=>!p.CanPark(tick,revision)))continue;
                        // The display owns the presented frame. No need to
                        // keep six predictive chains alive behind a paused seek.
                        _parked=true;
                        foreach(var plane in _planes)plane.Park();
                    }
                }
            }
        }
        catch(Exception){Fail();}
    }

    private void Fail()
    {
        if(!_closed && Interlocked.Exchange(ref _failed,1)==0)_fallback();
    }

    public void Dispose()
    {
        if(_closed)return;
        _closed=true;
        _wake.Set();
        foreach(var plane in _planes)plane.Stop();
        var tasks=_planes.Select(p=>p.Worker).Append(_presenter??Task.CompletedTask);
        _=Task.WhenAll(tasks).ContinueWith(_=>DisposeResources(),TaskScheduler.Default);
    }

    private void DisposeResources()
    {
        foreach(var plane in _planes)plane.Dispose();
        _group?.Dispose();_batch?.Dispose();
        _context.Dispose();_device.Dispose();_wake.Dispose();
    }

    // A single transparent swap chain latches co-timed angles together.
    // Each layer still owns its last uploaded NV12 sample so mixed rates
    // can redraw without holding a producer slot or a borrowed surface.
    private sealed class Output : IDisposable
    {
        internal readonly IDXGISwapChain1 Chain;
        internal readonly ID3D11Texture2D Image;
        internal readonly FrameRect Box;
        internal Output(AngleSurface owner,IDXGIFactory2 factory,FrameRect box,bool transparent)
        {
            Box=box;
            Chain=factory.CreateSwapChainForComposition(owner._device,new SwapChainDescription1{
                Width=(uint)box.Width,Height=(uint)box.Height,Format=Format.B8G8R8A8_UNorm,
                SampleDescription=new SampleDescription(1,0),BufferUsage=Usage.RenderTargetOutput,
                BufferCount=2,Scaling=Scaling.Stretch,SwapEffect=SwapEffect.FlipSequential,
                AlphaMode=transparent?AlphaMode.Premultiplied:AlphaMode.Ignore
            },null);
            try {Image=Chain.GetBuffer<ID3D11Texture2D>(0);}
            catch {Chain.Dispose();throw;}
        }
        internal void Resize(double width,double height)
        {
            if(width<=0 || height<=0)return;
            using var surface=Chain.QueryInterface<IDXGISwapChain2>();
            surface.MatrixTransform=System.Numerics.Matrix3x2.CreateScale((float)(width/Box.Width),(float)(height/Box.Height));
        }
        public void Dispose(){Image.Dispose();Chain.Dispose();}
    }

    private void PresentGroup(long tick,int revision,double rate)
    {
        int mask=0;
        for(int i=0;i<_planes.Count;i++)
            if(_planes[i].Visible(tick,revision))mask|=1<<i;
        double zoom=mask==0?1:_portraitClock?.ZoomAt(tick)??1;
        if(!_queued && (!_animated||mask==0) && mask==_visible && Math.Abs(_lastZoom-zoom)<.00001)return;
        _queued=false;
        if(_closed || revision!=Volatile.Read(ref _revision))return;
        _batch!.Begin(_group!.Image,clear:true);
        for(int i=0;i<_planes.Count;i++)
            if((mask&(1<<i))!=0)_planes[i].Paint(_batch,_group.Box,zoom,tick);
        _batch.Submit(_context);
        if(_closed || revision!=Volatile.Read(ref _revision))return;
        // Give a continuous set one refresh to reach the compositor.
        // Explicit seek and pause remain immediate.
        _group.Chain.Present(rate is >0 and <=1 ? 1u : 0u,PresentFlags.None).CheckError();
        _visible=mask;
        _lastZoom=zoom;
    }

    private sealed class Plane : IDisposable
    {
        private sealed class Slot(int size)
        {
            private DecodeBuffer? _pixels;
            public DecodeBuffer Pixels=>_pixels??=new DecodeBuffer(size);
            public byte[]? Map;
            public void Trim(){_pixels?.Dispose();_pixels=null;Map=null;}
            public long Start,End;
            public bool Hd,Full;
        }
        private readonly object _gate=new();
        private readonly Slot[] _slots;
        private readonly Queue<Slot> _ready=new(),_spare=new();
        private readonly AngleSurface _owner;
        private readonly Feed _feed;
        private readonly long _end;
        internal Output? Separate {get;private set;}
        internal bool Planar=>_planar!=null;
        private readonly ID3D11Texture2D? _yuv;
        private readonly PlanarLayer? _planar;
        private MatteTexture? _mask;
        private long _prepared=-1;
        private Nv12Converter? _convert;
        private int _epoch;
        private long _requested=-1;
        private bool _pending,_retire,_scheduled,_running;
        private long _lastPresent,_lastPts,_maxInterval;
        private int _lastEpoch=-1;
        private double _submitted;
        private int _rendered,_late;
        internal int Presented=>Volatile.Read(ref _rendered);
        internal object Cadence()=>new{displayed=_rendered,superseded=_late,planar=_planar!=null,grouped=_owner._group!=null,box=_feed.Box,
            longestIntervalMs=Math.Round(Interlocked.Read(ref _maxInterval)*1000d/Stopwatch.Frequency,2)};
        internal Task Worker {get;private set;}=Task.CompletedTask;

        internal Plane(AngleSurface owner,Feed feed,int maximum)
        {
            _owner=owner;_feed=feed;
            var asset=feed.Source;
            _end=EditSession.Time(Math.Min(asset.Duration,feed.Layer.Offset+feed.Layer.Length)).Ticks;
            int size=checked(asset.Width*asset.Height*3/2);
            // A decoded portrait also owns a 329 KiB map. Bound prefetch
            // to three frames at 30 Hz and retain a full 100 ms at 60 Hz.
            bool treatment=feed.Layer.Portrait is {Background:not PortraitBackground.Original};
            int capacity=Math.Min(maximum,Math.Clamp((int)Math.Ceiling(asset.Fps*(treatment?.1:.18)),3,treatment?6:8));
            _slots=new Slot[capacity];
            for(int i=0;i<capacity;i++)_spare.Enqueue(_slots[i]=new Slot(size));
            try
            {
                if(owner._batch!=null && (feed.Layer.Portrait!=null || feed.Layer.Rotation!=null || asset.Width<=feed.Box.Width*6 && asset.Height<=feed.Box.Height*6))
                    _planar=PlanarLayer.TryCreate(owner._device,new(asset.Width,asset.Height));
                if(_planar==null)_yuv=owner._device.CreateTexture2D(new Texture2DDescription{
                    Width=(uint)asset.Width,Height=(uint)asset.Height,MipLevels=1,ArraySize=1,
                    Format=Format.NV12,SampleDescription=new SampleDescription(1,0),BindFlags=BindFlags.Decoder
                });
            }
            catch{Dispose();throw;}
        }

        internal void Connect(IDXGIFactory2 factory)=>Separate=new(_owner,factory,_feed.Box,false);
        internal bool Visible(long tick,int epoch)=>
            epoch==Volatile.Read(ref _epoch) && (_prepared>=0 || _lastEpoch==epoch) &&
            tick>=_feed.Layer.Start && tick<_feed.Layer.Start+_feed.Layer.Length &&
            EditSession.Time(tick-_feed.Layer.Start+_feed.Layer.Offset).Ticks<_end;

        private System.Numerics.Vector4 Rotation=>_feed.Layer.Rotation?.SampleMatrix(_feed.Source.Width,_feed.Source.Height)??default;

        internal void Paint(OverlayBatch batch,FrameRect area,double zoom,long tick)
        {
            if(_feed.Layer.Portrait is {} style)
            {
                var layout=style.Layout(_feed.Layer,_feed.Canvas.Width,_feed.Canvas.Height,
                    _feed.Source.Width,_feed.Source.Height,zoom,tick);
                batch.Portrait(_planar!.Luma,layout,_feed.Layer.Opacity*.01,_planar,area.X,area.Y,style.Background,_mask,Rotation);
                return;
            }
            var b=_feed.Box;
            batch.Paint(_planar!.Luma,new(b.X-area.X,b.Y-area.Y,b.Width,b.Height),
                _feed.Layer.Opacity/100d,planar:_planar,rotation:Rotation);
        }

        // Called under the shared clock lock. Don't construct a decoder or
        // a WinML session for a shot several minutes down the timeline.
        internal void Schedule(long tick,int revision,double rate,bool seek)
        {
            var layer=_feed.Layer;
            bool wanted=AngleClock.NeedsDecoder(tick,layer.Start,layer.Length,rate);
            if(_scheduled==wanted&&(!seek||!wanted))return;
            _scheduled=wanted;
            if(!wanted){Park();return;}
            long frame=EditSession.Time(Math.Max(0,tick-layer.Start)+layer.Offset).Ticks;
            lock(_gate)
            {
                _epoch=revision;_requested=frame;_pending=frame<_end;_retire=false;
                while(_ready.TryDequeue(out var stale))_spare.Enqueue(stale);
                StartIfNeeded();
                Monitor.PulseAll(_gate);
            }
        }

        // The previous worker may still be closing its session when a seek
        // re-enters this shot. Publish a new worker only after it has finished
        // using the shared slots. Both calls hold _gate.
        private void StartIfNeeded()
        {
            if(_running||!_pending||_owner._closed||Volatile.Read(ref _owner._failed)!=0)return;
            _running=true;
            Worker=Task.Factory.StartNew(Produce,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }

        private void Return(Slot slot)
        {
            if(_retire||!_scheduled)slot.Trim();
            _spare.Enqueue(slot);
        }

        internal bool CanPark(long tick,int revision) =>
            tick<_feed.Layer.Start || EditSession.Time(tick-_feed.Layer.Start+_feed.Layer.Offset).Ticks>=_end || _lastEpoch==revision;

        internal void Park()
        {
            lock(_gate)
            {
                _epoch++;
                _pending=false;
                _retire=true;
                while(_ready.TryDequeue(out var stale))_spare.Enqueue(stale);
                foreach(var slot in _spare)slot.Trim();
                Monitor.PulseAll(_gate);
            }
        }

        internal void Stop(){lock(_gate){_epoch++;Monitor.PulseAll(_gate);}}

        private void Produce()
        {
            try
            {
                using var reader=new VideoSeekReader(_feed.Source,plane:true);
                var portrait=_feed.Layer.Portrait;
                using var model=portrait is {Background:not PortraitBackground.Original}?new PortraitProcessor():null;
                while(!_owner._closed)
                {
                    long from;
                    bool retire;
                    int epoch;
                    lock(_gate)
                    {
                        while(!_pending && !_retire && !_owner._closed)Monitor.Wait(_gate);
                        if(_owner._closed)return;
                        // A paused visible shot can resume quickly. A shot
                        // outside the playback horizon gives back the entire
                        // decoder, model, tensor bindings and worker thread.
                        if(_retire&&!_scheduled)return;
                        retire=_retire;_retire=false;
                        from=_requested;epoch=_epoch;_pending=false;
                    }
                    if(retire)
                    {
                        if(!reader.Park())throw new InvalidOperationException("Could not trim angle decoder.");
                        model?.Trim();
                        continue;
                    }
                    bool Stale()=>_owner._closed || Volatile.Read(ref _epoch)!=epoch;
                    bool Publish(long pts,long end)
                    {
                        Slot slot;
                        lock(_gate)
                        {
                            // One next frame is enough while paused. The next
                            // dequeue wakes this worker when transport resumes.
                            while((_spare.Count==0 || model!=null && !_owner._playing && _ready.Count>=1)
                                && !Stale())Monitor.Wait(_gate);
                            if(Stale())return false;
                            slot=_spare.Dequeue();
                        }
                        bool copied=reader.CopyReady(slot.Pixels,pts);
                        slot.Start=pts;slot.End=end;slot.Hd=reader.Hd;slot.Full=reader.FullRange;
                        if(copied && model!=null && !Stale())
                        {
                            // Work ahead on the decoder thread, never the presenter.
                            // The slot's NV12 bytes and mask share the same seek epoch.
                            slot.Map??=new byte[PortraitProcessor.Bytes];
                            model.Evaluate(slot.Pixels.Bytes,_feed.Source.Width,_feed.Source.Height,slot.Map,
                                portrait!.Background,portrait.BlurAmount,true,slot.Hd,slot.Full);
                        }
                        bool wake;
                        lock(_gate)
                        {
                            if(!copied || Stale()){Return(slot);return false;}
                            wake=_ready.Count==0;
                            _ready.Enqueue(slot);
                        }
                        if(wake)_owner._wake.Set();
                        return true;
                    }
                    if(!reader.PlayForward(from,_end,Publish,Stale) && !Stale()){_owner.Fail();return;}
                }
            }
            catch(Exception){_owner.Fail();}
            finally
            {
                lock(_gate){_running=false;StartIfNeeded();}
            }
        }

        internal long Show(long tick,int epoch,double speed,double submitted)
        {
            var item=_feed.Layer;
            if(tick<item.Start || tick>=item.Start+item.Length)return 9000;
            long target=EditSession.Time(tick-item.Start+item.Offset).Ticks;
            Slot? current=null;
            lock(_gate)
            {
                // A jump may land between clock sampling and this plane.
                // Never discard new pictures using the old playhead.
                if(epoch!=_epoch)return 9000;
                if(_lastEpoch==epoch && speed>0 && _ready.TryPeek(out var first) && first.Start<=target+50)
                {
                    long hold=AngleClock.Spacing(first.Start-_lastPts,target-first.Start,
                        submitted-_submitted,speed);
                    if(hold>0)return hold;
                }
                while(_ready.TryPeek(out var next) && next.Start<=target+50)
                {
                    if(current!=null)
                    {
                        if(Separate==null && _lastEpoch==epoch && AngleClock.KeepDue(next.Start-current.Start,target-next.Start,speed))break;
                        _spare.Enqueue(current);_late++;
                    }
                    current=_ready.Dequeue();
                }
                if(current==null)return _ready.TryPeek(out var future)?(future.Start-target)*9/1000:9000;
            }
            try
            {
                var asset=_feed.Source;
                if(_planar!=null)
                {
                    _planar.Upload(_owner._context,current.Pixels,asset.Width,current.Hd,current.Full);
                    if(current.Map is {} map)
                        (_mask??=new MatteTexture(_owner._device)).Upload(_owner._context,map);
                    if(Separate is { } targetPlane)
                    {
                        _owner._batch!.Begin(targetPlane.Image);
                        _owner._batch.Paint(_planar.Luma,new(0,0,_feed.Box.Width,_feed.Box.Height),planar:_planar,rotation:Rotation);
                    }
                    _owner._queued=true;
                }
                else
                {
                    _convert??=new Nv12Converter(_owner._device,_owner._context,(uint)asset.Width,(uint)asset.Height,
                        (uint)Math.Clamp(asset.Fps,1,120),new(_feed.Box.Width,_feed.Box.Height),
                        new FrameRect(0,0,asset.Width,asset.Height),PausedVideo.Space(current.Hd,current.Full));
                    _owner._context.UpdateSubresource(_yuv!,0,null,current.Pixels.Address,(uint)asset.Width,0);
                    _convert.Convert(_yuv!,Separate!.Image);
                }
                _prepared=current.Start;
                return (current.End-target)*9/1000;
            }
            finally {lock(_gate){Return(current);Monitor.PulseAll(_gate);}}
        }

        internal void Present(int epoch,double submitted,bool playing)
        {
            // Do not count a stationary paused frame or a seek as a display stall.
            if(!playing||epoch!=_lastEpoch)_lastPresent=0;
            long pts=_prepared;
            _prepared=-1;
            if(pts<0 || _owner._closed || Volatile.Read(ref _epoch)!=epoch)return;
            if(Separate is { } plane)plane.Chain.Present(0,PresentFlags.None).CheckError();
            // All co-timed angles must use exactly the same spacing origin.
            _submitted=submitted;
            _lastEpoch=epoch;_lastPts=pts;
            long stamp=Stopwatch.GetTimestamp();
            if(playing&&_lastPresent>0)_maxInterval=Math.Max(_maxInterval,stamp-_lastPresent);
            _lastPresent=playing?stamp:0;
            _rendered++;
        }

        public void Dispose()
        {
            foreach(var slot in _slots)slot.Trim();
            _mask?.Dispose();_planar?.Dispose();
            _convert?.Dispose();_yuv?.Dispose();Separate?.Dispose();
        }
    }
}
