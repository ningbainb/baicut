using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinRT;

namespace BaiCut.Media.Windows;

internal static class CaptureInterop
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureItemInterop
    {
        nint CreateForWindow(nint window, in Guid iid);
        nint CreateForMonitor(nint monitor, in Guid iid);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDxgiAccess
    {
        nint GetInterface(in Guid iid);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint device);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    internal static GraphicsCaptureItem ForOwnWindow(nint window)
    {
        if (GetWindowThreadProcessId(window, out var pid) == 0 || pid != Environment.ProcessId)
            throw new ArgumentException("The test source must be a window owned by this process.", nameof(window));

        return ForWindow(window);
    }

    internal static GraphicsCaptureItem ForMonitor(nint monitor)
    {
        Guid iid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        nint ptr = GraphicsCaptureItem.As<ICaptureItemInterop>().CreateForMonitor(monitor, iid);
        try { return GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    internal static GraphicsCaptureItem ForWindow(nint window)
    {
        Guid iid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        nint ptr = GraphicsCaptureItem.As<ICaptureItemInterop>().CreateForWindow(window, iid);
        try { return GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    internal static IDirect3DDevice AsDevice(IDXGIDevice native)
    {
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(native.NativePointer, out var ptr));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    internal static ID3D11Texture2D GetTexture(IDirect3DSurface surface) =>
        new(surface.As<IDxgiAccess>().GetInterface(typeof(ID3D11Texture2D).GUID));
}
