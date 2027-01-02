using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Canvas _timeline = new() { Height = 184, VerticalAlignment = VerticalAlignment.Top, Background = ColorOf(0xFBFBFC) };
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollMode = ScrollMode.Enabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollMode = ScrollMode.Enabled,
        ZoomMode = ZoomMode.Disabled
    };
    private readonly Dictionary<Guid, ImageSource[]> _thumbs = [];
    private readonly Dictionary<int, Border> _stripFaces = [];
    private readonly Canvas _captionChips = new() { IsHitTestVisible=false };
    private EditSnapshot? _timelineModel;
    private bool _inlineTitleVisible;
    private int _highlighted = -1, _packed;
    private int? _rangeAnchor;
    private Border? _smallSelection;
    private Border? _hoverLine;
    private Border? _hoverBadge;
    private TextBlock? _hoverText;
    private double _lastViewport;

    private (int From, int To) SelectedRange()
    {
        if (_session == null) return (0, 0);
        int max = _session.Current.Clips.Count - 1;
        int cur = Math.Clamp(_session.Selected, 0, max);
        if (_rangeAnchor is not { } anchor) return (cur, cur);
        int a = Math.Clamp(anchor, 0, max);
        return (Math.Min(a, cur), Math.Max(a, cur));
    }
    private bool _scrollPending;
    private long _newBoundary;
    private readonly CancellationTokenSource _thumbCancel = new();
    private readonly HashSet<Guid> _thumbQueue = [];
    private readonly SemaphoreSlim _decodeSlots = new(1, 1);
    private readonly Slider _zoom = new() { Width = 96, Minimum = 0, Maximum = 12, StepFrequency = .001, Value = 0, MinHeight = 0, Height = 29, IsThumbToolTipEnabled = false };
    private readonly TextBlock _timing = Copy("", 11, Sub);
    private Canvas? _cursor;
    private Border? _trimMask;
    private double _trackWidth = 500;
    private const int Lead = 12;
    private uint? _scrubPointer;
    private int _edge;
    private long _trimTicks;
    private bool _continue;
    private enum EditOp { Split, Delete, Duplicate, MoveLeft, MoveRight, CutLeft, CutRight }

    private void BuildTimeline()
    {
        var line = Put(_root, new Border { Background = ColorOf(Faint), Height = 1 }, 0, 2);
        line.VerticalAlignment = VerticalAlignment.Bottom;
        var panel = Put(_root, Matrix([LaneHeaderWidth, -1], [37, 1, -1, 22]), 0, 3);
        panel.Background = ColorOf(Chrome);
        BuildEditTools(panel);
        BuildTrackNames(panel);
        BuildOverview(panel);
        _scroll.Content = _timeline;
        Put(panel, _scroll, 1, 2);
        _scroll.SizeChanged += (_, _) => { if(!_reframing && _scrubPointer==null)DrawTimeline(); };
        double lastX=0;
        long viewPosition=0;
        SeekPresenter? owner=null;
        var settle=DispatcherQueue.CreateTimer();
        settle.IsRepeating=false;
        settle.Interval=TimeSpan.FromMilliseconds(220);
        bool CanHint()=>Ready && !_dialog && !_opening && !_parked && !_clock.IsRunning &&
            _scrubPointer==null && _quality==2160 && _originalFrames!=null && _seekPresenter!=null &&
            _scroll.ScrollableWidth>0 && _scroll.ViewportWidth>0 && _trackWidth>0 && Edit.Duration>0;
        settle.Tick+=(_,_) =>
        {
            var current=owner;
            owner=null;
            if(current==null || current!=_seekPresenter || viewPosition!=_position || !CanHint())return;
            current.HintViewport(Math.Clamp(T(_scroll.HorizontalOffset+_scroll.ViewportWidth/2),0,Edit.Duration-1));
        };
        _scroll.ViewChanged += (_, _) =>
        {
            if(Math.Abs(_scroll.HorizontalOffset-lastX)>=1)
            {
                lastX=_scroll.HorizontalOffset;
                settle.Stop();
                owner=null;
                if(CanHint())
                {
                    owner=_seekPresenter;
                    viewPosition=_position;
                    settle.Start();
                }
            }
            MapPosition();
            _labelShift.Y = -_scroll.VerticalOffset;
            if(_closed || _reframing)return;
            if(_headerFirst!=FirstRow || _headerLast!=LastRow)RequestLabels();
            if(!_projecting)PinTrackNames(_scroll.HorizontalOffset);
            if(_projecting)
            {
                if(ProjectionNeedsUpdate(_scroll.HorizontalOffset))
                {
                    _projectionDirty=true;
                    QueueTimelineFrame();
                    if(_scrubPointer==null)SettleAfterInput();
                }
                return;
            }
            if (_closed || _scrollPending || _scrubPointer != null || _session == null ||
                Math.Abs(_scroll.HorizontalOffset - _lastViewport) < 230 && Math.Abs(_scroll.VerticalOffset - _verticalOrigin)<54) return;
            _scrollPending = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _scrollPending = false;
                if (_scrubPointer == null && !_projecting && !_closed && (Math.Abs(_scroll.HorizontalOffset-_lastViewport)>=230 || Math.Abs(_scroll.VerticalOffset-_verticalOrigin)>=54)) DrawTimeline();
            });
        };
        _timeline.PointerPressed += TimelineDown;
        _timeline.PointerMoved += TimelineMove;
        _timeline.PointerReleased += TimelineUp;
        _timeline.PointerExited += (_, _) => HideHover();
        _timeline.PointerCaptureLost+=(_,e)=>{if(_scrubPointer==e.Pointer.PointerId)CancelTimelineDrag();};
        _timeline.PointerCanceled+=(_,e)=>{if(_scrubPointer==e.Pointer.PointerId)CancelTimelineDrag();};
        _timeline.DoubleTapped += TimelineDoubleTapped;
        _timeline.RightTapped += TimelineRightTapped;
        // Receive wheel input before ScrollViewer consumes a vertical notch.
        _timeline.PointerWheelChanged+=WheelTimeline;
    }

    private long _hoverStamp=-1;
    private long? _hoverFrame;
    private long DisplayTime => _hoverFrame ?? _position;
    private bool _hoverPending;
    private long _hoverWanted;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hoverTimer;

    private void QueueHoverFrame(long tick)
    {
        if (_seekPresenter==null || _clock.IsRunning || _dialog || _opening || !Ready || _scrubPointer!=null) return;
        tick=Math.Clamp(tick,0,Edit.Duration-1);
        if(_hoverPending && Math.Abs(_hoverWanted-tick)<750) return;
        _hoverWanted=tick;
        _hoverPending=true;
        if(_hoverTimer==null)
        {
            _hoverTimer=DispatcherQueue.CreateTimer();
            _hoverTimer.IsRepeating=false;
            _hoverTimer.Tick+=(_,_)=>ShowHoverFrame();
        }
        if(_hoverTimer.IsRunning)return;
        _hoverTimer.Interval=TimeSpan.FromMilliseconds(_hoverFrame==null ? 32 : 22);
        _hoverTimer.Start();
    }

    private void ShowHoverFrame()
    {
        if(!_hoverPending || !Ready || _dialog || _opening || _clock.IsRunning || _seekPresenter==null) return;
        long tick=_hoverWanted;
        if(!_seekPresenter.Expect(tick,()=>
        {
            if(!_hoverPending || !Ready || _clock.IsRunning) return;
            _hoverFrame=tick;
            _picture.Opacity=1; _layerPoster.Visibility=Visibility.Collapsed;
            RefreshHoverLayers();
        },hover:true)) CancelHoverFrame();
    }

    private void RefreshHoverLayers()
    {
        _now.Text=Stamp(DisplayTime,true);
        CaptionUI(); DialogueUI(); PaintCards(); UpdateKeyHintUI();
    }

    private void CancelHoverFrame(bool keep=false)
    {
        if(!_hoverPending)return;
        _hoverTimer?.Stop();
        _hoverPending=false;
        bool restore=!keep && Ready && !_clock.IsRunning && !_opening &&
            _originalFrames!=null && _seekPresenter?.Displayed==true && _hoverFrame!=null;
        _seekPresenter?.Clear(keep || restore);
        _hoverFrame=null;
        if(restore)SendSeek();
        if(_layerPoster.Child!=null && !_hideVideo)
        { _picture.Opacity=0; _layerPoster.Visibility=Visibility.Visible; }
        if(Ready)RefreshHoverLayers();
    }

    private void HideHover(bool keep=false)
    {
        CancelHoverFrame(keep);
        if (_hoverLine != null) _hoverLine.Visibility = Visibility.Collapsed;
        if (_hoverBadge != null) _hoverBadge.Visibility = Visibility.Collapsed;
    }

    private void TimelineDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!Ready) return;
        var p = e.GetPosition(_timeline);
        if (ShowKeyLane && p.Y >= KeyRow && p.Y < LaneTop)
        {
            Seek(T(p.X)); _ = EditHintTimesAsync(); e.Handled = true; return;
        }
        if (p.Y < 29)
        {
            e.Handled=true;
            if(HitMark(p.X,p.Y) is {} mark)_=NameMarker(new(mark.Stamp,mark.End),mark.Mark);
            else AddPointAt(T(p.X));
            return;
        }
        SwitchTab(Inspector.Clip);
    }

    private void TimelineRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (!Ready || _dialog) return;
        var p = e.GetPosition(_timeline);
        long at = T(p.X);
        var flyout = InterfaceMotion.Menu();
        void Add(string label, Action run, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = label, IsEnabled = enabled };
            item.Click += (_, _) => { flyout.Hide(); run(); };
            flyout.Items.Add(item);
        }
        if(GroupActive && _group.Count>1 && Parts(p.X,p.X,p.Y,p.Y).Any(part=>part.Selection.Contains(part.Id)))
        {
            if(_group.Bounds(Edit) is {} groupSpan)RenderItems(Add,groupSpan);
            if(_group.Layers.Count>0&&_group.Count==_group.Layers.Count)
                Add(Ui("存为标题模板…"),()=>_=SaveSelection(Edit.Layers.Where(l=>_group.Layers.Contains(l.Id)).ToArray()));
            Add(UiF($"复制已选 {_group.Count} 项    Ctrl+C"),()=>CopyTimeline(false));
            Add(Ui("剪切所选    Ctrl+X"),()=>CopyTimeline(true));
            Add(Ui("在后方复制一份    Ctrl+D"),DuplicateTimeline);
            if(_fragment!=null)Add(Ui("粘贴到此处    Ctrl+V"),()=>InsertFragment(_fragment,at));
            Add(UiF($"删除已选 {_group.Count} 项    Delete"), DeleteGroup);
            Add(Ui("取消选择    Esc"), () => { ClearGroup();HighlightSelection(); });
            flyout.ShowAt(_timeline,p);e.Handled=true;return;
        }
        if(GroupActive){ClearGroup();HighlightSelection();}
        if(PickLayer(p.Y,at) is {Card:not null} design)
        {
            _chosenLayer=design.Id;
            Add(Ui("编辑动效"),()=>GoToCard(design));
            Add(Ui("在标题工坊打开…"),()=>_=Workshop(design.Card,design));
            Add(Ui("存为标题模板…"),()=>_=SaveSelection([design]));
            Add(Ui("导出 .dogsctitle…"),()=>_=ExportDesigns(TitlePackage.From(design.Card)));
            Add(Ui("从此处分割"),()=>{GoToCard(design);Seek(at);Change(EditOp.Split);});
            Add(Ui("删除动效"),()=>{GoToCard(design);DeleteFocused();});
            flyout.ShowAt(_timeline,p);e.Handled=true;return;
        }
        if(PickLayer(p.Y,at) is {Kind:LayerType.Video} layer)
        {
            _chosenLayer=layer.Id;
            RenderItems(Add,new(layer.Start,layer.Start+layer.Length));
            Add(Ui("与主画面互换"),()=>_=TransferVideo(TrackAction.Swap,layer.Id,layer.Start),CanTransfer(TrackAction.Swap));
            Add(Ui("移到主轨并顺延后续片段"),()=>_=TransferVideo(TrackAction.InsertMain,layer.Id,layer.Start),CanTransfer(TrackAction.InsertMain));
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add(Ui("机位同步…"),()=>_=SyncDialog(layer,at));
            Add(Ui("编辑画中画"),()=>{ Seek(at); SwitchTab(Inspector.Layers); });
            flyout.ShowAt(_timeline,p);e.Handled=true;return;
        }
        if (ShowKeyLane && p.Y >= KeyRow && p.Y < LaneTop)
        {
            int index = FindHint(at);
            var snapshot = Edit;
            Add(Ui("剪辑按键提示…"), () => { Seek(at); _ = EditHintTimesAsync(); });
            if (index >= 0)
            {
                var hint = KeyWindows()[index];
                Add(Ui("在此分割"), () => ModifyHint(snapshot, index, at), at > hint.Start && at < hint.End);
                Add(hint.Hidden?Ui("显示提示"):Ui("隐藏提示"),()=>ModifyHint(snapshot,index,null,hint with{Hidden=!hint.Hidden}));
                if(hint.Activity==KeyboardActivity.Typing)
                    Add(hint.Muted?Ui("恢复此段打字声"):Ui("静音此段打字声"),()=>ModifyHint(snapshot,index,null,hint with{Muted=!hint.Muted}));
                Add(Ui("删除提示"), () => ModifyHint(snapshot, index, null));
            }
            flyout.ShowAt(_timeline, p); e.Handled = true; return;
        }
        if (p.Y < 29)
        {
            if(HitMark(p.X,p.Y) is {} marker)
            {
                Add(Ui("重命名标记"),()=>_=NameMarker(new(marker.Stamp,marker.End),marker.Mark));
                if(marker.End>marker.Stamp)
                {
                    RenderItems(Add,new(marker.Stamp,marker.End));
                    Add(Ui("设为入点和出点"),()=>SelectMark(marker));
                    Add(Ui("还原为时间点"),()=>SaveMarker(marker.Mark,new(marker.Stamp,marker.Stamp),marker.Mark.Name));
                }
                else Add(Ui("展开为范围    Alt+单击"),()=>SaveMarker(marker.Mark,MarkerTrack.Expand(marker.Stamp,Edit.Duration),marker.Mark.Name));
                Add(Ui("移除此标记"),()=>DeleteMark(marker.Mark));
                flyout.Items.Add(new MenuFlyoutSeparator());
            }
            if(WorkRange is {} renderSpan)RenderItems(Add,renderSpan);
            else if(HitMark(p.X,p.Y)==null)RenderItems(Add,new(0,Edit.Duration));
            foreach(var pair in RangeItems(at))Add(pair.Item1,pair.Item2);
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add(Ui("在此处添加标记"), () => AddPointAt(at));
            if (_marks.Count > 0)
                Add(Ui("清除全部标记"),()=>DeleteMark(null));
            flyout.ShowAt(_timeline, p);
            e.Handled = true;
            return;
        }
        if (p.Y is >= 31 and < 60 && !ShowMotionLane && Edit.Dialogue.At(at) is { } cue)
        {
            SelectCue(cue, false);
            Add(Ui("在播放头拆分字幕"), () => SplitCueAtPlayhead(cue), !_cueLocked);
            Add(Ui("与下一句合并"), () => MergeCueWithNext(cue), !_cueLocked);
            Add(Ui("按语音校准"), () => _ = AlignVoice(), !_cueLocked);
            Add(Ui("复制字幕文字"), () =>
            {
                var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
                pkg.SetText(cue.Lines(true));
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
                Notify(Ui("已复制字幕文字。"));
            });
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add(Ui("删除字幕"), () => DeleteCue(cue), !_cueLocked);
            flyout.ShowAt(_timeline, p);
            e.Handled = true;
            return;
        }
        if (p.Y is >= 62 and < 128)
        {
            int clicked = Edit.Find(at);
            var (rFrom, rTo) = SelectedRange();
            if (clicked < rFrom || clicked > rTo) { _rangeAnchor = null; _session!.Select(clicked); HighlightSelection(); DrawInspector(); }
            (rFrom, rTo) = SelectedRange();
            RenderItems(Add,new(Edit.At(rFrom),Edit.At(rTo)+Edit.Clips[rTo].Length));
            Add(Ui("在鼠标处分割"), () => { Seek(at); Change(EditOp.Split,true); }, !_clipLocked);
            Add(Ui("从此处裁去左侧"),()=>QuickTrim(true,at,true),!_clipLocked);
            Add(Ui("从此处裁去右侧"),()=>QuickTrim(false,at,true),!_clipLocked);
            if (_session!.CanMergeWithNext(clicked - 1))
                Add(Ui("合并与左侧切口"), () => { if (_session.MergeWithNext(clicked - 1)) Changed(Edit.At(_session.Selected)); }, !_clipLocked);
            if (_session.CanMergeWithNext(clicked))
                Add(Ui("合并与右侧切口"), () => { if (_session.MergeWithNext(clicked)) Changed(Edit.At(_session.Selected)); }, !_clipLocked);
            flyout.Items.Add(new MenuFlyoutSeparator());
            var cut=Edit.Clips[clicked];
            long start=Edit.At(clicked);
            Add(Ui("复制到画中画 · 静音"),()=>_=TransferVideo(TrackAction.CopyInset,cut.Id,start),CanTransfer(TrackAction.CopyInset));
            Add(Ui("移到画中画并合拢主轨"),()=>_=TransferVideo(TrackAction.MoveInset,cut.Id,start),
                CanTransfer(TrackAction.MoveInset) && cut.Length<=Edit.Duration-cut.Length);
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add(Ui("复制片段    Ctrl+C"), () => CopyTimeline(false,true));
            Add(Ui("剪切片段    Ctrl+X"), () => CopyTimeline(true,true),!_clipLocked);
            if (_fragment!=null)Add(Ui("粘贴到此处    Ctrl+V"),()=>InsertFragment(_fragment,at));
            if (_clipboardClip is { } copied)
            {
                Add(Ui("粘贴片段    Ctrl+V"), () => { if (CanWrite(true,false) && _session.CopyAfter(copied)) Changed(Edit.At(_session.Selected)); else Notify(Ui("当前工程中没有这段素材。")); }, !_clipLocked);
                Add(Ui("粘贴属性…    Ctrl+Shift+V"), () => _ = PasteAttributesDialogAsync(), !_clipLocked);
                if(_copiedLayout!=null)Add(Ui("仅粘贴 → 背景、布局与样机"),()=>
                {
                    if(_session.PasteAttributesRange(copied,rFrom,rTo,false,false,false,layout:_copiedLayout))Changed(_position);
                },!_clipLocked);
                Add(Ui("仅粘贴 → 音量"), () => { if (_session.PasteAttributesRange(copied, rFrom, rTo, true, false, false)) Changed(_position); }, !_clipLocked);
                if (copied.Pointer != null)
                    Add(Ui("仅粘贴 → 鼠标跟随"), () =>
                    {
                        if (_session.PasteAttributesRange(copied, rFrom, rTo, false, true, false, id => _assets.TryGetValue(id, out var a) && a.Pointer != null))
                            Changed(_position);
                    }, !_clipLocked);
            }
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add(Ui("复制一份    Ctrl+D"), () => Change(EditOp.Duplicate), !_clipLocked);
            Add(Ui("删除片段    Delete"), () => Change(EditOp.Delete), !_clipLocked && Edit.Clips.Count > 1);
            Add(Ui("导出选中范围    Alt+X"), () => _ = ExportDialog(true));
            flyout.ShowAt(_timeline, p);
            e.Handled = true;
        }
    }

    private double X(long ticks) => Lead + ticks * _trackWidth / Math.Max(1.0, Edit.Duration);
    private long T(double x) => TimelineViewport.Time(x-Lead,_trackWidth,Edit.Duration);

    private bool _laneWasMotion;
    private readonly Microsoft.UI.Xaml.Shapes.Path _cacheLine=new(){IsHitTestVisible=false,Fill=ColorOf(0x309C7B)};
    private readonly Microsoft.UI.Xaml.Shapes.Path _referenceLine=new(){IsHitTestVisible=false,Fill=ColorOf(0x71839C)};
    private int _coverageQueued;
    private void CoverageChanged(OriginalFrames index)
    {
        if(Interlocked.Exchange(ref _coverageQueued,1)!=0)return;
        if(!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
        {
            Interlocked.Exchange(ref _coverageQueued,0);
            if(!_closed && !_projecting)DrawCoverage();
        }))Interlocked.Exchange(ref _coverageQueued,0);
    }

    private void DrawCoverage()
    {
        DrawPrepared();
        _cacheLine.Data=_referenceLine.Data=null;
        if(!Ready || _quality!=2160 || _originalFrames==null || _trackWidth<=0)return;
        DrawCoverage(_referenceLine,_originalFrames.Accelerated());
        DrawCoverage(_cacheLine,_originalFrames.Coverage());
    }

    private void DrawCoverage(Microsoft.UI.Xaml.Shapes.Path line,PreviewPage[] pages)
    {
        if(pages.Length==0)return;
        double left=Math.Max(0,_scroll.HorizontalOffset-345);
        double right=_scroll.HorizontalOffset+Math.Max(200,_scroll.ActualWidth)+345;
        var geometry=new GeometryGroup();
        int first=Edit.Find(T(left)),last=Edit.Find(T(right));
        long origin=Edit.At(first);
        IEnumerable<Cut> VisibleCuts()
        {
            for(int i=first;i<=last;i++)
            {
                var c=Edit.Clips[i];
                yield return new Cut(c.Id,c.SourceId,c.Start,c.Length);
            }
        }
        foreach(var span in PreviewPages.Covered(VisibleCuts(),pages))
        {
            if(X(origin+span.Start)>right)break;
            if(X(origin+span.End)<left)continue;
            double x=Math.Max(left,X(origin+span.Start));
            geometry.Children.Add(new RectangleGeometry{Rect=new Windows.Foundation.Rect(x,0,
                Math.Max(1,Math.Min(right,X(origin+span.End))-x),2)});
        }
        line.Data=geometry;
    }

    // Rail navigation can change the active subtitle without changing the
    // media, zoom or track structure. Keep decoder thumbnails, waveforms
    // and dense clip bitmaps mounted on this path only.
    private bool RefreshRailSelection(Inspector previous)
    {
        static bool Neutral(Inspector page) => page is Inspector.Canvas or Inspector.Audio or Inspector.Assistant
            or Inspector.Captions or Inspector.Titles;
        if(!Ready || _projecting || !ReferenceEquals(_timelineModel,Edit) || _cursor==null || _scrubPointer!=null ||
            !Neutral(previous) || !Neutral(_tab) || _inlineTitleVisible || _trackWidth<=0 ||
            Math.Abs(ViewWidth*_scaleFactor-_trackWidth)>.5)return false;
        if((previous==Inspector.Captions || _tab==Inspector.Captions) && Edit.Dialogue.Cues.Count>0)
            DrawDialogueLane(Edit,Math.Max(0,_lastViewport-345),_lastViewport+Math.Max(200,_scroll.ActualWidth)+345);
        HighlightSelection();
        PlaceCursor();
        return true;
    }

    private void DrawTimeline()
    {
        if (_closed) return;
        _stripPending=false;
        EndProjection();
        DrawOverview();
        if(_scrubPoints!=null && (_session==null || !ReferenceEquals(_pointState.Model,Edit)))DropScrubIndex();
        _timelineModel=null;
        _inlineTitleVisible=false;
        ArrangeLanes();
        _spatialBars.Clear();
        _stripFaces.Clear();
        _smallSelection = null;
        _packed = 0;
        _highlighted = -1;
        _lastViewport = _scroll.HorizontalOffset;
        double low = Math.Max(0, _lastViewport - 345);
        double high = _lastViewport + Math.Max(200, _scroll.ActualWidth) + 345;
        _timeline.Children.Clear();
        _snapLine=null;_indicated=null;
        _cursor = null;
        _trimMask = null;
        _trackWidth = ViewWidth*_scaleFactor;
        _timeline.Width = _trackWidth + Lead * 2;
        Pin(_timeline, new Border { Width = _timeline.Width, Height = 1, Background = ColorOf(Faint) }, 0, 29);
        if (_session == null)
        {
            _captionChips.Children.Clear();
            _cueFaces.Clear();
            _pinnedNames.Clear();
            _laneRaster.Dispose();
            _denseRaster.Dispose();
            _timing.Text = "";
            var box = Tile(0xF0F2F5, 8); box.Width = _trackWidth; box.Height = 64;
            box.Child = Copy(Ui("将视频拖到这里，或点击「添加」"), 12, Sub);
            ((TextBlock)box.Child).HorizontalAlignment = HorizontalAlignment.Center;
            Pin(_timeline, box, Lead, 63);
            return;
        }
        var edit = Edit;
        _timing.Text = UiF($"{edit.Clips.Count} 个片段    /    {Stamp(edit.Duration, true)}");
        Pin(_timeline,_referenceLine,0,28);
        Pin(_timeline,_cacheLine,0,28);
        Pin(_timeline,_preparedLine,0,24);
        DrawCoverage();
        double seconds = edit.Duration / 90000d;
        double step=RulerStep();
        int firstMark=Math.Max(0,(int)Math.Floor((low-140-Lead)/_trackWidth*seconds/step));
        for (int n = firstMark; n * step < seconds; n++)
        {
            double x = Lead + n * step * _trackWidth / seconds;
            if (x > _timeline.Width - 43 || x > high) break;
            if (x < low - 140) continue;
            var stamp=Stamp((long)Math.Round(n*step*90000),step<1);
            if(x+stamp.Length*6.6+6<=_timeline.Width)
            {
                var mark=ClockText(stamp,10.5,Sub,550);
                Pin(_timeline,mark,x+5,1);
            }
            for (int k = 0; k < 4; k++)
            {
                double px = x + k * step * _trackWidth / seconds / 4;
                if (px > _timeline.Width - Lead) break;
                Pin(_timeline, new Border { Width = 1, Height = k == 0 ? 6 : 3, Background = ColorOf(0xC3CAD3), IsHitTestVisible = false }, px, k == 0 ? 23 : 26);
            }
        }
        DrawMarkers(low,high);
        DrawWork();
        int remaining = 180;
        int first = edit.Find(T(low)), last = edit.Find(T(high));
        // At this scale the smallest cuts are only a few pixels wide. Rasterize them
        // into a single, viewport-sized strip. Hit testing still uses 90 kHz time.
        int origin = (int)low;
        int pixels = Math.Clamp((int)Math.Ceiling(Math.Min(high, _timeline.Width)) - origin, 1, 8192);
        const int rows = 126;
        bool dense=false;
        for (int index = first; index <= last; index++)
        {
            EditClip clip = edit.Clips[index];
            double left = X(edit.At(index));
            double naturalWidth = clip.Length * _trackWidth / edit.Duration;
            if (naturalWidth <= 14 && left < origin + pixels)
            {
                if(!dense){_denseRaster.Begin(pixels,rows);dense=true;}
                _packed++;
                int x = Math.Clamp((int)Math.Floor(left) - origin, 0, pixels - 1);
                int stop = Math.Clamp((int)Math.Floor(left + naturalWidth) - origin - (naturalWidth >= 3 ? 1 : 0), x + 1, pixels);
                if (clip.Caption != null) _denseRaster.Fill(x, stop, 0, 22, 0xFFB1CCFA);
                _denseRaster.Fill(x, stop, 30, 64, index % 2 == 0 ? 0xFF344E76u : 0xFF43628Bu);
                _denseRaster.Fill(x, stop, 99, 24, !_soundView && clip.Spatial != null ? 0xFFB5C9F6u :
                    _assets[clip.SourceId].HasAudio && clip.Volume > .001 ? 0xFFB3E6DAu : 0xFFE2E7EFu);
                continue;
            }
            double fullLeft=left;
            left=Math.Max(left,low);
            double width=Math.Max(2,Math.Min(fullLeft+naturalWidth-2,high)-left);
            var strip = Tile(0xD5DEEB, 7);
            strip.Height = 64; strip.Width = width; strip.IsHitTestVisible = false;
            var inner = new Grid { CornerRadius = new CornerRadius(6), Background = ColorOf(0x253858) };
            strip.Child = inner;
            if (width >= 12 && !clip.HasMask && _thumbs.TryGetValue(clip.SourceId, out var frames) && frames.Length > 0 && remaining > 0)
            {
                var imageRail = Matrix();
                int count = Math.Clamp((int)Math.Ceiling(width / 104), 1, Math.Min(remaining, 48));
                remaining -= count;
                for (int n = 0; n < count; n++)
                {
                    imageRail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    double at = clip.Start + clip.Length*(left-fullLeft+width*(n+.5)/count)/naturalWidth;
                    int thumb = Math.Clamp((int)(frames.Length * at / _assets[clip.SourceId].Duration), 0, frames.Length - 1);
                    Put(imageRail, new Image { Source = frames[thumb], Stretch = Stretch.UniformToFill }, n);
                }
                inner.Children.Add(imageRail);
            }
            if (width > 60)
            {
                var label = Badge(UiF($"第 {index + 1} 段"));
                label.VerticalAlignment = VerticalAlignment.Top; label.HorizontalAlignment = HorizontalAlignment.Left;
                label.Margin = new Thickness(6);
                inner.Children.Add(label);
            }
            if (width > 134)
            {
                var duration = Badge($"{clip.Length / 90000d:0.#}s");
                duration.VerticalAlignment = VerticalAlignment.Top; duration.HorizontalAlignment = HorizontalAlignment.Right;
                duration.Margin = new Thickness(6);
                inner.Children.Add(duration);
            }
            if (clip.Caption is { } caption && !ShowMotionLane && Edit.Dialogue.Cues.Count == 0)
            {
                _inlineTitleVisible=true;
                CueChip(left,width,caption.Value,_tab==Inspector.Titles && index==_session.Selected);
            }
            if (_soundView) DrawWaveform(left, clip, width,fullLeft,naturalWidth);
            Pin(_timeline, strip, left, 63);
            _stripFaces.Add(index, strip);
            strip.BorderBrush = ColorOf(0xC9D1DF);
            strip.BorderThickness = new Thickness(.5);
            if (!_soundView) DrawCameraSpan(clip,fullLeft,naturalWidth,edit.At(index),low,high);
        }
        _denseCaptions=false;
        if(!ShowMotionLane && edit.Dialogue.Cues.Count>0)
        {
            var cues=edit.Dialogue.Cues;
            for(int i=edit.Dialogue.Next(T(low));i<cues.Count && X(cues[i].Start)<high;i++)
            {
                int a=(int)X(cues[i].Start)-origin,b=(int)X(cues[i].End)-origin;
                if(b-a>8)continue;
                if(!dense){_denseRaster.Begin(pixels,rows);dense=true;}
                _denseCaptions=true;
                _denseRaster.Fill(a,Math.Max(a+1,b-1),0,25,_dark?0xFF393A40u:0xFFDFE2E7u);
            }
        }
        if(dense)
        {
            _denseRaster.Commit();
            Pin(_timeline,new Image{Source=_denseRaster.Bitmap,Width=pixels,Height=rows,Stretch=Stretch.Fill,IsHitTestVisible=false},origin,33);
            _smallSelection = Pin(_timeline, new Border { Height = 64, Background = ColorOf(0x65B4FF), IsHitTestVisible = false }, 0, 63);
        }
        else _denseRaster.Dispose();
        if(edit.Dialogue.Cues.Count>0 && !ShowMotionLane)
        {
            _captionChips.Width=_timeline.Width;
            _captionChips.Height=60;
            Pin(_timeline,_captionChips,0,0);
        }
        DrawDialogueLane(edit, low, high);
        DrawHintLane(low, high);
        DrawLayerLanes(edit, low, high);
        Pin(_timeline,_selectionPlane,0,0);
        HighlightSelection();
        _trimMask = Pin(_timeline, new Border
        {
            Height = 64,
            Background = ColorOf(0x081023, 152),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        }, Lead, 63);
        _cursor = Pin(_timeline, new Canvas { Width = 11, Height = _timeline.Height, IsHitTestVisible = false }, 0, 0);
        _lastHeadX=double.NaN;
        Canvas.SetZIndex(_cursor,6);
        Canvas.SetZIndex(_trimMask,4);
        Canvas.SetZIndex(_selectionPlane,3);
        // The time labels and the movable cap occupy different rows of
        // the ruler. No per-frame remeasurement or shifting of tick labels.
        Pin(_cursor,new Border { Width=1.5,Height=_timeline.Height-24,Background=ColorOf(AccentBlue) },4.75,24);
        var headCap=Pin(_cursor,Tile(Blue,3),0,15);
        headCap.Width=11;headCap.Height=12;
        var headDot = Tile(White, 2); headDot.Width = 3; headDot.Height = 3;
        headCap.Child = headDot;
        _hoverLine = Pin(_timeline, new Border { Width = 1, Height = _timeline.Height - 2, Background = ColorOf(Sub, 110), IsHitTestVisible = false, Visibility = Visibility.Collapsed }, 0, 2);
        _hoverText = ClockText("", 10.5, White, 550);
        _hoverBadge = Pin(_timeline, new Border { Background = ColorOf(0x181B22, 220), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 1, 4, 1), Child = _hoverText, IsHitTestVisible = false, Visibility = Visibility.Collapsed }, 0, 2);
        PlaceCursor();
        DrawReviewSpan();
        _timelineModel=edit;
    }

    private void HighlightSelection()
    {
        foreach (var pair in _stripFaces)
        {
            pair.Value.BorderBrush = ColorOf(0xC9D1DF);
            pair.Value.BorderThickness = new Thickness(.5);
        }
        DrawGroup();
        if(GroupActive)
        {
            if(_smallSelection!=null)_smallSelection.Visibility=Visibility.Collapsed;
            return;
        }
        _highlighted = _session?.Selected ?? -1;
        var (rFrom, rTo) = SelectedRange();
        if (_smallSelection != null && _session != null)
        {
            double width = _session.Selection.Length * _trackWidth / Edit.Duration;
            _smallSelection.Visibility = width <= 14 ? Visibility.Visible : Visibility.Collapsed;
            _smallSelection.Width = Math.Clamp(width,2,14);
            Canvas.SetLeft(_smallSelection, X(Edit.At(_highlighted)));
        }
        for (int i = rFrom; i <= rTo; i++)
        {
            if (_stripFaces.TryGetValue(i, out var selected))
            {
                selected.BorderBrush = ColorOf(Blue);
                selected.BorderThickness = new Thickness(_tab == Inspector.Captions && i == _highlighted ? 0 : 2);
            }
        }
    }

    private void TimelineDown(object sender, PointerRoutedEventArgs e)
    {
        if(!Ready || _scrubPointer!=null || _mapPointer!=null)return;
        var first=e.GetCurrentPoint(_scroll);
        bool hand=_pointerMode==2 || first.Properties.IsMiddleButtonPressed;
        if(!first.Properties.IsLeftButtonPressed && !first.Properties.IsMiddleButtonPressed)return;
        SettleView();
        if(!_timeline.CapturePointer(e.Pointer))return;
        HideHover(keep:!hand && _pointerMode==0 && !KeyIsDown(Windows.System.VirtualKey.Control));
        DismissGesture();
        _scrubPointer=e.Pointer.PointerId;
        _continue=Playing && !hand;
        var p=e.GetCurrentPoint(_timeline).Position;
        long at=T(p.X);
        _edge=0;
        ArmDrag(first.Position,at);
        if(hand)
        {
            SuspendFollow();
            _handOffset=_scroll.HorizontalOffset;_handX=first.Position.X;
            _edge=4;e.Handled=true;return;
        }
        PausePlayback();
        _snapPlayhead=_position;
        if(BeginMarker(p.X,p.Y)){e.Handled=true;return;}
        _knobHeld=p.Y is >=12 and <=30 && Math.Abs(p.X-X(_position))<=9;
        if(_knobHeld)at=_position;
        if(StartGroup(p)){e.Handled=true;return;}
        if(GroupActive){ClearGroup();HighlightSelection();}
        var beforeTab=_tab;
        var beforeAnchor=_rangeAnchor;
        var index = _session!.Selected;
        var x1 = X(Edit.At(index)); var x2 = X(Edit.At(index) + _session.Selection.Length);
        if (ShowKeyLane && p.Y >= KeyRow && p.Y < LaneTop && FindHint(at) is int indexHint && indexHint >= 0)
        {
            BeginHintMove(indexHint, p.X, at);
            e.Handled = true;
            return;
        }
        if (!_soundView && !_hideMotion && p.Y is >=131 and <158 && StartSpatialDrag(p.X,at))
        {
            e.Handled=true; return;
        }
        if (PickLayer(p.Y,at) is { } overlay)
        {
            BeginLayerMove(overlay,p.X,p.Y,at); e.Handled = true; return;
        }
        if (p.Y is >= 62 and < 128 && (_pointerMode == 1 || KeyIsDown(Windows.System.VirtualKey.Menu)))
        {
            _scrubPointer = null;
            DismissGesture();
            _timeline.ReleasePointerCapture(e.Pointer);
            Seek(at);
            Change(EditOp.Split,true);
            e.Handled = true;
            return;
        }
        if (p.Y is >= 31 and < 60 && ShowMotionLane)
        {
            var found = Edit.Layers.LastOrDefault(l => l.Card != null && at >= l.Start && at < l.Start + l.Length);
            if (found != null) { _chosenLayer = found.Id; _tab = Inspector.Motion; }
        }
        else if (p.Y is >= 31 and < 60)
        {
            var cue = Edit.Dialogue.At(at);
            if (cue != null)
            {
                _cueId = cue.Id;
                _movingCue = cue;
                if (!_cueLocked && X(cue.End) - X(cue.Start) > 18)
                {
                    if (Math.Abs(p.X - X(cue.Start)) <= 7) _edge = -3;
                    if (Math.Abs(p.X - X(cue.End)) <= 7) _edge = 3;
                }
                _newBoundary = _edge < 0 ? cue.Start : cue.End;
                _shelf = Inspector.Captions;
                _tab = Inspector.Captions;
            }
            else if (Edit.Dialogue.Cues.Count == 0) _tab = Inspector.Titles;
        }
        if (!_clipLocked && p.Y is >= 62 and < 128 && x2 - x1 > 32)
        {
            if (Math.Abs(p.X - x1) <= 7) _edge = -1;
            else if (Math.Abs(p.X - x2) <= 7) _edge = 1;
        }
        _trimTicks = 0;
        if (_edge == 0)
        {
            int targetClip = Edit.Find(at);
            if (p.Y is >= 62 and < 128 && KeyIsDown(Windows.System.VirtualKey.Shift))
            {
                _rangeAnchor ??= _session.Selected;
                _session.Select(targetClip);
            }
            else
            {
                _rangeAnchor = null;
                _session.Select(targetClip);
            }
            if(p.Y is >=62 and <128 && _pointerMode==0 && !KeyIsDown(Windows.System.VirtualKey.Shift) &&
               CanTransfer(TrackAction.MoveInset) && !Working && _take==null)
            {
                if(_session.Selection.Length<=Edit.Duration-_session.Selection.Length)_liftCut=_session.Selection.Id;
                _liftOffset=at-Edit.At(_session.Selected);
                // Upper grip/label band is for reordering. Keep the lower
                // filmstrip and the ruler available for ordinary scrubbing.
                if(p.Y<88 && Edit.Clips.Count>1 && _session.Selection.Length*_trackWidth/Edit.Duration>=14)
                    _pickup=_session.Selected;
            }
            var layer = PickLayer(p.Y, at);
            if (layer != null) { _chosenLayer = layer.Id; _tab = layer.Card == null ? Inspector.Layers : Inspector.Motion; }
            else if (p.Y >= 131 && p.Y < 158)
            {
                var selected = _session.Selection;
                _editSpatial = !_soundView && SpatialShot.Active(selected.Spatial,selected.Start + at - Edit.At(_session.Selected)) != null;
                bool zoom=!_soundView && !_editSpatial && selected.Pointer?.Moves?.Any(m=>
                    m.Start<=selected.Start+at-Edit.At(_session.Selected) && m.End>selected.Start+at-Edit.At(_session.Selected))==true;
                if(zoom)_maskMode=false;
                _tab = _soundView ? Inspector.Audio : _editSpatial || zoom ? Inspector.Effects : Inspector.Pointer;
                _framingClip = _session.Selection.Pointer is { Mode: not LensMode.CursorOnly } ? _session.Selection.Id : null;
            }
            else if (p.Y >= 62 && p.Y < 129 && _tab is Inspector.Captions or Inspector.Layers or Inspector.Motion) _tab = Inspector.Canvas;
            Seek(at);
            // Ruler clicks change the playhead and selection, never the filmstrip.
            // Only an actual lane/tab change needs a complete visual rebuild.
            if(beforeTab!=_tab || layer!=null || p.Y is >=31 and <60 || p.Y is >=131 and <158)
                DrawTimeline();
            else if(index!=targetClip || beforeAnchor!=_rangeAnchor) HighlightSelection();
            if(beforeTab!=_tab || beforeAnchor!=_rangeAnchor || index!=targetClip ||
                _tab is Inspector.Effects or Inspector.Captions or Inspector.Layers or Inspector.Pointer)
                DrawInspector();
        }
        e.Handled = true;
    }

    private void TimelineMove(object sender, PointerRoutedEventArgs e)
    {
        if (!Ready) return;
        var pos = e.GetCurrentPoint(_timeline).Position;
        if (_scrubPointer != e.Pointer.PointerId)
        {
            if(_projecting || _pendingScale!=null)return;
            // Hover previews never change the committed playhead.
            if (_scrubPointer == null && _hoverLine != null && _hoverBadge != null && _hoverText != null)
            {
                double hx = Math.Clamp(pos.X, Lead, Lead + _trackWidth);
                _hoverLine.Translation=new((float)hx,0,0);
                double left=_scroll.HorizontalOffset;
                _hoverBadge.Translation=new((float)Math.Clamp(hx+4,left+2,Math.Max(left+2,left+_scroll.ActualWidth-80)),0,0);
                long tick=T(hx);
                if(_hoverLine.Visibility!=Visibility.Visible || _hoverStamp!=tick/900)
                {
                    _hoverStamp=tick/900;
                    _hoverText.Text=Stamp(tick,true);
                }
                if(pos.X>=Lead && pos.X<=Lead+_trackWidth) QueueHoverFrame(tick);
                else CancelHoverFrame();
                _hoverLine.Visibility = _hoverBadge.Visibility = Visibility.Visible;
            }
            return;
        }
        SampleDrag(e.GetCurrentPoint(_scroll).Position);
        e.Handled=true;
    }

    private void UpdateDrag(Windows.Foundation.Point pos)
    {
        if(_edge==MarkerEdge){MoveMarker(pos.X);return;}
        if(_edge is BoxEdge or GroupEdge){DragGroup(pos,_edge);return;}
        if(_edge==0 && _pickup>=0)
        {
            if(pos.Y is >=62 and <149)
            {
                if(_dropGuide!=null)_dropGuide.Visibility=Visibility.Collapsed;
                if(Math.Abs(pos.X-_pressView.X-_handOffset)>=4 || _slot>=0)LiftClip(pos);
                return;
            }
            if(_slot>=0){ReturnLift();EndSnap();}
        }
        if(_edge==0 && _liftCut!=null && pos.Y>=149){ShowTransfer(pos,false);return;}
        if(_edge==5 && _dragPart==0 && _dragLayer?.Kind==LayerType.Video && pos.Y is >=62 and <128 &&
            CanTransfer(TrackAction.InsertMain)){ShowTransfer(pos,true);return;}
        if(_dropGuide!=null)_dropGuide.Visibility=Visibility.Collapsed;
        long tick=HandleTime(pos.X);
        if(_edge==7){DragSpatial(tick);return;}
        if(_edge==6){MoveHint(tick);return;}
        if(_edge==5){MoveLayer(tick);return;}
        if(_edge==0)
        {
            long time=Snap(tick,_knobHeld?_snapPlayhead:_pressTick);
            if(time!=_position)Seek(time);
            DragReadout(time,31,Stamp(time,true));
            return;
        }
        int n = _session!.Selected;
        long start = Edit.At(n), end = start + _session.Selection.Length;
        if (Math.Abs(_edge) == 3 && _movingCue is { } cue)
        {
            var list = Edit.Dialogue.Cues;
            int i = Edit.Dialogue.Next(cue.Start);
            if (i >= list.Count) return;
            long left = i == 0 ? 0 : list[i - 1].End;
            long right = i + 1 == list.Count ? Edit.Duration : list[i + 1].Start;
            long min = Math.Min(3000, cue.Length);
            _newBoundary = _edge < 0 ? Snap(tick,cue.Start,0,left,cue.End-min)
                : Snap(tick,cue.End,0,cue.Start+min,right);
            if (_cueFaces.TryGetValue(cue.Id, out var face))
            {
                BoundDragFace(face,_edge<0?_newBoundary:cue.Start,_edge<0?cue.End:_newBoundary);
            }
            long target=_edge<0?_newBoundary:Math.Max(cue.Start,_newBoundary-1);
            if(target!=_position)Seek(target);
            DragReadout(_newBoundary,32,Stamp(_newBoundary,true));return;
        }
        long minimum=Math.Min(end-start,EditSession.Minimum);
        long at = _edge<0 ? Snap(tick,start,0,start,end-minimum)
            : Snap(tick,end,0,start+minimum,end);
        _trimTicks = _edge < 0 ? at - start : end - at;
        if (_trimMask != null)
        {
            BoundDragFace(_trimMask,_edge<0?start:at,_edge<0?at:end);
            _trimMask.Visibility = _trimTicks>0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if(at!=_position)Seek(at);
        DragReadout(at,62,$"{Stamp(end-start-_trimTicks,true)}   −{Stamp(_trimTicks,true)}");
    }

    private void TimelineUp(object sender, PointerRoutedEventArgs e)
    {
        if (_scrubPointer != e.Pointer.PointerId) return;
        if(!Ready || !ReferenceEquals(_dragModel,Edit)){CancelTimelineDrag();return;}
        int edge = _edge;
        var p=e.GetCurrentPoint(_timeline).Position;
        if(edge is not (MarkerEdge or BoxEdge or GroupEdge))
            SampleDrag(e.GetCurrentPoint(_scroll).Position,release:true);
        var lift=_liftCut;
        int pickup=_pickup,slot=_slot;
        bool drop=_dropGuide?.Visibility==Visibility.Visible && p.X>=Lead && p.X<Lead+_trackWidth &&
            p.Y>=_scroll.VerticalOffset && p.Y<=_scroll.VerticalOffset+_scroll.ActualHeight && p.Y<=_timeline.Height;
        _scrubPointer = null;
        _timeline.ReleasePointerCapture(e.Pointer);
        e.Handled=true;
        try
        {
            CommitDrag(edge,p,pickup,slot,lift,drop);
        }
        finally
        {
            _edge=0;
            if(_trimMask!=null)_trimMask.Visibility=Visibility.Collapsed;
            if((_projecting || _stripPending) && !_closed)DrawTimeline();
        }
    }

    private void CommitDrag(int edge,Windows.Foundation.Point p,int pickup,int slot,Guid? lift,bool drop)
    {
        if(edge==MarkerEdge)
        {
            FinishMarker(p.X);
            if(_continue && Ready && !_opening)Play();
            return;
        }
        if(edge is BoxEdge or GroupEdge)
        {
            FinishGroup(p,edge);
            if(_continue && Ready && !_opening)Play();
            return;
        }
        bool dragged=_dragStarted;
        DismissGesture();
        if(slot>=0 && slot!=pickup && Ready && _session!.Selected==pickup && CanTransfer(TrackAction.MoveInset) &&
            p.Y is >=62 and <149 && p.X>=_scroll.HorizontalOffset && p.X<=_scroll.HorizontalOffset+_scroll.ActualWidth)
        {
            if(_session.Move(slot-pickup))
            {
                _rangeAnchor=null;
                Changed(Edit.At(slot)+Math.Clamp(_liftOffset,0,_session.Selection.Length-1));
                return;
            }
        }
        if(drop && Ready)
        {
            if(edge==0 && lift is { } id && p.Y>=149)
            {
                _=TransferVideo(TrackAction.MoveInset,id,Math.Max(0,T(p.X)-_liftOffset));
                return;
            }
            if(edge==5 && p.Y is >=62 and <128 && _dragLayer is { } item)
            {
                _dragLayer=_dragPreview=null;
                DrawTimeline();
                _=TransferVideo(TrackAction.InsertMain,item.Id,Snap(T(p.X)));
                return;
            }
        }
        if (Ready && (_seeking || _seekPresenter!=null) && edge==0) { _seekSerial++; SendSeek(); }
        if (edge == 7)
        {
            FinishSpatialDrag();
            if(_continue) Play();
            return;
        }
        if (edge == 6)
        {
            CommitHintMove();
            if (_continue) Play();
            return;
        }
        if (edge == 5)
        {
            var next=_dragPreview;
            if (Ready && _dragLayer is { } initial && next!=null && initial!=next && Edit.Layers.Contains(initial) && _session!.SetLayer(next))
                Changed(Math.Min(next.Start,Edit.Duration));
            else DrawTimeline();
            _dragLayer=_dragPreview=null;
            if(_continue) Play();
            return;
        }
        if (edge == 4) { SuspendFollow(); return; }
        if (Math.Abs(edge) == 3 && Ready && _movingCue is { } moving)
        {
            var updated = edge < 0 ? moving with { Start = _newBoundary } : moving with { End = _newBoundary };
            if(updated!=moving)CommitDialogue(Edit.Dialogue.With(updated));
            else DrawTimeline();
            if(dragged && (_seeking || _seekPresenter!=null)){_seekSerial++; SendSeek();}
            _movingCue = null;DrawInspector();
        }
        else if (Math.Abs(edge)==1 && _trimTicks > 0 && Ready)
        {
            long before = Edit.At(_session!.Selected);
            if (_session.Trim(edge < 0 ? _trimTicks : 0, edge > 0 ? _trimTicks : 0)) Changed(before);
            else
            {
                Notify(Ui("片段需至少保留一帧。"));
                _seekSerial++;SendSeek();
            }
        }
        else if (_continue) Play();
        else if(dragged && Math.Abs(edge)==1 && Ready && (_seeking || _seekPresenter!=null))
        {
            _seekSerial++; SendSeek();
        }
    }

    private bool _stripPending;
    private void StripChanged()
    {
        // Several progressive tiles may arrive on the same display frame.
        // If drag or zoom owns the rail, its final layout picks them up.
        _stripPending=true;
        if(Ready && _scrubPointer==null && !_projecting)QueueTimelineFrame();
    }

    private int _thumbGeneration;
    private CancellationTokenSource _thumbnailSet = new();

    private void ResetThumbnails()
    {
        StopTimelineWork();
        _rangeAnchor = null;
        _thumbGeneration++;
        ResetProxies();
        _thumbnailSet.Cancel(); _thumbnailSet.Dispose(); _thumbnailSet = new();
        _thumbQueue.Clear();
        _thumbs.Clear();
        _peaks.Clear();
        _cueCache.Clear();
        _textCache.Clear();
    }

    private void StartThumbnails(VideoAsset asset)
    {
        if (!_thumbQueue.Add(asset.Id)) return;
        _ = DecodeThumbs(asset, _thumbGeneration);
    }

    private async Task DecodeThumbs(VideoAsset asset, int generation)
    {
        try
        {
            await _decodeSlots.WaitAsync(_thumbCancel.Token);
            try
            {
                if (generation != _thumbGeneration) return;
                var pool = new List<ImageSource>();
                int sources = Math.Max(1, _assets.Count);
                int w = sources>128 ? 80 : sources>32 ? 112 : 160;
                int h = Math.Clamp((int)Math.Round((double)w * asset.Height / asset.Width), 36, w*13/8);
                // Divide a 32 MiB soft decoded-pixel budget across source files.
                int limit = Math.Clamp((32*1024*1024)/(w*h*4*sources),1,16);
                int count = Math.Min(limit,Math.Clamp((int)Math.Ceiling(asset.Duration/90000d*1.5),5,16));
                using var cancel=CancellationTokenSource.CreateLinkedTokenSource(_thumbCancel.Token,_thumbnailSet.Token);
                var job=QueueProxy(asset);
                var input=job==null?asset:(await job.WaitAsync(cancel.Token)??asset);
                if((long)input.Width*input.Height>2560*1440)count=Math.Min(count,5);
                // The full-resolution index already visits these frames. Publish
                // its strip progressively instead of opening a second 4K decoder.
                if(
#if BAICUT_DIAGNOSTICS
                    !_disableIndex &&
#endif
                    _originalFrames is { } index && index.Source==input && w==160 && h==index.ThumbHeight && limit>=5)
                {
                    for(int n=0;n<5;n++)
                    {
                        var frame=await index.Thumbnail(n).WaitAsync(cancel.Token);
                        if(_closed || generation!=_thumbGeneration || !_assets.ContainsKey(asset.Id))return;
                        if(frame==null)break;
                        var bitmap=new WriteableBitmap(w,h);
                        using(var stream=bitmap.PixelBuffer.AsStream())stream.Write(frame);
                        bitmap.Invalidate();
                        pool.Add(bitmap);
                        _thumbs[asset.Id]=pool.ToArray();
                        StripChanged();
                        if(pool.Count>0)UpdateShelfCover(asset,pool[0]);
                    }
                    // A bounded index on a long file may not visit every
                    // sample. Keep its strip instead of decoding 4K twice.
                    if(pool.Count!=0)return;
                }
                var decoded = await TimelineThumbnails.LoadAsync(input,w,h,count,cancel.Token);
                if (_closed || generation!=_thumbGeneration || !_assets.ContainsKey(asset.Id)) return;
                if (decoded!=null)
                {
                    foreach(var frame in decoded)
                    {
                        var bitmap=new WriteableBitmap(w,h);
                        using (var stream=bitmap.PixelBuffer.AsStream()) stream.Write(frame);
                        bitmap.Invalidate();
                        pool.Add(bitmap);
                    }
                    _thumbs[asset.Id]=pool.ToArray();
                    StripChanged();
                    if(pool.Count>0)UpdateShelfCover(asset,pool[0]);
                    Program.Trace($"Native strip {count} tiles");
                    return;
                }
                var source = asset.Original();
                for (int n = 0; n < count && !_closed; n++)
                {
                    var pos = EditSession.Time((long)(asset.Duration * (n + .5) / count));
                    using var stream = await source.GetThumbnailAsync(pos, w, h, VideoFramePrecision.NearestFrame);
                    if (_closed || generation != _thumbGeneration) return;
                    var image = new BitmapImage { DecodePixelWidth = w };
                    await image.SetSourceAsync(stream);
                    pool.Add(image);
                    if (n == 0 || n == count - 1)
                    {
                        if (_closed || generation != _thumbGeneration || !_assets.ContainsKey(asset.Id)) return;
                        _thumbs[asset.Id] = pool.ToArray();
                        StripChanged();
                        if(pool.Count>0)UpdateShelfCover(asset,pool[0]);
                    }
                }
            }
            finally { _decodeSlots.Release(); }
        }
        catch (Exception ex) { Program.Trace("Thumbnail " + ex.Message); }
    }
}
