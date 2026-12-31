using System.Buffers.Binary;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class AvcSampleTableTests
{
    private static byte[] U(params uint[] values)
    {
        byte[] bytes=new byte[4*values.Length];
        for(int i=0;i<values.Length;i++)BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4*i),values[i]);
        return bytes;
    }
    private static byte[] Box(string type,params byte[][] blocks)
        =>[..U((uint)(8+blocks.Sum(x=>x.Length))),..Encoding.ASCII.GetBytes(type),..blocks.SelectMany(a=>a)];

    private static byte[] Movie(bool wide=false,bool reordered=false,uint offset=130,uint mediaTime=0,uint count=3)
    {
        var config=Box("avcC",[1,66,0,40,255,225,0,2,103,66,1,0,2,104,9]);
        var sample=Box("avc1",U(0,1,0,0,0,0,3840u<<16|2160),new byte[50],config);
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
        var table=AvcSampleTable.Parse(Movie(wide),100,138,3840,2160);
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
            Assert.Throws<InvalidDataException>(()=>AvcSampleTable.Parse(input,100,138,3840,2160));
    }

    [Fact]
    public void ConvertsCompleteAccessUnitsAndRequiresAnIdrAtTheSyncSample()
    {
        byte[] bytes=[0,0,0,2,6,9,0,0,0,2,101,123];
        Assert.True(AvcSampleTable.ToAnnexB(bytes,true));
        Assert.Equal(1,bytes[3]);
        Assert.Equal(1,bytes[9]);
        Assert.False(AvcSampleTable.ToAnnexB([0,0,0,1,65],true));
        Assert.False(AvcSampleTable.ToAnnexB([0,0,0,2,101],true));
    }
}
