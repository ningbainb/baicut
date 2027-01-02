using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private const int BoxEdge=8, GroupEdge=9;
    private readonly TimelineSelection _group=new();
    private EditSnapshot? _groupState;
    private readonly Canvas _selectionPlane=new(){IsHitTestVisible=false};
    private readonly TranslateTransform _offsetSelection=new();
    private Border? _rubberBand,_dropGuide;
    private Point _anchorPoint;
    private bool _additive;
    private long _groupDelta;
    private TimeSpan90 _groupSpan;
    private Guid? _liftCut;
    private long _liftOffset;

    private readonly record struct Part(HashSet<Guid> Selection,Guid Id,long Start,long End,double Y,double Height);
    private bool GroupActive=>_group.Count>0 && Ready && _groupState==Edit;

    // Intersect only the requested rows and time range. The motion lane can
    // replace the dialogue lane, so hidden cues never join a marquee.
    private IEnumerable<Part> Parts(double x1,double x2,double y1,double y2)
    {
        if(x2<Lead || x1>=Lead+_trackWidth)return [];
        long low=T(x1),high=Math.Min(Edit.Duration,Math.Max(T(x2)+1,low+1));
        return InRange(low,high,y1,y2);
    }

    private IEnumerable<Part> InRange(long low,long high,double y1,double y2)
    {
        if(y1<60 && y2>=31)
        {
            if(ShowMotionLane)
            {
                foreach(var item in Edit.Layers)
                    if(item.Card!=null && item.Start<high && item.Start+item.Length>low)
                        yield return new(_group.Layers,item.Id,item.Start,item.Start+item.Length,32,26);
            }
            else if(!_cueLocked)
            {
                var list=Edit.Dialogue.Cues;
                for(int i=Math.Max(0,Edit.Dialogue.Next(low)-1);i<list.Count && list[i].Start<high;i++)
                {
                    var cue=list[i];
                    if(cue.End>low)yield return new(_group.Captions,cue.Id,cue.Start,cue.End,32,26);
                }
            }
        }
        if(!_clipLocked && y1<128 && y2>=62)
            for(int i=Edit.Find(low);i<Edit.Clips.Count && Edit.At(i)<high;i++)
                yield return new(_group.Primary,Edit.Clips[i].Id,Edit.At(i),Edit.At(i)+Edit.Clips[i].Length,62,65);
        if(_hideOverlay || !_attachLanes || y2<LaneTop)yield break;
        int last=Math.Min(_overlayRows.Count-1,(int)((y2-LaneTop)/LaneStep));
        for(int r=Math.Max(0,(int)((y1-LaneTop)/LaneStep));r<=last;r++)
        {
            double y=LaneTop+LaneStep*r+2;
            if(y1>y+22 || y2<y)continue;
            var lane=_overlayRows[r];
            for(int j=lane.FirstVisible(low);j<lane.Items.Count && lane.Items[j].Start<high;j++)
            {
                var item=lane.Items[j];
                yield return new(_group.Layers,item.Id,item.Start,item.Start+item.Length,y,22);
            }
        }
    }

    private void ClearGroup()
    {
        _group.Clear();_groupState=null;
        _selectionPlane.Children.Clear();
        _offsetSelection.X=0;
    }

    private void DrawGroup()
    {
        if(!GroupActive){ClearGroup();return;}
        _selectionPlane.Children.Clear();
        _offsetSelection.X=0;
        _selectionPlane.RenderTransform=_offsetSelection;
        var geometry=new GeometryGroup{FillRule=FillRule.Nonzero};
        var halo=new GeometryGroup{FillRule=FillRule.Nonzero};
        double left=_scroll.HorizontalOffset,top=_scroll.VerticalOffset;
        double origin=Math.Max(0,left-345),limit=left+Math.Max(200,_scroll.ActualWidth)+345;
        Canvas.SetLeft(_selectionPlane,origin);
        Rect? previous=null;
        void Flush()
        {
            if(previous is not { } rect)return;
            // A WinUI geometry has one parent. The contrast stroke needs
            // its own shape even though its coordinates are identical.
            geometry.Children.Add(new RectangleGeometry{Rect=rect});
            halo.Children.Add(new RectangleGeometry{Rect=rect});
        }
        foreach(var part in Parts(left-345,left+Math.Max(200,_scroll.ActualWidth)+345,
            top-130,top+Math.Max(180,_scroll.ActualHeight)+160))
        {
            if(!part.Selection.Contains(part.Id))continue;
            double x=Math.Max(0,X(part.Start)-origin),end=Math.Min(limit,X(part.End))-origin;
            if(previous is { } old && old.Y==part.Y && Math.Abs(x-old.Right)<1 && end-x<5)
            {
                previous=new Rect(old.X,old.Y,Math.Max(2,end-old.X),old.Height);continue;
            }
            Flush();
            previous=new Rect(x,part.Y,Math.Max(2,end-x-1),part.Height);
        }
        Flush();
        _selectionPlane.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data=halo,Stroke=ColorOf(White,220),StrokeThickness=4,IsHitTestVisible=false
        });
        _selectionPlane.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data=geometry,Stroke=ColorOf(Blue),Fill=ColorOf(Blue,48),StrokeThickness=2,IsHitTestVisible=false
        });
    }

    private void SetSelectionTool(int mode)
    {
        if(_scrubPointer!=null)return;
        _pointerMode=mode;
        if(mode!=3)ClearGroup();
        Modes(); HighlightSelection();
        if(mode==3)Notify(Ui("拖框跨轨选择，拖动选中项整组移动。Ctrl 单击可增减，Esc 退出。"));
    }

    private bool StartGroup(Point p)
    {
        if(_pointerMode is 1 or 2 || KeyIsDown(VirtualKey.Menu) || p.Y<30)return false;
        _additive=KeyIsDown(VirtualKey.Control);
        _anchorPoint=p;
        _groupDelta=0;
        if(!_additive && GroupActive && Parts(p.X,p.X,p.Y,p.Y).Any(item=>item.Selection.Contains(item.Id)) &&
            _group.Bounds(Edit) is { } range)
        {
            _groupSpan=range;
            _edge=GroupEdge;
            return true;
        }
        if(!_additive && _pointerMode!=3)return false;
        if(!_additive || _groupState!=Edit)ClearGroup();
        _groupState=Edit;
        _edge=BoxEdge;
        _rubberBand=Pin(_timeline,new Border
        {
            BorderBrush=ColorOf(Blue),BorderThickness=new Thickness(1),Background=ColorOf(Blue,32),
            CornerRadius=new CornerRadius(3),IsHitTestVisible=false
        },p.X,p.Y);
        return true;
    }

    private void DragGroup(Point p,int edge)
    {
        if(edge==BoxEdge && _rubberBand!=null)
        {
            double first=Math.Max(_scroll.HorizontalOffset-1,Math.Min(_anchorPoint.X,p.X));
            double last=Math.Min(_scroll.HorizontalOffset+_scroll.ActualWidth+1,Math.Max(_anchorPoint.X,p.X));
            Canvas.SetLeft(_rubberBand,first);
            Canvas.SetTop(_rubberBand,Math.Min(_anchorPoint.Y,p.Y));
            Canvas.SetZIndex(_rubberBand,7);
            _rubberBand.Width=Math.Max(1,last-first);
            _rubberBand.Height=Math.Max(1,Math.Abs(p.Y-_anchorPoint.Y));
        }
        else if(edge==GroupEdge && GroupActive)
        {
            long delta=T(p.X)-T(_anchorPoint.X);
            long raw=Math.Clamp(_groupSpan.Start+delta,0,Edit.Duration);
            _groupDelta=Math.Abs(p.X-_anchorPoint.X)<3 ? 0 :
                Snap(raw,_groupSpan.Start,_groupSpan.End-_groupSpan.Start)-_groupSpan.Start;
            _offsetSelection.X=X(_groupDelta)-Lead;
        }
    }

    private void FinishGroup(Point p,int edge)
    {
        DragGroup(p,edge);
        DismissGesture();
        if(!Ready || _groupState!=Edit){ClearGroup();return;}
        if(edge==BoxEdge)
        {
            var parts=Parts(Math.Min(p.X,_anchorPoint.X),Math.Max(p.X,_anchorPoint.X),
                Math.Min(p.Y,_anchorPoint.Y),Math.Max(p.Y,_anchorPoint.Y));
            bool toggle=_additive && Math.Abs(p.X-_anchorPoint.X)<3 && Math.Abs(p.Y-_anchorPoint.Y)<3;
            foreach(var part in parts)
                if(!part.Selection.Add(part.Id) && toggle)part.Selection.Remove(part.Id);
            _rangeAnchor=null;
            HighlightSelection();
        }
        else if(_groupDelta!=0)
        {
            if(!GroupEditable(false))return;
            if(!_session!.MoveSelection(_group,_groupDelta))
            {
                Notify(Ui("未移动。请检查字幕是否重叠，或片段是否超出时间线。"));
                return;
            }
            _groupState=Edit;
            Changed(_groupSpan.Start+_groupDelta);
        }
        if(GroupActive)Notify(UiF($"已选 {_group.Count} 项   ·   拖动整组移动，Esc 取消选择"));
    }

    private bool GroupEditable(bool delete)
    {
        if(!GroupActive)return false;
        if(_group.Primary.Count!=0 && _clipLocked || _cueLocked &&
            (_group.Captions.Count!=0 || delete && _group.Primary.Count!=0 && Edit.Dialogue.Cues.Count!=0))
        {Notify(Ui("所选内容中有锁定的轨道。"));return false;}
        return true;
    }

    private void DeleteGroup()
    {
        if(!GroupEditable(true))return;
        int count=_group.Count;
        if(!_session!.DeleteSelection(_group)){Notify(Ui("请至少保留一个主轨片段。"));return;}
        Changed(Math.Min(_position,Edit.Duration-1));
        Notify(UiF($"已删除 {count} 项   ·   Ctrl+Z 撤销"));
    }

    private void DismissGesture()
    {
        if(_markerDrag?.Shape!=null)_timeline.Children.Remove(_markerDrag.Shape);
        _markerDrag=null;
        ReturnLift();
        _dragModel=null;
        _pendingDrag=_dragStarted=_knobHeld=false;
        _edgeDirection=0;_dragClock=0;_pickup=-1;
        EndSnap();
        if(_rubberBand!=null)_timeline.Children.Remove(_rubberBand);
        if(_dropGuide!=null)_timeline.Children.Remove(_dropGuide);
        _rubberBand=_dropGuide=null;
        _offsetSelection.X=0;
        _liftCut=null;
    }

    private void ShowTransfer(Point p,bool insert)
    {
        EndSnap();
        if(_dropGuide==null)
        {
            _dropGuide=Pin(_timeline,new Border
            {
                Background=ColorOf(Blue,242),CornerRadius=new CornerRadius(6),Padding=new Thickness(10,4,10,4),
                Child=Copy(insert?Ui("松开插入主轨"):Ui("松开移到画中画"),12,White,600),IsHitTestVisible=false
            },p.X,p.Y);
        }
        Canvas.SetZIndex(_dropGuide,8);
        _dropGuide.Visibility=Visibility.Visible;
        double left=_scroll.HorizontalOffset;
        Canvas.SetLeft(_dropGuide,Math.Clamp(p.X+8,left,Math.Max(left,left+_scroll.ActualWidth-140)));
        Canvas.SetTop(_dropGuide,insert?81:Math.Min(p.Y-23,Math.Max(123,_timeline.Height-30)));
    }
}
