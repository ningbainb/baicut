using System.Numerics;
using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace BaiCut.Media.Windows;

// All pixels stay on the Media Foundation device. A deferred context records
// this pass in isolation so a shared immediate context keeps its prior state.
internal sealed class ScreenOptics : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _immediate, _deferred;
    private ID3D11Texture2D? _intermediate;
    private ID3D11ShaderResourceView? _image;
    private IDXGISurface? _surface;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11Buffer _constants;
    private readonly uint _width, _height;
    // Only materialize the Direct2D pass for pointer/crop/color work.
    // A rotation or a lens alone can sample the source texture directly.
    private ID3D11Texture2D Intermediate=>_intermediate??=_device.CreateTexture2D(new Texture2DDescription
    {
        Width = _width, Height = _height, Format = Format.B8G8R8A8_UNorm,
        MipLevels = 1, ArraySize = 1, SampleDescription = new SampleDescription(1,0),
        BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget
    });
    public IDXGISurface Surface=>_surface??=Intermediate.QueryInterface<IDXGISurface>();

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Uniforms(Vector4 Frame, Vector4 Style, Vector4 Center, CameraProjection Camera,Vector4 Rotation);

    internal static byte[] Load(string stage)
    {
        using var stream = typeof(ScreenOptics).Assembly.GetManifestResourceStream("BaiCut.Optics." + stage)
            ?? throw new InvalidOperationException("安装文件缺少镜头质感着色器。");
        var code = new byte[checked((int)stream.Length)];
        stream.ReadExactly(code);
        return code;
    }
    internal static readonly Lazy<byte[]> Vertex = new(() => Load("Vertex"));
    private static readonly Lazy<byte[]> Pixel = new(() => Load("Pixel"));

    internal ScreenOptics(ID3D11Texture2D output)
    {
        // Vortice disposes the texture's cached Device wrapper when that frame
        // is returned. Hold a separate COM reference for the lifetime of the pass.
        _device = output.Device.QueryInterface<ID3D11Device>();
        try
        {
            var desc = output.Description;
            _width = desc.Width;
            _height = desc.Height;
            _immediate = _device.ImmediateContext;
            _deferred = _device.CreateDeferredContext();
            _vs = _device.CreateVertexShader(Vertex.Value);
            _ps = _device.CreatePixelShader(Pixel.Value);
            _sampler = _device.CreateSamplerState(SamplerDescription.LinearClamp);
            _constants = _device.CreateBuffer((uint)Marshal.SizeOf<Uniforms>(), BindFlags.ConstantBuffer);
        }
        catch { Dispose(); throw; }
    }

    internal void Apply(ID3D11Texture2D output, LensFinish lens, long ticks, float zoom, Vector2 focus, Vector2 origin, CameraProjection projection = default,Vector4 rotation=default,ID3D11Texture2D? source=null)
    {
        using var target = _device.CreateRenderTargetView(output);
        var data = new Uniforms(new(_width, _height, (float)(ticks / 90000d), zoom),
            new(lens.Strength==0 ? 0 : (int)lens.Style, lens.Strength * .01f, lens.Scanlines * .01f, projection.Enabled),
            new(focus.X * _width, focus.Y * _height, origin.X * _width, origin.Y * _height), projection,rotation);
        _deferred.UpdateSubresource(in data, _constants);
        _deferred.OMSetRenderTargets(target);
        _deferred.RSSetViewport(0, 0, _width, _height);
        _deferred.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _deferred.VSSetShader(_vs);
        _deferred.PSSetShader(_ps);
        // Do not hold onto a texture borrowed from Media Foundation.
        using var direct=source!=null?_device.CreateShaderResourceView(source):null;
        _deferred.PSSetShaderResource(0,direct??(_image??=_device.CreateShaderResourceView(Intermediate)));
        _deferred.PSSetConstantBuffer(0, _constants);
        _deferred.PSSetSampler(0, _sampler);
        _deferred.Draw(3, 0);
        using var list = _deferred.FinishCommandList(false);
        _immediate.ExecuteCommandList(list, true);
    }

    // Build a 6-tile still gallery plus three short hover loops. Decode the
    // source once and read one small packed surface back to XAML per request.
    internal static byte[] Gallery(byte[] bgra, uint w, uint h, long ticks, CancellationToken token)
    {
        if (w is < 1 or > 256 || h is < 1 or > 256 || bgra.Length != w*h*4) throw new ArgumentException("无效预览尺寸。");
        token.ThrowIfCancellationRequested();
        using var device = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0]);
        using var context = device.ImmediateContext;
        var desc = new Texture2DDescription
        {
            Width = w, Height = h, Format = Format.B8G8R8A8_UNorm,
            MipLevels = 1, ArraySize = 1, SampleDescription = new SampleDescription(1, 0),
            BindFlags = BindFlags.RenderTarget
        };
        using var tile = device.CreateTexture2D(desc);
        using var shader = new ScreenOptics(tile);
        context.UpdateSubresource<byte>(bgra.AsSpan(), shader.Intermediate, 0, w*4, 0);
        desc.Height = h*15;
        desc.BindFlags = BindFlags.None;
        desc.Usage = ResourceUsage.Staging;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var staging = device.CreateTexture2D(desc);
        for (uint i=0; i<15; i++)
        {
            token.ThrowIfCancellationRequested();
            var material = i < 6 ? (LensMaterial)(i+1) :
                ((i-6)%3) switch { 0 => LensMaterial.Crt, 1 => LensMaterial.Vhs, _ => LensMaterial.Film };
            long time = ticks + (i < 6 ? 0 : ((i-6)/3+1)*13500L);
            shader.Apply(tile, new LensFinish(material, 82, 60), time, 1, new Vector2(.5f), Vector2.Zero);
            context.CopySubresourceRegion(staging, 0, 0, i*h, 0, tile, 0, null);
        }
        var data = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            int stride = (int)w*4, rows = (int)desc.Height;
            var result = new byte[stride*rows];
            for (int row=0; row<rows; row++)
                Marshal.Copy(data.DataPointer + row*(int)data.RowPitch, result, stride*row, stride);
            return result;
        }
        finally { context.Unmap(staging,0); }
    }

    public void Dispose()
    {
        _surface?.Dispose();
        _image?.Dispose(); _intermediate?.Dispose();
        _constants?.Dispose(); _sampler?.Dispose();
        _ps?.Dispose(); _vs?.Dispose();
        _deferred?.Dispose(); _immediate?.Dispose();
        _device.Dispose();
    }
}
