using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private TimelineFragment? _fragment;
    private EditSession? _clipOwner;
    private long? _inPoint,_outPoint;
    private long _workDuration;
    private Button? _workButton;
    private Grid? _repeatSymbol;
    private long _rangeJumpUntil;
    private TimeSpan90? WorkRange=>Ready && _inPoint is long a && _outPoint is long b && a<b && b<=Edit.Duration
        ? new(a,b) : null;

    private void CheckTimelineScope()
    {
        if(_clipOwner!=_session)
        {
            _clipOwner=_session;
            _fragment=null;
            _clipboardClip=null;
            ClearWork(false);
        }
        else if(_session!=null && _workDuration!=Edit.Duration)ClearWork(false);
    }

    private void MarkWork(bool start,long at)
    {
        if(!Ready || _take!=null || _scrubPointer!=null)return;
        if(at<0 || at>Edit.Duration || (start?at==Edit.Duration:at==0))
        { Notify(start?Ui("入点需要早于片尾。"):Ui("出点需要晚于开头。"));return; }
        ClearGroup();
        _rangeAnchor=null;
        _workDuration=Edit.Duration;
        if(start)
        {
            _inPoint=at;
            if(_outPoint<=at)_outPoint=null;
        }
        else
        {
            _outPoint=at;
            if(_inPoint>=at)_inPoint=null;
        }
        SyncLoop();
        if(_tab==Inspector.Marks)DrawInspector();
        DrawTimeline();
        Notify(WorkRange is {} span ? UiF($"已选 {Stamp(span.Length,true)}   ·   Alt+X 导出区间") :
            start?Ui("已设入点，按 O 标记出点。"):Ui("已设出点，按 I 标记入点。"));
    }

    private void ClearWork(bool redraw=true)
    {
        _inPoint=_outPoint=null;
        _rangeJumpUntil=0;
        _workDuration=_session?.Current.Duration??0;
        SyncLoop();
        if(redraw && Ready){if(_tab==Inspector.Marks)DrawInspector();DrawTimeline();}
    }

    private void SyncLoop()
    {
        if(_player!=null)_player.IsLoopingEnabled=_loop && WorkRange==null && _take==null;
        if(_repeatSymbol!=null)
        {
            _repeatSymbol.Children[0].Visibility=_loop?Visibility.Collapsed:Visibility.Visible;
            _repeatSymbol.Children[1].Visibility=_loop?Visibility.Visible:Visibility.Collapsed;
        }
        if(_workButton!=null)_workButton.Background=ColorOf(_inPoint!=null || _outPoint!=null?Tint:Chrome);
    }

    private void ToggleRepeat()
    {
        _loop=!_loop;
        SyncLoop();
        if(_loop && WorkRange is {} span)
        {
            if(_position<span.Start || _position>=span.End)Seek(span.Start);
            Notify(Ui("循环播放所标区间"));
        }
    }

    private bool RepeatWork(long current,bool ended=false)
    {
        if(!_loop || _take!=null || WorkRange is not { } range || _player==null)return false;
        if(!ended && current>=range.Start && current<range.End){_rangeJumpUntil=0;return false;}
        if(!ended && Environment.TickCount64<_rangeJumpUntil)return true;
        _position=range.Start;
        _rangeJumpUntil=Environment.TickCount64+500;
        SetMediaPosition();
        if(ended)_player.Play();
        PositionUI();
        return true;
    }

    private void JumpMark(bool next)
    {
        if(!Ready)return;
        long best=next?long.MaxValue:long.MinValue;
        foreach(var (_,stamp,_) in VisibleMarks())
        {
            if(next && stamp>_position)best=Math.Min(best,stamp);
            if(!next && stamp<_position)best=Math.Max(best,stamp);
        }
        if(best is long.MaxValue or long.MinValue){Notify(next?Ui("后面没有标记了。"):Ui("前面没有标记了。"));return;}
        PausePlayback();Seek(best);FollowCursor(true);
    }

    private void DrawWork()
    {
        if(WorkRange is {} span)
        {
            double x=Math.Max(_lastViewport-350,X(span.Start));
            double width=Math.Min(_lastViewport+_scroll.ActualWidth+350,X(span.End))-x;
            if(width>0)Pin(_timeline,new Border {Height=26,Width=Math.Max(1,width),Background=ColorOf(Blue,22),
                BorderBrush=ColorOf(Blue,192),BorderThickness=new Thickness(0,0,0,2),IsHitTestVisible=false},x,2);
        }
        void Edge(long tick,bool left)
        {
            var chip=new Border{Width=14,Height=18,CornerRadius=new CornerRadius(3),
                Child=Copy(left?"I":"O",10,White,680),Background=ColorOf(Blue),IsHitTestVisible=false};
            ((TextBlock)chip.Child).HorizontalAlignment=HorizontalAlignment.Center;
            Pin(_timeline,chip,X(tick)+(left?-20:6),4);
            Pin(_timeline,new Border{Width=2,Height=10,Background=ColorOf(Blue),IsHitTestVisible=false},X(tick)-1,18);
        }
        if(_inPoint is {} a)Edge(a,true);
        if(_outPoint is {} b)Edge(b,false);
    }

    private IEnumerable<(string,Action)> RangeItems(long at)
    {
        yield return (UiF($"设置入点    {KeyLabel(KeyFor("in"))}"),()=>MarkWork(true,at));
        yield return (UiF($"设置出点    {KeyLabel(KeyFor("out"))}"),()=>MarkWork(false,at));
        if (_inPoint is {} a)yield return (Ui("跳至入点    ")+Stamp(a,true),()=>Seek(a));
        if (_outPoint is {} b)yield return (Ui("跳至出点    ")+Stamp(b,true),()=>Seek(b));
        if(WorkRange is {} range)
        {
            yield return (_loop?Ui("关闭循环    Ctrl+L"):Ui("循环播放区间    Ctrl+L"),ToggleRepeat);
            yield return (Ui("保存为范围标记…"),()=>_=NameMarker(range));
            yield return (Ui("导出区间    Alt+X"),()=>_=ExportDialog(true));
            yield return (Ui("复制区间    Ctrl+C"),()=>CopyWork(false));
            yield return (Ui("在后面复制一份    Ctrl+D"),()=>InsertFragment(_session!.CopyRange(range),range.End));
            yield return (Ui("剪切区间    Ctrl+X"),()=>CopyWork(true));
            yield return (Ui("删除区间并合拢    Shift+Delete"),DeleteWork);
        }
        if(_fragment!=null)yield return (Ui("粘贴到此处    Ctrl+V"),()=>InsertFragment(_fragment,at));
        if(_inPoint!=null || _outPoint!=null)yield return (Ui("清除入点和出点    Esc"),()=>ClearWork());
    }

    private bool CanWrite(bool main,bool captions)
    {
        if(!Ready || _scrubPointer!=null || _take!=null)return false;
        if((main && _clipLocked) || (_cueLocked && (captions || main && Edit.Dialogue.Cues.Count!=0)))
        { Notify(Ui("请先解锁受影响的画面轨或字幕轨。"));return false; }
        return true;
    }

    private void DeleteWork()
    {
        if(!CanWrite(true,false))return;
        if(WorkRange is not {} span){Notify(Ui("请先用 I 和 O 标出要移除的区间。"));return;}
        if(!_session!.DeleteRange(span)){Notify(Ui("至少保留一段画面。"));return;}
        _rangeAnchor=null;
        Changed(Math.Min(span.Start,Edit.Duration-1));
    }

    private void CopyWork(bool cut)
    {
        if(WorkRange is not {} range || cut && !CanWrite(true,false))return;
        var piece=_session!.CopyRange(range);
        if(cut && !_session.DeleteRange(range)){Notify(Ui("无法剪切整条时间线，已保留剪贴板。"));return;}
        _fragment=piece;_clipboardClip=null;
        if(cut)Changed(Math.Min(range.Start,Edit.Duration-1));
        Notify(cut?Ui("已剪切区间，可在播放头粘贴。"):Ui("已复制区间及其叠加轨、字幕和声音。"));
    }

    private void CopyTimeline(bool cut,bool primary=false)
    {
        if(!Ready || _take!=null || _scrubPointer!=null)return;
        if(!primary && !GroupActive && WorkRange!=null){CopyWork(cut);return;}
        var selection=new TimelineSelection();
        if(!primary && GroupActive)selection=_group;
        else if(!primary && _rangeAnchor==null && _tab==Inspector.Captions)
        {
            var cue=Edit.Dialogue.At(_position)??Edit.Dialogue.Cues.FirstOrDefault(c=>c.Id==_cueId);
            if(cue==null){Notify(Ui("请先选中要操作的字幕。"));return;}
            selection.Captions.Add(cue.Id);
        }
        else if(!primary && _rangeAnchor==null && _tab is Inspector.Layers or Inspector.Motion)
        {
            if(_chosenLayer is not {} layer || !Edit.Layers.Any(x=>x.Id==layer))
            {Notify(Ui("请先选中要操作的图层。"));return;}
            selection.Layers.Add(layer);
        }
        else
        {
            var (a,b)=SelectedRange();
            if(!cut && a==b)
            {
                _clipboardClip=Edit.Clips[a];_fragment=null;
                _copiedLayout=ClipLayout.From(Edit.Look.ForClip(_clipboardClip));
                long start=Edit.At(a),end=start+_clipboardClip.Length;
                _copiedCamera=Edit.Layers.Where(l=>l.Kind==LayerType.Video&&l.Start<end&&l.Start+l.Length>start)
                    .OrderByDescending(l=>l.Id==_chosenLayer).ThenByDescending(l=>l.Portrait!=null).FirstOrDefault();
                Notify(Ui("已复制选中片段。"));return;
            }
            for(int i=a;i<=b;i++)selection.Primary.Add(Edit.Clips[i].Id);
        }
        if(selection.Bounds(Edit) is not {} span)return;
        int count=selection.Count;
        if(cut)
        {
            if(!CanWrite(selection.Primary.Count>0,selection.Captions.Count>0))return;
            if(!_session!.CutSelection(selection,ref _fragment))
            { Notify(Ui("无法完整剪切，已保留时间线和剪贴板。"));return; }
            _rangeAnchor=null;
            _clipboardClip=null;
            Changed(Math.Min(span.Start,Edit.Duration-1));
        }
        else
        {
            var part=_session!.CopySelection(selection);
            if(part==null)return;
            _fragment=part;_clipboardClip=null;
        }
        Notify(UiF($"已{(cut?Ui("剪切"):Ui("复制"))} {count} 项   ·   Ctrl+V 在播放头粘贴"));
    }

    private void InsertFragment(TimelineFragment part,long at)
    {
        if(!CanWrite(part.HasMain,part.HasCaptions))return;
        if(!_session!.Paste(part,at))
        { Notify(Ui("未能粘贴。请检查剩余时长、字幕重叠和素材来源。"));return; }
        _rangeAnchor=null;_chosenLayer=null;_cueId=null;
        ClearWork(false);
        Changed(at);
        Notify(UiF($"已粘贴 {part.Count} 项   ·   Ctrl+Z 撤销"));
    }

    private void DuplicateTimeline()
    {
        if(!Ready)return;
        if(GroupActive && _group.Bounds(Edit) is {} span && _session!.CopySelection(_group) is {} group)
            InsertFragment(group,span.End);
        else if(WorkRange is {} range)InsertFragment(_session!.CopyRange(range),range.End);
        else Change(EditOp.Duplicate);
    }
}
