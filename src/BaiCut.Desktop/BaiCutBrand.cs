using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BaiCut.Desktop;

// A single brand source for detached windows and in-app images. State colors
// for record, pause and selection continue to come from the control palette.
internal static class BaiCutBrand
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    internal static void Apply(Window window)
    {
        var path = Asset("BaiCut.ico");
        if (File.Exists(path)) window.AppWindow.SetIcon(path);
    }

    internal static Image Logo(double size) => new()
    {
        Width = size, Height = size, IsHitTestVisible = false,
        Source = new BitmapImage
        {
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            DecodePixelWidth = (int)(size * 4),
            UriSource = new Uri(Asset("BaiCut.png"))
        }
    };
}
