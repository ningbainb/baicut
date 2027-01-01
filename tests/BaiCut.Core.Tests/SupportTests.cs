using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Desktop;

namespace BaiCut.Core.Tests;

public class SupportTests
{
    private const string Version = "0.1.0-alpha.30";
    private static readonly string Key = new('a',64);
    private static readonly FeedbackReport Plain = new("export","performance","导出变慢");

    [Fact]
    public void ReportsAreOptInAndPublicTextAlwaysExcludesHardware()
    {
        Assert.Equal("""{"area":"export","kind":"performance","description":"导出变慢"}""",Plain.Json());
        var report=Plain with { Device=new(Version,26100,false,"Sample GPU"),
            Metrics=new(){["width"]="3840",["codec"]="HEVC",["mode"]="software"} };
        Assert.Contains("Sample GPU",report.Text());
        Assert.Contains("3840",report.Text());
        Assert.Equal(Plain.Text(),report.Text(true));
        Assert.DoesNotContain("Sample GPU",report.Text(true));
        using var json=JsonDocument.Parse(report.Json());
        Assert.Equal(3840,json.RootElement.GetProperty("metrics").GetProperty("width").GetInt32());
        Assert.Throws<InvalidDataException>(()=>(report with{Metrics=new(){["secret"]="1"}}).Json());
        foreach(var text in new[]{@"C:\Users\test\a.mp4","sample@example.org","token=abc","https://x.invalid/?t=5"," ",new string('x',1001)})
            Assert.Throws<InvalidDataException>(()=>(Plain with {Description=text}).Json());
    }

    sealed class FakeHandler(Func<HttpRequestMessage,string> body) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken ct)
        {
            ++Calls;
            Assert.Equal(HttpMethod.Post,message.Method);
            Assert.Empty(message.RequestUri!.Query);
            Assert.DoesNotContain(Key,message.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body(message))});
        }
    }

    [Fact]
    public async Task ASubmitAndABatchedRefreshUseExactlyOneRequestEach()
    {
        var id=FeedbackReport.Id(Key);
        var handler=new FakeHandler(m=>m.RequestUri!.AbsolutePath switch{
            "/v1/reports" => JsonSerializer.Serialize(new{id}),
            "/v1/status"=> JsonSerializer.Serialize(new{items=new[]{new{id,state="fixed",reply="已修复",version=Version}}}),
            _=> throw new InvalidOperationException()});
        using var http=new HttpClient(handler);
        var client=new FeedbackClient(http);
        await client.Send(Key,Plain,default);
        Assert.Equal(1,handler.Calls);
        var items=await client.Refresh([Key,new string('b',64)],default);
        Assert.Equal("fixed",Assert.Single(items).State);
        Assert.Equal(2,handler.Calls);
        Assert.Empty(await client.Refresh([],default));
        Assert.Equal(2,handler.Calls);
        using var foreign=new HttpClient(new FakeHandler(_=>"""{ "id":"BC-000000000000" }"""));
        await Assert.ThrowsAsync<InvalidDataException>(()=>new FeedbackClient(foreign).Send(Key,Plain,default));
    }

    [Fact]
    public async Task FailedSubmissionDoesNotRetryOrLeakRawClientErrors()
    {
        var count=0;
        using var http=new HttpClient(new FakeHandler(_=>{++count;throw new HttpRequestException();}));
        await Assert.ThrowsAsync<HttpRequestException>(()=>new FeedbackClient(http).Send(Key,Plain,default));
        Assert.Equal(1,count);
    }

    [Fact]
    public void UpdateTargetsAreBoundToChannelAndPackageAndVerifiedBeforeInstallation()
    {
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pub=signer.ExportSubjectPublicKeyInfo();
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var zipName=$"BaiCut-{Version}-portable-win-x64.zip";
        var setupName=$"BaiCut-{Version}-Setup-win-x64.exe";
        object Asset(string name,char hash)=>new{name,state="uploaded",size=100,
            digest="sha256:"+new string(hash,64),browser_download_url=$"https://github.com/ningbainb/baicut/releases/download/v{Version}/{name}"};
        byte[] Feed(long expires,bool revoked=false,char zipHash='b',bool tamper=false)
        {
            var data=JsonSerializer.SerializeToUtf8Bytes(new {version=Version, sequence=52,expires,revoked,
                setup=new string('a',64),portable=new string('b',64),setupBytes=100,portableBytes=100});
            var signature=signer.SignData(data,HashAlgorithmName.SHA256);
            if(tamper)signature[0]^=1;
            var body="## 重点变化\n- 提升多轨预览\n![x](https://example.org)\n<!-- baicut-v1 "+Convert.ToBase64String(data)+"."+Convert.ToBase64String(signature)+" -->";
            return ReleaseTests.Feed(new{tag_name="v"+Version,draft=false,prerelease=true,body,assets=new[]{Asset(setupName,'a'),Asset(zipName,zipHash)}});
        }
        BaiCutRelease Next(byte[] input,bool portable=true)=>BaiCutRelease.Find(input,"0.1.0-alpha.29",portable)!;
        var zip=Next(Feed(now+600));var setup=Next(Feed(now+600),false);
        Assert.True(zip.Portable);Assert.Equal(zipName,zip.Name);
        Assert.False(setup.Portable);Assert.Equal(setupName,setup.Name);
        Assert.Contains("提升多轨预览",zip.Changes);
        Assert.DoesNotContain("https://",zip.Changes);
        Assert.DoesNotContain("baicut-v1",zip.Changes);
        Assert.Equal(52,zip.Verify(pub,now,51));
        Assert.Equal(52,setup.Verify(pub,now,52));
        Assert.Throws<InvalidDataException>(()=>zip.Verify(pub,now,53));
        Assert.Throws<InvalidDataException>(()=>Next(Feed(now-1)).Verify(pub,now,0));
        Assert.Throws<InvalidDataException>(()=>Next(Feed(now+600,true)).Verify(pub,now,0));
        Assert.Throws<InvalidDataException>(()=>Next(Feed(now+600,zipHash:'c')).Verify(pub,now,0));
        Assert.Throws<InvalidDataException>(()=>Next(Feed(now+600,tamper:true)).Verify(pub,now,0));
        Assert.Throws<InvalidDataException>(()=>Next(ReleaseTests.Feed(ReleaseTests.Item(Version))));
        Assert.Throws<InvalidDataException>(()=>Next(ReleaseTests.Feed(ReleaseTests.Item(Version)),false).Verify(pub,now,0));
        Assert.Null(BaiCutRelease.Find(Feed(now+600),"0.1.0",true));
    }
}
