using System.Numerics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace BaiCut.Media.Windows;

// Record all rectangles into one command list. Direct2D EndDraw can block on
// decoder / video processor surfaces between layers and the encoder pass.
// Restore the shared Media Foundation context and never retain codec samples.
internal sealed class OverlayBatch : IDisposable
{
    private readonly ID3D11Device _gpu;
    private readonly ID3D11DeviceContext _commands;
    private readonly ID3D11VertexShader _vertex;
    private readonly ID3D11PixelShader _pixel;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11BlendState _blend;
    private readonly ID3D11Buffer _data;
    private PortraitMatte? _matte;
    private static readonly Lazy<byte[]> Shader=new(()=>ScreenOptics.Load("Overlay"));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rectangle(Vector4 Box,Vector4 Rim,Vector4 Crop,Vector4 Appearance,Vector4 Rotation=default,Vector4 Treatment=default);

    public OverlayBatch(ID3D11Device gpu)
    {
        _gpu=gpu;
        try
        {
            _commands=gpu.CreateDeferredContext();
            _vertex=gpu.CreateVertexShader(ScreenOptics.Vertex.Value);
            _pixel=gpu.CreatePixelShader(Shader.Value);
            _sampler=gpu.CreateSamplerState(SamplerDescription.LinearClamp);
            _blend=gpu.CreateBlendState(BlendDescription.AlphaBlend);
            _data=gpu.CreateBuffer((uint)Marshal.SizeOf<Rectangle>(),BindFlags.ConstantBuffer);
        }
        catch{Dispose();throw;}
    }

    internal static ID3D11ShaderResourceView Upload(ID3D11Device gpu,ID3D11DeviceContext context,byte[] bytes,FrameRect box)
    {
        if(bytes.Length!=checked(box.Width*box.Height*4))throw new InvalidDataException("Invalid image size.");
        using var texture=ExportVideoPlane.Surface(gpu,new(box.Width,box.Height),flags:BindFlags.ShaderResource);
        context.UpdateSubresource<byte>(bytes.AsSpan(),texture,0,(uint)box.Width*4,0);
        return gpu.CreateShaderResourceView(texture);
    }

    internal void Begin(ID3D11Texture2D output,bool clear=false)
    {
        using var target=_gpu.CreateRenderTargetView(output);
        if(clear)_commands.ClearRenderTargetView(target,new Vortice.Mathematics.Color4(0f,0f,0f,0f));
        _commands.OMSetRenderTargets(target);
        _commands.OMSetBlendState(_blend);
        _commands.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _commands.VSSetShader(_vertex);
        _commands.PSSetShader(_pixel);
        _commands.PSSetConstantBuffer(0,_data);
        _commands.PSSetSampler(0,_sampler);
    }

    internal void Paint(ID3D11ShaderResourceView image,FrameRect box,double opacity=1,
        VideoFraming? framing=null,bool opaque=false,PlanarLayer? planar=null,Vector4 rotation=default,float reveal=0)
    {
        if(opacity<=0 || box.Width<=0 || box.Height<=0)return;
        var r=(framing??VideoFraming.Default).Bounds;
        var values=new Rectangle(new(box.X,box.Y,box.Width,box.Height),default,
            new((float)r.Left,(float)r.Top,(float)(1-r.Left-r.Right),(float)(1-r.Top-r.Bottom)),
            new((float)opacity,planar!=null?2:opaque?1:0,planar?.Hd==true?1:0,planar?.FullRange==true?1:0),rotation,new(0,0,0,reveal));
        Draw(image,box,values,planar);
    }

    internal void Portrait(ID3D11ShaderResourceView image,in PortraitFrame frame,double opacity,
        PlanarLayer? planar=null,int left=0,int top=0,
        PortraitBackground mode=PortraitBackground.Original,MatteTexture? matte=null,Vector4 rotation=default)
    {
        opacity*=frame.Alpha;
        if(opacity<=0)return;
        if(mode!=PortraitBackground.Original&&matte==null)throw new InvalidOperationException("缺少人像蒙版。");
        var bounds=frame.Bounds;
        var values=new Rectangle(new((float)(frame.X-left),(float)(frame.Y-top),(float)frame.Width,(float)frame.Height),
            new((float)frame.Radius,(float)frame.Border,(float)frame.Blur,(float)frame.Shadow),
            new((float)frame.U,(float)frame.V,(float)frame.USize,(float)frame.VSize),
            new((float)opacity,planar!=null?2:1,planar?.Hd==true?1:0,planar?.FullRange==true?1:0),
            rotation,new((float)mode,matte?.Focus??0,matte?.Exposure??0,0));
        if(matte!=null)_commands.PSSetShaderResource(2,matte.View);
        Draw(image,bounds with {X=bounds.X-left,Y=bounds.Y-top},values,planar);
    }

    internal MatteTexture? Matte(ID3D11DeviceContext context,ID3D11ShaderResourceView image,
        PlanarLayer? planar,LayerClip clip,long? pts=null)=>clip.Portrait is {Background:not PortraitBackground.Original}
        ?(_matte??=new PortraitMatte(_gpu)).Sample(context,_commands,image,planar,clip,pts):null;

    internal void Video(ID3D11DeviceContext context,ID3D11ShaderResourceView image,PreviewScene.Item item,
        CaptureSize size,double zoom,PlanarLayer? planar=null,long? pts=null,long? tick=null)
    {
        var clip=item.Clip;
        var r=clip.Rotation?.SampleMatrix(item.Video!.Width,item.Video.Height)??default;
        if(clip.Portrait is {} style && item.Video is {} source)
            Portrait(image,style.Layout(clip,size.Width,size.Height,source.Width,source.Height,zoom,tick),clip.Opacity*.01,planar,
                mode:style.Background,matte:Matte(context,image,planar,clip,pts),rotation:r);
        else Paint(image,item.Rect,clip.Opacity*.01,clip.Framing,opaque:true,planar:planar,rotation:r);
    }

    private void Draw(ID3D11ShaderResourceView image,FrameRect box,in Rectangle values,PlanarLayer? planar)
    {
        _commands.RSSetViewport(box.X,box.Y,box.Width,box.Height);
        _commands.UpdateSubresource(in values,_data);
        _commands.PSSetShaderResource(0,image);
        if(planar!=null) _commands.PSSetShaderResource(1,planar.Chroma);
        _commands.Draw(3,0);
    }

    internal void Submit(ID3D11DeviceContext context)
    {
        using var list=_commands.FinishCommandList(false);
        context.ExecuteCommandList(list,true);
    }

    public void Dispose()
    {
        _matte?.Dispose();
        _data?.Dispose();
        _blend?.Dispose();
        _sampler?.Dispose();
        _pixel?.Dispose();
        _vertex?.Dispose();
        _commands?.Dispose();
    }
}
