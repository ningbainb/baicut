using System.Diagnostics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

internal interface IOriginalRangeReader : IDisposable
{
    VideoAsset Source {get;}
    bool Hd {get;}
    bool FullRange {get;}
    bool Range(long start,long end,Action<MappedSubresource,int,long,long> save,Func<bool> abort);
}

// A project shares one producer, one disk budget and one source reader.
// Build independent two-second ranges in media (not timeline) time. A
// shuffled timeline never duplicates the underlying recording in memory.
public sealed partial class OriginalFrames : IDisposable
{
    private const long PageTicks=2*TimeSpan.TicksPerSecond;
    private const int FrameLimit=24_000;
    private const long Reserve=2L<<30;
    private readonly object _gate=new();
    private readonly Dictionary<Guid,VideoAsset> _media=[];
    private readonly Dictionary<PreviewPage,OriginalFramePage> _pages=[];
    private readonly HashSet<Guid> _short=[],_checked=[],_unavailable=[],_systemOnly=[];
    private readonly HashSet<PreviewPage> _failed=[],_ready=[],_accelerated=[];
    private readonly HashSet<Guid> _ordinaryOnly=[];
    internal SeekReferences References {get;}=new();
    public int ReferenceCount=>References.Count;
    public long ReferenceBytes=>References.Bytes;
    public int RepeatedGroups=>References.RepeatedGroups;
    public long SharedReferenceBytes=>References.SharedBytes;
    public PreviewPage[] Accelerated(){lock(_gate)return _accelerated.ToArray();}
    public event Action<OriginalFrames>? CoverageChanged;
    public PreviewPage[] Coverage(){lock(_gate)return _ready.ToArray();}
    // When decoding a cold target, avoid contending for the same GPU with
    // speculative work. Keep the decoder warm on brief pointer movements.
    private long _foregroundUntil;
    // Paused readers retire after 1.25–2.1 s. Avoid overlapping new
    // hardware pools. A decoder that is already open can resume earlier.
    private long _nextReader;
    public void PrioritizeSeek()
    {
        long now=Environment.TickCount64;
        Interlocked.Exchange(ref _foregroundUntil,now+515);
        Interlocked.Exchange(ref _nextReader,now+2290);
    }
    private bool ForegroundBusy=>Environment.TickCount64<Interlocked.Read(ref _foregroundUntil);
    private Queue<PreviewPage> _order=[];
    private PreviewPage? _producing;
    private PreviewFocus _focus;
    private int _count,_hits;
    private long _bytes,_access,_budget;
    private volatile bool _closed;
    private bool _running;
    private readonly ManualResetEventSlim _stop=new(false);
    private volatile bool _paused;
    private readonly PlaybackBudget _playbackBudget=new();
    private volatile bool _playbackBusy,_played,_sharingWithPortrait;
    private long _sampledAt=-1;
    private ulong _idle,_total;
    private bool _spare;
    public bool PlaybackBusy
    {
        get=>_playbackBusy;
        set
        {
            if(_playbackBusy==value)return;
            _playbackBudget.Reset();
            if(value)_played=true;
            References.Playing=value;
            _playbackBusy=value;
        }
    }

    public void ObservePlayback(global::Windows.Foundation.Collections.IPropertySet properties)
    {
        if(properties.ContainsKey("camera"))properties["playbackBudget"]=_playbackBudget;
    }

    public void PlaybackTick(long position,double speed)
    {
        if(_playbackBusy)_playbackBudget.Tick(Environment.TickCount64,position,speed);
    }

    [DllImport("kernel32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);

    // Only the index worker samples load. The UI sends a timestamp, never
    // waits for disk or for a system counter. A stalled UI lets the grant expire.
    private bool YieldIndex
    {
        get
        {
            if(Parked || CaptureActivity.Active)return true;
            if(!PlaybackBusy)return false;
            long now=Environment.TickCount64;
            if(!_playbackBudget.Allows(now) || Environment.ProcessorCount is <12 or >64)return true;
            if(now-_sampledAt>=400 || _sampledAt<0)
            {
                if(!GetSystemTimes(out var idle,out var kernel,out var user))return true;
                ulong total=kernel+user;
                _spare=_sampledAt>=0 && now-_sampledAt<=1200 && idle>=_idle && total>=_total &&
                    PlaybackBudget.Spare(Environment.ProcessorCount,idle-_idle,total-_total) && RoomForWorkspace();
                _idle=idle;_total=total;_sampledAt=now;
            }
            return !_spare;
        }
    }
    public volatile bool Parked;
    private bool YieldDevice=>Parked || PlaybackBusy || CaptureActivity.Active;
    private readonly TaskCompletionSource<byte[]?>[] _strip=Enumerable.Range(0,5)
        .Select(_=>new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
    public int ThumbHeight=>Math.Clamp((int)Math.Round(160d*Source.Height/Source.Width),36,260);
    public Task<byte[]?> Thumbnail(int index)=>_strip[index].Task;
    public VideoAsset Source {get;}
    public int Count=>Volatile.Read(ref _count);
    public int Hits=>Volatile.Read(ref _hits);
    public long Bytes=>Interlocked.Read(ref _bytes)+ReferenceBytes;
    public long BuildMs {get;private set;}
    public bool ShortGop=>IsShort(Source);
    public Task Worker {get;private set;}=Task.CompletedTask;
    public bool IsShort(VideoAsset source){lock(_gate)return _short.Contains(source.Id);}

    public static bool Eligible(VideoAsset source)=>LocalFrames.CanRead(source) &&
        (long)source.Width*source.Height>2560*1440 && source.Fps is >=1 and <=120 &&
        Path.IsPathFullyQualified(source.Path) && !source.Path.StartsWith(@"\\",StringComparison.Ordinal);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        internal uint Length,Load;
        internal ulong TotalPhysical,AvailablePhysical,TotalCommit,AvailableCommit;
        internal ulong TotalVirtual,AvailableVirtual,ExtendedVirtual;
    }

    [DllImport("kernel32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    public static bool RoomForWorkspace()
    {
        // GCMemoryInfo describes the last GC, which can predate unloading
        // several video devices. Check current physical/commit headroom
        // at trim or background page boundaries, never once per frame.
        MemoryStatus status=new(){Length=(uint)Marshal.SizeOf<MemoryStatus>()};
        return GlobalMemoryStatusEx(ref status) && status.Load<90 &&
            status.AvailablePhysical>=(1536UL<<20) && status.AvailableCommit>=(768UL<<20);
    }

    public OriginalFrames(VideoAsset source) { Source=source; }

    internal bool Complete(VideoAsset asset)
    {
        long pages=(EditSession.Time(asset.Duration).Ticks-1)/PageTicks+1;
        lock(_gate)
        {
            if(pages>_ready.Count)return false;
            for(long n=0;n<pages;n++)if(!_ready.Contains(new(asset.Id,n)))return false;
            return true;
        }
    }

    public void Plan(EditSnapshot edit,IReadOnlyDictionary<Guid,VideoAsset> assets,long position,
        IReadOnlyDictionary<Guid,StudioTrack> tracks)
    {
        const int maximum=512;
        _sharingWithPortrait=edit.Layers.Any(l=>l.Portrait is {Background:not PortraitBackground.Original});
        var primary=PreviewPages.Plan(edit.Clips.Select(c=>new Cut(c.Id,c.SourceId,c.Start,c.Length)),
            Math.Clamp(position,0,edit.Duration-1),maximum);
        var plans=new List<IReadOnlyList<PreviewPage>>{primary};
        var files=assets.Values.Where(Eligible).ToList();
        // Aliases of the main recording (including copied cuts) address the
        // same source pages. A separate UHD angle gets its own source clock.
        foreach(var group in edit.Layers.Where(l=>l.Kind==LayerType.Video && l.Opacity>0)
            .GroupBy(l=>l.MediaId))
        {
            if(!tracks.TryGetValue(group.Key,out var track) || !track.HighResolution)continue;
            var file=files.FirstOrDefault(f=>string.Equals(f.Path,track.Source,StringComparison.OrdinalIgnoreCase));
            if(file==null)
            {
                file=track.PreviewAsset(group.Key);
                if(file==null || !Eligible(file))continue;
                files.Add(file);
            }
            var cuts=new List<Cut>();
            long cursor=0,at=0;
            foreach(var layer in group.OrderBy(l=>l.Start))
            {
                long length=Math.Min(layer.Length,Math.Min(edit.Duration-layer.Start,file.Duration-layer.Offset));
                if(length<=0)continue;
                if(position>=layer.Start && position-layer.Start<length)cursor=at+position-layer.Start;
                cuts.Add(new(layer.Id,file.Id,layer.Offset,length));
                at+=length;
            }
            if(cuts.Count>0)plans.Add(PreviewPages.Plan(cuts,cursor,maximum));
        }
        var plan=plans.Count==1?primary:PreviewPages.Interleave(plans,maximum).ToArray();
        lock(_gate)
        {
            if(_closed)return;
            foreach(var file in files)_media.TryAdd(file.Id,file);
            _focus=default;
            _order=new(plan.Where(Candidate));
            StartLocked();
        }
    }

    // The first image in a freshly opened project is usually already
    // being decoded. Wait only on the seek worker, never on a user seek or
    // the dispatcher, to avoid a second 4K device at open.
    public void WaitForCover(VideoAsset asset,long sourceTime,Func<bool> obsolete)
    {
        if(sourceTime!=0)return;
        var key=new PreviewPage(asset.Id,0);
        long deadline=Environment.TickCount64+155;
        lock(_gate)
        {
            while(!_closed && _running && !_paused && !_short.Contains(asset.Id) && !obsolete() &&
                _media.ContainsKey(asset.Id) && (_producing==key || _producing==null && _order.TryPeek(out var next) && next==key) &&
                (!_pages.TryGetValue(key,out var page) || page.Count==0) && Environment.TickCount64<deadline)
                Monitor.Wait(_gate,12);
        }
    }

    private bool Candidate(PreviewPage key)=>_media.ContainsKey(key.Source) && !_short.Contains(key.Source)
        && !_unavailable.Contains(key.Source) && !_pages.ContainsKey(key) && !_accelerated.Contains(key) && !_failed.Contains(key);

    private void StartLocked()
    {
        if(_running || _closed || (_order.Count==0 && !_focus.Pending))return;
        _running=true;
        Worker=Task.Factory.StartNew(Build,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }

    // A settled miss gets priority over speculative work. No decoder or
    // filesystem operation runs on the dispatch thread or inside this lock.
    public void Request(VideoAsset source,long target,bool viewport=false)
    {
        var key=new PreviewPage(source.Id,Math.Max(0,target)/PageTicks);
        lock(_gate)
        {
            if(_closed)return;
            if(viewport)_focus.Hint(null);
            if(!Candidate(key) || key==_producing)return;
            if(viewport)_focus.Hint(key);else _focus.Seek(key);
            StartLocked();
        }
    }

    private bool Next(out PreviewPage key,out VideoAsset source)
    {
        List<OriginalFramePage>? retired=null;
        try
        {
        lock(_gate)
        {
            key=default;source=null!;
            while(!_closed)
            {
                if(!_focus.Take(out key,out bool urgent) && !_order.TryDequeue(out key))break;
                if(!Candidate(key))continue;
                source=_media[key.Source];
                // Do not churn through hours of footage once the budget is
                // used. Only a user's new working area can evict old pages.
                long space=Math.Min(_budget/3,Math.Max(64L<<20,_bytes/Math.Max(1,_pages.Count)*2));
                while(_pages.Count>0 && (Bytes+space>_budget || _count+256>FrameLimit))
                {
                    if(!urgent){_order.Clear();return false;}
                    var victim=_pages.MinBy(x=>x.Value.Access);
                    _pages.Remove(victim.Key);
                    _ready.Remove(victim.Key);
                    _bytes-=victim.Value.Bytes;_count-=victim.Value.Count;
                    (retired??=[]).Add(victim.Value);
                }
                _producing=key;
                return true;
            }
            return false;
        }
        }
        finally
        {
            if(retired!=null)
            {
                foreach(var page in retired)page.Dispose();
                CoverageChanged?.Invoke(this);
            }
        }
    }

    private void Discard(PreviewPage key)
    {
        OriginalFramePage? page;
        lock(_gate)
        {
            if(!_pages.Remove(key,out page))return;
            _ready.Remove(key);
            Interlocked.Add(ref _bytes,-page.Bytes);
            Interlocked.Add(ref _count,-page.Count);
        }
        page.Dispose();
    }

    private void Build()
    {
        var clock=Stopwatch.StartNew();
        IOriginalRangeReader? decoder=null;
        try
        {
            Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;
            string root=Path.GetPathRoot(Path.GetTempPath())!;
            var drive=new DriveInfo(root);
            var free=drive.AvailableFreeSpace;
            // At most 1/32 of free temp space, at most 4 GiB per project.
            _budget=Math.Min(4L<<30,free/32);
            if(free<Reserve || _budget<128L*1024*1024)return;
            OriginalFramePage.PackBuffers? buffers=null;
            while(!_closed)
            {
                // Let recording have the device. Drop the reader and partial
                // page, keep the plan, and resume without a second edit.
                if(YieldIndex)
                {
                    decoder?.Dispose();decoder=null;buffers=null;References.ReleaseScratch();
                    _paused=true;
                    if(_stop.Wait(300))break;
                    continue;
                }
                _paused=false;
                if(ForegroundBusy || decoder==null && Environment.TickCount64<Interlocked.Read(ref _nextReader))
                {
                    _stop.Wait(125);
                    continue;
                }
                // Leave headroom for interactive decoders. Discard hints but
                // retain the bounded plan until the next edit or viewport move.
                if(drive.AvailableFreeSpace<Reserve || !RoomForWorkspace())
                {
                    lock(_gate)_focus=default;
                    break;
                }
                if(!Next(out var key,out var source))break;
                try
                {
                    // Only an already recognized CPU reference stream may
                    // run during playback. Never start a GPU page, probe a
                    // new source or compete with an active recording.
                    if(PlaybackBusy && (!_checked.Contains(source.Id) || _ordinaryOnly.Contains(source.Id) ||
                       _systemOnly.Contains(source.Id) || !VideoSeekReader.Available || References.Count==0))
                    {
                        lock(_gate)if(!_closed)_order.Enqueue(key);
                        _stop.Wait(200);
                        continue;
                    }
                    if(decoder?.Source!=source)
                    {
                        decoder?.Dispose(); decoder=null;
                        if(_checked.Add(source.Id) && LocalFrames.HasShortGop(source))
                        {
                            lock(_gate)_short.Add(source.Id);
                            if(source==Source)CompleteStrip();
                            continue;
                        }
                        if(!_systemOnly.Contains(source.Id) && VideoSeekReader.Available)
                        {
                            try {decoder=new VideoSeekReader(source,background:true,compact:_played||_sharingWithPortrait);}
                            catch(Exception e) when(e is not OutOfMemoryException)
                            {
                                _systemOnly.Add(source.Id);
                                Debug.WriteLine("Background video reader unavailable: "+e.Message);
                            }
                        }
                        if(decoder==null && PlaybackBusy)
                        {
                            lock(_gate)if(!_closed)_order.Enqueue(key);
                            continue;
                        }
                        decoder??=new Decoder(source);
                    }
                    bool? sparse=decoder is VideoSeekReader video && !_ordinaryOnly.Contains(source.Id)
                        ? PrepareReferences(video,key,drive):null;
                    if(!(sparse??(!PlaybackBusy && Fill(decoder,key,buffers??=new OriginalFramePage.PackBuffers(),drive.AvailableFreeSpace-Reserve))) && !_closed)
                    {
                        Discard(key);
                        lock(_gate)
                        {
                            if(!_closed)_order.Enqueue(key);
                        }
                    }
                }
                catch(Exception e)
                {
                    Discard(key);
                    if(OutOfSpace(e))
                    {
                        // A high-entropy page can be larger than the previous
                        // average. Stop speculation instead of trying the
                        // rest of a long source repeatedly against a full disk.
                        lock(_gate){_order.Clear();_focus=default;}
                        break;
                    }
                    if(decoder is VideoSeekReader && e is not OutOfMemoryException)
                    {
                        _systemOnly.Add(source.Id);
                        decoder.Dispose();decoder=null;
                        lock(_gate)if(!_closed)_order.Enqueue(key);
                        continue;
                    }
                    Debug.WriteLine($"Preview range skipped: {e.Message}");
                    lock(_gate)
                    {
                        if(decoder==null || e is NotSupportedException)_unavailable.Add(source.Id);
                        _failed.Add(key);
                    }
                    decoder?.Dispose();decoder=null;
                }
                finally{lock(_gate)_producing=null;}
            }
        }
        catch(Exception e){Debug.WriteLine($"Original preview: {e.Message}");}
        finally
        {
            decoder?.Dispose();
            References.ReleaseScratch();
            CompleteStrip();
            lock(_gate)
            {
                BuildMs+=clock.ElapsedMilliseconds;
                _running=false;_producing=null;_paused=false;
                if(_closed || _budget<128L*1024*1024){_order.Clear();_focus=default;}
                else if(_focus.Pending)StartLocked();
            }
        }
    }

    private void CompleteStrip(){foreach(var tile in _strip)tile.TrySetResult(null);}

    private static bool OutOfSpace(Exception e)=>e is OriginalFramePage.FullException ||
        e is AggregateException group && group.Flatten().InnerExceptions.Any(ex=>ex is OriginalFramePage.FullException);

    partial void DeferredBlock();
    partial void Scanning(bool active);

    private bool? PrepareReferences(VideoSeekReader reader,PreviewPage key,DriveInfo drive)
    {
        var asset=reader.Source;
        long start=key.Page*PageTicks;
        long end=Math.Min(start+PageTicks,EditSession.Time(asset.Duration).Ticks);
        bool Abort()
        {
            while(!_closed && ForegroundBusy && !YieldIndex)_stop.Wait(50);
            if(PlaybackBusy&&_playbackBudget.DeferBlock(Environment.TickCount64))
            {
                DeferredBlock();
                _stop.Wait(2);
            }
            return _closed || YieldIndex;
        }
        long Room()=>Math.Min(Math.Min(_budget/2-ReferenceBytes,_budget-Bytes),drive.AvailableFreeSpace-Reserve);
        int Slot(long stamp,long until)
        {
            if(asset!=Source)return -1;
            for(int i=0;i<_strip.Length;i++)
            {
                if(_strip[i].Task.IsCompleted)continue;
                long t=EditSession.Time(asset.Duration*i/_strip.Length).Ticks;
                if(t>=stamp-50 && t<until)return i;
            }
            return -1;
        }
        void Thumbnail(MappedSubresource map,long stamp,long until)
        {
            int i=Slot(stamp,until);
            if(i>=0)_strip[i].TrySetResult(TimelineThumbnails.Downsample(map.DataPointer,
                asset.Width,asset.Height,asset.Width,asset.Height,160,ThumbHeight,reader.Hd,reader.FullRange));
        }
        bool? ready;
        try
        {
            Scanning(true);
            try {ready=reader.BuildReferences(start,end,References,Abort,Room,Thumbnail,(t,u)=>Slot(t,u)>=0);}
            finally {Scanning(false);}
        }
        catch(Exception ex) when(!OutOfSpace(ex) && ex is (IOException or InvalidDataException or NotSupportedException or
            AggregateException or EntryPointNotFoundException))
        {
            Debug.WriteLine("Seek reference fallback: "+ex.Message);
            ready=null;
        }
        if(ready==null)
        {
            _ordinaryOnly.Add(asset.Id);
            return null;
        }
        if(ready.Value)
        {
            lock(_gate)if(!_closed)_accelerated.Add(key);
            CoverageChanged?.Invoke(this);
        }
        return ready;
    }

    private bool Fill(IOriginalRangeReader decoder,PreviewPage key,OriginalFramePage.PackBuffers buffers,long free)
    {
        var source=decoder.Source;
        long begin=checked(key.Page*PageTicks),end=Math.Min(begin+PageTicks,EditSession.Time(source.Duration).Ticks);
        var info=new FileInfo(source.Path);
        long available=Math.Min(free,_budget-Bytes);
        if(available<=0)throw new OriginalFramePage.FullException();
        OriginalFramePage? page=null;
        void Save(MappedSubresource map,int rows,long stamp,long until)
        {
            int pitch=checked((int)map.RowPitch);
            if(map.DataPointer==0 || pitch<source.Width || pitch>8192 || rows<source.Height || rows>source.Height+63 ||
                (pitch&1)!=0 || (rows&1)!=0)throw new NotSupportedException("Unexpected GPU pitch.");
            if(_closed)return;
            if(page==null)
            {
                page=new(info,pitch,rows,decoder.Hd,decoder.FullRange);
                lock(_gate)
                {
                    if(_closed){page.Dispose();return;}
                    page.Access=++_access;
                    _pages.Add(key,page);
                }
            }
            if(source==Source)
            {
                for(int i=0;i<_strip.Length;i++)
                {
                    if(_strip[i].Task.IsCompleted)continue;
                    long sample=EditSession.Time(source.Duration*i/_strip.Length).Ticks;
                    if(sample<stamp-50 || sample>=until)continue;
                    _strip[i].TrySetResult(TimelineThumbnails.Downsample(map.DataPointer,source.Width,source.Height,
                        pitch,rows,160,ThumbHeight,decoder.Hd,decoder.FullRange));
                }
            }
            int before=page.Bytes;
            page.Append(map,rows,stamp,until,buffers,available);
            Interlocked.Add(ref _bytes,page.Bytes-before);
            Interlocked.Increment(ref _count);
            if(page.Count==1)lock(_gate)Monitor.PulseAll(_gate);
        }
        bool interrupted=false;
        bool Abort()
        {
            while(!_closed && ForegroundBusy && !Parked && !PlaybackBusy)_stop.Wait(50);
            return interrupted=_closed || YieldDevice;
        }
        if(begin>=end || !decoder.Range(begin,end,Save,Abort))
        {
            if(interrupted)return false;
            throw new InvalidDataException("No original samples in range.");
        }
        if(!_closed && page!=null && page.Covers(begin,end))
        {
            lock(_gate)if(!_closed)_ready.Add(key);
            CoverageChanged?.Invoke(this);
        }
        return true;
    }

    private sealed class Decoder : IOriginalRangeReader
    {
        public VideoAsset Source {get;}
        private readonly LocalFrames Reader;
        public bool Hd=>Reader.Hd;
        public bool FullRange=>Reader.FullRange;
        private readonly ID3D11Device _gpu;
        private readonly ID3D11DeviceContext _context;
        private readonly (ID3D11Texture2D? Plane,long Start,long End)[] _ring=new (ID3D11Texture2D?,long,long)[2];

        internal Decoder(VideoAsset source)
        {
            Source=source;
            _gpu=GraphicsDevices.Open();
            _context=_gpu.ImmediateContext;
            try
            {
                using var dxgi=_gpu.QueryInterface<IDXGIDevice>();
                _=dxgi.SetGPUThreadPriority(-1);
                using var guard=_context.QueryInterface<ID3D11Multithread>();
                guard.SetMultithreadProtected(true);
                Reader=new LocalFrames(source,_gpu);
            }
            catch{_context.Dispose();_gpu.Dispose();throw;}
        }

        public bool Range(long start,long end,Action<MappedSubresource,int,long,long> save,Func<bool> abort)
        {
            int queued=0,removed=0;
            void Drain()
            {
                var entry=_ring[removed++%_ring.Length];
                var plane=entry.Plane!;
                var map=_context.Map(plane,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
                try {save(map,(int)plane.Description.Height,entry.Start,entry.End);}
                finally {_context.Unmap(plane,0);}
            }
            void Queue(ID3D11Texture2D texture,uint slice)
            {
                int slot=queued%_ring.Length;
                var desc=texture.Description;
                var plane=_ring[slot].Plane;
                if(plane==null)
                {
                    desc.ArraySize=1;
                    desc.Usage=ResourceUsage.Staging;
                    desc.BindFlags=BindFlags.None;
                    desc.MiscFlags=Vortice.Direct3D11.ResourceOptionFlags.None;
                    desc.CPUAccessFlags=CpuAccessFlags.Read;
                    plane=_gpu.CreateTexture2D(desc);
                }
                else if(plane.Description.Width!=desc.Width || plane.Description.Height!=desc.Height)
                    throw new NotSupportedException("Variable frame dimensions.");
                _ring[slot]=(plane,Reader.Stamp,Reader.End);
                _context.CopySubresourceRegion(plane,0,0,0,0,texture,slice);
                if(++queued-removed==_ring.Length)Drain();
            }
            while(queued<512)
            {
                if((queued&15)==0 && abort())return false;
                if(!Reader.Read(start,static ()=>false,static (_,_,_)=>throw new NotSupportedException(),Queue,
                    sequential:queued!=0))break;
                if(Reader.End+50>=end)break;
            }
            while(removed<queued)Drain();
            return queued>0;
        }
        public void Dispose()
        {
            foreach(var item in _ring)item.Plane?.Dispose();
            Reader.Dispose();_context.Dispose();_gpu.Dispose();
        }
    }

    internal bool TryReadAlias(VideoAsset alias,long target,Func<bool> cancelled,ref DecodeBuffer? unpacked,ref byte[]? scratch,
        Action<nint,int,int,bool,bool> emit)
    {
        VideoAsset? source;
        lock(_gate)source=_media.Values.FirstOrDefault(a=>a.Width==alias.Width && a.Height==alias.Height &&
            string.Equals(a.Path,alias.Path,StringComparison.OrdinalIgnoreCase));
        return source!=null && TryRead(source,target,cancelled,ref unpacked,ref scratch,emit,false);
    }

    internal bool TryRead(VideoAsset asset,long target,Func<bool> cancelled,ref DecodeBuffer? unpacked,ref byte[]? scratch,
        Action<nint,int,int,bool,bool> emit,bool countHit=true)
    {
        OriginalFramePage page;
        lock(_gate)
        {
            if(_closed || !_media.TryGetValue(asset.Id,out var original) || original!=asset ||
                !_pages.TryGetValue(new(asset.Id,target/PageTicks),out page!))return false;
            page.Access=++_access;
        }
        if(!page.TryRead(asset,target,cancelled,ref unpacked,ref scratch,emit))return false;
        if(countHit)Interlocked.Increment(ref _hits);
        return true;
    }

    public void Dispose()
    {
        lock(_gate)
        {
            if(_closed)return;
            _closed=true;
            CoverageChanged=null;
            _ready.Clear();
            _stop.Set();
            CompleteStrip();
            var retired=_pages.Values.ToArray();
            _=Worker.ContinueWith(_=>
            {
                foreach(var page in retired)page.Dispose();
                References.Dispose();
                _stop.Dispose();
            },TaskScheduler.Default);
            _pages.Clear();
            _focus=default;
            _order.Clear();
        }
    }
}
