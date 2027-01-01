using System.Net;
using System.Security.Cryptography;
using BaiCut.Desktop;

namespace BaiCut.Core.Tests;

public class PortableDownloadTests
{
    private sealed class Handler(byte[] bytes) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            ++Requests;
            Assert.Equal("github.com",request.RequestUri!.Host);
            Assert.EndsWith(".zip",request.RequestUri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
        }
    }
    [Fact]
    public async Task PortablePackageDownloadsOnceAndNeverCallsTheExeWorker()
    {
        const string ver="0.1.0-alpha.31";
        var name=$"BaiCut-{ver}-portable-win-x64.zip";
        var bytes="portable test package"u8.ToArray();
        var digest="sha256:"+Convert.ToHexString(SHA256.HashData(bytes));
        var data=ReleaseTests.Feed(new {tag_name="v"+ver,draft=false,prerelease=true,assets=new[]{new{
            name,digest,size=bytes.Length,state="uploaded",
            browser_download_url=$"https://github.com/ningbainb/baicut/releases/download/v{ver}/{name}"}}});
        var release=BaiCutRelease.Find(data,"0.1.0-alpha.29",true)!;
        var handler=new Handler(bytes);
        using var http=new HttpClient(handler);
        var client=new UpdateClient(http);
        var dir=Directory.CreateTempSubdirectory("BaiCut-Portable-");
        try
        {
            var path=await client.Download(release,dir.FullName,null,default);
            Assert.Equal(name,Path.GetFileName(path));
            Assert.Equal(path,await client.Download(release,dir.FullName,null,default));
            Assert.Equal(1,handler.Requests);
            bytes[1]^=1;
            File.Delete(path);
            await Assert.ThrowsAsync<InvalidDataException>(()=>client.Download(release,dir.FullName,null,default));
            Assert.Equal(2,handler.Requests);
        }
        finally{dir.Delete(true);}
    }
}
