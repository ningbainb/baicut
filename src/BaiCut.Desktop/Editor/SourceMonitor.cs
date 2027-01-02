using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using WinKey=Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private Grid _programme=null!;
    private SourceMonitor? _sourceMonitor;
    private BoardPart? _dragSource;
    private bool _inserting;
    private bool Masked(string path)=>Ready&&Edit.Clips.Any(c=>c.HasMask&&BoardStore.Same(_assets[c.SourceId].Path,path));

    private void PreviewSource(BoardMedia media)
    {
        if(_closed||_loading||_dialog||Working||_take!=null||_inserting||_reviewing)return;
        if(Masked(media.Path)){Notify(Ui("此素材含遮挡，请在成片中预览。"));return;}
        if(_sourceMonitor?.Media.Key==media.Key)return;
        InteractionAudio.StopAudition();
        if(_sourceMonitor==null)
        {
            HideHover();PausePlayback();ParkPreview(true);
            // On UHD projects don't retain two full-resolution decoders.
            if(!_opening&&_player!=null&&_assets.Values.Any(s=>(long)s.Width*s.Height>2560*1440))ReleasePlayer();
        }
        else _sourceMonitor.Dispose();
        _sourceMonitor=new(this,media);
        _sourceMonitor.Open();
        PaintMediaSelection();
    }

    private void ReturnToEdit(bool restore=true)
    {
        if(_sourceMonitor is not {} monitor)return;
        _sourceMonitor=null;
        monitor.Dispose();
        if(_closed)return;
        PaintMediaSelection();
        ParkPreview(false);
        if(restore&&Ready&&_player==null&&!_opening)_=RebuildPreview();
    }

    private void DismissSource(object sender,PointerRoutedEventArgs args)
    {
        if(_sourceMonitor==null)return;
        bool Inside(FrameworkElement panel)
        {
            if(panel.Visibility!=Visibility.Visible)return false;
            var p=args.GetCurrentPoint(panel).Position;
            return p.X>=0&&p.X<panel.ActualWidth&&p.Y>=0&&p.Y<panel.ActualHeight;
        }
        if(!Inside(_programme)&&!Inside(_bin))ReturnToEdit();
    }

    private sealed partial class SourceMonitor : IDisposable
    {
        private readonly EditorWindow e;
        public readonly BoardMedia Media;
        private readonly Grid _surface=Matrix(rows:[36,-1,26,32,38]);
        private readonly MediaPlayerElement _screen=new(){AreTransportControlsEnabled=false,AutoPlay=false,Stretch=Stretch.Uniform};
        private readonly TextBlock _clock=Copy("",11.5,BodyInk,600);
        private readonly TextBlock _span=Copy("",11.5,Sub);
        private readonly Slider _scrub=new(){Minimum=0,Maximum=1,StepFrequency=.000001,IsThumbToolTipEnabled=false};
        private readonly Border _range=Tile(AccentBlue,2);
        private readonly Button _start,_stop,_play,_insert,_append;
        private readonly DispatcherQueueTimer _tick,_seek;
        private MediaPlayer? _player;
        private MediaSource? _file;
        private long _at,_first,_last,_duration;
        private bool _sync,_ready,_closed;
        public BoardPart Selection=>new(Media,_first,_last);
        public SourceMonitor(EditorWindow editor,BoardMedia media)
        {
            e=editor;Media=media;_last=_duration=media.Duration;
            _surface.Background=ColorOf(Desk);_surface.Padding=new(14,5,14,6);
            var bar=Put(_surface,Matrix([-1,0,0]));
            Put(bar,Copy(Ui("原片预览")+"  ·  "+MediaName(media),12,BodyInk,620));
            Put(bar,Word(Ui("重置选段"),Ui("重新选取整段"),()=>{_first=0;_last=_duration;Paint();},72,height:26),1);
            Put(bar,Labeled("left",Ui("返回成片"),Ui("返回成片    Esc"),()=>e.ReturnToEdit(),90,26,AccentBlue,Tint,13,11.5),2);
            var frame=Put(_surface,Tile(0x141720,9),0,1);
            frame.Child=_screen;
            var track=Put(_surface,Matrix(),0,2);
            Put(track,_scrub);
            _range.Height=3;_range.HorizontalAlignment=HorizontalAlignment.Left;
            _range.VerticalAlignment=VerticalAlignment.Bottom;_range.IsHitTestVisible=false;
            Put(track,_range);track.SizeChanged+=(_,_)=>Paint();
            _scrub.ValueChanged+=(_,a)=>{if(!_sync&&_duration>0)To((long)(a.NewValue*_duration));};
            var transport=Put(_surface,Matrix([-1,34,-1]),0,3);
            Put(transport,_clock);_play=Put(transport,Glyph("play",Ui("播放或暂停   Space"),Toggle,15,29,White,Text),1);
            Put(transport,_span,2).HorizontalAlignment=HorizontalAlignment.Right;
            var actions=Put(_surface,Matrix([-1,3,-1,8,0,4,0]),0,4);
            _start=Put(actions,Word("I",Ui("设为起点    I"),()=>MarkBoundary(true),0,height:29,fill:Chrome));
            _stop=Put(actions,Word("O",Ui("设为终点    O"),()=>MarkBoundary(false),0,height:29,fill:Chrome),2);
            _insert=Put(actions,Word(Ui("插到播放头"),Ui("插到播放头，后续片段后移"),()=>_=Apply(false),86,height:29,fill:Chrome),4);
            _append=Put(actions,Word(Ui("加到末尾"),Ui("把选段加到末尾"),()=>_=Apply(true),80,height:29,primary:true),6);
            _start.SizeChanged+=(_,_)=>Paint();
            _tick=e.DispatcherQueue.CreateTimer();_tick.Interval=TimeSpan.FromMilliseconds(33);
            _tick.Tick+=(_,_)=>Tick();
            _seek=e.DispatcherQueue.CreateTimer();_seek.IsRepeating=false;
            _seek.Interval=TimeSpan.FromMilliseconds(16);_seek.Tick+=(_,_)=>SendSeek();
            Grid.SetRowSpan(_surface,4);
            e._programme.Children.Add(_surface);
            Paint();InterfaceMotion.Page(_surface,1);
        }

        public async void Open()
        {
            try
            {
                var file=await StorageFile.GetFileFromPathAsync(Media.Path);
                if(_closed)return;
                var q=e.DispatcherQueue;
                var p=_player=new MediaPlayer{AutoPlay=false,IsLoopingEnabled=false};
                p.CommandManager.IsEnabled=false;
                p.MediaOpened+=(_,_)=>q.TryEnqueue(()=>{
                    if(_closed)return;
                    long length=EditSession.Ticks(p.PlaybackSession.NaturalDuration);
                    if(length>0&&(_duration<1||Math.Abs(length-_duration)>3000))_last=_duration=length;
                    if(_duration<1){Failed();return;}
                    _ready=true;Paint();
                });
                p.MediaEnded+=(_,_)=>q.TryEnqueue(()=>{if(!_closed){Pause();_at=_last;Paint();}});
                p.MediaFailed+=(_,_)=>q.TryEnqueue(Failed);
                _screen.SetMediaPlayer(p);
                p.Source=_file=MediaSource.CreateFromStorageFile(file);
            }
            catch(Exception){Failed();}
        }

        private void Failed()
        {
            if(_closed)return;
            e.ReturnToEdit();e.Notify(Ui("无法预览原片，请检查文件位置和系统解码支持。"));
        }

        private void Tick()
        {
            if(_closed||_player==null||!_tick.IsRunning)return;
            _at=Math.Min(_last,EditSession.Ticks(_player.PlaybackSession.Position));
            if(_at>=_last)Pause();
            Paint(false);
        }

        public void Suspend()=>Pause();
        private void Pause()
        {
            _tick.Stop();_player?.Pause();_play.Content=Mark("play",15,White);
        }

        public void Toggle()
        {
            if(!_ready||_closed||_player==null)return;
            if(_tick.IsRunning){Pause();return;}
            if(_at<_first||_at>=_last-1)To(_first);
            if(_seek.IsRunning){_seek.Stop();SendSeek();}
            _player.Play();_tick.Start();
            _play.Content=Mark("pause",15,White);
        }

        private void SendSeek()
        {
            if(_ready&&!_closed&&_player!=null)_player.PlaybackSession.Position=EditSession.Time(Math.Min(_at,_duration-1));
        }

        public void To(long value)
        {
            if(!_ready)return;
            if(_tick.IsRunning)Pause();
            _at=Math.Clamp(value,0,_duration);
            if(!_seek.IsRunning)_seek.Start();
            Paint(false);
        }

        public void MarkBoundary(bool start)
        {
            if(!_ready)return;
            Pause();
            long gap=Math.Min(_duration,EditSession.Minimum);
            if(start)
            {
                _first=Math.Min(_at,_duration-gap);
                if(_last-_first<gap)_last=_duration;
            }
            else
            {
                _last=Math.Max(_at,gap);
                if(_last-_first<gap)_first=0;
            }
            Paint();
        }

        private void Paint(bool layout=true)
        {
            if(_closed)return;
            _sync=true;
            _scrub.Value=_duration>0?(double)_at/_duration:0;
            _sync=false;
            _clock.Text=Stamp(_at,true);
            if(!layout)return;
            _scrub.IsEnabled=_ready;
            Enable(_append,_ready);Enable(_insert,_ready&&e.Ready);
            Enable(_play,_ready);Enable(_start,_ready);Enable(_stop,_ready);
            _span.Text=_ready?Ui("已选")+" "+Stamp(_last-_first,true):Ui("正在打开…");
            bool compact=_start.ActualWidth<111;
            _start.Content=Copy((compact?"I":Ui("起点 I"))+"  "+Stamp(_first,_start.ActualWidth>82),11,BodyInk);
            _stop.Content=Copy((compact?"O":Ui("终点 O"))+"  "+Stamp(_last,_start.ActualWidth>82),11,BodyInk);
            double scale=Math.Max(0,_scrub.ActualWidth-16)/Math.Max(1,_duration);
            _range.Width=Math.Max(0,(_last-_first)*scale);
            _range.Margin=new(8+_first*scale,0,0,0);
        }

        public bool Key(WinKey key,bool repeat)
        {
            switch(key)
            {
                case WinKey.Escape:e.ReturnToEdit();break;
                case WinKey.Space:if(!repeat)Toggle();break;
                case WinKey.I:MarkBoundary(true);break;
                case WinKey.O:MarkBoundary(false);break;
                case WinKey.Left:To(_at-3000);break;
                case WinKey.Right:To(_at+3000);break;
                case WinKey.Home:To(_first);break;
                case WinKey.End:To(_last);break;
                case WinKey.Delete:case WinKey.Back:break;
                default:return false;
            }
            return true;
        }

        private async Task Apply(bool append)
        {
            if(!_ready)return;
            Pause();
            await e.PlaceSource(Selection,append?null:e._position);
        }

        public void Dispose()
        {
            _closed=true;_tick.Stop();_seek.Stop();
            if(_player!=null)
            {
                _player.Pause();_screen.SetMediaPlayer(null);_player.Source=null;_player.Dispose();
            }
            _file?.Dispose();_file=null;_player=null;
            e._programme.Children.Remove(_surface);
        }
    }

    private async Task<bool> PlaceSource(BoardPart part,long? cursor)
    {
        if(_inserting||_closed||_dialog||_loading||_board!=null||Working||_take!=null||
           (!Ready&&!EmptyProject)||(Ready&&!CanWrite(true,false)))return false;
        if(Masked(part.Media.Path)){Notify(Ui("此素材含遮挡，请在成片中预览。"));return false;}
        var session=_session;
        var snapshot=session?.Current;
        var project=_project;
        long at=cursor??snapshot?.Duration??0;
        bool Valid()=>!_closed&&_session==session&&_project==project&&_session?.Current==snapshot&&_board==null&&
            !_loading&&!_dialog&&!Working&&_take==null&&(session==null||CanWrite(true,false));
        _inserting=true;
        try
        {
            var source=_assets.Values.FirstOrDefault(s=>BoardStore.Same(s.Path,part.Media.Path));
            if(source==null&&_assets.Count>=512)throw new InvalidDataException(Ui("项目已达到素材上限。"));
            source??=await VideoAsset.Load(part.Media.Path);
            if(!Valid())return false;
            long stop=part.Out;
            if((part.Media.Duration==0&&stop==0)||stop==part.Media.Duration&&Math.Abs(stop-source.Duration)<=3000)
                stop=source.Duration;
            if(stop<=part.In||stop>source.Duration||part.In<0)throw new InvalidDataException(Ui("原片长度已变化，请重新选段。"));
            var length=stop-part.In;
            var pointer=part.Pointer?source.Pointer?.Default:null;
            var marks=_assets.ContainsKey(source.Id)?null:ReadMarkers(source);
            var (layers,files,volume)=await CreationBoard.PartTracks(this,part,source,null,at,length,false);
            if(!Valid())return false;
            ReturnToEdit(false);
            PausePlayback();
            if(session==null)
            {
                if(_projectSetup is not {} setup)return false;
                var first=new EditClip(Guid.NewGuid(),source.Id,part.In,length,volume){Pointer=pointer};
                _session=new EditSession(new Dictionary<Guid,long>{{source.Id,source.Duration}},[first],
                    new(setup.Aspect,0,0){RatioWidth=setup.Width,RatioHeight=setup.Height},layers,marks:marks);
                _savedState=null;
            }
            else if(!session.InsertRange(at,source.Id,source.Duration,part.In,length,pointer,volume,layers,marks))
                throw new InvalidDataException(Ui("插入位置无效或超出工程容量。"));
            foreach(var pair in files)_tracks.Add(pair.Key,pair.Value);
            bool added=_assets.TryAdd(source.Id,source);
            if(added)ReadFocus(source);
            _tab=Inspector.Canvas;
            _chosenLayer=null;_cueId=null;_rangeAnchor=null;ClearGroup();
            Changed(at);FollowCursor(true);
            if(added)StartThumbnails(source);
            Notify(session!=null?UiF($"已加入 {Stamp(length,true)} · Ctrl+Z 撤销"):Ui("已加入第一段画面"));
            _insertNotice=true;
            return true;
        }
        catch(Exception ex)
        {
            if(!_closed)
            {
                if(_sourceMonitor==null&&Ready&&_player==null&&!_opening)_=RebuildPreview();
                Notify(Ui("无法加入这段素材。")+ex.Message);
            }
            return false;
        }
        finally{_inserting=false;}
    }

    private long? SourceDrop(DragEventArgs args)
    {
        if(_dragSource==null||!Ready||_catalogWindow!=null||_guideOverlay!=null||_board!=null)return null;
        var pos=args.GetPosition(_scroll);
        if(pos.X<0||pos.X>=_scroll.ActualWidth||pos.Y<0||pos.Y>=_scroll.ActualHeight)return null;
        var at=T(args.GetPosition(_timeline).X);
        return Math.Clamp(at,0,Edit.Duration);
    }
}
