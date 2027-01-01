using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

// Own the frame-server branch only. The recording source and encoder never
// wait for inference, UI presentation, or a preview frame to be returned.
internal sealed class PortraitCamera
{
    private readonly MediaPlayer _player;
    private readonly ImageBrush _picture;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _ui;
    private readonly Action _failed;
    private readonly Action<bool> _notice;
    private readonly PortraitPresence _presence=new();
    private bool _empty;
    private readonly AutoResetEvent _ready=new(false);
    private readonly Task _worker;
    private volatile bool _closed;
    private volatile PortraitBackground _mode;
    private WriteableBitmap? _bitmap;
    private int _posting;
    private readonly CameraCadence _cadence=new();

    internal PortraitCamera(MediaPlayer player,ImageBrush picture,PortraitBackground mode,Action failed,Action<bool> notice)
    {
        _mode=mode;
        _player=player;_picture=picture;_ui=picture.DispatcherQueue;_failed=failed;_notice=notice;
        player.IsVideoFrameServerEnabled=true;
        player.VideoFrameAvailable+=Available;
        _worker=Task.Factory.StartNew(Pump,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }

    internal void SetMode(PortraitBackground mode)
    {
        if(_mode==mode)return;
#if BAICUT_DIAGNOSTICS
        _start=_frames;_presented=0;_coverage=0;_measured=0;_received=_skipped=0;
#endif
        _mode=mode;
    }

    private void Available(MediaPlayer _,object args)
    {
        if(_closed)return;
        // Auto-reset coalesces camera ticks during a busy UI or a slow model.
        // Cap preview work on high-speed devices independently of recording.
        long t=Stopwatch.GetTimestamp();
#if BAICUT_DIAGNOSTICS
        Interlocked.Increment(ref _received);
#endif
        if(!_cadence.Take(t,Stopwatch.Frequency))
        {
#if BAICUT_DIAGNOSTICS
            Interlocked.Increment(ref _skipped);
#endif
            return;
        }
        try{_ready.Set();}catch(ObjectDisposedException){}
    }

#if BAICUT_DIAGNOSTICS
    private int _frames,_measured,_start,_received,_skipped;
    private double _coverage;
    private readonly double[] _latency=new double[512],_interval=new double[512];
    private long _presented;
    internal int Presented=>_frames;
    internal string Stats
    {
        get
        {
            static double P95(IEnumerable<double> values)
            {
                var a=values.Order().ToArray();
                return a.Length==0?0:a[(int)((a.Length-1)*.95)];
            }
            var session=_player.PlaybackSession;
            string coverage=_measured>0?$" foreground={_coverage/_measured:P1}":"";
            return $"frames={_frames-_start} input={_received} pacedOut={_skipped}{coverage} source={session.NaturalVideoWidth}x{session.NaturalVideoHeight} size={_bitmap?.PixelWidth}x{_bitmap?.PixelHeight} processing95={P95(_latency.Take(_frames).Skip(_start)):F2}ms present95={P95(_interval.Take(_frames).Skip(_start+1)):F2}ms workMiB={Environment.WorkingSet>>20}";
        }
    }
#endif

    private void Pump()
    {
        try
        {
            using var model=new PortraitProcessor();
            int w=0,h=0;
            while(!_closed)
            {
                _ready.WaitOne();
                if(_closed)return;
                var session=_player.PlaybackSession;
                int x=(int)session.NaturalVideoWidth,y=(int)session.NaturalVideoHeight;
                if(x<2||y<2)continue;
                double scale=Math.Min(1,640d/Math.Max(x,y));
                w=Math.Max(2,(int)(x*scale)&~1);h=Math.Max(2,(int)(y*scale)&~1);
                break;
            }
            if(_closed)return;
            using var surface=VideoFrame.CreateAsDirect3D11SurfaceBacked(DirectXPixelFormat.B8G8R8A8UIntNormalized,w,h);
            using var small=new VideoFrame(BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore);
            byte[] input=new byte[w*h*4],result=new byte[input.Length];
            var buffer=input.AsBuffer();
            bool first=true;
            while(!_closed)
            {
                if(!first)_ready.WaitOne();
                first=false;
                if(_closed)return;
                // A notification may arrive while the UI still reads the
                // sole output buffer. Remember one pending frame, never a list.
                if(Interlocked.CompareExchange(ref _posting,2,1)!=0)continue;
                var mode=_mode;
#if BAICUT_DIAGNOSTICS
                long started=Stopwatch.GetTimestamp();
#endif
                _player.CopyFrameToVideoSurface(surface.Direct3DSurface);
                surface.CopyToAsync(small).AsTask().GetAwaiter().GetResult();
                if(_closed)return;
                small.SoftwareBitmap.CopyToBuffer(buffer);
                model.Process(input,w,h,result,mode,55);
                bool empty=_presence.Update(result,Environment.TickCount64);
                if(_closed)return;
                Volatile.Write(ref _posting,1);
                if(!_ui.TryEnqueue(()=>
                {
                    try
                    {
                        if(_closed||mode!=_mode)return;
                        if(_bitmap==null)_picture.ImageSource=_bitmap=new WriteableBitmap(w,h);
                        using(var stream=_bitmap.PixelBuffer.AsStream())stream.Write(result);
                        _bitmap.Invalidate();
                        if(empty!=_empty){_empty=empty;_notice(empty);}
#if BAICUT_DIAGNOSTICS
                        if(mode==PortraitBackground.Cutout)
                        {
                            int hits=0;
                            for(int j=3;j<result.Length;j+=64)if(result[j]>127)hits++;
                            _coverage+=hits*64d/result.Length;_measured++;
                        }
                        long now=Stopwatch.GetTimestamp();
                        if(_frames<_latency.Length)
                        {
                            _latency[_frames]=Stopwatch.GetElapsedTime(started,now).TotalMilliseconds;
                            if(_presented!=0)_interval[_frames]=Stopwatch.GetElapsedTime(_presented,now).TotalMilliseconds;
                        }
                        _presented=now;_frames++;
#endif
                    }
                    catch(Exception){if(!_closed)_failed();}
                    finally
                    {
                        if(Interlocked.Exchange(ref _posting,0)==2&&!_closed)_ready.Set();
                    }
                }))return;
            }
        }
        catch(Exception error)
        {
            if(!_closed)_ui.TryEnqueue(()=>{
                if(_closed)return;
                if(Program.Inspect!=null)Program.Trace("Camera background "+error);
                _failed();
            });
        }
    }

    internal async Task Stop()
    {
        if(!_closed)
        {
            _closed=true;
            try{_player.VideoFrameAvailable-=Available;}catch(Exception){}
            _ready.Set();
            await _worker;
            _ready.Dispose();
            _picture.ImageSource=null;
            _bitmap=null;
        }
        else await _worker;
    }
}
