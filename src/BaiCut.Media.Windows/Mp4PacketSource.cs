using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

// Read the MP4's existing compressed-sample offsets once. No pixel data or
// disk index is generated. Only a single local, self-contained mdat and
// one unfragmented video track are eligible. Every failure falls back to MF.
internal sealed class Mp4PacketSource : IDisposable
{
    // A long recording can have hundreds of thousands of entries. Indexers,
    // jumps and export can share their immutable table, never a packet or
    // stream. Revalidate the movie bytes and data bounds on every open.
    private sealed record Entry(Mp4Movie Box,byte[] Digest,WeakReference<Mp4SampleTable> Table);
    private sealed class Lookup
    {
        private volatile Entry? _last;
        internal Mp4SampleTable Read(VideoAsset asset,Mp4Movie box,ReadOnlySpan<byte> movie)
        {
            var previous=_last;
            Span<byte> digest=stackalloc byte[32];
            SHA256.HashData(movie,digest);
            if(previous!=null && previous.Box==box && digest.SequenceEqual(previous.Digest)
                && previous.Table.TryGetTarget(out var existing))return existing;
            var table=Mp4SampleTable.Parse(movie,box.DataStart,box.DataEnd,asset.Width,asset.Height);
            _last=new(box,digest.ToArray(),new(table));
            return table;
        }
    }
    private static readonly ConditionalWeakTable<VideoAsset,Lookup> Tables=new();
    private readonly FileStream _file;
    private readonly byte[] _packet;
    internal Mp4SampleTable Table {get;}

    private Mp4PacketSource(FileStream file,Mp4SampleTable table)
    {
        _file=file;Table=table;
        _packet=GC.AllocateUninitializedArray<byte>(table.MaxSampleBytes+table.Header.Length,pinned:true);
    }

    internal static Mp4PacketSource? Open(VideoAsset source)
    {
        if(!LocalFrames.IsMovie(source.Path) ||
            !Path.IsPathFullyQualified(source.Path) || source.Path.StartsWith(@"\\",StringComparison.Ordinal))return null;
        FileStream? input=null;
        try
        {
            input=new FileStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.Read,64*1024,FileOptions.RandomAccess);
            if(Mp4Movie.Locate(input) is not { } box)return null;
            using var buffer=new DecodeBuffer(box.Bytes);
            var movie=buffer.Bytes;
            input.Position=box.Start+box.Header;
            input.ReadExactly(movie);
            source.ObserveLead(movie);
            var table=Tables.GetValue(source,static _=>new()).Read(source,box,movie);
            if(Math.Abs(table.DurationTicks-EditSession.Time(source.Duration).Ticks)>TimeSpan.TicksPerMillisecond)return null;
            var result=new Mp4PacketSource(input,table);
            input=null;
            return result;
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {return null;}
        finally{input?.Dispose();}
    }

    internal static Mp4PacketSource OpenCache(string path,CaptureSize size)
    {
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
        try
        {
            var box=Mp4Movie.Locate(file)??throw new InvalidDataException("Missing movie header.");
            using var data=new DecodeBuffer(box.Bytes);
            file.Position=box.Start+box.Header;
            file.ReadExactly(data.Bytes);
            return new(file,Mp4SampleTable.Parse(data.Bytes,box.DataStart,box.DataEnd,size.Width,size.Height));
        }
        catch{file.Dispose();throw;}
    }

    internal bool Read(int sample,bool key,out nint data,out int length,out long stamp,out long end)
    {
        var frame=Table.Frame(sample);
        stamp=frame.Stamp;end=frame.End;
        int offset=key?Table.Header.Length:0;
        if(key)Table.Header.CopyTo(_packet);
        if(_file.Position!=frame.Offset)_file.Position=frame.Offset;
        var packet=_packet.AsSpan(offset,frame.Bytes);
        _file.ReadExactly(packet);
        data=Marshal.UnsafeAddrOfPinnedArrayElement(_packet,0);
        length=offset+frame.Bytes;
        return Mp4SampleTable.ToAnnexB(packet,key,Table.Hevc);
    }

    // Expose only the current Annex B sample. The sink owns its own
    // copy before the next packet can reuse this bounded buffer.
    internal ArraySegment<byte> MuxPacket(int sample,bool key)
    {
        if(!Read(sample,key,out _,out int bytes,out _,out _))
            throw new InvalidDataException("A closed GOP was expected.");
        int skip=key?Table.Header.Length:0;
        return new(_packet,skip,bytes-skip);
    }

    internal bool Matches(int first,int other,Func<bool> cancelled,int limit=16*1024*1024)
    {
        const int block=64*1024;
        var scratch=ArrayPool<byte>.Shared.Rent(block*2);
        try
        {
            var handle=_file.SafeFileHandle;
            return Table.SamePackets(first,other,limit,(a,b,bytes)=>
            {
                while(bytes>0)
                {
                    if(cancelled())return false;
                    int size=Math.Min(bytes,block);
                    var left=scratch.AsSpan(0,size);
                    var right=scratch.AsSpan(block,size);
                    if(RandomAccess.Read(handle,left,a)!=size || RandomAccess.Read(handle,right,b)!=size ||
                        !left.SequenceEqual(right))return false;
                    bytes-=size;a+=size;b+=size;
                }
                return true;
            });
        }
        catch(IOException){return false;}
        finally{ArrayPool<byte>.Shared.Return(scratch);}
    }

    public void Dispose()=>_file.Dispose();
}
