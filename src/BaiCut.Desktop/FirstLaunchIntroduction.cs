using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

// A temporary, non-recording stage on the owner's display. The real window and its
// launch state stay intact behind it. No global hotkey, desktop capture or video player.
internal sealed partial class FirstLaunchIntroduction : Window
{
    private static FirstLaunchIntroduction? _active;
    private static bool _preparing;
    private static string Marker => Path.Combine(Program.Inspect ?? AppStorage.Home, "Guides", "intro.fold-b.v1.seen");
    private readonly Window _owner;
    private readonly FrameworkElement _anchor;
    private readonly BrandScene _scene;
    private readonly DispatcherQueueTimer _timeout;
    private bool _closed, _entered;
#if BAICUT_DIAGNOSTICS
    private bool _completed;
#endif

    internal static Image Logo(double size) => new()
    {
        Width = size, Height = size, IsHitTestVisible = false,
        Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "BaiCut.png")))
        { DecodePixelWidth = (int)(size * 4) }
    };

    internal static void Offer(Window owner, FrameworkElement? anchor, bool dark, bool replay = false)
    {
        if (Program.Inspect != null || anchor == null || _active != null || _preparing || (!replay && File.Exists(Marker))) return;
        if (anchor.IsLoaded) { _ = Open(owner, anchor, dark, replay); return; }
        anchor.Loaded += OnReady;
        void OnReady(object sender, RoutedEventArgs args)
        {
            anchor.Loaded -= OnReady;
            _ = Open(owner, anchor, dark, replay);
        }
    }

    private static async Task Open(Window owner, FrameworkElement anchor, bool dark, bool replay)
    {
        if (_active != null || _preparing) return;
        _preparing = true;
        try
        {
            bool motion = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            if (!motion && !replay) return;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(owner);
            var screen = DisplayArea.GetFromWindowId(owner.AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;
            var dpi = Native.GetDpiForWindow(hwnd) / 96d;
            if (dpi <= 0 || screen.Width <= 0 || screen.Height <= 0) return;
            var scene = new BrandScene(screen.Width / dpi, screen.Height / dpi, dpi, dark);
            await scene.Prepare(dark);
            if (!anchor.IsLoaded || !owner.AppWindow.IsVisible || Native.GetForegroundWindow() != hwnd ||
                anchor.ActualWidth < 1 || Native.GetDpiForWindow(hwnd) / 96d != dpi) return;
            var now = DisplayArea.GetFromWindowId(owner.AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;
            if (!now.Equals(screen)) return;
            var origin = new PointInt32();
            if (!Native.ClientToScreen(hwnd, ref origin)) return;
            var local = anchor.TransformToVisual(owner.Content).TransformPoint(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2));
            scene.Land(new Point((origin.X - screen.X) / dpi + local.X, (origin.Y - screen.Y) / dpi + local.Y), anchor.ActualWidth);
            if (!replay && !TryClaim()) return;
            var stage = _active = new FirstLaunchIntroduction(owner, anchor, scene, screen, motion);
            stage.Activate();
        }
        catch (Exception ex)
        {
            _active?.Finish();
            Program.Trace("Opening unavailable: " + ex.GetType().Name);
        }
        finally { _preparing = false; }
    }

    private static bool TryClaim()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Marker)!);
            using var flag = new FileStream(Marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private FirstLaunchIntroduction(Window owner, FrameworkElement anchor, BrandScene scene, RectInt32 screen, bool motion)
    {
        _owner = owner;
        _anchor = anchor;
        _scene = scene;
        Title = "baicut";
        var display = OverlappedPresenter.Create();
        display.SetBorderAndTitleBar(false, false);
        display.IsResizable = display.IsMinimizable = display.IsMaximizable = false;
        display.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(display);
        AppWindow.IsShownInSwitchers = false;
        SystemBackdrop = new TransparentBackdrop();
        AppWindow.MoveAndResize(screen);
        var skip = new Button
        {
            Style = (Style)Application.Current.Resources["BarButton"],
            Content = scene.View, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            UseSystemFocusVisuals = false
        };
        AutomationProperties.SetName(skip, "baicut 开场，点按或按 Esc 跳过");
        skip.Click += (_, _) => Finish();
        skip.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Escape or VirtualKey.Enter or VirtualKey.Space or VirtualKey.Right)
            { e.Handled = true; Finish(); }
        };
        Content = skip;
        _timeout = DispatcherQueue.CreateTimer();
        _timeout.Interval = TimeSpan.FromMilliseconds(motion ? 5300 : 1500);
        _timeout.IsRepeating = false;
        _timeout.Tick += (_, _) => Finish();
        _timeout.Start();
        _owner.Closed += OwnerClosed;
        _anchor.Unloaded += AnchorLost;
        Closed += (_, _) =>
        {
            _closed = true;
            _active = null;
            _timeout.Stop();
            _owner.Closed -= OwnerClosed;
            _anchor.Unloaded -= AnchorLost;
            _scene.Stop();
        };
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) _entered = true;
            else if (_entered) Finish();
        };
        AppWindow.Changed += (_, change) =>
        {
            if (_entered && !_closed && (change.DidSizeChange || change.DidPositionChange) &&
                (AppWindow.Size.Width != screen.Width || AppWindow.Size.Height != screen.Height ||
                AppWindow.Position.X != screen.X || AppWindow.Position.Y != screen.Y)) Finish();
        };
        skip.Loaded += (_, _) =>
        {
            if (_closed) return;
            try
            {
                skip.Focus(FocusState.Programmatic);
                scene.Begin(() =>
                {
#if BAICUT_DIAGNOSTICS
                    _completed = true;
#endif
                    Finish();
                });
                if (!motion) scene.Still(2.91);
            }
            catch (Exception) { Finish(); }
        };
    }

#if BAICUT_DIAGNOSTICS
    internal static async Task InspectAsync(Window owner, FrameworkElement anchor, string folder)
    {
        if (!TryClaim() || TryClaim()) throw new InvalidOperationException("Brand marker must be single-use.");
        foreach (var dark in new[] { false, true })
        {
            var scene = new BrandScene(960, 540, 1, dark);
            await scene.Prepare(dark);
            scene.Land(new Point(470, 460), 28);
            var dpi = Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(owner)) / 96d;
            var stage = new FirstLaunchIntroduction(owner, anchor, scene,
                new RectInt32(-8600, -6900, (int)(960*dpi), (int)(540*dpi)), true);
            try
            {
                stage.Activate();
                await Task.Delay(260);
                if (!dark)
                {
                    scene.Still(.57);
                    await Task.Delay(110);
                    await Inspection.SaveAsync(scene.View, folder, "intro-signature");
                }
                if (!dark) scene.Still(2.91);
                else
                {
                    await Task.Delay(720);
                    if (File.Exists(Path.Combine(folder, "cadence.bench")))
                    {
                        var handle = WinRT.Interop.WindowNative.GetWindowHandle(stage);
                        Program.Trace(await WindowCadence.Measure(handle, 1280));
                    }
                    else await Task.Delay(1280);
                    await Task.Delay(500);
                }
                await Task.Delay(110);
                await Inspection.SaveAsync(scene.View, folder, dark ? "intro-dark" : "intro");
                if (dark)
                {
                    for (int i = 0; i < 55 && !stage._closed; i++) await Task.Delay(50);
                    if (!stage._completed || !stage._closed || scene.View.Children.Count != 0)
                        throw new InvalidOperationException("Brand stage did not complete or release its layers.");
                }
            }
            finally { stage.Finish(); }
        }
        Program.Trace("Brand stage OK: signature, lockup, reverse, dismissal.");
    }
#endif

    private void OwnerClosed(object sender, WindowEventArgs e) => Finish();
    private void AnchorLost(object sender, RoutedEventArgs e) => Finish();
    private void Finish()
    {
        if (_closed) return;
        _closed = true;
        Close();
    }
}
