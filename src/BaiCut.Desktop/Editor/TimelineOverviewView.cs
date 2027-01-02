using BaiCut.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MapPart=BaiCut.Core.TimelineOverview.Part;
using Windows.System;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed class OverviewTrack:Grid
    {
        private InputSystemCursor? _resize,_pan,_arrow;
        internal void Indicate(MapPart part)
        {
            var cursor=part switch
            {
                MapPart.Left or MapPart.Right=>_resize??=InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast),
                MapPart.Body or MapPart.Outside=>_pan??=InputSystemCursor.Create(InputSystemCursorShape.Hand),
                _=>_arrow??=InputSystemCursor.Create(InputSystemCursorShape.Arrow)
            };
            if(ProtectedCursor!=cursor)ProtectedCursor=cursor;
        }
    }

    // The overview is independent of zoom and of playback. Only the thumb
    // and the playhead move. A single small bitmap holds all five lanes.
    private readonly TimelineRaster _mapRaster=new();
    private readonly Image _mapInk=new(){Stretch=Stretch.Fill,IsHitTestVisible=false};
    private readonly Grid _mapGrips=new(){IsHitTestVisible=false};
    private readonly Border _shadeLeft=new(){IsHitTestVisible=false},_shadeRight=new(){IsHitTestVisible=false};
    private readonly TextBlock _mapScale=ClockText("1×",10.5,Sub);
    private EditSnapshot? _mapModel;
    private uint? _mapPointer;
    private MapPart _mapMode;
    private TimelineOverview _grabMap;
    private double _mapPress,_mapFactor,_mapLeft=double.NaN;
    private double? _pendingMap;
    private bool _mapHot,_mapResume;
    private bool ScrubbingMap=>_mapPointer!=null && _mapMode==MapPart.Seek;

    private void AttachOverview()
    {
        var title=Ui("全览 · 拖两端缩放，拖中间平移，Alt 拖动定位，双击显示全部");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_mapBar,title);
        ToolTipService.SetToolTip(_mapBar,title);
        _mapBar.CornerRadius=new CornerRadius(3);
        _mapBar.Children.Add(_mapInk);
        _mapBar.Children.Add(_shadeLeft);
        _mapBar.Children.Add(_shadeRight);
        _shadeLeft.Background=_shadeRight.Background=ColorOf(Text,19);
        _mapBar.Children.Add(_mapViewport);
        _mapViewport.Child=_mapGrips;
        foreach(var side in new[]{HorizontalAlignment.Left,HorizontalAlignment.Right})
        {
            var grip=Tile(Sub,2);
            grip.HorizontalAlignment=side;grip.Width=7;grip.Opacity=.65;
            var line=Tile(White,1);
            line.Width=1.5;line.Height=7;grip.Child=line;
            _mapGrips.Children.Add(grip);
        }
        _mapBar.Children.Add(_mapHead);
        _mapHead.Width=1.5;_mapHead.HorizontalAlignment=HorizontalAlignment.Left;
        _mapHead.IsHitTestVisible=false;
        _mapBar.SizeChanged+=(_,e)=>{
            _mapBar.Clip=new RectangleGeometry{Rect=new(0,0,e.NewSize.Width,e.NewSize.Height)};
            _mapLeft=double.NaN;
            DrawOverview();
            MapPosition();
        };
        _mapBar.PointerEntered+=(_,_)=>{_mapHot=true;MapAppearance();};
        _mapBar.PointerExited+=(_,_)=>{_mapHot=false;MapAppearance();};
        _mapBar.PointerPressed+=BeginMap;
        _mapBar.PointerMoved+=(_,e)=>{
            if(_mapPointer==null && Ready)
            {
                var hit=TimelineOverview.From(Axis,_mapBar.ActualWidth).Hit(
                    e.GetCurrentPoint(_mapBar).Position.X,KeyIsDown(VirtualKey.Menu));
                _mapBar.Indicate(hit);
            }
            if(e.Pointer.PointerId!=_mapPointer)return;
            _pendingMap=e.GetCurrentPoint(_mapBar).Position.X;
            QueueTimelineFrame();e.Handled=true;
        };
        _mapBar.PointerReleased+=(_,e)=>{
            if(e.Pointer.PointerId!=_mapPointer)return;
            _pendingMap=e.GetCurrentPoint(_mapBar).Position.X;
            FinishMap();e.Handled=true;
        };
        _mapBar.PointerCaptureLost+=(_,e)=>{if(_mapPointer==e.Pointer.PointerId)FinishMap();};
        _mapBar.PointerCanceled+=(_,e)=>{if(_mapPointer==e.Pointer.PointerId)FinishMap();};
        _mapBar.DoubleTapped+=(_,e)=>{FinishMap();QueueZoom(1);e.Handled=true;};
        MapAppearance();
    }

    private void MapAppearance()
    {
        bool down=_mapPointer!=null;
        _mapBar.Background=ColorOf(Text,_mapHot?(byte)17:(byte)9);
        _mapViewport.BorderBrush=ColorOf(Text,down?(byte)133:_mapHot?(byte)108:(byte)89);
        _mapViewport.Background=ColorOf(Text,down?(byte)13:_mapHot?(byte)6:(byte)0);
        _mapGrips.Opacity=_mapHot || down?1:_scaleFactor>1?.72:0;
    }

    private void DrawOverview()
    {
        if(_closed)return;
        if(_session==null){ResetOverview();return;}
        int width=Math.Clamp((int)Math.Ceiling(_mapBar.ActualWidth),1,8192);
        if(ReferenceEquals(_mapModel,Edit) && _mapRaster.Width==width)return;
        if(_mapPointer!=null && !ReferenceEquals(_mapModel,Edit))FinishMap(false);
        var state=_mapModel=Edit;
        _mapRaster.Begin(width,15);
        double unit=(double)width/state.Duration;
        void Stripe(long from,long to,int y,uint tone)
        {
            int x=(int)Math.Floor(from*unit);
            int right=(int)Math.Ceiling(to*unit)-(y==5?2:1);
            _mapRaster.Fill(x,Math.Max(x+1,right),y,y==5?4:2,0xFF000000|tone);
        }
        foreach(var cue in state.Dialogue.Cues)Stripe(cue.Start,cue.End,1,0xB69059);
        foreach(var layer in state.Layers)
            Stripe(layer.Start,layer.Start+layer.Length,layer.Kind is LayerType.Video or LayerType.Photo or LayerType.Motion?3:12,LayerPaint(layer.Kind));
        for(int i=0;i<state.Clips.Count;i++)
        {
            long start=state.At(i);
            var clip=state.Clips[i];
            Stripe(start,start+clip.Length,5,0x5273AB);
            void Effect(long a,long b)
            {
                long first=Math.Max(clip.Start,a),last=Math.Min(clip.Start+clip.Length,b);
                if(first<last)Stripe(start+first-clip.Start,start+last-clip.Start,10,0x9861D2);
            }
            if(clip.Spatial!=null)foreach(var shot in clip.Spatial)Effect(shot.Start,shot.End);
            if(clip.Pointer?.Moves!=null)foreach(var zoom in clip.Pointer.Moves)Effect(zoom.Start,zoom.End);
            if(clip.Regions!=null)foreach(var mask in clip.Regions)Effect(mask.Start,mask.End);
        }
        _mapRaster.Commit();
        _mapInk.Source=_mapRaster.Bitmap;
        _mapInk.Opacity=.5;
    }

    private void BeginMap(object sender,PointerRoutedEventArgs e)
    {
        if(!Ready || _scrubPointer!=null || _mapPointer!=null)return;
        var sample=e.GetCurrentPoint(_mapBar);
        if(!sample.Properties.IsLeftButtonPressed)return;
        SettleView();
        if(!_mapBar.CapturePointer(e.Pointer))return;
        _mapPointer=e.Pointer.PointerId;
        _grabMap=TimelineOverview.From(Axis,_mapBar.ActualWidth);
        _mapPress=sample.Position.X;
        _mapMode=_grabMap.Hit(_mapPress,KeyIsDown(VirtualKey.Menu));
        _mapBar.Indicate(_mapMode);
        _mapResume=ScrubbingMap && Playing;
        if(ScrubbingMap)PausePlayback();
        else if(_mapMode==MapPart.Outside)
        {
            _grabMap=_grabMap with{Start=_grabMap.Center(_mapPress)};
            _mapMode=MapPart.Body;
        }
        SuspendFollow();
        MapAppearance();
        _pendingMap=_mapPress;
        FlushMap();e.Handled=true;
    }

    private void FlushMap()
    {
        if(_pendingMap is not double x || _mapPointer==null)return;
        _pendingMap=null;
        if(!Ready || !ReferenceEquals(Edit,_mapModel))return;
        double delta=x-_mapPress;
        if(_mapMode is MapPart.Left or MapPart.Right)
        {
            var (start,scale)=_grabMap.Resize(_mapMode,delta);
            ApplyZoom(scale,null,start);
        }
        else if(_mapMode==MapPart.Body)PanTimeline(_grabMap.Pan(delta)*_trackWidth);
        else if(ScrubbingMap)
        {
            long wanted=TimelineViewport.Time(x,_grabMap.Width,Edit.Duration);
            if(_position!=wanted)Seek(wanted);
            PanTimeline(_grabMap.Center(x)*_trackWidth);
        }
    }

    private void FinishMap(bool commit=true)
    {
        if(_mapPointer==null)return;
        bool scrub=ScrubbingMap;
        if(commit)FlushMap();
        _mapPointer=null;_pendingMap=null;
        _mapBar.ReleasePointerCaptures();
        if(_closed)return;
        MapAppearance();
        if(!commit || !Ready)return;
        if(scrub)
        {
            if(_mapResume)Play();
            else if(!_opening && (_seeking || _seekPresenter!=null)){_seekSerial++;SendSeek();}
        }
        else SuspendFollow();
        if(_projecting)SettleAfterInput();
    }

    private void ResetOverview()
    {
        FinishMap(false);
        _mapModel=null;
        if(_mapRaster.Width!=0){_mapInk.Source=null;_mapRaster.Dispose();}
    }

    private void MapPosition()
    {
        double width=_mapBar.ActualWidth;
        if(width<2)return;
        var map=TimelineOverview.From(Axis,width);
        if(_mapFactor!=_scaleFactor)
        {
            _mapFactor=_scaleFactor;
            _mapScale.Text=$"{_scaleFactor:0.##}×";
            MapAppearance();
        }
        if(double.IsNaN(_mapLeft) || _mapLeft!=map.ThumbLeft || _mapViewport.Width!=map.ThumbWidth)
        {
            _mapLeft=map.ThumbLeft;
            if(_mapViewport.Width!=map.ThumbWidth)_mapViewport.Width=map.ThumbWidth;
            _mapViewport.Translation=new((float)_mapLeft,0,0);
            _shadeLeft.Translation=new((float)(_mapLeft-width),0,0);
            _shadeRight.Translation=new((float)(_mapLeft+map.ThumbWidth),0,0);
        }
        float head=_session==null?0:(float)Math.Clamp((width-1.5)*_position/Edit.Duration,0,width-1.5);
        if(_mapHead.Translation.X!=head)_mapHead.Translation=new(head,0,0);
    }
}
