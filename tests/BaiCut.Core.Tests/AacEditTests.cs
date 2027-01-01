using System.Buffers.Binary;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class AacEditTests
{
    private static byte[] Words(params int[] words)
    {
        byte[] result=new byte[4*words.Length];
        for(int i=0;i<words.Length;i++)BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(i*4),words[i]);
        return result;
    }

    private static byte[] Box(string type,params byte[][] entries)
        => [..Words(8+entries.Sum(x=>x.Length)),..Encoding.ASCII.GetBytes(type),..entries.SelectMany(x=>x)];

    private static byte[] Movie(int start=1024,int rate=48000,string format="mp4a",int edits=1,int shift=0,bool second=false)
    {
        var samples=8*rate+start+shift;
        var runs=samples%1024==0?Words(0,1,samples/1024,1024):Words(0,2,samples/1024,1024,1,samples%1024);
        var audio=Box("stbl",Box("stsd",Words(0,1),Box(format,Words(0))),Box("stts",runs));
        byte[] Handler(string name)=>Box("hdlr",Words(0,0),Encoding.ASCII.GetBytes(name));
        var track=Box("trak",edits==0?[]:Box("edts",Box("elst",Words(0,edits,240000,start,65536))),
            Box("mdia",Handler("soun"),Box("mdhd",Words(0,0,0,rate,samples)),Box("minf",audio)));
        return [..Box("mvhd",Words(0,0,0,30000,240000)),..Box("trak",Box("mdia",Handler("vide"))),
            ..track,..(second?track:Array.Empty<byte>()),..Box("udta",Words(55))];
    }

    [Theory]
    [InlineData(1024,48000,1024)]
    [InlineData(2112,44100,2299)]
    [InlineData(512,32000,768)]
    public void UsesTheInputEditInItsOwnTimescale(int samples,int rate,int result)
    {
        Assert.Equal(result,AacEdit.LeadAt48K(Movie(samples,rate)));
    }

    [Fact]
    public void DoesNotShiftUneditedRetimedOrAmbiguousSources()
    {
        foreach(byte[] b in new[]{Movie(edits:0),Movie(edits:2),Movie(start:0),Movie(shift:-1024),Movie(shift:2048),
            Movie(start:12000),Movie(format:"ac-3"),Movie(second:true),Movie()[..^2],new byte[2]})
            Assert.Equal(0,AacEdit.LeadAt48K(b));
    }
}
