using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

// The preference comes from DXGI, not the adapter name or a vendor list.
// A render-only board must not take capture away from a capable integrated GPU.
internal static class GraphicsDevices
{
    private static readonly Guid AdapterLuid=new("1D39518C-E220-4DA8-A07F-BA172552D6B1");
    private const DeviceCreationFlags Video=DeviceCreationFlags.BgraSupport|DeviceCreationFlags.VideoSupport;
    public static ID3D11Device Open(CaptureCodec? encode=null,bool system=false)
    {
        if(!system)
        {
            try
            {
                using var factory=DXGI.CreateDXGIFactory2<IDXGIFactory6>(false);
                for(uint index=0;index<16;index++)
                {
                    if(factory.EnumAdapterByGpuPreference<IDXGIAdapter1>(index,GpuPreference.HighPerformance,out var adapter).Failure || adapter==null)break;
                    using(adapter)
                    {
                        var desc=adapter.Description1;
                        if((desc.Flags&(AdapterFlags.Software|AdapterFlags.Remote))!=0)continue;
                        if(encode is { } codec && codec!=CaptureCodec.ProRes422 && !SupportsEncoder(desc,codec))continue;
                        if(D3D11.D3D11CreateDevice(adapter,DriverType.Unknown,Video,[FeatureLevel.Level_11_0],out var device).Success && device!=null)
                            return device;
                    }
                }
            }
            catch(Exception e) when(e is SharpGen.Runtime.SharpGenException or NotSupportedException or EntryPointNotFoundException or COMException){}
        }
        return D3D11.D3D11CreateDevice(DriverType.Hardware,Video,[FeatureLevel.Level_11_0]);
    }

    private static bool SupportsEncoder(AdapterDescription1 adapter,CaptureCodec codec)
    {
        MFStartup().CheckError();
        nint handles=0;
        uint count=0;
        try
        {
            using var attrs=MFCreateAttributes(1);
            var luid=adapter.Luid;
            attrs.Set(AdapterLuid,((ulong)(uint)luid.HighPart<<32)|luid.LowPart).CheckError();
            var input=new RegisterTypeInfo{GuidMajorType=MediaTypeGuids.Video,GuidSubtype=VideoFormatGuids.NV12};
            var output=new RegisterTypeInfo{GuidMajorType=MediaTypeGuids.Video,GuidSubtype=codec==CaptureCodec.Hevc?VideoFormatGuids.Hevc:VideoFormatGuids.H264};
            const uint hardware=4,sortAndFilter=0x40;
            MFTEnum2(TransformCategoryGuids.VideoEncoder,hardware|sortAndFilter,input,output,attrs,out handles,out count);
            return count>0;
        }
        finally
        {
            if(handles!=0)
            {
                for(int i=0;i<count;i++)Marshal.Release(Marshal.ReadIntPtr(handles,i*IntPtr.Size));
                Marshal.FreeCoTaskMem(handles);
            }
            MFShutdown().CheckError();
        }
    }
}
