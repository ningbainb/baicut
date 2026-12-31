using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Vortice.Direct3D11;

namespace BaiCut.Media.Windows;

// Short, independently disposable source-time ranges. The reader may use a
// published frame while the producer appends the rest of this page. There
// is no in-memory compressed video or chain of deltas to decode on a seek.
internal sealed class OriginalFramePage : IDisposable
{
    private const int Band=128*1024;
    private static readonly int MaxBlock=BrotliEncoder.GetMaxCompressedLength(Band);
    private readonly record struct Block(int Offset,int Bytes);
    private sealed record Frame(long Start,long End,Block[] Bands);
    private readonly List<Frame> _frames=[];
    private readonly SafeFileHandle _file;
    private readonly long _length,_modified;
    private readonly int _pitch,_rows;
    private readonly bool _hd,_full;
    private int _written;
    internal long Access;
    internal int Count => _frames.Count;
    internal int Bytes => Volatile.Read(ref _written);
    internal bool Covers(long start,long end)
    {
        lock(_frames)
        {
            if(_frames.Count==0 || _frames[0].Start>start+50 || _frames[^1].End+50<end)return false;
            for(int i=1;i<_frames.Count;i++)if(_frames[i-1].End+50<_frames[i].Start)return false;
            return true;
        }
    }

    internal OriginalFramePage(FileInfo media,int pitch,int rows,bool hd,bool full)
    {
        _length=media.Length;_modified=media.LastWriteTimeUtc.Ticks;
        _pitch=pitch;_rows=rows;_hd=hd;_full=full;
        _file=File.OpenHandle(Path.Combine(Path.GetTempPath(),"BaiCut-frames-"+Guid.NewGuid().ToString("N")+".tmp"),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,FileOptions.RandomAccess|FileOptions.DeleteOnClose);
    }

    internal sealed class FullException() : IOException("Preview storage is full.");

    internal sealed class PackBuffers
    {
        internal byte[] Previous=[];
        internal byte[][] Scratch=[];
        internal void Fit(int size,int lanes)
        {
            if(Previous.Length<size)Previous=GC.AllocateUninitializedArray<byte>(size);
            if(Scratch.Length<lanes)Scratch=Enumerable.Range(0,lanes)
                .Select(_=>GC.AllocateUninitializedArray<byte>(MaxBlock)).ToArray();
        }
    }

    internal void Append(MappedSubresource map,int rows,long start,long end,PackBuffers buffers,long allowance)
    {
        int bytes=checked(_pitch*_rows*3/2);
        if(map.RowPitch!=_pitch || _rows!=rows || end<=start)throw new InvalidDataException("Frame layout changed.");
        Frame? last=_frames.Count==0?null:_frames[^1];
        if(last!=null && start<=last.Start)throw new InvalidDataException("Discontinuous original timestamps.");
        int count=(bytes+Band-1)/Band;
        // Most frames of a screen recording are entirely unchanged.
        if(last!=null && map.AsSpan(bytes).SequenceEqual(buffers.Previous.AsSpan(0,bytes)))
        {
            lock(_frames)_frames.Add(new(start,end,last.Bands));
            return;
        }
        var blocks=new Block[count];
        int lanes=Environment.ProcessorCount>=8 ? 3 : 1;
        buffers.Fit(bytes,lanes);
        int position=_written;
        void Pack(int lane)
        {
            var temp=buffers.Scratch[lane];
            var pixels=map.AsSpan(bytes);
            int until=count*(lane+1)/lanes;
            for(int i=count*lane/lanes;i<until;i++)
            {
                int offset=i*Band,n=Math.Min(Band,bytes-offset);
                var part=pixels.Slice(offset,n);
                var previous=buffers.Previous.AsSpan(offset,n);
                if(last!=null && part.SequenceEqual(previous)){blocks[i]=last.Bands[i];continue;}
                part.CopyTo(previous);
                if(!BrotliEncoder.TryCompress(part,temp,out int size,quality:0,window:17))
                    throw new IOException("NV12 band compression failed.");
                int head=Interlocked.Add(ref position,size)-size;
                if(head<0 || (long)head+size>Math.Min(int.MaxValue,allowance))throw new FullException();
                RandomAccess.Write(_file,temp.AsSpan(0,size),head);
                blocks[i]=new(head,size);
            }
        }
        if(lanes>1)Parallel.For(0,lanes,Pack);else Pack(0);
        lock(_frames)
        {
            _frames.Add(new(start,end,blocks));
            _written=position;
        }
    }

    internal bool TryRead(VideoAsset source,long target,Func<bool> cancelled,
        ref byte[]? unpacked,ref byte[]? scratch,Action<nint,int,int,bool,bool> emit)
    {
        Frame frame;
        lock(_frames)
        {
            if(_frames.Count==0)return false;
            int low=0,high=_frames.Count;
            while(low+1<high)
            {
                int mid=(low+high)/2;
                if(_frames[mid].Start<=target+50)low=mid;
                else high=mid;
            }
            frame=_frames[low];
            if(target+50<frame.Start || target+50>=frame.End)return false;
        }
        try
        {
            var info=new FileInfo(source.Path);
            if(info.Length!=_length || info.LastWriteTimeUtc.Ticks!=_modified)return false;
            int bytes=checked(_pitch*_rows*3/2);
            if(unpacked==null || unpacked.Length<bytes)unpacked=GC.AllocateUninitializedArray<byte>(bytes,pinned:true);
            const int lanes=3;
            int workers=Environment.ProcessorCount>=8?lanes:1;
            var data=unpacked;
            var pool=scratch??=new byte[MaxBlock*workers];
            int failed=0;
            void Unpack(int lane)
            {
                var temp=pool.AsSpan(lane*MaxBlock,MaxBlock);
                int until=frame.Bands.Length*(lane+1)/workers;
                for(int i=frame.Bands.Length*lane/workers;i<until;i++)
                {
                    if(cancelled()){Interlocked.Exchange(ref failed,1);return;}
                    int offset=i*Band,n=Math.Min(Band,bytes-offset);
                    var block=frame.Bands[i];
                    var input=temp[..block.Bytes];
                    if(RandomAccess.Read(_file,input,block.Offset)!=block.Bytes ||
                       !BrotliDecoder.TryDecompress(input,data.AsSpan(offset,n),out int actual) || actual!=n)
                    {Interlocked.Exchange(ref failed,1);return;}
                }
            }
            if(workers>1)Parallel.For(0,workers,Unpack);else Unpack(0);
            if(failed!=0 || cancelled())return false;
        }
        catch(Exception e) when(e is IOException or ObjectDisposedException or UnauthorizedAccessException or AggregateException)
        {return false;}
        emit(Marshal.UnsafeAddrOfPinnedArrayElement(unpacked,0),_pitch,_rows,_hd,_full);
        GC.KeepAlive(unpacked);
        return true;
    }

    public void Dispose()=>_file.Dispose();
}
