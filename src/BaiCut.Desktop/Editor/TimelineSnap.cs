using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private TimelineMagnet? _magnet;
    private Canvas? _snapLine;
    private long? _indicated;
    private long _snapPlayhead;
    private TimelineMagnet.Index? _scrubPoints;
    private (EditSnapshot Model,long? In,long? Out,bool Motion,bool Sound,bool Overlay,bool Cues,bool Keys) _pointState;

    private TimelineMagnet NewMagnet(long? origin,long length)
    {
        if(_edge!=0 || _markerDrag!=null || length!=0 || _scrubPointer==null)
            return new TimelineMagnet(SnapPoints(),origin,length);
        var key=(Edit,_inPoint,_outPoint,_hideMotion,_soundView,_attachLanes&&!_hideOverlay,!ShowMotionLane,ShowKeyLane);
        if(_scrubPoints==null || _pointState!=key)
        {
            _pointState=key;
            _scrubPoints=new TimelineMagnet.Index(SnapPoints());
        }
        return _scrubPoints.Begin(origin);
    }

    private void DropScrubIndex()
    {
        _scrubPoints=null;
        _pointState=default;
    }

    private void EndSnap()
    {
        _magnet=null;
        if(_snapLine!=null)_snapLine.Visibility=Visibility.Collapsed;
        _indicated=null;
    }

    private Canvas GuideLine()
    {
        var rail=Pin(_timeline,new Canvas {Width=16,Height=_timeline.Height,IsHitTestVisible=false},0,0);
        Canvas.SetZIndex(rail,8);
        Pin(rail,new Microsoft.UI.Xaml.Shapes.Line
        {
            X1=8,X2=8,Y1=29,Y2=Math.Max(30,_timeline.Height-2),StrokeThickness=1,
            Stroke=ColorOf(Blue,178),StrokeDashArray=new Microsoft.UI.Xaml.Media.DoubleCollection{3,3}
        },0,0);
        Pin(rail,new Border {Width=14,Height=14,CornerRadius=new CornerRadius(7),
            BorderBrush=ColorOf(Blue,160),BorderThickness=new Thickness(1.3),Opacity=0},1,16);
        Pin(rail,new Border{Width=6,Height=6,CornerRadius=new CornerRadius(3),Background=ColorOf(Blue)},5,20);
        return rail;
    }

    private static void PulseGuide(Canvas rail)
    {
        if(!InterfaceMotion.Allowed)return;
        var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual((Border)rail.Children[1]);
        visual.CenterPoint=new System.Numerics.Vector3(7,7,0);
        var scale=visual.Compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0,new System.Numerics.Vector3(.36f,.36f,1));
        scale.InsertKeyFrame(1,System.Numerics.Vector3.One);
        var fade=visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,1);fade.InsertKeyFrame(1,0);
        scale.Duration=fade.Duration=TimeSpan.FromMilliseconds(230);
        visual.StartAnimation("Scale",scale);
        visual.StartAnimation("Opacity",fade);
    }

    private long Snap(long at,long? origin=null,long length=0,long min=0,long? limit=null)
    {
        long max=Math.Max(min,limit??(Edit.Duration-length));
        if(!_snapping || _trackWidth<=0)
        {
            EndSnap();
            return Math.Clamp(at,min,max);
        }
        bool bypass=Program.Inspect==null && (KeyIsDown(VirtualKey.Shift)||(_markerDrag?.Alt!=true && KeyIsDown(VirtualKey.Menu))||KeyIsDown(VirtualKey.Control));
        // PointerReleased clears the capture before committing. A fast drag
        // may send its only movement with that release; keep the exact target.
        bool gesture=_scrubPointer!=null || _magnet!=null || _markerDrag!=null;
        var magnet=_magnet??NewMagnet(origin,length);
        if (gesture)_magnet=magnet;
        long t=magnet.Resolve(at,Edit.Duration/(double)_trackWidth,min,max,bypass);
        if (gesture && magnet.Target is long p)
        {
            _snapLine??=GuideLine();
            if(_indicated!=p)
            {
                _indicated=p;
                _snapLine.Translation=new((float)(X(p)-8),0,0);
                _snapLine.Visibility=Visibility.Visible;
                PulseGuide(_snapLine);
            }
        }
        else if(_snapLine!=null)
        {
            _indicated=null;
            _snapLine.Visibility=Visibility.Collapsed;
        }
        return t;
    }

    // Build once on first movement. Only stationary geometry can attract an
    // edge. Clip-local effects have to be mapped to this occurrence first.
    private IEnumerable<long> SnapPoints()
    {
        bool group=_edge==GroupEdge && GroupActive;
        yield return 0;
        yield return Edit.Duration;
        if (_inPoint is {} a)yield return a;
        if (_outPoint is {} b)yield return b;
        if((_edge!=0 || _markerDrag!=null) && _snapPlayhead>=0 && _snapPlayhead<=Edit.Duration)yield return _snapPlayhead;
        for(int i=0;i<Edit.Clips.Count;i++)
        {
            var clip=Edit.Clips[i];
            if(group && _group.Primary.Contains(clip.Id))continue;
            long from=Edit.At(i),until=from+clip.Length,offset=from-clip.Start;
            if(Math.Abs(_edge)!=1 || i!=_session!.Selected)
            {
                yield return from;
                yield return until;
            }
            if(_hideMotion || _soundView)continue;
            long Map(long local)=>Math.Clamp(offset+local,from,until);
            if(clip.Spatial!=null)
                foreach(var shot in clip.Spatial)
                {
                    if(_edge==7 && _movingSpatial is { } moving && moving.Clip.Id==clip.Id && shot==moving.Shot)continue;
                    yield return Map(shot.Start); yield return Map(shot.End);
                }
            if(clip.Pointer?.Moves!=null)
                foreach(var move in clip.Pointer.Moves)
                { yield return Map(move.Start); yield return Map(move.End); }
            if(clip.Regions!=null)
                foreach(var area in clip.Regions)
                { yield return Map(area.Start); yield return Map(area.End); }
        }
        bool cards=ShowMotionLane;
        if(!cards)
            foreach(var cue in Edit.Dialogue.Cues)
            {
                if((Math.Abs(_edge)==3 && _movingCue?.Id==cue.Id) || (group && _group.Captions.Contains(cue.Id)))continue;
                yield return cue.Start;yield return cue.End;
            }
        foreach(var layer in Edit.Layers)
        {
            if((layer.Card!=null ? !cards : _hideOverlay || !_attachLanes) ||
                (_edge==5 && _dragLayer?.Id==layer.Id) || (group && _group.Layers.Contains(layer.Id)))continue;
            yield return layer.Start; yield return Math.Min(Edit.Duration,layer.Start+layer.Length);
        }
        if(ShowKeyLane)
        {
            var keys=KeyWindows();
            for(int i=0;i<keys.Count;i++)
            {
                if(_edge==6 && _hintIndex==i)continue;
                yield return keys[i].Start;yield return keys[i].End;
            }
        }
        foreach(var h in VisibleMarks())
        {
            if(h.Mark==_markerDrag?.Item.Mark)continue;
            yield return h.Stamp;
            if(h.End>h.Stamp)yield return h.End;
        }
    }
}
