using BaiCut.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private LiveCameraWindow? _bubble;
    private PointInt32? _bubbleCenter;

    private void EndBubble()
    {
        var old=_bubble;
        _bubble=null;
        old?.Release();
    }

    private void SetCameraFloat(bool on)
    {
        _settings.PreviewCamera=on;
        _settings.Save();
        if(!on)EndBubble();
        else if(Phase is RecorderPhase.Live or RecorderPhase.Paused)ShowBubble();
        Render(false);
    }

    private void ShowBubble()
    {
        if(_bubble!=null || _closing || !_settings.PreviewCamera || _cameraTake==null || _stoppingCamera!=null)return;
        try
        {
            var view=_bubble=new LiveCameraWindow(this);
            view.Present(_cameraTake.Preview(),_screenCapture);
        }
        catch(Exception){BubbleFailed();}
    }

    private void BubbleFailed()
    {
        EndBubble();
        if(!_closing && _session is {Stopping:false} && _cameraTake?.Failure==null)
            Toast(Ui("摄像头预览已收起，录制仍在继续"));
    }

    // The only source is the ongoing DeviceTake. Closing this window detaches
    // its player, never the capture or the independently encoded camera track.
    private sealed partial class LiveCameraWindow : Window
    {
        private readonly RecorderWindow _owner;
        private readonly nint _handle;
        private readonly Grid _surface=new(){Background=Ink(0x141518)};
        private readonly MediaPlayerElement _video=new(){AreTransportControlsEnabled=false,AutoPlay=false,
            Stretch=Stretch.UniformToFill,IsHitTestVisible=false};
        private readonly TextBlock _status;
        private readonly Border _notice;
        private readonly Button _close;
        private readonly PanelDrag _drag=new();
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _move;
        private MediaPlayer? _player;
        private readonly ImageBrush _treated=new(){Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Center,AlignmentY=AlignmentY.Center};
        private PortraitCamera? _matte;
        internal Task Released {get;private set;}=Task.CompletedTask;
#if BAICUT_DIAGNOSTICS
        internal int MatteCount=>_matte?.Presented??0;
        internal string? MatteStats=>_matte?.Stats;
        internal void ChangeMatte(PortraitBackground mode)
        {
            _matte!.SetMode(mode);
            SetAperture(mode);
        }
#endif
        private void SetAperture(PortraitBackground mode)
        {
            bool removed=mode==PortraitBackground.Cutout;
            _surface.Background=removed?Empty:Ink(0x141518);
            _surface.Children[2].Visibility=removed?Visibility.Collapsed:Visibility.Visible;
        }
        private MediaSource? _source;
        private int _sourceWidth=16,_sourceHeight=9;
        private bool _released,_mouse;
        private uint _pointer;

        public LiveCameraWindow(RecorderWindow owner)
        {
            _owner=owner;
            Title=Ui("BaiCut · 摄像头预览");
            _handle=WinRT.Interop.WindowNative.GetWindowHandle(this);
            var presenter=OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false,false);
            presenter.IsAlwaysOnTop=true;
            presenter.IsResizable=presenter.IsMinimizable=presenter.IsMaximizable=false;
            AppWindow.SetPresenter(presenter);
            AppWindow.IsShownInSwitchers=false;
            SystemBackdrop=new TransparentBackdrop();
            int noCorners=1;
            Native.DwmSetWindowAttribute(_handle,33,ref noCorners,sizeof(int));
            if(owner._inputMirror)
            {
                _video.RenderTransformOrigin=new(.5,.5);
                _video.RenderTransform=new ScaleTransform{ScaleX=-1};
            }
            _surface.Children.Add(_video);
            _status=owner.Label(Ui("正在连接摄像头…"),12,Ink(0xFFFFFF),510);
            _status.HorizontalAlignment=HorizontalAlignment.Center;
            _status.VerticalAlignment=VerticalAlignment.Center;
            _notice=new Border{Child=_status,Background=Ink(0x121318,180),CornerRadius=new(10),
                Padding=new Thickness(10,5,10,5),HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            _surface.Children.Add(_notice);
            _surface.Children.Add(new Border{BorderBrush=Ink(0xFFFFFF,56),BorderThickness=new(1),IsHitTestVisible=false});
            var grip=new DragHandle{Background=Empty};
            _surface.Children.Add(grip);
            _close=owner.Key(owner.Icon("close",Ink(0xFFFFFF),13),26,26,Ui("隐藏摄像头预览"),()=>
            {
                if(!_released)owner.SetCameraFloat(false);
            },Ink(0x0C0F14,160),Ink(0x0C0F14,208),13,false);
            _close.HorizontalAlignment=HorizontalAlignment.Right;
            _close.VerticalAlignment=VerticalAlignment.Top;
            _close.Visibility=Visibility.Collapsed;
            _surface.Children.Add(_close);
            _surface.PointerEntered+=(_,_)=>_close.Visibility=Visibility.Visible;
            _surface.PointerExited+=(_,_)=>_close.Visibility=Visibility.Collapsed;
            // Leave a transparent gutter around the aperture so the HWND
            // boundary never aliases with the anti-aliased video rim.
            _surface.Margin=new(12);
            var panel=new Grid();panel.Children.Add(_surface);
            Content=panel;

            _move=DispatcherQueue.CreateTimer();
            _move.Interval=TimeSpan.FromMilliseconds(12);
            _move.Tick+=(_,_)=>Move();
            grip.PointerPressed+=(_,e)=>
            {
                var point=e.GetCurrentPoint(grip);
                if(!point.Properties.IsLeftButtonPressed || !Native.GetCursorPos(out var at) ||
                    _drag.Active || !grip.CapturePointer(e.Pointer))return;
                _pointer=e.Pointer.PointerId;
                _mouse=e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Mouse;
                _drag.Begin(_pointer,at.X,at.Y,AppWindow.Position.X,AppWindow.Position.Y);
                if(_mouse)_move.Start();
                e.Handled=true;
            };
            grip.PointerMoved+=(_,e)=>{if(e.Pointer.PointerId==_pointer)Move();};
            grip.PointerReleased+=(_,_)=>End();
            grip.PointerCanceled+=(_,_)=>End();
            grip.PointerCaptureLost+=(_,_)=>End();
            void Move()
            {
                if(!_drag.Active || _released || _mouse && !Native.PrimaryButtonDown()){End();return;}
                if(Native.GetCursorPos(out var at) && _drag.Move(_pointer,at.X,at.Y,true,out int x,out int y))
                    Native.SetWindowPos(_handle,0,x,y,0,0,0x15);
            }
            void End()
            {
                _move.Stop();
                if(!_drag.Active)return;
                _drag.End(_pointer);
                grip.ReleasePointerCaptures();
                if(_released)return;
                var pos=AppWindow.Position;
                _owner._bubbleCenter=new(pos.X+AppWindow.Size.Width/2,pos.Y+AppWindow.Size.Height/2);
                LayoutBubble();
            }
            AppWindow.Closing+=(_,e)=>
            {
                if(_released)return;
                e.Cancel=true;
                DispatcherQueue.TryEnqueue(()=>{if(!_released)owner.SetCameraFloat(false);});
            };
        }

        public bool Protected=>!_released && GetWindowDisplayAffinity(_handle,out uint flags) && flags==0x11;

        internal void LayoutBubble()
        {
            if(_released || _drag.Active)return;
            var spec=CameraBubble.Measure(_owner._settings.CameraShape,_sourceWidth,_sourceHeight);
            var scale=Native.GetDpiForWindow(_handle)/96d;
            int Px(double value)=>(int)Math.Round(value*scale);
            int w=Px(spec.Width),h=Px(spec.Height);
            var prior=_owner._bubbleCenter;
            var work=prior.HasValue?Native.WorkAt(prior.Value)??Native.WorkArea(_owner._hwnd):Native.WorkArea(_owner._hwnd);
            int x=prior.HasValue?prior.Value.X-w/2:work.Right-Px(36)-w;
            int y=(prior?.Y??(work.Top+work.Bottom)/2)-h/2;
            x=Clamp(x,work.Left,work.Right-w);y=Clamp(y,work.Top,work.Bottom-h);
            if(Program.Inspect!=null){x=-5600;y=-2900;}
            _surface.CornerRadius=new(spec.Radius);
            ((Border)_surface.Children[2]).CornerRadius=_surface.CornerRadius;
            _close.Margin=new(0,spec.Radius==120?37:10,spec.Radius==120?37:10,0);
            int margin=Px(12);
            AppWindow.MoveAndResize(new RectInt32(x-margin,y-margin,w+2*margin,h+2*margin));
            new PanelShape(w+2*margin,h+2*margin,
                new(margin-1,margin-1,margin+w+1,margin+h+1,Px(spec.Radius)+1),null,0,false).Apply(_handle);
        }

        internal void Present(MediaSource? source,bool screen)
        {
            _source=source??throw new InvalidOperationException(Ui("没有可用的预览流。"));
            LayoutBubble();
            Native.SetWindowDisplayAffinity(_handle,0x11);
            if(screen && !Protected)throw new InvalidOperationException(Ui("无法排除摄像头预览。"));
            var ui=DispatcherQueue;
            var player=_player=new MediaPlayer{AutoPlay=false,IsMuted=true,RealTimePlayback=true};
            player.CommandManager.IsEnabled=false;
            player.MediaOpened+=(_,_)=>ui.TryEnqueue(()=>
            {
                if(_released || player!=_player)return;
                try
                {
                    var session=player.PlaybackSession;
                    _sourceWidth=(int)session.NaturalVideoWidth;
                    _sourceHeight=(int)session.NaturalVideoHeight;
                    LayoutBubble();
                    _notice.Visibility=Visibility.Collapsed;
                }
                catch(Exception){_owner.BubbleFailed();}
            });
            player.MediaFailed+=(_,_)=>ui.TryEnqueue(()=>
            {
                if(!_released && _owner._bubble==this)_owner.BubbleFailed();
            });
            var mode=_owner._settings.CameraBackground;
            if(mode==PortraitBackground.Original)_video.SetMediaPlayer(player);
            else
            {
                if(_owner._inputMirror)_treated.RelativeTransform=new ScaleTransform{CenterX=.5,ScaleX=-1};
                _surface.Children.RemoveAt(0);
                _surface.Children.Insert(0,new Border{Background=_treated,IsHitTestVisible=false});
                SetAperture(mode);
                _matte=new PortraitCamera(player,_treated,mode,()=>{
                    if(!_released&&_owner._bubble==this)_owner.BubbleFailed();
                },empty=>{
                    _status.Text=Ui("未检测到人像");
                    _notice.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
                });
            }
            player.Source=source;
            AppWindow.Show(false);
            LayoutBubble();
            if(_owner._motion)InterfaceMotion.Cue(_surface,180);
            player.Play();
        }

        public void Release()
        {
            if(_released)return;
            _released=true;
            _move.Stop();
            AppWindow.Hide();
            try{_video.SetMediaPlayer(null);}catch(Exception){}
            Released=ReleasePlayer();
            Close();
        }

        private async Task ReleasePlayer()
        {
            if(_matte!=null)await _matte.Stop();
            try{_player?.Pause();if(_player!=null)_player.Source=null;}catch(Exception){}
            try{_player?.Dispose();}catch(Exception){}
            try{_source?.Dispose();}catch(Exception){}
            _player=null;_source=null;_matte=null;
        }
    }
}
