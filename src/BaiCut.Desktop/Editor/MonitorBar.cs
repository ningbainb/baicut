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
    private readonly Grid _qualityKeys = Matrix([36,2,36]);
    private readonly Border _qualityPill=Tile(Raised,6);
    private readonly TextBlock _liteText=Copy("",10.5,Text,600), _fullText=Copy("",10.5,Sub,600);
    private Button _liteKey=null!, _fullKey=null!;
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
        Dictionary<string, int>? Shortcuts = null, double? LibraryWidth = null, double? InspectorWidth = null, double? TimelineHeight = null,bool AutoSave=true,bool PrepareIdle=true,bool UseSegments=true,int CacheGiB=8);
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
            _autoSave=p.AutoSave;_prepareIdle=p.PrepareIdle;_useSegments=p.UseSegments;_limitGiB=Math.Clamp(p.CacheGiB,1,64);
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
            var p = new Preferences(_dark, _quality, _exportKind, _exportSize, _exportRate, _snapping, _autoSubtitles, _languageChoice, _accurate, _gapMs, _vocabulary, _preferMic, map, _libraryWidth, _inspectorWidth, _customTimeline,_autoSave,_prepareIdle,_useSegments,_limitGiB);
            File.WriteAllText(file, JsonSerializer.Serialize(p, JsonSerializerOptions.Web)); File.Move(file, PreferenceFile, true);
        }
        catch (Exception) { Notify(Ui("当前设置生效，但无法写入本机。")); }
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
        _scrubProgress = new Border { Background = ColorOf(AccentBlue), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track.Children.Add(_scrubProgress);
        void Progress() => _scrubProgress.Width = Math.Max(0, track.ActualWidth * _scrub.Value);
        track.SizeChanged += (_, _) => Progress();
        _scrub.ValueChanged += (_, _) => Progress();
        _scrub.Opacity = .001;

        var bar = Put(region, Matrix([-1, 103, -1]), 0, 2);
        bar.Margin = new Thickness(17, 0, 17, 0);
        var time = Put(bar, Rail(4));
        time.Children.Add(_now); time.Children.Add(_length);
        var keys = Put(bar, Rail(6), 1); keys.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var btn in new[] { Glyph("previous", Ui("上一帧  ←"), () => Step(-1), 13, 24, Sub), ActionKey(_playIcon, Ui("播放或暂停  空格"), TogglePlay, 29, 29, 0x181C25, 15), Glyph("next", Ui("下一帧  →"), () => Step(1), 13, 24, Sub) })
        { keys.Children.Add(btn); _needsMedia.Add(btn); }
        var audio = Put(bar, Rail(2), 2); audio.HorizontalAlignment = HorizontalAlignment.Right;
        _soundIcon.Children.Add(Mark("\uE767",16,BodyInk));
        _soundIcon.Children.Add(Mark("\uE74F",16,Sub));
        _soundIcon.Children[1].Visibility=Visibility.Collapsed;
        audio.Children.Add(ActionKey(_soundIcon, Ui("预览静音"), () => { _mute = !_mute; UpdateSound(); }, 24, 24));
        var volume = Slim(0, 100, 100); volume.Width = 71; volume.Margin = new Thickness(0, -3, 0, -3);
        volume.ValueChanged += (_, e) => { _master = e.NewValue / 100; _mute = false; UpdateSound(); };
        volume.DoubleTapped += (_, _) => { volume.Value = 100; _master = 1; _mute = false; UpdateSound(); };
        audio.Children.Add(TrackControl(volume));

        var lower = Put(region, Matrix([0, -1, 0]), 0, 3); lower.Margin = new Thickness(17, 0, 17, 5);
        var left = Put(lower, Rail(3));
        var ratio = Rail(4); ratio.Children.Add(Mark("aspect", 15, Sub)); ratio.Children.Add(_aspectText);
        Button aspect = null!;
        aspect = ActionKey(ratio, Ui("画布比例"), () => Menu(aspect, Ratios.Select((r, i) => (r, (Action)(() => SetRatio(i))))), 54, 26);
        left.Children.Add(aspect); _needsMedia.Add(aspect);
        var frame = Glyph("crop", Ui("裁剪与镜头缩放"), () => SwitchTab(Inspector.Effects), 16, 24, Sub);
        left.Children.Add(frame); _needsMedia.Add(frame);
        var plus = Glyph("plus", Ui("添加画中画"), () => _ = ImportTrack(false), 16, 24);
        left.Children.Add(plus); _needsMedia.Add(plus); _monitorExtras.Add(plus);
        _gridKey = Glyph("grid", Ui("三分构图参考线，仅预览"), () =>
        {
            _gridLines.Visibility = _gridLines.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _gridKey!.Content = Mark("grid", 16, _gridLines.Visibility == Visibility.Visible ? Blue : Sub);
        }, 16, 24, Sub);
        left.Children.Add(_gridKey); _monitorExtras.Add(_gridKey);

        var right = Put(lower, Rail(4), 2); right.HorizontalAlignment = HorizontalAlignment.Right;
        Button rate = null!;
        rate = ActionKey(_rateText, Ui("预览速度"), () => Menu(rate, new[] { .5, .75, 1, 1.25, 1.5, 2 }.Select(v => (UiF($"{v:0.##}×  预览"), (Action)(() =>
        { _speed = v; _rateText.Text = $"{v:0.##}×"; if (_player != null) _player.PlaybackRate = v;if(_reviewPlayer!=null)_reviewPlayer.PlaybackSession.PlaybackRate=v; })))), 38, 26);
        right.Children.Add(rate);
        _repeatSymbol=new Grid();
        _repeatSymbol.Children.Add(Mark("repeat",16,BodyInk));
        _repeatSymbol.Children.Add(Mark("repeat",16,AccentBlue));
        _repeatSymbol.Children[1].Visibility=Visibility.Collapsed;
        right.Children.Add(ActionKey(_repeatSymbol,Ui("循环播放区间或全片  Ctrl+L"),ToggleRepeat,23,25));
        right.Children.Add(Line(true));
        right.Children.Add(_qualityKeys); QualityButtons();
        var overlay = Glyph("layers", Ui("叠加图层"), () => SwitchTab(Inspector.Layers), 15, 23);
        right.Children.Add(overlay); _monitorExtras.Add(overlay);
        _compareKey = ActionKey(Copy(Ui("对比"), 11, Sub, 600), Ui("对比原画  \\"), ToggleCompareOriginal, 36, 23, Chrome, 6);
        right.Children.Add(_compareKey); _needsMedia.Add(_compareKey); _monitorExtras.Add(_compareKey);
        right.Children.Add(Glyph("expand", Ui("专注预览或还原  F"), FocusPreview, 16, 24));
    }

    private void FocusPreview()
    {
        _focusMode = !_focusMode;
        FitWorkspace();
    }

    private void QualityButtons()
    {
        if(_qualityKeys.Children.Count==0)
        {
            _qualityKeys.Background=ColorOf(Well);
            _qualityKeys.CornerRadius=new CornerRadius(7);
            _qualityKeys.Padding=new Thickness(2);
            _qualityKeys.VerticalAlignment=VerticalAlignment.Center;
            _qualityPill.Width=36;_qualityPill.Height=21;
            _qualityPill.IsHitTestVisible=false;
            _qualityPill.HorizontalAlignment=HorizontalAlignment.Left;
            Grid.SetColumnSpan(Put(_qualityKeys,_qualityPill),3);
            _liteKey=Put(_qualityKeys,ActionKey(_liteText,"",()=>ChooseQuality(720),36,21,radius:6));
            _fullKey=Put(_qualityKeys,ActionKey(_fullText,"",()=>ChooseQuality(2160),36,21,radius:6),2);
        }
        void Label(Button key,TextBlock text,string value,string hint)
        {
            text.Text=value;
            ToolTipService.SetToolTip(key,hint);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(key,hint);
        }
        Label(_liteKey,_liteText,Ui("流畅"),Ui("720p 轻量预览"));
        Label(_fullKey,_fullText,Ui("原画"),Ui("原片预览，最高 4K。时间尺下蓝灰线表示参考帧已就绪，绿线表示原画已缓存。空白段仍可点击，会直接从原片解码。"));
        PositionQuality(false);
    }

    private void ChooseQuality(int mode)
    {
        if(_quality==mode)return;
        _quality=mode;
        PositionQuality(true);
        SavePreferences();
        if(Ready)_=RebuildPreview(Playing);
    }

    private void PositionQuality(bool animate)
    {
        bool full=_quality==2160;
        _liteText.Foreground=ColorOf(full?Sub:Text);
        _fullText.Foreground=ColorOf(full?Text:Sub);
        InterfaceMotion.Follow(_qualityPill,full?38:0,animate,horizontal:true);
    }

    // Retain Slider for keyboard, pointer capture, automation and high-contrast themes.
    private static FrameworkElement TrackControl(Slider slider)
    {
        if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) return slider;
        var host = new Grid { Width = slider.Width, Height = slider.Height, VerticalAlignment = VerticalAlignment.Center };
        var rail = Tile(0xDBDBDE, 1);
        rail.Margin = new Thickness(5, 0, 5, 0); rail.Height = 2;
        var progress = Tile(AccentBlue, 1); progress.HorizontalAlignment = HorizontalAlignment.Left;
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

    private async void SetRatio(int index)
    {
        if(!Ready||_dialog)return;
        if(index!=8){ChangeLook(Edit.Look with{Aspect=index});return;}
        _dialog=true;
        try
        {
            var controls=Matrix([-1,12,-1]);controls.Width=280;
            var left=Put(controls,InlineText((Edit.Look.RatioWidth>0?Edit.Look.RatioWidth:16).ToString(),Ui("宽")));
            var right=Put(controls,InlineText((Edit.Look.RatioHeight>0?Edit.Look.RatioHeight:9).ToString(),Ui("高")),2);
            var dialog=new ContentDialog{Title=Ui("自定义宽高比"),Content=controls,PrimaryButtonText=Ui("应用"),CloseButtonText=Ui("取消"),XamlRoot=_root.XamlRoot};
            if(await ShowSheet(dialog)!=ContentDialogResult.Primary||!Ready)return;
            if(!int.TryParse(left.Text,out var a)||!int.TryParse(right.Text,out var b)||a is <1 or >16384||b is <1 or >16384||a/(double)b is <.1 or >10)
            {Notify(Ui("请输入 1 到 16384 的整数，比例介于 1:10 和 10:1。"));return;}
            ChangeLook(Edit.Look with{Aspect=8,RatioWidth=a,RatioHeight=b});
        }
        catch(Exception ex){Notify(ex.Message);}
        finally{_dialog=false;}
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
        FontFamily = InterfaceStyle.TextFace,
        FontSize = InterfaceStyle.Heading,
        MinWidth = 0
    };

    private async Task ExportPreferences()
    {
        if (_dialog) return;
        _dialog = true; PausePlayback();
        try
        {
            var panel = Rail(InterfaceStyle.Gap, true); panel.Width = 356;
            var format = SelectBox(Ui("默认格式"), ["MP4  ·  H.264", "MP4  ·  HEVC", Ui("M4A  ·  仅音频")], _exportKind);
            var resolution = SelectBox(Ui("导出上限"), ["720p", "1080p", "1440p", "4K"], _exportSize);
            var fps = SelectBox(Ui("默认帧率"), [Ui("跟随素材"), "30 fps", "60 fps"], _exportRate);
            panel.Children.Add(format);
            var output = Matrix([-1, InterfaceStyle.TileInset, -1]);
            Put(output, resolution);
            Put(output, fps, 2);
            panel.Children.Add(output);
            panel.Children.Add(Line());
            var reuse=new CheckBox{Content=Ui("保留可复用的导出分段"),IsChecked=_useSegments};
            var idle=new CheckBox{Content=Ui("接通电源时在空闲期预渲染"),IsChecked=_prepareIdle,IsEnabled=_useSegments};
            reuse.Click+=(_,_)=>idle.IsEnabled=reuse.IsChecked==true;
            panel.Children.Add(reuse);panel.Children.Add(idle);
            var cap=new Slider{Minimum=1,Maximum=64,StepFrequency=1,Value=_limitGiB,Header=UiF($"缓存上限   {_limitGiB} GiB")};
            cap.ValueChanged+=(_,a)=>cap.Header=UiF($"缓存上限   {a.NewValue:0} GiB");
            panel.Children.Add(cap);
            var usage=Copy(Ui("正在计算缓存…"),11.5,Sub);
            panel.Children.Add(usage);
            async Task Refresh()
            {
                try{double bytes=await Task.Run(EditorMedia.RenderBytes);usage.Text=UiF($"已用 {bytes/1048576:F1} MiB   ·   时间尺下方绿线可回看");}
                catch(Exception){usage.Text=Ui("暂时无法读取缓存。");}
            }
            _=Refresh();
            if(Ready)
            {
                async Task Clear(bool others)
                {
                    try{StopRender();ForgetReview();await EditorMedia.ClearRenderCache(CacheSettings,others);
                        if(!others){_readySlices.Clear();DrawPrepared();}await Refresh();}
                    catch(Exception ex){usage.Text=ex.Message;}
                }
                Pair(panel,Ui("清理本项目"),Ui("清理其他项目"),()=>_=Clear(false),()=>_=Clear(true));
                if(_renderNote!=null)panel.Children.Add(Word(Ui("停止预渲染"),Ui("保留已完成的分段"),StopRender,0,fill:Paper));
            }
            panel.Children.Add(Tip(Ui("缓存在本机保存渲染后的视频。右键片段或时间标记可准备、播放或清除所选范围。")));
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Ui("导出偏好"), Content = SheetBody(panel), PrimaryButtonText = Ui("保存"), CloseButtonText = Ui("取消") };
            if (await ShowSheet(dialog) != ContentDialogResult.Primary) return;
            _exportKind = format.SelectedIndex; _exportSize = resolution.SelectedIndex; _exportRate = fps.SelectedIndex;
            _prepareIdle=idle.IsChecked==true;_useSegments=reuse.IsChecked==true;_limitGiB=(int)cap.Value;QueuePreparation(true);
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
            var panel = Rail(InterfaceStyle.Gap, true); panel.Width = 356;
            var uiLanguage = SelectBox("界面语言 · Language",["简体中文","English"],English?1:0);
            var lang = SelectBox(Ui("识别语言"), Languages.Select(x => x.Name).ToArray(), _languageChoice);
            var quality = SelectBox(Ui("本机语音识别"), [Ui("快速 · 按语句分析"), Ui("精细 · 完整上下文")], _accurate ? 1 : 0);
            var voiceSource = SelectBox(Ui("识别声源"), [Ui("解说优先 · 优先麦克风"), Ui("录制混音 · 保留系统声")], _preferMic ? 0 : 1);
            var hints = new TextBox { FontFamily = StudioFont, FontSize = InterfaceStyle.Heading, Header = Ui("识别提示词 · 本地翻译可填 原文=译文"), Text = _vocabulary, MaxLength = 240, PlaceholderText = Ui("例如 白剪辑=BaiCut，更多词用逗号隔开") };
            var auto = new CheckBox { Content = Ui("打开有声视频后自动识别字幕"), IsChecked = _autoSubtitles };
            string threshold=Ui("压缩超过此时长的停顿");
            var silence = new Slider { Header = $"{threshold}  ·  {_gapMs} ms", Minimum = 330, Maximum = 3000, StepFrequency = 10, Value = _gapMs };
            silence.ValueChanged+=(_,a)=>silence.Header=$"{threshold}  ·  {a.NewValue:0} ms";
            var save=new CheckBox{Content=Ui("自动保存工程到项目库或当前文件"),IsChecked=_autoSave};
            var snap = new CheckBox { Content = Ui("时间线自动吸附"), IsChecked = _snapping };
            bool openUpdates = false,openFeedback=false;
            bool openWhisperDialog = false;
            bool openQwenDialog = false;
            ContentDialog? dialog = null;
            var updates = Matrix([-1, 6, 98, 6, 72]);
            Put(updates, Copy("BaiCut  " + AppUpdates.Current, 12.5, Text, 590));
            Put(updates, Word(AppUpdates.Available ? Ui("发现新版本") : Ui("检查更新"), Ui("检查 BaiCut 更新"), () =>
            {
                openUpdates = true;
                dialog?.Hide();
            }, 0, height: 27, fill: AppUpdates.Available ? Tint : Well), 2);
            Put(updates,Word(Ui("反馈"),Ui("问题反馈与进度"),()=>{openFeedback=true;dialog?.Hide();},0,height:27,fill:Well),4);
            panel.Children.Add(updates);
            var languages=Matrix([-1, InterfaceStyle.TileInset, -1]);
            Put(languages,uiLanguage);
            Put(languages,lang,2);
            panel.Children.Add(languages);
            if(File.Exists(Path.Combine(AppContext.BaseDirectory,"BaiCut.Avc.dll")))
                panel.Children.Add(Copy(Ui("原画解码使用 FFmpeg 9.1 · LGPL 2.1 或更高版本"),11.5,Sub,530));
            var whisperReady = SpeechReader.Available;
            var qwenReady = BaiCut.Intelligence.LocalLanguageModel.Available;
            var modelRow = Matrix([-1, 6, 98]);
            Put(modelRow, Copy(whisperReady ? Ui("语音模型 Whisper：已就绪（离线）") : Ui("语音模型 Whisper：未安装（181 MB）"), 11.5, whisperReady ? Text : Sub, 530));
            Put(modelRow, Word(whisperReady ? Ui("已就绪") : Ui("下载 / 导入"), Ui("获取本机 Whisper 语音模型"), () =>
            {
                if (whisperReady) { Notify(UiF($"模型路径：{SpeechReader.ModelPath}")); return; }
                openWhisperDialog = true;
                dialog?.Hide();
            }, 0, height: 26, fill: whisperReady ? Well : Tint), 2);
            var qwenRow = Matrix([-1, 6, 98]);
            Put(qwenRow, Copy(qwenReady ? Ui("离线 AI Qwen3：已就绪（离线）") : Ui("离线 AI Qwen3：未安装（1.06 GB）"), 11.5, qwenReady ? Text : Sub, 530));
            Put(qwenRow, Word(qwenReady ? Ui("已就绪") : Ui("下载 / 导入"), Ui("获取本机 Qwen3-1.7B 离线模型"), () =>
            {
                if (qwenReady) { Notify(UiF($"模型路径：{BaiCut.Intelligence.LocalLanguageModel.ModelPath}")); return; }
                openQwenDialog = true;
                dialog?.Hide();
            }, 0, height: 26, fill: qwenReady ? Well : Tint), 2);
            panel.Children.Add(quality); panel.Children.Add(voiceSource); panel.Children.Add(hints); panel.Children.Add(auto); panel.Children.Add(silence); panel.Children.Add(snap); panel.Children.Add(save); panel.Children.Add(modelRow); panel.Children.Add(qwenRow);
            dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Ui("剪辑设置"), Content = SheetBody(panel), PrimaryButtonText = Ui("保存"), SecondaryButtonText = Ui("AI 设置"), CloseButtonText = Ui("取消") };
            var result = await ShowSheet(dialog);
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
            SavePreferences();
            if(English!=(uiLanguage.SelectedIndex==1))SwitchLanguage();else DrawTimeline();
        }
        finally { _dialog = false; }
    }

    private void ChooseScene(Button anchor)
    {
        if (!Ready) return;
        var scenes = new List<ScenePreset>();
        string[] names = [Ui("原始画面"), Ui("海风 · 教程"), Ui("暮色 · 作品"), Ui("松石 · 竖屏"), Ui("薄雾 · 方形")];
        for (int i = 0; i < names.Length; i++) scenes.Add(new(names[i], EditProposal.Scenes[i]));
        try { scenes.AddRange(UserScenes()); } catch (Exception) { Notify(Ui("无法读取本机预设。")); }
        var items = scenes.Select(x => (x.Name, (Action)(() => { try { ChangeLook(x.Look); } catch (ArgumentException) { Notify(Ui("预设无效。")); } }))).ToList();
        items.Add((Ui("保存当前场景…"), () => _ = SaveScene(Edit.Look)));
        Menu(anchor, items);
    }
}
