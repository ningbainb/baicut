using System.IO.Compression;
using BaiCut.Core;
using Microsoft.Win32.SafeHandles;
using Vortice.Direct3D11;

namespace BaiCut.Media.Windows;

// Ephemeral, per-project, single-writer reference storage. A directory entry
// becomes visible only after all compressed bands have been written. The
// file contains no native objects. Its open handle is never loaded by path.
internal sealed class SeekReferences : IDisposable
{
    private const int Band=128*1024,Lanes=3;
    private static readonly int MaxBlock=BrotliEncoder.GetMaxCompressedLength(Band);
    private readonly record struct Block(long Offset,int Length);
    private sealed record Snapshot(long SourceSize,long Modified,int Length,Block[] Parts);
    // One bounded dictionary per compression lane. A hash only suggests a
    // candidate. Share an extent only after comparing every compressed byte.
    private const int MaxCandidates=12_288;
    private readonly Dictionary<(int,int),Block>[] _candidates=[new(),new(),new()];
    private long _shared;
    internal long SharedBytes=>Interlocked.Read(ref _shared);
    private readonly object _gate=new();
    private readonly Dictionary<(Guid,int),Snapshot> _entries=[];
    private readonly HashSet<(Guid,int)> _groups=[];
    private SafeFileHandle? _file;
    private long _bytes;
    private byte[]? _writeBuffer;
    private bool _closed;

    internal long Bytes=>Interlocked.Read(ref _bytes);
    internal int Count{get{lock(_gate)return _entries.Count;}}
    internal bool Finished(Guid source,int first){lock(_gate)return _groups.Contains((source,first));}
    private readonly Dictionary<(Guid,int),int> _layouts=[];
    private int _repeated;
    internal int RepeatedGroups=>Volatile.Read(ref _repeated);

    internal void Finish(Guid source,int first,int layout)
    {
        lock(_gate)
        {
            if(_closed)return;
            _groups.Add((source,first));
            _layouts.TryAdd((source,layout),first);
        }
    }

    // A click may reach a repeated section before the background scan. Keep
    // lookup read-only. The output timestamp and new packets stay on this take.
    internal int RepeatOrigin(Guid source,int first,Mp4PacketSource input,Func<bool> cancelled)
    {
        int layout=input.Table.PacketLayout(first);
        int prior;
        lock(_gate)
            if(_closed || !_layouts.TryGetValue((source,layout),out prior) || first==prior)return -1;
        return input.Matches(first,prior,cancelled,4*1024*1024)?prior:-1;
    }

    // Only the background writer calls this. No file access or decoder
    // allocations while the foreground seek thread needs the index lock.
    internal bool ShareGroup(Guid source,int first,int layout,Mp4PacketSource input,Func<bool> abort)
    {
        int prior;
        lock(_gate)
            if(_closed || !_layouts.TryGetValue((source,layout),out prior) || first==prior)return false;
        if(!input.Matches(first,prior,abort))return false;
        int step=Mp4SampleTable.ReferenceStep(input.Table.Hevc);
        int count=input.Table.GroupEnd(first)-first;
        lock(_gate)
        {
            if(_closed || _groups.Contains((source,first)) || _entries.Count+(count-1)/step>4096)return false;
            for(int d=step;d<count;d+=step)
                if(!_entries.ContainsKey((source,prior+d)))return false;
            long bytes=0;
            for(int d=step;d<count;d+=step)
            {
                var entry=_entries[(source,prior+d)];
                if(_entries.TryAdd((source,first+d),entry))
                    foreach(var part in entry.Parts)bytes+=part.Length;
            }
            _groups.Add((source,first));
            Interlocked.Add(ref _shared,bytes);
            ++_repeated;
            return true;
        }
    }
    internal volatile bool Playing;
    internal void ReleaseScratch()
    {
        if(_writeBuffer==null)return;
        _writeBuffer=null;
        for(int n=0;n<Lanes;n++)_candidates[n]=new();
    }
    internal int Previous(Guid id,int first,int preferred,int step)
    {
        // A partially prepared GOP may already save most of the walk.
        lock(_gate)
        {
            if(!_closed)for(int i=preferred;i>first;i-=step)
                if(_entries.ContainsKey((id,i)))return i;
            return -1;
        }
    }

    internal void Save(VideoAsset source,FileInfo media,int index,nint memory,int size,long available)
    {
        int pixels=checked(source.Width*source.Height);
        if(memory==0 || size<pixels*3/2 || size>pixels*2)throw new InvalidDataException();
        lock(_gate)
        {
            if(_closed || _entries.ContainsKey((source.Id,index)))return;
            if(_entries.Count>=4096 || available<=0)throw new OriginalFramePage.FullException();
        }
        var file=_file??=File.OpenHandle(Path.Combine(Path.GetTempPath(),"BaiCut-refs-"+Guid.NewGuid().ToString("N")+".tmp"),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,FileOptions.RandomAccess|FileOptions.DeleteOnClose);
        long start=Bytes;
        var pieces=new Block[(size+Band-1)/Band];
        var scratch=_writeBuffer??=GC.AllocateUninitializedArray<byte>(2*MaxBlock*Lanes);
        int written=0,shared=0;
        void Pack(int lane)
        {
            var sourceBytes=new MappedSubresource(memory,0,(uint)size).AsSpan(size);
            var temp=scratch.AsSpan(lane*MaxBlock,MaxBlock);
            var comparison=scratch.AsSpan((lane+Lanes)*MaxBlock,MaxBlock);
            var candidates=_candidates[lane];
            for(int i=lane;i<pieces.Length;i+=Lanes)
            {
                int n=Math.Min(Band,size-i*Band);
                if(!BrotliEncoder.TryCompress(sourceBytes.Slice(i*Band,n),temp,out int length,quality:0,window:17))
                    throw new IOException("Could not compress a reference.");
                var hash=new HashCode();
                hash.AddBytes(temp[..length]);
                var key=(length,hash.ToHashCode());
                if(candidates.TryGetValue(key,out var prior) &&
                   RandomAccess.Read(file,comparison[..length],prior.Offset)==length &&
                   comparison[..length].SequenceEqual(temp[..length]))
                {
                    pieces[i]=prior;
                    Interlocked.Add(ref shared,length);
                    continue;
                }
                int end=Interlocked.Add(ref written,length);
                if(end>available)throw new OriginalFramePage.FullException();
                pieces[i]=new(start+end-length,length);
                RandomAccess.Write(file,temp[..length],pieces[i].Offset);
                if(candidates.Count>=MaxCandidates)candidates.Clear();
                candidates[key]=pieces[i];
            }
        }
        // Keep compression on the below-normal index thread during
        // playback. Foreground restores still use every decompression lane.
        try
        {
            if(Playing)for(int i=0;i<Lanes;i++)Pack(i);
            else Parallel.For(0,Lanes,Pack);
        }
        catch
        {
            ReleaseScratch();
            RandomAccess.SetLength(file,start);
            throw;
        }
        lock(_gate)
        {
            if(_closed)return;
            _entries.Add((source.Id,index),new(media.Length,media.LastWriteTimeUtc.Ticks,size,pieces));
            Interlocked.Add(ref _bytes,written);
            Interlocked.Add(ref _shared,shared);
        }
    }

    internal bool Restore(VideoAsset source,int index,Func<int,nint> allocate,ref byte[]? buffer,Func<bool> cancelled)
    {
        SafeFileHandle file;
        Snapshot entry;
        lock(_gate)
        {
            if(_closed || _file==null || !_entries.TryGetValue((source.Id,index),out entry!))return false;
            file=_file;
        }
        try
        {
            var info=new FileInfo(source.Path);
            if(cancelled() || info.Length!=entry.SourceSize || info.LastWriteTimeUtc.Ticks!=entry.Modified)return false;
            var ptr=allocate(entry.Length);
            if(ptr==0)return false;
            byte[] scratch=buffer??=GC.AllocateUninitializedArray<byte>(MaxBlock*Lanes);
            int failed=0;
            void Unpack(int lane)
            {
                var temp=scratch.AsSpan(lane*MaxBlock,MaxBlock);
                var output=new MappedSubresource(ptr,0,(uint)entry.Length).AsSpan(entry.Length);
                for(int i=lane;i<entry.Parts.Length;i+=Lanes)
                {
                    if(cancelled() || Volatile.Read(ref failed)!=0){Interlocked.Exchange(ref failed,1);return;}
                    var part=entry.Parts[i];
                    int count=Math.Min(Band,entry.Length-i*Band);
                    if(RandomAccess.Read(file,temp[..part.Length],part.Offset)!=part.Length ||
                        !BrotliDecoder.TryDecompress(temp[..part.Length],output.Slice(i*Band,count),out int n) || n!=count)
                    {
                        Interlocked.Exchange(ref failed,1);
                        return;
                    }
                }
            }
            Parallel.For(0,Lanes,Unpack);
            return failed==0 && !cancelled();
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ObjectDisposedException or AggregateException)
        {return false;}
    }

    public void Dispose()
    {
        lock(_gate){_closed=true;_entries.Clear();_groups.Clear();_layouts.Clear();}
        _file?.Dispose();_writeBuffer=null;
    }
}
