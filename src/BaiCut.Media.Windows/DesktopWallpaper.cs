using System.Runtime.InteropServices;
using BaiCut.Core;
using Windows.Graphics.Imaging;

namespace BaiCut.Media.Windows;

// Prepare the clean layer once per recording. Only an existing local still
// image is eligible. Dynamic, shared or inaccessible sources use a solid color.
internal static class DesktopWallpaper
{
    [ComImport,Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWallpaper
    {
        void SetWallpaper(nint monitor,nint file);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)]string monitor,[MarshalAs(UnmanagedType.LPWStr)]out string file);
        void GetMonitorDevicePathAt(uint index,[MarshalAs(UnmanagedType.LPWStr)]out string path);
        void GetMonitorDevicePathCount(out uint count);
        void GetMonitorRect([MarshalAs(UnmanagedType.LPWStr)]string path,out DesktopSurfaces.Rect rect);
        void SetColor(uint color);
        void GetColor(out uint color);
        void SetPosition(int position);
        void GetPosition(out int position);
    }
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private static (string? File,int Style,uint Color) Settings(FrameRect monitor)
    {
        var type=Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"),true)!;
        var wall=(IWallpaper)Activator.CreateInstance(type)!;
        try
        {
            wall.GetColor(out uint color);
            wall.GetPosition(out int mode);
            wall.GetMonitorDevicePathCount(out uint count);
            for(uint i=0;i<Math.Min(50u,count);i++)
            {
                wall.GetMonitorDevicePathAt(i,out var id);
                wall.GetMonitorRect(id,out var bounds);
                if(bounds.Frame!=monitor)continue;
                wall.GetWallpaper(id,out string file);
                return (file,mode,color);
            }
            return (null,mode,color);
        }
        finally{Marshal.ReleaseComObject(wall);}
    }

    internal static async Task<byte[]> Image(FrameRect monitor,FrameRect region,CaptureSize canvas)
    {
        var (file,mode,color)=Settings(monitor);
        if(!string.IsNullOrWhiteSpace(file) && Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\",StringComparison.Ordinal)
            && new DriveInfo(Path.GetPathRoot(file)!).DriveType==DriveType.Fixed)
        {
            var info=new FileInfo(file);
            if(info.Exists && (info.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint))==0 &&
                info.Length is >0 and <67_108_864)
            {
                using var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                using var input=stream.AsRandomAccessStream();
                var codec=await BitmapDecoder.CreateAsync(input);
                uint w=codec.PixelWidth,h=codec.PixelHeight;
                if(w>0 && h>0 && (long)w*h<=100_000_000)
                {
                    double scale=Math.Min(1,Math.Min(4096d/Math.Max(w,h),Math.Sqrt(9_000_000d/w/h)));
                    uint decodedW=Math.Max(1,(uint)Math.Round(w*scale)),decodedH=Math.Max(1,(uint)Math.Round(h*scale));
                    var decoded=await codec.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,
                        new BitmapTransform{ScaledWidth=decodedW,ScaledHeight=decodedH,InterpolationMode=BitmapInterpolationMode.Linear},
                        ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.DoNotColorManage);
                    var pixels=decoded.DetachPixelData();
                    if(pixels.Length==(long)decodedW*decodedH*4)
                    {
                        var area=mode==5?new FrameRect(GetSystemMetrics(76),GetSystemMetrics(77),GetSystemMetrics(78),GetSystemMetrics(79)):monitor;
                        return Pack(region,canvas,color,pixels,(int)decodedW,(int)decodedH,area,mode,(int)w,(int)h);
                    }
                }
            }
        }
        return Pack(region,canvas,color);
    }

    // COLORREF -> limited range BT.709 NV12, with the same crop, scale and
    // chroma alignment as the video processor. This never runs per frame.
    internal static byte[] Pack(FrameRect region,CaptureSize canvas,uint color,byte[]? pixels=null,int w=0,int h=0,
        FrameRect monitor=default,int mode=4,int originalW=1,int originalH=1)
    {
        int size=checked(canvas.Width*canvas.Height);
        var output=GC.AllocateUninitializedArray<byte>(size*3/2);
        output.AsSpan(0,size).Fill(16);
        output.AsSpan(size).Fill(128);
        var view=canvas.Fit(region.Width,region.Height);
        static int[] Axis(int length,int origin,int extent,double start,double span,int resolution,bool tile)
        {
            var lookup=new int[length];
            for(int i=0;i<length;i++)
            {
                double q=(origin+(i+.5)*extent/length-start)/span;
                if(tile)q-=Math.Floor(q);
                lookup[i]=q is >=0 and <1?Math.Min(resolution-1,(int)(q*resolution)):-1;
            }
            return lookup;
        }
        double sx=(double)monitor.Width/originalW,sy=(double)monitor.Height/originalH;
        double k=mode switch {0 or 1=>1,3=>Math.Min(sx,sy),_=>Math.Max(sx,sy)};
        double width=mode==2?monitor.Width:originalW*k,height=mode==2?monitor.Height:originalH*k;
        double left=mode==1?0:monitor.X+(monitor.Width-width)*.5;
        double top=mode==1?0:monitor.Y+(monitor.Height-height)*.5;
        var xs=pixels==null?null:Axis(view.Width,region.X,region.Width,left,width,w,mode==1);
        var ys=pixels==null?null:Axis(view.Height,region.Y,region.Height,top,height,h,mode==1);
        for(int y=0;y<view.Height;y++)
        {
            int row=(y+view.Y)*canvas.Width+view.X,uv=size+(y+view.Y)/2*canvas.Width+view.X;
            int yy=ys?[y]??-1;
            for(int x=0;x<view.Width;x++)
            {
                int r=(int)(color&255),g=(int)((color>>8)&255),b=(int)((color>>16)&255);
                if(pixels!=null && yy>=0 && xs![x]>=0)
                {
                    int at=4*(yy*w+xs[x]);
                    b=pixels[at];g=pixels[at+1];r=pixels[at+2];
                }
                output[row+x]=(byte)(16+((47*r+157*g+16*b+128)>>8));
                if(((x|y)&1)==0)
                {
                    output[uv+x]=(byte)(128+((-26*r-87*g+113*b+128)>>8));
                    output[uv+x+1]=(byte)(128+((112*r-102*g-10*b+128)>>8));
                }
            }
        }
        return output;
    }
}
