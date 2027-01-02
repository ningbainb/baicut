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
        marks.OpacityTransition=(ScalarTransition)Application.Current.Resources["ContactTransition"];
        tall.BackgroundTransition=shortMark.BackgroundTransition=(BrushTransition)Application.Current.Resources["FillTransition"];
        marks.Opacity = .72;
        marks.Children.Add(tall);
        marks.Children.Add(shortMark);
        grip.Children.Add(marks);
        void Hover(bool over)
        {
            marks.Opacity = over ? 1 : .72;
            tall.Background = shortMark.Background = over ? Accent : Muted;
            InterfaceMotion.Grip(tall,over);
            InterfaceMotion.Grip(shortMark,over);
        }
        grip.PointerEntered += (_, _) => Hover(true);
        grip.PointerExited += (_, _) => Hover(false);
        grip.PointerPressed += (_, e) => BeginDrag(grip, e);
        grip.PointerMoved += DragToPointer;
        grip.PointerReleased += (_, e) => EndDrag(e.Pointer.PointerId);
        grip.PointerCanceled += (_, e) => EndDrag(e.Pointer.PointerId);
        grip.PointerCaptureLost += (_, e) => EndDrag(e.Pointer.PointerId);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(grip, Ui("拖动录制条"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(grip, "recorder.window-drag-grip");
        ToolTipService.SetToolTip(grip, Ui("按住并拖动录制条"));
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
        else if (_launchingStudio)
            backing.Children.Add(new ProgressRing { Width=19,Height=19,IsActive=true,Foreground=Inverse });
        else
        {
            backing.Children.Add(new Ellipse { Width = 19, Height = 19, Stroke = Inverse, StrokeThickness = 1.55 });
            backing.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Inverse });
        }
        string hint = stopping ? (_stopHotKey != null ? UiF($"停止并保存  {_stopHotKey}") : Ui("停止并保存"))
            : _launchingStudio ? Ui("正在打开准备窗口")
            : _phone ? Ui("选择手机画面") : _studioMode == 1 ? Ui("打开摄像头口播") : _studioMode == 2 ? Ui("选择视频采集设备") : _settings.Region ? Ui("选择区域并录制") : _settings.Screen ? Ui("选择屏幕并录制") : Ui("选择窗口并录制");
        var b = Key(backing, side + 6, side + 6, hint, stopping ? Stop : Pick, Empty, Empty);
        b.CornerRadius = backing.CornerRadius;
        b.Padding = new Thickness(3);
        b.BorderBrush = Ink(Dark ? InterfaceStyle.Inverse : InterfaceStyle.Surface, 48);
        return b;
    }

    private Canvas IdleBar()
    {
        var bar = Row(358, 56);
        var picker = Row(91, 40);
        var mode = Row(English?76:64, 32);
        Place(mode, Icon(_phone ? "phone" : _studioMode > 0 ? "camera" : _settings.Region ? "region" : _settings.Screen ? "monitor" : "window", Accent, 18), 8, 7);
        Place(mode, Center(Label(_phone ? Ui("手机") : _studioMode == 1 ? Ui("口播") : _studioMode == 2 ? Ui("设备") : _settings.Region ? Ui("区域") : _settings.Screen ? Ui("屏幕") : Ui("窗口"), English?12:13, TextInk, 650), English?49:29, 32), English?28:33, 0);
        Place(picker, mode, 2, 4);
        Place(picker, Icon("selector", Secondary), English?75:65, 10);
        var key = Key(picker, 91, 40, Ui("切换录制模式，也可滚动切换"), () => SwitchMode(1));
        key.PointerWheelChanged += (_, args) =>
        {
            int delta = args.GetCurrentPoint(key).Properties.MouseWheelDelta;
            if (delta != 0) SwitchMode(delta > 0 ? -1 : 1);
            args.Handled = true;
        };
        Place(bar, key, 8, 8);
        if (_motion && _wheelDirection != 0) InterfaceMotion.Cue(mode, 205, 12 * _wheelDirection);
        Place(bar, Box(1, 20, .5, Hairline), 103, 18);

        void Input(int x,string glyph,string label,bool on,Action? change,InputSource? source=null)
        {
            var icon=Icon(glyph,on?TextInk:Muted,18,!on);
            var button=Key(icon,44,44,label+(on?Ui(" · 已开启"):Ui(" · 已关闭")),()=>
            {
                if(source is { } input){OpenInput(input);return;}
                change?.Invoke();
                if(Phase==RecorderPhase.Picking)_flow.Cancel();
                if(_sheet!=Sheet.Guide)_sheet=Sheet.None;
                _toast=null;
                Render(false);
            },_sheet==Sheet.Input && source==_input?Wash:null);
            Place(bar,button,x-22,6);
        }
        if (_phone)
        {
            Input(126,"mic",Ui("麦克风"),_microphone,null,InputSource.Microphone);
            Place(bar,Key(Icon("cast",Accent,18),44,44,Ui("手机联动 · 选择来源"),Pick,
                _sheet==Sheet.Sources?Wash:null),148,6);
            Input(214,"speaker",Ui("手机投屏应用声音"),_phoneAudio,()=>
            {
                if(SilentMirror || UsbBusy){Toast(Ui("如需声音，请在安卓 USB 页打开声音再连接。"));return;}
                _phoneAudio=!_phoneAudio;
            });
        }
        else if (_studioMode == 0)
        {
            Input(126,"mic",Ui("麦克风"),_microphone,null,InputSource.Microphone);
            Input(170,"camera",Ui("摄像头"),_camera,null,InputSource.Camera);
            Input(214,"speaker",Ui("系统声音"),SystemOn,null,InputSource.System);
        }
        else if(_studioMode==1)
        {
            Input(126,"mic",Ui("麦克风"),_microphone,null,InputSource.Microphone);
            void Effect(bool mirror)
            {
                if(!mirror && !BaiCut.Media.Windows.ClipRenderer.Available)
                {
                    DispatcherQueue.TryEnqueue(()=>Toast(Ui("柔肤需要本机 FFmpeg")));
                    return;
                }
                if(mirror)_studioMirror=!_studioMirror;
                else _studioBeauty=!_studioBeauty;
            }
            Input(170,"mirror",Ui("镜像"),_studioMirror,()=>Effect(true));
            Input(214,"sparkle",Ui("轻柔肤"),_studioBeauty,()=>Effect(false));
        }
        else
        {
            Input(126,"mic",Ui("设备声音"),_microphone,null,InputSource.Microphone);
            Place(bar,Key(Label(Ui("选择设备"),12.6,Secondary,550),86,38,Ui("视频采集设备"),Pick),150,9);
        }
        _menuKey = Place(bar, Key(Icon("more", Secondary, 15), 44, 44, Ui("录制设置"), Settings,
            MenuActive ? Wash : null), 236, 6);
        _brandAnchor = Place(bar, TakeKey(false, 38), 288, 6);
        Grip(bar, 334);
        bar.IsHitTestVisible=!_launchingStudio;
        return bar;
    }

    private int _studioMode;
    private bool _studioMirror,_studioBeauty;
    private void SwitchMode(int direction)
    {
        if (_launchingStudio || Phase is not (RecorderPhase.Idle or RecorderPhase.Picking)) return;
        _wheelDirection = direction;
        if(_sheet==Sheet.Input)_sheet=Sheet.None;
        int current = _phone ? 5 : _studioMode > 0 ? 2 + _studioMode : _settings.Region ? 2 : _settings.Screen ? 1 : 0;
        int next = (current + direction + 6) % 6;
        if (_phone)
        {
            ResetPhone();
            if (Phase==RecorderPhase.Picking) _flow.Cancel();
            _sheet=Sheet.None;
            _phoneAudio=_microphone=false;
        }
        _phone=next==5;
        _studioMode=next is 3 or 4 ? next-2 : 0;
        if (_studioMode > 0 || _phone)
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

    private bool MenuActive => _sheet is Sheet.Settings or Sheet.Files or Sheet.Details or Sheet.RecordingInfo or Sheet.ConfirmTake;

    private void Settings()
    {
        if(_sheet is Sheet.Settings or Sheet.Files){Dismiss();return;}
        LeaveRecorderGuide();
        if (Phase == RecorderPhase.Picking) _flow.Cancel();
        _toast = null;
        _sheet = Sheet.Settings;
        Render();
    }

    private Canvas LiveBar()
    {
        bool paused = Phase == RecorderPhase.Paused;
        int height = _compact ? 40 : 48;
        var shell=Row((_compact?162:300)+(KeyboardHints?22:0)+(_qualityWarning?24:0),height);
        int fixedWidth=_compact?58:67;
        var bar=_liveLeading=Place(shell,Row(shell.Width-fixedWidth,height),0,0);
        _liveTrailing=Place(shell,Row(fixedWidth,height),bar.Width,0);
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
        Place(bar, Key(time, time.Width, time.Height, _compact ? Ui("展开录制条") : Ui("收起录制条"), ToggleCompact),
            _compact ? 4 : 8, 4);
        int extra=KeyboardHints?22:0;
        if(KeyboardHints)
        {
            _keyboardGlyph=Icon("keyboard",Accent,16);
            _keyboardGlyph.Opacity=.48;
            Place(bar,Center(_keyboardGlyph,22,height),_compact?74:98,0);
        }
        if (!_compact)
        {
            int offset=98+extra;
            var audio=SystemOn || _microphone;
            var sound=_microphone && !_muted?LevelBars():Icon(_microphone?"mic":"speaker",audio && !_muted?TextInk:Muted,16,!audio || _muted);
            Place(bar,Key(sound,28,36,!audio?Ui("本次为静音录制"):_muted?Ui("恢复录制声音"):
                _microphone?Ui("麦克风实时音量 · 静音所有录制声音"):Ui("静音所有录制声音"),()=>
            {
                if(!audio){Toast(Ui("本次未开启录音"));return;}
                _muted=!_muted;
                _session?.SetMuted(_muted);
                _prompt?.SyncSpeech();
                Toast(_muted?Ui("已静音"):Ui("已恢复录音"));
            }),offset,6);
            if(_qualityWarning)
            {
                Place(bar,Key(Icon("alert",Danger,16),24,36,Ui("录制画面丢帧 · 查看详情"),ShowRecordingInfo),offset+28,6);
                extra+=24;
            }
            Place(bar,Key(Icon("script",PromptOpen?Accent:Secondary,18),36,36,
                PromptOpen?Ui("收起提词器"):Ui("打开提词器"),TogglePrompt,PromptOpen?Wash:null),128+extra,6);
            _menuKey=Place(bar,Key(Icon("more",_camera?Accent:Secondary,15),32,36,Ui("更多录制操作"),()=>
            {
                if(_sheet==Sheet.Details){Dismiss();return;}
                _toast=null;
                _sheet=Sheet.Details;
                Render();
            },MenuActive?Wash:null),200+extra,6);
        }
        Place(bar, Key(Icon(paused ? "play" : "pause", TextInk, 14),
            _compact ? 28 : 34, 32, (paused ? Ui("继续录制") : Ui("暂停录制")) + (_pauseHotKey != null ? $"  {_pauseHotKey}" : ""), Pause),
            (_compact?76:164)+extra, (height - 32) / 2);
        Place(_liveTrailing,TakeKey(true,_compact?28:36),0,3);
        Grip(_liveTrailing,_compact?34:41);
        return shell;
    }

    private void ToggleCompact()
    {
        if(_qualityWarning){ShowRecordingInfo();return;}
        _compact = !_compact;
        _sheet = Sheet.None;
        _toast = null;
        Render();
    }

    private void AddMarker()
    {
        if (_session == null) return;
        _sheet=Sheet.None;
        _markers.Add(_session.Elapsed);
        Toast(UiF($"已添加标记 {_markers.Count}   ·   {DisplayTime()}"));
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
        Place(bar, Key(Icon("close", Secondary, 14), 30, 30, Ui("取消  Esc"), Dismiss, Well, Wash, 15), 10, 9);
        Place(bar, TextSlot(Ui("即将开始"), 107, 18, 13, TextInk, 650), 52, 6);
        Place(bar, TextSlot(Ui("点击数字立即开始"), 107, 16, 11, Secondary, 450), 52, 25);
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
        Place(bar, Key(dial, 36, 36, Ui("立即开始"), StartRecording, Accent, Accent, 10), 162, 6);
        Grip(bar, 199);
        return bar;
    }

    private Canvas ProgressBar()
    {
        bool saving = Phase == RecorderPhase.Saving;
        var bar = Row(224, 48);
        Place(bar, new ProgressRing { IsActive = true, Width = 20, Height = 20, Foreground = Accent }, 18, 14);
        var status=!saving?Ui("正在准备录制…"):_finishing switch
        {
            TakeEnd.Restart=>Ui("正在准备重录…"),TakeEnd.Discard=>Ui("正在移入回收站…"),_=>Ui("正在保存录制…")
        };
        Place(bar,Center(Label(status,13,TextInk,600),142,48),40,0);
        if (!saving) Place(bar, Key(Icon("close", Secondary, 16), 30, 30, Ui("取消录制"), Stop, Soft, Well, 15), 186, 9);
        return bar;
    }
}
