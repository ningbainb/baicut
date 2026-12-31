using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

// Read the MP4's existing compressed-sample offsets once. No pixel data or
// disk index is generated. Only a single local, self-contained mdat and
// one unfragmented video track are eligible. Every failure falls back to MF.
internal sealed class AvcPacketSource : IDisposable
{
    private readonly FileStream _file;
    private readonly byte[] _packet;
    internal AvcSampleTable Table {get;}

    private AvcPacketSource(FileStream file,AvcSampleTable table)
    {
        _file=file;Table=table;
        _packet=GC.AllocateUninitializedArray<byte>(table.MaxSampleBytes+table.Header.Length,pinned:true);
    }

    internal static AvcPacketSource? Open(VideoAsset source)
    {
        if(!Path.GetExtension(source.Path).Equals(".mp4",StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathFullyQualified(source.Path) || source.Path.StartsWith(@"\\",StringComparison.Ordinal))return null;
        FileStream? input=null;
        try
        {
            input=new FileStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.Read,64*1024,FileOptions.RandomAccess);
            long length=input.Length,begin=-1,end=-1;
            byte[]? movie=null;
            Span<byte> header=stackalloc byte[16];
            int boxes=0;
            while(input.Position<length)
            {
                if(++boxes>256)return null;
                long position=input.Position;
                input.ReadExactly(header[..8]);
                long size=BinaryPrimitives.ReadUInt32BigEndian(header);
                if(size==1)
                {
                    input.ReadExactly(header[8..]);
                    size=BinaryPrimitives.ReadInt64BigEndian(header[8..]);
                }
                if(size<input.Position-position || size>length-position)return null;
                var type=header[4..8];
                if(type.SequenceEqual("mdat"u8))
                {
                    if(begin!=-1)return null;
                    begin=input.Position;end=position+size;
                }
                else if(type.SequenceEqual("moov"u8))
                {
                    long bytes=position+size-input.Position;
                    if(movie!=null || bytes is <8 or >32*1024*1024)return null;
                    movie=GC.AllocateUninitializedArray<byte>((int)bytes);
                    input.ReadExactly(movie);
                }
                else if(type.SequenceEqual("moof"u8))return null;
                input.Position=position+size;
            }
            if(movie==null || begin<0)return null;
            var table=AvcSampleTable.Parse(movie,begin,end,source.Width,source.Height);
            if(Math.Abs(table.DurationTicks-EditSession.Time(source.Duration).Ticks)>TimeSpan.TicksPerMillisecond)return null;
            var result=new AvcPacketSource(input,table);
            input=null;
            return result;
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {return null;}
        finally{input?.Dispose();}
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
        return AvcSampleTable.ToAnnexB(packet,key);
    }

    public void Dispose()=>_file.Dispose();
}
