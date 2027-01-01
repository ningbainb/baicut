using System.Reflection;

namespace BaiCut.Intelligence;

// Use the exact documents that the release script ships. Never send an edited file
// from the portable folder or the active project through app_help.
internal static class UserManual
{
    private static readonly Lazy<string> Full = new(() =>
    {
        var version = typeof(UserManual).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "dev";
        return $"BaiCut {version}  ·  Windows 11 x64\n\n" + Read("Portable") + "\n\n" + Read("Quickstart");
    });

    private static string Read(string name)
    {
        using var file = typeof(UserManual).Assembly.GetManifestResourceStream($"BaiCut.{name}.txt")
            ?? throw new InvalidOperationException("缺少随应用安装的使用说明。");
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Trim();
    }

    internal static string Find(string query)
    {
        var manual = Full.Value;
        if (query is "" or "帮助" or "使用说明") return manual;
        // Headings in the plain text guide are separated by blank lines. A question
        // usually needs one or two sections, not the entire manual in model context.
        var sections = manual.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        string Match(string term) => string.Join("\n\n", sections.Where(
            text => text.Contains(term, StringComparison.OrdinalIgnoreCase)));
        string result = Match(query);
        if (result.Length > 0) return result;
        foreach (var term in new[] { "引导", "快捷键", "鼠标跟随", "麦克风", "摄像头", "系统声音", "音效", "字幕", "动效", "录制", "导出", "保存", "AI 剪辑" })
            if (query.Contains(term, StringComparison.OrdinalIgnoreCase) && Match(term) is { Length: > 0 } part) return part;
        return manual;
    }
}
