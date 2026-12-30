using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class ReleaseTests
{
    private const string Current = "0.1.0-alpha.19";
    internal static object Item(string version, bool draft = false, string? digest = null, long size = 100,
        string? source = null, string state = "uploaded")
    {
        var name = $"BaiCut-{version}-Setup-win-x64.exe";
        return new
        {
            tag_name = "v" + version, draft, prerelease = version.Contains('-'),
            assets = new[] { new
            {
                name, size, state, digest = digest ?? "sha256:" + new string('a', 64),
                browser_download_url = source ?? $"https://github.com/ningbainb/baicut/releases/download/v{version}/{name}"
            }}
        };
    }

    internal static byte[] Feed(params object[] items) => JsonSerializer.SerializeToUtf8Bytes(items);

    [Fact]
    public void OrdersNumericPreviewVersionsAndNeverDowngrades()
    {
        var data = Feed(Item("0.1.0-alpha.9"), Item(Current), Item("0.1.0-alpha.100"), Item("0.1.0-alpha.20"),
            Item("1.0.0", draft: true));
        var release = BaiCutRelease.Find(data, Current)!;
        Assert.Equal("0.1.0-alpha.100", release.Version);
        Assert.Equal("https://baicut.1521003.xyz/releases/download/v0.1.0-alpha.100/BaiCut-0.1.0-alpha.100-Setup-win-x64.exe",
            release.Accelerated);
        Assert.Null(BaiCutRelease.Find(data, release.Version));
        Assert.Null(BaiCutRelease.Find(data, "0.1.0"));
        Assert.Null(BaiCutRelease.Find(data, "0.1.0-dev"));
    }

    [Fact]
    public void StableBuildsStayOnStableChannel()
    {
        var data = Feed(Item("0.2.0"), Item("1.0.0-rc.1"), Item("0.2.1-beta.2"));
        Assert.Equal("0.2.0", BaiCutRelease.Find(data, "0.1.0")?.Version);
        Assert.Equal("1.0.0-rc.1", BaiCutRelease.Find(data, Current)?.Version);
        Assert.Equal("0.1.0", BaiCutRelease.Find(Feed(Item("0.1.0")), Current)?.Version);
    }

    [Fact]
    public void RejectsUnverifiableAssetsAndForeignUrls()
    {
        const string v = "0.2.0";
        foreach (var item in new[] { Item(v, size: -1), Item(v, size: 700_000_000), Item(v, state:"new"),
            Item(v, digest: "sha256:" + new string('g',64)), Item(v, digest:"sha1:abc"),
            Item(v, source:"https://other.invalid/BaiCut-0.2.0-Setup-win-x64.exe") })
            Assert.Throws<InvalidDataException>(() => BaiCutRelease.Find(Feed(item), Current));
        Assert.Throws<InvalidDataException>(() => BaiCutRelease.Find("{}"u8.ToArray(), Current));
        Assert.Null(BaiCutRelease.Find(Feed(Item("0.3.0-alpha.5+bad"), Item("0.3.0/../x")), Current));
    }

    [Theory]
    [InlineData("0.1.0-alpha.0", true)]
    [InlineData("01.0.0", false)]
    [InlineData("1.9.9-alpha.0\n", false)]
    [InlineData("1.0.0-rc.-1", false)]
    [InlineData("9999999999999999.0.0", false)]
    [InlineData("1.0.0-desktop", false)]
    [InlineData("1.0.0-preview.4", false)]
    public void StrictVersionSyntax(string version, bool valid) =>
        Assert.Equal(valid, BaiCutRelease.SupportedVersion(version));
}
