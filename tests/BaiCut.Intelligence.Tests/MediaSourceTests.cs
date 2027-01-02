using System.Text.Json;
namespace BaiCut.Intelligence.Tests;

public sealed class MediaSourceTests
{
    [Fact]
    public void OneContractHandlesArkGenericAndUserFieldMappings()
    {
        const string prompt="text \"quotes\" and $model";
        var custom=new VideoApi("https://studio.example/tasks","model","""{"description":"$prompt","args":["$model","$seconds"]}""","result.output");
        using var doc=JsonDocument.Parse(custom.Body(prompt,6));
        Assert.Equal(prompt,doc.RootElement.GetProperty("description").GetString());
        Assert.Equal(6,doc.RootElement.GetProperty("args")[1].GetInt32());
        Assert.Equal("media.example",custom.Read("""{"result":{"output":"https://media.example/down"}}""").Download!.Host);
        var ark=new VideoApi("https://first.example/v3/contents/generations/tasks","model",VideoApi.Ark);
        Assert.Equal("t-1",ark.Read("""{"id":"t-1","status":"running"}""").Job);
        Assert.Equal("cdn.example",ark.Read("""{"content":{"video_url":"https://cdn.example/a.mp4"}}""").Download!.Host);
        Assert.Equal("cdn.example",ark.Read("""{"data":[{"url":"https://cdn.example/b.mp4"}]}""").Download!.Host);
        Assert.Throws<InvalidDataException>(()=>ark.Read("""{"id":"x","status":"failed"}"""));
    }
    [Theory]
    [InlineData("http://remote.test/data")]
    [InlineData("file:///C:/hidden")]
    [InlineData("https://user:pass@remote.test/file")]
    public void ExternalResultsNeverBecomeCommandsOrLocalReads(string value)
    {
        Assert.Throws<InvalidDataException>(()=>VideoApi.Link(value));
    }
    [Fact]
    public void NoSilentBillingFallbackAndNoCredentialForwarding()
    {
        Assert.False(Dreamina.Free("""{"ok":true,"data":{}}"""));
        Assert.False(Dreamina.Free("""{"ok":true,"data":{"totalMaxCredits":3}}"""));
        Assert.True(Dreamina.Free("""{"ok":true,"data":{"totalMaxCredits":0,"confirmationRequired":false}}"""));
        var api=new VideoApi("https://source.test/jobs","m");
        Assert.True(api.SameOrigin(new("https://source.test/jobs/job-id")));
        Assert.False(api.SameOrigin(new("https://other.test/file")));
        Assert.False(api.SameOrigin(new("https://source.test:8443/file")));
        Assert.Throws<InvalidDataException>(()=>api.Status("../tokens"));
        Assert.Equal("a",Dreamina.Result("""{"ok":true,"data":{"state":"succeeded","resources":[{"state":"succeeded","resourceId":"a"}]}}""").Resource);
    }
}
