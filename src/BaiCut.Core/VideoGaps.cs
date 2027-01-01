using System.Buffers.Binary;
using static BaiCut.Core.Mp4Boxes;

namespace BaiCut.Core;

// Read presentation times, not packet order. No decoded frames or full PTS
// array. A static screen can legitimately have long intervals between updates.
public sealed record VideoGaps(int Count,IReadOnlyList<TimeSpan90> Worst)
{
    // MF's raw MP4 samples can include the composition delay before the
    // first displayed frame. Accept only one untrimmed unit-rate edit where
    // the first CTTS offset explains the entire lead. Never infer it from FPS.
    public static long ReorderingLead(ReadOnlySpan<byte> movie)
    {
        long lead=0;int tracks=0;bool found=false;
        while(!movie.IsEmpty)
        {
            if(++tracks>256)return 0;
            var box=Next(movie);movie=movie[box.Length..];
            if(!box[4..8].SequenceEqual("trak"u8))continue;
            var track=box[8..];
            var media=Find(track,"mdia"u8);
            var handler=Find(media,"hdlr"u8);
            if(handler.Length<12||!handler[8..12].SequenceEqual("vide"u8))continue;
            if(found)return 0;
            found=true;
            var edits=Find(track,"edts"u8,true);
            if(edits.IsEmpty)return 0;
            var edit=Find(edits,"elst"u8);
            if(edit.Length!=20||U32(edit,0)!=0||U32(edit,4)!=1||U32(edit,16)!=65536)return 0;
            int start=U32(edit,12);
            if(start==0)return 0;
            var h=Find(media,"mdhd"u8);
            int version=U32(h,0);
            if(version is not (0 or 0x01000000))return 0;
            int scale=U32(h,version==0?12:20);
            if(scale<=0||start>scale/4)return 0;
            var table=Find(Find(media,"minf"u8),"stbl"u8);
            var ctts=Find(table,"ctts"u8,true);
            if(ctts.Length<16||ctts.Length%8!=0||U32(ctts,0)!=0||
               U32(ctts,4)!=ctts.Length/8-1||U32(ctts,8)==0||U32(ctts,12)!=start)return 0;
            lead=((long)start*TimeSpan.TicksPerSecond+scale/2)/scale;
        }
        return lead;
    }

    public static VideoGaps Read(ReadOnlySpan<byte> movie,long from,long until,CancellationToken token=default)
    {
        Require(from>=0 && until>from && Find(movie,"mvex"u8,true).IsEmpty);
        VideoGaps? found=null;
        int boxes=0;
        while(!movie.IsEmpty)
        {
            Require(++boxes<=4096);
            var box=Next(movie);
            movie=movie[box.Length..];
            if(!box[4..8].SequenceEqual("trak"u8))continue;
            var track=box[8..];
            var media=Find(track,"mdia"u8);
            var handler=Find(media,"hdlr"u8);
            Require(handler.Length>=12);
            if(!handler[8..12].SequenceEqual("vide"u8))continue;
            Require(found==null);
            var header=Find(media,"mdhd"u8);
            int version=U32(header,0);
            Require(version is 0 or 0x01000000);
            int scale=U32(header,version==0?12:20);
            Require(scale is >0 and <=10000000);
            var edits=Find(track,"edts"u8,true);
            int origin=0;
            if(!edits.IsEmpty)
            {
                var list=Find(edits,"elst"u8);
                Require(list.Length==20 && U32(list,0)==0 && U32(list,4)==1 && U32(list,16)==65536);
                origin=U32(list,12);
            }
            var table=Find(Find(media,"minf"u8),"stbl"u8);
            found=Inspect(Find(table,"stts"u8),Find(table,"ctts"u8,true),scale,origin,from,until,token);
        }
        return found??throw new InvalidDataException("Missing video track.");
    }

    private static VideoGaps Inspect(ReadOnlySpan<byte> runs,ReadOnlySpan<byte> offsets,int scale,int origin,
        long from,long until,CancellationToken token)
    {
        static void Check(ReadOnlySpan<byte> data)
        {
            Require(data.Length>=16 && data.Length%8==0 && U32(data,4)==data.Length/8-1);
        }
        Check(runs);
        Require(U32(runs,0)==0);
        bool reordered=!offsets.IsEmpty;
        if(reordered){Check(offsets);Require(U32(offsets,0) is 0 or 0x01000000);}
        var buffer=offsets.Length>16?new PriorityQueue<long,long>(33):null;
        var worst=new List<TimeSpan90>(9);
        long previous=long.MinValue,dts=0;
        int count=0,frames=0,left=0,entry=8,shift=0;
        void Present(long pts)
        {
            Require(pts>=previous && pts<100000000000000);
            if(previous>=0 && (pts-previous)*20>scale)
            {
                long start=(previous*90000+scale/2)/scale,end=(pts*90000+scale/2)/scale;
                if(start>=from && end<=until)
                {
                    count++;
                    int index=0;
                    while(index<worst.Count && worst[index].Length>=end-start)index++;
                    if(index<8)
                    {
                        worst.Insert(index,new(start,end));
                        if(worst.Count>8)worst.RemoveAt(8);
                    }
                }
            }
            previous=pts;
        }
        for(int i=8;i<runs.Length;i+=8)
        {
            int repeat=U32(runs,i),step=U32(runs,i+4);
            Require(repeat>0 && step>0 && repeat<=12000000-frames);
            for(int j=0;j<repeat;j++)
            {
                if((frames++&4095)==0)token.ThrowIfCancellationRequested();
                if(reordered)
                {
                    if(left==0)
                    {
                        left=U32(offsets,entry);
                        Require(left>0);
                        shift=offsets[0]==1?BinaryPrimitives.ReadInt32BigEndian(offsets[(entry+4)..]):U32(offsets,entry+4);
                        entry+=8;
                    }
                    left--;
                }
                long pts=dts+shift-origin;
                dts+=step;
                if(buffer==null)Present(pts);
                else
                {
                    buffer.Enqueue(pts,pts);
                    if(buffer.Count>32)Present(buffer.Dequeue());
                }
            }
        }
        if(reordered)Require(left==0 && entry==offsets.Length);
        while(buffer is {Count:>0})Present(buffer.Dequeue());
        return new(count,worst.AsReadOnly());
    }
}
