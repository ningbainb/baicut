using Vortice.Direct3D11;
namespace BaiCut.Media.Windows;

public sealed partial class PausedVideo
{
    // Opt-in measurement: the GPU may still have a queue of decode work at Present().
    // This 1-pixel readback is never built or used in a shipping configuration.
    public void DrainForMeasurement()
    {
        var desc = _picture.Description;
        desc.Width = desc.Height = 1;
        desc.Usage = ResourceUsage.Staging;
        desc.BindFlags = BindFlags.None;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var staging = _gpu.CreateTexture2D(desc);
        _context.CopySubresourceRegion(staging,0,0,0,0,_picture,0,new Vortice.Mathematics.Box(0,0,0,1,1,1));
        _context.Map(staging,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
        _context.Unmap(staging,0);
    }
}
