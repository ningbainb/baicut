#if BAICUT_DIAGNOSTICS
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace BaiCut.Desktop;

internal static class Inspection
{
    public static async Task SaveAsync(FrameworkElement root, string folder, string name, int width = 0)
    {
        for(int i=0;i<50 && (!root.IsLoaded || root.ActualWidth<=0 || root.ActualHeight<=0);i++)await Task.Delay(25);
        if(!root.IsLoaded || root.ActualWidth<=0 || root.ActualHeight<=0)
            throw new InvalidOperationException("Missing layout before rendering "+name);
        var bitmap = new RenderTargetBitmap();
        if (width>0)
        {
            int logical = Math.Max(1,(int)Math.Round(width / root.XamlRoot.RasterizationScale));
            await bitmap.RenderAsync(root,logical,(int)Math.Round(logical*root.ActualHeight/root.ActualWidth));
        }
        else await bitmap.RenderAsync(root);
        var buffer = await bitmap.GetPixelsAsync();
        using var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer);
        var pixels = new byte[buffer.Length];
        reader.ReadBytes(pixels);
        using var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.CreateNew, FileAccess.ReadWrite);
        using var stream = file.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth,
            (uint)bitmap.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
    }
}
#endif
