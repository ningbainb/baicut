using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using Windows.AI.MachineLearning;
using Windows.Storage.Streams;
using WinRT;

namespace BaiCut.Media.Windows;

// One owner, one inference at a time. No WinML model or working set in an
// ordinary project. Use a single CPU lane for the small network, leaving
// the graphics queue free for screen capture, composition and encoding.
public sealed class PortraitProcessor : IDisposable
{
    internal const int Width=256,Height=144,Area=Width*Height,Bytes=Area*4;
    private readonly byte[] _rgb=GC.AllocateArray<byte>(Bytes*3,pinned:true);
    private readonly byte[] _mask=GC.AllocateArray<byte>(Bytes,pinned:true);
    private readonly LearningModelSession _session;
    private readonly LearningModelBinding _binding;
    private readonly TensorFloat _input,_output;
    private Vector4[]? _blur,_scratch;
    private byte[]? _map;
    private bool _disposed;

    [ComImport,Guid("c71e953f-37b4-4564-8658-d8396866db0d"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionOptions { void SetIntraOpNumThreadsOverride(uint threads); }

    public PortraitProcessor()
    {
        try
        {
            using var file=typeof(PortraitProcessor).Assembly.GetManifestResourceStream("BaiCut.Portrait")
                ??throw new FileNotFoundException("缺少人像分割模型。");
            using var buffer=new InMemoryRandomAccessStream();
            using var stream=buffer.AsStreamForWrite();
            file.CopyTo(stream);stream.Flush();
            buffer.Seek(0);
            using var model=LearningModel.LoadFromStream(RandomAccessStreamReference.CreateFromStream(buffer));
            var options=new LearningModelSessionOptions();
            options.As<ISessionOptions>().SetIntraOpNumThreadsOverride(1);
            _session=new(model,new LearningModelDevice(LearningModelDeviceKind.Cpu),options);
            _binding=new(_session);
            _input=TensorFloat.CreateFromBuffer([1,3,Height,Width],_rgb.AsBuffer());
            _output=TensorFloat.CreateFromBuffer([1,1,Height,Width],_mask.AsBuffer());
            _binding.Bind("rgb",_input);
            _binding.Bind("mask",_output);
        }
        catch(Exception ex)
        {
            Dispose();
            throw new InvalidOperationException("无法启动本机 AI 人像处理，请检查 Windows 机器学习组件。",ex);
        }
    }

    private Span<float> Input=>MemoryMarshal.Cast<byte,float>(_rgb.AsSpan());
    internal void Bgra(ReadOnlySpan<byte> data,int width,int height)
    {
        if(width<=0||height<=0||data.Length!=checked(width*height*4))throw new ArgumentException("Invalid BGRA portrait.");
        var rgb=Input;
        for(int y=0;y<Height;y++)
        {
            int row=((2*y+1)*height/(Height*2))*width;
            for(int x=0;x<Width;x++)
            {
                int n=(row+(2*x+1)*width/(Width*2))*4,p=y*Width+x;
                rgb[p]=data[n+2]*(1f/255);
                rgb[p+Area]=data[n+1]*(1f/255);
                rgb[p+Area*2]=data[n]*(1f/255);
            }
        }
    }

    internal void Nv12(ReadOnlySpan<byte> data,int width,int height,bool hd,bool full)
    {
        if(width<=0||height<=0||((width|height)&1)!=0||data.Length<checked(width*height*3/2))
            throw new ArgumentException("Invalid NV12 portrait.");
        var rgb=Input;
        float l=full?1f/255:1f/219,c=full?1f/255:1f/224;
        float red=c*(hd?1.5748f:1.402f),blue=c*(hd?1.8556f:1.772f);
        float gu=c*(hd?-.187324f:-.344136f),gv=c*(hd?-.468124f:-.714136f);
        for(int y=0;y<Height;y++)
        {
            int v=(2*y+1)*height/(Height*2);
            int uvRow=(height+v/2)*width;
            for(int x=0;x<Width;x++)
            {
                int u=(2*x+1)*width/(Width*2),p=y*Width+x,uv=uvRow+(u&~1);
                float lum=(data[v*width+u]-(full?0:16))*l;
                float cb=data[uv]-128,cr=data[uv+1]-128;
                rgb[p]=Math.Clamp(lum+red*cr,0,1);
                rgb[p+Area]=Math.Clamp(lum+gu*cb+gv*cr,0,1);
                rgb[p+Area*2]=Math.Clamp(lum+blue*cb,0,1);
            }
        }
    }

    // One small BGRA texture contains both defocused background and coverage.
    // The sharp foreground never makes a round trip through the network.
    internal void Evaluate(Span<byte> map,PortraitBackground mode,int amount)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(map.Length!=Bytes||mode is not (PortraitBackground.Blur or PortraitBackground.Cutout))
            throw new ArgumentException("Invalid portrait treatment.");
        var result=_session.Evaluate(_binding,string.Empty);
        if(!result.Succeeded)throw new InvalidOperationException($"人像分割失败 ({result.ErrorStatus:X8})。");
        var mask=MemoryMarshal.Cast<byte,float>(_mask);
        var rgb=Input;
        PortraitEdges.Write(mask,rgb,Width,Height,map);
        if(mode==PortraitBackground.Cutout)return;
        _blur??=new Vector4[Area];
        _scratch??=new Vector4[Area];
        for(int p=0;p<Area;p++)
        {
            float w=1-map[4*p+3]*(1f/255);
            _blur[p]=new Vector4(rgb[p+Area*2],rgb[p+Area],rgb[p],1)*(w*w);
        }
        int r=1+Math.Clamp(amount,1,100)*12/100;
        // Two tent passes on weighted colour and weight together. Dividing
        // only at the end prevents faces from bleeding onto the backdrop.
        for(int i=0;i<2;i++)
        {
            BlurRows(_blur,_scratch,Width,Height,r);
            BlurRows(_scratch,_blur,Height,Width,r);
        }
        for(int p=0;p<Area;p++)
        {
            var z=_blur[p];
            if(z.W<=1e-5f)z=new(rgb[p+Area*2],rgb[p+Area],rgb[p],1);
            var b=Vector4.Min(z*(255f/z.W)+new Vector4(.5f),new Vector4(255));
            map[4*p]=(byte)b.X;
            map[4*p+1]=(byte)b.Y;
            map[4*p+2]=(byte)b.Z;
        }
    }

    private static void BlurRows(Vector4[] src,Vector4[] dst,int w,int h,int r)
    {
        for(int row=0;row<h;row++)
        {
            int start=row*w;
            Vector4 sum=src[start]*(r+1);
            for(int x=1;x<=r;x++)sum+=src[start+x];
            for(int x=0;x<w;x++)
            {
                dst[x*h+row]=sum;
                sum+=src[start+Math.Min(w-1,x+r+1)]-src[start+Math.Max(0,x-r)];
            }
        }
    }

    // Thumbnail and camera panel use premultiplied BGRA. Video playback
    // and final render use the same map directly in the D3D overlay pass.
    public void Process(byte[] pixels,int width,int height,byte[] destination,PortraitBackground mode,int amount)
    {
        Bgra(pixels,width,height);
        _map??=new byte[Bytes];
        Evaluate(_map,mode,amount);
        if(destination.Length!=pixels.Length)throw new ArgumentException("Invalid destination.");
        var src=MemoryMarshal.Cast<byte,uint>(pixels.AsSpan());
        var dst=MemoryMarshal.Cast<byte,uint>(destination.AsSpan());
        bool remove=mode==PortraitBackground.Cutout;
        for(int y=0;y<height;y++)
        {
            float v=Math.Clamp((y+.5f)*Height/height-.5f,0,Height-1.001f);
            int row=(int)v*Width;
            v-=(int)v;
            for(int x=0;x<width;x++)
            {
                float u=Math.Clamp((x+.5f)*Width/width-.5f,0,Width-1.001f);
                int offset=(row+(int)u)*4,i=(y*width+x)*4;
                u-=(int)u;
                float Tap(int n)
                {
                    const int stride=4*Width;
                    float a=float.Lerp(_map[n],_map[n+4],u);
                    float b=float.Lerp(_map[n+stride],_map[n+stride+4],u);
                    return float.Lerp(a,b,v);
                }
                float coverage=Tap(offset+3);
                if(coverage>=254.5f){dst[i/4]=src[i/4]|0xff000000u;continue;}
                if(remove && coverage<.5f){dst[i/4]=0;continue;}
                float alpha=coverage*(1f/255);
                destination[i+3]=remove?(byte)(coverage+.5f):(byte)255;
                for(int k=0;k<3;k++)
                    destination[i+k]=(byte)(pixels[i+k]*alpha+(remove?0:Tap(offset+k)*(1-alpha))+.5f);
            }
        }
    }

    internal void Trim(){_blur=null;_scratch=null;_map=null;}

    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        _binding?.Clear();
        _input?.Dispose();_output?.Dispose();
        _session?.Dispose();
    }
}
