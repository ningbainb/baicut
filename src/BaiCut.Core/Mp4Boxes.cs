using System.Buffers.Binary;

namespace BaiCut.Core;

internal static class Mp4Boxes
{
    internal static void Require(bool valid)
    {
        if(!valid)throw new InvalidDataException("Unsupported MP4 track layout.");
    }

    internal static int U32(ReadOnlySpan<byte> s,int offset)
    {
        Require(offset>=0 && offset<=s.Length-4);
        int value=BinaryPrimitives.ReadInt32BigEndian(s[offset..]);
        Require(value>=0);
        return value;
    }

    internal static ReadOnlySpan<byte> Next(ReadOnlySpan<byte> boxes)
    {
        int length=U32(boxes,0);
        Require(length>=8 && length<=boxes.Length);
        return boxes[..length];
    }

    internal static ReadOnlySpan<byte> Find(ReadOnlySpan<byte> boxes,ReadOnlySpan<byte> type,bool optional=false)
    {
        ReadOnlySpan<byte> found=default;
        int count=0;
        while(!boxes.IsEmpty)
        {
            Require(++count<=4096);
            var box=Next(boxes);
            boxes=boxes[box.Length..];
            if(!box[4..8].SequenceEqual(type))continue;
            Require(found.IsEmpty && box.Length>8);
            found=box[8..];
        }
        Require(optional || !found.IsEmpty);
        return found;
    }
}
