using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

// A bounded, disposable full-resolution seek index. Decode in presentation order,
// keeping each NV12 band exactly once while the pixels in that band are unchanged.
// Partial coverage is useful. Never round to a neighbour or delay a seek for a miss.
public sealed class OriginalFrames : IDisposable
{
    private const int Band=128*1024, Limit=256*1024*1024, FrameLimit=12_000;
    private readonly record struct Block(int Offset,int Bytes);
    private sealed record Frame(long Start,long End,Block[] Bands);
    private readonly object _gate=new();
    private readonly List<Frame> _frames=[];
    private SafeFileHandle? _store;
    private int _rows,_pitch,_hits,_written;
    private bool _full,_hd;
    private long _length,_modified;
    private volatile bool _closed;
    private readonly TaskCompletionSource<byte[]?>[] _strip=Enumerable.Range(0,5)
        .Select(_=>new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
    public int ThumbHeight=>Math.Clamp((int)Math.Round(160d*Source.Height/Source.Width),36,260);
    public Task<byte[]?> Thumbnail(int index)=>_strip[index].Task;
    public VideoAsset Source {get;}
    public int Count {get {lock(_gate)return _frames.Count;}}
    public int Hits=>Volatile.Read(ref _hits);
    public int Bytes=>Volatile.Read(ref _written);
    public long BuildMs {get;private set;}
    public bool ShortGop {get;private set;}
    public Task Worker {get;}

    public static bool Eligible(VideoAsset source) => LocalFrames.CanRead(source) &&
        (long)source.Width*source.Height>2560*1440 && source.Fps is >=1 and <=120 &&
        Path.IsPathFullyQualified(source.Path) && !source.Path.StartsWith(@"\\",StringComparison.Ordinal);
    public OriginalFrames(VideoAsset source)
    {
        Source=source;
        Worker=Task.Factory.StartNew(Build,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }

    private void Build()
    {
        var clock=Stopwatch.StartNew();
        try
        {
            Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;
            if(!Eligible(Source) || _closed || CaptureActivity.Active)return;
            ShortGop=LocalFrames.HasShortGop(Source);
            if(ShortGop)return;
            string file=Path.Combine(Path.GetTempPath(),"BaiCut-frames-"+Guid.NewGuid().ToString("N")+".tmp");
            if(new DriveInfo(Path.GetPathRoot(file)!).AvailableFreeSpace<1024L*1024*1024)return;
            var info=new FileInfo(Source.Path);
            _length=info.Length;_modified=info.LastWriteTimeUtc.Ticks;
            using var gpu=D3D11.D3D11CreateDevice(DriverType.Hardware,DeviceCreationFlags.BgraSupport|DeviceCreationFlags.VideoSupport,
                [FeatureLevel.Level_11_0]);
            using var dxgi=gpu.QueryInterface<IDXGIDevice>();
            _=dxgi.SetGPUThreadPriority(-1);
            using var context=gpu.ImmediateContext;
            using var guard=context.QueryInterface<ID3D11Multithread>();
            guard.SetMultithreadProtected(true);
            using var reader=new LocalFrames(Source,gpu);
            _full=reader.FullRange;_hd=reader.Hd;
            var handle=File.OpenHandle(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,
                FileOptions.RandomAccess|FileOptions.DeleteOnClose);
            lock(_gate)
            {
                if(_closed){handle.Dispose();return;}
                _store=handle;
            }
            byte[] previous=[],packed=new byte[BrotliEncoder.GetMaxCompressedLength(Band)];
            Frame? last=null;
            int written=0,nextTile=0;
            void Save(MappedSubresource map,int rows,long stamp,long end)
            {
                nint data=map.DataPointer;
                int pitch=checked((int)map.RowPitch);
                if(data==0 || pitch<Source.Width || pitch>8192 || rows<Source.Height || rows>Source.Height+63 ||
                    (pitch&1)!=0 || (rows&1)!=0)
                    throw new NotSupportedException("Unexpected GPU pitch or layout.");
                int bytes=checked(pitch*rows*3/2);
                if(last==null)
                {
                    _pitch=pitch;_rows=rows;
                    previous=GC.AllocateUninitializedArray<byte>(bytes);
                }
                else if(_pitch!=pitch || _rows!=rows || stamp<=last.Start)
                    throw new InvalidDataException("Discontinuous NV12 layout or timestamps.");
                if(nextTile<_strip.Length && stamp>=BaiCut.Core.EditSession.Time(Source.Duration*nextTile/_strip.Length).Ticks)
                {
                    var tile=TimelineThumbnails.Downsample(data,Source.Width,Source.Height,pitch,rows,160,ThumbHeight,_hd,_full);
                    _strip[nextTile++].TrySetResult(tile);
                }
                // Compare directly while mapped. Unchanged screen areas cost no
                // managed copies, compression or filesystem writes.
                ReadOnlySpan<byte> pixels=map.AsSpan(bytes);
                var blocks=last?.Bands;
                for(int offset=0,i=0;offset<bytes;offset+=Band,i++)
                {
                    int n=Math.Min(bytes-offset,Band);
                    var part=pixels.Slice(offset,n);
                    if(last!=null && part.SequenceEqual(previous.AsSpan(offset,n)))continue;
                    part.CopyTo(previous.AsSpan(offset,n));
                    if(_closed)return;
                    if(blocks==null)blocks=new Block[(bytes+Band-1)/Band];
                    else if(ReferenceEquals(blocks,last?.Bands))blocks=(Block[])blocks.Clone();
                    if(!BrotliEncoder.TryCompress(part,packed,out int size,quality:0,window:17) || size>Limit-written)
                        throw new IOException("Reached the lossless preview budget.");
                    RandomAccess.Write(handle,packed.AsSpan(0,size),written);
                    blocks[i]=new(written,size);
                    written+=size;
                }
                last=new Frame(stamp,end,blocks!);
                lock(_gate)
                {
                    if(_closed)return;
                    _frames.Add(last);
                    _written=written;
                }
            }
            // Queue a few copies ahead. Mapping the just-decoded surface immediately
            // would serialize the CPU with every submitted DXVA frame.
            var ring=new (ID3D11Texture2D? Plane,long Stamp,long End)[3];
            int queued=0,removed=0;
            void Drain()
            {
                var entry=ring[removed++%ring.Length];
                var plane=entry.Plane!;
                var map=context.Map(plane,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
                try {Save(map,(int)plane.Description.Height,entry.Stamp,entry.End);}
                finally {context.Unmap(plane,0);}
            }
            void Queue(ID3D11Texture2D texture,uint slice)
            {
                int slot=queued%ring.Length;
                var desc=texture.Description;
                var plane=ring[slot].Plane;
                if(plane==null)
                {
                    desc.ArraySize=1;
                    desc.Usage=ResourceUsage.Staging;
                    desc.BindFlags=BindFlags.None;
                    desc.MiscFlags=Vortice.Direct3D11.ResourceOptionFlags.None;
                    desc.CPUAccessFlags=CpuAccessFlags.Read;
                    plane=gpu.CreateTexture2D(desc);
                }
                else if(plane.Description.Width!=desc.Width || plane.Description.Height!=desc.Height)
                    throw new InvalidDataException("Variable frame dimensions.");
                ring[slot]=(plane,reader.Stamp,reader.End);
                context.CopySubresourceRegion(plane,0,0,0,0,texture,slice);
                if(++queued-removed==ring.Length)Drain();
            }
            bool Cancelled()=>_closed;
            try
            {
                for(int i=0;i<FrameLimit && !_closed;i++)
                {
                    if((i&15)==0 && CaptureActivity.Active)break;
                    if(!reader.Read(0,Cancelled,(_,_,_)=>throw new NotSupportedException(),Queue,sequential:true))break;
                }
                while(removed<queued && !_closed)Drain();
            }
            finally {foreach(var entry in ring)entry.Plane?.Dispose();}
        }
        // The Media Foundation path remains usable on unsupported media, low disk
        // space, cancellation or a driver failure. Only complete frames are published.
        catch(Exception e){Debug.WriteLine($"Original index: {e.GetType().Name} {e.Message}");}
        finally
        {
            BuildMs=clock.ElapsedMilliseconds;
            foreach(var tile in _strip)tile.TrySetResult(null);
        }
    }

    internal bool TryRead(VideoAsset asset,long target,Func<bool> cancelled,ref byte[]? unpacked,ref byte[]? scratch,
        Action<nint,int,int,bool,bool> emit)
    {
        if(_closed || !ReferenceEquals(asset,Source))return false;
        Frame frame;
        SafeFileHandle handle;
        lock(_gate)
        {
            if(_closed || _store==null || _frames.Count==0)return false;
            int low=0,high=_frames.Count;
            while(low+1<high)
            {
                int mid=(low+high)/2;
                if(_frames[mid].Start<=target+50)low=mid;
                else high=mid;
            }
            frame=_frames[low];
            if(target+50<frame.Start || target+50>=frame.End)return false;
            handle=_store;
        }
        try
        {
            var info=new FileInfo(asset.Path);
            if(info.Length!=_length || info.LastWriteTimeUtc.Ticks!=_modified)return false;
            int bytes=checked(_pitch*_rows*3/2);
            if(unpacked?.Length!=bytes)unpacked=GC.AllocateUninitializedArray<byte>(bytes,pinned:true);
            scratch??=new byte[BrotliEncoder.GetMaxCompressedLength(Band)];
            int offset=0;
            foreach(var block in frame.Bands)
            {
                if(_closed || cancelled())return false;
                int count=Math.Min(bytes-offset,Band);
                var input=scratch.AsSpan(0,block.Bytes);
                if(RandomAccess.Read(handle,input,block.Offset)!=input.Length ||
                    !BrotliDecoder.TryDecompress(input,unpacked.AsSpan(offset,count),out int actual) || actual!=count)return false;
                offset+=count;
            }
            if(offset!=bytes || cancelled() || _closed)return false;
        }
        catch(Exception e) when(e is IOException or ObjectDisposedException or UnauthorizedAccessException){return false;}
        emit(Marshal.UnsafeAddrOfPinnedArrayElement(unpacked,0),_pitch,_rows,_hd,_full);
        GC.KeepAlive(unpacked);
        Interlocked.Increment(ref _hits);
        return true;
    }

    public void Dispose()
    {
        lock(_gate)
        {
            if(_closed)return;
            _closed=true;
            _frames.Clear();
            _store?.Dispose();
            _store=null;
        }
    }
}
