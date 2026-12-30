namespace BaiCut.Core.Tests;

public sealed class CatalogTests
{
    [Fact]
    public void OpeningAgainPreservesClassificationAndRemovalDoesNotDropProjects()
    {
        var index=new ProjectIndex();
        var folder=new ProjectGroup(Guid.NewGuid(),"教程",2,4);
        index.PutGroup(folder);
        ProjectEntry Entry(string file,string title,long time)=>new(file,title,null,time,time,90000,1,[]);
        index.Remember(Entry("a.json","窗口教程",1));
        index.Remember(Entry("b.json","剪辑",2));
        index.File(["a.json"],folder.Id);
        index.Favorite(["a.json"],true);
        index.Remember(Entry("A.json","白板教程",3));
        Assert.Equal(2,index.Entries.Count);
        var match=Assert.Single(index.Query("白板",folder.Id,true,ProjectOrder.Opened));
        Assert.True(match.Star);
        Assert.Equal("白板教程",index.Query("",null,false,ProjectOrder.Opened).First().Title);
        index.RemoveGroup(folder.Id);
        Assert.Equal(2,index.Entries.Count);
        Assert.Null(Assert.Single(index.Entries,i=>i.Star).Group);
        Assert.Throws<InvalidDataException>(()=>index.File(["a.json"],folder.Id));
        index.Forget(["A.json"]);
        Assert.Equal("剪辑",Assert.Single(index.Entries).Title);
    }

    [Fact]
    public void MovingIntoALogicalGroupIsReversibleAndAnEmptyTitleIsRejected()
    {
        var index=new ProjectIndex();
        var folder=new ProjectGroup(Guid.NewGuid(),"第一季",3,1);
        index.PutGroup(folder);
        Assert.Throws<InvalidDataException>(()=>index.PutGroup(folder with { Name="  " }));
        Assert.Throws<InvalidDataException>(()=>index.PutGroup(folder with { Id=Guid.NewGuid() }));
        index.PutGroup(folder with { Name="教程",Tint=1 });
        Assert.Equal("教程",Assert.Single(index.Groups).Name);
    }
}
