using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _gridLines = Matrix([-1, 1, -1, 1, -1], [-1, 1, -1, 1, -1]);
    private readonly StackPanel _qualityKeys = Rail(2);
    private readonly List<FrameworkElement> _monitorExtras = [];
    private Grid? _monitor;
    private Border _scrubProgress = null!;
    private Button? _gridKey, _compareKey;
    private int _quality = 720, _exportKind, _exportSize = 1, _exportRate;
    private bool _autoSubtitles;
    private int _languageChoice, _gapMs = 720;
    private bool _accurate;
    private string _vocabulary = "";
    private static string PreferenceFile => Path.Combine(ProjectHome, "editor.json");
    private sealed record Preferences(bool Dark, int Quality, int ExportKind, int ExportSize, int ExportRate,
        bool Snap, bool AutoSubtitles, int Language, bool Accurate, int GapMs, string Vocabulary = "", bool PreferMic = true,
        Dictionary<string, int>? Shortcuts = null, double? LibraryWidth = null, double? InspectorWidth = null, double? TimelineHeight = null,bool AutoSave=true);
    private readonly Dictionary<string, Windows.System.VirtualKey> _customKeys = [];

    private void ReadPreferences()
    {
        if (Program.Inspect != null) return;
        try
        {
            if (!File.Exists(PreferenceFile) || new FileInfo(PreferenceFile).Length > 32768) return;
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PreferenceFile), JsonSerializerOptions.Web);
            if (p == null) return;
            _quality = p.Quality == 2160 ? 2160 : 720;
            _exportKind = Math.Clamp(p.ExportKind, 0, 2); _exportSize = Math.Clamp(p.ExportSize, 0, 3);
            _exportRate = Math.Clamp(p.ExportRate, 0, 2); _snapping = p.Snap; _autoSubtitles = p.AutoSubtitles;
            _languageChoice = Math.Clamp(p.Language, 0, Languages.Length - 1); _accurate = p.Accurate; _gapMs = Math.Clamp(p.GapMs, 330, 3000);
            _preferMic = p.PreferMic;
            _vocabulary = p.Vocabulary is { Length: <= 240 } ? p.Vocabulary : "";
            _customKeys.Clear();
            if (p.Shortcuts != null)
            {
                foreach (var (k, v) in p.Shortcuts)
                {
                    if (v is > 0 and < 255 && v is not (13 or 27 or 32))
                        _customKeys[k] = (Windows.System.VirtualKey)v;
                }
            }
            _dark = p.Dark;
            _libraryWidth = p.LibraryWidth is >= 220 and <= 480 ? p.LibraryWidth : null;
            _inspectorWidth = p.InspectorWidth is >= 240 and <= 480 ? p.InspectorWidth : null;
            _autoSave=p.AutoSave;
            _customTimeline = p.TimelineHeight is >= 150 and <= 4096 ? p.TimelineHeight : null;
        }
        catch (Exception) { }
    }

    private void SavePreferences()
    {
        if (Program.Inspect != null) return;
        try
        {
            Directory.CreateDirectory(ProjectHome);
            string file = Path.Combine(ProjectHome, "." + Guid.NewGuid().ToString("N") + ".tmp");
            var map = _customKeys.Count == 0 ? null : _customKeys.ToDictionary(kv => kv.Key, kv => (int)kv.Value);
            var p = new Preferences(_dark, _quality, _exportKind, _exportSize, _exportRate, _snapping, _autoSubtitles, _languageChoice, _accurate, _gapMs, _vocabulary, _preferMic, map, _libraryWidth, _inspectorWidth, _customTimeline,_autoSave);
            File.WriteAllText(file, JsonSerializer.Serialize(p, JsonSerializerOptions.Web)); File.Move(file, PreferenceFile, true);
        }
        catch (Exception) { Notify("当前设置生效，但无法写入本机。"); }
    }

    private void PlayFace(bool playing)
    {
        _playIcon.Children.Clear();
        _playIcon.Children.Add(Mark(playing ? "pause" : "play", 15, White));
    }

    private void FitTransport()
    {
        bool narrow = (_monitor?.ActualWidth ?? 650) < 444;
        foreach (var element in _monitorExtras) element.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Transport(Grid region)
    {
        _monitor = region;
        region.SizeChanged += (_, _) => FitTransport();
        PlayFace(false);
        _gridLines.Visibility = Visibility.Collapsed;
        foreach (int p in new[] { 1, 3 })
        {
            var v = Put(_gridLines, new Border { Background = ColorOf(White, 125) }, p, 0);
            var h = Put(_gridLines, new Border { Background = ColorOf(White, 125) }, 0, p);
            Grid.SetRowSpan(v, 5); Grid.SetColumnSpan(h, 5);
        }
        var track = Put(region, new Grid
        {
            Height = 2.5,
            CornerRadius = new CornerRadius(2),
            Background = ColorOf(0xDDDEE1),
            IsHitTestVisible = false,
            Margin = new Thickness(19, 0, 19, 0)
        }, 0, 1);
        _scrubProgress = new Border { Background = ColorOf(Blue), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track.Children.Add(_scrubProgress);
        void Progress() => _scrubProgress.Width = Math.Max(0, track.ActualWidth * _scrub.Value);
        track.SizeChanged += (_, _) => Progress();
        _scrub.ValueChanged += (_, _) => Progress();
        _scrub.Opacity = .001;

        var bar = Put(region, Matrix([-1, 103, -1]), 0, 2);
        bar.Margin = new Thickness(17, 0, 17, 0);
        var time = Put(bar, Rail(4));
        _now.FontFamily = _length.FontFamily = new FontFamily("Consolas");
        _now.FontSize = _length.FontSize = 12;
        time.Children.Add(_now); time.Children.Add(_length);
        var keys = Put(bar, Rail(6), 1); keys.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var btn in new[] { Glyph("previous", "上一帧  ←", () => Step(-1), 13, 24, Sub), ActionKey(_playIcon, "播放或暂停  空格", TogglePlay, 29, 29, 0x181C25, 15), Glyph("next", "下一帧  →", () => Step(1), 13, 24, Sub) })
        { keys.Children.Add(btn); _needsMedia.Add(btn); }
        var audio = Put(bar, Rail(2), 2); audio.HorizontalAlignment = HorizontalAlignment.Right;
        audio.Children.Add(ActionKey(_soundIcon, "预览静音", () => { _mute = !_mute; UpdateSound(); }, 24, 24));
        var volume = Slim(0, 100, 100); volume.Width = 71; volume.Margin = new Thickness(0, -3, 0, -3);
        volume.ValueChanged += (_, e) => { _master = e.NewValue / 100; _mute = false; UpdateSound(); };
        volume.DoubleTapped += (_, _) => { volume.Value = 100; _master = 1; _mute = false; UpdateSound(); };
        audio.Children.Add(TrackControl(volume));

        var lower = Put(region, Matrix([0, -1, 0]), 0, 3); lower.Margin = new Thickness(16, 0, 13, 5);
        var left = Put(lower, Rail(3));
        var ratio = Rail(4); ratio.Children.Add(Mark("\uE91B", 13, Sub)); ratio.Children.Add(_aspectText);
        Button aspect = null!;
        aspect = ActionKey(ratio, "画布比例", () => Menu(aspect, Ratios.Select((r, i) => (r, (Action)(() => ChangeLook(Edit.Look with { Aspect = i }))))), 54, 26);
        left.Children.Add(aspect); _needsMedia.Add(aspect);
        var frame = Glyph("crop", "裁剪与镜头缩放", () => SwitchTab(Inspector.Effects), 16, 24, Sub);
        left.Children.Add(frame); _needsMedia.Add(frame);
        var plus = Glyph("plus", "添加画中画", () => _ = ImportTrack(false), 16, 24);
        left.Children.Add(plus); _needsMedia.Add(plus); _monitorExtras.Add(plus);
        _gridKey = Glyph("grid", "三分构图参考线，仅预览", () =>
        {
            _gridLines.Visibility = _gridLines.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _gridKey!.Content = Mark("grid", 16, _gridLines.Visibility == Visibility.Visible ? Blue : Sub);
        }, 16, 24, Sub);
        left.Children.Add(_gridKey); _monitorExtras.Add(_gridKey);

        var right = Put(lower, Rail(5), 2); right.HorizontalAlignment = HorizontalAlignment.Right;
        Button rate = null!;
        rate = ActionKey(_rateText, "预览速度", () => Menu(rate, new[] { .5, .75, 1, 1.25, 1.5, 2 }.Select(v => ($"{v:0.##}×  预览", (Action)(() =>
        { _speed = v; _rateText.Text = $"{v:0.##}×"; if (_player != null) _player.PlaybackSession.PlaybackRate = v; })))), 38, 26);
        right.Children.Add(rate);
        _repeatSymbol=Symbol("\uE8EE",14);
        right.Children.Add(ActionKey(_repeatSymbol,"循环播放区间或全片  Ctrl+L",ToggleRepeat,23,25));
        right.Children.Add(Line(true));
        right.Children.Add(_qualityKeys); QualityButtons();
        var overlay = Glyph("\uE81E", "叠加图层", () => SwitchTab(Inspector.Layers), 15, 23);
        right.Children.Add(overlay); _monitorExtras.Add(overlay);
        _compareKey = ActionKey(Copy("对比", 11, Sub, 600), "对比原画  \\", ToggleCompareOriginal, 36, 23, Chrome, 6);
        right.Children.Add(_compareKey); _needsMedia.Add(_compareKey); _monitorExtras.Add(_compareKey);
        right.Children.Add(Glyph("expand", "专注预览或还原  F", FocusPreview, 16, 24));
    }

    private void FocusPreview()
    {
        _focusMode = !_focusMode;
        FitWorkspace();
    }

    private void QualityButtons()
    {
        _qualityKeys.Children.Clear();
        _qualityKeys.Background = ColorOf(Well); _qualityKeys.CornerRadius = new CornerRadius(7); _qualityKeys.Padding = new Thickness(2);
        foreach (int mode in new[] { 720, 2160 })
        {
            bool active = _quality == mode;
            var b = ActionKey(Copy(mode == 720 ? "流畅" : "原画", 10.5, active ? Text : Sub, 600), mode == 720 ? "720p 轻量预览" : "原片预览，最高 4K。时间尺下蓝灰线表示参考帧已就绪，绿线表示原画已缓存。空白段仍可点击，会直接从原片解码。", () =>
            {
                if (_quality == mode) return;
                _quality = mode; SavePreferences(); QualityButtons();
                if (Ready) _ = RebuildPreview(Playing);
            }, 36, 21, active ? Chrome : Well, 6);
            _qualityKeys.Children.Add(b);
        }
    }

    // Retain Slider for keyboard, pointer capture, automation and high-contrast themes.
    private static FrameworkElement TrackControl(Slider slider)
    {
        if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) return slider;
        var host = new Grid { Width = slider.Width, Height = slider.Height, VerticalAlignment = VerticalAlignment.Center };
        var rail = Tile(0xDBDBDE, 1);
        rail.Margin = new Thickness(5, 0, 5, 0); rail.Height = 2;
        var progress = Tile(Blue, 1); progress.HorizontalAlignment = HorizontalAlignment.Left;
        rail.Child = progress; rail.IsHitTestVisible = false;
        var thumb = Tile(White, 6);
        thumb.IsHitTestVisible = false; thumb.HorizontalAlignment = HorizontalAlignment.Left;
        thumb.Width = thumb.Height = 11;
        thumb.BorderBrush = ColorOf(0xCFD0D5); thumb.BorderThickness = new Thickness(.6);
        thumb.Translation = new System.Numerics.Vector3(0, 0, 3);
        thumb.Shadow = new Microsoft.UI.Xaml.Media.ThemeShadow();
        void Move()
        {
            double p = Math.Clamp((slider.Value - slider.Minimum) / (slider.Maximum - slider.Minimum), 0, 1);
            double x = Math.Max(0, host.ActualWidth - 11) * p;
            progress.Width = x;
            thumb.Margin = new Thickness(x, 0, 0, 0);
        }
        host.Children.Add(rail);
        host.Children.Add(thumb);
        host.Children.Add(slider);
        slider.Opacity = .001;
        slider.ValueChanged += (_, _) => Move();
        host.SizeChanged += (_, _) => Move();
        slider.GotFocus += (_, _) => thumb.BorderBrush = ColorOf(Blue);
        slider.LostFocus += (_, _) => thumb.BorderBrush = ColorOf(0xCFD0D5);
        return host;
    }

    private static Slider Slim(int min, int max, int value)
    {
        return new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            StepFrequency = 1,
            MinHeight = 0,
            Height = 23,
            IsThumbToolTipEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ColorOf(Blue)
        };
    }

    private static ComboBox SelectBox(string header, string[] names, int selected) => new()
    {
        Header = header,
        ItemsSource = names,
        SelectedIndex = selected,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        FontSize = 13
    };

    private async Task ExportPreferences()
    {
        if (_dialog) return;
        _dialog = true; PausePlayback();
        try
        {
            var panel = Rail(10, true); panel.Width = 323;
            var format = SelectBox("默认格式", ["MP4  ·  H.264", "MP4  ·  HEVC", "M4A  ·  仅音频"], _exportKind);
            var resolution = SelectBox("导出上限", ["720p", "1080p", "1440p", "4K"], _exportSize);
            var fps = SelectBox("默认帧率", ["跟随素材", "30 fps", "60 fps"], _exportRate);
            panel.Children.Add(format); panel.Children.Add(resolution); panel.Children.Add(fps);
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "导出偏好", Content = panel, PrimaryButtonText = "保存", CloseButtonText = "取消" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            _exportKind = format.SelectedIndex; _exportSize = resolution.SelectedIndex; _exportRate = fps.SelectedIndex;
            SavePreferences();
        }
        finally { _dialog = false; }
    }

    private async Task EditorPreferences()
    {
        if (_dialog) return;
        _dialog = true; PausePlayback();
        try
        {
            var panel = Rail(10, true); panel.Width = 340;
            var lang = SelectBox("识别语言", Languages.Select(x => x.Name).ToArray(), _languageChoice);
            var quality = SelectBox("本机语音识别", ["快速 · 按语句分析", "精细 · 完整上下文"], _accurate ? 1 : 0);
            var voiceSource = SelectBox("识别声源", ["解说优先 · 优先麦克风", "录制混音 · 保留系统声"], _preferMic ? 0 : 1);
            var hints = new TextBox { Header = "识别提示词 · 本地翻译可填 原文=译文", Text = _vocabulary, MaxLength = 240, PlaceholderText = "例如 白剪辑=BaiCut，更多词用逗号隔开" };
            var auto = new CheckBox { Content = "打开有声视频后自动识别字幕", IsChecked = _autoSubtitles };
            var silence = new Slider { Header = "保留短停顿，压缩超过此毫秒数的停顿", Minimum = 330, Maximum = 3000, StepFrequency = 10, Value = _gapMs };
            var save=new CheckBox{Content="自动保存工程到项目库或当前文件",IsChecked=_autoSave};
            var snap = new CheckBox { Content = "时间线自动吸附", IsChecked = _snapping };
            bool openUpdates = false,openFeedback=false;
            bool openWhisperDialog = false;
            bool openQwenDialog = false;
            ContentDialog? dialog = null;
            var updates = Matrix([-1, 6, 98, 6, 72]);
            Put(updates, Copy("BaiCut  " + AppUpdates.Current, 12.5, Text, 590));
            Put(updates, Word(AppUpdates.Available ? "发现新版本" : "检查更新", "检查 BaiCut 更新", () =>
            {
                openUpdates = true;
                dialog?.Hide();
            }, 0, height: 27, fill: AppUpdates.Available ? Tint : Well), 2);
            Put(updates,Word("反馈","问题反馈与进度",()=>{openFeedback=true;dialog?.Hide();},0,height:27,fill:Well),4);
            panel.Children.Add(updates);
            if(File.Exists(Path.Combine(AppContext.BaseDirectory,"BaiCut.Avc.dll")))
                panel.Children.Add(Copy("原画解码使用 FFmpeg 9.1 · LGPL 2.1 或更高版本",11.5,Sub,530));
            var whisperReady = SpeechReader.Available;
            var qwenReady = BaiCut.Intelligence.LocalLanguageModel.Available;
            var modelRow = Matrix([-1, 6, 98]);
            Put(modelRow, Copy(whisperReady ? "语音模型 Whisper：已就绪（离线）" : "语音模型 Whisper：未安装（181 MB）", 11.5, whisperReady ? Text : Sub, 530));
            Put(modelRow, Word(whisperReady ? "已就绪" : "下载 / 导入", "获取本机 Whisper 语音模型", () =>
            {
                if (whisperReady) { Notify($"模型路径：{SpeechReader.ModelPath}"); return; }
                openWhisperDialog = true;
                dialog?.Hide();
            }, 0, height: 26, fill: whisperReady ? Well : Tint), 2);
            var qwenRow = Matrix([-1, 6, 98]);
            Put(qwenRow, Copy(qwenReady ? "离线 AI Qwen3：已就绪（离线）" : "离线 AI Qwen3：未安装（1.06 GB）", 11.5, qwenReady ? Text : Sub, 530));
            Put(qwenRow, Word(qwenReady ? "已就绪" : "下载 / 导入", "获取本机 Qwen3-1.7B 离线模型", () =>
            {
                if (qwenReady) { Notify($"模型路径：{BaiCut.Intelligence.LocalLanguageModel.ModelPath}"); return; }
                openQwenDialog = true;
                dialog?.Hide();
            }, 0, height: 26, fill: qwenReady ? Well : Tint), 2);
            panel.Children.Add(lang); panel.Children.Add(quality); panel.Children.Add(voiceSource); panel.Children.Add(hints); panel.Children.Add(auto); panel.Children.Add(silence); panel.Children.Add(snap); panel.Children.Add(save); panel.Children.Add(modelRow); panel.Children.Add(qwenRow);
            dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "剪辑设置", Content = new ScrollViewer { Content = panel, MaxHeight = 470 }, PrimaryButtonText = "保存", SecondaryButtonText = "AI 设置", CloseButtonText = "取消" };
            var result = await dialog.ShowAsync();
            if (openUpdates) { _dialog = false; OpenUpdates(); return; }
            if (openFeedback) { _dialog=false;OpenFeedback();return; }
            if (openWhisperDialog) { _dialog = false; await EnsureSpeechModelAsync(); return; }
            if (openQwenDialog) { _dialog = false; await EnsureLanguageModelAsync(); return; }
            if (result == ContentDialogResult.Secondary) { _dialog = false; await AISettings(); return; }
            if (result != ContentDialogResult.Primary) return;
            _preferMic = voiceSource.SelectedIndex == 0;
            _evidenceSource = null; _wordAudio = null; _recognitionWords = [];
            _vocabulary = hints.Text.Trim();
            _autoSubtitles = auto.IsChecked == true; _accurate = quality.SelectedIndex == 1; _languageChoice = lang.SelectedIndex;
            _snapping = snap.IsChecked == true; _gapMs = (int)silence.Value;
            _autoSave=save.IsChecked==true;
            QueueRecovery();
            SavePreferences(); DrawTimeline();
        }
        finally { _dialog = false; }
    }

    private void ChooseScene(Button anchor)
    {
        if (!Ready) return;
        var scenes = new List<ScenePreset>();
        string[] names = ["原始画面", "海风 · 教程", "暮色 · 作品", "松石 · 竖屏", "薄雾 · 方形"];
        for (int i = 0; i < names.Length; i++) scenes.Add(new(names[i], EditProposal.Scenes[i]));
        try { scenes.AddRange(UserScenes()); } catch (Exception) { Notify("无法读取本机预设。"); }
        var items = scenes.Select(x => (x.Name, (Action)(() => { try { ChangeLook(x.Look); } catch (ArgumentException) { Notify("预设无效。"); } }))).ToList();
        items.Add(("保存当前场景…", () => _ = SaveScene(Edit.Look)));
        Menu(anchor, items);
    }
}
