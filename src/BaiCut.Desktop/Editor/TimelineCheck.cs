#if BAICUT_DIAGNOSTICS
using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckTimeline(string folder,Func<Func<bool>,string,Task> wait)
    {
        _quality=2160;
        _disableIndex=true;
        _prepareIdle=false;
        _autoSave=false;
        Program.Trace("Preparing timeline fixture");
        await Task.Delay(500);
        Program.Trace("Importing timeline source");
        await ImportMany([Path.Combine(folder,"screen.mp4")],false);
        await wait(()=>Ready&&!_opening&&_player!=null,"Open UHD fixture");
        Program.Trace("Source open");
        var source=_session!.Selection;
        var media=_assets[source.SourceId];
        if(media.Width!=3840||media.Height!=2160||source.Length<1799L*90000)throw new InvalidDataException("Expected a 30-minute UHD main clip");
        var layers=new List<LayerClip>();
        for(int i=0;i<6;i++)
        {
            var key=Guid.NewGuid();
            var video=_tracks[key]=await StudioTrack.Load(Path.Combine(folder,i==0?"pip.mp4":$"angle{i-1}.mp4"),LayerType.Video);
            for(long at=0;at<source.Length;at+=Math.Max(video.Duration,1))
            {
                var length=Math.Min(source.Length-at,video.Duration);
                if(length<EditSession.Minimum)break;
                layers.Add(new LayerClip(Guid.NewGuid(),LayerType.Video,at,length,Volume:0,Scale:18,Left:5+42*(i%3),Top:i<3?4:90){SharedSource=key});
            }
        }
        Program.Trace($"Loaded {layers.Count} inserts");
        const int cuts=1500,lines=900;
        var clips=Enumerable.Range(0,cuts).Select(i=>
        {
            long start=source.Length*i/cuts;
            return source with{Id=Guid.NewGuid(),Start=start,Length=source.Length*(i+1)/cuts-start};
        }).ToArray();
        var dialogue=new CaptionTrack(Enumerable.Range(0,lines).Select(i=>
            new CaptionCue(Guid.NewGuid(),source.Length*i/lines,source.Length*(i+1)/lines-9000,$"镜头 {i+1}")).ToArray());
        _session=new EditSession(new Dictionary<Guid,long>{{source.SourceId,source.Length}},clips,Edit.Look,layers,dialogue);
        Program.Trace("Attaching timeline");
        Changed(0);
        Program.Trace("Attached timeline");
        await wait(()=>Ready&&!_opening&&_player!=null && _previewPixels.Width==3840,"Compose multitrack original");
        await Task.Delay(400);
        var player=_player;
        Program.Trace($"Timeline 4K {_previewPixels.Width}×{_previewPixels.Height} · {media.Fps:F1}fps · {Edit.Duration/90000d:F1}s · {Edit.Clips.Count} clips · {Edit.Dialogue.Cues.Count} captions · {Edit.Layers.Count} layers · {_overlayRows.Count} rows");
        void Paint(int i)
        {
            ApplyZoom(1+i*.5,ViewWidth*.37);
            _root.UpdateLayout();
        }
        void Repaint(int i){DrawTimeline();_root.UpdateLayout();}
        MotionCheck.Measure("Dense layout",5,Repaint);
        MotionCheck.Measure("Zoom updates",10,Paint);
        MotionCheck.Measure("Magnet gesture",8,i=>{
            _edge=0;_scrubPointer=1;
            Snap(Edit.Duration/3+i);EndSnap();_scrubPointer=null;
        });
        await Task.Delay(350);
        void Check(bool condition,string reason)
        {
            if(!condition)throw new InvalidOperationException(reason);
        }
        Check(_overlayRows.Count==6 && _angles!=null,"six independent overlays expected");
        Check(!_projecting,"projection failed to settle");
        double x=ViewWidth*.37;
        double fraction=(_scroll.HorizontalOffset+x)/_trackWidth;
        QueueZoom(6,x);QueueZoom(10,x);QueueZoom(12,x);
        Check(_scaleFactor!=12 && _pendingScale==12 && _frameScheduled,"input coalescing");
        await wait(()=>_scaleFactor==12,"zoom dispatch");
        foreach(double scale in new[]{72,4096,12})
        {
            ApplyZoom(scale,x);
            await Task.Delay(65);
            double error=Math.Abs(fraction*_trackWidth-x-_scroll.HorizontalOffset);
            Program.Trace($"Anchor {scale}× · {error:F3} DIP · offset={_scroll.HorizontalOffset:F1} / {_scroll.ScrollableWidth:F1}");
            Check(error<=1.5,"anchor drift");
            if(scale==72)await Inspection.SaveAsync(_scroll,folder,"zoom",1150);
            if(scale==4096)
            {
                SettleView();
                await Task.Delay(65);
                Check(_stripFaces.Count<=6 && _stripFaces.Values.All(c=>c.Width<ViewWidth+850),"unbounded high zoom strip");
            }
        }
        SettleView();
        _position=(long)(Edit.Duration*.37);
        FollowCursor(true);
        await Task.Delay(110);
        Check(Math.Abs(X(_position)-_scroll.HorizontalOffset-_scroll.ActualWidth*.5)<2,"centered follow");
        double viewStart=_scroll.HorizontalOffset;
        _edge=4;_scrubPointer=1;ArmDrag(new(850,85),0);_handX=850;
        SampleDrag(new(760,85));SampleDrag(new(640,85));
        SampleDrag(new(250,85),true);
        _scrubPointer=null;DismissGesture();_edge=0;
        await Task.Delay(110);
        Check(Math.Abs(_scroll.HorizontalOffset-viewStart-600)<2,"release failed to flush final pointer");
        SettleView();
        _position=T(_scroll.HorizontalOffset+ViewWidth*.43);
        PlaceCursor();
        await Task.Delay(50);
        await Inspection.SaveAsync(_scroll,folder,"timeline",1150);
        var initial=_position;
        _grabMap=TimelineOverview.From(Axis,_mapBar.ActualWidth);
        _mapPointer=2;_mapMode=TimelineOverview.Part.Body;_mapPress=_grabMap.ThumbLeft+13;
        _pendingMap=_mapPress+_grabMap.Width*.25;
        FinishMap();
        await Task.Delay(100);
        Check(_position==initial && _scroll.HorizontalOffset>viewStart+.2*_trackWidth,"overview pan must not seek");
        ApplyZoom(144,null,.35);
        SettleView();
        await Task.Delay(70);
        int selected=Edit.Find(T(_scroll.HorizontalOffset+ViewWidth*.3));
        _session.Select(selected);
        _position=Edit.At(selected);
        HighlightSelection();PlaceCursor();
        double cap=X(_position)+5;
        _scrubPointer=1;_edge=0;_snapPlayhead=_position;
        ArmDrag(new(cap-_scroll.HorizontalOffset,20),T(cap));_knobHeld=true;
        Check(HandleTime(cap)==_position,"knob grab offset");
        _edge=-1;_knobHeld=false;
        Check(HandleTime(cap)==_position,"handle grab offset");
        _edge=0;_pickup=selected;
        SampleDrag(new((float)(_pressView.X+100),72),true);
        Check(_slot==selected+1 && _insertion!=null,"reorder lift");
        CancelTimelineDrag();
        Check(_slot<0 && _insertion==null && _magnet==null && _scrubPointer==null,"cancel reorder");
        DrawInspector();
        await Task.Delay(80);
        await Inspection.SaveAsync(_root,folder,"editor",1320);
        double begin=_scroll.HorizontalOffset;
        _scrubPointer=1;_edge=0;
        ArmDrag(new(840,76),T(begin+840));_pickup=selected;
        SampleDrag(new((float)(_scroll.ActualWidth-3),76));
        await wait(()=>_scroll.HorizontalOffset>begin+15,"drag edge follow");
        CancelTimelineDrag();
        SettleView();
        Check(_player==player,"viewport changes rebuilt the decoder");
        Check(_mapRaster is {Height:15,Width:>0 and <=8192} && _projection?.Raster.Width==0,"transient buffers retained");
        Program.Trace("Coalescing, anchored handles, lift/cancel, map pan, edge scroll, settled buffers OK");
        ApplyZoom(2048,null,0);
        SettleView();
        _position=0;_manualViewUntil=0;
        _mute=true;
        UpdateSound();
        Play();
        await wait(()=>_clock.IsRunning && _position>105000 && _scroll.HorizontalOffset>=100,"continuous playback follow");
        double displayed=(X(_position)-Lead-_scroll.HorizontalOffset)/ViewWidth;
        Program.Trace($"Real playback · {_position/90000d:F3}s · follow {displayed:P1} · offset {_scroll.HorizontalOffset:F1} · decoder {_player?.Direct!=null}");
        PausePlayback();
        Check(displayed is >=.4 and <=1.01,"playhead left the viewport during playback");
        SettleView();
        await Task.Delay(210);
        Check(!_projecting && !_frameScheduled && !_clock.IsRunning && _finishView?.IsRunning!=true,"idle schedule");
        // The final case exercises dense lane hit-testing and layout only.
        // No additional media sources or decoder pools are opened here.
        ApplyZoom(1,null);
        SettleView();
        var earlier=_session;
        var pieces=new List<LayerClip>();
        const int maxLayers=2048;
        for(int row=0;row<layers.Count;row++)
        {
            var original=layers[row];
            int divisions=maxLayers/layers.Count+(row<maxLayers%layers.Count?1:0);
            for(int i=0;i<divisions;i++)
            {
                long a=original.Length*i/divisions,b=original.Length*(i+1)/divisions;
                pieces.Add(original with{Id=Guid.NewGuid(),Start=original.Start+a,Offset=a,Length=b-a});
            }
        }
        _session=new EditSession(new Dictionary<Guid,long>{{source.SourceId,source.Length}},clips,Edit.Look,pieces,dialogue);
        DrawTimeline();
        _root.UpdateLayout();
        Check(pieces.Count==maxLayers && _overlayRows.Count==6 && _overlayItems.Count<7 && _laneRaster.Width>0,"dense overlay layout");
        Check(PickLayer(LaneTop+12,Edit.Duration/2) is not null,"rasterized overlay hit test");
        Program.Trace($"Dense lanes · {pieces.Count} parts · {_overlayItems.Count} individual controls · {_laneRaster.Width}×{_laneRaster.Height} bitmap");
        _session=earlier;
        DrawTimeline();
        Check(_laneRaster.Width==0,"dense lane buffer retained");
        Program.Trace("Timeline checks passed");
    }
}
#endif
