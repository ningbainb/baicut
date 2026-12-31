using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private static Canvas Row(double width, double height) => new()
    { Width = width, Height = height, Background = Empty };

    private sealed partial class DragHandle : Grid
    {
        internal DragHandle() => ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(
            Microsoft.UI.Input.InputSystemCursorShape.SizeAll);
    }

    private void Grip(Canvas row, int offset)
    {
        var grip = Place(row, new DragHandle { Width = 22, Height = row.Height - 4, Background = Empty }, offset - 1, 2);
        var marks = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var tall = Box(1.6, 13, .8, Muted);
        var shortMark = Box(1.6, 9, .8, Muted);
        marks.IsHitTestVisible = false;
        marks.Opacity = .72;
        marks.Children.Add(tall);
        marks.Children.Add(shortMark);
        grip.Children.Add(marks);
        void Hover(bool over)
        {
            marks.Opacity = over ? 1 : .72;
            tall.Background = shortMark.Background = over ? Accent : Muted;
            tall.Height = over ? 16 : 13;
            shortMark.Height = over ? 12 : 9;
        }
        grip.PointerEntered += (_, _) => Hover(true);
        grip.PointerExited += (_, _) => Hover(false);
        grip.PointerPressed += (_, e) => BeginDrag(grip, e);
        grip.PointerMoved += DragToPointer;
        grip.PointerReleased += (_, e) => EndDrag(e.Pointer.PointerId);
        grip.PointerCanceled += (_, e) => EndDrag(e.Pointer.PointerId);
        grip.PointerCaptureLost += (_, e) => EndDrag(e.Pointer.PointerId);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(grip, "拖动录制条");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(grip, "recorder.window-drag-grip");
        ToolTipService.SetToolTip(grip, "按住并拖动录制条");
    }

    private Button TakeKey(bool stopping, int side)
    {
        var backing = new Grid
        {
            Width = side,
            Height = side,
            Background = Accent,
            CornerRadius = stopping ? new CornerRadius(side * .29) : new CornerRadius(11, 19, 19, 11)
        };
        if (stopping)
            backing.Children.Add(Box(side / 3d, side / 3d, 2.6, Inverse));
        else
        {
            backing.Children.Add(new Ellipse { Width = 19, Height = 19, Stroke = Inverse, StrokeThickness = 1.55 });
            backing.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Inverse });
        }
        string hint = stopping ? (_stopHotKey != null ? $"停止并保存  {_stopHotKey}" : "停止并保存")
            : _studioMode == 1 ? "打开摄像头口播" : _studioMode == 2 ? "选择视频采集设备" : _settings.Region ? "选择区域并录制" : _settings.Screen ? "选择屏幕并录制" : "选择窗口并录制";
        var b = Key(backing, side + 6, side + 6, hint, stopping ? Stop : Pick, Empty, Empty);
        b.PointerEntered += (_, _) => backing.Opacity = .88;
        b.PointerExited += (_, _) => backing.Opacity = 1;
        return b;
    }

    private Canvas IdleBar()
    {
        var bar = Row(358, 56);
        var picker = Row(91, 40);
        var mode = Row(64, 32);
        Place(mode, Icon(_studioMode > 0 ? "camera" : _settings.Region ? "region" : _settings.Screen ? "monitor" : "window", Accent, 18), 8, 7);
        Place(mode, Center(Label(_studioMode == 1 ? "口播" : _studioMode == 2 ? "设备" : _settings.Region ? "区域" : _settings.Screen ? "屏幕" : "窗口", 13, TextInk, 650), 29, 32), 33, 0);
        Place(picker, mode, 2, 4);
        Place(picker, Icon("selector", Secondary), 65, 10);
        var key = Key(picker, 91, 40, "切换录制模式，也可滚动切换", () => SwitchMode(1));
        key.PointerWheelChanged += (_, args) =>
        {
            int delta = args.GetCurrentPoint(key).Properties.MouseWheelDelta;
            if (delta != 0) SwitchMode(delta > 0 ? -1 : 1);
            args.Handled = true;
        };
        Place(bar, key, 8, 8);
        if (_motion && _wheelDirection != 0) FadeIn(mode, 205, 12 * _wheelDirection);
        Place(bar, Box(1, 20, .5, Hairline), 103, 18);

        void Input(int x, string glyph, string label, bool on, Action change)
        {
            var icon = Icon(glyph, on ? TextInk : Muted, 18, !on);
            var button = Key(icon, 44, 44, label + (on ? " · 已开启" : " · 已关闭"), () =>
            {
                change();
                if (Phase == RecorderPhase.Picking) _flow.Cancel();
                if (_sheet != Sheet.Guide) _sheet = Sheet.None;
                _toast = null;
                _settings.Save();
                Render(false);
            });
            Place(bar, button, x - 22, 6);
        }
        if (_studioMode == 0)
        {
            Input(126, "mic", "麦克风", _microphone, () => _microphone = !_microphone);
            Input(170, "camera", "摄像头 · 同步录制独立画中画", _camera, () => _camera = !_camera);
            Input(214, "speaker", "全部系统声音", _settings.SystemAudio, () => _settings.SystemAudio = !_settings.SystemAudio);
        }
        else
        {
            var action = _studioMode == 1 ? "摄像头与提词器" : "视频采集设备";
            Place(bar, Key(Label(action, 12.6, Secondary, 550), 132, 38, action, Pick), 107, 9);
        }
        Place(bar, Key(Icon("more", Secondary, 15), 40, 40, "录制设置", Settings,
            _sheet is Sheet.Settings or Sheet.Files ? Wash : null), 238, 8);
        _brandAnchor = Place(bar, TakeKey(false, 38), 288, 6);
        Grip(bar, 334);
        return bar;
    }

    private int _studioMode;
    private void SwitchMode(int direction)
    {
        if (Phase is not (RecorderPhase.Idle or RecorderPhase.Picking)) return;
        _wheelDirection = direction;
        int current = _studioMode > 0 ? 2 + _studioMode : _settings.Region ? 2 : _settings.Screen ? 1 : 0;
        int next = (current + direction + 5) % 5;
        _studioMode = next > 2 ? next - 2 : 0;
        if (_studioMode > 0)
        {
            if (Phase == RecorderPhase.Picking) _flow.Cancel();
            if (_sheet != Sheet.Guide) _sheet = Sheet.None;
            _microphone = false; _camera = false;
        }
        else
        {
            _settings.Screen = next != 0;
            _settings.Region = next == 2;
        }
        _settings.Save();
        _toast = null;
        if (_sheet == Sheet.Sources) ReloadSources();
        else Render();
    }

    private void Settings()
    {
        LeaveRecorderGuide();
        if (Phase == RecorderPhase.Picking) _flow.Cancel();
        _toast = null;
        _sheet = _sheet is Sheet.Settings or Sheet.Files ? Sheet.None : Sheet.Settings;
        Render();
    }

    private Canvas LiveBar()
    {
        bool paused = Phase == RecorderPhase.Paused;
        int height = _compact ? 40 : 48;
        var bar = Row(_compact ? 162 : 334, height);
        var time = Row(_compact ? 70 : 90, height - 8);
        double center = (height - 8) / 2d;
        double dotX = _compact ? 11 : 18;
        double dotSize = _compact ? 14 : 18;
        double ringSize = _compact ? 18 : 23;
        var indicator = Place(time, new Grid
        {
            Width = dotSize,
            Height = dotSize,
            Background = paused ? Well : Wash,
            CornerRadius = new CornerRadius(dotSize / 2)
        }, dotX - dotSize / 2, center - dotSize / 2);
        if (paused) indicator.Children.Add(Icon("pause", Secondary, 13));
        else indicator.Children.Add(new Ellipse { Width = _compact ? 6 : 8, Height = _compact ? 6 : 8, Fill = Accent });
        if (!paused)
        {
            var ring = Place(time, new Ellipse
            {
                Width = ringSize,
                Height = ringSize,
                Stroke = Accent,
                StrokeThickness = 1.3,
                IsHitTestVisible = false
            }, dotX - ringSize / 2, center - ringSize / 2);
            if (_motion) Pulse(ring);
            else ring.Opacity = .16;
        }
        _clockText = Label(DisplayTime(), _compact ? 13 : 15, paused ? Secondary : TextInk, 650);
        _clockText.FontFamily = new FontFamily("Segoe UI Variable Display");
        Typography.SetNumeralAlignment(_clockText, FontNumeralAlignment.Tabular);
        Place(time, Center(_clockText, _compact ? 51 : 61, time.Height), _compact ? 19 : 30, 0);
        Place(bar, Key(time, time.Width, time.Height, _compact ? "展开录制条" : "收起录制条", ToggleCompact),
            _compact ? 4 : 8, 4);
        if (!_compact)
        {
            var audio = _settings.SystemAudio || _microphone;
            Place(bar, Key(Icon(_microphone ? "mic" : "speaker", audio && !_muted ? TextInk : Muted, 16,
                !audio || _muted), 30, 34,
                !audio ? "本次为静音录制" : _muted ? "恢复录制声音" : "静音所有录制声音", () =>
                {
                    if (!audio) { Toast("本次未开启录音"); return; }
                    _muted = !_muted;
                    _session?.SetMuted(_muted);
                    Toast(_muted ? "已静音" : "已恢复录音");
                }), 97, 7);
            Place(bar, Key(Icon("flag", _markers.Count == 0 ? Secondary : Accent, 16), 32, 34,
                "添加时间标记" + (_markerKey != null ? "  " + _markerKey : ""), AddMarker), 128, 7);
            Place(bar, Key(Icon("script",PromptOpen?Accent:Secondary,18),32,34,
                PromptOpen?"收起提词器":"打开提词器",TogglePrompt,PromptOpen?Wash:null),161,7);
            Place(bar, Key(Icon(_camera ? "camera" : "more", _camera ? Accent : Secondary, 14), 32, 34, _camera ? "正在同步录制摄像头 · 录制信息" : "录制信息", () =>
            {
                _toast = null;
                _sheet = _sheet == Sheet.Details ? Sheet.None : Sheet.Details;
                Render();
            }, _sheet == Sheet.Details ? Wash : null), 232, 7);
        }
        Place(bar, Key(Icon(paused ? "play" : "pause", TextInk, 14),
            _compact ? 28 : 34, 32, (paused ? "继续录制" : "暂停录制") + (_pauseHotKey != null ? $"  {_pauseHotKey}" : ""), Pause),
            _compact ? 76 : 197, (height - 32) / 2);
        Place(bar, TakeKey(true, _compact ? 28 : 36), _compact ? 104 : 267, 3);
        Grip(bar, _compact ? 138 : 308);
        return bar;
    }

    private void ToggleCompact()
    {
        _compact = !_compact;
        _sheet = Sheet.None;
        _toast = null;
        Render();
    }

    private void AddMarker()
    {
        if (_session == null) return;
        _markers.Add(_session.Elapsed);
        Toast($"已添加标记 {_markers.Count}   ·   {DisplayTime()}");
    }

    private string DisplayTime()
    {
        var t = _session?.Elapsed ?? TimeSpan.Zero;
        string text = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        if (_clockText != null)
            _clockText.FontSize = t.TotalHours >= 1 ? (_compact ? 10.5 : 12) : _compact ? 13 : 15;
        return text;
    }

    private Canvas CountdownBar()
    {
        var bar = Row(224, 48);
        Place(bar, Key(Icon("close", Secondary, 14), 30, 30, "取消  Esc", Dismiss, Well, Wash, 15), 10, 9);
        Place(bar, TextSlot("即将开始", 107, 18, 13, TextInk, 650), 52, 6);
        Place(bar, TextSlot("点击数字立即开始", 107, 16, 11, Secondary, 450), 52, 25);
        var dial = Row(36, 36);
        var ring = new ProgressRing
        {
            Width = 28,
            Height = 28,
            IsIndeterminate = false,
            IsActive = true,
            Foreground = Inverse,
            Background = Ink(Dark ? 0x09182Fu : 0xFFFFFFu, 60),
            Minimum = 0,
            Maximum = Math.Max(1, _settings.Countdown),
            Value = _seconds,
            IsHitTestVisible = false
        };
        _countdownRing = Place(dial, ring, 4, 4);
        _clockText = Label(_seconds.ToString(), 14.5, Inverse, 700);
        Place(dial, Center(_clockText, 36, 36), 0, 0);
        Place(bar, Key(dial, 36, 36, "立即开始", StartRecording, Accent, Accent, 10), 162, 6);
        Grip(bar, 199);
        return bar;
    }

    private Canvas ProgressBar()
    {
        bool saving = Phase == RecorderPhase.Saving;
        var bar = Row(224, 48);
        Place(bar, new ProgressRing { IsActive = true, Width = 20, Height = 20, Foreground = Accent }, 18, 14);
        Place(bar, Center(Label(saving ? "正在保存录制…" : "正在准备录制…", 13, TextInk, 600), 132, 48), 40, 0);
        if (!saving) Place(bar, Key(Icon("close", Secondary, 16), 30, 30, "取消录制", Stop, Soft, Well, 15), 186, 9);
        return bar;
    }
}
