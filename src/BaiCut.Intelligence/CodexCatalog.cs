using System.Text.Json;

namespace BaiCut.Intelligence;

public static class CodexCatalog
{
    public const string Luna = "gpt-6-luna";

    // Read the locally advertised model IDs only. No auth/config access or model request.
    public static string[] Installed()
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        try
        {
            if (!Path.IsPathFullyQualified(home) || home.StartsWith(@"\\", StringComparison.Ordinal)) return [];
            var file = new FileInfo(Path.Combine(home, "models_cache.json"));
            if (!file.Exists || file.Length > 4 * 1024 * 1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return [];
            return Read(File.ReadAllText(file.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { return []; }
    }

    public static string[] Read(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 48 });
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
        var result = new List<string>();
        foreach (var m in models.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object ||
                !m.TryGetProperty("slug", out var key) || key.ValueKind != JsonValueKind.String || key.GetString() is not { Length: > 0 and <= 100 } id ||
                m.TryGetProperty("visibility", out var visible) && visible.GetString() != "list" ||
                m.TryGetProperty("supported_in_api", out var api) && api.ValueKind == JsonValueKind.False ||
                !char.IsAsciiLetterOrDigit(id[0]) || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_'))) continue;
            result.Add(id);
        }
        return result.Distinct().OrderByDescending(id => id == Luna).Take(40).ToArray();
    }

    public static string DisplayName(string model) => model switch
    {
        Luna => "GPT-6-Luna",
        "gpt-5.6-luna" => "GPT-5.6-Luna",
        "" => "CLI 默认模型",
        _ => model
    };
    public static string Label(ModelOptions options) => options.Engine == Engine.Codex
        ? "Codex · " + DisplayName(options.Model) : ModelClient.Name(options.Engine);
}
