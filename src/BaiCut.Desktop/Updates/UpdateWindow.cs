using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace BaiCut.Desktop;

internal sealed partial class UpdateWindow : Window
{
    private static UpdateWindow? _active;
    internal static bool IsOpen => _active != null;
    private readonly Window _owner;
    private readonly Func<string?> _block;
    private readonly StackPanel _body = new() { Spacing = 16, Margin = new Thickness(24, 20, 24, 22) };
    private readonly TextBlock _status = new() { FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detail = new() { FontSize = 13, Opacity = .78, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
    private readonly Button _action = new() { MinWidth = 108, CornerRadius = new CornerRadius(9) };
    private readonly Button _later = new() { Content = "关闭", MinWidth = 72, CornerRadius = new CornerRadius(9) };
    private readonly CheckBox _auto = new() { Content = "每天空闲时自动检查更新", IsChecked = AppUpdates.Automatic, FontSize = 13 };
    private readonly HyperlinkButton _notes = new() { Content = "发行说明 ↗", FontSize = 13, Padding = new Thickness(0, 4, 0, 4) };
    private readonly CancellationTokenSource _stop = new();
    private bool _closed, _busy;
    private BaiCutRelease? _next;
    private string? _package;

    internal static void Open(Window owner, bool dark, Func<string?> block)
    {
        if (_active != null) { _active.Activate(); return; }
        var view = _active = new UpdateWindow(owner, dark, block);
        view.Activate();
        _ = view.Run();
    }

    private UpdateWindow(Window owner, bool dark, Func<string?> block)
    {
        _owner = owner;
        _block = block;
        Title = "BaiCut 更新";
        BaiCutBrand.Apply(this);
        var screen = Native.WorkArea(WinRT.Interop.WindowNative.GetWindowHandle(owner));
        var dpi = Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        int width = Math.Min(screen.Width, (int)(468 * dpi));
        int height = Math.Min(screen.Height, (int)(392 * dpi));
        AppWindow.MoveAndResize(new RectInt32(Program.Inspect == null ? screen.Left + (screen.Width - width) / 2 : -5000,
            Program.Inspect == null ? screen.Top + (screen.Height - height) / 2 : -2800, width, height));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.IsMaximizable = presenter.IsResizable = false;

        SolidColorBrush Fill(byte value) => new(Color.FromArgb(255, value, value, value));
        var surface = new ScrollViewer
        {
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
            Background = Fill(dark ? (byte)30 : (byte)247), Content = _body
        };
        Content = surface;
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 13 };
        top.Children.Add(BaiCutBrand.Logo(50));
        var heading = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = "BaiCut", FontSize = 23, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        heading.Children.Add(new TextBlock { Text = $"当前版本  {AppUpdates.Current}  ·  {(AppStorage.Portable ? "便携版" : "Windows x64")}", FontSize = 12, Opacity = .70 });
        top.Children.Add(heading);
        _body.Children.Add(top);
        var info = new StackPanel { Spacing = 8 };
        info.Children.Add(_status);
        info.Children.Add(_detail);
        info.Children.Add(_bar);
        _body.Children.Add(new Border
        {
            Background = Fill(dark ? (byte)45 : (byte)255), Child = info, CornerRadius = new CornerRadius(14),
            Padding = new Thickness(17, 15, 17, 15), MinHeight = 115
        });
        var controls = new StackPanel { Spacing = 1 };
        controls.Children.Add(_auto);
        controls.Children.Add(new TextBlock
        {
            Text = "只查询 GitHub 公开版本。下载和安装都由你确认。",
            FontSize = 12, Opacity = .7, TextWrapping = TextWrapping.Wrap
        });
        _body.Children.Add(controls);
        var buttons = new Grid();
        buttons.Children.Add(_notes);
        _notes.HorizontalAlignment = HorizontalAlignment.Left;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        _action.Background = Fill(dark ? (byte)245 : (byte)23);
        _action.Foreground = Fill(dark ? (byte)20 : (byte)255);
        actions.Children.Add(_later);
        actions.Children.Add(_action);
        buttons.Children.Add(actions);
        _body.Children.Add(buttons);
        _notes.Click += (_, _) =>
        {
            try { using var page = Process.Start(new ProcessStartInfo(_next?.Notes ?? BaiCutRelease.Releases) { UseShellExecute = true }); }
            catch { _detail.Text = "无法启动浏览器。请访问 baicut.1521003.xyz 查看版本。"; }
        };
        _action.Click += (_, _) => _ = Run();
        _later.Click += (_, _) => Close();
        _auto.Click += (_, _) =>
        {
            if (!AppUpdates.SetAutomatic(_auto.IsChecked == true))
            {
                _auto.IsChecked = AppUpdates.Automatic;
                _detail.Text = "无法保存偏好，请检查数据目录的写入权限。";
            }
        };
        _owner.Closed += OnOwnerClosed;
        Closed += (_, _) =>
        {
            _owner.Closed -= OnOwnerClosed;
            _closed = true;
            _active = null;
            _stop.Cancel();
            if (!_busy) _stop.Dispose();
        };
    }

    private void OnOwnerClosed(object sender, WindowEventArgs args) => Close();

    private void Status(string title, string description)
    {
        _status.Text = title;
        _detail.Text = description;
    }

    private void Idle()
    {
        _bar.IsIndeterminate = false;
        _bar.Visibility = Visibility.Collapsed;
        _later.Content = "关闭";
        _action.IsEnabled = true;
        _action.Content = _next == null ? "重新检查" : _package == null ? "下载安装包" :
            AppStorage.Portable ? "另行安装" : "退出并安装";
    }

    private async Task Run()
    {
        if (_busy || _closed) return;
        _busy = true;
        _bar.Visibility = Visibility.Visible;
        _bar.IsIndeterminate = true;
        _action.IsEnabled = false;
        _action.Content = "请稍候";
        _later.Content = "取消";
        var token = _stop.Token;
        try
        {
            if (_next == null)
            {
                if (!BaiCutRelease.SupportedVersion(AppUpdates.Current))
                {
                    Status("开发构建", "请从发行说明选择公开版本。");
                    return;
                }
                Status("正在检查更新…", "正在向 GitHub 查询 Windows 版本。");
                _next = await AppUpdates.Check(token);
                if (_closed) return;
                if (_next == null) Status("已是最新版本", "当前通道暂无更高版本。");
                else Status("发现新版本  " + _next.Version,
                    $"Windows x64  ·  {_next.Size / 1048576d:F1} MiB。下载后将核对 SHA-256。" +
                    (AppStorage.Portable ? "这是独立安装版，不会升级便携目录。" : "当前安装包未签名。"));
            }
            else if (_package == null)
            {
                Status("正在下载更新", "正在连接加速线路…");
                var progress = new Progress<Transfer>(p =>
                {
                    if (_closed || !_busy || _package != null) return;
                    _bar.IsIndeterminate = false;
                    _bar.Value = 100d * p.Received / p.Total;
                    _detail.Text = $"{(p.Official ? "GitHub 直连" : "加速下载")}  ·  {p.Received / 1048576d:F1} / {p.Total / 1048576d:F1} MiB";
                });
                _package = await UpdateClient.Public.Download(_next, AppUpdates.Staging, progress, token);
                if (_closed) return;
                Status("校验通过  ·  " + _next.Version, AppStorage.Portable ?
                    "这是未签名的 Windows 安装版。会打开安装向导，便携版本身和数据保持原样。" :
                    "请保存工程并关闭其他 BaiCut 窗口。确认后将退出并打开安装向导，Windows 可能提示发布者未知。");
            }
            else
            {
                if (_block() is { } reason) { Status("暂时不能安装", reason); return; }
                Status("正在复核安装包…", "请稍候。");
                using var verified = await UpdateClient.OpenVerified(_next, _package, token);
                if (_closed) return;
                if (AppUpdates.StartSetup(_package, _block) is { } message)
                {
                    Status("暂时不能安装", message);
                    return;
                }
                Close();
                if (!AppStorage.Portable) _owner.Close();
            }
        }
        catch (Exception) when (_closed) { }
        catch (InvalidDataException)
        {
            _package = null;
            _next = null;
            Status("无法验证更新", "版本信息不完整，或文件与 GitHub 校验值不符。没有运行安装包。");
        }
        catch (Exception ex)
        {
            if (_package != null && ex is FileNotFoundException or DirectoryNotFoundException) _package = null;
            Status(_next == null ? "检查暂未完成" : _package == null ? "下载未完成" : "未能启动安装程序",
                ex is IOException or UnauthorizedAccessException ? "请检查磁盘空间和写入权限，再重试。" :
                "当前版本不受影响。可以稍后重试，也可以从发行说明获取安装包。");
        }
        finally
        {
            _busy = false;
            if (_closed) _stop.Dispose();
            else Idle();
        }
    }

#if BAICUT_DIAGNOSTICS
    internal static async Task InspectAsync(Window owner, string folder)
    {
        if (!BaiCutRelease.SupportedVersion(AppUpdates.Current)) throw new InvalidDataException("Missing app version");
        var view = new UpdateWindow(owner, false, () => "blocked");
        try
        {
            view.Status("已是最新版本", "当前通道暂无更高版本。");
            view.Idle();
            view.Activate();
            await Task.Delay(280);
            await Inspection.SaveAsync((FrameworkElement)view.Content, folder, "updates");
            if (AppUpdates.StartSetup("invalid", () => null) == null) throw new InvalidOperationException();
            if (!AppUpdates.SetAutomatic(false) || AppUpdates.Automatic || !AppUpdates.SetAutomatic(true) || !AppUpdates.Automatic)
                throw new InvalidOperationException("Update preference");
        }
        finally { view.Close(); }
    }
#endif
}
