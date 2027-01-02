using System.Text.Json;
using BaiCut.Core;
using BaiCut.Intelligence;

namespace BaiCut.Intelligence.Tests;

public sealed class StudioExtensionTests
{
    private static async Task<JsonElement> Invoke(StudioTools t,string tool,object args)
        => JsonSerializer.SerializeToElement(await t.Call(tool,JsonSerializer.SerializeToElement(args),default),JsonSerializerOptions.Web);

    [Fact]
    public async Task EditableTitleAndVectorAnnotationAreStagedAndRespectTheRevision()
    {
        var tools=ToolTests.Sample();
        string old=tools.Draft.Revision;
        Assert.Equal(32,(await Invoke(tools,"title_list",new{})).GetProperty("total").GetInt32());
        Assert.Equal(119,(await Invoke(tools,"sticker_list",new{})).GetProperty("total").GetInt32());
        var preset=await Invoke(tools,"title_read",new{id="opening"});
        var created=await Invoke(tools,"title_create",new{name="开场白",baseID="opening",save=false,
            fields=new Dictionary<string,string>{{"片名","打开新世界"}},sound="none"});
        Assert.False(tools.Draft.Changed);
        var id=created.GetProperty("id").GetString();var digest=created.GetProperty("digest").GetString();
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Invoke(tools,"title_place",new{id,digest="unknown",start=1,revision=old}));
        await Invoke(tools,"title_place",new{id,digest,start=1,revision=old,placement="overlay"});
        Assert.Equal("打开新世界",Assert.Single(tools.Draft.State.Layers).Card!.Title);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Invoke(tools,"timeline_add_sticker",new{revision=old,stickerId="arrowArc",start=0}));
        await Invoke(tools,"timeline_add_sticker",new{revision=tools.Draft.Revision,stickerId="arrowArc",start=0,width=.3,bend=-.42});
        Assert.Equal(-.42,tools.Draft.State.Layers.Last().Card!.Art!.Layers[0].Bend);
        Assert.Empty(tools.Draft.Basis.Layers);
    }

    [Fact]
    public async Task CustomDesignDoesNotReadPathsAndUnsupportedCommandsCannotRun()
    {
        var tools=ToolTests.Sample();
        var result=await Invoke(tools,"title_create",new{name="Guide",save=false,layers=new[]{new{kind="text",text="Start",color="#AA5500",entrance="wipe"}}});
        var info=await Invoke(tools,"title_read",new{id=result.GetProperty("id").GetString(),digest=result.GetProperty("digest").GetString()});
        Assert.Contains("Start",info.GetRawText());
        await Assert.ThrowsAsync<InvalidDataException>(()=>Invoke(tools,"title_create",new{name="bad",layers=new[]{new{kind="image",asset="C:/unapproved.png"}}}));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Invoke(tools,"recording_start",new{planId="invalid",program="no"}));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Invoke(tools,"video_export",new{revision=tools.Draft.Revision}));
        Assert.False(tools.Draft.Changed);
        Assert.Equal(StudioTools.Catalog.Count,StudioTools.Catalog.DistinctBy(x=>x.Name).Count());
    }

    [Fact]
    public async Task ProjectImagesNeverAppearInAssistantReplies()
    {
        const string png="iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=";
        var card=new TitleArt("studio",[new(TitleShape.Image,Png:png),new(TitleShape.Text,"Public title")]).Card("Cover");
        var tools=ToolTests.Sample();
        tools.Draft.Update(tools.Draft.Revision,"Add a title",s=>s.Place(TitlePackage.From(card),0).Length==1);
        foreach(var cmd in new[]{"timeline_get","html_preview"})
        {
            var reply=(await Invoke(tools,cmd,cmd=="html_preview"?new{n=1}:new{})).GetRawText();
            Assert.Contains("Public title",reply);
            Assert.DoesNotContain("iVBORw0KGgo",reply);
        }
        Assert.Equal(png,tools.Draft.State.Layers.Single().Card!.Art!.Layers[0].Png);
    }

    [Fact]
    public async Task AsyncVideoJobSupportsCancelAndReadOnlyStatus()
    {
        using var jobs=new AgentExportJobs();
        var wait=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job=jobs.Start(async (p,c)=>{p.Report(35);await wait.Task.WaitAsync(c);return "done.mp4";});
        Assert.Equal(35,jobs.Status(job.ExportId).Progress);
        Assert.Throws<InvalidOperationException>(()=>jobs.Start((_,_)=>Task.FromResult("bad")));
        Assert.Equal("canceling",jobs.Cancel(job.ExportId).State);
        var canceled=await jobs.Wait(job.ExportId,TimeSpan.FromSeconds(2),default);
        Assert.Equal("canceled",canceled.State);
        var other=jobs.Start((_,_)=>Task.FromResult("ok.mp4"));
        Assert.Equal("completed",(await jobs.Wait(other.ExportId,TimeSpan.FromSeconds(2),default)).State);
        Assert.Throws<InvalidDataException>(()=>jobs.Status("not-owned"));
    }
}
