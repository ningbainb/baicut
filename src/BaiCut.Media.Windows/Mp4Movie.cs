using System.Buffers.Binary;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

internal readonly record struct Mp4Movie(long Start,int Header,int Bytes,long DataStart,long DataEnd)
{
    // One ordinary MP4. Only read the headers of top-level boxes, even
    // when mdat uses the 64-bit extended size on multi-hour exports.
    internal static Mp4Movie? Locate(FileStream input)
    {
        long length=input.Length,begin=-1,end=-1,start=-1;
        int prefix=0,bytes=0,boxes=0;
        Span<byte> header=stackalloc byte[16];
        while(input.Position<length)
        {
            if(++boxes>256 || length-input.Position<8)return null;
            long position=input.Position;
            input.ReadExactly(header[..8]);
            long size=BinaryPrimitives.ReadUInt32BigEndian(header);
            if(size==1)
            {
                if(length-input.Position<8)return null;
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
                long count=position+size-input.Position;
                if(start!=-1 || count is <8 or >32*1024*1024)return null;
                start=position;prefix=(int)(input.Position-position);bytes=(int)count;
            }
            else if(type.SequenceEqual("moof"u8))return null;
            input.Position=position+size;
        }
        return start<0 || begin<0?null:new(start,prefix,bytes,begin,end);
    }

    internal static byte[] Metadata(string path)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.RandomAccess);
        if(Locate(file) is not { } box)throw new InvalidDataException();
        var metadata=GC.AllocateUninitializedArray<byte>(box.Bytes);
        file.Position=box.Start+box.Header;
        file.ReadExactly(metadata);
        return metadata;
    }

    internal static int AudioLead(string path)
    {
        if(!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\",StringComparison.Ordinal) ||
            Path.GetExtension(path).ToLowerInvariant() is not (".mp4" or ".m4a" or ".mov" or ".m4v"))return 0;
        try { return AacEdit.LeadAt48K(Metadata(path)); }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {return 0;}
    }
}

public static partial class EditorMedia
{
    public static Task<VideoGaps> LongFrames(string path,long from,long until,CancellationToken token=default) =>
        Task.Run(()=>VideoGaps.Read(Mp4Movie.Metadata(path),from,until,token),token);
}
