using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Graphics;

namespace BaiCut.Desktop;

// Live DWM relationship between two top-level windows. No capture thread,
// CPU readback, audio stream or temporary media file is needed for preview.
internal sealed class MirrorThumbnail : IDisposable
{
    private nint _id;
    private readonly SourceChoice _source;
    private SizeInt32 _sourceSize;
    private Native.Rect _area;

    [StructLayout(LayoutKind.Sequential)]
    private struct Properties
    {
        public uint Flags;
        public Native.Rect Destination,Source;
        public byte Opacity;
        public int Visible, ClientOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint owner,nint source,out nint id);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint id);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint id,ref Properties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint id,out SizeInt32 size);

    public MirrorThumbnail(nint owner,SourceChoice source)
    {
        _source=source;
        if(Native.StillWindow(source) && DwmRegisterThumbnail(owner,source.Handle,out var id)>=0) _id=id;
    }

    public bool Place(Native.Rect area)
    {
        if(_id==0 || !Native.StillWindow(_source) ||
            DwmQueryThumbnailSourceSize(_id,out var size)<0) return false;
        if(area.Left==_area.Left && area.Top==_area.Top && area.Width==_area.Width &&
            area.Height==_area.Height && size.Width==_sourceSize.Width && size.Height==_sourceSize.Height)
            return true;
        var box=PhoneInput.Fit(area.Width,area.Height,size.Width,size.Height);
        if(box.Width==0 || box.Height==0)return false;
        int x=area.Left+box.X,y=area.Top+box.Y;
        var p=new Properties
        {
            Flags=1|4|8|16, Visible=1,Opacity=255,ClientOnly=0,
            Destination=new Native.Rect{Left=x,Top=y,Right=x+box.Width,Bottom=y+box.Height}
        };
        if (DwmUpdateThumbnailProperties(_id,ref p)<0) return false;
        _area=area;
        _sourceSize=size;
        return true;
    }

    public void Dispose()
    {
        if (_id!=0) DwmUnregisterThumbnail(_id);
        _id=0;
    }
}
