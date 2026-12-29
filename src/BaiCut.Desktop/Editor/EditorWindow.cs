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
    private readonly Grid _root = Matrix(rows: [48, -1, 5, 208]);
    private readonly Grid _body = Matrix([62, -1, 266]);
    private readonly Grid _inspector = new();
    private readonly Grid _stage = new();
    private readonly MediaPlayerElement _video = new() { AreTransportControlsEnabled = false, AutoPlay = false, Stretch = Stretch.Uniform };
    private readonly Border _canvas = Tile(0x141720, 9);
    private readonly TextBlock _title = Copy("新建剪辑", 14, Text, 650);
    private readonly TextBlock _status = Copy("", 11.5, Sub);
    private readonly Border _toastBox = Tile(0x192334, 10);
    private readonly TextBlock _toastText = Copy("", 13, White, 520);
    private readonly ProgressRing _busy = new() { Width = 30, Height = 30, Foreground = ColorOf(AccentBlue), Visibility = Visibility.Collapsed };
    private readonly Dictionary<Guid, VideoAsset> _assets = [];
    private readonly Dictionary<Inspector, Button> _nav = [];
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
    private enum Inspector { Library, Canvas, Clip, Captions, Audio, Marks, Layers, Effects }
    private bool Dirty => _session != null && (_metadataChange || _savedState != _session.Current);
    private EditSnapshot Edit => _session!.Current;
    private bool Ready => !_closed && _session != null && !_loading;

    internal EditorWindow()
    {
        Title = "BaiCut · 剪辑";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "BaiCut.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        _root.Background = ColorOf(White);
        _root.RequestedTheme = ElementTheme.Light;
        Content = _root;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonForegroundColor = Paint(Text);
        AppWindow.TitleBar.ButtonBackgroundColor = Paint(White, 0);
        AppWindow.TitleBar.ButtonInactiveForegroundColor = Paint(Sub);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        Put(_root, _body, 0, 1);
        BuildHeader();
        BuildNav();
        BuildTranscript();
        BuildStage();
        Put(_body, _inspector, 2);
        BuildTimeline();
        SetupTakeControls();
        _inspector.Background = ColorOf(White);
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
        _root.SizeChanged += (_, _) => { RefreshTranscript(); FitStage(); };
        _stage.SizeChanged += (_, _) => FitStage();
        AppWindow.Closing += (sender, e) =>
        {
            if (_allowClose || Program.EditorCheck != null) return;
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
            ReleasePlayer();
        };
        UpdateEditor();
    }

    internal void ShowEditor(string? path)
    {
        var work = Native.WorkArea(0);
        var dpi = Native.GetDpiForWindow(_hwnd) / 96d;
        int width = Math.Min((int)(1440 * dpi), (int)(work.Width * .96));
        int height = Math.Min((int)(910 * dpi), (int)(work.Height * .955));
        int x = work.Left + (work.Width - width) / 2, y = work.Top + (work.Height - height) / 2;
        if (Program.EditorCheck != null) { x = -5000; y = -2800; }
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(925 * dpi);
            p.PreferredMinimumHeight = (int)(580 * dpi);
        }
        Activate();
#if BAICUT_DIAGNOSTICS
        if (Program.EditorCheck is { } test) { _ = CheckEditorAsync(test); return; }
#endif
        if (!string.IsNullOrWhiteSpace(path)) _ = ImportMany([path]);
    }

    private void BuildHeader()
    {
        var head = Put(_root, Matrix([0, -1, 0, 137]));
        head.BorderBrush = ColorOf(Faint);
        head.BorderThickness = new Thickness(0, 0, 0, 1);
        var left = Put(head, Rail(9));
        left.Margin = new Thickness(15, 0, 0, 0);
        var logo = new Image { Width = 25, Height = 25, Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "BaiCut.png"))) };
        left.Children.Add(logo);
        _title.MaxWidth = 245;
        left.Children.Add(_title);
        left.Children.Add(Tool("\uE70F", "重命名项目", () => _ = RenameProject(), 13, 26));
        left.Children.Add(Tool("\uE8B7", "打开视频或工程  Ctrl+O", () => _ = ChooseFiles(false), 15, 28));
        _saveKey = Tool("\uE74E", "保存工程  Ctrl+S", () => _ = SaveProject(), 15, 28);
        left.Children.Add(_saveKey);
        var drag = Put(head, new Grid { Background = ColorOf(White, 0) }, 1);
        _status.Margin = new Thickness(12, 0, 0, 0);
        drag.Children.Add(_status);
        SetTitleBar(drag);
        var right = Put(head, Rail(6), 2);
        right.Margin = new Thickness(0, 0, 12, 0);
        right.Children.Add(Word("录制", "打开录制条", StartRecorder, 76, "\uE7C8"));
        right.Children.Add(Line(true));
        _undoKey = Tool("\uE7A7", "撤销  Ctrl+Z", () => History(false));
        _redoKey = Tool("\uE7A6", "重做  Ctrl+Y", () => History(true));
        right.Children.Add(_undoKey);
        right.Children.Add(_redoKey);
        right.Children.Add(Line(true));
        _exportKey = Word("导出", "导出 MP4  Ctrl+E", () => _ = ExportDialog(), 88, "\uE8A7", true, 33);
        right.Children.Add(_exportKey);
    }

    private void BuildNav()
    {
        var container = Put(_body, Matrix(rows: [-1, 0]));
        container.Width = 62;
        container.HorizontalAlignment = HorizontalAlignment.Left;
        container.BorderBrush = ColorOf(Faint);
        container.BorderThickness = new Thickness(0, 0, 1, 0);
        var list = Rail(3, true);
        Put(container, new ScrollViewer
        {
            Content = list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        });
        list.Margin = new Thickness(5, 10, 5, 0);
        foreach (var (tab, name, icon) in new (Inspector, string, string)[]
        {
            (Inspector.Library,"素材","\uE8B9"), (Inspector.Captions,"文字","\uE8D2"), (Inspector.Canvas,"画布","\uE790"), (Inspector.Clip,"片段","\uE8C6"),
            (Inspector.Layers,"叠加","\uE81E"), (Inspector.Effects,"效果","\uE721"), (Inspector.Audio,"声音","\uE767"), (Inspector.Marks,"标记","\uE7C3")
        })
        {
            var label = Rail(4, true);
            label.VerticalAlignment = VerticalAlignment.Center;
            var glyph = Symbol(icon, 18);
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            var caption = Copy(name, 11, Text, 540);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            label.Children.Add(glyph);
            label.Children.Add(caption);
            var button = ActionKey(label, name, () => SwitchTab(tab), 50, 43);
            list.Children.Add(button);
            _nav.Add(tab, button);
        }
        var help = Put(container, Tool("\uE897", "键盘快捷键", () => _ = Help()), 0, 1);
        help.Margin = new Thickness(0, 4, 0, 9);
    }

    private void StartRecorder()
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); }
        catch (Exception error) { Notify(error.Message); }
    }

    private void SwitchTab(Inspector tab)
    {
        if (Ready && tab is Inspector.Effects or Inspector.Captions)
        {
            PausePlayback();
            int selected = Edit.Find(_position);
            _session!.Select(selected);
            HighlightSelection();
        }
        _tab = tab;
        DrawInspector();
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
                Content = "空格    播放或暂停\n← / →    上一帧或下一帧\nS 或 Ctrl+B    在播放头分割\nAlt + 单击画面轨    在鼠标位置分割\nQ / W    裁去左侧或右侧\nD 或 Delete    删除片段并合拢\nCtrl+D    复制片段\nCtrl+C / Ctrl+V    复制、粘贴片段\nCtrl+Shift+V    粘贴音量与文字样式\nCtrl+Z / Ctrl+Y    撤销或重做\nCtrl+O / Ctrl+S    打开或保存工程\nCtrl+Shift+S    另存工程\nCtrl+T    编辑文字\nCtrl+E    导出项目\nAlt+X    导出选中片段"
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
                case WinKey.T: SwitchTab(Inspector.Captions); break;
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
                case WinKey.D: case WinKey.Delete: case WinKey.Back: Change(EditOp.Delete); break;
                case WinKey.Q: case (WinKey)219: Change(EditOp.CutLeft); break;
                case WinKey.W: case (WinKey)221: Change(EditOp.CutRight); break;
                default: return;
            }
        }
        e.Handled = true;
    }
}
