using System.Buffers.Binary;
using static BaiCut.Core.Mp4Boxes;

namespace BaiCut.Core;

// Strict subset for direct, local reads. The movie is metadata only.
// Uneven frame durations, reordered samples, edits or fragmentation use MF.
public sealed class Mp4SampleTable
{
    private readonly long[] _offsets;
    private readonly int[] _sizes,_sync;
    private readonly int _scale,_delta;
    private readonly byte[] _prefix;
    public ReadOnlySpan<byte> Header=>_prefix;
    public const int MaxChain=2048;
    public bool Hevc {get;}
    public int SampleCount=>_sizes.Length;
    public int MaxSampleBytes {get;}
    public long DurationTicks=>Time(_sizes.Length);
    private const int Limit=1_000_000;

    private static int Count(ReadOnlySpan<byte> s,int stride)
    {
        int n=U32(s,4);
        Require(U32(s,0)==0 && n is >0 and <=Limit && s.Length==8+n*stride);
        return n;
    }

    public static Mp4SampleTable Parse(ReadOnlySpan<byte> movie,long dataStart,long dataEnd,int width,int height)
    {
        Require(dataStart>=0 && dataEnd>dataStart && movie.Length<=32*1024*1024);
        var header=Find(movie,"mvhd"u8);
        Require(U32(header,0)==0 && U32(header,12)>0 && Find(movie,"mvex"u8,true).IsEmpty);
        Mp4SampleTable? result=null;
        int tracks=0;
        while(!movie.IsEmpty)
        {
            var child=Next(movie);
            movie=movie[child.Length..];
            if(!child[4..8].SequenceEqual("trak"u8))continue;
            Require(++tracks<=64);
            var track=child[8..];
            var media=Find(track,"mdia"u8);
            var kind=Find(media,"hdlr"u8);
            Require(kind.Length>=12);
            if(!kind[8..12].SequenceEqual("vide"u8))continue;
            Require(result==null);
            var edits=Find(track,"edts"u8,true);
            var mdhd=Find(media,"mdhd"u8);
            Require(U32(mdhd,0)==0);
            int scale=U32(mdhd,12),duration=U32(mdhd,16);
            Require(scale>0 && duration>0);
            if(!edits.IsEmpty)
            {
                var list=Find(edits,"elst"u8);
                Require(Count(list,12)==1 && U32(list,12)==0 && U32(list,16)==65536);
                Require(Math.Abs((long)U32(list,8)*scale-(long)duration*U32(header,12))<scale);
            }
            var info=Find(media,"minf"u8);
            var data=Find(Find(info,"dinf"u8),"dref"u8);
            Require(U32(data,0)==0 && U32(data,4)==1 && U32(Find(data[8..],"url "u8),0)==1);
            result=new(Find(info,"stbl"u8),scale,duration,dataStart,dataEnd,width,height);
        }
        return result??throw new InvalidDataException("No video track.");
    }

    private Mp4SampleTable(ReadOnlySpan<byte> table,int scale,int duration,long start,long end,int width,int height)
    {
        var desc=Find(table,"stsd"u8);
        Require(U32(desc,0)==0 && U32(desc,4)==1);
        var entry=Next(desc[8..]);
        Require(entry.Length==desc.Length-8);
        var codec=entry[4..8];
        Hevc=codec.SequenceEqual("hvc1"u8) || codec.SequenceEqual("hev1"u8);
        Require(Hevc || codec.SequenceEqual("avc1"u8));
        var video=entry[8..];
        Require(video.Length>=78 && U32(video,4)==1 && U32(video,24)==(width<<16|height));
        _prefix=Hevc?HevcSets(Find(video[78..],"hvcC"u8)):ParameterSets(Find(video[78..],"avcC"u8));
        var times=Find(table,"stts"u8);
        Require(Count(times,8)==1 && Find(table,"ctts"u8,true).IsEmpty && Find(table,"senc"u8,true).IsEmpty);
        int n=U32(times,8);
        _scale=scale;_delta=U32(times,12);
        Require(n is >0 and <=Limit && (long)n*_delta==duration && _delta<=scale && (long)_delta*120>=scale);

        var sync=Find(table,"stss"u8);
        int keys=Count(sync,4);
        Require(keys<=n && U32(sync,8)==1);
        _sync=new int[keys];
        for(int i=0;i<keys;i++)
        {
            int k=U32(sync,8+i*4)-1;
            Require(k<n && (i==0 || k>_sync[i-1]));
            _sync[i]=k;
        }
        var lengths=Find(table,"stsz"u8);
        Require(U32(lengths,0)==0 && U32(lengths,4)==0 && U32(lengths,8)==n && lengths.Length==12+n*4);
        var small=Find(table,"stco"u8,true);
        var large=Find(table,"co64"u8,true);
        Require(small.IsEmpty!=large.IsEmpty);
        int chunks=small.IsEmpty?Count(large,8):Count(small,4);
        var runs=Find(table,"stsc"u8);
        int count=Count(runs,12);
        Require(count<=chunks && chunks<=n && U32(runs,8)==1);
        _sizes=new int[n];_offsets=new long[n];
        int sample=0;
        for(int r=0;r<count;r++)
        {
            int from=U32(runs,8+r*12)-1,perChunk=U32(runs,12+r*12);
            int until=r+1<count?U32(runs,20+r*12)-1:chunks;
            Require(U32(runs,16+r*12)==1 && from<until && until<=chunks && perChunk>0 &&
                (long)(until-from)*perChunk<=n-sample);
            for(int c=from;c<until;c++)
            {
                long position=small.IsEmpty?BinaryPrimitives.ReadInt64BigEndian(large[(8+c*8)..]):
                    BinaryPrimitives.ReadUInt32BigEndian(small[(8+c*4)..]);
                Require(position>=start);
                for(int i=0;i<perChunk;i++,sample++)
                {
                    int length=U32(lengths,12+sample*4);
                    Require(length>=5 && length<=8*1024*1024 && position<=end-length);
                    _offsets[sample]=position;_sizes[sample]=length;
                    MaxSampleBytes=Math.Max(MaxSampleBytes,length);
                    position+=length;
                }
                start=position;
            }
        }
        Require(sample==n);
    }

    private long Time(int sample)=>(long)sample*_delta*TimeSpan.TicksPerSecond/_scale;
    public (long Offset,int Bytes,long Stamp,long End) Frame(int sample)
        =>(_offsets[sample],_sizes[sample],Time(sample),Time(sample+1));

    // Always decode the requested sample from the original packet. Even
    // when it is itself a checkpoint, choose a strictly earlier picture.
    public static int ReferenceStep(bool hevc)=>hevc?8:32;
    public static int ReferenceBefore(int key,int target,bool hevc)
    {
        int step=ReferenceStep(hevc);
        return key<0 || target-key<=step || target-key>=MaxChain?-1:
            key+(target-key-1)/step*step;
    }

    // A scene change may refresh much of a sparse screen without an IDR.
    // This bounds speculative work, never grants permission to omit a packet.
    // Only the decoder can certify dependency coverage from the syntax itself.
    public int PrefixCandidate(int first,int last) =>
        first<0 || last<first || last>=SampleCount || (!Hevc && _prefix[5]!=66) // AVC Baseline
        ? -1 : ProbePosition(_sizes.AsSpan(first,last-first+1),Hevc);

    public static int ProbePosition(ReadOnlySpan<int> bytes,bool hevc=true)
    {
        if (bytes.Length is <64 or >512 || bytes[0]<=0) return -1;
        long total=0;
        for(int i=1;i<bytes.Length;i++)total+=bytes[i];
        // CAVLC has a higher baseline cost on unchanged screen content.
        // Demand an even closer size match to the IDR for that codec.
        long floor=hevc?Math.Max(bytes[0]/2,6*total/(bytes.Length-1)):
            Math.Max(3L*bytes[0]/5,5*total/(2*(bytes.Length-1)));
        for(int i=bytes.Length-1;i>=48;i--)
            if(bytes[i]>=floor)return i;
        return -1;
    }

    // Packet sizes only nominate a possible repeated closed GOP. Before
    // sharing decoder state, compare the complete compressed video payload.
    public int PacketLayout(int key)
    {
        int end=GroupEnd(key);
        var hash=new HashCode();
        for(int i=key;i<end;i++)hash.Add(_sizes[i]);
        return hash.ToHashCode();
    }

    public bool SamePackets(int a,int b,int byteLimit,Func<long,long,int,bool> equal)
    {
        int count=GroupEnd(a)-a;
        if(a==b || count>MaxChain || count!=GroupEnd(b)-b ||
           !_sizes.AsSpan(a,count).SequenceEqual(_sizes.AsSpan(b,count)))return false;
        for(int i=0;i<count;i++)
        {
            byteLimit-=_sizes[a+i];
            if(byteLimit<0)return false;
        }
        // Only coalesce contiguous video samples on both sides. Interleaved
        // audio and container padding must never participate in the match.
        for(int i=0;i<count;)
        {
            long left=_offsets[a+i],right=_offsets[b+i];
            int bytes=_sizes[a+i++];
            while(i<count && _offsets[a+i]==left+bytes && _offsets[b+i]==right+bytes)
                bytes+=_sizes[a+i++];
            if(!equal(left,right,bytes))return false;
        }
        return true;
    }

    public bool IsSync(int sample)=>Array.BinarySearch(_sync,sample)>=0;

    // Each discontinuity must start at a sync sample. The MP4 flag alone
    // is insufficient. ToAnnexB verifies every picture against the bitstream.
    // Rejoin adjacent audio-only splits before testing the output frame grid.
    public List<(int First,int Count)>? PacketCuts(EditSnapshot edit,int fps)
    {
        if(fps is not (30 or 60) || _scale!=(long)_delta*fps)return null;
        int step=90000/fps;
        var result=new List<(int,int)>();
        for(int i=0;i<edit.Clips.Count;i++)
        {
            var cut=edit.Clips[i];
            long length=cut.Length;
            while(i+1<edit.Clips.Count && edit.Clips[i+1] is { } next &&
                next.SourceId==cut.SourceId && next.Start==cut.Start+length)
            {
                length+=next.Length;
                i++;
            }
            if(cut.Start<0 || length<=0 || cut.Start%step!=0 || length%step!=0 ||
               cut.Start/step+length/step>SampleCount || !IsSync((int)(cut.Start/step)))return null;
            result.Add(((int)(cut.Start/step),(int)(length/step)));
        }
        return result.Count>0?result:null;
    }

    public int GroupEnd(int key)
    {
        int i=Array.BinarySearch(_sync,key);
        if(i<0)throw new ArgumentOutOfRangeException(nameof(key));
        return i+1<_sync.Length?_sync[i+1]:SampleCount;
    }

    public bool Locate(long tick,out int first,out int last)
    {
        first=last=-1;
        if(tick<0 || tick>=Time(_sizes.Length))return false;
        last=(int)((Int128)tick*_scale/((long)_delta*TimeSpan.TicksPerSecond));
        if(tick>=Time(last+1))last++;
        int i=Array.BinarySearch(_sync,last);
        first=_sync[i<0?~i-1:i];
        return last-first<MaxChain;
    }

    private static byte[] ParameterSets(ReadOnlySpan<byte> config)
    {
        Require(config.Length is >=12 and <=65536 && config[0]==1 && (config[4]&3)==3 && (config[5]&31)==1);
        int sps=BinaryPrimitives.ReadUInt16BigEndian(config[6..]);
        Require(sps>0 && sps+11<config.Length && (config[8]&31)==7 && config[8+sps]==1);
        int pps=BinaryPrimitives.ReadUInt16BigEndian(config[(9+sps)..]);
        Require(pps>0 && 11+sps+pps==config.Length && (config[11+sps]&31)==8);
        return [0,0,0,1,..config.Slice(8,sps),0,0,0,1,..config[(11+sps)..]];
    }

    // hvcC contains length-prefixed arrays of VPS, SPS, PPS and optional
    // non-picture NALs. Limit this path to 8-bit streams with four-byte
    // lengths. Do not infer or rewrite timing for an open GOP.
    private static byte[] HevcSets(ReadOnlySpan<byte> config)
    {
        Require(config.Length is >=23 and <=65536 && config[0]==1 && (config[21]&3)==3 &&
            (config[17]&7)==0 && (config[18]&7)==0);
        int arrays=config[22],seen=0;
        var input=config[23..];
        using var output=new MemoryStream();
        for(int i=0;i<arrays;i++)
        {
            Require(input.Length>=3);
            int kind=input[0]&63;
            int count=BinaryPrimitives.ReadUInt16BigEndian(input[1..]);
            Require(count is >0 and <=64 && kind is 32 or 33 or 34 or 39 or 40);
            input=input[3..];
            for(int n=0;n<count;n++)
            {
                Require(input.Length>=2);
                int bytes=BinaryPrimitives.ReadUInt16BigEndian(input);
                input=input[2..];
                Require(bytes>=2 && bytes<=input.Length && (input[0]>>1)==kind &&
                    (input[0]&1)==0 && (input[1]&248)==0 && (input[1]&7)!=0);
                if(kind<=34)
                {
                    seen|=1<<(kind-32);
                    output.Write([0,0,0,1]);
                    output.Write(input[..bytes]);
                }
                input=input[bytes..];
            }
        }
        Require(input.IsEmpty && seen==7);
        return output.ToArray();
    }

    public static bool ToAnnexB(Span<byte> sample,bool sync,bool hevc=false)
    {
        bool picture=false;
        while(!sample.IsEmpty)
        {
            if(sample.Length<5)return false;
            int length=BinaryPrimitives.ReadInt32BigEndian(sample);
            if(length<1 || length>sample.Length-4 || (sample[4]&128)!=0)return false;
            int type=sample[4]&31;
            if(hevc)
            {
                if(length<2 || (sample[4]&1)!=0 || (sample[5]&248)!=0 || (sample[5]&7)==0)return false;
                int kind=sample[4]>>1;
                if(kind<=31)
                {
                    bool idr=kind is 19 or 20;
                    if(idr!=sync || (!idr && kind>9))return false;
                    picture=true;
                }
                else if(kind is not (35 or 38 or 39 or 40))return false;
            }
            else if(type is 1 or 5)
            {
                if((type==5)!=sync)return false;
                picture=true;
            }
            else if(type is not (6 or 9 or 12))return false;
            BinaryPrimitives.WriteInt32BigEndian(sample,1);
            sample=sample[(4+length)..];
        }
        return picture;
    }
}
