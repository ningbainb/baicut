using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private const int MarkerEdge=10;
    private IReadOnlyList<EditorMark> _marks=>_session?.Current.Markers.Items??[];
    private sealed record MarkerDrag(MarkerPosition Item,double X,bool Alt,bool Resize,bool Left)
    {
        public TimeSpan90? Draft;
        public Border? Shape;
    }
    private MarkerDrag? _markerDrag;

    private void MarkerChanged()
    {
        if(!Ready)return;
        // Marker-only snapshots share every media object with their predecessor.
        if(_loadedEdit!=null && ReferenceEquals(_loadedEdit.Clips,Edit.Clips))_loadedEdit=Edit;
        UpdateEditor();
    }

    private void SelectMark(MarkerPosition hit)=>FocusInterval(hit.Stamp,hit.End);

    private void FocusInterval(long stamp,long end)
    {
        if(!Ready || _take!=null)return;
        PausePlayback();
        if(end>stamp)
        {
            ClearGroup();
            _rangeAnchor=null;
            _workDuration=Edit.Duration;
            _inPoint=stamp;
            _outPoint=end;
            _rangeJumpUntil=0;
            SyncLoop();
            if(_tab==Inspector.Marks)DrawInspector();
            DrawTimeline();
        }
        Seek(stamp);FollowCursor(true);
    }

    private void DeleteMark(EditorMark? mark)
    {
        if(!Ready || Working || _take!=null)return;
        if(_session!.RemoveMarker(mark))MarkerChanged();
    }

    private void SaveMarker(EditorMark? mark,TimeSpan90 range,string? label)
    {
        if(!Ready || Working || _take!=null)return;
        if(_session!.EditMarker(mark,range.Start,range.End,label))
        {
            if(mark!=null && WorkRange is {} previous &&
               Edit.Map.Resolve(previous.Start) is {} p && p.SourceId==mark.SourceId &&
               p.Ticks==mark.Ticks && mark.Duration==previous.Length)
            {
                if(range.Length>0){_inPoint=range.Start;_outPoint=range.End;SyncLoop();}
                else ClearWork(false);
            }
            MarkerChanged();
        }
        else Notify(Ui("标记未改变。请检查起点是否已有标记。"));
    }

    private async Task NameMarker(TimeSpan90 bounds,EditorMark? mark=null)
    {
        if(_dialog || !Ready || _take!=null || Working)return;
        var state=Edit;
        mark??=VisibleMarks(bounds.Start,bounds.Start+1).FirstOrDefault(p=>p.Stamp==bounds.Start).Mark;
        _dialog=true;
        PausePlayback();
        try
        {
            var field=new TextBox{PlaceholderText=Ui("例如  ·  补录开场"),Text=mark?.Name??"",MaxLength=120,MinWidth=310};
            var panel=Rail(10,true);
            panel.Children.Add(Copy(Stamp(bounds.Start,true)+(bounds.Length>0?"  –  "+Stamp(bounds.End,true):""),12,Sub));
            panel.Children.Add(field);
            var box=new ContentDialog{XamlRoot=_root.XamlRoot,Title=bounds.Length>0?Ui("范围标记"):Ui("时间标记"),Content=panel,
                PrimaryButtonText=Ui("保存"),CloseButtonText=Ui("取消"),DefaultButton=ContentDialogButton.Primary};
            box.Opened+=(_,_)=>{field.Focus(FocusState.Programmatic);field.SelectAll();};
            if(await box.ShowAsync()==ContentDialogResult.Primary && Ready && ReferenceEquals(Edit,state))
                SaveMarker(mark,bounds,field.Text);
        }
        catch(Exception ex){Notify(Ui("未能编辑标记。")+ex.Message);}
        finally{_dialog=false;}
    }

    private void MarkerList(StackPanel column)
    {
        column.Children.Add(Word(Ui("添加时间标记"),Ui("在播放头处添加标记"),AddPoint,0,"\uE7C3",false,35,Paper));
        column.Children.Add(Word(Ui("检查长帧…"),Ui("检查播放头所在的连续主视频，定位较长的帧间隔"),()=>_=InspectLongFrames(),0,"\uE9D9",height:32,fill:Paper));
        if(WorkRange is {} work)
            column.Children.Add(Word(Ui("保存为范围标记"),Ui("保存入点、出点和名称"),()=>_=NameMarker(work),0,"\uE8D4",height:32,fill:Tint));
        column.Children.Add(Tip(Ui("按住 Alt 点击标记展开范围。拖动两端调整，双击改名。点范围可循环或导出。")));
        if(_marks.Count==0)return;
        var search=new TextBox{PlaceholderText=Ui("搜索标记"),Height=32};
        var list=Rail(6,true);
        column.Children.Add(search);column.Children.Add(list);
        void Page(int offset)
        {
            list.Children.Clear();
            string query=search.Text.Trim();
            const int page=32;
            int n=0;
            var hits=VisibleMarks().Where(h=>query.Length==0 || (h.Mark.Name??"").Contains(query,StringComparison.OrdinalIgnoreCase))
                .Skip(offset).Take(page+1);
            foreach(var hit in hits)
            {
                if(++n>page)break;
                var name=hit.Mark.Name??UiF($"标记 {offset+n}");
                var stamp=Stamp(hit.Stamp,true)+(hit.End>hit.Stamp?" – "+Stamp(hit.End,true):"");
                var item=Matrix([-1,29,29]);
                Put(item,Word(name,name+"  "+stamp,()=>SelectMark(hit),0,height:29),0);
                Put(item,Tool("\uE70F",Ui("重命名"),()=>_=NameMarker(new(hit.Stamp,hit.End),hit.Mark),12,26),1);
                Put(item,Tool("\uE711",Ui("移除标记"),()=>DeleteMark(hit.Mark),12,26),2);
                list.Children.Add(item);
                var clock=Copy(stamp,11,Sub);clock.Margin=new Thickness(9,-5,0,3);
                list.Children.Add(clock);
            }
            if(n==0)list.Children.Add(Copy(Ui("没有匹配的标记。"),11.5,Sub));
            var nav=Rail(4);
            if(offset>0)nav.Children.Add(Word(Ui("上一页"),Ui("上一页"),()=>Page(offset-page),70));
            if(n>page)nav.Children.Add(Word(Ui("下一页"),Ui("下一页"),()=>Page(offset+page),70));
            if(nav.Children.Count>0)list.Children.Add(nav);
        }
        search.TextChanged+=(_,_)=>Page(0);
        Page(0);
    }

    private MarkerPosition? HitMark(double x,double y)
    {
        if(y<3 || y>28 || _marks.Count==0)return null;
        MarkerPosition? best=null;
        double distance=double.MaxValue;
        foreach(var h in VisibleMarks(T(x-8),T(x+8)+1))
        {
            double a=X(h.Stamp),b=X(h.End);
            double d=Math.Min(Math.Abs(x-a),Math.Abs(x-b));
            if(d>=distance || d>7 && (x<a || x>b))continue;
            if(h.Stamp==h.End && y<13 && d>4)continue;
            best=h;distance=d;
        }
        return best;
    }

    private static Border MarkShape(bool point,string? title,double width)
    {
        var box=new Border{IsHitTestVisible=false,Width=point?7:Math.Max(4,width),Height=point?7:20,
            CornerRadius=new CornerRadius(point?2:4),Background=ColorOf(point?0xDA7A19u:0xFFE6BFu)};
        if(point)box.RenderTransform=new RotateTransform {Angle=45,CenterX=3.5,CenterY=3.5};
        else
        {
            box.BorderBrush=ColorOf(0xD4801D);box.BorderThickness=new Thickness(2,0,2,0);
            if(width>36)
            {
                var text=Copy(title??Ui("范围"),10.5,0x82450C,600);
                text.TextTrimming=TextTrimming.CharacterEllipsis;
                text.TextWrapping=TextWrapping.NoWrap;
                text.Margin=new Thickness(5,0,5,0);
                text.VerticalAlignment=VerticalAlignment.Center;
                box.Child=text;
            }
        }
        return box;
    }

    private void DrawMarkers(double low,double high)
    {
        double last=-100;
        foreach(var hit in VisibleMarks(T(low-10),T(high+10)+1))
        {
            bool point=hit.Stamp==hit.End;
            double x=Math.Max(low-10,X(hit.Stamp)),width=Math.Min(high+10,X(hit.End))-x;
            if(point && x-last<3)continue;
            last=x;
            Pin(_timeline,MarkShape(point,hit.Mark.Name,width),point?x-3.5:x,point?20:4);
        }
    }

    private bool BeginMarker(double x,double y)
    {
        if(Working || _take!=null || HitMark(x,y) is not {} hit)return false;
        bool alt=KeyIsDown(VirtualKey.Menu);
        double a=X(hit.Stamp),b=X(hit.End);
        double left=Math.Abs(x-a),right=Math.Abs(x-b);
        bool grip=hit.End>hit.Stamp && Math.Min(left,right)<=Math.Clamp((b-a)/4,2,7);
        _markerDrag=new(hit,x,alt,alt || grip,left<right);
        _edge=MarkerEdge;
        return true;
    }

    private void MoveMarker(double x)
    {
        if(_markerDrag is not {} drag || drag.Draft==null && Math.Abs(x-drag.X)<3)return;
        var hit=drag.Item;
        long span=hit.End-hit.Stamp;
        long shift=(long)Math.Round((x-drag.X)*Edit.Duration/Math.Max(1,_trackWidth));
        long origin=drag.Resize && !drag.Left?hit.End:hit.Stamp;
        long max=drag.Resize?Edit.Duration:Edit.Duration-Math.Max(1,span);
        long at=Snap(origin+shift,origin,drag.Resize?0:span,0,max);
        var source=_assets[Edit.Clips[Edit.Find(at)].SourceId];
        long step=(long)Math.Round(90000/Math.Clamp(source.Fps,1,240));
        if(_indicated==null)at=Math.Clamp((long)Math.Round(at/(double)step)*step,0,max);
        long other=drag.Left?hit.End:hit.Stamp;
        var range=drag.Resize?new TimeSpan90(Math.Min(at,other),Math.Max(at,other)):new(at,at+span);
        if(drag.Resize && range.Length<step/2)range=new(Math.Min(range.Start,Edit.Duration-1),Math.Min(range.Start,Edit.Duration-1));
        drag.Draft=range;
        double left=Math.Max(_scroll.HorizontalOffset-345,X(range.Start));
        double width=Math.Max(5,Math.Min(_scroll.HorizontalOffset+_scroll.ActualWidth+345,X(range.End))-left);
        drag.Shape??=Pin(_timeline,MarkShape(false,hit.Mark.Name,100),0,4);
        Canvas.SetZIndex(drag.Shape,7);
        drag.Shape.Width=width;
        drag.Shape.Opacity=.85;
        Canvas.SetLeft(drag.Shape,left);
    }

    private void FinishMarker(double x)
    {
        if(_markerDrag is not {} drag || !Ready){DismissGesture();return;}
        MoveMarker(x);
        DismissGesture();
        var hit=drag.Item;
        if(drag.Draft is {} range)SaveMarker(hit.Mark,range,hit.Mark.Name);
        else if(drag.Alt && hit.Stamp==hit.End)SaveMarker(hit.Mark,MarkerTrack.Expand(hit.Stamp,Edit.Duration),hit.Mark.Name);
        else SelectMark(hit);
    }
}
