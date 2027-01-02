using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using WinKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow : Window
{
    private readonly nint _hwnd;
    private readonly Grid _root = Matrix(rows: [40, -1, 2, 232]);
    private readonly Grid _body = Matrix([48, 0, -1, 248]);
    private readonly Grid _inspector = new();
    private readonly Grid _stage = new();
    private readonly MediaPlayerElement _video = new() { AreTransportControlsEnabled = false, AutoPlay = false, Stretch = Stretch.Uniform };
    private readonly Border _canvas = Tile(0x141720, 9);
    private readonly TextBlock _title = Copy(Ui("新建剪辑"), 12.5, Text, 650);
    private readonly TextBlock _status = Copy("", 11.5, Sub);
    private readonly Border _toastBox = Tile(0x192334, 10);
    private readonly TextBlock _toastText = Copy("", 13, White, 520);
    private readonly ProgressRing _busy = new() { Width = 30, Height = 30, Foreground = ColorOf(AccentBlue), Visibility = Visibility.Collapsed };
    private readonly Dictionary<Guid, VideoAsset> _assets = [];
    private readonly Dictionary<Inspector, Button> _nav = [];
    private Inspector? _shelf;
    private bool _hideRight, _focusMode, _dark, _snapping = true;
    private double? _customTimeline;
    private readonly DispatcherQueueTimer _clock;
    private readonly List<Button> _needsMedia = [];
    private EditSession? _session;
    private EditSnapshot? _savedState;
    private string _name = Ui("新建剪辑"), _folder = RecorderSettings.DefaultFolder();
    private string? _project;
    private bool _closed, _loading, _dialog, _allowClose;
    private DispatcherQueueTimer? _noticeTimer;
    private bool _leavingNotice,_insertNotice;
    private long _position;
    private Inspector _tab = Inspector.Canvas;
    private Button _undoKey = null!, _redoKey = null!, _exportKey = null!, _saveKey = null!;
    private FrameworkElement _welcome = null!;
    private enum Inspector { Library, Canvas, Clip, Captions, Audio, Marks, Layers, Effects, Titles, Assistant, Design, Soundtrack, Pointer, Opening, Motion, Mask, ClipList }
    private bool Dirty => _session != null && (_metadataChange || _savedState != _session.Current);
    private EditSnapshot Edit => _session!.Current;
    private bool Ready => !_closed && _session != null && !_loading;

    internal EditorWindow(bool studioOnly=false)
    {
        Title = Ui("BaiCut · 剪辑");
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        BaiCutBrand.Apply(this);
        _root.Background = ColorOf(Chrome);
        _root.RequestedTheme = ElementTheme.Light;
        Content = _root;
        _clock = DispatcherQueue.CreateTimer();
        _studioOnly = studioOnly;
        if (studioOnly)
        {
            _root.RowDefinitions.Clear();
            _root.Background = ColorOf(Paper);
            return;
        }
        if (AppWindow.Presenter is OverlappedPresenter frame) frame.SetBorderAndTitleBar(true, false);
        Put(_root, _body, 0, 1);
        ReadPreferences();
        BuildHeader();
        BuildNav();
        BuildTranscript();
        BuildAssistant();
        BuildStage();
        Put(_body, _inspector, 3);
        BuildTimeline();
        BuildWorkspaceHandles();
        SetupTakeControls();
        _inspector.Background = ColorOf(Chrome);
        _inspector.BorderBrush = ColorOf(Faint);
        _inspector.BorderThickness = new Thickness(1, 0, 0, 0);
        _toastBox.HorizontalAlignment = HorizontalAlignment.Center;
        _toastBox.VerticalAlignment = VerticalAlignment.Bottom;
        _toastBox.Margin = new Thickness(20, 0, 20, 66);
        _toastBox.MaxWidth = 540;
        _toastBox.Child = _toastText;
        _toastBox.Padding = new Thickness(17, 10, 17, 10);
        _toastBox.Visibility = Visibility.Collapsed;
        _toastBox.IsHitTestVisible = false;
        _toastText.TextWrapping = TextWrapping.Wrap;
        Put(_root, _toastBox, 0, 1);
        _clock.Interval = TimeSpan.FromMilliseconds(20);
        _clock.Tick += (_, _) => PlaybackTick();
        // Own Space before a focused shelf button consumes it as a click.
        // Leave text input, open dialogs and the project library to WinUI.
        _root.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler(DismissSource),true);
        _root.PreviewKeyDown+=(_,e)=>
        {
            if(_board!=null){if(e.Key==WinKey.Space)_board.Key(e);return;}
            if(_sourceMonitor is {} source&&!_dialog&&_root.XamlRoot!=null&&
               FocusManager.GetFocusedElement(_root.XamlRoot) is not (TextBox or RichEditBox or PasswordBox))
            {
                if(!KeyIsDown(WinKey.Control)&&!KeyIsDown(WinKey.Menu)&&source.Key(e.Key,e.KeyStatus.WasKeyDown))
                {e.Handled=true;return;}
                if(e.Key is not (WinKey.Tab or WinKey.Enter or WinKey.Control or WinKey.Shift or WinKey.Menu))ReturnToEdit();
            }
            if(_clipBrowser!=null&&!_dialog&&_guideOverlay==null&&_catalogWindow==null&&
                (e.Key==WinKey.Escape||e.Key==WinKey.F&&KeyIsDown(WinKey.Control)&&KeyIsDown(WinKey.Shift)))
            {
                if(e.Key==WinKey.Escape&&_clipBrowser.ClearSearch()){e.Handled=true;return;}
                e.Handled=true;if(!e.KeyStatus.WasKeyDown)ToggleClipIndex();return;
            }
            if(e.Key!=WinKey.Space||_closed||_loading||_dialog||_guideOverlay!=null||_catalogWindow!=null||
               _take!=null||!Ready||_root.XamlRoot==null||KeyIsDown(WinKey.Control)||KeyIsDown(WinKey.Menu))return;
            if(e.OriginalSource is TextBox or RichEditBox or PasswordBox ||
                FocusManager.GetFocusedElement(_root.XamlRoot) is TextBox or RichEditBox or PasswordBox)return;
            e.Handled=true;
            if(!e.KeyStatus.WasKeyDown)TogglePlay();
        };
        _root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnEditorKey), true);
        _root.AllowDrop = true;
        _root.DragOver += (_, e) =>
        {
            if(_dragSource!=null)
            {
                e.Handled=true;
                if(SourceDrop(e) is {} where)
                {
                    e.AcceptedOperation=DataPackageOperation.Copy;
                    e.DragUIOverride.Caption=Ui("插入")+"  "+Stamp(where,true);
                }
                return;
            }
            if(_board!=null)
            {
                if(_board.Accepts(e)) {e.AcceptedOperation=DataPackageOperation.Copy;e.DragUIOverride.Caption=Ui("放到创作板");}
                e.Handled=true;return;
            }
            if (_guideOverlay != null) { e.Handled = true; return; }
            if(_dragArt!=null&&Ready&&_catalogWindow==null)
            {
                var at=e.GetPosition(_canvas);
                if(at.X>=0&&at.X<=_canvas.ActualWidth&&at.Y>=0&&at.Y<=_canvas.ActualHeight)
                {
                    e.AcceptedOperation=DataPackageOperation.Copy;e.DragUIOverride.Caption=Ui("叠加到画面");return;
                }
            }
            if ((_dragTitle!=null||_dragArt!=null) && Ready && _catalogWindow==null)
            {
                var point=e.GetPosition(_scroll);
                if(point.X>=0 && point.X<_scroll.ActualWidth && point.Y>=0 && point.Y<_scroll.ActualHeight)
                {
                    e.AcceptedOperation=DataPackageOperation.Copy;
                    e.DragUIOverride.Caption=Ui("在此处添加标题");
                }
                return;
            }
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = Ui("添加到 BaiCut 时间线");
            }
        };
        _root.Drop += async (_, e) =>
        {
            if(_dragSource is {} source)
            {
                e.Handled=true;var at=SourceDrop(e);_dragSource=null;
                if(at!=null)await PlaceSource(source,at);
                return;
            }
            if(_board is {} board){e.Handled=true;await board.Drop(e);return;}
            if (_guideOverlay != null) { e.Handled = true; return; }
            if(_dragArt is {} book&&Ready&&_catalogWindow==null)
            {
                var saved=_dragPersonal;_dragArt=null;_dragPersonal=null;e.Handled=true;
                var at=e.GetPosition(_canvas);
                if(at.X>=0&&at.X<=_canvas.ActualWidth&&at.Y>=0&&at.Y<=_canvas.ActualHeight)
                {
                    var pos=((int)(at.X*100/_canvas.ActualWidth),(int)(at.Y*100/_canvas.ActualHeight));
                    await WithTemplate(book,saved,b=>PlaceTitle(b,false,null,pos));
                }
                else
                {
                    var target=T(e.GetPosition(_timeline).X);
                    await WithTemplate(book,saved,b=>PlaceTitle(b,_standalone,target));
                }
                return;
            }
            if(_dragTitle is { } title && Ready && _catalogWindow==null)
            {
                e.Handled=true;
                AddTitle(title.Text,title.Face,T(e.GetPosition(_timeline).X));
                return;
            }
            if (_loading || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            try
            {
                var location=e.GetPosition(_scroll);
                bool merge=_catalogWindow==null && Ready && location.X>=0 && location.X<=_scroll.ActualWidth && location.Y>=0 && location.Y<=_scroll.ActualHeight;
                var items = await e.DataView.GetStorageItemsAsync();
                if (items.Count == 1 && items[0] is StorageFolder mac && mac.Name.EndsWith(".dogscproject",StringComparison.OrdinalIgnoreCase))
                {
                    await ImportMany([Path.Combine(mac.Path,"project.json")],appendProject:merge);
                    return;
                }
                var selected=items.OfType<StorageFile>().ToArray();
                if(selected.Any(NeedsLocalCopy))
                {
                    await NewCatalogProject(true,Ready && _catalogWindow==null,selected);
                    return;
                }
                string[] paths=selected.Select(f=>f.Path).ToArray();
                if(paths.Length>0&&paths.All(p=>p.EndsWith(".dogsctitle",StringComparison.OrdinalIgnoreCase)))
                {await ImportDesigns(paths);return;}
                if (Ready && _catalogWindow==null && !_dialog && paths.Length == 1)
                {
                    string ext = Path.GetExtension(paths[0]).ToLowerInvariant();
                    if (ext is ".html" or ".htm" or ".dmhtml") { await ImportMotion(paths[0]); return; }
                    if (ext == ".srt") { await ImportSrt(paths[0]); return; }
                    if (Photos.Contains(ext) || Sounds.Contains(ext))
                    {
                        _dialog = true;
                        PausePlayback();
                        try { await AddLayer(paths[0], Photos.Contains(ext) ? LayerType.Photo : LayerType.Audio, _position); }
                        finally { _dialog = false; }
                        return;
                    }
                }
                await ImportMany(paths,append:_catalogWindow==null,appendProject:merge);
            }
            catch (Exception ex) { Notify(ex.Message); }
        };
        _root.SizeChanged += (_, _) => { FitWorkspace(); FitStage(); };
        _stage.SizeChanged += (_, _) => FitStage();
        AppWindow.Changed += (_,_) =>
        {
            bool minimized=AppWindow.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Minimized};
            if(minimized)_sourceMonitor?.Suspend();
            ParkPreview(minimized||_sourceMonitor!=null||_board?.Parked==true||_catalogWindow!=null);
        };
        AppWindow.Closing += (sender, e) =>
        {
            if (_allowClose || Program.EditorCheck != null) return;
            if(_board is {} board&&(board.Dirty||board.Busy))
            {
                e.Cancel=true;
                if(!board.Busy&&!_dialog)DispatcherQueue.TryEnqueue(async ()=>{if(await board.Flush()&&!_closed&&!board.Busy)Close();});
                return;
            }
            if (_assistantStop != null || _voiceStop != null)
            {
                e.Cancel = true;
                _assistantStop?.Cancel();
                _voiceStop?.Cancel();
                Notify(Ui("已停止后台任务，工程仍保持打开。"));
                return;
            }
            if (_talking != null) { e.Cancel = true; _talking.Hide(); return; }
            if (_take != null || _takeBusy) { e.Cancel = true; _ = FinishTake(true); return; }
            if (_exportCancel != null) { e.Cancel = true; Notify(Ui("请先取消或完成导出。")); return; }
            if (Dirty || _dialog || _loading)
            {
                e.Cancel = true;
                if (!_dialog && !_loading) DispatcherQueue.TryEnqueue(async () =>
                {
                    if (await CanLeave()) { _allowClose = true; Close(); }
                });
            }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            ReleaseCaption();
            ReturnToEdit(false);StopShelfArchive();
            _board?.Dispose();_board=null;
            StopTimelineWork();
            _=DisconnectWorkspace(false);_videoJobs.Dispose();
            StopRender();ForgetReview();
            HideGuide();
            CloseCatalog();
            ClearRecovery();
            _clock.Stop();
            _noticeTimer?.Stop();
            StopHover();
            _activityTimer?.Stop();
            _exportCancel?.Cancel();
            _thumbCancel.Cancel();
            _assistantStop?.Cancel();
            _voiceStop?.Cancel();
            InteractionAudio.StopAudition();
            SaveConversation();
            CleanupSnapshots();
            ReleasePlayer();
            ResetProxies();
        };
        RememberLabels();
        Activated+=(_,a)=>
        {
            if(a.WindowActivationState!=WindowActivationState.Deactivated&&!_closed&&!_loading&&!_dialog&&
               !Working&&_take==null&&!Playing&&UiText.Reload())RefreshLanguage();
        };
        if (_dark) { _dark = false; ToggleAppearance(); }
        UpdateEditor();
    }

    internal void ShowEditor(string? path)
    {
        var work = Native.WorkArea(0);
        var dpi = Native.GetDpiForWindow(_hwnd) / 96d;
        int width = Math.Min((int)(1440 * dpi), (int)(work.Width * .96));
        int height = Math.Min((int)(910 * dpi), (int)(work.Height * .955));
        int x = work.Left + (work.Width - width) / 2, y = work.Top + (work.Height - height) / 2;
        if (Program.EditorCheck != null) { x = -5000; y = -2800; width = (int)(1170 * dpi); height = (int)(765 * dpi); }
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(840 * dpi);
            p.PreferredMinimumHeight = (int)(600 * dpi);
        }
        Activate();
#if BAICUT_DIAGNOSTICS
        if (Program.EditorCheck is { } test) { _ = CheckEditorAsync(test); return; }
#endif
        _ = AppUpdates.OnIdle(() => !_closed && !_loading && !Working && !_dialog && _take == null &&
            !_takeBusy && !_clock.IsRunning && _exportCancel == null, () =>
            {
                RefreshCatalog();
                Notify(Ui("发现新版本，可在项目库或剪辑设置中更新。"));
            }, () => _closed);
        if(Program.ControlSession is {} id){BeginWorkspace(id,false);return;}
        bool board=Program.StartInBoard||Environment.GetEnvironmentVariable(BoardStore.Open)=="1";
        Environment.SetEnvironmentVariable(BoardStore.Open,null);
        if (!string.IsNullOrWhiteSpace(path)) _ = board?StartBoard(path):ImportMany([path]);
        else
        {
            OpenCatalog();
            ShowIntroduction();
        }
    }

    private FeedbackContext? _exportContext;
    private void OpenUpdates()=>UpdateWindow.Open(this,_dark,UpdateBlock);
    private void OpenFeedback()
    {
        PausePlayback();
        UpdateWindow.Feedback(this,_dark,UpdateBlock,_exportContext??new FeedbackContext("editor"));
    }
    private string? UpdateBlock()
    {
        if (_closed || _loading || _dialog || _take != null || _takeBusy || _exportCancel != null || Working || _talking != null)
            return Ui("请先完成录制、导出或后台任务，并关闭其他对话框。");
        if (Dirty||_board?.Dirty==true||_board?.Busy==true) return Ui("工程有未保存的更改。请先按 Ctrl+S 保存，再回来安装。");
        return null;
    }

    private void StartRecorder()
    {
        try
        {
            var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
            info.Environment[BoardStore.Launch]=_project!=null&&_catalogWindow==null?AppStorage.StorePath(_project):"";
            using var handle=Process.Start(info);
        }
        catch (Exception error) { Notify(error.Message); }
    }

    private void UpdateEditor()
    {
        if (_closed) return;
        CheckTimelineScope();
        QueuePreparation();
        if (!_loading) QueueRecovery();
        _title.Text = _name;
        Title = UiF($"{_name} · BaiCut 剪辑");
        UpdateSaveLabel();
        RefreshWelcome();
        _welcome.Visibility = _session == null ? Visibility.Visible : Visibility.Collapsed;
        _canvas.Visibility = _session == null ? Visibility.Collapsed : Visibility.Visible;
        _busy.Visibility = _loading ? Visibility.Visible : Visibility.Collapsed;
        _busy.IsActive = _loading;
        Enable(_saveKey, Ready);
        Enable(_exportKey, Ready);
        Enable(_undoKey, Ready && _session!.CanUndo);
        Enable(_redoKey, Ready && _session!.CanRedo);
        foreach (var key in _needsMedia) Enable(key, Ready);
        DrawInspector();
        DrawTimeline();
        FitStage();
        PositionUI();
    }

    private void Notify(string text)
    {
        if (_closed || string.IsNullOrEmpty(text)) return;
        if (_studioOnly) { _studioNotice=text; return; }
        _insertNotice=false;
        if(_noticeTimer==null)
        {
            _noticeTimer=DispatcherQueue.CreateTimer();
            _noticeTimer.IsRepeating=false;
            _noticeTimer.Tick+=(_,_)=>{
                if(_closed)return;
                if(_leavingNotice || !InterfaceMotion.Allowed)
                {
                    _toastBox.Visibility=Visibility.Collapsed;
                    _leavingNotice=false;
                    return;
                }
                _leavingNotice=true;
                InterfaceMotion.Leave(_toastBox);
                _noticeTimer.Interval=TimeSpan.FromMilliseconds(InterfaceMotion.LeaveMilliseconds);
                _noticeTimer.Start();
            };
        }
        _noticeTimer.Stop();
        bool entering=_toastBox.Visibility!=Visibility.Visible || _leavingNotice;
        _leavingNotice=false;
        _toastText.Text = text;
        _toastBox.Opacity = 1;
        _toastBox.Visibility = Visibility.Visible;
        if(entering)InterfaceMotion.Cue(_toastBox,146,4);
        _noticeTimer.Interval=TimeSpan.FromMilliseconds(2600);
        _noticeTimer.Start();
    }

    private static readonly Dictionary<string, WinKey> DefaultKeys = new()
    {
        ["split"] = WinKey.S,
        ["delete"] = WinKey.D,
        ["cutLeft"] = WinKey.Q,
        ["cutRight"] = WinKey.W,
        ["marker"] = WinKey.M,
        ["marquee"] = WinKey.G,
        ["compare"] = (WinKey)220,
        ["focus"] = WinKey.F,
        ["in"] = WinKey.I,
        ["out"] = WinKey.O,
        ["select"] = WinKey.A,
        ["blade"] = WinKey.B,
        ["hand"] = WinKey.H,
        ["magnet"] = WinKey.N,
        ["fit"] = WinKey.Z
    };

    private WinKey KeyFor(string action) =>
        _customKeys.TryGetValue(action, out var k) ? k : DefaultKeys[action];

    private static string KeyLabel(WinKey key) => (int)key switch
    {
        220 => "\\",
        219 => "[",
        221 => "]",
        191 => "/",
        186 => ";",
        187 => "=",
        188 => ",",
        189 => "-",
        190 => ".",
        192 => "`",
        222 => "'",
        _ => key.ToString()
    };

    private async Task Help()
    {
        if (_dialog) return;
        _dialog = true;
        try
        {
            string? listening = null;
            string? keyError = null;
            (string Group, (string Action, string Keys, string? Id)[] Items)[] Groups() =>
            [
                (Ui("剪辑（点击高亮键帽可改键）"), [
                    (Ui("在播放头分割"), $"{KeyLabel(KeyFor("split"))} / Ctrl+B", "split"),
                    (Ui("在鼠标位置分割"), Ui("Alt+单击"), null),
                    (Ui("选择工具"), KeyLabel(KeyFor("select")), "select"),
                    (Ui("切割工具"), KeyLabel(KeyFor("blade")), "blade"),
                    (Ui("抓手平移"), KeyLabel(KeyFor("hand")), "hand"),
                    (Ui("磁性吸附（按住 Shift 临时释放）"),KeyLabel(KeyFor("magnet")),"magnet"),
                    (Ui("显示完整时间线"),KeyLabel(KeyFor("fit")),"fit"),
                    (Ui("标记入点"),KeyLabel(KeyFor("in")),"in"),
                    (Ui("标记出点"),KeyLabel(KeyFor("out")),"out"),
                    (Ui("清除入点和出点"),"Esc",null),
                    (Ui("删除区间并合拢"),"Shift+Delete",null),
                    (Ui("循环区间或全片"),"Ctrl+L",null),
                    (Ui("跨轨框选与整组移动"), KeyLabel(KeyFor("marquee")), "marquee"),
                    (Ui("增减选择 / 取消选择"), Ui("Ctrl+单击 / Esc"), null),
                    (Ui("主轨与画中画互换"), Ui("右键视频画中画"), null),
                    (Ui("裁去左侧"), KeyLabel(KeyFor("cutLeft")), "cutLeft"),
                    (Ui("裁去右侧"), KeyLabel(KeyFor("cutRight")), "cutRight"),
                    (Ui("删除片段并合拢"), $"{KeyLabel(KeyFor("delete"))} / Delete", "delete"),
                    (Ui("复制片段"), "Ctrl+D", null),
                    (Ui("复制 / 剪切 / 粘贴片段或多轨选择"), "Ctrl+C / X / V", null),
                    (Ui("粘贴属性（含多选）"), "Ctrl+Shift+V", null),
                    (Ui("添加时间标记"), KeyLabel(KeyFor("marker")), "marker"),
                    (Ui("标记展开 / 重命名"), Ui("Alt+单击 / 双击"), null),
                    (Ui("粘贴剪贴板图片为贴图"), "Ctrl+V", null)
                ]),
                (Ui("播放与浏览"), [
                    (Ui("播放或暂停"), Ui("空格"), null),
                    (Ui("上一帧 / 下一帧"), "← / →", null),
                    (Ui("后退 / 前进 5 帧"), "Alt+← / Alt+→", null),
                    (Ui("上一个 / 下一个标记"), "Ctrl+← / Ctrl+→", null),
                    (Ui("后退 / 前进 5 秒"), "Shift+← / Shift+→", null),
                    (Ui("跳至上 / 下一个剪点"), "↑ / ↓", null),
                    (Ui("对比原画"), KeyLabel(KeyFor("compare")), "compare"),
                    (Ui("专注预览"), $"{KeyLabel(KeyFor("focus"))} / Esc", "focus")
                ]),
                (Ui("面板与通用"), [
                    (Ui("撤销 / 重做"), "Ctrl+Z / Ctrl+Shift+Z / Ctrl+Y", null),
                    (Ui("打开 / 追加视频"), "Ctrl+O / Ctrl+I", null),
                    (Ui("新建项目 / 项目库"), "Ctrl+N / Ctrl+Shift+O", null),
                    (Ui("查找素材"), "Ctrl+F", null),
                    (Ui("片段列表"), "Ctrl+Shift+F", null),
                    (Ui("列表内前移或后移"), "Ctrl+↑ / Ctrl+↓", null),
                    (Ui("显示或隐藏素材面板"), "Ctrl+Alt+L", null),
                    (Ui("导入 Mac 工程"), "Ctrl+Alt+I", null),
                    (Ui("剪辑设置"), "Ctrl+,", null),
                    (Ui("保存 / 另存工程"), "Ctrl+S / Ctrl+Shift+S", null),
                    (Ui("编辑标题"), "Ctrl+T", null),
                    (Ui("字幕校对"), "Ctrl+J", null),
                    (Ui("AI 剪辑助手"), "Ctrl+K", null),
                    (Ui("使用帮助和演示"), "F1", null),
                    (Ui("快捷键速查"), "Ctrl+/", null),
                    (Ui("导出项目 / 选中范围"), "Ctrl+E / Alt+X", null)
                ])
            ];

            var root = Rail(10, true);
            root.Width = 440;
            var header = Matrix([-1, 6, 72]);
            var search = new TextBox { PlaceholderText = Ui("搜索快捷键或操作") };
            var errText = Copy("", 11.5, 0xDC2626u, 540);
            errText.Visibility = Visibility.Collapsed;
            var listHost = Rail(8, true);
            Button resetBtn = null!;
            void Render(string q)
            {
                listHost.Children.Clear();
                errText.Text = keyError ?? "";
                errText.Visibility = string.IsNullOrEmpty(keyError) ? Visibility.Collapsed : Visibility.Visible;
                resetBtn.IsEnabled = _customKeys.Count > 0;
                string term = q.Trim();
                int matches = 0;
                foreach (var (group, items) in Groups())
                {
                    var filtered = string.IsNullOrEmpty(term) ? items :
                        items.Where(x => x.Action.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                                         x.Keys.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                                         group.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (filtered.Length == 0) continue;
                    matches += filtered.Length;
                    listHost.Children.Add(Copy(group, 11.5, AccentBlue, 620));
                    foreach (var (action, keys, id) in filtered)
                    {
                        var row = Matrix([-1, 0]);
                        Put(row, Copy(action, 12.5, Text, 500));
                        if (id != null)
                        {
                            bool active = listening == id;
                            bool custom = _customKeys.ContainsKey(id);
                            var cap = Tile(active ? Tint : Well, 5);
                            cap.Padding = new Thickness(7, 2, 7, 2);
                            cap.BorderBrush = ColorOf(active || custom ? Blue : Faint);
                            cap.BorderThickness = new Thickness(active ? 1.2 : 0.8);
                            cap.Child = Copy(active ? Ui("按下新键… (Esc 取消)") : keys, 11.5, active ? Blue : Sub, 580);
                            Put(row, ActionKey(cap, Ui("修改快捷键 ") + action, () =>
                            {
                                keyError = null;
                                listening = active ? null : id;
                                Render(search.Text);
                            }, 0, 24), 1);
                        }
                        else
                        {
                            var cap = Tile(Well, 5);
                            cap.Padding = new Thickness(7, 2, 7, 2);
                            cap.BorderBrush = ColorOf(Faint);
                            cap.BorderThickness = new Thickness(0.8);
                            cap.Child = Copy(keys, 11.5, Sub, 580);
                            Put(row, cap, 1);
                        }
                        listHost.Children.Add(row);
                    }
                }
                if (matches == 0) listHost.Children.Add(Copy(Ui("没有匹配的快捷键。"), 12, Sub));
            }
            resetBtn = Word(Ui("恢复默认"), Ui("恢复默认快捷键"), () =>
            {
                _customKeys.Clear();
                listening = null;
                keyError = null;
                SavePreferences();
                Render(search.Text);
            }, 0, height: 30, fill: Paper);
            Put(header, search);
            Put(header, resetBtn, 2);
            search.TextChanged += (_, _) => Render(search.Text);
            Render("");
            root.Children.Add(header);
            root.Children.Add(errText);
            root.Children.Add(new ScrollViewer { Content = listHost, MaxHeight = 390 });
            var dlg = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("快捷键速查"),
                CloseButtonText = Ui("完成"),
                Content = root
            };
            KeyEventHandler capture = (_, e) =>
            {
                if (listening == null) return;
                var k = e.Key;
                if (k is WinKey.Control or WinKey.Shift or WinKey.Menu or WinKey.LeftControl or WinKey.RightControl or WinKey.LeftShift or WinKey.RightShift or WinKey.LeftMenu or WinKey.RightMenu or WinKey.LeftWindows or WinKey.RightWindows)
                    return;
                e.Handled = true;
                if (k == WinKey.Escape) { listening = null; keyError = null; Render(search.Text); return; }
                if (k is WinKey.Space or WinKey.Enter or WinKey.Tab or WinKey.Left or WinKey.Right or WinKey.Up or WinKey.Down or WinKey.Home or WinKey.End)
                {
                    keyError = UiF($"按键 {KeyLabel(k)} 为系统导航键，请换一个按键。");
                    Render(search.Text);
                    return;
                }
                var conflict = DefaultKeys.Keys.FirstOrDefault(other => other != listening && KeyFor(other) == k);
                if (conflict != null)
                {
                    keyError = UiF($"按键 {KeyLabel(k)} 已被其他操作占用。");
                    Render(search.Text);
                    return;
                }
                if (DefaultKeys[listening] == k) _customKeys.Remove(listening);
                else _customKeys[listening] = k;
                listening = null;
                keyError = null;
                SavePreferences();
                Render(search.Text);
            };
            dlg.AddHandler(UIElement.KeyDownEvent, capture, true);
            try { await dlg.ShowAsync(); }
            finally
            {
                dlg.RemoveHandler(UIElement.KeyDownEvent, capture);
                UpdateCutLabels();
            }
        }
        finally { _dialog = false; }
    }

    private async Task TryPasteClipboardImageAsync()
    {
        if (!Ready || _dialog) return;
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap)) return;
            string path=await ClipboardImage(data);
            await AddLayer(path, LayerType.Photo, _position);
            Notify(Ui("已粘贴剪贴板图片为贴图。"));
        }
        catch (Exception ex) { Notify(Ui("无法粘贴图片。") + ex.Message); }
    }

    private static async Task<string> ClipboardImage(DataPackageView data)
    {
        var refStream = await data.GetBitmapAsync();
        using var stream = await refStream.OpenReadAsync();
        string dir = Path.Combine(AppStorage.Home, "Clipboard");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"clip-{Guid.NewGuid():N}.png");
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        if((long)decoder.PixelWidth*decoder.PixelHeight>36_000_000)throw new InvalidDataException(Ui("剪贴板图片过大，请从文件导入。"));
        var pixels = await decoder.GetPixelDataAsync(
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            Windows.Graphics.Imaging.BitmapAlphaMode.Straight,
            new Windows.Graphics.Imaging.BitmapTransform(),
            Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
            Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
        using (var fs = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite))
        using (var ras = fs.AsRandomAccessStream())
        {
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, ras);
            encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Straight,
                decoder.PixelWidth, decoder.PixelHeight, 96, 96, pixels.DetachPixelData());
            await encoder.FlushAsync();
        }
        return path;
    }

    private EditClip? _clipboardClip;
    private static bool KeyIsDown(WinKey key) => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
        & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    private void OnEditorKey(object sender, KeyRoutedEventArgs e)
    {
        if(_closed||_root.XamlRoot==null||e.Handled&&(_sourceMonitor!=null||e.Key==WinKey.Space||e.Key==WinKey.Escape||
            e.Key==WinKey.F&&KeyIsDown(WinKey.Shift)||_clipBrowser!=null&&e.Key is WinKey.Enter or WinKey.Up or WinKey.Down))return;
        if(_board!=null){_board.Key(e);return;}
        if (HandleGuideKey(e)) return;
        if(e.Key==WinKey.B&&KeyIsDown(WinKey.Control)&&KeyIsDown(WinKey.Shift))
        {e.Handled=true;_=OpenBoard();return;}
        if (_catalogWindow!=null)
        {
            if(_dialog || _loading)return;
            if(e.Key==WinKey.Escape){CloseCatalog();e.Handled=true;}
            else if(KeyIsDown(WinKey.Control))
            {
                if(e.Key==WinKey.F){_catalogSearch?.Focus(FocusState.Keyboard);e.Handled=true;}
                if(e.Key==WinKey.O){_ = ChooseFiles(false);e.Handled=true;}
                if(e.Key==WinKey.N){_ = CreateBlank();e.Handled=true;}
            }
            return;
        }
        if (_take != null && e.Key is WinKey.Escape or WinKey.Space)
        {
            e.Handled = true; _ = FinishTake(e.Key == WinKey.Space); return;
        }
        if (_dialog || _closed || _loading || e.OriginalSource is TextBox || FocusManager.GetFocusedElement(_root.XamlRoot) is TextBox) return;
        bool ctrl = KeyIsDown(WinKey.Control);
        if(e.Key==WinKey.Escape && _mapPointer!=null)
        {
            FinishMap(); e.Handled=true;return;
        }
        if(e.Key==WinKey.Escape && _scrubPointer!=null)
        {
            CancelTimelineDrag();e.Handled=true;return;
        }
        if(e.Key==WinKey.Escape && (GroupActive || _pointerMode==3 || _edge is BoxEdge or GroupEdge or MarkerEdge))
        {
            _timeline.ReleasePointerCaptures();
            DismissGesture();ClearGroup();SetSelectionTool(0);
            e.Handled=true;return;
        }
        if(e.Key==WinKey.Escape && !_focusMode && (_inPoint!=null || _outPoint!=null))
        { ClearWork();e.Handled=true;return; }
        if(e.Key==WinKey.Delete && KeyIsDown(WinKey.Shift) && !ctrl)
        { DeleteWork();e.Handled=true;return; }
        if (e.Key == WinKey.X && KeyIsDown(WinKey.Menu)) { e.Handled = true; _ = ExportDialog(true); return; }
        if (!ctrl && (e.Key == KeyFor("focus") || (e.Key == WinKey.Escape && _focusMode)))
        { e.Handled = true; FocusPreview(); return; }
        if (ctrl)
        {
            switch (e.Key)
            {
                case (WinKey)187: case WinKey.Add: ZoomBy(1.5);break;
                case (WinKey)189: case WinKey.Subtract: ZoomBy(1/1.5);break;
                case WinKey.O: if(KeyIsDown(WinKey.Shift)) OpenCatalog(); else _ = ChooseFiles(false); break;
                case WinKey.I:
                    if(KeyIsDown(WinKey.Menu))_ = PickDogProject();
                    else _ = ChooseFiles(true);
                    break;
                case WinKey.N: if(_take==null)_ = CreateBlank(); break;
                case WinKey.F:
                    if(KeyIsDown(WinKey.Shift)){ToggleClipIndex();break;}
                    if(_focusMode)FocusPreview();
                    _showShelfSearch=true;
                    SwitchTab(Inspector.Library);
                    break;
                case (WinKey)188: if(_take==null)_ = EditorPreferences(); break;
                case WinKey.C: CopyTimeline(false);break;
                case WinKey.X: CopyTimeline(true);break;
                case WinKey.L:
                    if(KeyIsDown(WinKey.Menu))
                    {
                        if(_focusMode)FocusPreview();
                        if(_shelf==Inspector.Library){_shelf=null;DrawInspector();}
                        else SwitchTab(Inspector.Library);
                    }
                    else if(Ready && _take==null)ToggleRepeat();
                    break;
                case WinKey.Left: JumpMark(false);break;
                case WinKey.Right: JumpMark(true);break;
                case WinKey.V:
                    if (!Ready) break;
                    if (_clipboardClip is { } copied && (KeyIsDown(WinKey.Shift) || KeyIsDown(WinKey.Menu)))
                        _ = PasteAttributesDialogAsync();
                    else if (_fragment!=null)InsertFragment(_fragment,_position);
                    else if (_clipboardClip!=null && !CanWrite(true,false))break;
                    else if (_clipboardClip is { } clipCopy && _session!.CopyAfter(clipCopy))
                        Changed(Edit.At(_session.Selected));
                    else if (_clipboardClip == null)
                        _ = TryPasteClipboardImageAsync();
                    else Notify(Ui("当前工程中没有这段素材。"));
                    break;
                case WinKey.S: _ = SaveProject(KeyIsDown(WinKey.Shift)); break;
                case WinKey.E: _ = ExportDialog(); break;
                case WinKey.T: SwitchTab(Inspector.Titles); break;
                case WinKey.K: SwitchTab(Inspector.Assistant); break;
                case WinKey.J: SwitchTab(Inspector.Captions); break;
                case WinKey.D: DuplicateTimeline(); break;
                case WinKey.B: Change(EditOp.Split); break;
                case WinKey.Z: History(KeyIsDown(WinKey.Shift)); break;
                case WinKey.Y: History(true); break;
                case (WinKey)191: _ = Help(); break;
                default: return;
            }
        }
        else
        {
            switch (e.Key)
            {
                case WinKey.Space: TogglePlay(); break;
                case WinKey.Left:
                    if (KeyIsDown(WinKey.Shift)) Seek(_position - 5 * 90_000);
                    else Step(KeyIsDown(WinKey.Menu)?-5:-1);
                    break;
                case WinKey.Right:
                    if (KeyIsDown(WinKey.Shift)) Seek(_position + 5 * 90_000);
                    else Step(KeyIsDown(WinKey.Menu)?5:1);
                    break;
                case WinKey.Up:
                    if (Ready)
                    {
                        int cur = Edit.Find(_position);
                        long curStart = Edit.At(cur);
                        Seek(_position > curStart + 3000 ? curStart : cur > 0 ? Edit.At(cur - 1) : 0);
                    }
                    break;
                case WinKey.Down:
                    if (Ready)
                    {
                        int cur = Edit.Find(_position);
                        Seek(cur + 1 < Edit.Clips.Count ? Edit.At(cur + 1) : Edit.Duration);
                    }
                    break;
                case WinKey.Home: Seek(0); break;
                case WinKey.End: if (Ready) Seek(Edit.Duration); break;
                case WinKey.Delete: case WinKey.Back: DeleteFocused(); break;
                case (WinKey)219: Change(EditOp.CutLeft); break;
                case (WinKey)221: Change(EditOp.CutRight); break;
                default:
                    if (e.Key == KeyFor("split")) Change(EditOp.Split);
                    else if (e.Key == KeyFor("delete")) DeleteFocused();
                    else if (e.Key == KeyFor("cutLeft")) Change(EditOp.CutLeft);
                    else if (e.Key == KeyFor("cutRight")) Change(EditOp.CutRight);
                    else if (e.Key == KeyFor("marker")) AddPoint();
                    else if (Ready && e.Key == KeyFor("marquee")) SetSelectionTool(_pointerMode==3?0:3);
                    else if (e.Key == KeyFor("compare")) ToggleCompareOriginal();
                    else if (e.Key == KeyFor("in")) MarkWork(true,_position);
                    else if (e.Key == KeyFor("out")) MarkWork(false,_position);
                    else if (e.Key == KeyFor("select")) SetSelectionTool(0);
                    else if (e.Key == KeyFor("blade")) SetSelectionTool(1);
                    else if (e.Key == KeyFor("hand")) SetSelectionTool(2);
                    else if (e.Key == KeyFor("magnet")) ToggleMagnet();
                    else if (e.Key == KeyFor("fit")) QueueZoom(1);
                    else return;
                    break;
            }
            if(Ready && e.Key is WinKey.Left or WinKey.Right or WinKey.Up or WinKey.Down or WinKey.Home or WinKey.End)
            {
                _manualViewUntil=0;
                if(X(_position)<_scroll.HorizontalOffset+Lead || X(_position)>_scroll.HorizontalOffset+Lead+ViewWidth)
                    FollowCursor(true);
            }
        }
        e.Handled = true;
    }
}
