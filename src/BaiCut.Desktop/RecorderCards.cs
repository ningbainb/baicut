using System.Diagnostics;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private void TitleRow(Canvas card, string text, Action close)
    {
        var label = Label(text, 15, TextInk, 650);
        var slot = new Grid { Width = card.Width - 78, Height = 32 };
        label.HorizontalAlignment = HorizontalAlignment.Left;
        slot.Children.Add(label);
        Place(card, slot, 20, 13);
        Place(card, Key(Icon("close", Secondary, 14), 24, 24, "关闭", close, Well, Wash, 12),
            card.Width - 44, 16);
    }

    private void Divider(Canvas card, int top) =>
        Place(card, Box(card.Width - 40, 1, .5, Hairline), 20, top);

    private Grid TextSlot(string text, double width, double height, double size = 13, Brush? color = null,
        int weight = 500, HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        var grid = new Grid { Width = width, Height = height };
        var label = Label(text, size, color, weight);
        label.HorizontalAlignment = alignment;
        grid.Children.Add(label);
        grid.IsHitTestVisible = false;
        return grid;
    }

    private void Segment(Canvas card, int top, string caption, int left, string[] labels, int selected, Action<int> change)
    {
        Place(card, TextSlot(caption, left - 20, 34), 20, top);
        int width = (int)card.Width - left - 20;
        Place(card, Box(width, 33, 10, Well), left, top);
        double stride = (width - 5d) / labels.Length;
        for (int index = 0; index < labels.Length; index++)
        {
            int n = index;
            bool active = n == selected;
            double x = left + 2.5 + stride * n;
            if (active) Place(card, Box(stride, 28.5, 8, Ink(0x000000, 20)), x, top + 3.5);
            var button = Key(Label(labels[n], 12.5, active ? TextInk : Secondary, active ? 650 : 550), stride, 28,
                caption + " " + labels[n], () =>
                {
                    change(n);
                    _settings.Save();
                    Render(false);
                }, active ? Surface : Empty, active ? Surface : Wash, 8, false);
            Place(card, button, x, top + 2.5);
        }
    }

    private Button Toggle(string title, bool on, Action change)
    {
        var face = Row(34, 21);
        Place(face, Box(34, 21, 10.5, on ? Accent : Ink(Dark ? 0x525257u : 0xDBDBDEu)), 0, 0);
        Place(face, Box(17, 17, 8.5, Ink(0x000000, 35)), on ? 15 : 2, 3);
        Place(face, Box(17, 17, 8.5, Ink(0xFFFFFF)), on ? 15 : 2, 2);
        return Key(face, 38, 30, title + (on ? " 已开启" : " 已关闭"), change, Empty, Empty, 10, false);
    }

    private Canvas SettingsCard()
    {
        var card = Row(312, 413);
        TitleRow(card, "录制设置", Dismiss);
        var path = Row(288, 41);
        Place(path, Icon("folder", Secondary, 16), 8, 12);
        Place(path, TextSlot("保存位置", 70, 40), 32, 0);
        Place(path, TextSlot(Path.GetFileName(Path.TrimEndingDirectorySeparator(_settings.Folder)), 144, 40, 12.5,
            Secondary, 550, HorizontalAlignment.Right), 112, 0);
        Place(path, Icon("arrow", Muted, 13), 264, 13);
        Place(card, Key(path, 288, 41, _settings.Folder, () => _ = ChooseFolderAsync()), 12, 51);
        Divider(card, 96);
        Segment(card, 111, "倒计时", 110, ["关闭", "3 秒", "5 秒"], Array.IndexOf(new[] { 0, 3, 5 }, _settings.Countdown),
            n => _settings.Countdown = new[] { 0, 3, 5 }[n]);
        Segment(card, 155, "帧率", 110, ["30 fps", "60 fps"], _settings.Fps == 30 ? 0 : 1,
            n => _settings.Fps = n == 0 ? 30 : 60);
        int[] resolutions = [720, 1080, 1440, 0];
        Segment(card, 199, "分辨率", 78, ["720p", "1080p", "1440p", "原始"], Array.IndexOf(resolutions, _settings.Resolution),
            n => _settings.Resolution = resolutions[n]);
        Place(card, TextSlot("显示鼠标指针", 195, 34), 20, 244);
        Place(card, Toggle("显示鼠标指针", _settings.Cursor, () =>
        {
            _settings.Cursor = !_settings.Cursor;
            _settings.Save();
            Render(false);
        }), 256, 246);
        Place(card, TextSlot("记录点击位置 · 用于自动缩放", 228, 34, 12.5), 20, 283);
        Place(card, Toggle("仅记录画面内的点击时间和位置", _settings.AutoFocus, () =>
        {
            _settings.AutoFocus = !_settings.AutoFocus;
            Render(false);
        }), 256, 285);
        Place(card, TextSlot($"MP4 · H.264    录制中按 {DefaultStopKey} 停止", 277, 24, 11.5, Secondary, 450), 20, 319);
        Divider(card, 352);
        Place(card, Key(Icon(Dark ? "moon" : "sun", TextInk, 18), 34, 34, Dark ? "切换到浅色" : "切换到深色",
            () => { _settings.Dark = !Dark; _settings.Save(); Render(false); }), 12, 365);
        Place(card, Key(Icon("folder", Secondary, 17), 34, 34, "打开保存目录", OpenFolder), 53, 365);
        Place(card, Key(Label("剪辑台", 12.5, Accent, 600), 72, 34, "打开剪辑台", () => OpenEditor(null), Wash, Well, 10), 94, 365);
        var exit = Row(96, 30);
        Place(exit, Icon("power", TextInk, 16), 4, 7);
        Place(exit, TextSlot("退出 BaiCut", 72, 30, 12.5, TextInk, 600), 26, 0);
        Place(card, Key(exit, 114, 34, "退出 BaiCut", Quit, Soft, Well, 10, false), 178, 365);
        return card;
    }

    private async Task ChooseFolderAsync()
    {
        if (_folderOpen) return;
        _folderOpen = true;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var picked = await picker.PickSingleFolderAsync();
            if (picked != null && !string.IsNullOrEmpty(picked.Path))
            {
                _settings.Folder = picked.Path;
                if (!_settings.Save()) { ShowError("本次保存位置已更新，设置未能写入磁盘。"); return; }
            }
            Render(false);
        }
        catch (Exception ex) { ShowError($"无法选择文件夹。{ex.Message}"); }
        finally { _folderOpen = false; }
    }

    private Canvas SourcesCard()
    {
        int height = Math.Min(5, Math.Max(1, _choices.Count)) * 53;
        var card = Row(358, 112 + height);
        TitleRow(card, _settings.Region ? "选择显示器，再拖动框选" : _settings.Screen ? "选择要录制的屏幕" : "选择要录制的窗口", Dismiss);
        var items = new StackPanel { Orientation = Orientation.Vertical, Spacing = 1 };
        if (_choices.Count == 0)
            items.Children.Add(TextSlot(_settings.Screen ? "未检测到显示器" : "请先打开或还原一个窗口",
                328, 52, 13, Secondary, 500, HorizontalAlignment.Center));
        foreach (var item in _choices)
        {
            var face = Row(320, 52);
            var plate = Place(face, Box(34, 34, 9, Wash), 6, 9);
            plate.Child = Center(Icon(item.Display ? "monitor" : "window", Accent, 21), 34, 34);
            Place(face, TextSlot(item.Name, 242, 23, 13.5, TextInk, 600), 51, 5);
            Place(face, TextSlot(item.Subtitle, 240, 17, 11.5, Secondary, 450), 51, 28);
            Place(face, Icon("arrow", Muted, 14), 299, 19);
            items.Children.Add(Key(face, 326, 52, item.Name + (_settings.Region ? " · 框选区域" : " · 点击录制"), () => Choose(item)));
        }
        var scroller = new ScrollViewer
        {
            Content = items,
            Width = 338,
            Height = height,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Place(card, scroller, 10, 53);
        Divider(card, 59 + height);
        string start = _settings.Region ? "框选后确认" : _settings.Countdown > 0 ? $"点击后 {_settings.Countdown} 秒开录" : "点击即录";
        string audio = _microphone && _settings.SystemAudio ? "双声轨" :
            _microphone ? "麦克风" : _settings.SystemAudio ? "全部系统声" : "无声音";
        Place(card, TextSlot($"{start}  ·  {audio}" + (_camera ? "  ·  摄像头" : ""), 257, 34, 11.5, Secondary, 500), 19, 67 + height);
        Place(card, Key(Label("刷新", 12.5, Accent, 600), 54, 30, "刷新列表", ReloadSources, Wash, Well, 9, false),
            285, 69 + height);
        return card;
    }

    private Canvas DetailsCard()
    {
        var card = Row(312, 210);
        TitleRow(card, "录制信息", Dismiss);
        Place(card, TextSlot(_sourceName ?? "BaiCut", 274, 30, 13, TextInk, 600), 20, 51);
        Place(card, TextSlot($"{ResolutionLabel()}  ·  {_settings.Fps} fps  ·  MP4" + (_camera ? "  +  摄像头" : ""), 272, 24, 12, Secondary), 20, 80);
        Divider(card, 115);
        Place(card, TextSlot("暂停 / 继续", 110, 32), 20, 126);
        Place(card, TextSlot(_pauseHotKey ?? "用录制条操作", 152, 32, 12.5, Secondary, 600,
            HorizontalAlignment.Right), 140, 126);
        Place(card, TextSlot("停止并保存", 110, 32), 20, 160);
        Place(card, TextSlot(_stopHotKey ?? "用录制条操作", 152, 32, 12.5, Secondary, 600,
            HorizontalAlignment.Right), 140, 160);
        return card;
    }

    private string ResolutionLabel() => _settings.Resolution == 0 ? "原始尺寸" : $"{_settings.Resolution}p 上限";

    private Canvas ErrorCard()
    {
        var card = Row(328, 164);
        TitleRow(card, "录制提示", Dismiss);
        var label = Label(_message ?? "请重新选择录制目标。", 13, Secondary, 450, 288);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextLineBounds = TextLineBounds.Full;
        label.MaxLines = 3;
        Place(card, label, 20, 54);
        Place(card, Key(Label("知道了", 13, Inverse, 600), 78, 33, "知道了", Dismiss, Accent, Accent, 10, false), 231, 115);
        return card;
    }

    private Canvas ToastCard(string text)
    {
        int width = Math.Clamp(40 + 13 * text.Length, 155, 354);
        var card = Row(width, 40);
        Place(card, Center(Label(text, 12.5, TextInk, 550), width - 20, 40), 10, 0);
        return card;
    }

    private Canvas Review()
    {
        var clip = _last!;
        bool warning = !string.IsNullOrEmpty(clip.Warning);
        int dy = warning ? 28 : 0;
        var card = Row(358, 350 + dy);
        TitleRow(card, "录制已保存", Reset);
        var preview = new Grid { Width = 318, Height = 179, CornerRadius = new CornerRadius(10), Background = Ink(0x151B26) };
        var picture = new Image { Stretch = Stretch.Uniform };
        preview.Children.Add(picture);
        var play = Box(46, 46, 23, Ink(0x101522, 178));
        play.BorderBrush = Ink(0xFFFFFF, 85);
        play.BorderThickness = new Thickness(1);
        play.Child = Center(Icon("play", Ink(0xFFFFFF), 20), 44, 44);
        preview.Children.Add(play);
        var duration = Box(53, 22, 6, Ink(0x000000, 160));
        duration.HorizontalAlignment = HorizontalAlignment.Right;
        duration.VerticalAlignment = VerticalAlignment.Bottom;
        duration.Margin = new Thickness(8);
        duration.Child = Center(Label($"{(int)clip.Duration.TotalMinutes:00}:{clip.Duration.Seconds:00}", 11.5, Ink(0xFFFFFF), 600), 53, 22);
        preview.Children.Add(duration);
        Place(card, Key(preview, 318, 179, "播放录制", () => OpenClip(clip.Path), Empty, Empty), 20, 54);
        _ = LoadThumbnail(clip, picture);
        Place(card, TextSlot(Path.GetFileName(clip.Path), 315, 25, 13.5, TextInk, 650), 21, 242);
        string hint = $"{clip.Size.Width} × {clip.Size.Height}  ·  {clip.Duration.TotalSeconds:0.0} 秒  ·  {(clip.Audio ? "有声音" : "无声音")}";
        Place(card, TextSlot(hint, 314, 19, 11.5, Secondary), 21, 268);
        if (warning) Place(card, TextSlot(clip.Warning!, 318, 26, 12, Danger, 550), 21, 289);
        Place(card, Key(Icon("folder", TextInk, 17), 39, 36, "在文件夹中显示", () => Reveal(clip.Path), Soft, Well), 20, 298 + dy);
        Place(card, Key(new FontIcon { Glyph = "\uE8C8", FontSize = 15, Foreground = TextInk },
            39, 36, "复制视频到剪贴板", () => _ = CopyClipAsync(clip.Path), Soft, Well), 65, 298 + dy);
        Place(card, Key(Label("再录一段", 13, TextInk, 550), 88, 36, "返回录制条", Reset, Soft, Well, 10, false),
            110, 298 + dy);
        Place(card, Key(Label("开始剪辑", 13, Inverse, 600), 134, 36, "开始剪辑", () => OpenEditor(clip.Path),
            Accent, Accent, 10, false), 204, 298 + dy);
        return card;
    }

    private static async Task LoadThumbnail(BaiCut.Media.Windows.RecordedClip recording, Image image)
    {
        try
        {
            var size = new CaptureSize(640, 360).Fit(recording.Size.Width, recording.Size.Height);
            var file = await StorageFile.GetFileFromPathAsync(recording.Path);
            var clip = await MediaClip.CreateFromFileAsync(file);
            var scene = new MediaComposition();
            scene.Clips.Add(clip);
            using var stream = await scene.GetThumbnailAsync(TimeSpan.FromMilliseconds(Math.Min(420, clip.OriginalDuration.TotalMilliseconds / 3)),
                size.Width, size.Height, VideoFramePrecision.NearestFrame);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
            Program.Trace($"Thumbnail ready {bitmap.PixelWidth} x {bitmap.PixelHeight}");
        }
        catch (Exception error) { Program.Trace("Thumbnail: " + error); }
    }

    private async void OpenEditor(string? path)
    {
        if (Program.Inspect != null || _session != null) return;
        try
        {
            var args = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            args.ArgumentList.Add("--editor");
            if (path != null) args.ArgumentList.Add(path);
            using var editor = Process.Start(args);
            if (editor == null) return;
            _sheet = Sheet.None;
            _shadow.Hide();
            AppWindow.Hide();
            await editor.WaitForExitAsync();
            if (!_closing && _session == null)
            {
                AppWindow.Show();
                Activate();
                Render(false);
            }
        }
        catch (Exception ex)
        {
            AppWindow.Show();
            ShowError("无法打开剪辑台。" + ex.Message);
        }
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_settings.Folder);
            Process.Start(new ProcessStartInfo(_settings.Folder) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError($"无法打开保存目录。{ex.Message}"); }
    }

    private void OpenClip(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError($"无法打开成片。{ex.Message}"); }
    }

    private void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", path }, UseShellExecute = false }); }
        catch (Exception ex) { ShowError($"无法定位文件。{ex.Message}"); }
    }

    private async Task CopyClipAsync(string path)
    {
        try
        {
            var data = new DataPackage();
            data.SetStorageItems(new[] { await StorageFile.GetFileFromPathAsync(path) });
            Clipboard.SetContent(data);
            Clipboard.Flush();
            Toast("视频文件已复制");
        }
        catch (Exception) { ShowError("无法复制成片，请在文件夹中打开。"); }
    }
}
