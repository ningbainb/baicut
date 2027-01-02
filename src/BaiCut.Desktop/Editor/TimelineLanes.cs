using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static Border CueChipFace(double width, string label, bool active)
    {
        var cue = Tile(active ? Blue : 0xEBECEEu, 6);
        cue.Width = width; cue.Height = 25; cue.IsHitTestVisible = false;
        if (width > 29)
        {
            var title = Copy(label.Replace('\n', ' '), 11, active ? White : Text, active ? (ushort)630 : (ushort)520);
            title.Margin = new Thickness(9, 0, 7, 0);
            if (active)
            {
                var row = Matrix([4, -1, 4]); row.Padding = new Thickness(2, 0, 2, 0);
                foreach (int k in new[] { 0, 2 })
                {
                    var grip = Put(row, Tile(White, 1.5), k); grip.Width = 2; grip.Height = 11;
                }
                Put(row, title, 1).Margin = new Thickness(3, 0, 2, 0);
                cue.Child = row;
            }
            else cue.Child = title;
        }
        return cue;
    }
    private Border CueChip(double left, double width, string label, bool active) => Pin(_timeline, CueChipFace(width, label, active), left, 33);

    private bool _denseCaptions;
    private bool ShowMotionLane => Ready && _tab == Inspector.Motion && Edit.Layers.Any(l => l.Card != null);
    private void DrawDialogueLane(EditSnapshot edit, double low, double high)
    {
        _captionChips.Children.Clear();
        _cueFaces.Clear();
        if (ShowMotionLane)
        {
            foreach (var entry in edit.Layers.Where(a => a.Card != null))
            {
                double start = Math.Max(low,X(entry.Start)), end = Math.Min(high,X(entry.Start + entry.Length));
                if (end < low || start > high) continue;
                bool primary = entry.Id == _chosenLayer;
                CueChip(start, Math.Max(2, end - start - 3), "✧   " + entry.Card!.Title, primary);
                if (primary) Pin(_timeline, new Border { Width = Math.Max(1, end - start), Height = 1.8, Background = ColorOf(Blue) }, start, 25);
            }
            return;
        }
        var cues = edit.Dialogue.Cues;
        var selected = _tab == Inspector.Captions ? CurrentCue?.Id : null;
        double last = -6;
        for (int i = edit.Dialogue.Next(T(low)); i < cues.Count; i++)
        {
            var cue = cues[i]; double x = X(cue.Start);
            if (x > high) break;
            bool chosen = selected == cue.Id;
            double right=X(cue.End);
            if(_denseCaptions && !chosen && (int)right-(int)x<=8)continue;
            x=Math.Max(x,low);
            double w=Math.Max(2,Math.Min(high,right-4)-x);
            if(!chosen && w<4 && x-last<6)continue;
            last = x;
            var view = Pin(_captionChips,CueChipFace(w,cue.Text,chosen),x,33);
            view.Opacity = edit.Dialogue.Visible ? 1 : .45;
            _cueFaces[cue.Id] = view;
            if (chosen)
            {
                var line = Pin(_captionChips, Tile(Blue, 1), x, 26); line.Width = w; line.Height = 1.5;
            }
        }
    }

    private void DrawCameraSpan(EditClip clip, double left, double width, long offset,double low,double high)
    {
        if (_hideMotion || width < 6) return;
        long visibleStart=Math.Max(clip.Start,clip.Start+T(low)-offset);
        long visibleEnd=Math.Min(clip.Start+clip.Length,clip.Start+T(high)-offset);
        if(clip.Regions is { } regions)
        {
            foreach(var region in regions)
            {
                long a=Math.Max(region.Start,visibleStart), b=Math.Min(region.End,visibleEnd);
                if(b<=a) continue;
                var chip=Tile(region.Kind==RegionKind.Spotlight ? 0xF2B13Bu:0x9667DAu,2);
                chip.Width=Math.Max(1,(b-a)*width/clip.Length-1); chip.Height=4; chip.IsHitTestVisible=false;
                Pin(_timeline,chip,left+(a-clip.Start)*width/clip.Length,126);
            }
        }
        if (clip.Spatial != null)
        {
            foreach (var shot in clip.Spatial)
            {
                long a = Math.Max(shot.Start,visibleStart), b = Math.Min(shot.End,visibleEnd);
                if (b<=a) continue;
                double x = left + (a-clip.Start)*width/clip.Length;
                var face = Tile(_tab == Inspector.Effects ? Tint : 0xE9EBF8u,5);
                face.Width=Math.Max(1,(b-a)*width/clip.Length-1);
                face.Height=24; face.IsHitTestVisible=false;
                if (face.Width>30) face.Child=Copy(face.Width>116 ? UiF($"    屏幕 3D   {shot.Yaw}°   ·   {shot.Scale}%") : "  3D",11,Blue,600);
                _spatialBars[(clip.Id,shot.Start)] = Pin(_timeline,face,x,131);
            }
            if(clip.Pointer?.Moves==null)return;
        }
        if (clip.Pointer is { } style)
        {
            var merged = EditorMedia.RunAt(Edit, offset);
            var plan = _assets[clip.SourceId].Pointer?.For(merged) ?? new FollowTrack([], merged.Start, merged.Length, style);
            long local = clip.Start - merged.Start;
            int visible = 0;
            foreach (var shot in plan.Shots)
            {
                if (shot.Begin >= local + clip.Length || visible > 100) break;
                if (shot.End <= local) continue;
                long first=Math.Max(shot.Begin,visibleStart-merged.Start),last=Math.Min(shot.Authored!=null?shot.HoldEnd:shot.End,visibleEnd-merged.Start);
                if(last<=first)continue;
                double start = left + width * (first - local) / clip.Length;
                double w = Math.Max(1, width * (last - first) / clip.Length - 1);
                if (start>high || start+w<low)continue;
                var box = Tile(_tab == Inspector.Pointer ? Tint : Well, 5); box.Width = w; box.Height = 24; box.IsHitTestVisible = false;
                var content = Matrix([Math.Min(w, 52), -1]); box.Child = content;
                uint tint = shot.Disabled ? Sub : Blue;
                if (w > 43) Put(content, Copy(shot.Disabled ? Ui("  关闭") : $"  {shot.Percent / 100d:0.##}×", 10.6, tint, 620));
                if (w > 85 && !shot.Disabled)
                {
                    var stroke = Put(content, new Polyline
                    {
                        Stroke = ColorOf(tint),
                        StrokeThickness = 1.1,
                        Opacity = .85,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Height = 16,
                        IsHitTestVisible = false
                    }, 1);
                    int count = (int)Math.Clamp(Math.Ceiling(w / 7), 12, 90);
                    for (int i = 0; i <= count; i++)
                    {
                        double u = (double)i / count;
                        double level = (plan.ScaleAt(first + (long)((last - first - 1) * u)) - 1) / (shot.Percent / 100d - 1);
                        stroke.Points.Add(new Windows.Foundation.Point((w - 59) * u, 13 - 9 * level));
                    }
                }
                Pin(_timeline, box, start, 132); visible++;
            }
            return;
        }
        if (!_clicks.TryGetValue(clip.SourceId, out var points)) return;
        var list = MotionPlan.Build(points, clip.Start, clip.Length, 30);
        if (list.Count == 0) return;
        double frames = clip.Length / 3000d;
        foreach (var item in list.Take(120))
        {
            double x = left + width * item.Begin / frames;
            double w = Math.Max(2, width * (item.End - item.Begin) / frames);
            if(x>high || x+w<low)continue;
            w=Math.Max(1,Math.Min(x+w,high)-Math.Max(x,low));
            x=Math.Max(x,low);
            var bar = Tile(Well, 5); bar.Height = 19; bar.Width = w;
            if (w >= 49) bar.Child = Copy(Ui("  · 点击"), 10, Sub);
            Pin(_timeline, bar, x, 132);
        }
    }

    private const double KeyRow = 158, LaneStep = 27;
    private bool ShowKeyLane => Ready && Edit.Keys.Enabled;
    private double LaneTop => ShowKeyLane ? KeyRow + LaneStep : KeyRow;
    private bool _hadKeyLane;
    private IReadOnlyList<LayerLanes> _overlayRows=[];
    private IReadOnlyList<LayerClip>? _laneSource;
    private readonly Dictionary<Guid,Border> _overlayItems=[];
    private LayerClip? _dragLayer,_dragPreview;
    private long _dragAnchor;
    private int _dragPart;
    private double _verticalOrigin;
    private int FirstRow => Math.Max(0,(int)((_scroll.VerticalOffset-LaneTop)/LaneStep)-4);
    private int LastRow => Math.Min(_overlayRows.Count,(int)((_scroll.VerticalOffset+_scroll.ActualHeight-LaneTop)/LaneStep)+6);
    private static string LaneName(LayerType kind) => kind switch
    {
        LayerType.Audio=>Ui("配乐"), LayerType.Mic=>Ui("话筒"), LayerType.Narration=>Ui("旁白"),
        LayerType.SystemSound=>Ui("系统"), LayerType.Photo=>Ui("贴图"), LayerType.Motion=>Ui("动效"), _=>Ui("叠加")
    };

    private void ArrangeLanes()
    {
        var source = _attachLanes && Ready ? Edit.Layers : null;
        bool changed = !ReferenceEquals(source,_laneSource) || ShowMotionLane!=_laneWasMotion || _hadKeyLane!=ShowKeyLane;
        _hadKeyLane=ShowKeyLane;
        if(changed)
        {
            _laneSource=source;
            _laneWasMotion=ShowMotionLane;
            _overlayRows=source==null ? [] : LayerLanes.Pack(source,_laneWasMotion);
        }
        double height=Math.Max(ShowKeyLane ? LaneTop + 4 : 157,_scroll.ActualHeight-1);
        if (_attachLanes && !_hideOverlay && _overlayRows.Count>0) height=Math.Max(height,LaneTop+LaneStep*_overlayRows.Count+7);
        _timeline.Height=height;
        if(changed || _headerFirst!=FirstRow || _headerLast!=LastRow || _labelSound!=_soundView ||
            _labelHidden!=_hideOverlay || _labelDialogue!=(_session?.Current.Dialogue.Visible!=false))
            RequestLabels();
        _verticalOrigin=_scroll.VerticalOffset;
        _overlayItems.Clear();
    }

    private static uint LayerPaint(LayerType kind)=>kind switch
    {
        LayerType.Video=>0x415AACu, LayerType.Photo=>0x885CC7u, LayerType.Motion=>0x8750C3u,
        LayerType.Narration or LayerType.Mic=>0x15776Fu,_=>0x348275u
    };

    private readonly TimelineRaster _laneRaster=new();
    private readonly List<(TextBlock Label,double Start,double End)> _pinnedNames=[];

    private string LayerLabel(LayerClip layer)=>layer.Card?.Title ??
        (_tracks.TryGetValue(layer.MediaId,out var asset) ? System.IO.Path.GetFileNameWithoutExtension(asset.Source) : LaneName(layer.Kind));

    private void PinTrackNames(double offset)
    {
        foreach(var (label,start,end) in _pinnedNames)
        {
            double shift=Math.Clamp(offset-start,0,Math.Max(0,end-start-label.Width-16));
            if(Math.Abs(label.Translation.X-shift)>.1)label.Translation=new((float)shift,0,0);
        }
    }

    private void DrawLayerLanes(EditSnapshot edit, double low, double high)
    {
        _pinnedNames.Clear();
        if (!_attachLanes || _hideOverlay){_laneRaster.Dispose();return;}
        int first=FirstRow,last=LastRow;
        int origin=(int)low,top=(int)(LaneTop+first*LaneStep);
        bool packed=false;
        for(int row=first;row<last;row++)
        {
            double y=LaneTop+row*LaneStep+2;
            var lane=_overlayRows[row];
            for(int i=lane.FirstVisible(T(low));i<lane.Items.Count;i++)
            {
                var track=lane.Items[i];
                if (track.Start>=edit.Duration || X(track.Start)>high) break;
                bool selected=track.Id==_chosenLayer;
                double x=Math.Max(low,X(track.Start));
                double right=Math.Min(high,X(Math.Min(track.Start+track.Length,edit.Duration))-1);
                if(!selected && right-x<=16 && y-top+22<=2048 && x-origin<8192)
                {
                    if(!packed)
                    {
                        _laneRaster.Begin(Math.Clamp((int)Math.Ceiling(high)-origin,1,8192),
                            Math.Clamp((int)Math.Ceiling((last-first)*LaneStep),1,2048));
                        packed=true;
                    }
                    int left=(int)x-origin;
                    _laneRaster.Fill(left,Math.Max(left+1,(int)right-origin),(int)y-top,22,0xFF000000|LayerPaint(track.Kind));
                    continue;
                }
                var segment=Tile(LayerPaint(track.Kind),5);
                segment.IsHitTestVisible=false;
                segment.Width=Math.Max(2,right-x);
                segment.Height=22;
                segment.BorderBrush=ColorOf(selected ? Blue : 0x101318u, selected ? (byte)255 : (byte)45);
                segment.BorderThickness=new Thickness(selected ? 2 : .5);
                if(segment.Width>38)
                {
                    var text=Copy(LayerLabel(track),10.8,White,560);
                    if(segment.Width>360)
                    {
                        text.Width=240;
                        text.HorizontalAlignment=HorizontalAlignment.Left;
                        _pinnedNames.Add((text,x,right));
                    }
                    text.Margin=new Thickness(7,0,6,0);
                    segment.Child=text;
                }
                _overlayItems[track.Id]=Pin(_timeline,segment,x,y);
            }
        }
        if(packed)
        {
            _laneRaster.Commit();
            var ink=Pin(_timeline,new Image{Width=_laneRaster.Width,Height=_laneRaster.Height,Stretch=Stretch.Fill,
                Source=_laneRaster.Bitmap,IsHitTestVisible=false},origin,top);
            Canvas.SetZIndex(ink,-1);
        }
        else _laneRaster.Dispose();
        PinTrackNames(_scroll.HorizontalOffset);
    }

    private LayerClip? PickLayer(double y,long at)
    {
        if (_hideOverlay || !_attachLanes || y<LaneTop) return null;
        int row=(int)((y-LaneTop)/LaneStep);
        return row<_overlayRows.Count ? _overlayRows[row].Hit(at) : null;
    }

    private void BeginLayerMove(LayerClip layer,double x,double y,long tick)
    {
        _chosenLayer=layer.Id;
        _tab=layer.Card==null ? Inspector.Layers : Inspector.Motion;
        _dragLayer=_dragPreview=layer;
        _dragAnchor=tick;
        double start=X(layer.Start), end=X(layer.Start+layer.Length);
        _dragPart=end-start<22 ? 0 : x-start<7 ? -1 : end-x<7 ? 1 : 0;
        _edge=5;
        Seek(tick); DrawInspector();
        if(!_overlayItems.TryGetValue(layer.Id,out var face))
        {
            double row=LaneTop+Math.Floor((y-LaneTop)/LaneStep)*LaneStep+2;
            face=_overlayItems[layer.Id]=Pin(_timeline,Tile(Blue,3),start,row);
            face.Width=Math.Clamp(end-start,2,_scroll.ActualWidth+690);
            face.Height=22;face.IsHitTestVisible=false;
        }
        face.Opacity=.75;
    }

    private void MoveLayer(long tick)
    {
        if (_dragLayer is not { } item) return;
        long min=Math.Min(1500,item.Length), end=item.Start+item.Length;
        var change=item;
        if (_dragPart<0)
        {
            long earliest=item.Card!=null || item.Kind==LayerType.Photo ? 0 : Math.Max(0,item.Start-item.Offset);
            long start=Snap(tick,item.Start,0,earliest,end-min);
            change=item with { Start=start,Length=end-start,Offset=item.Card!=null || item.Kind==LayerType.Photo ? 0 : item.Offset+start-item.Start };
        }
        else if (_dragPart>0)
        {
            long limit=Edit.Duration-item.Start;
            if(_tracks.TryGetValue(item.MediaId,out var media)) limit=Math.Min(limit,media.Duration-item.Offset);
            change=item with { Length=Snap(tick,end,0,item.Start+min,item.Start+Math.Max(min,limit))-item.Start };
        }
        else
        {
            long start=Snap(item.Start+tick-_dragAnchor,item.Start,item.Length);
            change=item with { Start=start };
        }
        _dragPreview=change;
        if(_overlayItems.TryGetValue(item.Id,out var face))
        {
            BoundDragFace(face,change.Start,change.Start+change.Length);
            long point=_dragPart>0?change.Start+change.Length:change.Start;
            DragReadout(point,Canvas.GetTop(face),Stamp(point,true));
        }
    }

    private readonly Dictionary<Guid, float[]> _peaks = [];
    private readonly HashSet<Guid> _buildingPeak = [];
    private readonly SemaphoreSlim _waveSlot = new(1);
    private void DrawWaveform(double left, EditClip clip, double width,double fullLeft,double naturalWidth)
    {
        if (width < 10 || _hideMotion) return;
        var asset = _assets[clip.SourceId];
        var band = Pin(_timeline, Tile(asset.HasAudio ? 0xD9EFE9u : Well, 5), left, 132);
        band.Width = width; band.Height = 24;
        if (!asset.HasAudio) { if (width > 55) band.Child = Copy(Ui("  无音轨"), 10.5, Sub); return; }
        if (!_peaks.TryGetValue(asset.Id, out var peaks))
        {
            if (_buildingPeak.Add(asset.Id)) _ = ReadWaveform(asset);
            if (width > 66) band.Child = Copy(Ui("  分析波形…"), 10, Sub);
            return;
        }
        if (peaks.Length == 0) return;
        var line = new Polyline { Stroke = ColorOf(0x31957B), StrokeThickness = 1.35, IsHitTestVisible = false };
        int count = (int)Math.Clamp(width / 2.4, 2, 1500);
        for (int i = 0; i < count; i++)
        {
            double pos=clip.Start+clip.Length*(left-fullLeft+width*(i+.5)/count)/naturalWidth;
            float amplitude = peaks[Math.Clamp((int)(peaks.Length * pos / asset.Duration), 0, peaks.Length - 1)];
            double x = i * width / count;
            double y = Math.Clamp(Math.Sqrt(amplitude) * clip.Volume * 11, .5, 10);
            line.Points.Add(new(x, 11 - y)); line.Points.Add(new(x, 11 + y));
        }
        band.Child = line;
    }

    private async Task ReadWaveform(VideoAsset asset)
    {
        try
        {
            await _waveSlot.WaitAsync(_thumbCancel.Token);
            try
            {
                var data = await SpeechReader.Peaks(asset.Path, _thumbCancel.Token);
                if (_closed || !_assets.ContainsKey(asset.Id)) return;
                _peaks[asset.Id] = data;
                if (_soundView && _scrubPointer == null && !_projecting) DrawTimeline();
            }
            finally { _waveSlot.Release(); }
        }
        catch (Exception) { _peaks[asset.Id] = []; }
        finally { _buildingPeak.Remove(asset.Id); }
    }
}
