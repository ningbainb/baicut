using System.Net;
using System.Security.Cryptography;
using BaiCut.Core;
using BaiCut.Desktop;

namespace BaiCut.Core.Tests;

public sealed class UpdateClientTests
{
    private sealed class Mock(Func<HttpRequestMessage, HttpResponseMessage> serve) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(serve(request));
        }
    }

    private static readonly byte[] Package = "BaiCut fixture"u8.ToArray();
    private static readonly byte[] Metadata = ReleaseTests.Feed(ReleaseTests.Item("0.1.0-alpha.20",
        digest:"sha256:" + Convert.ToHexString(SHA256.HashData(Package)), size: Package.Length));
    private static BaiCutRelease Candidate => BaiCutRelease.Find(Metadata, "0.1.0-alpha.19")!;

    [Fact]
    public async Task OfficialDigestRejectsMirrorTamperingThenVerifiesGitHubAndRechecksOnLaunch()
    {
        using var folder = new TempDirectory();
        var visited = new List<string>();
        using var http = new HttpClient(new Mock(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            visited.Add(url);
            if (url == Candidate.Official) return new(HttpStatusCode.Redirect)
                { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/test") } };
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(url == BaiCutRelease.Index ?
                Metadata : url == Candidate.Accelerated ? new byte[Package.Length] : Package) };
        }));
        var client = new UpdateClient(http);
        var next = await client.Check("0.1.0-alpha.19", default);
        Assert.Equal(Candidate, next);
        var path = await client.Download(next!, folder.Path, null, default);
        Assert.Equal([BaiCutRelease.Index, Candidate.Accelerated, Candidate.Official,
            "https://release-assets.githubusercontent.com/test"], visited);
        Assert.Equal(Package, File.ReadAllBytes(path));
        using (await UpdateClient.OpenVerified(next!, path, default)) { }
        File.WriteAllBytes(path, new byte[Package.Length]);
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdateClient.OpenVerified(next!, path, default));
        Assert.Single(Directory.GetFiles(folder.Path));
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("partial")]
    [InlineData("tampered")]
    [InlineData("oversized")]
    public async Task BadTransfersLeaveNoExecutableOrPartialFiles(string mode)
    {
        using var folder = new TempDirectory();
        using var http = new HttpClient(new Mock(request =>
        {
            Assert.Contains(request.RequestUri!.AbsoluteUri, new[] { Candidate.Official, Candidate.Accelerated });
            if (mode == "foreign") return new(HttpStatusCode.Redirect)
                { Headers = { Location = new Uri("https://github.com.unknown.invalid/unsafe") } };
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Package.Length +
                (mode == "partial" ? -1 : mode == "oversized" ? 1 : 0)]) };
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new UpdateClient(http).Download(Candidate, folder.Path, null, default));
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    [Fact]
    public async Task CancelDoesNotStartFallbackDownload()
    {
        using var folder = new TempDirectory();
        using var cancel = new CancellationTokenSource();
        int attempts = 0;
        using var http = new HttpClient(new Mock(_ =>
        {
            attempts++;
            cancel.Cancel();
            throw new OperationCanceledException(cancel.Token);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new UpdateClient(http).Download(Candidate, folder.Path, null, cancel.Token));
        Assert.Equal(1, attempts);
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("BaiCut-update-test-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
