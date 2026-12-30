using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;
using Windows.Devices.Enumeration;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private string _talkText = "";
    private ContentDialog? _talking;

    private async Task RecordCamera(bool deviceMode = false)
    {
        if (_dialog || _closed || _loading || Program.Inspect != null) return;
        PausePlayback();
        _dialog = true;
        string? result = null;
        try
        {
            var panel = Rail(10, true);
            panel.Width = 404;
            // Device enumeration starts only after the user explicitly opens this sheet.
            var cameras = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            if (_closed) return;
            if (cameras.Count == 0) { Notify(deviceMode ? "未找到视频采集卡或摄像头。也可以选择投屏软件的窗口。" : "未检测到摄像头。"); return; }
            var inputs = await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture);
            var choose = SelectBox(deviceMode ? "视频输入 · 摄像头或 UVC 采集卡" : "摄像头", cameras.Select(x => x.Name).ToArray(), 0);
            var resolution = SelectBox("录制清晰度", ["720p", "1080p"], deviceMode ? 1 : 0);
            var channels = SelectBox("音频输入", ["默认麦克风", .. inputs.Select(x => x.Name)], 0);
            channels.Visibility = Visibility.Collapsed;
            panel.Children.Add(choose); panel.Children.Add(resolution);
            var script = new TextBox
            {
                Text = _talkText,
                Height = 110,
                MaxLength = 24000,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Header = "提词器文稿（可选）",
                PlaceholderText = "输入讲稿，录制时自动滚动。文稿不进入成片。"
            };
            var microphone = new CheckBox { Content = "同时录制麦克风或采集卡音频", IsChecked = false };
            microphone.Click += (_, _) => channels.Visibility = microphone.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            var mirror = new CheckBox { Content = "镜像", IsEnabled = ClipRenderer.Available };
            var beauty = new CheckBox { Content = "轻柔肤", IsEnabled = ClipRenderer.Available };
            var options = Rail(12); options.Children.Add(mirror); options.Children.Add(beauty);
            var cameraOptions = deviceMode ? Visibility.Collapsed : Visibility.Visible;
            var speed = new Slider { Header = "提词滚动速度", Minimum = 5, Maximum = 65, Value = 21, StepFrequency = 1 };
            script.Visibility = speed.Visibility = options.Visibility = cameraOptions;
            panel.Children.Add(script); panel.Children.Add(speed);
            panel.Children.Add(microphone); panel.Children.Add(channels); panel.Children.Add(options);
            var tip = Copy(deviceMode ? "选择 Windows 识别的视频输入。手机或平板可以经采集卡接入，也可切到窗口模式录制投屏窗口。" :
                ClipRenderer.Available ? "提词不会录入。镜像和柔肤在停止后处理，保留原片。" : "提词不会录入。镜像与柔肤需要本机 FFmpeg。", 12, Sub);
            tip.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(tip);
            var prompt = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = deviceMode ? "录制外接设备" : "录制口播",
                Content = new ScrollViewer { Content = panel, MaxHeight = Math.Min(490, Math.Max(280, _root.ActualHeight - 205)) },
                PrimaryButtonText = deviceMode ? "开始采集" : "开启摄像头并录制",
                CloseButtonText = "取消"
            };
            var action = await prompt.ShowAsync();
            _talkText = script.Text;
            if (action != ContentDialogResult.Primary) return;

            var view = Rail(10, true);
            view.Width = 404;
            var label = Copy("正在开启摄像头…", 13, 0xB5353C, 600);
            var large = deviceMode || string.IsNullOrWhiteSpace(_talkText);
            var top = Matrix(large ? [-1] : [-1, 100], large ? [32, 224] : null);
            Put(top, label);
            var preview = Put(top, new MediaPlayerElement { AreTransportControlsEnabled = false, Width = large ? 396 : 100, Height = large ? 222 : 60, IsHitTestVisible = false }, large ? 0 : 1, large ? 1 : 0);
            if (mirror.IsChecked == true) { preview.RenderTransformOrigin = new Windows.Foundation.Point(.5, .5); preview.RenderTransform = new Microsoft.UI.Xaml.Media.ScaleTransform { ScaleX = -1 }; }
            view.Children.Add(top);
            var spoken = Copy(_talkText, 23, White, 540);
            spoken.TextWrapping = TextWrapping.Wrap;
            spoken.TextTrimming = TextTrimming.None;
            spoken.Margin = new Thickness(19, 24, 19, 50);
            var scroll = new ScrollViewer
            {
                Content = spoken,
                Height = 211,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = ColorOf(0x171F30),
                CornerRadius = new CornerRadius(10)
            };
            var read = Stopwatch.StartNew();
            if (!large)
            {
                view.Children.Add(scroll);
                Pair(view, "暂停提词", "继续提词", () => read.Stop(), () => read.Start());
            }
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Content = view, Title = deviceMode ? "外接设备" : "摄像头口播", CloseButtonText = "停止并保存" };
            _talking = dialog;
            var visible = dialog.ShowAsync();
            using var devicePreview = new MediaPlayer { AutoPlay = false, IsMuted = true };
            using var timer = new TimerScope(DispatcherQueue.CreateTimer());
            await using var camera = new DeviceTake();
            Windows.Media.Core.MediaSource? liveSource = null;
            bool stopped = false;
            dialog.Closing += (_, _) => stopped = true;
            try
            {
                var folder = RecorderSettings.Load().Folder;
                string? audio = channels.SelectedIndex > 0 ? inputs[channels.SelectedIndex - 1].Id : null;
                await camera.Start(folder, true, microphone.IsChecked == true, () => stopped, cameras[choose.SelectedIndex].Id, audio, resolution.SelectedIndex == 1);
                var elapsed = Stopwatch.StartNew();
                read.Restart();
                if (!stopped)
                {
                    try
                    {
                        liveSource = camera.Preview();
                        if (liveSource != null)
                        {
                            preview.SetMediaPlayer(devicePreview);
                            devicePreview.Source = liveSource;
                            devicePreview.Play();
                        }
                        else preview.Visibility = Visibility.Collapsed;
                    }
                    catch (Exception) { preview.Visibility = Visibility.Collapsed; }
                    timer.Clock.Interval = TimeSpan.FromMilliseconds(33);
                    timer.Clock.Tick += (_, _) =>
                    {
                        if (stopped) return;
                        label.Text = (deviceMode ? "● 设备   " : microphone.IsChecked == true ? "● 摄像头与麦克风  " : "● 摄像头  ") + Stamp(EditSession.Ticks(elapsed.Elapsed));
                        if (camera.Failure != null) { dialog.Hide(); return; }
                        if (read.IsRunning && scroll.ScrollableHeight > 0)
                            scroll.ChangeView(null, Math.Min(scroll.ScrollableHeight, read.Elapsed.TotalSeconds * speed.Value), null, true);
                    };
                    timer.Clock.Start();
                }
                await visible;
                timer.Clock.Stop();
                devicePreview.Pause();
                devicePreview.Source = null;
                preview.SetMediaPlayer(null);
                result = await camera.Stop(!stopped || elapsed.ElapsedMilliseconds > 100);
                if (camera.Failure != null) Notify("摄像头录制中断，请核对已保存的内容。");
                else if (result != null && !_closed && (mirror.IsChecked == true || beauty.IsChecked == true))
                    result = await FinishPortrait(result, mirror.IsChecked == true, beauty.IsChecked == true);
            }
            finally
            {
                timer.Clock.Stop();
                _talking = null;
                if (!stopped) dialog.Hide();
                liveSource?.Dispose();
            }
        }
        catch (OperationCanceledException) { Notify("已取消摄像头录制。"); }
        catch (Exception ex) { Notify("摄像头录制未完成，请检查设备和权限。" + ex.Message); }
        finally { _dialog = false; _talking = null; }
        if (result != null && !_closed) await ImportMany([result]);
    }

    private async Task<string> FinishPortrait(string original, bool mirror, bool beauty)
    {
        using var stop = new CancellationTokenSource();
        _exportCancel = stop;
        var meter = new ProgressBar { Width = 320, Minimum = 0, Maximum = 100, Foreground = ColorOf(Blue) };
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "处理口播镜头", Content = meter, CloseButtonText = "使用原片" };
        bool done = false;
        dialog.Closing += (_, _) => { if (!done) stop.Cancel(); };
        try
        {
            var shown = dialog.ShowAsync();
            try
            {
                var raw = await VideoAsset.Load(original);
                var clip = new EditClip(Guid.NewGuid(), raw.Id, 0, raw.Duration);
                return await ClipRenderer.Render(raw, clip, new(beauty ? ClipEffect.Beauty : ClipEffect.Mirror, Flip: mirror),
                    Path.GetDirectoryName(original)!, new Progress<double>(v => meter.Value = v), stop.Token);
            }
            finally { done = true; dialog.Hide(); await shown; }
        }
        catch (OperationCanceledException) { return original; }
        catch (Exception ex) { Notify("口播已录制，效果处理失败，已保留原片。" + ex.Message); return original; }
        finally { _exportCancel = null; }
    }

    private sealed class TimerScope(Microsoft.UI.Dispatching.DispatcherQueueTimer timer) : IDisposable
    {
        public Microsoft.UI.Dispatching.DispatcherQueueTimer Clock => timer;
        public void Dispose() => Clock.Stop();
    }
}
