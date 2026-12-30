namespace BaiCut;

// Compiled into both the standalone inference worker and the desktop media assembly.
internal static class PackageStorage
{
    public static bool Portable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "BaiCut.portable"));
    public static string Root { get; } = ResolveRoot();
    public static string Data { get; } = Portable ? Path.Combine(Root, "Data") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut");

    private static string ResolveRoot()
    {
        var app = new DirectoryInfo(AppContext.BaseDirectory);
        // Only a packaged runtime has a sibling pair of launchers in its parent.
        if (Portable && app.Name.Equals("App", StringComparison.OrdinalIgnoreCase) &&
            app.Parent is { } parent && File.Exists(Path.Combine(parent.FullName, "BaiCut.Editor.exe")))
            return parent.FullName;
        return app.FullName;
    }
}
