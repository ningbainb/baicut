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
            // The limit is per device, shared by all flip chains. Each
            // feed may issue one Present on the same master-clock tick.
            dxgi.MaximumFrameLatency=(uint)Math.Clamp(feeds.Count,1,6);
            using var adapter=dxgi.GetAdapter();
            using var factory=adapter.GetParent<IDXGIFactory2>();
            long allBytes=feeds.Sum(f=>(long)f.Source.Width*f.Source.Height*3/2);
            int depth=(int)Math.Clamp((20L<<20)/Math.Max(1,allBytes),3,8);
            foreach(var feed in feeds)_planes.Add(new Plane(this,factory,feed,depth));
        }
        catch{DisposeResources();throw;}
    }

    public bool Parked {get{lock(_clockLock)return _parked;}}
    public int[] Presented()=>_planes.Select(plane=>plane.Presented).ToArray();
    public object[] Cadence()=>_planes.Select(plane=>plane.Cadence()).ToArray();
    public nint Chain(int index)=>_planes[index].Chain.NativePointer;
    public void Resize(int index,double width,double height)=>_planes[index].Resize(width,height);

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
        _context.Dispose();_device.Dispose();_wake.Dispose();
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
        private readonly ID3D11Texture2D _back,_yuv;
        private Nv12Converter? _convert;
        private int _epoch;
        private long _requested=-1;
        private bool _pending,_retire;
        private long _lastPresent,_lastPts,_maxInterval;
        private int _lastEpoch=-1;
        private double _submitted;
        private int _rendered,_late;
        internal int Presented=>Volatile.Read(ref _rendered);
        internal object Cadence()=>new{displayed=_rendered,superseded=_late,
            longestIntervalMs=Math.Round(Interlocked.Read(ref _maxInterval)*1000d/Stopwatch.Frequency,2)};
        internal readonly IDXGISwapChain1 Chain;
        internal Task Worker {get;private set;}=Task.CompletedTask;

        internal Plane(AngleSurface owner,IDXGIFactory2 factory,Feed feed,int maximum)
        {
            _owner=owner;_feed=feed;
            var asset=feed.Source;
            _end=EditSession.Time(Math.Min(asset.Duration,feed.Layer.Offset+feed.Layer.Length)).Ticks;
            int size=checked(asset.Width*asset.Height*3/2);
            int capacity=Math.Min(maximum,Math.Clamp((int)Math.Ceiling(asset.Fps*.18),3,8));
            for(int i=0;i<capacity;i++)_spare.Enqueue(new Slot(size));
            try
            {
                Chain=factory.CreateSwapChainForComposition(owner._device,new SwapChainDescription1{
                    Width=(uint)feed.Box.Width,Height=(uint)feed.Box.Height,Format=Format.B8G8R8A8_UNorm,
                    SampleDescription=new SampleDescription(1,0),BufferUsage=Usage.RenderTargetOutput,
                    BufferCount=2,Scaling=Scaling.Stretch,SwapEffect=SwapEffect.FlipSequential,AlphaMode=AlphaMode.Ignore
                },null);
                _back=Chain.GetBuffer<ID3D11Texture2D>(0);
                _yuv=owner._device.CreateTexture2D(new Texture2DDescription{
                    Width=(uint)asset.Width,Height=(uint)asset.Height,MipLevels=1,ArraySize=1,
                    Format=Format.NV12,SampleDescription=new SampleDescription(1,0),BindFlags=BindFlags.Decoder
                });
            }
            catch{Dispose();throw;}
        }

        internal void Resize(double width,double height)
        {
            if(width<=0 || height<=0)return;
            using var surface=Chain.QueryInterface<IDXGISwapChain2>();
            surface.MatrixTransform=System.Numerics.Matrix3x2.CreateScale((float)(width/_feed.Box.Width),(float)(height/_feed.Box.Height));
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
                    if(current!=null){_spare.Enqueue(current);_late++;}
                    current=_ready.Dequeue();
                }
                if(current==null)return _ready.TryPeek(out var future)?(future.Start-target)*9/1000:9000;
            }
            try
            {
                var asset=_feed.Source;
                _convert??=new Nv12Converter(_owner._device,_owner._context,(uint)asset.Width,(uint)asset.Height,
                    (uint)Math.Clamp(asset.Fps,1,120),new(_feed.Box.Width,_feed.Box.Height),
                    new FrameRect(0,0,asset.Width,asset.Height),PausedVideo.Space(current.Hd,current.Full));
                _owner._context.UpdateSubresource(_yuv,0,null,Marshal.UnsafeAddrOfPinnedArrayElement(current.Bytes,0),(uint)asset.Width,0);
                _convert.Convert(_yuv,_back);
                if(!_owner._closed && Volatile.Read(ref _epoch)==epoch)
                {
                    Chain.Present(0,PresentFlags.None).CheckError();
                    // Base spacing on the start of this common pass. Driver
                    // queue time must not accumulate for the later planes.
                    _submitted=submitted;
                    _lastEpoch=epoch;_lastPts=current.Start;
                    long stamp=Stopwatch.GetTimestamp();
                    // Exclude the very first frame, held before play begins.
                    if(_rendered>1)_maxInterval=Math.Max(_maxInterval,stamp-_lastPresent);
                    _lastPresent=stamp;
                    _rendered++;
                }
                return (current.End-target)*9/1000;
            }
            finally {lock(_gate){_spare.Enqueue(current);Monitor.PulseAll(_gate);}}
        }

        public void Dispose()
        {
            _convert?.Dispose();_yuv?.Dispose();_back?.Dispose();Chain?.Dispose();
        }
    }
}
