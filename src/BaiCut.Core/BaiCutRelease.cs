using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BaiCut.Core;

/// <summary>Release selection is independent of the network, filesystem and UI.</summary>
public sealed partial record BaiCutRelease
{
    private const string Repo = "https://github.com/ningbainb/baicut";
    public const string Index = "https://api.github.com/repos/ningbainb/baicut/releases?per_page=20";
    public const string Website = "https://baicut.1521003.xyz/";
    public const string Releases = Repo + "/releases";
    public string Version { get; }
    public long Size { get; }
    public string Sha256 { get; }
    public bool Portable { get; private init; }
    public string Changes { get; private init; } = "";
    private string Proof { get; init; } = "";
    public string Name => Portable ? $"BaiCut-{Version}-portable-win-x64.zip" : $"BaiCut-{Version}-Setup-win-x64.exe";
    public string Notes => $"{Releases}/tag/v{Version}";
    private string Path => $"releases/download/v{Version}/{Name}";
    public string Official => $"{Repo}/{Path}";
    public string Accelerated => Portable ? Official : Website + Path;

    private BaiCutRelease(string version, long size, string sha256) =>
        (Version, Size, Sha256) = (version, size, sha256);

    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})(?:-(alpha|beta|rc)\.(0|[1-9][0-9]{0,5}))?\z")]
    private static partial Regex Pattern();

    private static (int Major, int Minor, int Patch, int Channel, int Build)? Rank(string version)
    {
        if (version.Length > 40) return null;
        var match = Pattern().Match(version);
        if (!match.Success) return null;
        int Number(int i) => int.Parse(match.Groups[i].ValueSpan, CultureInfo.InvariantCulture);
        var channel = match.Groups[4].Value switch { "alpha" => 0, "beta" => 1, "rc" => 2, _ => 3 };
        return (Number(1), Number(2), Number(3), channel, channel == 3 ? 0 : Number(5));
    }

    public static bool SupportedVersion(string version) => Rank(version) != null;
    public static bool Newer(string version, string installed) =>
        Rank(installed) is { } current && Rank(version) is { } candidate &&
        (current.Channel < 3 || candidate.Channel == 3) && candidate.CompareTo(current) > 0;

    private static string? String(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Use /releases, not /releases/latest, so an alpha can discover another alpha.
    // Derive both download URLs locally. Never accept an arbitrary redirect from metadata.
    public static BaiCutRelease? Find(ReadOnlyMemory<byte> data, string installed, bool portable = false)
    {
        if (Rank(installed) is not { } best) return null;
        using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        string? newest = null;
        JsonElement selected = default;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                String(item, "tag_name") is not ['v', .. var version] ||
                Rank(version) is not { } next || next.CompareTo(best) <= 0 ||
                !item.TryGetProperty("prerelease", out var preview) ||
                preview.ValueKind != (next.Channel < 3 ? JsonValueKind.True : JsonValueKind.False) ||
                !Newer(version, installed)) continue;
            newest = version;
            best = next;
            selected = item;
        }
        if (newest == null) return null;
        if (!selected.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException();
        var (notes, proof) = SplitNotes(String(selected, "body") ?? "");
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object || String(asset, "state") != "uploaded" ||
                !asset.TryGetProperty("size", out var length) || length.ValueKind != JsonValueKind.Number ||
                !length.TryGetInt64(out var size) || size is <= 0 or > 256 * 1024 * 1024 ||
                String(asset, "digest") is not { Length: 71 } digest ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.AsSpan(7).ContainsAnyExcept("0123456789abcdefABCDEF"))
                continue;
            var release = new BaiCutRelease(newest, size, digest[7..].ToLowerInvariant())
            {
                Portable = portable, Changes = notes, Proof = proof
            };
            if (String(asset, "name") == release.Name && String(asset, "browser_download_url") == release.Official)
                return release;
        }
        // An incomplete new release must not be reported as "up to date".
        throw new InvalidDataException();
    }
}
