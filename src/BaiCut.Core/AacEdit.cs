using static BaiCut.Core.Mp4Boxes;

namespace BaiCut.Core;

// Windows' MP4 source exposes the AAC priming samples starting at PTS 0
// for these files. Only accept a single, unit-rate edit that explains the
// surplus samples. Empty edits, retiming and ambiguous tracks keep MF time.
public static class AacEdit
{
    public static int LeadAt48K(ReadOnlySpan<byte> movie)
    {
        try
        {
            var mvhd=Find(movie,"mvhd"u8);
            int scale=U32(mvhd,12);
            Require(U32(mvhd,0)==0 && scale is >0 and <=10000000 && Find(movie,"mvex"u8,true).IsEmpty);
            int lead=0;
            while(!movie.IsEmpty)
            {
                var box=Next(movie);
                movie=movie[box.Length..];
                if(!box[4..8].SequenceEqual("trak"u8))continue;
                var track=box[8..];
                var mdia=Find(track,"mdia"u8);
                var hdlr=Find(mdia,"hdlr"u8);
                Require(hdlr.Length>=12);
                if(!hdlr[8..12].SequenceEqual("soun"u8))continue;
                Require(lead==0);
                var edits=Find(track,"edts"u8,true);
                if(edits.IsEmpty)return 0;
                var list=Find(edits,"elst"u8);
                Require(list.Length==20 && U32(list,0)==0 && U32(list,4)==1 && U32(list,16)==65536);
                int duration=U32(list,8),start=U32(list,12);
                var info=Find(mdia,"mdhd"u8);
                int rate=U32(info,12),samples=U32(info,16);
                Require(U32(info,0)==0 && rate is >=8000 and <=96000 &&
                    duration>0 && start>0 && start<=rate/8 && samples>start);
                var table=Find(Find(mdia,"minf"u8),"stbl"u8);
                var desc=Find(table,"stsd"u8);
                var times=Find(table,"stts"u8);
                Require(U32(desc,4)==1 && Next(desc[8..])[4..8].SequenceEqual("mp4a"u8));
                Require(U32(times,0)==0 && times.Length is 16 or 24 && U32(times,4)==(times.Length-8)/8 &&
                    U32(times,8)>0 && U32(times,12)==1024 && Find(table,"ctts"u8,true).IsEmpty);
                long count=U32(times,8)*1024L;
                if(times.Length==24)
                {
                    Require(U32(times,16)==1 && U32(times,20) is >0 and <=1024);
                    count+=U32(times,20);
                }
                Require(Math.Abs(count-samples)<=1);
                long excess=(samples-start)*(long)scale-duration*(long)rate;
                Require(excess>=-rate && excess<=1024L*scale+rate);
                lead=(int)((start*48000L+rate/2)/rate);
            }
            return lead;
        }
        catch(InvalidDataException){return 0;}
    }
}
