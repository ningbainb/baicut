using System.Numerics;
using BaiCut.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // The viewport owns the time under the pointer. Never use the scale
    // slider's rounded value as the source of truth during a wheel gesture.
    private double _scaleFactor=1;
    private double? _pendingScale,_wheelAnchor,_pendingScroll;
    private bool _writingZoom,_frameScheduled,_reframing;
    private DispatcherQueueTimer? _frameFallback,_finishView;
    private long _manualViewUntil;
    private double ViewWidth=>Math.Max(160,_scroll.ActualWidth-2*Lead);
    private TimelineViewport Axis=>new(ViewWidth,_scaleFactor,_scroll.HorizontalOffset);
    private readonly Vector3Transition _headTransition=new(){Duration=TimeSpan.FromMilliseconds(21)};

    private void WheelTimeline(object sender,PointerRoutedEventArgs args)
    {
        if(!Ready || _scrubPointer!=null || _mapPointer!=null || args.Handled)return;
        var sample=args.GetCurrentPoint(_scroll);
        double delta=sample.Properties.MouseWheelDelta;
        if(delta==0)return;
        bool horizontal=sample.Properties.IsHorizontalMouseWheel;
        bool shift=KeyIsDown(VirtualKey.Shift);
        // Preserve native vertical navigation in tall multitrack projects.
        if(!horizontal && !shift && (KeyIsDown(VirtualKey.Control) || _scroll.ScrollableHeight<1))
        {
            QueueZoom(TimelineViewport.Wheel(_pendingScale??_scaleFactor,delta/120),sample.Position.X-Lead);
        }
        else if((horizontal||shift) && _scroll.ScrollableWidth>0)
        {
            _pendingScroll=(_pendingScroll??_scroll.HorizontalOffset)+delta*(horizontal?.85:-.85);
            SuspendFollow();
            QueueTimelineFrame();
        }
        else return;
        args.Handled=true;
    }

    private void SuspendFollow()
    {
        _manualViewUntil=Environment.TickCount64+1100;
        _following=false;
    }

    private void QueueZoom(double scale,double? pointer=null)
    {
        if(!Ready || _scrubPointer!=null || _mapPointer!=null)return;
        _pendingScale=TimelineViewport.Zoom(scale);
        _wheelAnchor=pointer;
        SuspendFollow();
        QueueTimelineFrame();
    }

    private void ZoomBy(double factor)=>QueueZoom((_pendingScale??_scaleFactor)*factor);
    private void SetZoomSlider(double scale)
    {
        _writingZoom=true;
        try{_zoom.Value=TimelineViewport.Slider(scale);}
        finally{_writingZoom=false;}
    }

    private void ResetScale()
    {
        _scaleFactor=1;
        _pendingScroll=_pendingScale=_wheelAnchor=null;
        _following=false;_manualViewUntil=0;
        if(_scroll.HorizontalOffset>0)_scroll.ChangeView(0,null,null,true);
        SetZoomSlider(1);
    }

    private void QueueTimelineFrame()
    {
        if(_frameScheduled || _closed)return;
        _frameScheduled=true;
        CompositionTarget.Rendering+=TimelineFrame;
        if(_frameFallback==null)
        {
            _frameFallback=DispatcherQueue.CreateTimer();
            _frameFallback.Interval=TimeSpan.FromMilliseconds(45);
            _frameFallback.IsRepeating=false;
            _frameFallback.Tick+=(_,_)=>TimelineFrame(null,EventArgs.Empty);
        }
        _frameFallback.Start();
    }

    private void StopTimelineFrame()
    {
        if(!_frameScheduled)return;
        CompositionTarget.Rendering-=TimelineFrame;
        _frameScheduled=false;
        _frameFallback?.Stop();
    }

    private void TimelineFrame(object? sender,object args)
    {
        if(!_frameScheduled)return;
        StopTimelineFrame();
        if(_closed || !Ready)return;
        if(_pendingScale is {} scale)
        {
            _pendingScale=null;
            ApplyZoom(scale,_wheelAnchor);
            _wheelAnchor=null;
        }
        if(_pendingScroll is {} left)
        {
            _pendingScroll=null;
            PanTimeline(left);
        }
        if(_pendingMap!=null)FlushMap();
        if(_scrubPointer!=null)FlushDrag();
        if(_projectionDirty && _projecting)PaintProjection(_scroll.HorizontalOffset);
        if(_stripPending && !_projecting && _scrubPointer==null)DrawTimeline();
    }

    private void ApplyZoom(double scale,double? pointer,double? start=null)
    {
        if(!Ready || _scroll.ActualWidth<2*Lead)return;
        scale=TimelineViewport.Zoom(scale);
        SetZoomSlider(scale);
        if(Math.Abs(scale-_scaleFactor)<.000001)
        {
            if(start!=null)PanTimeline(start.Value*_trackWidth);
            return;
        }
        var next=Axis.Resize(scale,_position/(double)Edit.Duration,pointer);
        if(start!=null)next=next with{Offset=Math.Clamp(start.Value*next.Width,0,next.End)};
        _reframing=true;
        try
        {
            if(!_projecting)HideHover();
            _scaleFactor=scale;
            _trackWidth=next.Width;
            _timeline.Width=_trackWidth+Lead*2;
            // Change the extent before setting the offset. No user-visible
            // frame may contain the new scale and the old scroll position.
            _scroll.UpdateLayout();
            _scroll.ChangeView(next.Offset,null,null,true);
            PaintProjection(next.Offset);
            PlaceCursor();
        }
        finally{_reframing=false;}
        SettleAfterInput();
    }

    private void PanTimeline(double left)
    {
        left=Math.Clamp(left,0,Math.Max(0,_trackWidth-ViewWidth));
        if(Math.Abs(left-_scroll.HorizontalOffset)<.25)return;
        _scroll.ChangeView(left,null,null,true);
        if(_projecting ? ProjectionNeedsUpdate(left) : Math.Abs(left-_lastViewport)>=180)
        {
            PaintProjection(left);
            SettleAfterInput();
        }
    }

    private void SettleAfterInput()
    {
        if(_finishView==null)
        {
            _finishView=DispatcherQueue.CreateTimer();
            _finishView.Interval=TimeSpan.FromMilliseconds(135);
            _finishView.IsRepeating=false;
            _finishView.Tick+=(_,_)=>{
                if(!_closed && _projecting && _scrubPointer==null && _mapPointer==null && _pendingScale==null)
                    DrawTimeline();
            };
        }
        _finishView.Stop();
        _finishView.Start();
    }

    private void SettleView()
    {
        if(_scrubPointer!=null)return;
        if(_frameScheduled)TimelineFrame(null,EventArgs.Empty);
        if(_projecting)DrawTimeline();
    }

    private void StopTimelineWork()
    {
        StopTimelineFrame();
        _finishView?.Stop();
        _wheelAnchor=_pendingScroll=_pendingScale=null;
        _pendingDrag=_stripPending=false;_edgeDirection=0;
        if(_scrubPointer!=null)
        {
            _scrubPointer=null;_edge=0;
            DismissGesture();_timeline.ReleasePointerCaptures();
            _dragLayer=_dragPreview=null;_movingSpatial=null;_movingCue=null;_hintSnapshot=null;
        }
        _manualViewUntil=0;_following=false;
        EndProjection();
        ResetOverview();
        _projection=null;
        _pinnedNames.Clear();
        _laneRaster.Dispose();
        _denseRaster.Dispose();
        DropScrubIndex();
    }

    private bool _following;
    private double _lastHeadX=double.NaN;

    private void PlaceCursor()
    {
        MapPosition();
        if(_cursor==null || _session==null)return;
        double x=X(_position)-_cursor.Width/2;
        bool ease=InterfaceMotion.Allowed && _clock.IsRunning && _scrubPointer==null &&
            !_reframing && !_following && x>_lastHeadX && x-_lastHeadX<48;
        if((_cursor.TranslationTransition!=null)!=ease)_cursor.TranslationTransition=ease?_headTransition:null;
        _cursor.Translation=new Vector3((float)x,0,0);
        _lastHeadX=x;
    }

    private void FollowCursor(bool force=false)
    {
        if(_session==null || _scroll.ViewportWidth<1 || _scrubPointer!=null || _mapPointer!=null || _reframing)return;
        var axis=Axis;
        if(axis.End<=0)return;
        double fraction=_position/(double)Edit.Duration;
        double local=fraction*_trackWidth-axis.Offset;
        if(force)
        {
            _following=false;_manualViewUntil=0;
            _scroll.ChangeView(axis.Reveal(fraction),null,null,true);
            return;
        }
        if(_pendingScale!=null || _pendingScroll!=null || Environment.TickCount64<_manualViewUntil)return;
        bool running=Playing || _reviewing;
        if(!running || local<0 || local>axis.View)
        {
            _following=false;
            if(local<0 || local>axis.View)_scroll.ChangeView(axis.Reveal(fraction),null,null,true);
            return;
        }
        // Enter follow only near the trailing edge. Keep the target in
        // place thereafter instead of teleporting from right to far left.
        if(local<axis.View*.55)_following=false;
        if(!_following && local<axis.View*.8)return;
        _following=true;
        var left=Math.Clamp(fraction*_trackWidth-axis.View*.8,0,axis.End);
        if(Math.Abs(left-axis.Offset)>=.5)PanTimeline(left);
    }
}
