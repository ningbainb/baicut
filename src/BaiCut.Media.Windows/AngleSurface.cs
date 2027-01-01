using System.Diagnostics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

// Pooled, silent PiP feeds. Each decoder reads forward on its own worker,
// filling a short bounded queue. Only the common presentation thread touches
// the immediate context. No per-frame WinUI callbacks or per-angle audio clocks.
public sealed class AngleSurface : IDisposable
{
    public sealed record Feed(VideoAsset Source,LayerClip Layer,FrameRect Box);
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
    private bool _playing,_parked;
    private static double Now=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;

    public AngleSurface(IReadOnlyList<Feed> feeds,Action fallback)
    {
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
            long allBytes=feeds.Sum(f=>(long)f.Source.Width*f.Source.Height*3/2);
            int depth=(int)Math.Clamp((20L<<20)/Math.Max(1,allBytes),3,8);
            if (feeds.Count>1)
            {
                try { _batch=new OverlayBatch(_device); }
                catch(SharpGen.Runtime.SharpGenException) { /* Use the video processor. */ }
            }
            foreach(var feed in feeds)_planes.Add(new Plane(this,feed,depth));
            if(_planes.All(p=>p.Planar) && AngleClock.Join(feeds.Select(f=>f.Box).ToArray()) is { } box)
            {
                try {_group=new Output(this,factory,box,true);}
                catch(SharpGen.Runtime.SharpGenException){ /* Separate chains below. */ }
            }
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
            if(jump || force || _parked && playing)
            {
                _parked=false;
                _revision++;
                foreach(var plane in _planes)plane.Seek(tick,_revision);
            }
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
                if(_group!=null)PresentGroup(tick,revision,rate);
                else if(_queued) { _batch!.Submit(_context); _queued=false; }
                foreach(var plane in _planes)plane.Present(revision,submitted);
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
        if(!_queued && mask==_visible)return;
        _queued=false;
        if(_closed || revision!=Volatile.Read(ref _revision))return;
        _batch!.Begin(_group!.Image,clear:true);
        for(int i=0;i<_planes.Count;i++)
            if((mask&(1<<i))!=0)_planes[i].Paint(_batch,_group.Box);
        _batch.Submit(_context);
        if(_closed || revision!=Volatile.Read(ref _revision))return;
        // Give a continuous set one refresh to reach the compositor.
        // Explicit seek and pause remain immediate.
        _group.Chain.Present(rate is >0 and <=1 ? 1u : 0u,PresentFlags.None).CheckError();
        _visible=mask;
    }

    private sealed class Plane : IDisposable
    {
        private sealed class Slot(int size)
        {
            private byte[]? _bytes;
            public byte[] Bytes=>_bytes??=GC.AllocateUninitializedArray<byte>(size,pinned:true);
            public void Trim()=>_bytes=null;
            public long Start,End;
            public bool Hd,Full;
        }
        private readonly object _gate=new();
        private readonly Queue<Slot> _ready=new(),_spare=new();
        private readonly AngleSurface _owner;
        private readonly Feed _feed;
        private readonly long _end;
        internal Output? Separate {get;private set;}
        internal bool Planar=>_planar!=null;
        private readonly ID3D11Texture2D? _yuv;
        private readonly PlanarLayer? _planar;
        private long _prepared=-1;
        private Nv12Converter? _convert;
        private int _epoch;
        private long _requested=-1;
        private bool _pending,_retire;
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
            int capacity=Math.Min(maximum,Math.Clamp((int)Math.Ceiling(asset.Fps*.18),3,8));
            for(int i=0;i<capacity;i++)_spare.Enqueue(new Slot(size));
            try
            {
                if(owner._batch!=null && asset.Width<=feed.Box.Width*6 && asset.Height<=feed.Box.Height*6)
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

        internal void Paint(OverlayBatch batch,FrameRect area)
        {
            var b=_feed.Box;
            batch.Paint(_planar!.Luma,new(b.X-area.X,b.Y-area.Y,b.Width,b.Height),
                _feed.Layer.Opacity/100d,planar:_planar);
        }

        internal void Seek(long tick,int revision)
        {
            var layer=_feed.Layer;
            long frame=EditSession.Time(Math.Max(0,tick-layer.Start)+layer.Offset).Ticks;
            lock(_gate)
            {
                _epoch=revision;_requested=frame;_pending=frame<_end;_retire=false;
                while(_ready.TryDequeue(out var stale))_spare.Enqueue(stale);
                if(Worker.IsCompleted && _pending)
                    Worker=Task.Factory.StartNew(Produce,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                Monitor.PulseAll(_gate);
            }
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
                while(!_owner._closed)
                {
                    long from;
                    bool retire;
                    int epoch;
                    lock(_gate)
                    {
                        while(!_pending && !_retire && !_owner._closed)Monitor.Wait(_gate);
                        if(_owner._closed)return;
                        retire=_retire;_retire=false;
                        from=_requested;epoch=_epoch;_pending=false;
                    }
                    if(retire)
                    {
                        if(!reader.Park())throw new InvalidOperationException("Could not trim angle decoder.");
                        continue;
                    }
                    bool Stale()=>_owner._closed || Volatile.Read(ref _epoch)!=epoch;
                    bool Publish(long pts,long end)
                    {
                        Slot slot;
                        lock(_gate)
                        {
                            while(_spare.Count==0 && !Stale())Monitor.Wait(_gate);
                            if(Stale())return false;
                            slot=_spare.Dequeue();
                        }
                        bool copied=reader.CopyReady(slot.Bytes,pts);
                        slot.Start=pts;slot.End=end;slot.Hd=reader.Hd;slot.Full=reader.FullRange;
                        bool wake;
                        lock(_gate)
                        {
                            if(!copied || Stale()){_spare.Enqueue(slot);return false;}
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
                    _planar.Upload(_owner._context,current.Bytes,asset.Width,current.Hd,current.Full);
                    if(Separate is { } targetPlane)
                    {
                        _owner._batch!.Begin(targetPlane.Image);
                        _owner._batch.Paint(_planar.Luma,new(0,0,_feed.Box.Width,_feed.Box.Height),planar:_planar);
                    }
                    _owner._queued=true;
                }
                else
                {
                    _convert??=new Nv12Converter(_owner._device,_owner._context,(uint)asset.Width,(uint)asset.Height,
                        (uint)Math.Clamp(asset.Fps,1,120),new(_feed.Box.Width,_feed.Box.Height),
                        new FrameRect(0,0,asset.Width,asset.Height),PausedVideo.Space(current.Hd,current.Full));
                    _owner._context.UpdateSubresource(_yuv!,0,null,Marshal.UnsafeAddrOfPinnedArrayElement(current.Bytes,0),(uint)asset.Width,0);
                    _convert.Convert(_yuv!,Separate!.Image);
                }
                _prepared=current.Start;
                return (current.End-target)*9/1000;
            }
            finally {lock(_gate){_spare.Enqueue(current);Monitor.PulseAll(_gate);}}
        }

        internal void Present(int epoch,double submitted)
        {
            long pts=_prepared;
            _prepared=-1;
            if(pts<0 || _owner._closed || Volatile.Read(ref _epoch)!=epoch)return;
            if(Separate is { } plane)plane.Chain.Present(0,PresentFlags.None).CheckError();
            // All co-timed angles must use exactly the same spacing origin.
            _submitted=submitted;
            _lastEpoch=epoch;_lastPts=pts;
            long stamp=Stopwatch.GetTimestamp();
            if(_rendered>1)_maxInterval=Math.Max(_maxInterval,stamp-_lastPresent);
            _lastPresent=stamp;
            _rendered++;
        }

        public void Dispose()
        {
            _planar?.Dispose();
            _convert?.Dispose();_yuv?.Dispose();Separate?.Dispose();
        }
    }
}
