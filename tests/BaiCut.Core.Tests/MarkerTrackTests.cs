using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class MarkerTrackTests
{
    private const long S=90000;

    [Theory]
    [InlineData(0,8,0,2)]
    [InlineData(7,8,5,7)]
    [InlineData(1,3,1,3)]
    [InlineData(2,3,0,2)]
    [InlineData(0,1,0,1)]
    public void AltClickChoosesRoomForTwoSeconds(long anchor,long total,long start,long end) =>
        Assert.Equal(new TimeSpan90(start*S,end*S),MarkerTrack.Expand(anchor*S,total*S));

    [Fact]
    public void AnchorsFollowSourceWhileEndUsesEditedTimeAndHistoryIsAtomic()
    {
        Guid a=Guid.NewGuid(),b=Guid.NewGuid();
        var s=new EditSession(a,4*S);
        s.Append(b,3*S);
        var before=s.Current;
        Assert.True(s.EditMarker(null,3*S,6*S,"  开始讲解  "));
        var first=s.Current;
        Assert.True(first.SamePlaybackAs(before));
        var original=Assert.Single(first.Markers.Items);
        Assert.Equal("开始讲解",original.Name);
        Assert.Equal(3*S,original.Duration);
        Assert.True(s.EditMarker(original,5*S,5*S,""));
        var moved=Assert.Single(s.Current.Markers.Items);
        Assert.Equal(new EditorMark(b,S),moved);
        Assert.True(s.Undo());
        Assert.Same(first,s.Current);
        s.Append(a,4*S);
        Assert.Equal([(3*S,6*S),(10*S,11*S)],s.Current.Markers.Occurrences(s.Current)
            .Select(x=>(x.Stamp,x.End)).ToArray());
        Assert.Equal(3*S,Assert.Single(s.Current.Markers.Occurrences(s.Current,4*S,5*S)).Stamp);
        Assert.Empty(s.Current.Markers.Occurrences(s.Current,6*S,8*S));
        Assert.True(s.RemoveMarker(original));
        Assert.True(s.Undo());
        Assert.True(s.Redo());
        Assert.Empty(s.Current.Markers.Items);
    }

    [Fact]
    public void AppendingImportsNamesOnceAndEditsShareTheMarkerTable()
    {
        var a=new EditSession(Guid.NewGuid(),3*S);
        var b=new EditSession(Guid.NewGuid(),4*S);
        Assert.True(b.EditMarker(null,S,3*S,"切到演示"));
        Assert.True(a.AppendProject(b));
        var table=a.Current.Markers;
        Assert.Equal(4*S,Assert.Single(table.Occurrences(a.Current)).Stamp);
        Assert.True(a.Split(S));
        Assert.Same(table,a.Current.Markers);
        Assert.Same(table,a.Fork().Current.Markers);
        Assert.False(a.EditMarker(null,4*S,4*S,null));
        Assert.True(a.Undo());
        Assert.True(a.Undo());
        Assert.Empty(a.Current.Markers.Items);
    }

    [Fact]
    public void OldPointFilesStayReadableAndLongAnnotationsCannotOverflow()
    {
        var original=Guid.NewGuid();
        var legacy=System.Text.Json.JsonSerializer.Deserialize<EditorMark>(
            "{\"sourceId\":\""+original+"\",\"ticks\":45000}",System.Text.Json.JsonSerializerOptions.Web);
        Assert.Equal(new EditorMark(original,45000),legacy);
        var s=new EditSession(original,4*S,marks:[legacy!,new(original,S,long.MaxValue,"尾部")]);
        Assert.Equal(4*S,s.Current.Markers.Occurrences(s.Current).Last().End);
        Assert.False(s.EditMarker(null,0,5*S,"无效"));
        Assert.False(s.EditMarker(null,S,S,"重复"));
    }
}
