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
    private readonly TextBlock _title = Copy("新建剪辑", 12.5, Text, 650);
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
    private string _name = "新建剪辑", _folder = RecorderSettings.DefaultFolder();
    private string? _project;
    private bool _closed, _loading, _dialog, _allowClose;
    private int _noticeId;
    private long _position;
    private Inspector _tab = Inspector.Canvas;
    private Button _undoKey = null!, _redoKey = null!, _exportKey = null!, _saveKey = null!;
    private FrameworkElement _welcome = null!;
    private enum Inspector { Library, Canvas, Clip, Captions, Audio, Marks, Layers, Effects, Titles, Assistant, Design, Soundtrack, Pointer, Opening, Motion, Mask }
    private bool Dirty => _session != null && (_metadataChange || _savedState != _session.Current);
    private EditSnapshot Edit => _session!.Current;
    private bool Ready => !_closed && _session != null && !_loading;

    internal EditorWindow()
    {
        Title = "BaiCut · 剪辑";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "BaiCut.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        _root.Background = ColorOf(Chrome);
        _root.RequestedTheme = ElementTheme.Light;
        Content = _root;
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
        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromMilliseconds(20);
        _clock.Tick += (_, _) => PlaybackTick();
        _root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnEditorKey), true);
        _root.AllowDrop = true;
        _root.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "添加到 BaiCut 时间线";
            }
        };
        _root.Drop += async (_, e) =>
        {
            if (_loading || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                string[] paths = items.OfType<StorageFile>().Select(f => f.Path).ToArray();
                if (Ready && !_dialog && paths.Length == 1)
                {
                    string ext = Path.GetExtension(paths[0]).ToLowerInvariant();
                    if (ext is ".html" or ".htm") { await ImportMotion(paths[0]); return; }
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
                await ImportMany(paths);
            }
            catch (Exception ex) { Notify(ex.Message); }
        };
        _root.SizeChanged += (_, _) => { FitWorkspace(); FitStage(); };
        _stage.SizeChanged += (_, _) => FitStage();
        AppWindow.Closing += (sender, e) =>
        {
            if (_allowClose || Program.EditorCheck != null) return;
            if (_assistantStop != null || _voiceStop != null)
            {
                e.Cancel = true;
                _assistantStop?.Cancel();
                _voiceStop?.Cancel();
                Notify("已停止后台任务，工程仍保持打开。");
                return;
            }
            if (_talking != null) { e.Cancel = true; _talking.Hide(); return; }
            if (_take != null || _takeBusy) { e.Cancel = true; _ = FinishTake(true); return; }
            if (_exportCancel != null) { e.Cancel = true; Notify("请先取消或完成导出。"); return; }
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
            _clock.Stop();
            _exportCancel?.Cancel();
            _thumbCancel.Cancel();
            _assistantStop?.Cancel();
            _voiceStop?.Cancel();
            ReleasePlayer();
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
        if (Program.StudioMode != 0) DispatcherQueue.TryEnqueue(() => _ = RecordCamera(Program.StudioMode == 2));
        else if (!string.IsNullOrWhiteSpace(path)) _ = ImportMany([path]);
    }

    private void StartRecorder()
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); }
        catch (Exception error) { Notify(error.Message); }
    }

    private void UpdateEditor()
    {
        if (_closed) return;
        _title.Text = _name;
        Title = $"{_name} · BaiCut 剪辑";
        _status.Text = _loading ? "正在读取…" : _session == null ? "" : Dirty ? "有未保存的更改" : _project == null ? "原片" : "已保存";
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

    private async void Notify(string text)
    {
        if (_closed || string.IsNullOrEmpty(text)) return;
        int id = ++_noticeId;
        _toastText.Text = text;
        _toastBox.Visibility = Visibility.Visible;
        await Task.Delay(2600);
        if (!_closed && id == _noticeId) _toastBox.Visibility = Visibility.Collapsed;
    }

    private async Task Help()
    {
        if (_dialog) return;
        _dialog = true;
        try
        {
            await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "键盘快捷键",
                CloseButtonText = "完成",
                Content = "空格    播放或暂停\n← / →    上一帧或下一帧\nS 或 Ctrl+B    在播放头分割\nAlt + 单击画面轨    在鼠标位置分割\nQ / W    裁去左侧或右侧\nD 或 Delete    删除片段并合拢\nCtrl+D    复制片段\nCtrl+C / Ctrl+V    复制、粘贴片段\nCtrl+Shift+V    粘贴音量与文字样式\nCtrl+Z / Ctrl+Y    撤销或重做\nCtrl+O / Ctrl+S    打开或保存工程\nCtrl+Shift+S    另存工程\nCtrl+T    编辑标题\nCtrl+J    字幕校对\nCtrl+K    AI 剪辑\nCtrl+E    导出项目\nAlt+X    导出选中片段"
            }.ShowAsync();
        }
        finally { _dialog = false; }
    }

    private EditClip? _clipboardClip;
    private static bool KeyIsDown(WinKey key) => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
        & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    private void OnEditorKey(object sender, KeyRoutedEventArgs e)
    {
        if (_take != null && e.Key is WinKey.Escape or WinKey.Space)
        {
            e.Handled = true; _ = FinishTake(e.Key == WinKey.Space); return;
        }
        if (_dialog || _closed || _loading || e.OriginalSource is TextBox || FocusManager.GetFocusedElement(_root.XamlRoot) is TextBox) return;
        bool ctrl = KeyIsDown(WinKey.Control);
        if (e.Key == WinKey.X && KeyIsDown(WinKey.Menu)) { e.Handled = true; _ = ExportDialog(true); return; }
        if (!ctrl && (e.Key == WinKey.F || (e.Key == WinKey.Escape && _focusMode)))
        { e.Handled = true; FocusPreview(); return; }
        if (ctrl)
        {
            switch (e.Key)
            {
                case WinKey.O: _ = ChooseFiles(false); break;
                case WinKey.I: _ = ChooseFiles(true); break;
                case WinKey.C:
                    if (Ready) { _clipboardClip = _session!.Selection; Notify("已复制选中片段。"); }
                    break;
                case WinKey.V:
                    if (!Ready || _clipboardClip is not { } copied) break;
                    if (KeyIsDown(WinKey.Shift) || KeyIsDown(WinKey.Menu))
                    {
                        if (_session!.PasteStyle(copied)) Changed(_position);
                    }
                    else if (_session!.CopyAfter(copied)) Changed(Edit.At(_session.Selected));
                    else Notify("当前工程中没有这段素材。");
                    break;
                case WinKey.S: _ = SaveProject(KeyIsDown(WinKey.Shift)); break;
                case WinKey.E: _ = ExportDialog(); break;
                case WinKey.T: SwitchTab(Inspector.Titles); break;
                case WinKey.K: SwitchTab(Inspector.Assistant); break;
                case WinKey.J: SwitchTab(Inspector.Captions); break;
                case WinKey.D: Change(EditOp.Duplicate); break;
                case WinKey.B: Change(EditOp.Split); break;
                case WinKey.Z: History(false); break;
                case WinKey.Y: History(true); break;
                default: return;
            }
        }
        else
        {
            switch (e.Key)
            {
                case WinKey.Space: TogglePlay(); break;
                case WinKey.Left: Step(-1); break;
                case WinKey.Right: Step(1); break;
                case WinKey.Home: Seek(0); break;
                case WinKey.End: if (Ready) Seek(Edit.Duration); break;
                case WinKey.S: Change(EditOp.Split); break;
                case WinKey.D: case WinKey.Delete: case WinKey.Back: DeleteFocused(); break;
                case WinKey.Q: case (WinKey)219: Change(EditOp.CutLeft); break;
                case WinKey.W: case (WinKey)221: Change(EditOp.CutRight); break;
                default: return;
            }
        }
        e.Handled = true;
    }
}
