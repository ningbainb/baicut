using System.Text.Json;

namespace BaiCut.Intelligence;

public static class CodexCatalog
{
    public const string Luna = "gpt-6-luna";

    public sealed record ModelEntry(string Slug, string Name, string Summary, string[] Efforts, string DefaultEffort);

    public static readonly ModelEntry[] ClaudeModels =
    [
        new("opus", "Opus", "最强，适合复杂的多步修改和创作", ["low", "medium", "high", "xhigh"], "high"),
        new("sonnet", "Sonnet", "主力模型，日常修改的首选", ["low", "medium", "high", "xhigh"], "medium"),
        new("haiku", "Haiku", "更快，适合改字幕、调参数", ["low", "medium", "high"], "low")
    ];

    public static string EffortLabel(string? effort) => effort?.Trim().ToLowerInvariant() switch
    {
        "low" => "低",
        "medium" => "中",
        "high" => "高",
        "xhigh" => "极高",
        _ => ""
    };

    // Read the locally advertised model IDs only. No auth/config access or model request.
    public static string[] Installed() => InstalledEntries().Select(e => e.Slug).ToArray();

    public static ModelEntry[] InstalledEntries()
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        try
        {
            if (!Path.IsPathFullyQualified(home) || home.StartsWith(@"\\", StringComparison.Ordinal)) return [];
            var file = new FileInfo(Path.Combine(home, "models_cache.json"));
            if (!file.Exists || file.Length > 4 * 1024 * 1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return [];
            return ReadEntries(File.ReadAllText(file.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { return []; }
    }

    public static string[] Read(string json) => ReadEntries(json).Select(e => e.Slug).ToArray();

    public static ModelEntry[] ReadEntries(string json,bool cliCatalog=false)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 48 });
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ModelEntry>();
        foreach (var m in models.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object ||
                !m.TryGetProperty("slug", out var key) || key.ValueKind != JsonValueKind.String || key.GetString() is not { Length: > 0 and <= 100 } id ||
                m.TryGetProperty("visibility", out var visible) && visible.GetString() != "list" ||
                !cliCatalog && m.TryGetProperty("supported_in_api", out var api) && api.ValueKind == JsonValueKind.False ||
                !char.IsAsciiLetterOrDigit(id[0]) || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')) ||
                !seen.Add(id)) continue;

            string displayName = m.TryGetProperty("display_name", out var dn) && dn.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(dn.GetString())
                ? dn.GetString()!.Trim() : DisplayName(id);
            string summary = m.TryGetProperty("description", out var ds) && ds.ValueKind == JsonValueKind.String
                ? ds.GetString()!.Trim() : "";
            var efforts = new List<string>();
            if (m.TryGetProperty("supported_reasoning_levels", out var levels) && levels.ValueKind == JsonValueKind.Array)
            {
                foreach (var lvl in levels.EnumerateArray())
                {
                    string? ef = lvl.ValueKind == JsonValueKind.String
                        ? lvl.GetString()
                        : lvl.ValueKind == JsonValueKind.Object && lvl.TryGetProperty("effort", out var ep) && ep.ValueKind == JsonValueKind.String
                            ? ep.GetString()
                            : null;
                    if (!string.IsNullOrWhiteSpace(ef) && !efforts.Contains(ef.Trim(), StringComparer.OrdinalIgnoreCase))
                        efforts.Add(ef.Trim().ToLowerInvariant());
                }
            }
            string defEffort = m.TryGetProperty("default_reasoning_level", out var dr) && dr.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(dr.GetString())
                ? dr.GetString()!.Trim().ToLowerInvariant()
                : efforts.FirstOrDefault() ?? "";
            result.Add(new ModelEntry(id, displayName, summary, efforts.ToArray(), defEffort));
        }
        return result.OrderByDescending(e => e.Slug == Luna).Take(40).ToArray();
    }

    public static string DisplayName(string model) => model switch
    {
        Luna => "GPT-6-Luna",
        "gpt-5.6-luna" => "GPT-5.6-Luna",
        "opus" => "Opus",
        "sonnet" => "Sonnet",
        "haiku" => "Haiku",
        "" => "CLI 默认模型",
        _ => model
    };

    public static string Label(ModelOptions options)
    {
        string effort = EffortLabel(options.Effort);
        string suffix = effort.Length > 0 ? " · " + effort : "";
        return options.Engine switch
        {
            Engine.Dsh => "DSH · "+DisplayName(options.Model),
            Engine.Codex => "Codex · " + DisplayName(options.Model) + suffix,
            Engine.Claude => string.IsNullOrWhiteSpace(options.Model)
                ? ModelClient.Name(Engine.Claude) + suffix
                : "Claude · " + DisplayName(options.Model) + suffix,
            _ => ModelClient.Name(options.Engine) + (string.IsNullOrWhiteSpace(options.Model)?"":" · "+options.Model)
        };
    }
}
