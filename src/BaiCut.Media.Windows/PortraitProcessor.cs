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
    internal const int Width=256,Height=144,Area=Width*Height,Plane=Area*4;
    internal const int Confidence=Plane*2,Palette=Confidence+Area,Tones=Palette+PortraitPalette.Count;
    internal const int TextureBytes=Tones+PortraitPalette.ToneBytes;
    // Focus strength is copied as a draw constant, not a texture sample.
    internal const int Bytes=TextureBytes+2;
    private readonly byte[] _rgb=GC.AllocateArray<byte>(Plane*3,pinned:true);
    private readonly byte[] _mask=GC.AllocateArray<byte>(Plane,pinned:true);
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
            var options=new LearningModelSessionOptions{CloseModelOnSessionCreation=true};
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
    private void Bgra(ReadOnlySpan<byte> data,int width,int height,int left,int top,int spanX,int spanY)
    {
        if(width<=0||height<=0||data.Length!=checked(width*height*4))throw new ArgumentException("Invalid BGRA portrait.");
        var rgb=Input;
        for(int y=0;y<Height;y++)
        {
            // Cover the input footprint symmetrically. A nearest-neighbour
            // pick at exactly 2x always favoured the lower right pixel.
            int row=(top+(4*y+1)*spanY/(Height*4))*width*4;
            int next=(top+(4*y+3)*spanY/(Height*4))*width*4;
            for(int x=0;x<Width;x++)
            {
                int p=y*Width+x,u=(left+(4*x+1)*spanX/(Width*4))*4,v=(left+(4*x+3)*spanX/(Width*4))*4;
                int a=row+u,b=row+v,c=next+u,d=next+v;
                const float factor=1f/(4*255);
                rgb[p]=(data[a+2]+data[b+2]+data[c+2]+data[d+2])*factor;
                rgb[p+Area]=(data[a+1]+data[b+1]+data[c+1]+data[d+1])*factor;
                rgb[p+Area*2]=(data[a]+data[b]+data[c]+data[d])*factor;
            }
        }
    }

    private void Nv12(ReadOnlySpan<byte> data,int width,int height,bool hd,bool full,int left,int y0,int spanX,int spanY)
    {
        if(width<=0||height<=0||((width|height)&1)!=0||data.Length<checked(width*height*3/2))
            throw new ArgumentException("Invalid NV12 portrait.");
        var rgb=Input;
        float l=full?1f/255:1f/219,c=full?1f/255:1f/224;
        float red=c*(hd?1.5748f:1.402f),blue=c*(hd?1.8556f:1.772f);
        float gu=c*(hd?-.187324f:-.344136f),gv=c*(hd?-.468124f:-.714136f);
        for(int y=0;y<Height;y++)
        {
            int top=y0+(4*y+1)*spanY/(Height*4),bottom=y0+(4*y+3)*spanY/(Height*4);
            int uv1=(height+top/2)*width,uv2=(height+bottom/2)*width;
            top*=width;bottom*=width;
            for(int x=0;x<Width;x++)
            {
                int p=y*Width+x,u=left+(4*x+1)*spanX/(Width*4),v=left+(4*x+3)*spanX/(Width*4);
                int a=uv1+(u&~1),b=uv1+(v&~1),cc=uv2+(u&~1),d=uv2+(v&~1);
                float lum=((data[top+u]+data[top+v]+data[bottom+u]+data[bottom+v])*.25f-(full?0:16))*l;
                float cb=(data[a]+data[b]+data[cc]+data[d])*.25f-128;
                float cr=(data[a+1]+data[b+1]+data[cc+1]+data[d+1])*.25f-128;
                rgb[p]=Math.Clamp(lum+red*cr,0,1);
                rgb[p+Area]=Math.Clamp(lum+gu*cb+gv*cr,0,1);
                rgb[p+Area*2]=Math.Clamp(lum+blue*cb,0,1);
            }
        }
    }

    private void Predict()
    {
        var result=_session.Evaluate(_binding,string.Empty);
        if(!result.Succeeded)throw new InvalidOperationException($"人像分割失败 ({result.ErrorStatus:X8})。");
    }

    // Sample the original plane again only for a compact distant group.
    // One session, no frame history. Seeking and linear playback agree.
    internal void Evaluate(ReadOnlySpan<byte> data,int width,int height,Span<byte> output,PortraitBackground mode,int amount,
        bool nv12=false,bool hd=false,bool full=false)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(output.Length!=Bytes||mode is not (PortraitBackground.Blur or PortraitBackground.Cutout))
            throw new ArgumentException("Invalid portrait treatment.");
        if(nv12)Nv12(data,width,height,hd,full,0,0,width,height);
        else Bgra(data,width,height,0,0,width,height);
        Predict();
        var mask=MemoryMarshal.Cast<byte,float>(_mask.AsSpan());
        var rgb=Input;
        var crop=PortraitFocus.Locate(mask,Width,Height);
        float focus=crop.Weight;
        if(focus>0)
        {
            // Before the blur pass, its scratch plane has exactly enough
            // space for the three full-view colour planes and the prediction.
            var overview=MemoryMarshal.Cast<Vector4,float>((_scratch??=new Vector4[Area]).AsSpan());
            var prior=overview[(3*Area)..];
            mask.CopyTo(prior);rgb.CopyTo(overview);
            int x=crop.Left*width/Width,y=crop.Top*height/Height;
            int w=Math.Max(1,crop.Width*width/Width),h=Math.Max(1,crop.Height*height/Height);
            if(nv12)Nv12(data,width,height,hd,full,x,y,w,h);
            else Bgra(data,width,height,x,y,w,h);
            Predict();
            crop.Merge(prior,mask,Width,Height);
            prior.CopyTo(mask);overview[..(3*Area)].CopyTo(rgb);
            PortraitFocus.Support(mask,rgb,crop.Weight);
        }
        float exposure=PortraitPalette.Learn(mask,rgb,focus>0?output[Palette..Tones]:default,output[Tones..TextureBytes]);
        if(focus==0)output[Palette..Tones].Clear();
        var confidence=output[Confidence..Palette];
        for(int p=0;p<Area;p++)confidence[p]=(byte)(Math.Clamp(mask[p],0,1)*255+.5f);
        output[TextureBytes]=(byte)(focus*exposure*255+.5f);
        output[TextureBytes+1]=(byte)(exposure*255+.5f);
        var map=output[..Plane];
        PortraitEdges.Write(mask,rgb,Width,Height,map);
        PortraitDetail.Build(rgb,Width,Height,map,output[Plane..Confidence]);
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
        _map??=new byte[Bytes];
        Evaluate(pixels,width,height,_map,mode,amount);
        var hints=MemoryMarshal.Cast<byte,uint>(_map.AsSpan(Plane,Plane));
        float weight=_map[TextureBytes]*(1f/255),light=_map[TextureBytes+1]*(1f/255);
        var tones=_map.AsSpan(Tones,PortraitPalette.ToneBytes);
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
                int model=offset/4;
                if(hints[model]!=PortraitDetail.Neutral||hints[model+1]!=PortraitDetail.Neutral||
                   hints[model+Width]!=PortraitDetail.Neutral||hints[model+Width+1]!=PortraitDetail.Neutral)
                {
                    int j=offset+Plane;
                    coverage=255*PortraitDetail.Refine(Tap(j),Tap(j+1),Tap(j+2),Tap(j+3),
                        coverage*(1f/255),pixels[i],pixels[i+1],pixels[i+2]);
                }
                int cell=model+(u>=.5f?1:0)+(v>=.5f?Width:0);
                bool edge=hints[cell]!=PortraitDetail.Neutral;
                if(light>0 && (edge || weight>0&&coverage>0))
                {
                    byte r=pixels[i+2],g=pixels[i+1],b=pixels[i];
                    float prior=_map[Confidence+cell]*(1f/255);
                    float a=coverage*(1f/255);
                    if(weight>0)
                    {
                        int key=PortraitPalette.Bin(r,g,b);
                        a=float.Lerp(a,PortraitPalette.Resolve(a,prior,_map[Palette+key],edge),weight);
                    }
                    if(edge)a=PortraitPalette.Edge(a,prior,tones,r,g,b,weight,light);
                    coverage=255*a;
                }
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
