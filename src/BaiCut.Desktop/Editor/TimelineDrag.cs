using System.Diagnostics;
using System.Numerics;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private Point _pressView,_nextView;
    private EditSnapshot? _dragModel;
    private long _pressTick,_dragClock;
    private bool _pendingDrag,_dragStarted,_knobHeld;
    private double _edgeDirection;
    private int _pickup=-1,_slot=-1;
    private Border? _insertion,_dragBadge;

    private void ArmDrag(Point viewport,long tick)
    {
        _dragModel=Edit;
        _pressView=_nextView=viewport;
        _pressTick=tick;_handOffset=_scroll.HorizontalOffset;
        _pendingDrag=_dragStarted=_knobHeld=false;
        _pickup=_slot=-1;
        _dragClock=0;_edgeDirection=0;
    }

    private void SampleDrag(Point viewport,bool release=false)
    {
        if(_scrubPointer==null || !Ready || !ReferenceEquals(_dragModel,Edit))return;
        if(!_dragStarted && Math.Abs(viewport.X-_pressView.X)<1 && Math.Abs(viewport.Y-_pressView.Y)<1)return;
        _dragStarted=true;
        _pendingDrag=_pendingDrag || viewport!=_nextView;
        _nextView=viewport;
        if(release)
        {
            _edgeDirection=0;
            if(_pendingDrag)FlushDrag();
            return;
        }
        _edgeDirection=_edge==4?0:TimelineViewport.EdgeSpeed(viewport.X,_scroll.ActualWidth);
        if(_edgeDirection==0)_dragClock=0;
        QueueTimelineFrame();
    }

    private void FlushDrag()
    {
        if(!Ready || !ReferenceEquals(_dragModel,Edit) || _scrubPointer==null)return;
        if(!_pendingDrag && _edgeDirection==0)return;
        _pendingDrag=false;
        if(_edge==4)
        {
            PanTimeline(_handOffset+_handX-_nextView.X);
            SuspendFollow();
            return;
        }
        double left=_scroll.HorizontalOffset;
        if(_edgeDirection!=0)
        {
            long now=Stopwatch.GetTimestamp();
            double dt=_dragClock==0 ? 1d/90 : Math.Min(.04,Stopwatch.GetElapsedTime(_dragClock,now).TotalSeconds);
            _dragClock=now;
            double next=Math.Clamp(left+_edgeDirection*dt,0,Axis.End);
            if(Math.Abs(next-left)>=.25)
            {
                left=next;
                PanTimeline(left);
                QueueTimelineFrame();
            }
            else _edgeDirection=0;
        }
        UpdateDrag(new Point(left+_nextView.X,_scroll.VerticalOffset+_nextView.Y));
    }

    private void CancelTimelineDrag()
    {
        if(_scrubPointer==null)return;
        int edge=_edge;
        _scrubPointer=null;
        DismissGesture();
        _dragLayer=_dragPreview=null;
        _movingCue=null;_movingSpatial=null;_hintSnapshot=null;
        _edge=0;
        _timeline.ReleasePointerCaptures();
        if(_trimMask!=null)_trimMask.Visibility=Visibility.Collapsed;
        if(_closed)return;
        if(_projecting || _stripPending || edge is 3 or -3 or 5 or 6 or 7)DrawTimeline();
        if(TracksPlayhead(edge) && Ready && !_opening){_seekSerial++;SendSeek();}
    }

    private static bool TracksPlayhead(int edge)=>edge is 0 or -1 or 1 or -3 or 3;

    // Retain the grab point within the playhead cap or handle. Clicking a
    // handle a few pixels off centre must not trim that many pixels at once.
    private long HandleTime(double x)
    {
        long tick=T(x);
        long origin=_edge switch
        {
            0 when _knobHeld=>_snapPlayhead,
            -1=>Edit.At(_session!.Selected),
            1=>Edit.At(_session!.Selected)+_session.Selection.Length,
            -3 when _movingCue!=null=>_movingCue.Start,
            3 when _movingCue!=null=>_movingCue.End,
            5 when _dragPart!=0 && _dragLayer is {} item=>item.Start+(_dragPart<0?0:item.Length),
            6 when _dragPart!=0 && !_splitHint=>_dragPart<0?KeyWindows()[_hintIndex].Start:KeyWindows()[_hintIndex].End,
            7 when _dragPart!=0 && _movingSpatial is {} shot=>shot.At+(_dragPart<0?
                Math.Max(shot.Clip.Start,shot.Shot.Start):Math.Min(shot.Clip.Start+shot.Clip.Length,shot.Shot.End)),
            _=>_pressTick
        };
        return Math.Clamp(tick+origin-_pressTick,0,Edit.Duration);
    }

    private void BoundDragFace(Border face,long from,long to)
    {
        double left=Math.Max(_scroll.HorizontalOffset-345,X(from));
        double right=Math.Min(_scroll.HorizontalOffset+_scroll.ActualWidth+345,X(to));
        face.Width=Math.Max(1,right-left-1);
        Canvas.SetLeft(face,left);
        Canvas.SetZIndex(face,5);
    }

    private void DragReadout(long at,double y,string label)
    {
        if(_dragBadge==null)
        {
            _dragBadge=Pin(_timeline,Badge(label),0,0);
            Canvas.SetZIndex(_dragBadge,9);
            InterfaceMotion.Cue(_dragBadge,120,4);
        }
        var text=(TextBlock)_dragBadge.Child;
        if(text.Text!=label)text.Text=label;
        _dragBadge.Visibility=Visibility.Visible;
        var left=_scroll.HorizontalOffset;
        Canvas.SetLeft(_dragBadge,Math.Clamp(X(at)+7,left+3,Math.Max(left+3,left+_scroll.ActualWidth-148)));
        Canvas.SetTop(_dragBadge,Math.Max(_scroll.VerticalOffset,y-25));
    }

    private void LiftClip(Point point)
    {
        if(_slot<0)EndSnap();
        long start=Edit.At(_pickup);
        var clip=Edit.Clips[_pickup];
        long proposed=Snap(start+T(point.X)-_pressTick,start,clip.Length);
        var next=TimelineViewport.Slot(Edit,_pickup,proposed);
        if(_slot!=next.Index)
        {
            _slot=next.Index;
            double width=clip.Length*_trackWidth/Edit.Duration;
            foreach(var (index,face) in _stripFaces)
            {
                if(index==_pickup)continue;
                double shift=index>_pickup && index<=_slot ? -width : index<_pickup && index>=_slot ? width : 0;
                if(Math.Abs(face.Translation.X-shift)>.01)
                    InterfaceMotion.Follow(face,shift,true,horizontal:true);
            }
        }
        if(_stripFaces.TryGetValue(_pickup,out var moving))
        {
            Canvas.SetZIndex(moving,5);
            moving.Opacity=.92;
            moving.Translation=new Vector3((float)(X(proposed)-X(start)),InterfaceMotion.Allowed?-5:0,0);
        }
        if(_insertion==null)
        {
            _insertion=Pin(_timeline,Tile(AccentBlue,1.5),0,60);
            _insertion.Width=3;_insertion.Height=69;_insertion.IsHitTestVisible=false;
            var cap=Tile(AccentBlue,1);cap.Width=10;cap.Height=4;
            cap.Margin=new(-4,0,-4,0);cap.VerticalAlignment=VerticalAlignment.Top;
            _insertion.Child=cap;
            Canvas.SetZIndex(_insertion,7);
        }
        Canvas.SetLeft(_insertion,X(next.Time)-1);
        if(_slot==_pickup)DragReadout(next.Time,62,Stamp(next.Time,true));
        else
        {
            var name=Edit.Dialogue.At(Edit.At(_slot))?.Text??Edit.Clips[_slot].Caption?.Value;
            if(string.IsNullOrWhiteSpace(name))name=UiF($"第 {_slot+1} 段");
            if(name.Length>10)name=name[..(char.IsHighSurrogate(name[8])?8:9)]+"…";
            DragReadout(next.Time,62,_slot>_pickup?UiF($"放在「{name}」后"):UiF($"放在「{name}」前"));
        }
    }

    private void ReturnLift()
    {
        if(_slot>=0)
        {
            foreach(var (index,face) in _stripFaces)
            {
                face.TranslationTransition=null;
                face.Translation=Vector3.Zero;
                if(index==_pickup){Canvas.SetZIndex(face,0);face.Opacity=1;}
            }
        }
        _slot=-1;
        if(_insertion!=null)_timeline.Children.Remove(_insertion);
        _insertion=null;
        if(_dragBadge!=null)_timeline.Children.Remove(_dragBadge);
        _dragBadge=null;
    }
}
