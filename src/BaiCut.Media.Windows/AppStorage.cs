namespace BaiCut.Media.Windows;

// A portable copy keeps BaiCut's settings and recordings beside the executable.
// Runtime scratch files and external CLI sign-ins remain under the user's Windows profile.
public static class AppStorage
{
    private const string Inside = "@app/";
    public static bool Portable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "BaiCut.portable"));
    public static string Home { get; } = Portable ? Path.Combine(AppContext.BaseDirectory, "Data") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut");

    public static string StorePath(string path)
    {
        if (!Portable || string.IsNullOrWhiteSpace(path)) return path;
        var relative = Path.GetRelativePath(AppContext.BaseDirectory, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(@"..\", StringComparison.Ordinal))
            return path;
        return Inside + relative.Replace('\\', '/');
    }

    public static string RestorePath(string path)
    {
        if (!Portable || string.IsNullOrWhiteSpace(path) || !path.StartsWith(Inside, StringComparison.Ordinal)) return path;
        var relative = path[Inside.Length..];
        if (Path.IsPathRooted(relative) || relative.Split('/', '\\').Contains("..")) return "";
        return Path.GetFullPath(relative, AppContext.BaseDirectory);
    }
}
