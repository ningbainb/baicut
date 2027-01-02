using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private int _dragShot=-1;
        private Grid? _stageHome,_deck,_monitor,_side;
        private Visibility _priorDrawer;
        private Slider? _seek;
        private TextBlock? _reading;
        private Button? _run;
        private bool _sync,_keep=true,_wasPlaying;
        private ScrollViewer? _shotScroll;
        private readonly Dictionary<int,FrameworkElement> _visibleShots=[];
        private int _stripRevision;
        private BoardMedia Source(StoryShot shot)
        {
            var file=e._assets[e.Edit.Clips[shot.First].SourceId];
            return _existing.Find(m=>BoardStore.Same(file.Path,m.Path))??Asset(file);
        }
        private ShotNote Info(StoryShot shot)=>_page.Notes.TryGetValue(shot.Id,out var value)?value:new(Source(shot).Title,"",[]);
        private void Story()
        {
            _strip.Children.Clear();_visibleShots.Clear();
            var wrap=Put(_strip,Matrix(rows:_expanded?[44,-1]:[-1]));
            wrap.Height=_expanded?Math.Clamp(e._root.ActualHeight*.3,182,237):90;
            wrap.Background=ColorOf(Raised);wrap.BorderBrush=ColorOf(Faint);wrap.BorderThickness=new(0,1,0,0);
            wrap.Padding=new(12,0,12,_expanded?9:0);
            var header=Put(wrap,Matrix([0,-1,0]));
            var left=Put(header,Rail(5));var side=Put(header,Rail(7),2);
            left.Children.Add(Labeled(_expanded?"down":"up",Ui("故事板"),Ui("展开或收起故事板"),()=>Expand(!_expanded),94,32,Text,null,15,14));
            left.Children.Add(Line(true));
            Button version=null!;
            version=Choice(Version,Ui("选择或复制版本"),()=>e.Menu(version,Versions()),94,27,Raised);
            left.Children.Add(version);
            var band=Put(_expanded?wrap:header,new ScrollViewer{HorizontalScrollMode=ScrollMode.Enabled,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollMode=ScrollMode.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,ZoomMode=ZoomMode.Disabled,
                Margin=new(_expanded?0:12,0,_expanded?0:11,0)},_expanded?0:1,_expanded?1:0);
            _shotScroll=band;
            if(_shots.Length==0)
            {
                band.Content=Copy(Ui("选择卡片，把选段加入故事板"),12,Sub);
                side.Children.Add(Glyph("plus",Ui("导入素材"),()=>_=PickFiles()));
                return;
            }
            if(_expanded)
            {
                left.Children.Add(Copy(UiF($"{_shots.Length} 个镜头  ·  {Stamp(e.Edit.Duration)}"),12.5,Sub));
                side.Children.Add(Glyph("plus",Ui("返回创作板补充镜头"),()=>{Expand(false);Drawer(true);}));
            }
            else
            {
                side.Children.Add(Labeled("play",Stamp(e.Edit.Duration),Ui("从头播放故事板"),()=>
                {Expand(true);e.Seek(0);e.TogglePlay();},80,32));
                side.Children.Add(Word(Ui("进入精剪"),Ui("进入精剪"),()=>_=Leave(),92,height:32,fill:Well));
            }
            var track=new Canvas{Height=wrap.Height-(_expanded?62:19)};
            band.Content=track;
            int revision=++_stripRevision;
            bool pending=false,first=true;
            double stride=0;
            void Refresh()
            {
                if(pending)return;pending=true;
                e.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,()=>
                {
                    pending=false;
                    if(!Alive||_shotScroll!=band||revision!=_stripRevision||band.ActualWidth<1)return;
                    double next=_expanded?Math.Clamp(band.ActualWidth/4,188,321):Math.Clamp(band.ActualWidth/4,103,163);
                    if(Math.Abs(next-stride)>.5)
                    {
                        stride=next;track.Width=_shots.Length*stride;
                        track.Children.Clear();_visibleShots.Clear();
                    }
                    double offset=band.HorizontalOffset;
                    if(first&&_target>=0)
                    {
                        first=false;
                        offset=Math.Max(0,Math.Min(track.Width-band.ActualWidth,(_target+.5)*stride-band.ActualWidth*.5));
                        if(offset>1)band.ChangeView(offset,null,null,true);
                    }
                    int a=Math.Max(0,(int)(offset/stride)-1),b=Math.Min(_shots.Length,a+4+(int)(band.ActualWidth/stride));
                    foreach(int old in _visibleShots.Keys.Where(k=>k<a||k>=b).ToArray())
                    {track.Children.Remove(_visibleShots[old]);_visibleShots.Remove(old);}
                    for(int i=a;i<b;i++)if(!_visibleShots.ContainsKey(i))
                    {
                        var item=ShotCard(i,stride-8,track.Height-4);
                        _visibleShots.Add(i,item);Pin(track,item,stride*i+4,2);
                    }
                });
            }
            band.SizeChanged+=(_,_)=>Refresh();band.ViewChanged+=(_,_)=>Refresh();
            Refresh();
        }

        private FrameworkElement ShotCard(int index,double w,double h)
        {
            var shot=_shots[index];var info=Info(shot);
            var box=Matrix(rows:_expanded?[-1,26,22]:[-1]);
            bool selected=index==_target;
            box.Width=w;box.Height=h;box.CornerRadius=new(10);box.BorderThickness=new(1.8);
            box.BorderBrush=ColorOf(selected?AccentBlue:Faint);box.Background=ColorOf(Raised);
            var shotImage=Put(box,new Grid());
            Put(shotImage,Thumbnail(Source(shot),null,e.Edit.Clips[shot.First].Start+shot.Length/5));
            void Label(string text,bool right)
            {
                var badge=Put(shotImage,Badge(text));badge.Margin=new(6);
                badge.HorizontalAlignment=right?HorizontalAlignment.Right:HorizontalAlignment.Left;
                badge.VerticalAlignment=_expanded?VerticalAlignment.Top:VerticalAlignment.Bottom;
            }
            if(_expanded||selected)Label((_expanded?"":Ui("目标 "))+(index+1).ToString("00"),false);
            if(_expanded&&info.Alternatives.Length>0)Label(UiF($"{info.Alternatives.Length} 个备选"),true);
            var click=Put(shotImage,ActionKey(new Grid(),UiF($"镜头 {index+1}  {info.Name}"),()=>SelectShot(index),0,h-(_expanded?52:4)));
            click.CanDrag=true;
            click.DragStarting+=(_,a)=>
            {
                if(Busy||_audition!=null){a.Cancel=true;return;}
                _dragShot=index;a.Data.SetText("BaiCut/story");a.AllowedOperations=DataPackageOperation.Move;
            };
            click.DropCompleted+=(_,_)=>_dragShot=-1;
            click.AllowDrop=true;
            click.DragOver+=(_,a)=>{if(_dragShot>=0){a.AcceptedOperation=DataPackageOperation.Move;a.Handled=true;}};
            click.Drop+=(_,a)=>{if(_dragShot>=0){int from=_dragShot;_dragShot=-1;a.Handled=true;Reorder(from,index);}};
            click.RightTapped+=(_,a)=>
            {
                a.Handled=true;
                e.Menu(click,[(Ui("编辑镜头名称与说明"),()=>_=Rename(shot)),(Ui("前移"),()=>Reorder(index,index-1)),
                    (Ui("后移"),()=>Reorder(index,index+1)),(Ui("从时间线移除"),()=>RemoveShot(shot))]);
            };
            if(_expanded)
            {
                var text=Put(box,Matrix([-1,59]),0,1);text.Margin=new(9,0,8,0);
                Put(text,Copy(info.Name,13,Text,630));
                Put(text,ClockText(Stamp(shot.Length),11.5,Sub),1).HorizontalAlignment=HorizontalAlignment.Right;
                var note=Put(box,Copy(info.Note.Length>0?info.Note:Ui("添加镜头说明…"),11.5,Sub),0,2);note.Margin=new(9,0,8,3);
                var edit=Put(box,ActionKey(new Grid(),Ui("编辑镜头名称与说明"),()=>_=Rename(shot),0,47),0,1);Grid.SetRowSpan(edit,2);
            }
            return box;
        }

        private async Task Rename(StoryShot shot)
        {
            if(e._dialog||Busy)return;
            var info=Info(shot);
            var name=new TextBox{Header=Ui("镜头名称"),Text=info.Name,Width=362,MaxLength=128};
            var notes=new TextBox{Header=Ui("镜头说明"),PlaceholderText=Ui("记下旁白或拍摄想法，不会写入字幕"),Text=info.Note,MaxLength=4096,
                Width=362,MinHeight=90,MaxHeight=208,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};
            var form=Rail(10,true);form.Children.Add(name);form.Children.Add(notes);
            var dlg=new ContentDialog{XamlRoot=Root.XamlRoot,Content=form,PrimaryButtonText=Ui("保存"),CloseButtonText=Ui("取消")};
            e._dialog=true;
            try
            {
                if(await e.ShowSheet(dlg)==ContentDialogResult.Primary&&Alive)
                    EditShot(shot,info with{Name=string.IsNullOrWhiteSpace(name.Text)?info.Name:name.Text.Trim(),Note=notes.Text.Trim()});
            }
            finally{e._dialog=false;}
        }

        private void SelectShot(int n)
        {
            if(Busy||n<0||n>=_shots.Length)return;
            if(_audition!=null)Audition(null);
            _target=n;
            if(_expanded)
            {
                e.PausePlayback();e.Seek(_shots[n].Start);
                ShowInspector();
            }
            else
            {
                e._position=_shots[n].Start;
                e._session!.Select(_shots[n].First);
                if(_focused!=null)PartActions();
            }
            Story();
        }

        private void Expand(bool value,bool withOriginal=true)
        {
            if(value==_expanded||value&&!e.Ready)return;
            if(_focused!=null)Unfocus();
            e.PausePlayback();_expanded=value;_audition=null;StopPart();
            if(value)
            {
                _wasPlaying=false;_priorDrawer=_drawer.Visibility;
                _desk.Visibility=_drawer.Visibility=Visibility.Collapsed;
                _deck=Put(_middle,Matrix([-1,300]));
                Grid.SetColumnSpan(_deck,2);
                _deck.Background=ColorOf(0xF6F7F9);
                var viewer=Put(_deck,Matrix(rows:[-1,31,38]));
                viewer.Margin=new(12,8,12,8);
                _monitor=Put(viewer,new Grid{CornerRadius=new(11)});
                _seek=Put(viewer,new Slider{Minimum=0,Maximum=1,StepFrequency=.00001,IsThumbToolTipEnabled=false},0,1);
                _seek.ValueChanged+=(_,a)=>
                {
                    if(_sync||!e.Ready)return;
                    if(_audition==null)e.Seek((long)(e.Edit.Duration*a.NewValue));
                    else if(_playingPart is {} part)SeekPart((long)(part.In+(part.Out-part.In)*a.NewValue));
                };
                var controls=Put(viewer,Matrix([-1,0,-1]),0,2);
                _reading=Put(controls,ClockText("",12.5,BodyInk));
                var playback=Put(controls,Rail(5),1);
                playback.Children.Add(Glyph("previous",Ui("上一个镜头"),()=>SelectShot(_target-1)));
                playback.Children.Add(_run=Glyph("play",Ui("播放或暂停   Space"),Play,18,35,White,Text));
                playback.Children.Add(Glyph("next",Ui("下一个镜头"),()=>SelectShot(_target+1)));
                Put(controls,Labeled("folder",Ui("项目素材"),Ui("返回创作板"),()=>Drawer(true),108,30),2).HorizontalAlignment=HorizontalAlignment.Right;
                _side=Put(_deck,new Grid{Background=ColorOf(Raised),BorderBrush=ColorOf(Faint),BorderThickness=new(1,0,0,0)},1);
                if(withOriginal){ShowOriginal();ShowInspector();}
                InterfaceMotion.Page(_deck,1);
            }
            else
            {
                RestoreStage();_middle.Children.Remove(_deck);
                _deck=_monitor=_side=null;_seek=null;_reading=null;_run=null;
                _desk.Visibility=Visibility.Visible;_drawer.Visibility=_priorDrawer;
                e.ParkPreview(true);Queue(true);
            }
            Story();InterfaceMotion.Cue(_strip,172,12);
        }

        private void RestoreStage()
        {
            if(_stageHome==null)return;
            if(e._stage.Parent is Panel parent)parent.Children.Remove(e._stage);
            _stageHome.Children.Add(e._stage);_stageHome=null;e._stage.IsHitTestVisible=true;
        }

        private void ShowOriginal(bool rebuild=true)
        {
            if(_monitor==null)return;
            StopPart();
            _stageHome??=e._stage.Parent as Grid;
            if(e._stage.Parent is Panel parent)parent.Children.Remove(e._stage);
            _monitor.Children.Clear();_monitor.Children.Add(e._stage);e._stage.IsHitTestVisible=false;
            e.ParkPreview(false);
            if(rebuild&&e._loadedEdit!=e.Edit&&!e._opening){e.UpdateEditor();_=e.RebuildPreview();}
            else e.FitStage();
            Position();
        }

        internal void Position()
        {
            if(!_expanded||_audition!=null||!e.Ready)return;
            Transport(e._position,e.Edit.Duration,e.Playing||e._clock.IsRunning);
            if(Target is {} shot&&e._position>=shot.Start&&e._position<shot.End)return;
            if(e._position>=e.Edit.Duration||_shots.Length==0||!e._clock.IsRunning)return;
            int next=Array.FindIndex(_shots,s=>s.Start<=e._position&&s.End>e._position);
            if(next<0||next==_target)return;
            _target=next;
            if(_visibleShots.ContainsKey(next))
            {
                foreach(var (n,card) in _visibleShots)if(card is Grid grid)grid.BorderBrush=ColorOf(n==next?AccentBlue:Faint);
            }
            else Story();
            ShowInspector();
        }

        private (long,long) _timeReadout;
        private void Transport(long pos,long duration,bool playing)
        {
            if(_seek==null||_reading==null||_run==null)return;
            _sync=true;_seek.Value=duration>0?Math.Clamp((double)pos/duration,0,1):0;_sync=false;
            if(_timeReadout!=(pos/90000,duration/90000)||_reading.Text.Length==0)
            {
                _timeReadout=(pos/90000,duration/90000);
                _reading.Text=Stamp(pos)+" / "+Stamp(duration);
            }
            if(_wasPlaying!=playing)
            {
                _run.Content=Mark(playing?"pause":"play",18,White);_wasPlaying=playing;
            }
        }

        private void Audition(BoardPart? part)
        {
            if(!_expanded||_monitor==null||Busy)return;
            e.PausePlayback();StopPart();_audition=part;
            if(part==null)
            {
                ShowOriginal();if(Target is {} shot)e.Seek(shot.Start);
            }
            else
            {
                e.ParkPreview(true);RestoreStage();_monitor.Children.Clear();
                var surface=Put(_monitor,new Grid{CornerRadius=new(10),Background=ColorOf(0x11151D)});
                var label=Put(_monitor,Badge(Ui("试放中  ·  未采用")));
                label.HorizontalAlignment=HorizontalAlignment.Left;label.VerticalAlignment=VerticalAlignment.Top;label.Margin=new(12);
                var trial=Target is {} target?part with{Out=Math.Min(part.Out,part.In+target.Length)}:part;
                _=OpenPart(trial,surface,true);
            }
            ShowInspector();
        }

        private void ShowInspector()
        {
            if(_side==null||Target is not {} shot)return;
            var info=Info(shot);
            _side.Children.Clear();
            var body=Rail(7,true);body.Margin=new(16,11,16,16);
            Put(_side,new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var head=Matrix([-1,30]);body.Children.Add(head);
            Put(head,Copy(UiF($"镜头 {_target+1:00}"),17,Text,670));
            Put(head,Glyph("\uE711",Ui("收起故事板"),()=>Expand(false),14),1);
            body.Children.Add(Copy(Ui("备选画面"),13,Text,630));
            void Row(BoardPart? part)
            {
                bool selected=_audition==part;
                var item=Matrix([85,-1,53]);item.Padding=new(5,4,5,4);
                var cover=Put(item,Thumbnail(part?.Media??Source(shot),null,part?.In??e.Edit.Clips[shot.First].Start));
                cover.Height=48;cover.Width=85;
                Put(item,Copy(part?.Media.Title??Ui("原片"),12.5,Text,620),1).Margin=new(8,0,5,0);
                string title=part==null?Ui("使用中"):selected?Ui("试放中"):Ui("试放");
                Put(item,Copy(title,11.5,selected?AccentBlue:Sub,540),2);
                var btn=ActionKey(item,part?.Media.Title??Ui("原片"),()=>Audition(part),0,56,selected?Tint:null);
                btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                if(part!=null)btn.RightTapped+=(_,a)=>
                {
                    a.Handled=true;e.Menu(btn,[(Ui("移除备选"),()=>
                    {
                        if(_audition==part)Audition(null);
                        EditShot(shot,info with{Alternatives=info.Alternatives.Where(p=>p!=part).ToArray()});
                    })]);
                };
                body.Children.Add(btn);
            }
            Row(null);
            foreach(var part in info.Alternatives)Row(part);
            body.Children.Add(Line());
            if(_audition==null)
            {
                body.Children.Add(Labeled("plus",Ui("从创作板添加备选"),Ui("选段后存为此镜头备选"),()=>Drawer(true),0,32,AccentBlue,Tint));
                body.Children.Add(Word(Ui("编辑镜头说明"),Ui("编辑镜头说明"),()=>_=Rename(shot),0,fill:Well));
                body.Children.Add(Word(Ui("进入精剪"),Ui("进入精剪"),()=>_=Leave(),0,primary:true));
                return;
            }
            bool enough=_audition.Out-_audition.In>=shot.Length;
            body.Children.Add(Copy(Ui("带哪一版进入精剪？"),13.5,Text,645));
            var keep=new CheckBox{Content=Ui("保留原声和字幕"),IsChecked=_keep,FontSize=13};
            keep.Click+=(_,_)=>{_keep=keep.IsChecked==true;Audition(_audition);};
            body.Children.Add(keep);
            body.Children.Add(Copy(enough?Ui("仅影响当前版本")+"  ·  "+Stamp(shot.Length,true):Ui("备选过短，请重新选段"),11.5,enough?Sub:0xB5353C));
            var confirm=Word(Ui("采用备选并精剪"),Ui("使用所选画面，保持原时长"),async ()=>
            {
                if(_audition!=null&&await ApplyPart(_audition,true,_keep))await Leave();
            },0,primary:true,height:35);
            Enable(confirm,enough);body.Children.Add(confirm);
            body.Children.Add(Word(Ui("保留原片并精剪"),Ui("不替换当前镜头"),()=>{Audition(null);_=Leave();},0,height:34,fill:Well));
        }

        private async Task<bool> ResolveAudition(bool export)
        {
            if(_audition is not {} part||Target is not {} shot)return true;
            StopPart();
            var dialog=new ContentDialog{Title=export?Ui("用哪一版导出？"):Ui("带哪一版进入精剪？"),
                Content=Ui("当前画面还在试放。")+(_keep?Ui("采用时保留原声和字幕。"):Ui("采用时使用备选声音，清除此段字幕。")),
                PrimaryButtonText=Ui("采用备选"),SecondaryButtonText=Ui("保留原片"),CloseButtonText=Ui("取消"),
                IsPrimaryButtonEnabled=part.Out-part.In>=shot.Length,XamlRoot=Root.XamlRoot};
            e._dialog=true;
            ContentDialogResult result;
            try{result=await e.ShowSheet(dialog);}finally{e._dialog=false;}
            if(result==ContentDialogResult.None){Audition(part);return false;}
            if(result==ContentDialogResult.Secondary){Audition(null);return true;}
            return await ApplyPart(part,true,_keep);
        }
    }
}
