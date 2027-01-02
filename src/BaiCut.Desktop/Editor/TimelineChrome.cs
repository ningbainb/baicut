using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private int _pointerMode;
    private double _handX, _handOffset;
    private bool _soundView, _clipLocked, _hideVideo, _hideMotion, _hideOverlay, _attachLanes = true;
    private CaptionCue? _movingCue;
    private readonly Dictionary<Guid, Border> _cueFaces = [];
    private readonly StackPanel _toolsMode = Rail(1);
    private readonly StackPanel _stripMode = Rail(1);
    private readonly TranslateTransform _labelShift = new();
    private const int LaneHeaderWidth=94;
    private readonly Canvas _laneLabels = new();
    private readonly Grid _mapBar = new();
    private readonly Border _mapViewport = new()
    {
        BorderBrush = ColorOf(Sub),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3),
        HorizontalAlignment = HorizontalAlignment.Left,
        IsHitTestVisible = false
    };
    private readonly Border _mapHead = Tile(Blue);
    private Button _quickLeft=null!,_quickRight=null!;
    private string QuickTip(bool left)=>(left?Ui("裁去左侧  "):Ui("裁去右侧  "))+KeyLabel(KeyFor(left?"cutLeft":"cutRight"));

    private void UpdateCutLabels()
    {
        foreach(var (control,label) in new[]{(_splitButton,UiF($"在播放头分割  {KeyLabel(KeyFor("split"))}")),
            (_quickLeft,QuickTip(true)),(_quickRight,QuickTip(false))})
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control,label);
            ToolTipService.SetToolTip(control,label);
        }
    }

    private Button _snapKey = null!, _visibilityKey = null!;

    private void ToggleMagnet()
    {
        _snapping=!_snapping;
        EndSnap();
        SavePreferences();
        Modes();
    }

    private void BuildEditTools(Grid panel)
    {
        var top = Put(panel, Matrix([0, -1, 0])); Grid.SetColumnSpan(top, 2);
        top.Margin = new Thickness(8, 0, 9, 0); top.Background = ColorOf(Chrome);
        var tools = Put(top, Rail(2));
        static Border Divider()
        {
            var line=Line(true);
            line.Height=16;
            line.Margin=new Thickness(4,0,4,0);
            return line;
        }
        void Media(Button key) { tools.Children.Add(key); _needsMedia.Add(key); }
        tools.Children.Add(_toolsMode);
        tools.Children.Add(Divider());
        _undoKey = Glyph("undo", Ui("撤销  Ctrl+Z"), () => History(false), 15, 26, Sub);
        _redoKey = Glyph("redo", Ui("重做  Ctrl+Y"), () => History(true), 15, 26, Sub);
        tools.Children.Add(_undoKey); tools.Children.Add(_redoKey); tools.Children.Add(Divider());
        Media(_splitButton = Glyph("split", UiF($"在播放头分割  {KeyLabel(KeyFor("split"))}"), () => Change(EditOp.Split), 14, 26));
        Media(_quickLeft=Glyph("trimLeft",QuickTip(true),()=>Change(EditOp.CutLeft),17,26));
        Media(_quickRight=Glyph("trimRight",QuickTip(false),()=>Change(EditOp.CutRight),17,26));
        Media(Glyph("copy", Ui("复制片段或所选范围  Ctrl+D"), DuplicateTimeline, 14, 26));
        Media(Glyph("trash", Ui("删除选中项  Delete"), DeleteFocused, 16, 26));
        Media(Glyph("bookmark", Ui("在当前位置添加标记"), AddPoint, 16, 26));
        _workButton=ActionKey(Copy("I/O",11.8,Text,620),Ui("入点、出点与区间操作"),()=>Menu(_workButton!,RangeItems(_position)),34,26,Chrome,6);
        Media(_workButton);
        Button plus = null!;
        plus = Glyph("plus", Ui("添加视频、图片、文字或音频"), () => Menu(plus, AddItems()), 17, 26);
        tools.Children.Add(plus);
        Media(Glyph("\uE720", Ui("从播放头录制旁白，启用麦克风"), () => _ = BeginTake(false), 14, 26));
        tools.Children.Add(Divider());
        var ai=Rail(5);
        ai.Children.Add(Mark("sparkle",16,AccentBlue));
        var aiText=Copy(Ui("AI 剪辑"),InterfaceStyle.Control,Text,600);
        ai.Children.Add(aiText);
        var assistant=ActionKey(ai,Ui("AI 剪辑  Ctrl+K"),()=>SwitchTab(Inspector.Assistant),77,28);
        tools.Children.Add(assistant);
        top.SizeChanged+=(_,args)=>
        {
            bool compact=args.NewSize.Width<920;
            aiText.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            assistant.Width=compact?28:77;
            tools.Spacing=compact?1:2;
        };
        var right = Put(top, Rail(3), 2); right.Children.Add(_stripMode);
        _snapKey = Glyph("magnet", UiF($"时间线吸附  {KeyLabel(KeyFor("magnet"))}"), ToggleMagnet, 15, 25);
        _visibilityKey = Glyph("eye", Ui("显示或隐藏叠加轨标记"), () => { ClearGroup(); _attachLanes = !_attachLanes; Modes(); DrawTimeline(); }, 16, 25);
        right.Children.Add(_snapKey); right.Children.Add(_visibilityKey); right.Children.Add(Divider());
        right.Children.Add(Glyph("fit", Ui("显示完整时间线"), () => _zoom.Value = 1, 14, 23, Sub));
        right.Children.Add(Glyph("minus", Ui("缩小时间线"), () => _zoom.Value = Math.Max(1, _zoom.Value - 1), 13, 20, Sub));
        _zoom.Foreground = ColorOf(Blue); _zoom.Width = 83;
        var redraw = DispatcherQueue.CreateTimer(); redraw.Interval = TimeSpan.FromMilliseconds(32); redraw.IsRepeating = false;
        redraw.Tick += (_, _) => { DrawTimeline(); FollowCursor(true); };
        _zoom.ValueChanged += (_, _) => { if (!redraw.IsRunning) redraw.Start(); };
        right.Children.Add(TrackControl(_zoom));
        right.Children.Add(Glyph("plus", Ui("放大时间线"), () => _zoom.Value = Math.Min(_zoom.Maximum, _zoom.Value + 1), 13, 20, Sub));
        right.Children.Add(Glyph("\uE765", Ui("键盘快捷键"), () => _ = Help(), 14, 23, Sub));
        Modes();
        var separator = Put(panel, Line(), 0, 1); Grid.SetColumnSpan(separator, 2);
    }

    private IEnumerable<(string, Action)> AddItems()
    {
        yield return (Ui("添加视频     Ctrl+I"), () => _ = ChooseFiles(true));
        yield return (Ui("从手机复制视频…"), () => _ = NewCatalogProject(true,Ready));
        if (!Ready) yield break;
        yield return (Ui("手机视频作为画中画…"),()=>_=NewCatalogProject(true,inset:true));
        yield return (Ui("添加画中画"), () => _ = ImportTrack(false));
        yield return (Ui("添加音频"), () => _ = ImportTrack(true));
        yield return (Ui("添加标题"), () => { SwitchTab(Inspector.Titles); AddTitle(Ui("新标题")); });
        yield return (Ui("添加字幕"), InsertDialogue);
        yield return (Ui("鼠标跟随"), () => SwitchTab(Inspector.Pointer));
        yield return (Ui("添加镜头"), () => SwitchTab(Inspector.Effects));
        yield return (Ui("添加文字动效"), () => AddCard(Templates[0]));
        yield return (Ui("导入 HTML 步骤卡"), () => _ = ImportMotion());
    }

    private void DeleteFocused()
    {
        if (!Ready || _dialog) return;
        if(GroupActive){DeleteGroup();return;}
        if (_tab == Inspector.Captions)
        {
            if (CurrentCue is { } line) DeleteCue(line);
            else Notify(Ui("请选择要删除的字幕。"));
            return;
        }
        if (_tab == Inspector.Titles && _session!.Selection.Caption != null) { if (_session.SetText(null)) Changed(_position); return; }
        if (_tab is Inspector.Layers or Inspector.Motion && _chosenLayer is { } id && _session!.RemoveLayer(id)) { _chosenLayer = null; Changed(_position); return; }
        Change(EditOp.Delete);
    }

    private void Modes()
    {
        foreach (var rail in new[] { _toolsMode, _stripMode })
        {
            rail.Children.Clear(); rail.Background = ColorOf(Well); rail.CornerRadius = new CornerRadius(8); rail.Padding = new Thickness(2);
        }
        var icons = new[] { "pointer", "\uE8C6", "hand", "marquee" };
        var tips = new[] { UiF($"选择与裁剪  {KeyLabel(KeyFor("select"))}"), UiF($"切割工具  {KeyLabel(KeyFor("blade"))}"), UiF($"抓手平移时间线  {KeyLabel(KeyFor("hand"))}"), UiF($"跨轨框选与整组移动  {KeyLabel(KeyFor("marquee"))}") };
        for (int i = 0; i < icons.Length; i++)
        {
            int n = i;
            _toolsMode.Children.Add(Glyph(icons[i], tips[i], () => SetSelectionTool(n), 14, 23, n == _pointerMode ? Text : Sub, n == _pointerMode ? Raised : Well));
        }
        foreach (bool voice in new[] { false, true })
        {
            bool active = _soundView == voice;
            _stripMode.Children.Add(Glyph(voice ? "wave" : "\uE91B", voice ? Ui("显示声音波形") : Ui("显示画面缩略图"),
                () => { _soundView = voice; Modes(); DrawTimeline(); }, 14, 23, active ? Text : Sub, active ? Raised : Well));
        }
        _snapKey.Background = ColorOf(_snapping ? Tint : Chrome); _snapKey.Content = Mark("magnet", 15, _snapping ? Blue : Sub);
        _visibilityKey.Background = ColorOf(_attachLanes ? Tint : Chrome); _visibilityKey.Content = Mark(_attachLanes ? "eye" : "eyeOff", 16, _attachLanes ? Blue : Sub);
    }

    private void BuildTrackNames(Grid panel)
    {
        _laneLabels.Background = ColorOf(Chrome);
        var mask=Put(panel,new Grid(),0,2);
        mask.SizeChanged+=(_,_)=>mask.Clip=new RectangleGeometry{ Rect=new Windows.Foundation.Rect(0,0,mask.ActualWidth,mask.ActualHeight) };
        _laneLabels.RenderTransform=_labelShift;
        Put(mask,_laneLabels);
        _laneLabels.SizeChanged += (_, _) => Labels();
        Labels();
    }

    private void Labels()
    {
        _laneLabels.Children.Clear();
        void Add(double y, string icon, string title, Action click, bool locked, Action? toggle, bool shown, Action? visibility)
        {
            // The lock and eye are separate columns. Removing an optional
            // action must not move any of the other targets.
            var row=Matrix([-1,19,19]);
            row.Width=LaneHeaderWidth-2;row.Height=24;
            var pair=Matrix([13,-1]);pair.ColumnSpacing=3;pair.Margin=new Thickness(3,0,1,0);
            Put(pair,Mark(icon,12,BodyInk));
            Put(pair,Copy(title,10.5,Text,550),1);
            var name=Put(row,ActionKey(pair,title,click,0,24));
            name.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            if(toggle==null)Grid.SetColumnSpan(name,2);
            else Put(row,ActionKey(Mark(locked?"\uE72E":"\uE785",11,locked?AccentBlue:Sub),
                Ui("锁定或解锁")+title,toggle,0,24,radius:6),1);
            if(visibility!=null)
                Put(row,ActionKey(Mark(shown?"eye":"eyeOff",14,Sub),
                    Ui("显示或隐藏")+title,visibility,0,24,radius:6),2);
            Pin(_laneLabels,row,1,y);
        }
        Add(2, "layers", Ui("轨道"), () => Menu(_visibilityKey, PanelMenu()), false, null, true, null);
        if (ShowMotionLane)
            Add(33, "sparkle", Ui("动效"), () => SwitchTab(Inspector.Motion), false, null, _motionPlane.Visibility == Visibility.Visible, () =>
            {
                _motionPlane.Visibility = _motionPlane.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                _editPlane.Visibility = _motionPlane.Visibility; Labels();
            });
        else Add(33, "subtitle", Ui("字幕"), () => SwitchTab(Inspector.Captions), _cueLocked, () => { ClearGroup(); _cueLocked = !_cueLocked; Labels(); HighlightSelection(); DrawInspector(); },
            _session?.Current.Dialogue.Visible != false, () => { if (Ready && !_cueLocked) { CommitDialogue(Edit.Dialogue.Toggle()); Labels(); } });
        Add(83, "media", Ui("画面"), () => SwitchTab(Inspector.Clip), _clipLocked, () => { ClearGroup(); _clipLocked = !_clipLocked; Labels(); HighlightSelection(); }, !_hideVideo, () =>
        {
            _hideVideo = !_hideVideo;
            _picture.Visibility = _layerPoster.Visibility = _hideVideo ? Visibility.Collapsed : Visibility.Visible;
            if (!_hideVideo && _layerPoster.Child == null) _layerPoster.Visibility = Visibility.Collapsed;
            Notify(_hideVideo ? Ui("主画面已在预览中隐藏，不影响导出。") : Ui("主画面已显示。")); Labels();
        });
        Add(132, _soundView ? "wave" : "focus", _soundView ? Ui("声音") : Ui("运镜"), () => SwitchTab(_soundView ? Inspector.Audio : Ready && _assets[_session!.Selection.SourceId].Pointer != null ? Inspector.Pointer : Inspector.Effects),
            false, null, !_hideMotion, () => { _hideMotion = !_hideMotion; Labels(); DrawTimeline(); });
        if (ShowKeyLane) Add(KeyRow, "\uE765", Ui("按键"), () => _ = EditHintTimesAsync(), false, null, true, null);
        if (_hideOverlay || !_attachLanes || _overlayRows.Count==0)
        {
            if (_laneLabels.ActualHeight>LaneTop+13) Add(LaneTop,"projects",Ui("叠加"),()=>SwitchTab(Inspector.Layers),false,null,!_hideOverlay,()=>
                { _attachLanes=true; _hideOverlay=!_hideOverlay; DrawTimeline(); Labels(); Modes(); });
            return;
        }
        for (int i=FirstRow;i<LastRow;i++)
        {
            var lane=_overlayRows[i];
            string name=LaneName(lane.Kind)+(lane.Number==1 ? "" : lane.Number.ToString());
            Add(LaneTop+LaneStep*i,lane.Items[0].AudioOnly ? "wave" : "projects",name,()=>
            {
                var item=lane.Hit(_position) ?? lane.Items[0];
                _chosenLayer=item.Id;
                SwitchTab(item.Card==null ? Inspector.Layers : Inspector.Motion);
                Seek(item.Start); FollowCursor(true);
            },false,null,true, i==0 ? ()=>{ _hideOverlay=true; DrawTimeline(); Labels(); } : null);
        }
    }

    private void BuildOverview(Grid panel)
    {
        var row = Put(panel, Matrix([LaneHeaderWidth, -1]), 0, 3); Grid.SetColumnSpan(row, 2);
        row.BorderThickness = new Thickness(0, 1, 0, 0); row.BorderBrush = ColorOf(Faint);
        Put(row, Copy(Ui("全览"), 10, Sub)).Margin = new Thickness(10, 0, 0, 0);
        Put(row, _mapBar, 1).Margin = new Thickness(Lead, 5, Lead, 5);
        _mapBar.Background = ColorOf(Well); _mapBar.CornerRadius = new CornerRadius(3);
        var bands = Matrix(rows: [-1, 2, -1]); bands.Margin = new Thickness(1);
        var a = Put(bands, Tile(Sub, 1)); var b = Put(bands, Tile(0xB8B9BE, 1), 0, 2);
        _mapBar.Children.Add(bands); _mapBar.Children.Add(_mapViewport); _mapBar.Children.Add(_mapHead);
        _mapHead.Width = 1.5; _mapHead.HorizontalAlignment = HorizontalAlignment.Left;
        _mapBar.SizeChanged += (_, _) => MapPosition();
        _mapBar.PointerPressed += (_, e) =>
        {
            if (!Ready || !_mapBar.CapturePointer(e.Pointer)) return;
            PausePlayback();
            SetMapValue(e.GetCurrentPoint(_mapBar).Position.X);
        };
        _mapBar.PointerMoved += (_, e) => { if (_mapBar.PointerCaptures?.Count > 0) SetMapValue(e.GetCurrentPoint(_mapBar).Position.X); };
        _mapBar.PointerReleased += (_, e) => _mapBar.ReleasePointerCapture(e.Pointer);
    }

    private void SetMapValue(double x)
    {
        if (!Ready) return;
        Seek((long)(Math.Clamp(x / Math.Max(1, _mapBar.ActualWidth), 0, 1) * Edit.Duration)); FollowCursor(true);
    }
    private void MapPosition()
    {
        if (_mapBar.ActualWidth < 1) return;
        double w = _mapBar.ActualWidth;
        _mapViewport.Width = w / Math.Max(1, _zoom.Value);
        _mapViewport.Margin = new Thickness(Math.Min(w - _mapViewport.Width, w * _scroll.HorizontalOffset / Math.Max(1, _trackWidth)), 0, 0, 0);
        _mapHead.Margin = new Thickness(_session == null ? 0 : Math.Max(0, w * _position / Edit.Duration), 0, 0, 0);
    }
}
