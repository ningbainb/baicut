using System.Buffers.Binary;
using System.Text;
using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class Mp4SampleTableTests
{
    [Fact]
    public void OnlyCompensatePresentationOffsetsConfirmedByTheEditList()
    {
        static byte[] Clip(uint start,uint ctts)
        {
            var table=Box("stbl",Box("stts",U(0,1,180,1000)),Box("ctts",U(0,2,1,ctts,179,0)));
            var media=Box("mdia",Box("mdhd",U(0,0,0,60000,180000)),Box("hdlr",U(0,0),"vide"u8.ToArray()),Box("minf",table));
            return Box("trak",Box("edts",Box("elst",U(0,1,3000,start,65536))),media);
        }
        Assert.Equal(333333,VideoGaps.ReorderingLead(Clip(2000,2000)));
        Assert.Equal(0,VideoGaps.ReorderingLead(Clip(6000,2000)));
        Assert.Equal(0,VideoGaps.ReorderingLead(Clip(0,2000)));
        Assert.Equal(0,VideoGaps.ReorderingLead(GapFile([0,1,10,1000])));
    }

    private static byte[] GapFile(uint[] times,uint[]? order=null)
    {
        var stbl=Box("stbl",Box("stts",U(times)),order==null?[]:Box("ctts",U(order)));
        var media=Box("mdia",Box("mdhd",U(0,0,0,60000,0)),Box("hdlr",U(0,0),"vide"u8.ToArray()),Box("minf",stbl));
        return [..Box("mvhd",U(0,0,0,60000,0)),..Box("trak",media)];
    }

    [Fact]
    public void LongFrameAnalysisIgnoresLastDurationAndRespectsTrim()
    {
        var movie=GapFile([0,5,60,1000,1,15000,1,3000,1,6000,1,90000]);
        var all=VideoGaps.Read(movie,0,360000);
        Assert.Equal(2,all.Count);
        Assert.Equal(new TimeSpan90(90000,112500),all.Worst[0]);
        Assert.Equal(new TimeSpan90(117000,126000),all.Worst[1]);
        Assert.Single(VideoGaps.Read(movie,91000,360000).Worst);
        Assert.Empty(VideoGaps.Read(movie,0,110000).Worst);
    }

    [Fact]
    public void CompositionOrderAndBoundedHistory()
    {
        // PTS 0, 20000, 1000, 2000. Decode order alone has no long interval.
        var movie=GapFile([0,1,4,1000],[0x01000000,3,1,0,1,19000,2,unchecked((uint)-1000)]);
        Assert.Equal(new TimeSpan90(3000,30000),Assert.Single(VideoGaps.Read(movie,0,90000).Worst));
        var many=VideoGaps.Read(GapFile([0,1,200000,6000]),0,90000L*20000);
        Assert.Equal(199999,many.Count);
        Assert.Equal(8,many.Worst.Count);
        Assert.Equal(0,many.Worst[0].Start);
        Assert.Throws<InvalidDataException>(()=>VideoGaps.Read(GapFile([0,1,30,1000],[0,1,29,0]),0,90000));
    }

    [Fact]
    public void RepeatedGroupsRequireMatchingPacketBoundariesAndAllBytes()
    {
        byte[] Pairs(uint a,uint b)
        {
            var config=Box("avcC",[1,66,0,40,255,225,0,2,103,66,1,0,2,104,9]);
            var sample=Box("avc1",U(0,1,0,0,0,0,3840u<<16|2160),new byte[50],config);
            var stbl=Box("stbl",Box("stsd",U(0,1),sample),Box("stts",U(0,1,4,256)),
                Box("stsc",U(0,1,1,1,1)),Box("stsz",U(0,0,4,5,7,a,b)),Box("stss",U(0,2,1,3)),
                Box("stco",U(0,4,100,110,130,140)));
            var data=Box("dinf",Box("dref",U(0,1),Box("url ",U(1))));
            var media=Box("mdia",Box("mdhd",U(0,0,0,15360,1024)),Box("hdlr",U(0,0),Encoding.ASCII.GetBytes("vide")),
                Box("minf",data,stbl));
            return [..Box("mvhd",U(0,0,0,1000,67)),..Box("trak",media)];
        }
        var table=Mp4SampleTable.Parse(Pairs(5,7),100,148,3840,2160);
        var bytes=new byte[148];
        bytes[109]=71; // gap between samples is not part of the video
        bool Compare(long a,long b,int count)=>bytes.AsSpan((int)a,count).SequenceEqual(bytes.AsSpan((int)b,count));
        Assert.Equal(table.PacketLayout(0),table.PacketLayout(2));
        Assert.True(table.SamePackets(0,2,12,Compare));
        Assert.False(table.SamePackets(0,2,11,Compare));
        bytes[146]=1;
        Assert.False(table.SamePackets(0,2,12,Compare));
        var different=Mp4SampleTable.Parse(Pairs(6,6),100,148,3840,2160);
        Assert.False(different.SamePackets(0,2,12,(_,_,_)=>true));
    }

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
    public void PacketCutsRequireIndependentStartsAndDoNotRetainEditedVideo()
    {
        var table=Mp4SampleTable.Parse(Movie(),100,138,3840,2160);
        var source=Guid.NewGuid();
        EditClip Clip(long start,long length)=>new(Guid.NewGuid(),source,start,length);
        var lengths=new Dictionary<Guid,long>{{source,4500}};
        EditSnapshot Edit(params EditClip[] clips)=>new EditSession(lengths,clips,default).Current;
        var split=Edit(Clip(0,1500),Clip(1500,1500) with {Volume=0},Clip(0,1500));
        Assert.True(ExportPlan.SamePictures(split,source));
        Assert.False(ExportPlan.Clean(split));
        Assert.Equal(new[]{(0,2),(0,1)},table.PacketCuts(split,60));
        Assert.Equal(new[]{(2,1)},table.PacketCuts(Edit(Clip(3000,1500)),60));
        Assert.Null(table.PacketCuts(split,30));
        Assert.Null(table.PacketCuts(Edit(Clip(1500,3000)),60));
        Assert.Null(table.PacketCuts(Edit(Clip(0,3500)),60));
        Assert.False(ExportPlan.SamePictures(split,Guid.NewGuid()));
        Assert.False(ExportPlan.SamePictures(Edit(Clip(0,4500) with {Caption=new("必须渲染")}),source));
        var track=new EditSession(source,4500);
        track.SetLayer(new(Guid.NewGuid(),LayerType.Audio,0,4500));
        Assert.True(ExportPlan.SamePictures(track.Current,source));
        track.SetLayer(new(Guid.NewGuid(),LayerType.Video,0,4500));
        Assert.False(ExportPlan.SamePictures(track.Current,source));
    }

    [Fact]
    public void BaselineSceneMustStandOutFromBothDeltasAndTheKey()
    {
        var bytes=Enumerable.Repeat(45000,240).ToArray();
        bytes[0]=150000;
        bytes[47]=140000;
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes,false));
        bytes[120]=135000;
        Assert.Equal(120,Mp4SampleTable.ProbePosition(bytes,false));
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes,true));
        bytes[0]=210000;
        Assert.Equal(120,Mp4SampleTable.ProbePosition(bytes,false));
        bytes[0]=230000;
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes,false));
        Array.Fill(bytes,70000,0,120);
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes,false));
    }

    [Fact]
    public void LargeSparsePayloadOnlyNominatesAPrefixAttempt()
    {
        var bytes=Enumerable.Repeat(1200,240).ToArray();
        bytes[0]=42000;
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes));
        bytes[125]=34000;
        Assert.Equal(125,Mp4SampleTable.ProbePosition(bytes));
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes.AsSpan(0,125)));
        Array.Fill(bytes,16000,1,113);
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(bytes));
        Assert.Equal(-1,Mp4SampleTable.ProbePosition([12,42,33,10]));
        Assert.Equal(-1,Mp4SampleTable.ProbePosition(new int[513]));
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
