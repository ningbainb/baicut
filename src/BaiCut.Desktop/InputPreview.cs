using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI;

namespace BaiCut.Desktop;

// Each slot owns at most one device. A new selection cancels the preceding
// borrower and awaits its release, even if that borrower was still opening.
internal sealed class InputPreview
{
    private CancellationTokenSource? _stop;
    private Task _released=Task.CompletedTask;
    private Preview? _current;
    private Panel? _attached;
#if BAICUT_DIAGNOSTICS
    private readonly Counter _metrics=new();
    private sealed class Counter { public int Count; }
    internal int Callbacks=>Volatile.Read(ref _metrics.Count);
    internal bool IsAttached=>_current?.View.XamlRoot!=null;
#endif

    // WinUI can report a null Parent after a card has been removed from the
    // visual tree while the old Canvas still owns its Children collection.
    public void Detach()
    {
        if(_attached!=null && _current is { } preview)_attached.Children.Remove(preview.View);
        _attached=null;
    }

    public Task Stop()
    {
        Detach();
        _current=null;
        var stop=_stop;
        _stop=null;
        stop?.Cancel();
        return _released;
    }

    internal delegate Task SpeechMeter(string id,Action<float> level,CancellationToken token);
    public Grid Show(bool camera,string? id,double width,bool mirror=false,SpeechMeter? follow=null,Panel? container=null,
        PortraitBackground background=PortraitBackground.Original,bool preferRate=false)
    {
        Detach();
        if(_current==null || _current.PreferRate!=preferRate || _current.Camera!=camera || _current.Device!=id || _current.Follow!=follow ||
            (_current.Background==PortraitBackground.Original)!=(background==PortraitBackground.Original))
        {
            var before=Stop();
            _current=new Preview(camera,id,width,follow,background){PreferRate=preferRate};
            _stop=new();
            _released=Open(before,_current,_stop);
        }
        var view=_current.View;
        _attached=container;
        _current.SetMode(background);
        _current.Mirror(mirror);
        return view;
    }

    private async Task Open(Task before,Preview view,CancellationTokenSource source)
    {
        try
        {
            await before;
            // Let the initial panel measure and coalesce rapid device changes.
            await Task.Delay(65,source.Token);
#if BAICUT_DIAGNOSTICS
            if (Program.LiveStudioPreview)
            {
                source.CancelAfter(TimeSpan.FromMilliseconds(2930));
                view.Metrics=_metrics;
            }
            else
#endif
            if(Program.Inspect!=null)
            {
                view.Demonstrate();
                return;
            }
            if(view.Camera)await DevicePreview.Camera(view.Device,view.Play,source.Token,view.PreferRate);
            else await view.Listen(source.Token);
            if(!source.IsCancellationRequested)view.Unavailable(false);
        }
        catch(Exception error)
        {
            if(!source.IsCancellationRequested)view.Unavailable(error is UnauthorizedAccessException);
        }
        finally
        {
            if(ReferenceEquals(source,_stop))_stop=null;
            source.Dispose();
        }
    }

#if BAICUT_DIAGNOSTICS
    internal async Task CheckStream(string folder)
    {
        if(Program.Inspect!=folder || _current is not {Camera:true} preview)throw new InvalidOperationException();
        using var end=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var file=await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.Combine(folder,"BaiCut.mp4"));
        using var source=MediaSource.CreateFromStorageFile(file);
        var play=preview.Play(source,end.Token);
        try
        {
            for(int i=0;i<60 && !play.IsCompleted && preview.VideoWidth==0;i++)await Task.Delay(80);
            if(play.IsCompleted || preview.VideoWidth==0)throw new InvalidOperationException("No video stream reached the preview surface.");
            Program.Trace($"Preview stream {preview.VideoWidth} px. No device opened.");
        }
        finally
        {
            end.Cancel();
            try{await play;}catch(OperationCanceledException){}
        }
    }
#endif

    private sealed class Preview
    {
        public readonly bool Camera;
        public bool PreferRate {get;init;}
        public readonly string? Device;
        public readonly SpeechMeter? Follow;
        public readonly Grid View;
        private readonly TextBlock _message;
        private readonly MediaPlayerElement? _image;
        private readonly ImageBrush? _portrait;
        private PortraitCamera? _matte;
        public PortraitBackground Background {get;private set;}
        public void SetMode(PortraitBackground mode)
        {
            Background=mode;
            _matte?.SetMode(mode);
        }
#if BAICUT_DIAGNOSTICS
        public uint VideoWidth {get;private set;}
        internal Counter? Metrics;
#endif
        private readonly Border[] _bars;
        private readonly InputWave _wave=new();
        private readonly Brush _ink=Paint(40,92,193);
        private readonly Brush _quiet=Paint(130,140,154);
        private static SolidColorBrush Paint(byte r,byte g,byte b)=>new(Color.FromArgb(255,r,g,b));

        public Preview(bool camera,string? id,double width,SpeechMeter? follow,PortraitBackground background)
        {
            Camera=camera;Device=id;Follow=follow;
            View=new Grid{Width=width,Height=camera?Math.Round(width*9/16):40,CornerRadius=new(9),
                IsHitTestVisible=false};
            AutomationProperties.SetName(View,camera?Ui("摄像头实时预览"):Ui("输入电平"));
            _bars=new Border[camera?0:InputWave.Count];
            if(camera)
            {
                View.Background=Paint(22,24,29);
                _image=new MediaPlayerElement{AreTransportControlsEnabled=false,AutoPlay=false,Stretch=Stretch.Uniform,
                    RenderTransformOrigin=new(.5,.5)};
                if(background==PortraitBackground.Original)View.Children.Add(_image);
                else
                {
                    _portrait=new ImageBrush{Stretch=Stretch.Uniform};
                    View.Children.Add(new Border{Background=_portrait});
                }
            }
            else
            {
                var columns=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2.5,VerticalAlignment=VerticalAlignment.Center};
                double stride=(width-2.5*(_bars.Length-1))/_bars.Length;
                for(int i=0;i<_bars.Length;i++)
                {
                    var bar=new Border{Width=stride,CornerRadius=new(stride/2),Background=_quiet,
                        Opacity=.35+.65*i/(_bars.Length-1),VerticalAlignment=VerticalAlignment.Center,Height=40,
                        CenterPoint=new((float)stride/2,20,0),Scale=new(1,.0625f,1),UseLayoutRounding=false};
                    columns.Children.Add(bar);_bars[i]=bar;
                }
                columns.UseLayoutRounding=false;
                View.Children.Add(columns);
            }
            _message=new TextBlock{Text=camera?Ui("正在连接摄像头…"):"",FontSize=12,IsTextScaleFactorEnabled=false,
                TextAlignment=TextAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new(6,0,6,0),
                Foreground=camera?Paint(241,243,247):_quiet};
            View.Children.Add(_message);
        }

        public void Mirror(bool on)
        {
            if(_portrait!=null)_portrait.RelativeTransform=on?new ScaleTransform{ScaleX=-1,CenterX=.5}:null;
            else if(_image!=null)_image.RenderTransform=on?new ScaleTransform{ScaleX=-1}:null;
        }

        public void Unavailable(bool denied)
        {
            View.Children[0].Visibility=Visibility.Collapsed;
            _message.Text=denied?Ui("请在 Windows 隐私设置里允许访问")+(Camera?Ui("摄像头"):Ui("麦克风")):
                Camera?Ui("预览不可用，请检查摄像头是否被占用"):Ui("暂无输入，请检查设备、权限或重新选择");
            AutomationProperties.SetName(View,_message.Text);
        }

        public async Task Play(MediaSource source,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var player=new MediaPlayer{IsMuted=true,AutoPlay=false,RealTimePlayback=true};
            player.CommandManager.IsEnabled=false;
#if BAICUT_DIAGNOSTICS
            if(Metrics is { } metrics)
            {
                player.IsVideoFrameServerEnabled=true;
                player.VideoFrameAvailable+=(_,_)=>Interlocked.Increment(ref metrics.Count);
            }
#endif
            player.MediaFailed+=(_,_)=>failed.TrySetResult();
            player.MediaOpened+=(_,_)=>ready.TrySetResult();
            try
            {
                if(_portrait!=null)_matte=new PortraitCamera(player,_portrait,Background,()=>failed.TrySetResult(),
                    empty=>_message.Text=empty?Ui("未检测到人像"):"");
                else _image!.SetMediaPlayer(player);
                player.Source=source;
                player.Play();
                var first=await Task.WhenAny(ready.Task,failed.Task).WaitAsync(TimeSpan.FromSeconds(7),token);
                if(first==failed.Task)return;
                token.ThrowIfCancellationRequested();
                _message.Text="";
                var session=player.PlaybackSession;
#if BAICUT_DIAGNOSTICS
                VideoWidth=session.NaturalVideoWidth;
#endif
                AutomationProperties.SetName(View,UiF($"摄像头预览已开启 {session.NaturalVideoWidth} × {session.NaturalVideoHeight}"));
                await failed.Task.WaitAsync(token);
            }
            finally
            {
                if(_matte!=null){await _matte.Stop();_matte=null;}
                try{player.Pause();player.Source=null;}
                finally{_image!.SetMediaPlayer(null);}
            }
        }

        private float _level;
        private long _sampleAt;
        public async Task Listen(CancellationToken token)
        {
            var clock=View.DispatcherQueue.CreateTimer();
            clock.Interval=TimeSpan.FromMilliseconds(InputWave.IntervalMs);
            bool active=false;
            clock.Tick+=(_,_) =>
            {
                long last=Interlocked.Read(ref _sampleAt);
                if(last!=0 && !active){active=true;AutomationProperties.SetName(View,Ui("输入电平 · 正在接收麦克风采样"));}
                _wave.Push(last==0 || Environment.TickCount64-last>160?0:Volatile.Read(ref _level));
                DrawWave();
            };
            clock.Start();
            try
            {
                void Publish(float value)
                {
#if BAICUT_DIAGNOSTICS
                    if(Metrics is { } metrics && float.IsFinite(value))Interlocked.Increment(ref metrics.Count);
#endif
                    Volatile.Write(ref _level,value);
                    Interlocked.Exchange(ref _sampleAt,Environment.TickCount64);
                }
                if(Follow!=null && Device!=null)await Follow(Device,Publish,token);
                if(!token.IsCancellationRequested)await DevicePreview.Microphone(Device,Publish,token);
            }
            finally {clock.Stop();}
        }

        private void DrawWave()
        {
            for(int i=0;i<_bars.Length;i++)
            {
                var bar=_bars[i];float value=_wave[i];
                var brush=value>.03?_ink:_quiet;
                double height=Math.Round(InputWave.Height(value)*2)/2;
                InterfaceMotion.Meter(bar,(float)height/40);
                if(bar.Background!=brush)bar.Background=brush;
            }
        }

        public void Demonstrate()
        {
            if(!Camera)
            {
                for(int i=0;i<_bars.Length;i++)
                    _wave.Push((float)(.69*Math.Pow(Math.Sin(i*.22),2)*Math.Abs(Math.Sin(i*1.87))));
                DrawWave();
                return;
            }
            _message.Text=Ui("模拟输入 · 16 ∶ 9");
            View.Background=Paint(38,48,65);
            var chart=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Top,Margin=new(0,View.Height*.2,0,0),CornerRadius=new(4)};
            foreach(var brush in new[]{Paint(236,236,232),Paint(237,213,143),Paint(102,196,209),Paint(148,191,151),Paint(172,161,218),Paint(219,141,144)})
                chart.Children.Add(new Border{Width=20,Height=22,Background=brush});
            View.Children.Add(chart);
        }
    }
}
