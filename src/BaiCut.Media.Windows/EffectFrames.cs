using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using WinRT;
using MediaAbi=ABI.Windows.Media;
using EffectsAbi=ABI.Windows.Media.Effects;

namespace BaiCut.Media.Windows;

// Our two WinRT extensions own these interface entries. Reuse the SDK's
// configuration/teardown callbacks and implement only the frame methods
// against Windows.Media.Effects.h. Projecting both borrowed VideoFrames and
// the context charges 3 x 1,200,000 bytes of GC pressure on EVERY frame.
internal static unsafe class EffectFrames
{
    private static readonly Guid MediaFrame=new("bfb52f8c-5943-47d8-8e10-05308aa5fbd0");
    private static readonly Guid Access=new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
    private static readonly Guid TextureId=typeof(ID3D11Texture2D).GUID;
    private const int Inspectable=6;

    private static ComWrappers.ComInterfaceEntry[] Entries(Guid iid,nint standard,int methods,int slot,
        delegate* unmanaged[Stdcall]<nint,nint,int> frame)
    {
        // Allocate a private immutable implementation once for each class.
        // Neither the system table nor any other object is modified.
        int bytes=(Inspectable+methods)*sizeof(nint);
        var own=RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(EffectFrames),bytes);
        Buffer.MemoryCopy((void*)standard,(void*)own,bytes,bytes);
        ((nint*)own)[Inspectable+slot]=(nint)frame;
        return [
            new(){IID=iid,Vtable=own},
            new(){IID=MediaAbi.IMediaExtensionMethods.IID,Vtable=MediaAbi.IMediaExtensionMethods.AbiToProjectionVftablePtr}
        ];
    }

    public sealed class Pointer : IWinRTExposedTypeDetails
    {
        private static readonly ComWrappers.ComInterfaceEntry[] Table=Entries(
            EffectsAbi.IBasicVideoEffectMethods.IID,EffectsAbi.IBasicVideoEffectMethods.AbiToProjectionVftablePtr,8,5,&Process);
        public ComWrappers.ComInterfaceEntry[] GetExposedInterfaces()=>Table;
    }

    public sealed class Portrait : IWinRTExposedTypeDetails
    {
        private static readonly ComWrappers.ComInterfaceEntry[] Table=Entries(
            EffectsAbi.IVideoCompositorMethods.IID,EffectsAbi.IVideoCompositorMethods.AbiToProjectionVftablePtr,5,2,&Composite);
        public ComWrappers.ComInterfaceEntry[] GetExposedInterfaces()=>Table;
    }

    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static int Process(nint self,nint context)
    {
        try
        {
            ComWrappersSupport.FindObject<PointerEffect>(self).ProcessSurface(context);
            return 0;
        }
        catch(Exception ex){return Marshal.GetHRForException(ex);}
    }

    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static int Composite(nint self,nint context)
    {
        try
        {
            var effect=ComWrappersSupport.FindObject<PortraitCompositor>(self);
            using var output=Video(context,2,true,out var time);
            using var background=Video(context,1,time==null,out var fallback);
            using var overlay=FirstOverlay(context);
            effect.Composite(output,background,overlay,time??fallback??TimeSpan.Zero);
            return 0;
        }
        catch(Exception ex){return Marshal.GetHRForException(ex);}
    }

    private static nint Method(nint obj,int index)
    {
        if(obj==0)throw new ArgumentNullException(nameof(obj));
        return (*(nint**)obj)[index];
    }

    // All property getters return one owned reference. Do not call Close
    // on the player's borrowed frames. Only release our own references.
    private readonly ref struct Ref(nint ptr)
    {
        internal nint Ptr=>ptr;
        public void Dispose(){if(ptr!=0)Marshal.Release(ptr);}
    }

    private static Ref Get(nint obj,int slot)
    {
        nint result=0;
        var get=(delegate* unmanaged[Stdcall]<nint,nint*,int>)Method(obj,Inspectable+slot);
        Marshal.ThrowExceptionForHR(get(obj,&result));
        return new(result);
    }

    private static Ref As(nint obj,Guid iid)
    {
        if(obj==0)throw new ArgumentNullException(nameof(obj));
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(obj,in iid,out nint ptr));
        return new(ptr);
    }

    internal static ID3D11Texture2D Video(nint context,int slot,bool timestamp,out TimeSpan? time)
    {
        using var frame=Get(context,slot);
        time=null;
        if(timestamp)
        {
            using var media=As(frame.Ptr,MediaFrame);
            using var relative=Get(media.Ptr,3); // IMediaFrame.RelativeTime
            if(relative.Ptr!=0)
            {
                long ticks=0;
                var read=(delegate* unmanaged[Stdcall]<nint,long*,int>)Method(relative.Ptr,Inspectable);
                Marshal.ThrowExceptionForHR(read(relative.Ptr,&ticks));
                time=TimeSpan.FromTicks(ticks);
            }
        }
        using var surface=Get(frame.Ptr,2); // IVideoFrame.Direct3DSurface
        return Texture(surface.Ptr);
    }

    private static ID3D11Texture2D? FirstOverlay(nint context)
    {
        using var overlays=Get(context,0); // IVectorView<IDirect3DSurface>
        uint count=0;
        var size=(delegate* unmanaged[Stdcall]<nint,uint*,int>)Method(overlays.Ptr,Inspectable+1);
        Marshal.ThrowExceptionForHR(size(overlays.Ptr,&count));
        if(count==0)return null;
        nint ptr=0;
        var at=(delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Method(overlays.Ptr,Inspectable);
        Marshal.ThrowExceptionForHR(at(overlays.Ptr,0,&ptr));
        using var surface=new Ref(ptr);
        return Texture(ptr);
    }

    private static ID3D11Texture2D Texture(nint surface)
    {
        using var access=As(surface,Access); // IDirect3DDxgiInterfaceAccess
        var iid=TextureId;
        nint ptr=0;
        var get=(delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)Method(access.Ptr,3);
        Marshal.ThrowExceptionForHR(get(access.Ptr,&iid,&ptr));
        return new(ptr);
    }
}
