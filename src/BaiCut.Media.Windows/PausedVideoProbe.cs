using Vortice.Direct3D11;
namespace BaiCut.Media.Windows;

public sealed partial class PausedVideo
{
    public string? DiagnosticFrame {get;set;}
    public static string CheckMovie(VideoAsset asset)
    {
        using var reader=new LocalFrames(asset);
        foreach(long target in new long[]{0,10000000,4500000,18300000})
            if(!reader.Read(target,()=>false,(_,_,_)=>{}) || reader.Stamp>target+50 || reader.End<=target+50)
                throw new InvalidDataException($"No matching frame at {target} in {asset.Width}x{asset.Height}.");
        return $"First PTS and random seeks verified for {asset.Width} x {asset.Height}, lead {asset.VideoLead}.";
    }
    partial void InspectBackBuffer()
    {
        if(DiagnosticFrame is not {} path)return;
        var desc=_back.Description;
        desc.Usage=ResourceUsage.Staging;
        desc.BindFlags=BindFlags.None;
        desc.MiscFlags=ResourceOptionFlags.None;
        desc.CPUAccessFlags=CpuAccessFlags.Read;
        using var staging=_gpu.CreateTexture2D(desc);
        _context.CopyResource(staging,_back);
        var mapped=_context.Map(staging,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
        try
        {
            using var file=File.Create(path);
            var row=new byte[desc.Width*4];
            for(int i=0;i<desc.Height;i++){
                System.Runtime.InteropServices.Marshal.Copy(mapped.DataPointer+(int)(i*mapped.RowPitch),row,0,row.Length);
                file.Write(row);
            }
        }
        finally{_context.Unmap(staging,0);}
    }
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
