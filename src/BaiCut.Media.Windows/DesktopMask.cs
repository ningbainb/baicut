using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace BaiCut.Media.Windows;

// The layout worker owns the backdrop. The WGC callback sees only immutable
// rectangles and one texture, and never waits on Explorer, COM or the disk.
internal sealed class DesktopMask : IDisposable
{
    internal sealed record Plan(DesktopParts Parts,ID3D11Texture2D Background,FrameRect[] Areas)
    {
        internal void Paint(ID3D11DeviceContext context,ID3D11Texture2D target,uint slice)
        {
            foreach(var r in Areas)
                context.CopySubresourceRegion(target,slice,(uint)r.X,(uint)r.Y,0,Background,0,
                    new Box(r.X,r.Y,0,r.X+r.Width,r.Y+r.Height,1));
        }
    }

    private readonly IDesktopSurfaces _source;
    private readonly CaptureSize _screen,_output;
    private readonly FrameRect? _crop;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly Action<string> _warn;
    private readonly Action _stop;
    private readonly bool _rgb;
    private readonly AutoResetEvent _wake=new(false);
    private readonly Lock _control=new();
    private volatile bool _done;
    private volatile DesktopParts _parts;
    private volatile Plan? _current;
    private ID3D11Texture2D? _texture;
    private Task? _worker;
    private long _next;
    private readonly TaskCompletionSource _ready=new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal DesktopMask(IDesktopSurfaces source,CaptureSize screen,CaptureSize output,FrameRect? crop,
        ID3D11Device device,ID3D11DeviceContext context,Action<string> warn,Action stop,bool rgb=false)
    {
        _rgb=rgb;_source=source;_screen=screen;_output=output;_crop=crop;
        _device=device;_context=context;_warn=warn;_stop=stop;
    }

    internal void Prepare(DesktopParts requested)
    {
        if(requested==DesktopParts.None)return;
        Change(requested);
        _ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    }

    internal void Change(DesktopParts requested)
    {
        lock(_control)
        {
            if(_done || requested==_parts)return;
            _parts=requested;
            _current=null;
            _worker??=Task.Factory.StartNew(Produce,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            _wake.Set();
        }
    }

    internal bool TryRead(out Plan? active)
    {
        var flags=_parts;
        active=null;
        if(flags==DesktopParts.None)return true;
        long now=Environment.TickCount64;
        if(now>=_next){_next=now+32;_wake.Set();}
        active=_current;
        return active?.Parts==flags;
    }

    private void Produce()
    {
        try
        {
            var previous=new List<DesktopLayer>(24);
            var next=new List<DesktopLayer>(24);
            FrameRect? initial=null;
            while(true)
            {
                _wake.WaitOne();
                if(_done)return;
                var flags=_parts;
                if(flags==DesktopParts.None)continue;
                var screen=_source.Bounds;
                initial??=screen;
                if(initial!=screen || screen.Width!=_screen.Width || screen.Height!=_screen.Height)
                    throw new InvalidOperationException("录制的显示器布局已改变，请重新选择。");
                var region=_crop is { } box?new FrameRect(screen.X+box.X,screen.Y+box.Y,box.Width,box.Height):screen;
                if(_texture==null)
                {
                    byte[] bytes;
                    try {bytes=_source.Backdrop(region,_output).WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();}
                    catch(Exception e) when(e is not OutOfMemoryException)
                    {
                        bytes=DesktopWallpaper.Pack(region,_output,0x30261F);
                    }
                    if(_done)return;
                    _texture=_device.CreateTexture2D(new Texture2DDescription
                    {
                        Width=(uint)_output.Width,Height=(uint)_output.Height,Format=Format.NV12,ArraySize=1,MipLevels=1,
                        SampleDescription=new SampleDescription(1,0),Usage=ResourceUsage.Default,BindFlags=BindFlags.None
                    });
                    _context.UpdateSubresource<byte>(bytes.AsSpan(),_texture,0,(uint)_output.Width,0);
                    if(_rgb)
                    {
                        using var yuv=_texture;
                        var desc=yuv.Description;
                        desc.Format=Format.B8G8R8A8_UNorm;desc.BindFlags=BindFlags.RenderTarget;
                        _texture=_device.CreateTexture2D(desc);
                        using var converter=new Nv12Converter(_device,_context,desc.Width,desc.Height,30,
                            decode:ColorSpaceType.YcbcrStudioG22LeftP709);
                        converter.Convert(yuv,_texture);
                    }
                }
                next.Clear();
                _source.Read(next);
                if(_current?.Parts==flags && previous.SequenceEqual(next))continue;
                var areas=DesktopMaskPlan.Build(region,_output,next,flags);
                (previous,next)=(next,previous);
                lock(_control)
                {
                    if(_done)return;
                    if(_parts==flags)_current=new(flags,_texture,areas);
                }
                _ready.TrySetResult();
            }
        }
        catch(Exception e)
        {
            _ready.TrySetException(e);
            if(!_done){_warn("桌面遮罩不可用，已停止录制并保留现有画面。");_stop();}
        }
    }

    public void Dispose()
    {
        lock(_control){if(_done)return;_done=true;_wake.Set();}
        _worker?.GetAwaiter().GetResult();
        _texture?.Dispose();
        _wake.Dispose();
    }
}
