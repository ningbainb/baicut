using System.Globalization;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Foundation;
using WinKey=Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private MediaPlayer? _partPlayer;
        private MediaSource? _partSource;
        private MediaPlayerElement? _partVideo;
        private DispatcherQueueTimer? _partClock;
        private Grid? _focus;
        private Image? _poster;
        private Border? _subtitle;
        private long _baseTime;
        private MediaComposition? _partScene;
        private DispatcherQueueTimer? _stillDelay;
        private bool _stillBusy;
        private bool _partReady;
        private StackPanel? _choices;
        private long _point;
        private BoardPart? _playingPart;
        private CancellationTokenSource? _decode;
        private int _serial;
        private Button? _playPart;
        private Action? _drawBounds;
        private Action<bool,long>? _setPoint;
        private TextBlock? _counter;

        private void StopPart()
        {
            ++_serial;_decode?.Cancel();_decode?.Dispose();_decode=null;
            _partClock?.Stop();_partClock=null;
            _stillDelay?.Stop();_stillDelay=null;_poster=null;_partScene=null;
            _baseTime=0;_partReady=false;_subtitle=null;
            if(_partPlayer!=null)
            {
                _partPlayer.Pause();_partVideo?.SetMediaPlayer(null);
                _partPlayer.Source=null;_partPlayer.Dispose();
            }
            _partPlayer=null;_partVideo=null;_partSource?.Dispose();_partSource=null;
            _playingPart=null;
        }

        private async Task OpenPart(BoardPart part,Grid parent,bool audition)
        {
            StopPart();
            int serial=_serial;
            _decode=CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token);
            _playingPart=part;_point=part.In;
            if(!e._opening&&e._player!=null&&e._assets.Values.Any(v=>(long)v.Width*v.Height>2560*1440))e.ReleasePlayer();
            try
            {
                if(_hidden.Contains(part.Media.Path))throw new InvalidOperationException(Ui("原片含隐私遮挡，请在精剪中观看。"));
                var file=await StorageFile.GetFileFromPathAsync(part.Media.Path);
                if(!Alive||serial!=_serial)return;
                if(part.Media.Kind==BoardKind.Photo)
                {
                    var image=Put(parent,new Image{Stretch=Stretch.Uniform});
                    using var data=await file.OpenReadAsync();
                    var still=new BitmapImage{DecodePixelWidth=1024};await still.SetSourceAsync(data);
                    if(serial==_serial)image.Source=still;
                    return;
                }
                var queue=e.DispatcherQueue;
                MediaComposition? playback=null;
                if(part.Media.Kind!=BoardKind.Audio)
                {
                    var asset=_known.GetValueOrDefault(part.Media.Path)??await VideoAsset.Load(part.Media.Path);
                    if(serial!=_serial||!Alive)return;
                    var range=audition?part:part with{In=0,Out=asset.Duration};
                    long amount=Math.Min(asset.Duration-range.In,range.Out-range.In);
                    if(amount<=0)throw new InvalidDataException(Ui("原片长度已变化。"));
                    var (layers,files,volume)=await PartTracks(e,range,asset,Target,0,amount,audition&&_keep);
                    if(serial!=_serial||!Alive)return;
                    var cut=new EditClip(Guid.NewGuid(),asset.Id,range.In,amount,volume){Pointer=part.Pointer?asset.Pointer?.Default:null};
                    if(audition&&Target is {} shot)
                    {
                        foreach(var layer in e.Edit.Layers)
                        {
                            if(layer.Card!=null||layer.Intersect(shot.Start,shot.Start+amount) is not {} piece)continue;
                            layers.Add(piece);files.TryAdd(piece.MediaId,e._tracks[piece.MediaId]);
                        }
                    }
                    if(layers.Count!=0||cut.Pointer!=null)
                    {
                        foreach(var t in layers)if(!files.ContainsKey(t.MediaId))files.Add(t.MediaId,e._tracks[t.MediaId]);
                        var draft=new EditSession(new Dictionary<Guid,long>{{asset.Id,asset.Duration}},[cut],default,layers);
                        playback=asset.Original(cut);
                        var fit=new CaptureSize(1280,720).Fit(asset.Width,asset.Height);
                        await StudioTrack.Attach(playback,draft.Current,new(fit.Width,fit.Height),files);
                        if(serial!=_serial||!Alive)return;
                        _baseTime=range.In;
                    }
                    _partScene=playback??asset.Original();
                }
                var player=_partPlayer=new MediaPlayer{AutoPlay=false,IsMuted=playback==null&&(!part.Sound||audition&&_keep),IsLoopingEnabled=false};
                player.CommandManager.IsEnabled=false;
                if(part.Media.Kind==BoardKind.Audio)Put(parent,Mark("wave",58,White));
                else
                {
                    _partVideo=Put(parent,new MediaPlayerElement{AreTransportControlsEnabled=false,AutoPlay=false,Stretch=Stretch.Uniform});
                    _partVideo.SetMediaPlayer(player);
                    _poster=Put(parent,new Image{Stretch=Stretch.Uniform,IsHitTestVisible=false});
                    if(audition&&_keep&&e.Edit.Dialogue.Visible)
                    {
                        _subtitle=Put(parent,Badge(""));
                        _subtitle.HorizontalAlignment=HorizontalAlignment.Center;_subtitle.VerticalAlignment=VerticalAlignment.Bottom;
                        _subtitle.Margin=new(12,4,12,16);_subtitle.Visibility=Visibility.Collapsed;
                        if(_subtitle.Child is TextBlock text)text.FontSize=18;
                    }
                    _stillDelay=queue.CreateTimer();_stillDelay.IsRepeating=false;
                    _stillDelay.Interval=TimeSpan.FromMilliseconds(145);
                    _stillDelay.Tick+=async (_,_)=>await PartPoster();

                }
                player.MediaOpened+=(_,_)=>queue.TryEnqueue(()=>
                {
                    if(serial!=_serial||!Alive)return;
                    _partReady=true;SeekPart(_point);if(audition)Play();
                });
                player.MediaFailed+=(_,reason)=>queue.TryEnqueue(()=>
                {if(serial==_serial&&Alive){Program.Trace($"Board decode error {reason.Error}");StopPart();e.Notify(Ui("无法解码这份素材，请检查文件或系统解码组件。"));}});
                player.MediaEnded+=(_,_)=>queue.TryEnqueue(()=>
                {if(serial==_serial&&Alive)PausePart();});
                _partClock=e.DispatcherQueue.CreateTimer();_partClock.Interval=TimeSpan.FromMilliseconds(33);
                _partClock.Tick+=(_,_)=>PartTick();
                player.Source=_partSource=playback==null?MediaSource.CreateFromStorageFile(file):
                    MediaSource.CreateFromMediaStreamSource(playback.GeneratePreviewMediaStreamSource(960,540));
            }
            catch(Exception ex)
            {
                if(serial==_serial&&Alive){Program.Trace("Board playback "+ex.GetType().Name+" "+ex.HResult);StopPart();e.Notify(Ui("无法试放。")+ex.Message);}
            }
        }

        private async Task PartPoster()
        {
            if(_stillBusy){_stillDelay?.Start();return;}
            if(!Alive||_partScene==null||_poster==null||_partClock?.IsRunning==true)return;
            long at=_point;int serial=_serial;_stillBusy=true;
            try
            {
                var time=EditSession.Time(Math.Max(0,at-_baseTime-(_playingPart?.Out==at+1?1500:0)));
                var first=_partScene.Clips[0].GetVideoEncodingProperties();
                var fit=new CaptureSize(_expanded?1200:880,_expanded?760:550).Fit((int)first.Width,(int)first.Height);
                using var thumb=await _partScene.GetThumbnailAsync(time,fit.Width,fit.Height,VideoFramePrecision.NearestFrame);
                var image=new BitmapImage();await image.SetSourceAsync(thumb);
                if(serial==_serial&&_poster!=null&&at==_point&&_partClock?.IsRunning!=true)_poster.Source=image;
            }
            catch(Exception){/* MediaPlayer remains visible on codecs without random-access thumbnails. */}
            finally{_stillBusy=false;}
        }

        private void ReadCue()
        {
            if(_subtitle?.Child is not TextBlock text||Target is not {} shot||_playingPart==null)return;
            var cue=e.Edit.Dialogue.At(shot.Start+_point-_playingPart.In);
            _subtitle.Visibility=cue==null?Visibility.Collapsed:Visibility.Visible;
            if(cue!=null&&text.Text!=cue.Text)text.Text=cue.Text;
        }

        private void SeekPart(long position)
        {
            if(_playingPart is not {} part)return;
            _point=_audition!=null?Math.Clamp(position,part.In,part.Out-1):Math.Clamp(position,0,part.Media.Duration-1);
            if(_poster!=null)_poster.Source=null;
            if(_partReady&&_partPlayer!=null)_partPlayer.PlaybackSession.Position=EditSession.Time(_point-_baseTime);
            if(_partClock?.IsRunning!=true)_stillDelay?.Start();
            ReadCue();
            _drawBounds?.Invoke();
            if(_audition!=null)Transport(_point-part.In,part.Out-part.In,_partClock?.IsRunning==true);
        }

        private void PartTick()
        {
            if(_partPlayer==null||_playingPart is not {} part)return;
            _point=EditSession.Ticks(_partPlayer.PlaybackSession.Position)+_baseTime;
            ReadCue();
            if(_point>=part.Out){PausePart();SeekPart(part.Out-1);return;}
            _drawBounds?.Invoke();
            if(_audition!=null)Transport(_point-part.In,part.Out-part.In,true);
        }

        private void PausePart()
        {
            _partPlayer?.Pause();_partClock?.Stop();_stillDelay?.Start();
            if(_playPart!=null)_playPart.Content=Mark("play",17,Text);
            if(_audition!=null&&_playingPart is {} part)Transport(_point-part.In,part.Out-part.In,false);
        }

        private void Play()
        {
            if(_playingPart is {} part)
            {
                if(_partPlayer==null||!_partReady)return;
                if(_partClock?.IsRunning==true){PausePart();return;}
                if(_point<part.In||_point>=part.Out-1500)SeekPart(part.In);
                if(_poster!=null)_poster.Source=null;
                _stillDelay?.Stop();_partPlayer.Play();_partClock?.Start();
                if(_playPart!=null)_playPart.Content=Mark("pause",17,Text);
                return;
            }
            if(!e.Ready||_audition!=null||_focused!=null)return;
            if(!_expanded)Expand(true);
            e.TogglePlay();Position();
        }

        private void Unfocus()
        {
            if(_focus==null)return;
            StopPart();
            _desk.Children.Remove(_focus);_focus=null;_focused=null;Queue();
            _choices=null;_counter=null;_playPart=null;_drawBounds=null;_setPoint=null;
        }

        private async Task FocusPart(BoardNode node)
        {
            if(node.Part is not {} part||Busy)return;
            if(_hidden.Contains(part.Media.Path)){e.Notify(Ui("原片有局部遮挡，请在精剪中查看。"));return;}
            if(_expanded)Expand(false);
            Unfocus();_focused=_selected=node.Id;_record.Visibility=Visibility.Collapsed;
            var overlay=_focus=Put(_desk,new Grid());
            Canvas.SetZIndex(overlay,20);
            var back=Put(overlay,new Grid{Background=ColorOf(Chrome,88)});
            back.PointerPressed+=(_,a)=>{a.Handled=true;Unfocus();};
            var layout=Put(overlay,Matrix(rows:[-1,10,42]));
            layout.MaxWidth=538;layout.MaxHeight=510;layout.Margin=new(15,12,15,10);
            var panel=Matrix(rows:[39,-1,28,66,40]);
            var surface=Put(layout,Surface(panel,15,5));surface.BorderBrush=ColorOf(AccentBlue);surface.BorderThickness=new(1.7);
            var top=Put(panel,Matrix([27,-1,108,33,32]));top.Margin=new(9,0,2,3);
            Put(top,Mark(part.Media.Kind==BoardKind.Audio?"sound":"media",17));
            Put(top,Copy(part.Media.Title,14,Text,630),1);
            Put(top,Copy(Ui("原片 ")+Stamp(part.Media.Duration),12,Sub),2);
            Button layers=null!;
            layers=Put(top,Glyph("layers",Ui("此选段包含"),()=>Layers(layers),18,29),3);
            Put(top,Glyph("\uE711",Ui("收起选段   Esc"),Unfocus,14,29),4);
            var screen=Put(panel,new Grid{Background=ColorOf(0x151A23),CornerRadius=new(9)},0,1);
            screen.Tapped+=(_,a)=>{a.Handled=true;Play();};
            var strip=Put(panel,Matrix([-1,120,103]),0,2);
            var subset=Put(strip,Labeled("fit",Ui("仅看选段"),Ui("在原片和选段间切换"),()=>{},105,26,Text,null,15,11.5));
            subset.HorizontalAlignment=HorizontalAlignment.Left;
            _counter=Put(strip,ClockText(Stamp(part.In,true),11.5,Sub),1);
            var seconds=Put(strip,ClockText("",11.5,Sub),2);seconds.HorizontalAlignment=HorizontalAlignment.Right;seconds.Margin=new(0,0,9,0);
            var rail=Put(panel,Matrix(rows:[43,21]),0,3);rail.Margin=new(4,0,4,0);
            var film=Put(rail,Matrix(Enumerable.Repeat(-1d,8).ToArray()));
            film.CornerRadius=new(6);film.Background=ColorOf(Well);
            var wave=Put(rail,new Grid{IsHitTestVisible=false},0,1);
            var mask=Put(rail,new Canvas{Background=ColorOf(White,0)});Grid.SetRowSpan(mask,2);
            var a=Pin(mask,Tile(0x11151D,5),0,0);a.Opacity=.46;a.Height=43;
            var b=Pin(mask,Tile(0x11151D,5),0,0);b.Opacity=.46;b.Height=43;
            var border=Pin(mask,Tile(Blue,5),0,0);
            border.Height=43;border.Background=null;border.BorderThickness=new(1.8);border.BorderBrush=ColorOf(AccentBlue);
            Border Handle()
            {
                var grip=Pin(mask,Tile(Blue,4),0,-1);
                grip.Width=12;grip.Height=45;
                var mark=Tile(White,1);mark.Width=2;mark.Height=14;grip.Child=mark;
                return grip;
            }
            var left=Handle();var right=Handle();var needle=Pin(mask,Tile(0xFF6148,1),0,-2);needle.Height=65;needle.Width=2;
            var ends=Put(panel,Matrix([-1,52,-1]),0,4);
            long lo=0,hi=part.Media.Duration;
            bool cropped=false;
            BoardPart live=part;
            long minimum=Math.Min(hi,EditSession.Minimum);
            Button start=null!,end=null!;
            start=Put(ends,Word("",Ui("输入入点   I"),()=>_=TimeField(true),131,height:29));
            start.HorizontalAlignment=HorizontalAlignment.Left;
            _playPart=Put(ends,Glyph("play",Ui("播放选段   Space"),Play,17,32),1);
            end=Put(ends,Word("",Ui("输入出点   O"),()=>_=TimeField(false),131,height:29),2);
            end.HorizontalAlignment=HorizontalAlignment.Right;
            _choices=Rail(5);
            var footer=Put(layout,Surface(_choices,11,3),0,2);footer.HorizontalAlignment=HorizontalAlignment.Center;
            PartActions();
            InterfaceMotion.Cue(layout,146,6);
            string Clock(long t)=>Stamp(t,true);
            void Draw()
            {
                double w=mask.ActualWidth;
                if(w<24||hi<=lo)return;
                double X(long t)=>Math.Clamp((double)(t-lo)/(hi-lo),0,1)*w;
                double x=X(live.In),y=X(live.Out);
                a.Width=x;b.Width=w-y;Canvas.SetLeft(b,y);
                Canvas.SetLeft(border,x);border.Width=Math.Max(1,y-x);
                Canvas.SetLeft(left,Math.Clamp(x-6,0,w-12));Canvas.SetLeft(right,Math.Clamp(y-6,0,w-12));
                Canvas.SetLeft(needle,Math.Clamp(X(_point),0,w-2));
                if(_counter!=null)_counter.Text=Clock(_point);
            }
            void Labels()
            {
                start.Content=Copy(Ui("入点  ")+Clock(live.In),12.5,Text,570);
                end.Content=Copy(Ui("出点  ")+Clock(live.Out),12.5,Text,570);
                seconds.Text=UiF($"{(live.Out-live.In)/90000d:0.##} 秒");
            }
            void Commit()
            {
                if(_focused!=node.Id||Node(node.Id)?.Part==live)return;
                Change(_page with{Nodes=_page.Nodes.Select(n=>n.Id==node.Id?n with{Part=live}:n).ToArray()});
                ResetCards();PartActions();
            }
            void Set(bool first,long t)
            {
                live=live with{In=first?Math.Clamp(t,0,live.Out-minimum):live.In,
                    Out=first?live.Out:Math.Clamp(t,live.In+minimum,part.Media.Duration)};
                _playingPart=live;
                Labels();SeekPart(first?live.In:live.Out-1);
            }
            _drawBounds=Draw;
            _setPoint=(first,t)=>{Set(first,t);Commit();};
            async Task TimeField(bool first)
            {
                PausePart();
                string? value=await Ask(first?Ui("入点 · 秒或分秒"):Ui("出点 · 秒或分秒"),
                    ((first?live.In:live.Out)/90000d).ToString("0.###",CultureInfo.InvariantCulture),18);
                if(value==null||!Alive||_focused!=node.Id)return;
                if(!double.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var t))
                {
                    if(!TimeSpan.TryParse(value.Count(c=>c==':')==1?"00:"+value:value,CultureInfo.InvariantCulture,out var time))
                    {e.Notify(Ui("请输入秒数，或 00:08.500 这样的时间。"));return;}
                    t=time.TotalSeconds;
                }
                if(!double.IsFinite(t)||t<0||t>part.Media.Duration/90000d){e.Notify(Ui("时间超出原片范围。"));return;}
                Set(first,(long)Math.Round(t*90000));Commit();
            }
            int grip=0;uint? dragging=null;
            void Drag(PointerRoutedEventArgs args)
            {
                var p=args.GetCurrentPoint(mask);
                if(dragging!=p.PointerId||mask.ActualWidth<=0)return;
                long time=lo+(long)((hi-lo)*Math.Clamp(p.Position.X/mask.ActualWidth,0,1));
                if(grip==0)SeekPart(time);else Set(grip==1,time);
                args.Handled=true;
            }
            mask.PointerPressed+=(_,args)=>
            {
                var p=args.GetCurrentPoint(mask);
                if(!p.Properties.IsLeftButtonPressed||!mask.CapturePointer(args.Pointer))return;
                PausePart();dragging=p.PointerId;
                double x=p.Position.X;
                grip=Math.Abs(x-Canvas.GetLeft(left)-6)<13?1:Math.Abs(x-Canvas.GetLeft(right)-6)<13?2:0;Drag(args);
            };
            mask.PointerMoved+=(_,args)=>Drag(args);
            mask.PointerReleased+=(_,args)=>{Drag(args);dragging=null;mask.ReleasePointerCapture(args.Pointer);Commit();};
            mask.PointerCaptureLost+=(_,_)=>{dragging=null;Commit();};
            mask.SizeChanged+=(_,_)=>Draw();Labels();
            await OpenPart(part,screen,false);
            if(!Alive||_focused!=node.Id||_decode==null)return;
            var token=_decode.Token;
            int generation=0;
            void Paint()
            {
                int ticket=++generation;
                _=Filmstrip(part.Media,film,lo,hi,()=>!token.IsCancellationRequested&&ticket==generation,token);
                _=Waveform(part.Media,wave,lo,hi,()=>!token.IsCancellationRequested&&ticket==generation,token);
            }
            subset.Click+=(_,_)=>
            {
                if(token.IsCancellationRequested)return;
                cropped=!cropped;lo=cropped?live.In:0;hi=cropped?live.Out:live.Media.Duration;
                subset.Content=Copy(cropped?Ui("显示原片"):Ui("仅看选段"),12,AccentBlue,580);
                Draw();Paint();
            };
            Draw();Paint();
        }

        private void MarkPoint(bool first)
        {
            if(_setPoint==null)return;
            PausePart();_setPoint(first,_point);
        }

        private void PartActions()
        {
            if(_choices==null||Node(_focused)?.Part is not {} part)return;
            _choices.Children.Clear();
            if(part.Media.Kind==BoardKind.Audio)
                _choices.Children.Add(Labeled("sound",Ui("为镜头配音"),Ui("从此镜头开始叠加声音"),()=>_=ApplyPart(part),132,31,White,Blue));
            else if(Target!=null)
            {
                _choices.Children.Add(Labeled("plus",Ui("加到末尾"),Ui("追加到末尾"),()=>_=ApplyPart(part,append:true),108,32,White,Blue));
                _choices.Children.Add(Labeled("plus",UiF($"插在 {_target+1:00} 后"),Ui("插入选段，后续镜头一起后移"),()=>_=ApplyPart(part),116,32));
                _choices.Children.Add(Labeled("bookmark",UiF($"存为 {_target+1:00} 备选"),Ui("只试放，不改时间线"),()=>AddAlternative(part),129,32));
            }
            else _choices.Children.Add(Labeled("plus",Ui("加入成片"),Ui("将选段作为第一个镜头"),()=>_=ApplyPart(part),124,32,White,Blue));
            _choices.Children.Add(Line(true));
            _choices.Children.Add(Labeled("sparkle",Ui("补镜"),Ui("选择即梦、视频 API 或本机助手"),()=>_=Sources(),82,32));
        }

        private void Layers(Button anchor)
        {
            if(Node(_focused) is not { Part:{} part } node)return;
            string path=part.Media.Path;
            var body=Rail(7,true);body.Width=224;
            body.Children.Add(Copy(Ui("此选段包含"),14,Text,650));
            bool stems=Stems(path);
            var next=part;
            void Row(string icon,string label,bool available,bool on,Action<bool> change)
            {
                var line=Matrix([24,-1,64]);line.Height=34;
                Put(line,Mark(icon,16));Put(line,Copy(label,12.5,Text,540),1);
                if(available)
                {
                    var toggle=Put(line,new ToggleSwitch{OnContent="",OffContent="",MinWidth=56,Width=58,IsOn=on},2);
                    toggle.Toggled+=(_,_)=>change(toggle.IsOn);
                }
                else Put(line,Copy(Ui("未录制"),11,Sub),2);
                body.Children.Add(line);
            }
            Row("sound",stems?Ui("原声混音"):Ui("原声"),true,part.Sound,b=>next=next with{Sound=b});
            Row("\uE714",Ui("摄像头"),Camera(path)!=null&&Side(path,".camera.json")!=null,part.Camera,b=>next=next with{Camera=b});
            Row("\uE720",Ui("麦克风分轨"),stems,part.Mic,b=>next=next with{Mic=b});
            Row("pointer",Ui("鼠标轨迹"),Side(path,".cursor.json")!=null||Side(path,".focus.json")!=null,part.Pointer,b=>next=next with{Pointer=b});
            body.Children.Add(Line());
            body.Children.Add(Labeled("folder",Ui("查看原文件"),Ui("在文件资源管理器中显示"),()=>RevealFile(part.Media)));
            var fly=new Flyout{Content=body,Placement=FlyoutPlacementMode.RightEdgeAlignedTop};
            fly.Closed+=(_,_)=>
            {
                if(!Alive||_focused!=node.Id||part==next)return;
                var changed=node with{Part=next};
                Change(_page with{Nodes=_page.Nodes.Select(n=>n.Id==node.Id?changed:n).ToArray()});
                _=FocusPart(changed);
            };
            fly.ShowAt(anchor);
        }

        private async Task Filmstrip(BoardMedia m,Grid film,long first,long last,Func<bool> active,CancellationToken token)
        {
            try
            {
                film.Children.Clear();
                if(m.Kind==BoardKind.Audio){Put(film,Mark("wave",18,Sub));return;}
                var cells=new List<Image>();
                _known.TryGetValue(m.Path,out var asset);
                ImageSource[]? pool=asset!=null?e._thumbs.GetValueOrDefault(asset.Id):null;
                int n=film.ColumnDefinitions.Count;
                for(int i=0;i<n;i++)
                {
                    long at=first+(long)((last-first)*(i+.5)/n);
                    var cell=Put(film,new Image{Stretch=Stretch.UniformToFill,Margin=new(.5,0,.5,0)},i);
                    cell.Source=pool is {Length:>0}?pool[Math.Clamp((int)(pool.Length*(double)at/m.Duration),0,pool.Length-1)]:
                        _images.GetValueOrDefault(m.Key);
                    cells.Add(cell);
                }
                if(m.Kind==BoardKind.Photo||pool is {Length:>=5}&&last-first==m.Duration)return;
                await _covers.WaitAsync(token);
                try
                {
                    if(!active())return;
                    asset??=await VideoAsset.Load(m.Path);
                    var scene=asset.Original();
                    for(int i=0;i<n&&active();i++)
                    {
                        long t=first+(long)((last-first)*(i+.5)/n);
                        using var thumb=await scene.GetThumbnailAsync(EditSession.Time(t),116,68,VideoFramePrecision.NearestKeyFrame);
                        var data=new BitmapImage{DecodePixelWidth=116};await data.SetSourceAsync(thumb);
                        if(active())cells[i].Source=data;
                    }
                }
                finally{_covers.Release();}
            }
            catch(Exception){/* Thumbnails are optional, handles and time codes still work. */}
        }

        private (string Key,float[] Data)? _lastPeaks;
        private async Task Waveform(BoardMedia m,Grid host,long first,long last,Func<bool> active,CancellationToken token)
        {
            host.Children.Clear();
            if(m.Kind==BoardKind.Photo)return;
            try
            {
                float[]? peaks=null;
                if(_known.TryGetValue(m.Path,out var asset))
                {
                    if(!asset.HasAudio)return;
                    e._peaks.TryGetValue(asset.Id,out peaks);
                }
                if(peaks==null)
                {
                    await e._waveSlot.WaitAsync(token);
                    try
                    {
                        if(!active())return;
                        peaks=_lastPeaks is {} memo&&BoardStore.Same(memo.Key,m.Key)?memo.Data:await SpeechReader.Peaks(m.Path,token);
                        if(!token.IsCancellationRequested)
                        {
                            _lastPeaks=(m.Key,peaks);
                            if(asset!=null)e._peaks[asset.Id]=peaks;
                        }
                    }
                    finally{e._waveSlot.Release();}
                }
                if(!active()||peaks.Length==0)return;
                var line=new Microsoft.UI.Xaml.Shapes.Polyline{Stroke=ColorOf(AccentBlue,165),StrokeThickness=1.2};
                for(int i=0;i<230;i++)
                {
                    double tick=first+(last-first)*(i+.5)/230;
                    var value=Math.Clamp(Math.Sqrt(peaks[Math.Clamp((int)(peaks.Length*tick/m.Duration),0,peaks.Length-1)])*10,.3,9);
                    line.Points.Add(new(i*2,10-value));line.Points.Add(new(i*2,10+value));
                }
                Put(host,new Viewbox{Stretch=Stretch.Fill,Child=new Border{Width=460,Height=20,Child=line}});
            }
            catch(Exception){/* Silent input has no peaks. */}
        }
    }
}
