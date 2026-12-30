using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

// A marker per tour avoids lost updates when the recorder and editor finish in either order.
// No timestamps, source paths, permissions, or changes to the recording/project settings.
internal static class GuideJournal
{
    private static string Marker(GuideKind kind) => Path.Combine(Program.Inspect ?? AppStorage.Home, "Guides",
        $"onboarding.tour.{kind.ToString().ToLowerInvariant()}.completed");

    public static bool Seen(GuideKind kind) => File.Exists(Marker(kind));

    public static void Complete(GuideKind kind)
    {
        try
        {
            var path = Marker(kind);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var marker = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only copy can still record or edit. The guide may return on the next start.
            Program.Trace("Guide state unavailable: " + ex.GetType().Name);
        }
    }

    public static bool OpenManual()
    {
        try
        {
            var binary = new DirectoryInfo(AppContext.BaseDirectory);
            var path = Path.Combine(binary.Name.Equals("App", StringComparison.OrdinalIgnoreCase)
                ? binary.Parent!.FullName : binary.FullName, "快速上手.txt");
            if (!File.Exists(path)) return false;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
