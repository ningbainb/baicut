using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private string _talkText = "";
    private ContentDialog? _talking;

    private async Task RecordCamera()
    {
        if (_dialog || _closed || _loading || Program.Inspect != null) return;
        PausePlayback();
        _dialog = true;
        string? result = null;
        try
        {
            var panel = Rail(10, true);
            panel.Width = 404;
            var script = new TextBox
            {
                Text = _talkText,
                Height = 148,
                MaxLength = 24000,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Header = "提词器文稿（可选）",
                PlaceholderText = "输入讲稿，录制时自动滚动。文稿不进入成片。"
            };
            var microphone = new CheckBox { Content = "同时录制默认麦克风", IsChecked = false };
            var speed = new Slider { Header = "提词滚动速度", Minimum = 5, Maximum = 65, Value = 21, StepFrequency = 1 };
            panel.Children.Add(script);
            panel.Children.Add(speed);
            panel.Children.Add(microphone);
            var tip = Copy("仅录摄像头画面。视频保存在录制目录，停止后加入剪辑台。", 12, Sub);
            tip.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(tip);
            var prompt = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "录制口播",
                Content = panel,
                PrimaryButtonText = "开启摄像头并录制",
                CloseButtonText = "取消"
            };
            var action = await prompt.ShowAsync();
            _talkText = script.Text;
            if (action != ContentDialogResult.Primary) return;

            var view = Rail(10, true);
            view.Width = 404;
            var label = Copy("正在开启摄像头…", 13, 0xB5353C, 600);
            var top = Matrix([-1, 100]);
            Put(top, label);
            var preview = Put(top, new MediaPlayerElement { AreTransportControlsEnabled = false, Width = 100, Height = 60, IsHitTestVisible = false }, 1);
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
            if (!string.IsNullOrWhiteSpace(_talkText))
            {
                view.Children.Add(scroll);
                Pair(view, "暂停提词", "继续提词", () => read.Stop(), () => read.Start());
            }
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Content = view, Title = "摄像头口播", CloseButtonText = "停止并保存" };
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
                await camera.Start(folder, true, microphone.IsChecked == true, () => stopped);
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
                        label.Text = (microphone.IsChecked == true ? "● 摄像头与麦克风  " : "● 摄像头  ") + Stamp(EditSession.Ticks(elapsed.Elapsed));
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

    private sealed class TimerScope(Microsoft.UI.Dispatching.DispatcherQueueTimer timer) : IDisposable
    {
        public Microsoft.UI.Dispatching.DispatcherQueueTimer Clock => timer;
        public void Dispose() => Clock.Stop();
    }
}
