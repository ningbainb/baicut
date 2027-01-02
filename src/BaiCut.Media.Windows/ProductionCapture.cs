using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

public static partial class ProductionCapture
{
    private const string Lib="BaiCut.Avc.dll";
    private const DllImportSearchPath Search=DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32;
    [DllImport(Lib,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]private static extern int bc_pr_available();
    [DllImport(Lib,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_pr_open([MarshalAs(UnmanagedType.LPUTF8Str)]string path,int w,int h,int fps,int audio,int threads,out nint writer);
    [DllImport(Lib,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]private static extern int bc_pr_close(nint writer);
    [DllImport(Lib,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_pr_picture(nint writer,nint data,int stride,long stamp,long duration);
    [DllImport(Lib,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_pr_audio(nint writer,nint pcm,int bytes);

    private static readonly Lazy<bool> Supported=new(()=>
    {
        try{return System.Runtime.Intrinsics.X86.Ssse3.IsSupported&&bc_pr_available()!=0;}
        catch(Exception e)when(e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException){return false;}
    });
    public static bool Available=>Supported.Value;

    [DllImport(Lib,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_pr_register();
    private static readonly Lazy<bool> Reader=new(()=>
    {
        if(!Available)return false;
        MFStartup().CheckError();
        try
        {
            if(bc_pr_register()<0){MFShutdown();return false;}
            AppDomain.CurrentDomain.ProcessExit+=(_,_)=>MFShutdown();
            return true;
        }
        catch(EntryPointNotFoundException){MFShutdown();return false;}
    });
    internal static void PrepareReader(string path)
    {
        if(Path.GetExtension(path).Equals(".mov",StringComparison.OrdinalIgnoreCase))_=Reader.Value;
    }
    private static void Check(int value)
    {
        if(value<0)throw new IOException($"ProRes 写入失败，请检查磁盘空间与目录权限。({value})");
    }

    internal static T Write<T>(ID3D11Device device,uint width,uint height,uint fps,string destination,bool audio,
        Func<IMFVideoSampleAllocatorEx,Action<IMFSample>,Action<IMFSample>?,T> pump)
    {
        if(!Available)throw new NotSupportedException("此版本缺少内置 ProRes 组件，请使用完整安装包或便携包。");
        using var manager=MFCreateDXGIDeviceManager();
        manager.ResetDevice(device).CheckError();
        using var input=MFCreateMediaType();
        HardwareVideo.SetVideoType(input,VideoFormatGuids.Argb32,width,height,fps);
        input.Set(MediaTypeAttributeKeys.AllSamplesIndependent,true).CheckError();
        using var attributes=MFCreateAttributes(1);
        attributes.Set(TransformAttributeKeys.D3D11Bindflags,(uint)BindFlags.RenderTarget).CheckError();
        using var allocator=new IMFVideoSampleAllocatorEx(MFCreateVideoSampleAllocatorEx(typeof(IMFVideoSampleAllocatorEx).GUID));
        allocator.SetDirectXManager(manager);
        bool uhd=(long)width*height>2560*1440;
        allocator.InitializeSampleAllocatorEx(2,uhd?6:9,attributes,input);
        using var context=device.ImmediateContext;
        var desc=new Texture2DDescription
        {
            Width=width,Height=height,Format=Format.B8G8R8A8_UNorm,ArraySize=1,MipLevels=1,
            SampleDescription=new SampleDescription(1,0),Usage=ResourceUsage.Staging,
            BindFlags=BindFlags.None,CPUAccessFlags=CpuAccessFlags.Read
        };
        using var a=device.CreateTexture2D(desc);using var b=device.CreateTexture2D(desc);
        ID3D11Texture2D current=a,previous=b;
        long stamp=0,duration=0;
        bool queued=false;
        // No frame-sized managed buffers. Bound the number of ProRes input
        // planes in flight. Never wait for a map on the WGC callback thread.
        int threads=Math.Clamp(Environment.ProcessorCount/2,1,uhd?3:5);
        using(File.Open(destination,FileMode.CreateNew,FileAccess.Write)){}
        Check(bc_pr_open(destination,(int)width,(int)height,(int)fps,audio?1:0,threads,out var writer));

        void Flush()
        {
            if(!queued)return;
            queued=false;
            var map=context.Map(previous,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
            try{Check(bc_pr_picture(writer,map.DataPointer,checked((int)map.RowPitch),stamp,duration));}
            finally{context.Unmap(previous,0);}
        }
        void Send(IMFSample sample)
        {
            using var buffer=sample.GetBufferByIndex(0);
            using var dxgi=buffer.QueryInterface<IMFDXGIBuffer>();
            using var surface=new ID3D11Texture2D(dxgi.GetResource(typeof(ID3D11Texture2D).GUID));
            var info=surface.Description;
            if(info.Format!=desc.Format||info.Width!=width||info.Height!=height)
                throw new InvalidDataException("ProRes 要求与画面尺寸匹配的 BGRA 帧。");
            context.CopySubresourceRegion(current,0,0,0,0,surface,dxgi.SubresourceIndex);
            Flush();
            (previous,current)=(current,previous);
            stamp=sample.SampleTime;duration=sample.SampleDuration;queued=true;
        }
        void Sound(IMFSample sample)=>SendAudio(writer,sample);
        bool success=false;
        try
        {
            var result=pump(allocator,Send,audio?Sound:null);
            Flush();success=true;
            return result;
        }
        finally
        {
            int error=bc_pr_close(writer);
            if(success)Check(error);
        }
    }
}
