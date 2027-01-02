using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal enum Sheet { None, Settings, Files, Input, Sources, Details, ConfirmTake, RecordingInfo, Report, Error, Pointer, Guide, Help, Archive }

internal sealed partial class RecorderWindow : Window
{
    private readonly RecorderSettings _settings = Program.Inspect is null ? RecorderSettings.Load() : new();
    private readonly RecorderFlow _flow = new();
    private readonly Canvas _root = new() { Background = Empty };
    private bool _motion=>InterfaceMotion.Allowed;
    private readonly nint _hwnd;
    private readonly Native.SubclassProc _callback;
    private readonly DispatcherQueueTimer _tick;
    private readonly DispatcherQueueTimer _morph;
    private readonly Stopwatch _animation = new();
    private Canvas? _liveLeading,_liveTrailing;
    private Border? _barPlate, _cardPlate;
    private Button? _menuKey;
    private Canvas? _retiringCard;
    private BarState? _barState;

    // Keep one mounted bar across menu changes. Only compare inputs which
    // affect the bar, never cache the cards, device surfaces or their data.
    private readonly record struct BarState(RecorderPhase Phase, bool Dark, bool English,
        bool Phone, bool PhoneAudio, int Studio, bool Mirror, bool Beauty, bool Busy,
        bool Display, bool Region, bool Mic, bool Camera, bool Sound, bool Muted,
        bool Compact, bool Script, bool Keyboard, bool Warning, string? Stop, string? Pause);

    private BarState? CurrentBarState()
    {
        if(Program.Inspect!=null && !Program.SurfaceCheck && !Program.MotionCheck)return null;
        if(Phase==RecorderPhase.Idle)
        {
            if(_sheet is not (Sheet.None or Sheet.Settings or Sheet.Files or Sheet.Pointer))return null;
        }
        else if(Phase is not (RecorderPhase.Live or RecorderPhase.Paused) ||
            _sheet is not (Sheet.None or Sheet.Details or Sheet.ConfirmTake or Sheet.RecordingInfo))return null;
        return new(Phase,Dark,English,_phone,_phoneAudio,_studioMode,_studioMirror,_studioBeauty,_launchingStudio,
            _settings.Screen,_settings.Region,_microphone,_camera,SystemOn,_muted,_compact,PromptOpen,
            KeyboardHints,_qualityWarning,_stopHotKey,_pauseHotKey);
    }
    private readonly RectangleGeometry _leadingClip=new();
    private bool _animating;
    private Sheet _displayedSheet;
    private RecorderPhase? _displayedPhase;
    private readonly Stopwatch _countdown = new();
    private readonly List<TimeSpan> _markers = [];
    private const int Pad = 20;
    private int _center, _bottom, _barHeight, _barWidth, _windowWidth, _windowHeight;
    private double _scale;
    private RectInt32 _from, _to;
    private Canvas? _bar, _card;
    private FrameworkElement? _brandAnchor;
    private TextBlock? _clockText;
    private ProgressRing? _countdownRing;
    private bool _compact, _microphone, _muted, _closing, _closeAfterSave, _folderOpen;
    private bool _canExclude;
    private const string DefaultStopKey = "Ctrl+Alt+F10", DefaultPauseKey = "Ctrl+Alt+F9";
    private string? _stopHotKey, _pauseHotKey, _markerKey;
    private int _seconds, _wheelDirection;
    private string? _message, _toast, _sourceName;
    private long _toastUntil;
    private Sheet _sheet;
    private RecordingSession? _session;
    private RecordedClip? _last;
    private RecordingTarget? _selection;
    private IReadOnlyList<SourceChoice> _choices = [];
    private RecorderPhase Phase => _flow.Phase;

    internal RecorderWindow()
    {
        Title = BaiCut.Media.Windows.AppStorage.Portable ? Ui("BaiCut 便携版") : "BaiCut";
        BaiCutBrand.Apply(this);
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _script=new(DispatcherQueue);
        _script.SaveFailed+=()=>{if(!_closing)Toast(Ui("讲稿暂未保存，请检查本机数据目录"));};
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        Native.PrepareComposition();
        SystemBackdrop = new TransparentBackdrop();
        int noCorners = 1;
        Native.DwmSetWindowAttribute(_hwnd, 33, ref noCorners, sizeof(int));
        _callback = WindowMessage;
        Native.SetWindowSubclass(_hwnd, _callback, 1, 0);
        _tick = DispatcherQueue.CreateTimer();
        _tick.Interval = TimeSpan.FromMilliseconds(100);
        _tick.Tick += (_, _) => Tick();
        _morph = DispatcherQueue.CreateTimer();
        _morph.Interval=TimeSpan.FromMilliseconds(325);
        _morph.IsRepeating=false;
        _morph.Tick+=(_,_)=>{if(_animating)AnimateWindow(true);};
        Content = _root;
        _root.PreviewKeyDown += GuideKeys;
        _root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKey), true);
        _root.PointerPressed += (_, e) =>
        {
            if (_sheet != Sheet.None && ReferenceEquals(e.OriginalSource, _root)) Dismiss();
        };
        AppWindow.Closing += (_, e) =>
        {
            if (_closing) return;
            e.Cancel = true;
            DispatcherQueue.TryEnqueue(Quit);
        };
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) EndDrag();
            else if(!_closing&&!_folderOpen&&Phase==RecorderPhase.Idle&&_sheet==Sheet.None&&UiText.Reload())Render(false);
            if (e.WindowActivationState == WindowActivationState.Deactivated && !_folderOpen && !UsbBusy && !_awaitingCast &&
                !(_phone && _sheet==Sheet.Sources && _mirror!=null) &&
                Program.Inspect == null && _sheet is Sheet.Sources or Sheet.Settings or Sheet.Archive or Sheet.Files or Sheet.Input or Sheet.Details or Sheet.ConfirmTake or Sheet.RecordingInfo or Sheet.Pointer)
                Dismiss();
        };
        Closed += (_, _) =>
        {
            _closing = true;
            EndDrag();
            _tick.Stop();
            CancelMorph();
            ResetPhone();
            _recovering?.Cancel();
            _=_preview.Stop();
            EndBubble();
            _prompt?.Shutdown();
            _script.Flush();
            _shadow.Dispose();
            UnbindKeys();
            Native.RemoveWindowSubclass(_hwnd, _callback, 1);
        };
    }

    internal void ShowBar()
    {
        _scale = Native.GetDpiForWindow(_hwnd) / 96d;
        var work = Native.WorkArea(0);
        _center = (work.Left + work.Right) / 2;
        _bottom = work.Bottom - Px(50);
        if (Program.Inspect == null) PrepareFirstUse();
        Render(false);
        if(Program.UpdateProbe)
        {
            AppWindow.Show(false);
            _ = VerifyFirstFrame();
            return;
        }
        Activate();
        _outline = null;
        ShapeWindow(_to);
        FirstLaunchIntroduction.Offer(this, _brandAnchor, Dark);
        _ = AppUpdates.OnIdle(() => AppWindow.IsVisible && UpdateBlock() == null && _sheet == Sheet.None,
            () => Toast(Ui("发现新版本，打开录制设置查看")), () => _closing);
        if (Program.Inspect != null && !Program.SurfaceCheck)
        {
            _canExclude = Native.SetWindowDisplayAffinity(_hwnd, 0x11);
            Native.SetWindowDisplayAffinity(_hwnd, 0);
        }
        if (_root.XamlRoot != null) _root.XamlRoot.Changed += (_, _) =>
        {
            if (_closing || _dragging || _root.XamlRoot == null) return;
            double next = _root.XamlRoot.RasterizationScale;
            if (Math.Abs(next - _scale) > .01)
            {
                _scale = next;
                DispatcherQueue.TryEnqueue(() => Render(false));
            }
        };
#if BAICUT_DIAGNOSTICS
        if (Program.Inspect is { } folder)
        {
            if (Program.SurfaceCheck) return;
            if (Program.FixturePid == 0) _ = InspectAsync(folder);
            else
            {
                _settings.Folder = folder;
                _settings.SystemAudio = _settings.Cursor = false;
            }
        }
#endif
    }

    private async Task VerifyFirstFrame()
    {
        try
        {
            // Only signal success after startup, composition, layout and scheduled
            // dispatcher continuations succeeded. This branch never enters recording.
            for(int attempt=0;attempt<150&&(!_root.IsLoaded||_root.ActualWidth==0);attempt++)
                await Task.Delay(40);
            if(!_root.IsLoaded||_bar==null||_bar.ActualWidth<=0||_root.XamlRoot==null||
                !File.Exists(Path.Combine(AppContext.BaseDirectory,"Assets","BaiCut.png")))
                throw new InvalidDataException();
            await Task.Delay(650);
            Environment.ExitCode=73;
        }
        catch{Environment.ExitCode=1;}
        finally{Quit();}
    }

    private int Px(double value) => (int)Math.Round(value * _scale);
    private void Render(bool animate = true)
    {
        if (_closing) return;
        _retiringCard=null;
        EndDrag();
        bool resizing=_animating;
        CancelMorph();
        ClearPhonePreview();
        if (_sheet!=Sheet.Sources && _mirror!=null)ResetPhone();
        var state=CurrentBarState();
        bool keepBar=!resizing && state.HasValue && state==_barState && _bar!=null && _barPlate!=null;
        _barState=state;
        bool sheetChange=_displayedSheet!=_sheet;
        bool wasOpen=_card!=null;
        bool presenting=_motion && (animate || sheetChange || _displayedPhase!=Phase);
        _displayedSheet=_sheet;
        _displayedPhase=Phase;
        _root.RequestedTheme = Dark ? ElementTheme.Dark : ElementTheme.Light;
        if(!InputVisible)_=_preview.Stop();else _preview.Detach();
        _frameInfo=_gapInfo=null;
        if(keepBar)
        {
            if(_card!=null)_root.Children.Remove(_card);
            if(_cardPlate!=null)_root.Children.Remove(_cardPlate);
            if(_menuKey!=null)_menuKey.Background=MenuActive?Wash:Empty;
        }
        else
        {
            _root.Children.Clear();
            _liveLeading=_liveTrailing=null;
            _levelBars=null;
            _keyboardGlyph=null;
            _clockText=null;
            _countdownRing=null;
            _brandAnchor=null;
            _menuKey=null;
            _bar = Phase switch
            {
                RecorderPhase.Countdown => CountdownBar(),
                RecorderPhase.Starting or RecorderPhase.Saving => ProgressBar(),
                RecorderPhase.Live or RecorderPhase.Paused => LiveBar(),
                RecorderPhase.Review when _sheet==Sheet.Archive => ArchiveCard(),
                RecorderPhase.Review when _sheet==Sheet.Report && _metrics!=null => ReportCard(_metrics),
                RecorderPhase.Review when _last != null => Review(),
                _ => IdleBar()
            };
        }
        _cardPlate=null;
        _card = _sheet switch
        {
            Sheet.Archive when Phase==RecorderPhase.Idle => ArchiveCard(),
            Sheet.Guide => RecorderLesson(),
            Sheet.Help => RecorderHelp(),
            Sheet.Settings => SettingsCard(),
            Sheet.Input => InputCard(),
            Sheet.Files => FilesCard(),
            Sheet.Pointer => PointerCard(),
            Sheet.Sources => _phone ? PhoneSources() : SourcesCard(),
            Sheet.Details => LiveMenu(),
            Sheet.ConfirmTake => ConfirmTakeCard(),
            Sheet.RecordingInfo => DetailsCard(),
            Sheet.Report when Phase==RecorderPhase.Idle && _metrics!=null => ReportCard(_metrics),
            Sheet.Error => ErrorCard(),
            _ when _toast != null => ToastCard(_toast),
            _ => null
        };
        if(_bar!=null && _card!=null && _scale>0 && Program.Inspect==null)
        {
            var workHeight=Native.WorkArea(AppWindow.IsVisible?_hwnd:0).Height/_scale;
            int available=Math.Max(126,(int)(workHeight-_bar.Height-38));
            if(_card.Height>available)
            {
                var body=_card;
                _card=Row(body.Width,available);
                Place(_card,new ScrollViewer{Content=body,Width=body.Width,Height=available,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CornerRadius=new(14)},0,0);
            }
        }
        if (_bar==null) return;
        if (Phase == RecorderPhase.Review && _card == null && _bar.Height > 200) _compact = false;
        if (_sheet == Sheet.Guide) HighlightGuide(_bar);
        _barWidth = (int)_bar.Width;
        _barHeight = (int)_bar.Height;
        int extra = _card is null ? 0 : (int)_card.Height + 9;
        _windowWidth = Math.Max(_barWidth, (int)(_card?.Width ?? 0)) + 2 * Pad;
        _windowHeight = _barHeight + 2 * Pad + extra;
        var work = Native.WorkArea(AppWindow.IsVisible ? _hwnd : 0);
        int anchor=_center+(Phase is RecorderPhase.Live or RecorderPhase.Paused ? Px((_compact?-55:0)+(KeyboardHints?11:0)+(_qualityWarning?12:0)):0);
        int w = Px(_windowWidth), h = Px(_windowHeight);
        int x = Clamp(anchor - w / 2, work.Left - Px(12), work.Right - w + Px(12));
        int baseBottom = Clamp(_bottom, work.Top + Px(_barHeight + 8), work.Bottom - Px(6));
        bool below = extra > 0 && baseBottom - Px(_barHeight + extra) < work.Top && baseBottom + Px(extra) <= work.Bottom;
        int y = baseBottom - Px(Pad + _barHeight + (below ? 0 : extra));
        y = Clamp(y, work.Top - Px(12), work.Bottom - h + Px(12));
        if (Program.Inspect != null && (!Program.SurfaceCheck || !AppWindow.IsVisible)) { x = -4200; y = -2800; }
        double barY = Pad + (below ? 0 : extra);
        if (_card != null)
        {
            double cardY = Pad + (below ? _barHeight + 9 : 0);
            _cardPlate=Plate(_card,(_windowWidth-_card.Width)/2,cardY,14);
            if(presenting)
            {
                if(!wasOpen)InterfaceMotion.Popover(_card,below);
                else InterfaceMotion.Page(_card, sheetChange ? _sheet==Sheet.Settings ? -1 : 1 : 0);
            }
        }
        double barX=(_windowWidth-_bar.Width)/2;
        if(keepBar)
        {
            Canvas.SetLeft(_bar,barX);Canvas.SetTop(_bar,barY);
            Canvas.SetLeft(_barPlate!,barX);Canvas.SetTop(_barPlate!,barY);
        }
        else _barPlate=Plate(_bar,barX,barY,_compact?12:14);
        _to = new RectInt32(x, y, w, h);
        bool animateSize = presenting && _liveLeading!=null && _card is null && AppWindow.IsVisible &&
            AppWindow.Size.Height <= Px(102) && h <= Px(102) && AppWindow.Size.Width != w;
        if (animateSize)
        {
            var pos = AppWindow.Position;
            var size = AppWindow.Size;
            _from = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
            _animation.Restart();
            _animating=true;
            _morph.Start();
            _liveLeading!.Clip=_leadingClip;
            LayoutIsland(_from.Width/_scale-2*Pad,_from.Height/_scale-2*Pad);
            CompositionTarget.Rendering+=MorphFrame;
            InterfaceMotion.Cue(_bar,160);
            AnimateWindow();
        }
        else
        {
            _root.RenderTransform = null;
            if(!keepBar || AppWindow.Position.X!=x || AppWindow.Position.Y!=y ||
                AppWindow.Size.Width!=w || AppWindow.Size.Height!=h)AppWindow.MoveAndResize(_to);
            ShapeWindow(_to);
        }
        SyncPrompt();
        if(_card!=null && _prompt?.IsShowing==true)Native.SetWindowPos(_hwnd,-1,0,0,0,0,0x0013);
        _slidingSegment = null;
        _slidingToggle = null;
        _wheelDirection = 0;
        if (Phase is RecorderPhase.Countdown or RecorderPhase.Starting or RecorderPhase.Saving or RecorderPhase.Live or RecorderPhase.Paused || _toast != null)
            _tick.Start();
        else _tick.Stop();
    }

    private static int Clamp(int value, int min, int max) => Math.Clamp(value, min, Math.Max(min, max));

    private Border Plate(Canvas face, double left, double top, double radius)
    {
        // Offscreen visual snapshots lack the separate native shadow surface.
        for (int i = Program.Inspect != null && !Program.SurfaceCheck && !Program.MotionCheck ? 15 : 0; i > 0; i--)
        {
            var shadow = Box(face.Width + i * 2, face.Height + i * 2, radius + i,
                Ink(0x000000, (byte)((16 - i) * (Dark ? .83 : .33))));
            shadow.IsHitTestVisible = false;
            Place(_root, shadow, left - i, top - i + 4);
        }
        var background = Box(face.Width, face.Height, radius, Surface);
        background.BorderBrush = Ink(Dark ? 0xFFFFFFu : 0x0F192Cu, Dark ? (byte)42 : (byte)23);
        background.BorderThickness = new Thickness(.6);
        Place(_root, background, left, top);
        Place(_root, face, left, top);
        return background;
    }

    private void MorphFrame(object? sender,object args)=>AnimateWindow();

    // RecorderBarRow clips the leading segment only. Keep the stop target
    // and the drag grip at their natural size, even during a reversal.
    private void LayoutIsland(double width,double height)
    {
        if(_bar==null || _barPlate==null || _liveLeading==null || _liveTrailing==null)return;
        _bar.Width=_barPlate.Width=Math.Max(1,width);
        _bar.Height=_barPlate.Height=Math.Max(1,height);
        double lead=width-_liveTrailing.Width;
        Canvas.SetLeft(_liveTrailing,lead);
        Canvas.SetTop(_liveLeading,(height-_barHeight)*.5);
        Canvas.SetTop(_liveTrailing,(height-_barHeight)*.5);
        _leadingClip.Rect=new Windows.Foundation.Rect(0,0,Math.Max(0,lead),_barHeight);
    }

    private void CancelMorph()
    {
        if(!_animating)return;
        _animating=false;
        CompositionTarget.Rendering-=MorphFrame;
        _morph.Stop();
        _animation.Stop();
        LayoutIsland(_barWidth,_barHeight);
        if(_liveLeading!=null)_liveLeading.Clip=null;
    }

    private void AnimateWindow(bool settle=false)
    {
        if(!_animating || _closing)return;
        double t=settle || !_motion?1:Math.Clamp(_animation.Elapsed.TotalMilliseconds/225,0,1);
        double q = 1 - Math.Pow(1 - t, 4) * (1 + 3 * t);
        int At(int a, int b) => (int)Math.Round(a + (b - a) * q);
        var r = new RectInt32(At(_from.X, _to.X), At(_from.Y, _to.Y),
            At(_from.Width, _to.Width), At(_from.Height, _to.Height));
        if(t>=1 || AppWindow.Size.Width!=r.Width || AppWindow.Size.Height!=r.Height ||
            AppWindow.Position.X!=r.X || AppWindow.Position.Y!=r.Y)
        {
            LayoutIsland(t>=1?_barWidth:r.Width/_scale-2*Pad,t>=1?_barHeight:r.Height/_scale-2*Pad);
            AppWindow.MoveAndResize(r);
            ShapeWindow(r);
        }
        if(t>=1)CancelMorph();
    }

    private void BindLiveKeys()
    {
        if (Program.Inspect != null) return;
        Native.UnregisterHotKey(_hwnd, Native.CancelKey);
        _stopHotKey = Bind(Native.StopKey, VirtualKey.F10, DefaultStopKey);
        _pauseHotKey = Bind(Native.PauseKey, VirtualKey.F9, DefaultPauseKey);
        _markerKey = Bind(Native.MarkKey, VirtualKey.M, "Ctrl+Alt+M");

        string? Bind(int action, VirtualKey key, string primary)
        {
            if (Native.RegisterHotKey(_hwnd, action, 0x4003, (uint)key)) return primary;
            if (Native.RegisterHotKey(_hwnd, action, 0x4006, (uint)key)) return $"Ctrl+Shift+{key}";
            return null;
        }
    }

    private void UnbindKeys()
    {
        foreach (int key in new[] { Native.StopKey, Native.PauseKey, Native.CancelKey, Native.MarkKey })
            Native.UnregisterHotKey(_hwnd, key);
        _stopHotKey = _pauseHotKey = _markerKey = null;
    }

    private nint WindowMessage(nint hwnd, uint message, nuint key, nint data, nuint id, nuint reference)
    {
        if (message == Native.HotKey)
        {
            long generation=_flow.Generation;
            DispatcherQueue.TryEnqueue(() =>
            {
                if(_closing || generation!=_flow.Generation)return;
                if (key == Native.StopKey) Stop();
                if (key == Native.PauseKey) Pause();
                if (key == Native.MarkKey && Phase is RecorderPhase.Live or RecorderPhase.Paused) AddMarker();
                if (key == Native.CancelKey && Phase == RecorderPhase.Countdown) Dismiss();
            });
            return 0;
        }
        if (message == 0x0003 && !_closing && Native.GetWindowRect(_hwnd, out var moved))
            _shadow.Follow(moved.Left, moved.Top); // WM_MOVE
        if(message==0x0021 && InCapture && _sheet==Sheet.None)return 3; // WM_MOUSEACTIVATE: accept the first click without focus.
        if(message==0x0018 && key==0)
        {
            _shadow.Hide();
            if(InCapture && !_recoveringBar)DispatcherQueue.TryEnqueue(()=>EnsureRecordingBar(true));
        }
        if (message == 0x001F && _dragging) EndDrag(); // WM_CANCELMODE
        if (message == 0x007E && !_closing) DispatcherQueue.TryEnqueue(() =>
        {
            _prompt?.Suspend();
            if(AppWindow.IsVisible)Render(false);
        });
        if (message == 0x0084 && !_closing)
        {
            int x = unchecked((short)((long)data & 0xffff)) - AppWindow.Position.X;
            int y = unchecked((short)(((long)data >> 16) & 0xffff)) - AppWindow.Position.Y;
            if (x < Px(Pad) || y < Px(Pad) || x >= AppWindow.Size.Width - Px(Pad) || y >= AppWindow.Size.Height - Px(Pad))
                return -1;
        }
        return Native.DefSubclassProc(hwnd, message, key, data);
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || _closing) return;
        if (e.Key == VirtualKey.Escape)
        {
            if (_sheet != Sheet.None || Phase == RecorderPhase.Countdown) Dismiss();
            else if (Phase == RecorderPhase.Review) Reset();
            else if (Phase == RecorderPhase.Idle) Quit();
            else return;
        }
        else if (_sheet != Sheet.None) return;
        else if (e.Key == VirtualKey.Enter && Phase == RecorderPhase.Countdown) StartRecording();
        else if (e.Key == VirtualKey.Enter && Phase is RecorderPhase.Live or RecorderPhase.Paused) Stop();
        else if (e.Key == VirtualKey.Space && Phase is RecorderPhase.Live or RecorderPhase.Paused) Pause();
        else if (e.Key is VirtualKey.Space or VirtualKey.Enter && Phase == RecorderPhase.Idle) Pick();
        else if (e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right && Phase == RecorderPhase.Idle)
            SwitchMode(e.Key == VirtualKey.Down || e.Key == VirtualKey.Right ? 1 : -1);
        else return;
        e.Handled = true;
    }

    private void Toast(string text)
    {
        _toast = text;
        _toastUntil = Environment.TickCount64 + 2400;
        Render();
    }

    private void Dismiss()
    {
        LeaveRecorderGuide();
        if (_flow.Cancel()) { _selection = null; UnbindKeys(); }
        _sheet = Sheet.None;
        _toast = null;
        _choices = [];
        if(_phone)ResetPhone();
        if(_motion && _displayedPhase==Phase && !_closing && !_dragging && !_folderOpen &&
            _card is { IsLoaded:true, IsHitTestVisible:true } card &&
            _displayedSheet is Sheet.Settings or Sheet.Pointer or Sheet.Files or Sheet.Input or Sheet.Details or Sheet.RecordingInfo)
        {
            if(_displayedSheet==Sheet.Input)_=_preview.Stop();
            card.IsHitTestVisible=false;
            _retiringCard=card;
            InterfaceMotion.Leave(card);
            if(_cardPlate!=null)InterfaceMotion.Leave(_cardPlate);
            _=FinishDismiss(card);
        }
        else Render(false);
    }

    private async Task FinishDismiss(Canvas card)
    {
        await Task.Delay(InterfaceMotion.LeaveMilliseconds);
        // Never let a late dismissal remove a newly opened panel or stop
        // a drag. EndDrag finishes a dismissal held during pointer capture.
        if(!_closing && !_dragging && ReferenceEquals(card,_retiringCard))Render(false);
    }

    private void Reset()
    {
        _flow.Reset();
        _compact = false;
        _last = null;
        _selection = null;
        _toast = null;
        _sheet = Sheet.None;
        _muted = false;
        _markers.Clear();
        Render();
    }

    private string? UpdateBlock() =>
        _closing || _session != null || _recovering != null || _folderOpen ||
        Phase is not (RecorderPhase.Idle or RecorderPhase.Review)
            ? Ui("录制、保存或恢复正在进行。请等任务结束后再安装。") : null;

    private bool _quitting;
    private async void Quit()
    {
        if (_closing||_quitting) return;
        if (_session != null)
        {
            _closeAfterSave = true;
            Stop();
            return;
        }
        if(!_closeAfterSave&&Program.Inspect==null&&AppUpdates.AutoInstall)
        {
            _quitting=true;
            try { await AppUpdates.TryApplyOnExit(UpdateBlock); }
            catch { /* Updating is optional. */ }
            finally { _quitting=false; }
            if(_closing||_session!=null||UpdateBlock()!=null)return;
        }
        _closing = true;
        // Keep the dispatcher alive until camera control has been restored.
        try{await _preview.Stop().WaitAsync(TimeSpan.FromSeconds(4));}
        catch(TimeoutException){ /* A disconnected device may not return. */ }
        Close();
    }
}
