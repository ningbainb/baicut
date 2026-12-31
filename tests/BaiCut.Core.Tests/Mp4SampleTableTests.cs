using System.Buffers.Binary;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class Mp4SampleTableTests
{
    private static byte[] U(params uint[] values)
    {
        byte[] bytes=new byte[4*values.Length];
        for(int i=0;i<values.Length;i++)BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4*i),values[i]);
        return bytes;
    }
    private static byte[] Box(string type,params byte[][] blocks)
        =>[..U((uint)(8+blocks.Sum(x=>x.Length))),..Encoding.ASCII.GetBytes(type),..blocks.SelectMany(a=>a)];

    private static byte[] Movie(bool wide=false,bool reordered=false,uint offset=130,uint mediaTime=0,uint count=3,bool hevc=false)
    {
        var config=Box("avcC",[1,66,0,40,255,225,0,2,103,66,1,0,2,104,9]);
        if(hevc)config=Box("hvcC",[1,1,..new byte[19],15,3,160,0,1,0,2,64,1,161,0,1,0,2,66,1,162,0,1,0,2,68,1]);
        var sample=Box(hevc?"hvc1":"avc1",U(0,1,0,0,0,0,3840u<<16|2160),new byte[50],config);
        var stbl=Box("stbl",Box("stsd",U(0,1),sample),Box("stts",U(0,1,3,256)),
            Box("stsc",U(0,2,1,2,1,2,1,1)),Box("stsz",U(0,0,count,5,7,8)),Box("stss",U(0,2,1,3)),
            wide?Box("co64",U(0,2,0,100,0,offset)):Box("stco",U(0,2,100,offset)),
            reordered?Box("ctts",U(0,1,3,2)):[]);
        var data=Box("dinf",Box("dref",U(0,1),Box("url ",U(1))));
        var media=Box("mdia",Box("mdhd",U(0,0,0,15360,768)),Box("hdlr",U(0,0),Encoding.ASCII.GetBytes("vide")),
            Box("minf",data,stbl));
        return [..Box("mvhd",U(0,0,0,1000,50)),..Box("trak",Box("edts",Box("elst",U(0,1,50,mediaTime,65536))),media)];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UsesActualSampleOffsetsAcrossChunkGapsAndExactSourceTimestamps(bool wide)
    {
        var table=Mp4SampleTable.Parse(Movie(wide),100,138,3840,2160);
        Assert.True(table.Locate(166_666,out int first,out int last));
        Assert.Equal(0,first);
        Assert.Equal(1,last);
        Assert.Equal((105L,7,166_666L,333_333L),table.Frame(last));
        Assert.True(table.Locate(333_333,out first,out last));
        Assert.Equal(2,first);
        Assert.Equal((130L,8,333_333L,500_000L),table.Frame(last));
        Assert.False(table.Locate(500_000,out _,out _));
        Assert.Equal(new byte[]{0,0,0,1,103,66,0,0,0,1,104,9},table.Header.ToArray());
    }

    [Fact]
    public void RejectsTimeOffsetsReorderingInvalidLengthsAndOutOfFileSamples()
    {
        foreach(var input in new[]{Movie(reordered:true),Movie(mediaTime:1),Movie(count:uint.MaxValue),
            Movie(offset:108),Movie(offset:132),Movie()[..^1]})
            Assert.Throws<InvalidDataException>(()=>Mp4SampleTable.Parse(input,100,138,3840,2160));
    }

    [Theory]
    [InlineData(240, 479, false, 464)]
    [InlineData(240, 479, true, 472)]
    [InlineData(240, 272, false, -1)]
    [InlineData(240, 273, false, 272)]
    [InlineData(240, 264, true, 256)]
    [InlineData(720, 720, true, -1)]
    public void AlwaysRestoresAnEarlierReferenceInTheSameGroup(int key,int target,bool hevc,int expected)
    {
        int reference=Mp4SampleTable.ReferenceBefore(key,target,hevc);
        Assert.Equal(expected,reference);
        if(reference>=0)Assert.InRange(reference,key+1,target-1);
    }

    [Fact]
    public void HevcRequiresCompleteParameterSetsAndClosedRandomAccess()
    {
        byte[] movie=Movie(hevc:true);
        var table=Mp4SampleTable.Parse(movie,100,138,3840,2160);
        Assert.True(table.Hevc);
        Assert.Equal(new byte[]{0,0,0,1,64,1,0,0,0,1,66,1,0,0,0,1,68,1},table.Header.ToArray());
        Assert.True(Mp4SampleTable.ToAnnexB([0,0,0,3,38,1,128],true,true));
        Assert.True(Mp4SampleTable.ToAnnexB([0,0,0,3,2,1,128],false,true));
        Assert.False(Mp4SampleTable.ToAnnexB([0,0,0,3,42,1,128],true,true)); // CRA can have leading pictures
        Assert.False(Mp4SampleTable.ToAnnexB([0,0,0,3,2,0,128],false,true));
        int p=movie.AsSpan().IndexOf("hvcC"u8)+4;
        movie[p+22]=2;
        Assert.Throws<InvalidDataException>(()=>Mp4SampleTable.Parse(movie,100,138,3840,2160));
    }

    [Fact]
    public void ConvertsCompleteAccessUnitsAndRequiresAnIdrAtTheSyncSample()
    {
        byte[] bytes=[0,0,0,2,6,9,0,0,0,2,101,123];
        Assert.True(Mp4SampleTable.ToAnnexB(bytes,true));
        Assert.Equal(1,bytes[3]);
        Assert.Equal(1,bytes[9]);
        Assert.False(Mp4SampleTable.ToAnnexB([0,0,0,1,65],true));
        Assert.False(Mp4SampleTable.ToAnnexB([0,0,0,2,101],true));
    }
}
